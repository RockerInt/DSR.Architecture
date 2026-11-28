// Dsr.Architecture.Infrastructure.Caching/Resilience/RetryPolicy.cs
namespace Dsr.Architecture.Infrastructure.Caching.Resilience;

/// <summary>
/// Retry policy with exponential backoff and jitter for cache operations.
/// </summary>
public class RetryPolicy
{
    private readonly int _maxAttempts;
    private readonly TimeSpan _initialDelay;
    private readonly double _jitterFactor;

    public RetryPolicy(
        int maxAttempts,
        TimeSpan initialDelay,
        double jitterFactor = 0.3)
    {
        _maxAttempts = maxAttempts;
        _initialDelay = initialDelay;
        _jitterFactor = jitterFactor;
    }

    public async Task<T> ExecuteAsync<T>(
        Func<Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        Exception? lastException = null;

        for (int attempt = 0; attempt < _maxAttempts; attempt++)
        {
            try
            {
                return await operation().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                lastException = ex;
                if (attempt >= _maxAttempts - 1) break;

                var delay = CalculateDelay(attempt);
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }

        throw lastException ?? new InvalidOperationException("Retry loop completed without result or exception.");
    }

    private TimeSpan CalculateDelay(int attempt)
    {
        var backoff = _initialDelay.TotalMilliseconds * Math.Pow(2, attempt);
        var jitter = Random.Shared.NextDouble() * _jitterFactor * backoff;
        var delayMs = backoff + jitter;
        return TimeSpan.FromMilliseconds(Math.Min(delayMs, 30_000));
    }
}
