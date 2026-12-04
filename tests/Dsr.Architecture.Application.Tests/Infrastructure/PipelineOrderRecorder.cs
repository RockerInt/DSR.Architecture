using System.Collections.Concurrent;
using FluentValidation;
using Microsoft.Extensions.Logging;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Infrastructure;

/// <summary>
/// Records what each pipeline seam observes, in order. One instance exists per
/// test container (K.2.4: never shared between tests). It is a singleton inside
/// that container, because the metrics sink and the logger provider are
/// singletons and the container validates scopes; no static state is used (K.2.6).
/// </summary>
internal sealed class PipelineOrderRecorder
{
    private readonly ConcurrentQueue<RecordedEvent> _events = new();
    private int _activeTransactions;

    public IReadOnlyList<RecordedEvent> Events => [.. _events];

    public IReadOnlyList<string> Names => [.. _events.Select(e => e.Name)];

    /// <summary>The token the handler received, for propagation assertions.</summary>
    public CancellationToken HandlerToken { get; set; }

    public bool TransactionActive => Volatile.Read(ref _activeTransactions) > 0;

    public void Record(string name) => _events.Enqueue(new RecordedEvent(name, TransactionActive));

    public void EnterTransaction()
    {
        Record("Transaction:begin");
        Interlocked.Increment(ref _activeTransactions);
    }

    public void ExitTransaction()
    {
        Interlocked.Decrement(ref _activeTransactions);
        Record("Transaction:end");
    }
}

internal readonly record struct RecordedEvent(string Name, bool InTransaction);

internal sealed record ProbeDomainEvent(EventMetadata Metadata) : DomainEvent(Metadata);

internal sealed class RecordingValidator<T>(PipelineOrderRecorder recorder) : AbstractValidator<T>
{
    public override Task<FluentValidation.Results.ValidationResult> ValidateAsync(
        ValidationContext<T> context,
        CancellationToken cancellation = default)
    {
        recorder.Record("Validation");
        return Task.FromResult(new FluentValidation.Results.ValidationResult());
    }
}

internal sealed class RecordingAuthorizer<T>(PipelineOrderRecorder recorder) : IUseCaseAuthorizer<T>
{
    public Task<Outcome> AuthorizeAsync(T request, CancellationToken cancellationToken)
    {
        recorder.Record("Authorization");
        return Task.FromResult(Outcome.Success());
    }
}

internal sealed class RecordingMetricsSink(PipelineOrderRecorder recorder) : IUseCaseMetrics
{
    public List<bool> Successes { get; } = [];

    public void RecordExecution(string useCaseName, IResult result, long elapsedMilliseconds)
    {
        recorder.Record("Metrics");
        lock (Successes) Successes.Add(result.IsSuccess);
    }
}

internal sealed class RecordingIdempotencyStore(PipelineOrderRecorder recorder) : IIdempotencyStore
{
    public Task<IIdempotencyReservation> TryBeginAsync(
        string key, TimeSpan? ttl, CancellationToken cancellationToken = default)
    {
        recorder.Record("Idempotency:begin");
        return Task.FromResult<IIdempotencyReservation>(new RecordingReservation(key, recorder));
    }

    private sealed class RecordingReservation(string key, PipelineOrderRecorder recorder) : IIdempotencyReservation
    {
        public string Key { get; } = key;
        public bool IsOwner => true;
        public IResult? Existing => null;

        public Task CompleteAsync(IResult result, CancellationToken cancellationToken = default)
        {
            recorder.Record("Idempotency:complete");
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>Recording unit of work that exposes whether <c>ExecuteInTransactionAsync</c> is active.</summary>
internal sealed class RecordingUnitOfWork(PipelineOrderRecorder recorder) : ITransactionalUnitOfWork
{
    public async Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
    {
        recorder.EnterTransaction();
        try
        {
            await operation(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            recorder.ExitTransaction();
        }
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);

    public void Dispose()
    {
    }
}

internal sealed class RecordingDomainEventCollector : IDomainEventCollector
{
    private readonly List<IDomainEvent> _pending = [];

    public IReadOnlyCollection<IDomainEvent> Pending => _pending;
    public void Collect(IDomainEvent domainEvent) => _pending.Add(domainEvent);
    public void Clear() => _pending.Clear();
}

internal sealed class RecordingDomainEventDispatcher(PipelineOrderRecorder recorder) : Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher
{
    public Task DispatchAsync(IReadOnlyCollection<IDomainEvent> events, CancellationToken cancellationToken = default)
    {
        recorder.Record("DomainEventDispatch");
        return Task.CompletedTask;
    }
}

/// <summary>Maps the LoggingBehavior entry, exit and failure log lines to recorder events.</summary>
internal sealed class RecordingLoggerProvider(PipelineOrderRecorder recorder) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) =>
        categoryName.Contains("LoggingBehavior", StringComparison.Ordinal)
            ? new RecordingLogger(recorder)
            : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

    public void Dispose()
    {
    }

    private sealed class RecordingLogger(PipelineOrderRecorder recorder) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);
            if (message.StartsWith("→", StringComparison.Ordinal)) recorder.Record("Logging:begin");
            else if (message.StartsWith("←", StringComparison.Ordinal)) recorder.Record("Logging:end");
            else if (message.StartsWith("✕", StringComparison.Ordinal)) recorder.Record("Logging:threw");
        }
    }
}
