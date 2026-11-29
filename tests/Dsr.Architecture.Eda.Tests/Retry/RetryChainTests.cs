namespace Dsr.Architecture.Eda.Tests.Retry;

/// <summary>
/// Tests for the full retry chain with deterministic failure injection.
/// Per K.2.14: "if (callCount &lt; N) throw" — not random failure.
/// Exercises retry executor + failure handler integration. These tests verify the test
/// infrastructure (<c>InProcessRetryExecutor</c>), not a production retry policy.
/// </summary>
[Trait("Category", "Unit")]
[Trait("Category", "EDA")]
public sealed class RetryChainTests
{
    private static EventMetadata TestMetadata() =>
        new(Guid.Parse("00000000-0000-0000-0000-000000000099"), null, "test-user", "eda-test");

    private static OrderPlacedEvent CreateTestEvent() =>
        new(Guid.Parse("00000000-0000-0000-0000-000000000010"), "Widget", 5, TestMetadata())
        {
            EventId = Guid.Parse("00000000-0000-0000-0000-000000000001"),
            OccurredOnUtc = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };

    /// <summary>
    /// Verifies the test-infrastructure <c>InProcessRetryExecutor</c> (not a production retry policy):
    /// two transient failures are retried and the third attempt succeeds.
    /// </summary>
    [Fact]
    public async Task RetryChain_ShouldSucceed_AfterTransientFailures()
    {
        // Arrange — fail 2 times, succeed on 3rd attempt
        var handlerExecuted = false;
        var failureHandler = new DeterministicFailureHandler<OrderPlacedEvent>(
            (@event, _) => { handlerExecuted = true; return Task.CompletedTask; },
            failuresBeforeSuccess: 2);

        var executor = new InProcessRetryExecutor(maxAttempts: 5, initialDelay: TimeSpan.FromMilliseconds(1));

        // Act
        var success = await executor.ExecuteWithRetryAsync(
            CreateTestEvent(),
            failureHandler.HandleAsync).ConfigureAwait(false);

        // Assert
        success.Should().BeTrue();
        handlerExecuted.Should().BeTrue();
        failureHandler.CallCount.Should().Be(3, "2 failures + 1 success");
        executor.TotalAttempts.Should().Be(3);
        executor.FailedAttempts.Should().Be(2);
        executor.SuccessfulAttempts.Should().Be(1);
    }

    /// <summary>
    /// Verifies the test-infrastructure <c>InProcessRetryExecutor</c> (not a production retry policy):
    /// the executor gives up after the maximum attempts when every attempt fails.
    /// </summary>
    [Fact]
    public async Task RetryChain_ShouldExhaust_WhenAllAttemptsFail()
    {
        // Arrange — fail 10 times, but only 3 attempts allowed
        var failureHandler = new DeterministicFailureHandler<OrderPlacedEvent>(
            (@event, _) => Task.CompletedTask,
            failuresBeforeSuccess: 10);

        var executor = new InProcessRetryExecutor(maxAttempts: 3, initialDelay: TimeSpan.FromMilliseconds(1));

        // Act
        var success = await executor.ExecuteWithRetryAsync(
            CreateTestEvent(),
            failureHandler.HandleAsync).ConfigureAwait(false);

        // Assert
        success.Should().BeFalse("all retry attempts should be exhausted");
        executor.TotalAttempts.Should().Be(3);
        executor.FailedAttempts.Should().Be(3);
        executor.SuccessfulAttempts.Should().Be(0);
    }

    /// <summary>
    /// Verifies the test-infrastructure <c>InProcessRetryExecutor</c> (not a production retry policy):
    /// a permanent exception is not retried.
    /// </summary>
    [Fact]
    public async Task RetryChain_ShouldNotRetry_OnPermanentException()
    {
        // Arrange — permanent failure should NOT be retried
        var callCount = 0;
        var executor = new InProcessRetryExecutor(maxAttempts: 5, initialDelay: TimeSpan.FromMilliseconds(1));

        Task Handler(OrderPlacedEvent e, CancellationToken ct)
        {
            callCount++;
            throw new PermanentEventException("Schema validation failed — not retryable");
        }

        // Act
        var success = await executor.ExecuteWithRetryAsync(
            CreateTestEvent(),
            Handler).ConfigureAwait(false);

        // Assert
        success.Should().BeFalse();
        callCount.Should().Be(1, "permanent failures must NOT be retried");
        executor.TotalAttempts.Should().Be(1);
    }

    /// <summary>
    /// Verifies the test-infrastructure <c>InProcessRetryExecutor</c> (not a production retry policy):
    /// a handler that succeeds first time is called once.
    /// </summary>
    [Fact]
    public async Task RetryChain_ShouldSucceedImmediately_WhenNoFailures()
    {
        // Arrange — handler succeeds on first try
        var callCount = 0;
        var executor = new InProcessRetryExecutor(maxAttempts: 3, initialDelay: TimeSpan.FromMilliseconds(1));

        Task Handler(OrderPlacedEvent e, CancellationToken ct)
        {
            callCount++;
            return Task.CompletedTask;
        }

        // Act
        var success = await executor.ExecuteWithRetryAsync(
            CreateTestEvent(),
            Handler).ConfigureAwait(false);

        // Assert
        success.Should().BeTrue();
        callCount.Should().Be(1);
        executor.SuccessfulAttempts.Should().Be(1);
        executor.FailedAttempts.Should().Be(0);
    }

    /// <summary>
    /// Verifies the test-infrastructure <c>InProcessRetryExecutor</c> (not a production retry policy):
    /// the scheduled delays are exactly initialDelay * 2^(attempt-1) for 3 failures then success.
    /// </summary>
    [Fact]
    public async Task RetryChain_ShouldRespectBackoffSchedule()
    {
        // Arrange — fail 3 times, then succeed
        var failureHandler = new DeterministicFailureHandler<OrderPlacedEvent>(
            (@event, _) => Task.CompletedTask,
            failuresBeforeSuccess: 3);

        var executor = new InProcessRetryExecutor(maxAttempts: 5, initialDelay: TimeSpan.FromMilliseconds(20));

        // Act
        var success = await executor.ExecuteWithRetryAsync(
            CreateTestEvent(),
            failureHandler.HandleAsync).ConfigureAwait(false);

        // Assert — exact scheduled delays, no wall clock
        success.Should().BeTrue();
        executor.TotalAttempts.Should().Be(4, "3 failures + 1 success");
        executor.AttemptLog
            .Where(entry => !entry.Succeeded)
            .Select(entry => entry.ScheduledDelay)
            .Should().Equal(
                TimeSpan.FromMilliseconds(20),
                TimeSpan.FromMilliseconds(40),
                TimeSpan.FromMilliseconds(80));
    }

    /// <summary>
    /// Verifies the test-infrastructure <c>InProcessRetryExecutor</c> (not a production retry policy):
    /// the outcome matches the deterministic failure count for each case.
    /// </summary>
    [Theory]
    [InlineData(1, true)]   // fail 0, succeed on 1st
    [InlineData(2, true)]   // fail 1, succeed on 2nd
    [InlineData(3, true)]   // fail 2, succeed on 3rd
    [InlineData(4, false)]  // fail 3, all 3 attempts exhausted
    public async Task RetryChain_WithParameterizedFailureCount_ShouldMatchExpectedOutcome(
        int failuresBeforeSuccess, bool expectedSuccess)
    {
        // Arrange
        var failureHandler = new DeterministicFailureHandler<OrderPlacedEvent>(
            (@event, _) => Task.CompletedTask,
            failuresBeforeSuccess: failuresBeforeSuccess - 1); // -1 because failuresBeforeSuccess=N means fail N times

        var executor = new InProcessRetryExecutor(maxAttempts: 3, initialDelay: TimeSpan.FromMilliseconds(1));

        // Act
        var success = await executor.ExecuteWithRetryAsync(
            CreateTestEvent(),
            failureHandler.HandleAsync).ConfigureAwait(false);

        // Assert
        success.Should().Be(expectedSuccess);
    }

    /// <summary>
    /// Verifies the test-infrastructure <c>DeterministicFailureHandler</c> call counter directly. It does not
    /// drive <c>InProcessRetryExecutor</c> and is not a production retry policy.
    /// </summary>
    [Fact]
    public async Task DeterministicFailureHandler_ShouldCountCallsAccurately()
    {
        // Arrange — verify the failure handler's internal counter
        var handlerCalled = false;
        var handler = new DeterministicFailureHandler<OrderPlacedEvent>(
            (@event, _) => { handlerCalled = true; return Task.CompletedTask; },
            failuresBeforeSuccess: 3);

        var @event = CreateTestEvent();

        // Act — call 4 times
        for (var i = 0; i < 4; i++)
        {
            try
            {
                await handler.HandleAsync(@event, CancellationToken.None).ConfigureAwait(false);
            }
            catch (TransientEventException)
            {
                // Expected for first 3 calls
            }
        }

        // Assert
        handler.CallCount.Should().Be(4);
        handlerCalled.Should().BeTrue("handler should succeed on 4th call");
    }

    /// <summary>
    /// Verifies the test-infrastructure <c>InProcessRetryExecutor</c> (not a production retry policy):
    /// retries combined with dedup produce a single state change.
    /// </summary>
    [Fact]
    public async Task RetryChain_ShouldProduceIdempotentResult_WhenCombinedWithDedup()
    {
        // Integration: retry + idempotency combined
        // The handler fails twice, then succeeds. On second delivery of same event,
        // dedup prevents re-execution.
        var processedEventIds = new System.Collections.Concurrent.ConcurrentDictionary<Guid, bool>();
        var stateChanges = 0;

        var failureHandler = new DeterministicFailureHandler<OrderPlacedEvent>(
            (@event, _) =>
            {
                if (processedEventIds.TryAdd(@event.EventId, true))
                    Interlocked.Increment(ref stateChanges);
                return Task.CompletedTask;
            },
            failuresBeforeSuccess: 2);

        var executor = new InProcessRetryExecutor(maxAttempts: 5, initialDelay: TimeSpan.FromMilliseconds(1));
        var @event = CreateTestEvent();

        // Act — first delivery with retries
        var success1 = await executor.ExecuteWithRetryAsync(@event, failureHandler.HandleAsync).ConfigureAwait(false);

        // Act — second delivery (duplicate) — handler already tracks EventId
        // Create a new handler that respects dedup
        Task DedupHandler(OrderPlacedEvent e, CancellationToken ct)
        {
            if (processedEventIds.TryAdd(e.EventId, true))
                Interlocked.Increment(ref stateChanges);
            return Task.CompletedTask;
        }

        var executor2 = new InProcessRetryExecutor(maxAttempts: 3, initialDelay: TimeSpan.FromMilliseconds(1));
        var success2 = await executor2.ExecuteWithRetryAsync(@event, DedupHandler).ConfigureAwait(false);

        // Assert
        success1.Should().BeTrue();
        success2.Should().BeTrue();
        stateChanges.Should().Be(1, "dedup should prevent duplicate state change even across retry chains");
    }
}
