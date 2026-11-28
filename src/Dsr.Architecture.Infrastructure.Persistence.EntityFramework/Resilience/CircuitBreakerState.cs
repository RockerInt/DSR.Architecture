namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Resilience;

/// <summary>
/// Represents the state of the query circuit breaker.
/// </summary>
public enum CircuitBreakerState
{
    /// <summary>Normal operation — queries are forwarded to the database.</summary>
    Closed,

    /// <summary>Fault threshold exceeded — queries fail fast without hitting the database.</summary>
    Open,

    /// <summary>Recovery probe phase — one probe query is allowed through to test health.</summary>
    HalfOpen
}
