using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Pipeline;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Serialization;
using Dsr.Architecture.Infrastructure.EDA.Pipeline.Middleware;
using Dsr.Architecture.Result;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.EDA.Pipeline;

/// <summary>
/// Builds the per-consumer <see cref="ConsumerDelegate"/> chain.
/// Deserialization is the pipeline terminal; failures map to a terminal
/// <see cref="Outcome"/> with <see cref="ErrorCategory.BusinessRule"/>
/// (the default <c>ConsumerDispositionResolver</c> routes that to DLQ).
/// </summary>
internal static class ConsumerPipelineFactory
{
    public static ConsumerDelegate BuildTerminal<TEvent>(IServiceProvider serviceProvider)
        where TEvent : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);

        var serializerRegistry = serviceProvider.GetRequiredService<IEventSerializerRegistry>();
        var consumer = serviceProvider.GetRequiredService<IEventConsumer<TEvent>>();

        return async (envelope, context, cancellationToken) =>
        {
            ArgumentNullException.ThrowIfNull(envelope);
            ArgumentNullException.ThrowIfNull(context);

            IEventSerializer serializer;
            try
            {
                serializer = serializerRegistry.ForContentType(envelope.Headers.ContentType);
            }
            catch (Exception ex)
            {
                return Outcome.Failure(new Error(
                    ErrorCatalog.BusinessRuleViolated,
                    ErrorCategory.BusinessRule,
                    $"POISON: no serializer registered for content-type '{envelope.Headers.ContentType}' " +
                    $"on message {envelope.Headers.MessageId}: {ex.Message}",
                    ex));
            }

            TEvent typed;
            try
            {
                typed = serializer.Deserialize<TEvent>(envelope.Body.Span);
            }
            catch (Exception ex)
            {
                return Outcome.Failure(new Error(
                    ErrorCatalog.BusinessRuleViolated,
                    ErrorCategory.BusinessRule,
                    $"POISON: deserialization of {typeof(TEvent).Name} failed for " +
                    $"message {envelope.Headers.MessageId}: {ex.Message}",
                    ex));
            }

            if (typed is null)
            {
                return Outcome.Failure(new Error(
                    ErrorCatalog.BusinessRuleViolated,
                    ErrorCategory.BusinessRule,
                    $"POISON: deserializer returned null for {typeof(TEvent).Name} " +
                    $"on message {envelope.Headers.MessageId}."));
            }

            var typedEnvelope = new EventEnvelope<TEvent>(typed, envelope.Headers);
            return await consumer.HandleAsync(typedEnvelope, context, cancellationToken).ConfigureAwait(false);
        };
    }

    public static Func<IServiceProvider, ConsumerDelegate> CreatePipelineFactory<TEvent>()
        where TEvent : IIntegrationEvent
    {
        return scopedProvider =>
        {
            var pipelineOptions = scopedProvider
                .GetRequiredService<IOptions<EdaConsumerPipelineOptions>>().Value;

            var builder = new PipelineBuilder();

            if (pipelineOptions.UseInboxIdempotency)
            {
                builder.Use(next => (envelope, context, cancellationToken) =>
                    scopedProvider.GetRequiredService<InboxIdempotencyMiddleware>()
                        .InvokeAsync(envelope, context, next, cancellationToken));
            }

            if (pipelineOptions.UseMetrics)
            {
                builder.Use(next => (envelope, context, cancellationToken) =>
                    scopedProvider.GetRequiredService<ConsumerObservabilityMiddleware>()
                        .InvokeAsync(envelope, context, next, cancellationToken));
            }

            builder.Use(next => (envelope, context, cancellationToken) =>
                scopedProvider.GetRequiredService<RetryClassifierMiddleware>()
                    .InvokeAsync(envelope, context, next, cancellationToken));

            return builder.Build(BuildTerminal<TEvent>(scopedProvider));
        };
    }

    public static IReadOnlyList<string> DescribePipelineShape(
        EdaConsumerPipelineOptions options,
        Type eventType)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(eventType);

        var shape = new List<string>(capacity: 4);
        if (options.UseInboxIdempotency) shape.Add(nameof(InboxIdempotencyMiddleware));
        if (options.UseMetrics) shape.Add(nameof(ConsumerObservabilityMiddleware));
        shape.Add(nameof(RetryClassifierMiddleware));
        shape.Add($"Terminal:Deserialize+Invoke<{eventType.Name}>");
        return shape;
    }
}
