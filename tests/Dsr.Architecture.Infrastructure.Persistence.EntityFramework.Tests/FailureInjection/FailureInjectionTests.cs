using System.Diagnostics;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.FailureInjection;

// ════════════════════════════════════════════════════════════════════════════
// FailureInjectorTests — Unit tests for the core injection types
// ════════════════════════════════════════════════════════════════════════════

/// <summary>
/// Validates <see cref="FailureInjector{TException}"/> and
/// <see cref="PatternFailureInjector{TException}"/> invariants (Section 5.6).
///
/// All tests are deterministic and self-contained — no database or Docker required.
/// </summary>
[Trait("Category", "Unit")]
[Trait("Category", "FailureInjection")]
public sealed class FailureInjectorTests
{
    // ── FailureInjector<TException>: count-based ─────────────────────────

    [Fact]
    public async Task WrapAsync_ShouldThrow_UntilFailureCountExhausted()
    {
        var injector = new FailureInjector<TimeoutException>(failUntilCall: 3);

        // Calls 1-3: should throw
        for (var i = 0; i < 3; i++)
        {
            var act = () => injector.WrapAsync(async () => 42);
            await act.Should().ThrowAsync<TimeoutException>();
        }

        // Call 4: should succeed
        var result = await injector.WrapAsync(async () => 42);
        result.Should().Be(42);
        injector.CallCount.Should().Be(4);
    }

    [Fact]
    public async Task WrapAsync_Void_ShouldThrow_UntilFailureCountExhausted()
    {
        var injector = new FailureInjector<InvalidOperationException>(failUntilCall: 2);
        var sideEffect = 0;

        // Calls 1-2: should throw, side effect not executed
        for (var i = 0; i < 2; i++)
        {
            var act = () => injector.WrapAsync(async () => { sideEffect++; });
            await act.Should().ThrowAsync<InvalidOperationException>();
        }

        sideEffect.Should().Be(0, "operation should not execute during failure window");

        // Call 3: should succeed
        await injector.WrapAsync(async () => { sideEffect++; });
        sideEffect.Should().Be(1);
    }

    [Fact]
    public void Wrap_Sync_ShouldThrow_UntilFailureCountExhausted()
    {
        var injector = new FailureInjector<ArithmeticException>(failUntilCall: 1);

        // Call 1: throw
        var act = () => injector.Wrap(() => "ok");
        act.Should().Throw<ArithmeticException>();

        // Call 2: succeed
        var result = injector.Wrap(() => "ok");
        result.Should().Be("ok");
    }

    [Fact]
    public void Wrap_VoidSync_ShouldThrow_UntilFailureCountExhausted()
    {
        var injector = new FailureInjector<IOException>(failUntilCall: 1);
        var executed = false;

        var act = () => injector.Wrap(() => { executed = true; });
        act.Should().Throw<IOException>();
        executed.Should().BeFalse();

        injector.Wrap(() => { executed = true; });
        executed.Should().BeTrue();
    }

    [Fact]
    public async Task AlwaysFail_ShouldThrow_OnEveryCall()
    {
        var injector = new FailureInjector<TimeoutException>(failUntilCall: int.MaxValue);

        for (var i = 0; i < 10; i++)
        {
            var act = () => injector.WrapAsync(async () => 0);
            await act.Should().ThrowAsync<TimeoutException>();
        }

        injector.CallCount.Should().Be(10);
        injector.HasExhaustedFailures.Should().BeFalse();
    }

    [Fact]
    public async Task NeverFail_ShouldSucceed_OnFirstCall()
    {
        var injector = new FailureInjector<TimeoutException>(failUntilCall: 0);

        var result = await injector.WrapAsync(async () => 99);
        result.Should().Be(99);
        injector.CallCount.Should().Be(1);
        injector.HasExhaustedFailures.Should().BeTrue();
    }

    [Fact]
    public async Task HasExhaustedFailures_ShouldTransition_AfterFailureBudget()
    {
        var injector = new FailureInjector<IOException>(failUntilCall: 2);

        injector.HasExhaustedFailures.Should().BeFalse();

        // Consume failure budget
        try { await injector.WrapAsync(async () => 0); } catch { }
        injector.HasExhaustedFailures.Should().BeFalse();

        try { await injector.WrapAsync(async () => 0); } catch { }
        injector.HasExhaustedFailures.Should().BeFalse();

        // Call 3 exhausts the budget
        await injector.WrapAsync(async () => 0);
        injector.HasExhaustedFailures.Should().BeTrue();
    }

    [Fact]
    public async Task ThreadSafety_ShouldHandleConcurrentCalls()
    {
        var injector = new FailureInjector<InvalidOperationException>(failUntilCall: 50);
        var successCount = 0;
        var failureCount = 0;

        var tasks = Enumerable.Range(0, 100).Select(async _ =>
        {
            try
            {
                await injector.WrapAsync(async () => 1);
                Interlocked.Increment(ref successCount);
            }
            catch (InvalidOperationException)
            {
                Interlocked.Increment(ref failureCount);
            }
        });

        await Task.WhenAll(tasks);

        injector.CallCount.Should().Be(100);
        failureCount.Should().Be(50);
        successCount.Should().Be(50);
    }

    // ── PatternFailureInjector<TException> ───────────────────────────────

    [Fact]
    public async Task Pattern_ShouldFollowExactSequence()
    {
        // Pattern: fail, succeed, fail, succeed
        var injector = new PatternFailureInjector<IOException>([true, false, true, false]);
        var results = new List<bool>(); // true = succeeded

        for (var i = 0; i < 4; i++)
        {
            try
            {
                await injector.WrapAsync(async () => 1);
                results.Add(true);
            }
            catch (IOException)
            {
                results.Add(false);
            }
        }

        results.Should().Equal([false, true, false, true]);
        injector.CallCount.Should().Be(4);
    }

    [Fact]
    public async Task Pattern_ShouldCycle_WhenExhausted()
    {
        // Pattern: fail, succeed — cycles
        var injector = new PatternFailureInjector<IOException>([true, false]);
        var results = new List<bool>();

        for (var i = 0; i < 6; i++)
        {
            try
            {
                await injector.WrapAsync(async () => 1);
                results.Add(true);
            }
            catch (IOException)
            {
                results.Add(false);
            }
        }

        // 3 full cycles of [fail, succeed]
        results.Should().Equal([false, true, false, true, false, true]);
    }

    [Fact]
    public void Pattern_AllFalse_ShouldNeverFail()
    {
        var injector = new PatternFailureInjector<IOException>([false, false, false]);

        for (var i = 0; i < 9; i++)
        {
            var result = injector.Wrap(() => i);
            result.Should().Be(i);
        }

        injector.CallCount.Should().Be(9);
    }

    [Fact]
    public void Pattern_EmptyArray_ShouldThrowOnConstruction()
    {
        var act = () => new PatternFailureInjector<IOException>([]);
        act.Should().Throw<ArgumentException>()
            .WithParameterName("pattern");
    }

    [Fact]
    public void Pattern_Sync_ShouldFollowSequence()
    {
        var injector = new PatternFailureInjector<ArithmeticException>([false, true, false]);
        var executed = new List<int>();

        // Call 1: succeed (pattern[0] = false)
        injector.Wrap(() => { executed.Add(1); });
        // Call 2: throw (pattern[1] = true)
        var act = () => injector.Wrap(() => { executed.Add(2); });
        act.Should().Throw<ArithmeticException>();
        // Call 3: succeed (pattern[2] = false)
        injector.Wrap(() => { executed.Add(3); });

        executed.Should().Equal([1, 3]);
    }
}

// ════════════════════════════════════════════════════════════════════════════
// ResilienceScenarioTests — Retry, timeout, and convergence scenarios
// ════════════════════════════════════════════════════════════════════════════

/// <summary>
/// Demonstrates the canonical patterns for retry, timeout, and eventual
/// consistency testing using the failure injection system.
///
/// These scenarios are self-contained reference implementations that
/// other test modules (Mongo, Dapper, Caching, EDA) should follow.
///
/// <b>Governance references:</b>
/// <list type="bullet">
///   <item>K.2.14 — Retry tests with deterministic failure injection</item>
///   <item>K.2.15 — Eventual consistency with bounded polling</item>
///   <item>Section 3.8 — EDA testing canonical patterns</item>
///   <item>Section 5.6 — Failure injection system constraints</item>
/// </list>
/// </summary>
[Trait("Category", "Unit")]
[Trait("Category", "FailureInjection")]
public sealed class ResilienceScenarioTests
{
    // ── Retry scenarios (K.2.14) ─────────────────────────────────────────

    /// <summary>
    /// Canonical retry pattern: operation fails transiently, retries succeed.
    /// Validates call count, retry count, and final result.
    /// </summary>
    [Theory]
    [InlineData(0, 3, true, 1)]   // No failures → succeed on first call
    [InlineData(2, 3, true, 3)]   // 2 failures → succeed on 3rd call
    [InlineData(3, 3, true, 4)]   // 3 failures → succeed on 4th call (within budget)
    [InlineData(5, 3, false, 4)]  // 5 failures → exhaust 4 attempts, fail
    public async Task Retry_WithFailureInjector_ShouldMatchExpectedOutcome(
        int failCount, int maxRetries, bool shouldSucceed, int expectedCalls)
    {
        var injector = new FailureInjector<TimeoutException>(failUntilCall: failCount);
        var (success, result) = await RetryAsync(
            () => injector.WrapAsync(async () => 42),
            maxRetries);

        success.Should().Be(shouldSucceed);
        if (shouldSucceed) result.Should().Be(42);
        injector.CallCount.Should().Be(expectedCalls);
    }

    /// <summary>
    /// Retry with exponential backoff pattern. Validates that the retry
    /// mechanism invokes the operation the correct number of times and
    /// respects the backoff schedule.
    /// </summary>
    [Fact]
    public async Task Retry_WithExponentialBackoff_ShouldRespectSchedule()
    {
        var injector = new FailureInjector<IOException>(failUntilCall: 3);
        var callTimestamps = new List<long>();

        var result = await RetryWithBackoffAsync(
            async () =>
            {
                callTimestamps.Add(Stopwatch.GetTimestamp());
                return await injector.WrapAsync(async () => "success");
            },
            maxRetries: 5,
            initialDelayMs: 10);

        result.Should().Be("success");
        injector.CallCount.Should().Be(4, "3 failures + 1 success");
        callTimestamps.Should().HaveCount(4);

        // Verify increasing delays between calls (exponential backoff)
        for (var i = 2; i < callTimestamps.Count; i++)
        {
            var prevGap = callTimestamps[i - 1] - callTimestamps[i - 2];
            var currGap = callTimestamps[i] - callTimestamps[i - 1];
            currGap.Should().BeGreaterThanOrEqualTo(prevGap,
                $"delay between call {i} and {i + 1} should be >= previous delay (backoff)");
        }
    }

    /// <summary>
    /// Pattern-based intermittent failure with retry. Demonstrates that
    /// retry handles non-consecutive failures correctly.
    /// </summary>
    [Fact]
    public async Task Retry_WithPatternInjector_ShouldHandleIntermittentFailures()
    {
        // Pattern: fail, succeed, fail, succeed — intermittent failures
        var injector = new PatternFailureInjector<IOException>([true, false]);
        var successes = 0;
        var failures = 0;

        // Execute 6 operations, each with 1 retry
        for (var i = 0; i < 6; i++)
        {
            var (success, _) = await RetryAsync(
                () => injector.WrapAsync(async () => i),
                maxRetries: 1);

            if (success) successes++;
            else failures++;
        }

        // Pattern cycles [fail, succeed]. With 1 retry:
        // Op 1: call→fail(pattern[0]), retry→succeed(pattern[1]) → success
        // Op 2: call→fail(pattern[0]), retry→succeed(pattern[1]) → success
        // Op 3: same cycle...
        successes.Should().Be(6);
        failures.Should().Be(0);
        injector.CallCount.Should().Be(12, "6 ops × 2 calls each (1 fail + 1 succeed)");
    }

    // ── Timeout simulation ───────────────────────────────────────────────

    /// <summary>
    /// Timeout simulation: FailureInjector&lt;TimeoutException&gt; throws immediately
    /// (no real delay) to test timeout handling without slowing down tests.
    /// </summary>
    [Fact]
    public async Task Timeout_ShouldThrowTimeoutException_Immediately()
    {
        var injector = new FailureInjector<TimeoutException>(failUntilCall: int.MaxValue);
        var sw = Stopwatch.StartNew();

        var act = () => injector.WrapAsync(async () => 0);
        await act.Should().ThrowAsync<TimeoutException>();

        sw.ElapsedMilliseconds.Should().BeLessThan(50,
            "simulated timeout should throw immediately without actual delay");
    }

    /// <summary>
    /// Retry after transient timeouts: first N calls timeout, then succeed.
    /// This is the primary pattern for testing resilience policies against
    /// timeout scenarios.
    /// </summary>
    [Fact]
    public async Task Timeout_WithRetry_ShouldSucceedAfterTransientTimeouts()
    {
        var injector = new FailureInjector<TimeoutException>(failUntilCall: 2);

        var (success, result) = await RetryAsync(
            () => injector.WrapAsync(async () => "data loaded"),
            maxRetries: 3);

        success.Should().BeTrue();
        result.Should().Be("data loaded");
        injector.CallCount.Should().Be(3, "2 timeouts + 1 success");
    }

    /// <summary>
    /// Circuit breaker under sustained timeout: after N consecutive timeouts,
    /// the circuit opens and rejects further calls without invoking the operation.
    /// </summary>
    [Fact]
    public async Task Timeout_WithCircuitBreaker_ShouldOpenAfterThreshold()
    {
        var injector = new FailureInjector<TimeoutException>(failUntilCall: int.MaxValue);
        var breaker = new SimpleCircuitBreaker(failureThreshold: 3);

        // Drive 3 failures to open the circuit
        for (var i = 0; i < 3; i++)
        {
            var act = () => breaker.ExecuteAsync(
                () => injector.WrapAsync(async () => 0));
            await act.Should().ThrowAsync<TimeoutException>();
        }

        breaker.IsOpen.Should().BeTrue("3 consecutive failures should open the circuit");

        // Next call should be rejected by the breaker, not the injector
        var rejected = () => breaker.ExecuteAsync(
            () => injector.WrapAsync(async () => 0));
        await rejected.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Circuit is open*");

        injector.CallCount.Should().Be(3, "breaker should reject without invoking the operation");
    }

    /// <summary>
    /// OperationCanceledException simulation for CancellationToken-based
    /// timeout testing. Validates that cancellation propagates correctly.
    /// </summary>
    [Fact]
    public async Task Cancellation_ShouldThrowOperationCanceledException()
    {
        var injector = new FailureInjector<OperationCanceledException>(failUntilCall: 1);

        var act = () => injector.WrapAsync(async () => 0);
        await act.Should().ThrowAsync<OperationCanceledException>();

        // After failure budget, succeeds
        var result = await injector.WrapAsync(async () => 99);
        result.Should().Be(99);
    }

    // ── Convergence / eventual consistency (K.2.15) ──────────────────────

    /// <summary>
    /// ConvergenceAwaiter returns when the predicate is satisfied within the
    /// polling window.
    /// </summary>
    [Fact]
    public async Task Convergence_ShouldReturn_WhenPredicateSatisfied()
    {
        var counter = 0;

        var result = await ConvergenceAwaiter.WaitForAsync(
            probe: () =>
            {
                counter++;
                return Task.FromResult(counter);
            },
            predicate: c => c >= 3,
            interval: TimeSpan.FromMilliseconds(10),
            timeout: TimeSpan.FromSeconds(2));

        result.Should().BeGreaterThanOrEqualTo(3);
    }

    /// <summary>
    /// ConvergenceAwaiter returns immediately when the predicate is satisfied
    /// on the first probe (no polling needed).
    /// </summary>
    [Fact]
    public async Task Convergence_ShouldReturnImmediately_WhenAlreadyConverged()
    {
        var sw = Stopwatch.StartNew();

        await ConvergenceAwaiter.WaitForAsync(
            probe: () => Task.FromResult(true),
            interval: TimeSpan.FromMilliseconds(100),
            timeout: TimeSpan.FromSeconds(5));

        sw.ElapsedMilliseconds.Should().BeLessThan(50,
            "should return immediately without waiting for poll interval");
    }

    /// <summary>
    /// ConvergenceAwaiter throws ConvergenceTimeoutException with diagnostic
    /// information when the predicate is never satisfied.
    /// </summary>
    [Fact]
    public async Task Convergence_ShouldThrowWithDiagnostics_WhenTimedOut()
    {
        var act = () => ConvergenceAwaiter.WaitForAsync(
            probe: () => Task.FromResult("pending"),
            predicate: s => s == "completed",
            interval: TimeSpan.FromMilliseconds(10),
            timeout: TimeSpan.FromMilliseconds(100),
            diagnosticFormatter: s => $"Current={s}, Expected=completed");

        var ex = await act.Should().ThrowAsync<ConvergenceTimeoutException>();
        ex.Which.Message.Should().Contain("Current=pending");
        ex.Which.Message.Should().Contain("Expected=completed");
        ex.Which.Message.Should().Contain("0.1s");
    }

    /// <summary>
    /// Simplified boolean overload throws with default diagnostic message.
    /// </summary>
    [Fact]
    public async Task Convergence_BoolOverload_ShouldThrowOnTimeout()
    {
        var act = () => ConvergenceAwaiter.WaitForAsync(
            probe: () => Task.FromResult(false),
            interval: TimeSpan.FromMilliseconds(10),
            timeout: TimeSpan.FromMilliseconds(80),
            diagnosticMessage: "Flag never became true");

        var ex = await act.Should().ThrowAsync<ConvergenceTimeoutException>();
        ex.Which.Message.Should().Contain("Flag never became true");
    }

    /// <summary>
    /// Combines failure injection with convergence awaiting: an async
    /// operation completes successfully after initial failures, and the
    /// convergence awaiter polls until the result is available.
    /// </summary>
    [Fact]
    public async Task Convergence_WithFailureInjector_ShouldConvergeAfterRecovery()
    {
        var injector = new FailureInjector<IOException>(failUntilCall: 2);
        var state = "pending";

        // Simulate: background process that fails twice then updates state
        async Task<string> ProbeWithRecovery()
        {
            try
            {
                await injector.WrapAsync(async () =>
                {
                    state = "completed";
                });
            }
            catch (IOException)
            {
                // Expected: still recovering
            }

            return state;
        }

        var result = await ConvergenceAwaiter.WaitForAsync(
            probe: ProbeWithRecovery,
            predicate: s => s == "completed",
            interval: TimeSpan.FromMilliseconds(10),
            timeout: TimeSpan.FromSeconds(2));

        result.Should().Be("completed");
        injector.CallCount.Should().Be(3, "2 failures + 1 success");
    }

    // ── Private helpers — minimal retry / circuit breaker ────────────────
    // Self-contained implementations for scenario testing. Do NOT reference
    // production resilience policies — these demonstrate the patterns.

    /// <summary>
    /// Minimal retry loop: attempts the operation up to maxRetries + 1 times.
    /// Returns (success, result). No backoff — just immediate retries.
    /// </summary>
    private static async Task<(bool Success, T? Result)> RetryAsync<T>(
        Func<Task<T>> operation, int maxRetries)
    {
        for (var attempt = 0; attempt <= maxRetries; attempt++)
        {
            try
            {
                return (true, await operation().ConfigureAwait(false));
            }
            catch when (attempt < maxRetries)
            {
                // Retry on next iteration
            }
            catch
            {
                // Final attempt failed — exhausted retries
                return (false, default);
            }
        }

        return (false, default);
    }

    /// <summary>
    /// Retry with exponential backoff: delays double on each attempt.
    /// Uses Task.Delay with CancellationToken (K.5.1 compliant).
    /// </summary>
    private static async Task<T> RetryWithBackoffAsync<T>(
        Func<Task<T>> operation, int maxRetries, int initialDelayMs)
    {
        var delay = initialDelayMs;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await operation().ConfigureAwait(false);
            }
            catch when (attempt < maxRetries)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await Task.Delay(delay, cts.Token).ConfigureAwait(false);
                delay *= 2; // Exponential backoff
            }
        }
    }

    /// <summary>
    /// Minimal circuit breaker for scenario testing. Opens after N consecutive
    /// failures and rejects all subsequent calls.
    /// </summary>
    private sealed class SimpleCircuitBreaker(int failureThreshold)
    {
        private int _consecutiveFailures;

        public bool IsOpen { get; private set; }

        public async Task<T> ExecuteAsync<T>(Func<Task<T>> operation)
        {
            if (IsOpen)
                throw new InvalidOperationException("Circuit is open — operation rejected.");

            try
            {
                var result = await operation().ConfigureAwait(false);
                _consecutiveFailures = 0;
                return result;
            }
            catch (Exception)
            {
                _consecutiveFailures++;
                if (_consecutiveFailures >= failureThreshold)
                    IsOpen = true;
                throw;
            }
        }
    }
}
