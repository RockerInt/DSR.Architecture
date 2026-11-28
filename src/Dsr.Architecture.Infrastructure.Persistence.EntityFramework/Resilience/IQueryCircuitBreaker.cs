namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Resilience;

/// <summary>
/// Guards the query pipeline against cascading failures when the database is degraded.
/// Implements the classic Closed → Open → Half-Open state machine.
/// </summary>
public interface IQueryCircuitBreaker
{
    /// <summary>Gets the current state of the circuit.</summary>
    CircuitBreakerState State { get; }

    /// <summary>
    /// Returns true when the circuit is closed or in half-open probe mode,
    /// meaning the caller may attempt to execute a query.
    /// </summary>
    bool IsAllowed();

    /// <summary>Records a successful query execution. May transition Open → Closed.</summary>
    void RecordSuccess();

    /// <summary>
    /// Records a failed query execution. Increments the failure counter
    /// and may transition Closed → Open when the threshold is exceeded.
    /// </summary>
    /// <param name="exception">The exception that caused the failure.</param>
    void RecordFailure(Exception exception);
}
