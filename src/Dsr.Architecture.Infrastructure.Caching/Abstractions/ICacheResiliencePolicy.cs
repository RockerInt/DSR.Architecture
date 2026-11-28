// Dsr.Architecture.Infrastructure.Caching/Abstractions/ICacheResiliencePolicy.cs
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Interface for cache resilience and fault tolerance.
/// Provides graceful degradation when cache providers fail.
/// </summary>
public interface ICacheResiliencePolicy
{
    /// <summary>
    /// Executes a cache operation with resilience (circuit breaker, retry, fallback).
    /// </summary>
    Task<T?> ExecuteAsync<T>(
        Func<Task<T>> operation,
        string? key = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes an action with resilience protection.
    /// </summary>
    Task ExecuteAsync(
        Func<Task> operation,
        string? key = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the current circuit breaker state.
    /// </summary>
    CircuitState GetCircuitState();

    /// <summary>
    /// Records a successful operation.
    /// </summary>
    void RecordSuccess();

    /// <summary>
    /// Records a failed operation.
    /// </summary>
    void RecordFailure(Exception exception);
}

/// <summary>
/// Circuit breaker states.
/// </summary>
public enum CircuitState
{
    /// <summary>
    /// Normal operation - allowing requests through.
    /// </summary>
    Closed,

    /// <summary>
    /// Failing fast - blocking requests to allow backend recovery.
    /// </summary>
    Open,

    /// <summary>
    /// Testing recovery - allowing limited requests to check if backend recovered.
    /// </summary>
    HalfOpen
}
