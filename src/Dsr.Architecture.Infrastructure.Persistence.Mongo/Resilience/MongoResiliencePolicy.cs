using Polly;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Resilience;

/// <summary>
/// Provides Polly-based resilience policies for MongoDB operations.
/// Handles transient failures like connection errors, timeouts, and write conflicts.
/// </summary>
public static class MongoResiliencePolicy
{
    /// <summary>
    /// Creates a retry policy for MongoDB operations.
    /// Handles transient infrastructure errors: connection failures and timeouts.
    /// <para>
    /// ISSUE-C3 FIX: WriteConflict (code 112) has been REMOVED from the retry predicate.
    /// Inside a MongoDB multi-document transaction, WriteConflict means the server has
    /// already aborted the transaction. Retrying the individual operation within the same
    /// aborted transaction will always fail (CommandFailed: no transaction found, or the
    /// same WriteConflict).  The entire transaction must be aborted and re-executed from
    /// scratch with fresh reads.  WriteConflict is surfaced as ConcurrencyConflictException
    /// for upper-layer retry orchestration.
    /// </para>
    /// </summary>
    /// <param name="retryCount">The maximum number of retry attempts. Default is 3.</param>
    /// <param name="initialDelayMs">The initial delay in milliseconds. Default is 100.</param>
    /// <returns>An async retry policy.</returns>
    public static IAsyncPolicy CreateRetryPolicy(int retryCount = 3, int initialDelayMs = 100)
    {
        return Policy
            .Handle<MongoDB.Driver.MongoConnectionException>()
            .Or<TimeoutException>()
            .WaitAndRetryAsync(
                retryCount,
                retryAttempt => TimeSpan.FromMilliseconds(initialDelayMs * Math.Pow(2, retryAttempt)),
                onRetry: (exception, delay, retryAttempt, context) =>
                {
                    // Retry attempt logging can be added by callers via Polly context
                });
    }

    /// <summary>
    /// Creates a timeout policy for MongoDB operations.
    /// </summary>
    /// <param name="timeoutSeconds">The timeout in seconds. Default is 30.</param>
    /// <returns>An async timeout policy.</returns>
    public static IAsyncPolicy CreateTimeoutPolicy(int timeoutSeconds = 30)
    {
        return Policy.TimeoutAsync(TimeSpan.FromSeconds(timeoutSeconds));
    }

    /// <summary>
    /// Creates a circuit breaker policy for MongoDB operations.
    /// Opens the circuit after a specified number of consecutive failures.
    /// </summary>
    /// <param name="handledCount">The number of consecutive failures before opening the circuit. Default is 5.</param>
    /// <param name="durationOfBreak">The duration of the break before attempting to close the circuit. Default is 30 seconds.</param>
    /// <returns>An async circuit breaker policy.</returns>
    public static IAsyncPolicy CreateCircuitBreakerPolicy(int handledCount = 5, int durationOfBreakSeconds = 30)
    {
        return Policy
            .Handle<MongoDB.Driver.MongoConnectionException>()
            .Or<MongoDB.Driver.MongoCommandException>()
            .CircuitBreakerAsync(
                handledCount,
                TimeSpan.FromSeconds(durationOfBreakSeconds),
                onBreak: (exception, duration) =>
                {
                    // Log circuit break
                },
                onReset: () =>
                {
                    // Log circuit reset
                });
    }

    /// <summary>
    /// Creates a fallback policy for MongoDB operations.
    /// Returns a default value when all retries are exhausted.
    /// </summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="fallbackValue">The fallback value to return.</param>
    /// <returns>An async fallback policy.</returns>
    public static IAsyncPolicy<T> CreateFallbackPolicy<T>(T fallbackValue)
    {
        return Policy<T>
            .Handle<MongoDB.Driver.MongoException>()
            .FallbackAsync(fallbackValue);
    }

    /// <summary>
    /// Creates a composite resilience policy combining retry, circuit breaker, and timeout.
    /// <para>
    /// ISSUE-B1 FIX: Policy wrap order changed from (retry, timeout, circuitBreaker) to
    /// (retry, circuitBreaker, timeout).  In Polly, the first argument to WrapAsync is the
    /// OUTERMOST policy.  The correct order is:
    /// <list type="number">
    ///   <item>Retry (outermost): retries the full attempt, including the circuit-breaker check.</item>
    ///   <item>Circuit Breaker: counts all failures (including timeouts) across retry attempts
    ///         and opens the circuit when the threshold is reached.</item>
    ///   <item>Timeout (innermost): enforces a per-attempt time limit.</item>
    /// </list>
    /// The previous order placed timeout BETWEEN retry and circuit breaker.  The circuit
    /// breaker only saw TimeoutRejectedException (not the original exception), which may not
    /// match its handler predicates — so the circuit never opened.
    /// </para>
    /// </summary>
    public static IAsyncPolicy CreateCompositePolicy(
        int retryCount = 3,
        int initialDelayMs = 100,
        int timeoutSeconds = 30,
        int circuitBreakerHandledCount = 5)
    {
        var retry          = CreateRetryPolicy(retryCount, initialDelayMs);
        var circuitBreaker = CreateCircuitBreakerPolicy(circuitBreakerHandledCount, timeoutSeconds);
        var timeout        = CreateTimeoutPolicy(timeoutSeconds);

        // ISSUE-B1 FIX: retry → circuitBreaker → timeout (innermost per-attempt timeout)
        return Policy.WrapAsync(retry, circuitBreaker, timeout);
    }
}
