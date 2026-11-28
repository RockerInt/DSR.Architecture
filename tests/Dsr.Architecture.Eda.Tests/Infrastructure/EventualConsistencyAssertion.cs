using System.Diagnostics;

namespace Dsr.Architecture.Eda.Tests.Infrastructure;

/// <summary>
/// Bounded polling helper for eventual consistency tests.
/// Per K.2.15: poll with predicate until true or timeout, fail with diagnostic message.
/// Never Task.Delay(N) + single check.
/// </summary>
internal static class EventualConsistencyAssertion
{
    public static async Task<T> WaitForConvergenceAsync<T>(
        Func<Task<T>> query,
        Func<T, bool> predicate,
        TimeSpan? pollInterval = null,
        TimeSpan? timeout = null,
        Func<T, string>? diagnosticFormatter = null,
        CancellationToken cancellationToken = default)
    {
        var interval = pollInterval ?? TimeSpan.FromMilliseconds(50);
        var maxWait = timeout ?? TimeSpan.FromSeconds(5);
        var sw = Stopwatch.StartNew();
        var pollCount = 0;
        T lastResult = default!;

        while (sw.Elapsed < maxWait)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lastResult = await query().ConfigureAwait(false);
            pollCount++;

            if (predicate(lastResult))
                return lastResult;

            await Task.Delay(interval, cancellationToken).ConfigureAwait(false);
        }

        // Final attempt after timeout
        lastResult = await query().ConfigureAwait(false);
        pollCount++;

        if (predicate(lastResult))
            return lastResult;

        var diagnostic = diagnosticFormatter?.Invoke(lastResult)
            ?? $"Current state: {lastResult}";

        throw new TimeoutException(
            $"Convergence not reached after {maxWait.TotalSeconds:F1}s ({pollCount} polls). {diagnostic}");
    }

    public static async Task WaitForConvergenceAsync(
        Func<Task<bool>> predicate,
        TimeSpan? pollInterval = null,
        TimeSpan? timeout = null,
        string? diagnosticMessage = null,
        CancellationToken cancellationToken = default)
    {
        await WaitForConvergenceAsync(
            predicate,
            result => result,
            pollInterval,
            timeout,
            _ => diagnosticMessage ?? "Predicate not satisfied",
            cancellationToken).ConfigureAwait(false);
    }
}
