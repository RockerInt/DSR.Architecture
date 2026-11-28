using System.Diagnostics;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Routing;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Serialization;
using Dsr.Architecture.Infrastructure.EDA.Telemetry;
using Dsr.Architecture.Result;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.EDA.Bus;

/// <summary>
/// Default <see cref="IEventBus"/>. Validates the event, resolves its topic,
/// builds the typed publish-time envelope, serializes it to the transport
/// envelope, and enqueues into the outbox under the caller's transaction.
/// </summary>
internal sealed partial class EventBus : IEventBus
{
    private readonly string _busName;
    private readonly ITopicResolver _topicResolver;
    private readonly IEventSerializerRegistry _serializerRegistry;
    private readonly IEventMappingRegistry _mappingRegistry;
    private readonly IOutboxStore _outboxStore;
    private readonly IEventContextAccessor _contextAccessor;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<EventBus> _logger;
    private readonly TimeProvider _timeProvider;

    public EventBus(
        string busName,
        ITopicResolver topicResolver,
        IEventSerializerRegistry serializerRegistry,
        IEventMappingRegistry mappingRegistry,
        IOutboxStore outboxStore,
        IEventContextAccessor contextAccessor,
        IServiceProvider serviceProvider,
        ILogger<EventBus> logger,
        TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(busName);
        ArgumentNullException.ThrowIfNull(topicResolver);
        ArgumentNullException.ThrowIfNull(serializerRegistry);
        ArgumentNullException.ThrowIfNull(mappingRegistry);
        ArgumentNullException.ThrowIfNull(outboxStore);
        ArgumentNullException.ThrowIfNull(contextAccessor);
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _busName = busName;
        _topicResolver = topicResolver;
        _serializerRegistry = serializerRegistry;
        _mappingRegistry = mappingRegistry;
        _outboxStore = outboxStore;
        _contextAccessor = contextAccessor;
        _serviceProvider = serviceProvider;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    public async Task<Outcome> PublishAsync<TEvent>(
        TEvent integrationEvent,
        PublishOptions? options = null,
        CancellationToken cancellationToken = default)
        where TEvent : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);

        var validation = await ValidateAsync(integrationEvent, cancellationToken).ConfigureAwait(false);
        if (!validation.IsSuccess) return validation;

        var transport = BuildTransportEnvelope(integrationEvent, options);
        return await EnqueueWithInstrumentationAsync(transport, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Outcome> PublishBatchAsync<TEvent>(
        IReadOnlyCollection<TEvent> integrationEvents,
        PublishOptions? options = null,
        CancellationToken cancellationToken = default)
        where TEvent : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(integrationEvents);
        if (integrationEvents.Count == 0) return Outcome.Success();

        var index = 0;
        foreach (var integrationEvent in integrationEvents)
        {
            if (integrationEvent is null)
            {
                return Outcome.Failure(new Error(
                    ErrorCatalog.ValidationFailed,
                    ErrorCategory.Validation,
                    $"events[{index}]: batch contains a null event."));
            }

            var validation = await ValidateAsync(integrationEvent, cancellationToken).ConfigureAwait(false);
            if (!validation.IsSuccess) return validation;

            var transport = BuildTransportEnvelope(integrationEvent, options);
            var enqueue = await EnqueueWithInstrumentationAsync(transport, cancellationToken).ConfigureAwait(false);
            if (!enqueue.IsSuccess) return enqueue;

            index++;
        }

        LogEnqueuedBatch(_logger, _busName, integrationEvents.Count);

        return Outcome.Success();
    }

    private async Task<Outcome> EnqueueWithInstrumentationAsync(
        EventEnvelope envelope,
        CancellationToken cancellationToken)
    {
        envelope = envelope with
        {
            Headers = envelope.Headers with
            {
                EnqueuedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            },
        };

        using var activity = EdaActivitySource.Source.StartActivity(
            $"{envelope.Headers.Topic} publish",
            ActivityKind.Producer);

        if (activity is not null)
        {
            activity.SetTag("messaging.system", "outbox");
            activity.SetTag("messaging.destination.name", envelope.Headers.Topic);
            activity.SetTag("messaging.operation", "publish");
            activity.SetTag("messaging.message.id", envelope.Headers.MessageId);
            activity.SetTag("messaging.message.conversation_id", envelope.Headers.CorrelationId);
            activity.SetTag("dsr.message.type", envelope.Headers.MessageType);
            activity.SetTag("dsr.message.schema_version", envelope.Headers.SchemaVersion);
            activity.SetTag("dsr.bus", _busName);
        }

        var startTimestamp = Stopwatch.GetTimestamp();
        var outcome = await _outboxStore.EnqueueAsync(envelope, cancellationToken).ConfigureAwait(false);
        var elapsed = Stopwatch.GetElapsedTime(startTimestamp);

        var topicTag = new KeyValuePair<string, object?>("topic", envelope.Headers.Topic);
        var typeTag = new KeyValuePair<string, object?>("message_type", envelope.Headers.MessageType);
        var resultTag = new KeyValuePair<string, object?>(
            "result", outcome.IsSuccess ? "ok" : "error");

        EdaMeters.Published.Add(1, topicTag, typeTag, resultTag);
        EdaMeters.PublishDuration.Record(elapsed.TotalSeconds, topicTag, typeTag, resultTag);

        if (outcome.IsSuccess)
        {
            activity?.SetStatus(ActivityStatusCode.Ok);
            LogEnqueued(_logger, _busName, envelope.Headers.MessageType,
                        envelope.Headers.MessageId, envelope.Headers.Topic);
        }
        else
        {
            var errorCount = outcome.Errors?.Count ?? 0;
            activity?.SetStatus(
                ActivityStatusCode.Error,
                errorCount > 0 ? outcome.Errors![0].Message : null);
            LogEnqueueFailed(_logger, _busName, envelope.Headers.MessageType,
                             envelope.Headers.MessageId);
        }

        return outcome;
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Debug,
        Message = "EDA[{busName}] enqueued {messageType} {messageId} -> {topic}")]
    private static partial void LogEnqueued(
        ILogger logger, string busName, string messageType, Guid messageId, string topic);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning,
        Message = "EDA[{busName}] enqueue failed for {messageType} {messageId}")]
    private static partial void LogEnqueueFailed(
        ILogger logger, string busName, string messageType, Guid messageId);

    [LoggerMessage(EventId = 3, Level = LogLevel.Debug,
        Message = "EDA[{busName}] enqueued batch of {count} events")]
    private static partial void LogEnqueuedBatch(
        ILogger logger, string busName, int count);

    private async Task<Outcome> ValidateAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken)
        where TEvent : IIntegrationEvent
    {
        var validator = _serviceProvider.GetService<IValidator<TEvent>>();
        if (validator is null) return Outcome.Success();

        var validationResult = await validator.ValidateAsync(integrationEvent, cancellationToken).ConfigureAwait(false);
        if (validationResult.IsValid) return Outcome.Success();

        var errors = validationResult.Errors
            .Select(failure => new Error(
                ErrorCatalog.ValidationFailed,
                ErrorCategory.Validation,
                $"{failure.PropertyName}: {failure.ErrorMessage}"))
            .ToArray();
        return Outcome.Failure(errors);
    }

    private EventEnvelope BuildTransportEnvelope<TEvent>(TEvent integrationEvent, PublishOptions? options)
        where TEvent : IIntegrationEvent
    {
        var typed = EnvelopeFactory.BuildTyped(
            integrationEvent,
            _contextAccessor.GetCurrent(),
            _topicResolver,
            _serializerRegistry,
            _mappingRegistry,
            _timeProvider,
            options);
        return EnvelopeFactory.ToTransport(typed, _serializerRegistry);
    }
}
