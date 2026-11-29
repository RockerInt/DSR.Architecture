namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

// ── FailureInjector<TException> ────────────────────────────────────────────
//
// Controlled, deterministic failure injection for resilience and distributed
// system tests (Section 5.6, K.2.14).
//
// Usage:
//   var injector = new FailureInjector<TimeoutException>(failUntilCall: 2);
//   // Calls 1-2 throw TimeoutException; call 3+ delegates to the operation.
//
// Constraints (from governance plan):
//   1. Failures are deterministic — no Random() in failure injection.
//   2. Failure type is explicit (specific exception, not base Exception).
//   3. Call count is tracked and assertable.
//   4. Injector is scoped to the test method (create per-test, never share).
//
// Cross-module: This file has zero dependencies on EF, Mongo, Dapper, or
// Caching types. Copy to any test project's Infrastructure/ directory.
// ───────────────────────────────────────────────────────────────────────────

/// <summary>
/// Injects a specific exception for the first N calls, then delegates to the
/// real operation. Thread-safe via <see cref="Interlocked"/>.
/// </summary>
/// <typeparam name="TException">
/// The exact exception type to throw. Must have a parameterless constructor.
/// Use specific types (<c>TimeoutException</c>, <c>IOException</c>), never
/// the base <c>Exception</c> class.
/// </typeparam>
internal sealed class FailureInjector<TException> where TException : Exception, new()
{
    private int _callCount;
    private readonly int _failUntilCall;

    /// <param name="failUntilCall">
    /// Number of calls that will fail. Call N+1 succeeds.
    /// Use <c>int.MaxValue</c> to always fail (circuit breaker testing).
    /// Use <c>0</c> to never fail (baseline comparison).
    /// </param>
    public FailureInjector(int failUntilCall) => _failUntilCall = failUntilCall;

    /// <summary>Total number of times any Wrap method has been invoked.</summary>
    public int CallCount => _callCount;

    /// <summary>True once the injector has exhausted its failure budget.</summary>
    public bool HasExhaustedFailures => _callCount > _failUntilCall;

    /// <summary>Wraps an async operation that returns a value.</summary>
    public async Task<T> WrapAsync<T>(Func<Task<T>> operation)
    {
        if (Interlocked.Increment(ref _callCount) <= _failUntilCall)
            throw new TException();
        return await operation().ConfigureAwait(false);
    }

    /// <summary>Wraps an async void operation.</summary>
    public async Task WrapAsync(Func<Task> operation)
    {
        if (Interlocked.Increment(ref _callCount) <= _failUntilCall)
            throw new TException();
        await operation().ConfigureAwait(false);
    }

    /// <summary>Wraps a synchronous operation that returns a value.</summary>
    public T Wrap<T>(Func<T> operation)
    {
        if (Interlocked.Increment(ref _callCount) <= _failUntilCall)
            throw new TException();
        return operation();
    }

    /// <summary>Wraps a synchronous void operation.</summary>
    public void Wrap(Action operation)
    {
        if (Interlocked.Increment(ref _callCount) <= _failUntilCall)
            throw new TException();
        operation();
    }
}

// ── PatternFailureInjector<TException> ─────────────────────────────────────

/// <summary>
/// Injects failures based on a deterministic boolean pattern. The pattern
/// cycles when exhausted, enabling infinite-duration tests.
///
/// <code>
/// // Fail calls 1, 3; succeed calls 2, 4; then cycle repeats
/// var injector = new PatternFailureInjector&lt;IOException&gt;([true, false, true, false]);
/// </code>
/// </summary>
/// <typeparam name="TException">
/// The exact exception type to throw. Must have a parameterless constructor.
/// </typeparam>
internal sealed class PatternFailureInjector<TException> where TException : Exception, new()
{
    private int _callCount;
    private readonly bool[] _pattern;

    /// <param name="pattern">
    /// Deterministic failure pattern. <c>true</c> = throw, <c>false</c> = delegate.
    /// Cycles when exhausted. Must not be empty.
    /// </param>
    public PatternFailureInjector(bool[] pattern)
    {
        if (pattern.Length == 0)
            throw new ArgumentException("Pattern must contain at least one element.", nameof(pattern));
        _pattern = pattern;
    }

    /// <summary>Total number of times any Wrap method has been invoked.</summary>
    public int CallCount => _callCount;

    /// <summary>Wraps an async operation that returns a value.</summary>
    public async Task<T> WrapAsync<T>(Func<Task<T>> operation)
    {
        var index = Interlocked.Increment(ref _callCount) - 1;
        if (_pattern[index % _pattern.Length])
            throw new TException();
        return await operation().ConfigureAwait(false);
    }

    /// <summary>Wraps an async void operation.</summary>
    public async Task WrapAsync(Func<Task> operation)
    {
        var index = Interlocked.Increment(ref _callCount) - 1;
        if (_pattern[index % _pattern.Length])
            throw new TException();
        await operation().ConfigureAwait(false);
    }

    /// <summary>Wraps a synchronous operation that returns a value.</summary>
    public T Wrap<T>(Func<T> operation)
    {
        var index = Interlocked.Increment(ref _callCount) - 1;
        if (_pattern[index % _pattern.Length])
            throw new TException();
        return operation();
    }

    /// <summary>Wraps a synchronous void operation.</summary>
    public void Wrap(Action operation)
    {
        var index = Interlocked.Increment(ref _callCount) - 1;
        if (_pattern[index % _pattern.Length])
            throw new TException();
        operation();
    }
}

// ── ConvergenceAwaiter ─────────────────────────────────────────────────────

/// <summary>
/// Bounded polling utility for eventual consistency tests (K.2.15).
///
/// Polls a probe function at a fixed interval until a predicate is satisfied
/// or a timeout is reached. On timeout, throws <see cref="ConvergenceTimeoutException"/>
/// with a diagnostic message including the final observed state.
///
/// <b>Canonical pattern (Section 3.8):</b>
/// <code>
/// var order = await ConvergenceAwaiter.WaitForAsync(
///     probe: () => repo.GetByIdAsync(orderId),
///     predicate: o => o.Status == "Shipped",
///     interval: TimeSpan.FromMilliseconds(100),
///     timeout: TimeSpan.FromSeconds(10),
///     diagnosticFormatter: o => $"Status={o.Status}, Expected=Shipped");
/// </code>
///
/// <b>Anti-patterns (rejected by testing/eda):</b>
/// <list type="bullet">
///   <item><c>await Task.Delay(5000);</c> followed by single assertion</item>
///   <item>Polling without a timeout bound</item>
///   <item>Polling without diagnostic message on failure</item>
/// </list>
/// </summary>
internal static class ConvergenceAwaiter
{
    /// <summary>
    /// Polls <paramref name="probe"/> at <paramref name="interval"/> until
    /// <paramref name="predicate"/> returns <c>true</c>, or <paramref name="timeout"/> elapses.
    /// </summary>
    /// <returns>The probe result that satisfied the predicate.</returns>
    /// <exception cref="ConvergenceTimeoutException">
    /// Thrown when the predicate is not satisfied within the timeout. Includes
    /// the diagnostic message formatted from the last observed state.
    /// </exception>
    public static async Task<T> WaitForAsync<T>(
        Func<Task<T>> probe,
        Func<T, bool> predicate,
        TimeSpan? interval = null,
        TimeSpan? timeout = null,
        Func<T, string>? diagnosticFormatter = null)
    {
        var pollInterval = interval ?? TimeSpan.FromMilliseconds(100);
        var maxTimeout = timeout ?? TimeSpan.FromSeconds(10);

        using var cts = new CancellationTokenSource(maxTimeout);
        T lastResult = default!;

        while (!cts.IsCancellationRequested)
        {
            lastResult = await probe().ConfigureAwait(false);
            if (predicate(lastResult))
                return lastResult;

            try
            {
                await Task.Delay(pollInterval, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        // Final probe for best-effort diagnostics
        Exception? finalProbeFailure = null;
        try { lastResult = await probe().ConfigureAwait(false); }
        catch (Exception ex) { finalProbeFailure = ex; /* best-effort — don't mask the timeout */ }

        var diagnostic = diagnosticFormatter?.Invoke(lastResult)
            ?? $"Final state: {lastResult}";
        if (finalProbeFailure is not null)
            diagnostic += $" Final probe failed with {finalProbeFailure.GetType().Name}: {finalProbeFailure.Message}";
        var seconds = maxTimeout.TotalSeconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
        throw new ConvergenceTimeoutException(
            $"Convergence not reached within {seconds}s. {diagnostic}");
    }

    /// <summary>
    /// Simplified overload: polls a boolean-returning probe until it returns <c>true</c>.
    /// </summary>
    public static async Task WaitForAsync(
        Func<Task<bool>> probe,
        TimeSpan? interval = null,
        TimeSpan? timeout = null,
        string? diagnosticMessage = null)
    {
        await WaitForAsync(
            probe,
            static result => result,
            interval,
            timeout,
            _ => diagnosticMessage ?? "Predicate never became true").ConfigureAwait(false);
    }
}

// ── ConvergenceTimeoutException ────────────────────────────────────────────

/// <summary>
/// Thrown by <see cref="ConvergenceAwaiter"/> when bounded polling times out.
/// Carries diagnostic context about the final observed state.
/// </summary>
internal sealed class ConvergenceTimeoutException(string message) : Exception(message);
