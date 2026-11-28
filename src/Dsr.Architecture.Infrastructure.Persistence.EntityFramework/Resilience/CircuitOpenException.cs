namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Resilience;

/// <summary>
/// Thrown when a query is rejected because the <see cref="IQueryCircuitBreaker"/>
/// is in the <see cref="CircuitBreakerState.Open"/> state.
/// Callers should catch this and return a graceful degraded response rather
/// than propagating it to end users.
/// </summary>
public sealed class CircuitOpenException : Exception
{
    public CircuitOpenException(string message) : base(message) { }
    public CircuitOpenException(string message, Exception inner) : base(message, inner) { }
}
