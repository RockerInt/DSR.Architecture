using System.Collections.Concurrent;

namespace Dsr.Architecture.Eda.Tests.EventualConsistency;

/// <summary>
/// Tests for eventual consistency patterns using bounded polling.
/// Per K.2.15: poll with predicate until true or timeout, fail with diagnostic message.
/// No Task.Delay(N) + single check.
/// </summary>
[Trait("Category", "Unit")]
[Trait("Category", "EDA")]
public sealed class ConvergenceTests
{
    private static EventMetadata TestMetadata() =>
        new(Guid.Parse("00000000-0000-0000-0000-000000000099"), null, "test-user", "eda-test");

    [Fact]
    public async Task Convergence_ShouldReturn_WhenPredicateSatisfiedWithinTimeout()
    {
        // Arrange — simulate async operation that updates state after a short delay
        var readModel = new ConcurrentDictionary<string, string>();

        // Background task simulates async event processing
        _ = Task.Run(async () =>
        {
            await Task.Delay(100).ConfigureAwait(false);
            readModel["order-status"] = "confirmed";
        });

        // Act — bounded polling per K.2.15 canonical pattern
        var result = await EventualConsistencyAssertion.WaitForConvergenceAsync(
            query: () => Task.FromResult(readModel.GetValueOrDefault("order-status", "pending")),
            predicate: state => state == "confirmed",
            pollInterval: TimeSpan.FromMilliseconds(25),
            timeout: TimeSpan.FromSeconds(5),
            diagnosticFormatter: state => $"Order status: {state}").ConfigureAwait(false);

        // Assert
        result.Should().Be("confirmed");
    }

    [Fact]
    public async Task Convergence_ShouldFail_WithDiagnosticMessage_WhenTimeoutExceeded()
    {
        // Arrange — state never converges
        var currentState = "processing";

        // Act & Assert — should throw TimeoutException with diagnostic info
        var act = async () => await EventualConsistencyAssertion.WaitForConvergenceAsync(
            query: () => Task.FromResult(currentState),
            predicate: state => state == "completed",
            pollInterval: TimeSpan.FromMilliseconds(25),
            timeout: TimeSpan.FromMilliseconds(200),
            diagnosticFormatter: state => $"Expected: completed, Actual: {state}").ConfigureAwait(false);

        var exception = await act.Should().ThrowAsync<TimeoutException>().ConfigureAwait(false);
        exception.Which.Message.Should().Contain("Convergence not reached");
        exception.Which.Message.Should().Contain("Expected: completed, Actual: processing");
        exception.Which.Message.Should().Contain("polls");
    }

    [Fact]
    public async Task Convergence_ShouldReturnImmediately_WhenAlreadyConverged()
    {
        // Arrange — state is already in desired condition
        var pollCount = 0;

        // Act
        var result = await EventualConsistencyAssertion.WaitForConvergenceAsync(
            query: () =>
            {
                pollCount++;
                return Task.FromResult("ready");
            },
            predicate: state => state == "ready",
            pollInterval: TimeSpan.FromMilliseconds(50),
            timeout: TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        // Assert
        result.Should().Be("ready");
        pollCount.Should().Be(1, "should return on first poll when already converged");
    }

    [Fact]
    public async Task Convergence_ShouldTrackPolls_WithGradualStateTransition()
    {
        // Arrange — state transitions through multiple phases before converging
        var pollNumber = 0;
        var phases = new[] { "received", "validating", "processing", "confirmed" };

        // Act — bounded polling that tracks gradual convergence
        var result = await EventualConsistencyAssertion.WaitForConvergenceAsync(
            query: () =>
            {
                var phase = phases[Math.Min(pollNumber++, phases.Length - 1)];
                return Task.FromResult(phase);
            },
            predicate: state => state == "confirmed",
            pollInterval: TimeSpan.FromMilliseconds(10),
            timeout: TimeSpan.FromSeconds(5),
            diagnosticFormatter: state => $"Current phase: {state}").ConfigureAwait(false);

        // Assert
        result.Should().Be("confirmed");
        pollNumber.Should().BeGreaterThanOrEqualTo(4, "should have polled through all phases");
    }

    [Fact]
    public async Task Convergence_WithEventBus_ShouldConverge_WhenAsyncHandlerUpdatesState()
    {
        // Integration: event dispatch triggers async state update, polling detects convergence
        var bus = new InProcessEventBus();
        var readModel = new ConcurrentDictionary<Guid, string>();

        var orderId = Guid.Parse("00000000-0000-0000-0000-000000000010");
        var metadata = TestMetadata();

        // Handler simulates async projection update with slight delay
        bus.Subscribe<OrderPlacedEvent>(async (@event, _) =>
        {
            await Task.Delay(50).ConfigureAwait(false);
            readModel[@event.OrderId] = "placed";
        });

        // Act — dispatch event
        var @event = new OrderPlacedEvent(orderId, "Gadget", 2, metadata)
        {
            EventId = Guid.Parse("00000000-0000-0000-0000-000000000001"),
            OccurredOnUtc = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        await bus.DispatchAsync([@event]).ConfigureAwait(false);

        // Assert — bounded polling detects state change
        var state = await EventualConsistencyAssertion.WaitForConvergenceAsync(
            query: () => Task.FromResult(readModel.GetValueOrDefault(orderId, "unknown")),
            predicate: s => s == "placed",
            pollInterval: TimeSpan.FromMilliseconds(25),
            timeout: TimeSpan.FromSeconds(5),
            diagnosticFormatter: s => $"Order {orderId} state: {s}").ConfigureAwait(false);

        state.Should().Be("placed");
    }

    [Fact]
    public async Task Convergence_BoolOverload_ShouldWork()
    {
        // Arrange
        var satisfied = false;
        _ = Task.Run(async () =>
        {
            await Task.Delay(50).ConfigureAwait(false);
            satisfied = true;
        });

        // Act & Assert — using the simplified bool overload
        var act = async () => await EventualConsistencyAssertion.WaitForConvergenceAsync(
            predicate: () => Task.FromResult(Volatile.Read(ref satisfied)),
            pollInterval: TimeSpan.FromMilliseconds(10),
            timeout: TimeSpan.FromSeconds(5),
            diagnosticMessage: "Flag was not set within timeout").ConfigureAwait(false);

        await act.Should().NotThrowAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task Convergence_ShouldRespectCancellation()
    {
        // Arrange
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        // Act & Assert — cancellation should be respected
        var act = async () => await EventualConsistencyAssertion.WaitForConvergenceAsync(
            query: () => Task.FromResult("never-converges"),
            predicate: _ => false,
            pollInterval: TimeSpan.FromMilliseconds(10),
            timeout: TimeSpan.FromSeconds(30),
            cancellationToken: cts.Token).ConfigureAwait(false);

        await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
    }

    [Fact]
    public async Task Convergence_ShouldReportPollCount_InTimeoutMessage()
    {
        // Arrange — short timeout with known poll interval to predict poll count
        var act = async () => await EventualConsistencyAssertion.WaitForConvergenceAsync(
            query: () => Task.FromResult(42),
            predicate: n => n == 0, // Never satisfied
            pollInterval: TimeSpan.FromMilliseconds(20),
            timeout: TimeSpan.FromMilliseconds(100),
            diagnosticFormatter: n => $"Value: {n}").ConfigureAwait(false);

        // Assert — timeout message includes poll count
        var exception = await act.Should().ThrowAsync<TimeoutException>().ConfigureAwait(false);
        exception.Which.Message.Should().MatchRegex(@"\d+ polls\)");
        exception.Which.Message.Should().Contain("Value: 42");
    }
}
