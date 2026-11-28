// Dsr.Architecture.Infrastructure.Caching/Abstractions/Models/CacheResilienceOptions.cs
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;

/// <summary>
/// Configuration options for cache resilience policies.
/// </summary>
public class CacheResilienceOptions
{
    /// <summary>
    /// Enable circuit breaker pattern.
    /// </summary>
    public bool EnableCircuitBreaker { get; set; } = true;

    /// <summary>
    /// Number of consecutive failures before opening the circuit.
    /// </summary>
    public int FailureThreshold { get; set; } = 5;

    /// <summary>
    /// Duration to keep the circuit open before testing recovery.
    /// </summary>
    public TimeSpan CircuitBreakDuration { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Number of consecutive successes required in half-open state to close the circuit.
    /// </summary>
    public int RecoveryThreshold { get; set; } = 2;

    /// <summary>
    /// Enable retry with exponential backoff.
    /// </summary>
    public bool EnableRetry { get; set; } = true;

    /// <summary>
    /// Maximum number of retry attempts.
    /// </summary>
    public int MaxRetryAttempts { get; set; } = 3;

    /// <summary>
    /// Initial delay before first retry.
    /// </summary>
    public TimeSpan RetryInitialDelay { get; set; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Jitter factor for retry delay (0.0 - 1.0).
    /// Prevents thundering herd on retries.
    /// </summary>
    public double RetryJitterFactor { get; set; } = 0.3;

    /// <summary>
    /// Enable fallback to memory cache when primary cache fails.
    /// </summary>
    public bool EnableMemoryFallback { get; set; } = true;

    /// <summary>
    /// Enable fallback to the factory function when all caches fail.
    /// </summary>
    public bool EnableFactoryFallback { get; set; } = true;

    /// <summary>
    /// Timeout for individual cache operations.
    /// </summary>
    public TimeSpan OperationTimeout { get; set; } = TimeSpan.FromSeconds(5);
}
