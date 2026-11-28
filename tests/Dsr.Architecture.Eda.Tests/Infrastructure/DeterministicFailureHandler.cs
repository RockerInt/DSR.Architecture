namespace Dsr.Architecture.Eda.Tests.Infrastructure;

/// <summary>
/// Wraps an event handler with deterministic failure injection.
/// Per K.2.14: "if (callCount &lt; N) throw" — not random failure.
/// </summary>
internal sealed class DeterministicFailureHandler<TEvent> where TEvent : IDomainEvent
{
    private readonly Func<TEvent, CancellationToken, Task> _inner;
    private readonly int _failuresBeforeSuccess;
    private int _callCount;

    public int CallCount => _callCount;

    public DeterministicFailureHandler(
        Func<TEvent, CancellationToken, Task> innerHandler,
        int failuresBeforeSuccess)
    {
        _inner = innerHandler;
        _failuresBeforeSuccess = failuresBeforeSuccess;
    }

    public async Task HandleAsync(TEvent @event, CancellationToken cancellationToken)
    {
        var current = Interlocked.Increment(ref _callCount);

        if (current <= _failuresBeforeSuccess)
        {
            throw new TransientEventException(
                $"Deterministic failure {current}/{_failuresBeforeSuccess}");
        }

        await _inner(@event, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Represents a transient failure during event processing that should be retried.
/// </summary>
internal sealed class TransientEventException(string message) : Exception(message);

/// <summary>
/// Represents a permanent failure during event processing that should NOT be retried.
/// </summary>
internal sealed class PermanentEventException(string message) : Exception(message);
