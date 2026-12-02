using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Conformance.Eda.Tests.Infrastructure;

/// <summary>
/// Recording outbox stand-in (REL-072). Captures every envelope the bus enqueues so the test can observe what the bus
/// hands off. State is per instance (K.2.4, K.2.6); the test registers one instance as a singleton and the scoped
/// <see cref="IOutboxStore"/> registration forwards to it. The dispatcher side is not under test.
/// </summary>
internal sealed class RecordingOutbox : IOutboxStore
{
    private readonly List<EventEnvelope> _captured = [];

    public IReadOnlyList<EventEnvelope> Captured
    {
        get { lock (_captured) return [.. _captured]; }
    }

    public Task<Outcome> EnqueueAsync(EventEnvelope envelope, CancellationToken cancellationToken = default)
    {
        lock (_captured) _captured.Add(envelope);
        return Task.FromResult(Outcome.Success());
    }

    public Task<Outcome<IReadOnlyList<OutboxRecord>>> LeasePendingAsync(int batchSize, TimeSpan leaseDuration, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<Outcome> MarkSentAsync(Guid messageId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<Outcome> MarkFailedAsync(Guid messageId, string errorMessage, DateTime nextAttemptAtUtc, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<Outcome> MoveToDeadLetterAsync(Guid messageId, string errorMessage, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<Outcome<int>> PurgeProcessedAsync(DateTime olderThanUtc, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}
