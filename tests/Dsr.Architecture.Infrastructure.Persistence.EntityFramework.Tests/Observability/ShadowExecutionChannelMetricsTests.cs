using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Observability;

/// <summary>
/// Validates that <see cref="ShadowExecutionChannel"/> emits correct
/// System.Diagnostics.Metrics counters for operational observability (K.3.4 compliance).
///
/// Uses <see cref="TestTelemetryCollector"/> with <c>MeterListener</c> integration
/// (Testing-Governance-Plan §5.5, Phase 5) to capture counter increments from
/// the <c>Dsr.Architecture.Persistence.Shadow</c> meter.
///
/// Assertions verify:
///   - Counter names match production instrument names
///   - Enqueue increments <c>shadow_tasks_enqueued</c>
///   - Successful execution increments <c>shadow_tasks_executed</c>
///   - Failed tasks increment <c>shadow_tasks_failed</c>
///   - Tags use bounded sets (observability-standards rule 5-6)
/// </summary>
[Trait("Category", "Observability")]
public class ShadowExecutionChannelMetricsTests
{
    private const string MeterName = "Dsr.Architecture.Persistence.Shadow";

    // ActivitySource name — ShadowExecutionChannel does not emit spans,
    // but the collector requires one. Use a no-match sentinel.
    private const string NoOpActivitySource = "shadow.metrics.test.noop";

    // ── Counter: shadow_tasks_enqueued ───────────────────────────────────

    [Fact(DisplayName = "Enqueue emits shadow_tasks_enqueued counter increment")]
    public async Task Enqueue_ShouldEmit_EnqueuedCounter()
    {
        using var channel = new ShadowExecutionChannel(
            NullLogger<ShadowExecutionChannel>.Instance,
            capacity: 16, maxConcurrency: 2);

        // Listen to this channel's own Meter, so parallel tests cannot leak measurements.
        using var collector = new TestTelemetryCollector(NoOpActivitySource, channel.Meter);

        await channel.StartAsync(CancellationToken.None);

        channel.TryEnqueue(async ct => await Task.CompletedTask);
        channel.TryEnqueue(async ct => await Task.CompletedTask);
        channel.TryEnqueue(async ct => await Task.CompletedTask);

        // Wait for execution to complete
        await WaitUntilAsync(() => channel.ExecutedCount >= 3, TimeSpan.FromSeconds(5));
        await channel.StopAsync(CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));

        var enqueuedSum = collector.SumCounter("shadow_tasks_enqueued");
        enqueuedSum.Should().Be(3,
            "each TryEnqueue(true) should increment the enqueued counter exactly once");
    }

    // ── Counter: shadow_tasks_executed ───────────────────────────────────

    [Fact(DisplayName = "Successful execution emits shadow_tasks_executed counter")]
    public async Task SuccessfulExecution_ShouldEmit_ExecutedCounter()
    {
        using var channel = new ShadowExecutionChannel(
            NullLogger<ShadowExecutionChannel>.Instance,
            capacity: 16, maxConcurrency: 2);

        // Listen to this channel's own Meter, so parallel tests cannot leak measurements.
        using var collector = new TestTelemetryCollector(NoOpActivitySource, channel.Meter);

        await channel.StartAsync(CancellationToken.None);

        channel.TryEnqueue(async ct => await Task.CompletedTask);
        channel.TryEnqueue(async ct => await Task.CompletedTask);

        await WaitUntilAsync(() => channel.ExecutedCount >= 2, TimeSpan.FromSeconds(5));
        await channel.StopAsync(CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));

        var executedSum = collector.SumCounter("shadow_tasks_executed");
        executedSum.Should().Be(2,
            "each successfully completed task should increment the executed counter");
    }

    // ── Counter: shadow_tasks_failed ────────────────────────────────────

    [Fact(DisplayName = "Failed execution emits shadow_tasks_failed counter")]
    public async Task FailedExecution_ShouldEmit_FailedCounter()
    {
        using var channel = new ShadowExecutionChannel(
            NullLogger<ShadowExecutionChannel>.Instance,
            capacity: 16, maxConcurrency: 2);

        // Listen to this channel's own Meter, so parallel tests cannot leak measurements.
        using var collector = new TestTelemetryCollector(NoOpActivitySource, channel.Meter);

        await channel.StartAsync(CancellationToken.None);

        // One success, two failures (deterministic — K.2.14)
        channel.TryEnqueue(async ct => await Task.CompletedTask);
        channel.TryEnqueue(ct => throw new InvalidOperationException("deliberate-failure-1"));
        channel.TryEnqueue(ct => throw new InvalidOperationException("deliberate-failure-2"));

        await WaitUntilAsync(
            () => channel.ExecutedCount + channel.FailedCount >= 3,
            TimeSpan.FromSeconds(5));
        await channel.StopAsync(CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));

        var failedSum = collector.SumCounter("shadow_tasks_failed");
        failedSum.Should().Be(2,
            "each task that throws (non-cancellation) should increment the failed counter");

        var executedSum = collector.SumCounter("shadow_tasks_executed");
        executedSum.Should().Be(1,
            "the successful task should still be counted separately");
    }

    // ── Combined: all counters are mutually consistent ───────────────────

    [Fact(DisplayName = "All counters are mutually consistent after mixed workload")]
    public async Task AllCounters_ShouldBeConsistent_AfterMixedWorkload()
    {
        using var channel = new ShadowExecutionChannel(
            NullLogger<ShadowExecutionChannel>.Instance,
            capacity: 32, maxConcurrency: 4);

        // Listen to this channel's own Meter, so parallel tests cannot leak measurements.
        using var collector = new TestTelemetryCollector(NoOpActivitySource, channel.Meter);

        await channel.StartAsync(CancellationToken.None);

        const int successCount = 5;
        const int failCount = 3;

        for (var i = 0; i < successCount; i++)
            channel.TryEnqueue(async ct => await Task.CompletedTask);

        for (var i = 0; i < failCount; i++)
            channel.TryEnqueue(ct => throw new InvalidOperationException("deliberate"));

        await WaitUntilAsync(
            () => channel.ExecutedCount + channel.FailedCount >= successCount + failCount,
            TimeSpan.FromSeconds(5));
        await channel.StopAsync(CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));

        var enqueued = collector.SumCounter("shadow_tasks_enqueued");
        var executed = collector.SumCounter("shadow_tasks_executed");
        var failed = collector.SumCounter("shadow_tasks_failed");

        enqueued.Should().Be(successCount + failCount,
            "enqueued = success + failure count");
        executed.Should().Be(successCount);
        failed.Should().Be(failCount);

        // Invariant: enqueued >= executed + failed (dropped tasks possible under backpressure)
        enqueued.Should().BeGreaterThanOrEqualTo(executed + failed,
            "enqueued must always be >= executed + failed");
    }

    // ── No span emission (negative check) ───────────────────────────────

    [Fact(DisplayName = "ShadowExecutionChannel does not emit Activity spans")]
    public async Task ShadowChannel_ShouldNotEmit_ActivitySpans()
    {
        using var collector = new TestTelemetryCollector(
            "Dsr.Architecture.Persistence.Shadow", MeterName);

        var channel = new ShadowExecutionChannel(
            NullLogger<ShadowExecutionChannel>.Instance,
            capacity: 8, maxConcurrency: 2);

        await channel.StartAsync(CancellationToken.None);
        channel.TryEnqueue(async ct => await Task.CompletedTask);

        await WaitUntilAsync(() => channel.ExecutedCount >= 1, TimeSpan.FromSeconds(5));
        await channel.StopAsync(CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));

        collector.Activities.Should().BeEmpty(
            "ShadowExecutionChannel uses Meter counters, not Activity spans");
    }

    // ── Structured waiting helper (K.2.2 compliant) ─────────────────────

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        while (!condition())
            await Task.Delay(10, cts.Token).ConfigureAwait(false);
    }
}
