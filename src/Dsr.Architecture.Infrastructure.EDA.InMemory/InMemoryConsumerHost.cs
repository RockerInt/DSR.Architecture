using System.Diagnostics;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.EDA.InMemory;

/// <summary>
/// In-memory implementation of <see cref="IConsumerHost"/>. Spawns one
/// worker task per <see cref="ConsumerRegistration"/> resolved from the
/// composition-time <see cref="IConsumerRegistry"/>. Each worker reads the
/// broker's per-topic channel, creates a per-envelope service scope, and
/// invokes the registration's pipeline factory inside that scope. Implements
/// <see cref="IHostedService"/> so the .NET host auto-manages its
/// lifecycle. Test-only — never use in production.
/// </summary>
internal sealed partial class InMemoryConsumerHost : IConsumerHost, IHostedService
{
    private readonly string _busName;
    private readonly InMemoryBroker _broker;
    private readonly IConsumerRegistry _registry;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConsumerDispositionResolver _dispositionResolver;
    private readonly ILogger<InMemoryConsumerHost> _logger;
    private readonly TimeProvider _timeProvider;
    private CancellationTokenSource? _stoppingCts;
    private Task? _runTask;

    public InMemoryConsumerHost(
        string busName,
        InMemoryBroker broker,
        IConsumerRegistry registry,
        IServiceScopeFactory scopeFactory,
        IConsumerDispositionResolver dispositionResolver,
        ILogger<InMemoryConsumerHost> logger,
        TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(busName);
        ArgumentNullException.ThrowIfNull(broker);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(dispositionResolver);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _busName = busName;
        _broker = broker;
        _registry = registry;
        _scopeFactory = scopeFactory;
        _dispositionResolver = dispositionResolver;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    public string ProviderName => "inmemory";

    public string BusName => _busName;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_runTask is not null) return Task.CompletedTask;

        _stoppingCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // Snapshot — composition-time registry is sealed at host start.
        var registrations = _registry.Registrations;
        var workers = registrations
            .Select(reg => RunRegistrationAsync(reg, _stoppingCts.Token))
            .ToArray();
        _runTask = workers.Length == 0
            ? Task.CompletedTask
            : Task.WhenAll(workers);

        LogStarted(_logger, _busName, registrations.Count);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_stoppingCts is null || _runTask is null) return;

        try
        {
            _stoppingCts.Cancel();
        }
        catch (ObjectDisposedException) { /* already stopped */ }

        try
        {
            await _runTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown.
        }

        _stoppingCts.Dispose();
        _stoppingCts = null;
        _runTask = null;

        LogStopped(_logger, _busName);
    }

    private async Task RunRegistrationAsync(
        ConsumerRegistration registration,
        CancellationToken cancellationToken)
    {
        var reader = _broker.ReaderFor(registration.Topic);
        try
        {
            await foreach (var envelope in reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                // MessageType filter: a topic may carry multiple event types
                // (Kafka shared-topic pattern). The in-memory broker is
                // single-topic-single-channel, but the filter is cheap and
                // makes the host robust to future shared-topic configs.
                if (!string.Equals(envelope.Headers.MessageType, registration.MessageType,
                        StringComparison.Ordinal))
                {
                    continue;
                }

                using var scope = _scopeFactory.CreateScope();
                var pipeline = registration.PipelineFactory(scope.ServiceProvider);
                var context = new ConsumerContext(
                    ConsumerName: registration.ConsumerName,
                    BusName: _busName,
                    DeliveryAttempt: 1,
                    DequeuedAtUtc: _timeProvider.GetUtcNow().UtcDateTime,
                    Activity: Activity.Current);

                try
                {
                    var result = await pipeline(envelope, context, cancellationToken).ConfigureAwait(false);
                    var disposition = _dispositionResolver.Resolve(envelope, result);

                    // InMemory has no broker-side ack/nack/DLQ primitive; the
                    // disposition drives log severity so ops can distinguish
                    // transient retries from terminal failures. Production
                    // transports (Step 45) translate the same enum into their
                    // native commit/nack/DLQ-publish APIs.
                    switch (disposition)
                    {
                        case ConsumerDisposition.Ack:
                            // Success path — already counted by ConsumerObservabilityMiddleware.
                            break;
                        case ConsumerDisposition.Retry:
                        {
                            var resultErrorCount = result.Errors?.Count ?? 0;
                            LogHandlerRetry(_logger, registration.Topic, registration.ConsumerName,
                                (resultErrorCount > 0 ? result.Errors![0].Message : "unknown"));
                            break;
                        }
                        case ConsumerDisposition.DeadLetter:
                        {
                            var resultErrorCount = result.Errors?.Count ?? 0;
                            LogHandlerDeadLetter(_logger, registration.Topic, registration.ConsumerName,
                                (resultErrorCount > 0 ? result.Errors![0].Message : "unknown"));
                            break;
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogHandlerException(_logger, ex, registration.Topic, registration.ConsumerName);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown path.
        }
    }

    [LoggerMessage(EventId = 200, Level = LogLevel.Information,
        Message = "EDA[{busName}] InMemory host started with {count} consumer registrations")]
    private static partial void LogStarted(ILogger logger, string busName, int count);

    [LoggerMessage(EventId = 201, Level = LogLevel.Information,
        Message = "EDA[{busName}] InMemory host stopped")]
    private static partial void LogStopped(ILogger logger, string busName);

    [LoggerMessage(EventId = 202, Level = LogLevel.Warning,
        Message = "EDA InMemory handler RETRY disposition for {topic}/{consumer}: {reason}")]
    private static partial void LogHandlerRetry(
        ILogger logger, string topic, string consumer, string reason);

    [LoggerMessage(EventId = 203, Level = LogLevel.Error,
        Message = "EDA InMemory handler DEADLETTER disposition for {topic}/{consumer}: {reason}")]
    private static partial void LogHandlerDeadLetter(
        ILogger logger, string topic, string consumer, string reason);

    [LoggerMessage(EventId = 204, Level = LogLevel.Error,
        Message = "EDA InMemory handler exception for {topic}/{consumer}")]
    private static partial void LogHandlerException(
        ILogger logger, Exception exception, string topic, string consumer);
}
