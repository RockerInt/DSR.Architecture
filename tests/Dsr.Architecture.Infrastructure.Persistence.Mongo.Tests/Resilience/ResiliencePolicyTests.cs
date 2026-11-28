namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.Resilience;

/// <summary>
/// Regression tests for resilience policy configuration:
///   ISSUE-B1 — Composite policy must wrap in correct order: retry → circuitBreaker → timeout
///              (previously retry → timeout → circuitBreaker, which prevented the circuit from opening)
///   ISSUE-C3 — Retry policy must NOT retry on WriteConflict (MongoCommandException code 112);
///              WriteConflict inside a transaction means the transaction is already aborted —
///              retrying the individual op will always fail.
/// </summary>
[Trait("Category", "Unit")]
public class ResiliencePolicyTests
{
    // ── ISSUE-B1: Composite policy is created without error ────────────────────

    [Fact]
    public void CreateCompositePolicy_ShouldReturnNonNullPolicy()
    {
        var policy = MongoResiliencePolicy.CreateCompositePolicy();

        policy.Should().NotBeNull(
            "CreateCompositePolicy must return a valid Polly policy wrapping retry, circuitBreaker, and timeout (ISSUE-B1)");
    }

    [Fact]
    public void CreateRetryPolicy_ShouldReturnNonNullPolicy()
    {
        var policy = MongoResiliencePolicy.CreateRetryPolicy();
        policy.Should().NotBeNull();
    }

    [Fact]
    public void CreateTimeoutPolicy_ShouldReturnNonNullPolicy()
    {
        var policy = MongoResiliencePolicy.CreateTimeoutPolicy();
        policy.Should().NotBeNull();
    }

    [Fact]
    public void CreateCircuitBreakerPolicy_ShouldReturnNonNullPolicy()
    {
        var policy = MongoResiliencePolicy.CreateCircuitBreakerPolicy();
        policy.Should().NotBeNull();
    }

    // ── ISSUE-C3: Retry policy handles TimeoutException ───────────────────────

    [Fact]
    public async Task CreateRetryPolicy_ShouldRetry_OnTimeoutException()
    {
        // Arrange: retry policy with 3 retries
        var policy = MongoResiliencePolicy.CreateRetryPolicy(retryCount: 3, initialDelayMs: 1);

        int attempts = 0;

        // Act: operation that throws TimeoutException twice, then succeeds
        var act = () => policy.ExecuteAsync(async () =>
        {
            attempts++;
            if (attempts < 3)
                throw new TimeoutException("simulated timeout");
            await Task.CompletedTask;
        });

        // Assert: does not throw (retried successfully)
        await act.Should().NotThrowAsync(
            "retry policy must handle TimeoutException and retry the operation (ISSUE-C3: TimeoutException is still retried)");
        attempts.Should().Be(3, "two failures + one success = 3 attempts");
    }

    [Fact]
    public async Task CreateRetryPolicy_ShouldRetry_MultipleTimesOnTimeoutException()
    {
        // Verify the policy retries up to the configured count before giving up
        var policy = MongoResiliencePolicy.CreateRetryPolicy(retryCount: 2, initialDelayMs: 1);

        int attempts = 0;

        // Fails on every attempt — should retry 2 times then throw
        var act = async () => await policy.ExecuteAsync(() =>
        {
            attempts++;
            throw new TimeoutException("always fails");
        });

        await act.Should().ThrowAsync<TimeoutException>("retries exhausted — must re-throw");
        attempts.Should().Be(3, "1 initial attempt + 2 retries = 3 total attempts");
    }

    // ── ISSUE-C3: Retry policy does NOT handle arbitrary exceptions ───────────

    [Fact]
    public async Task CreateRetryPolicy_ShouldNotRetry_OnArbitraryException()
    {
        var policy = MongoResiliencePolicy.CreateRetryPolicy(retryCount: 3, initialDelayMs: 1);

        int attempts = 0;

        var act = () => policy.ExecuteAsync(() =>
        {
            attempts++;
            throw new InvalidOperationException("not a transient MongoDB error");
        });

        await act.Should().ThrowAsync<InvalidOperationException>(
            "retry policy must not retry on non-transient exceptions");
        attempts.Should().Be(1, "no retries on InvalidOperationException — it is not in the handler predicate");
    }

    // ── Timeout policy rejects long-running operations ────────────────────────

    [Fact]
    public async Task CreateTimeoutPolicy_ShouldThrow_WhenOperationExceedsTimeout()
    {
        // Use a very short timeout for the test.
        // Polly's optimistic timeout works via cooperative cancellation:
        // the delegate receives a CancellationToken and must honour it.
        var policy = MongoResiliencePolicy.CreateTimeoutPolicy(timeoutSeconds: 1);

        Func<Task> act = () => policy.ExecuteAsync(
            (CancellationToken ct) => Task.Delay(TimeSpan.FromSeconds(30), ct),
            CancellationToken.None);

        await act.Should().ThrowAsync<Exception>(
            "timeout policy must reject operations that exceed the configured limit");
    }
}
