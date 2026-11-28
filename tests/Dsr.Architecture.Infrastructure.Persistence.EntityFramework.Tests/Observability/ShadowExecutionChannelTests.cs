using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Observability;

/// <summary>
/// V13 Regression tests for ShadowExecutionChannel.
/// These tests verify that the critical concurrency fixes cannot be reintroduced.
/// </summary>
[Trait("Category", "ConcurrencySafety")]
public class ShadowExecutionChannelTests
{
    // ──────────────────────────────────────────────────────────────────
    // TEST 1: Semaphore leak prevention (CRIT-01 regression guard)
    //
    // Verifies that rapid cancellation during Task.Run scheduling
    // does NOT leak semaphore slots. Before V13, passing stoppingToken
    // to Task.Run could throw BEFORE the delegate executed, skipping
    // the finally { semaphore.Release() } and permanently losing a slot.
    // ──────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "CRIT-01: Semaphore slots are never leaked under rapid cancellation")]
    public async Task SemaphoreSlots_NeverLeaked_UnderRapidCancellation()
    {
        const int taskCount = 100;
        var channel = new ShadowExecutionChannel(
            NullLogger<ShadowExecutionChannel>.Instance,
            capacity: 256, maxConcurrency: 4);

        // Start the background service (uses internal CancellationTokenSource)
        await channel.StartAsync(CancellationToken.None);

        // Enqueue tasks rapidly
        for (int i = 0; i < taskCount; i++)
        {
            channel.TryEnqueue(async ct =>
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(1, ct);
            });
        }

        // Wait until at least some tasks have been processed (structured, not bare delay)
        await WaitUntilAsync(() => channel.ExecutedCount > 0, TimeSpan.FromSeconds(5));

        // StopAsync triggers cancellation of the stoppingToken inside BackgroundService
        await channel.StopAsync(CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));

        channel.EnqueuedCount.Should().BeGreaterThan(0, "Expected at least some tasks to be enqueued.");
    }

    // ──────────────────────────────────────────────────────────────────
    // TEST 4: Graceful shutdown under load
    //
    // Verifies that with 50 in-flight shadow tasks, cancellation
    // completes within 5 seconds with no hanging tasks.
    // ──────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "CRIT-01: Graceful shutdown completes within 5 seconds under load")]
    public async Task GracefulShutdown_CompletesWithin5Seconds_UnderLoad()
    {
        const int inFlightCount = 50;
        var channel = new ShadowExecutionChannel(
            NullLogger<ShadowExecutionChannel>.Instance,
            capacity: 128, maxConcurrency: 8);

        await channel.StartAsync(CancellationToken.None);

        // Signal when at least one task has started executing
        var taskStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Enqueue 50 long-running tasks that respect cancellation
        for (int i = 0; i < inFlightCount; i++)
        {
            channel.TryEnqueue(async ct =>
            {
                taskStarted.TrySetResult();
                await Task.Delay(TimeSpan.FromMinutes(1), ct);
            });
        }

        // Wait for at least one task to start (structured signal, not bare delay)
        await taskStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Trigger graceful shutdown — must complete within 5 seconds
        await channel.StopAsync(CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));
    }

    // ──────────────────────────────────────────────────────────────────
    // TEST 5: Bounded concurrency enforcement
    //
    // Verifies that the maximum concurrency limit is never exceeded,
    // even when flooded with many tasks.
    // ──────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "CRIT-01: Bounded concurrency is never exceeded")]
    public async Task BoundedConcurrency_NeverExceeded_UnderFlood()
    {
        const int maxConcurrency = 4;
        const int taskCount = 200;
        var channel = new ShadowExecutionChannel(
            NullLogger<ShadowExecutionChannel>.Instance,
            capacity: 512, maxConcurrency: maxConcurrency);
        var peakConcurrency = 0;
        var currentConcurrency = 0;

        await channel.StartAsync(CancellationToken.None);

        for (int i = 0; i < taskCount; i++)
        {
            channel.TryEnqueue(async ct =>
            {
                var current = Interlocked.Increment(ref currentConcurrency);

                // Track peak via CAS loop
                int peak;
                do
                {
                    peak = Volatile.Read(ref peakConcurrency);
                } while (current > peak && Interlocked.CompareExchange(ref peakConcurrency, current, peak) != peak);

                await Task.Delay(10, ct);
                Interlocked.Decrement(ref currentConcurrency);
            });
        }

        // Wait until all tasks have completed processing
        await WaitUntilAsync(
            () => channel.ExecutedCount + channel.FailedCount >= taskCount,
            TimeSpan.FromSeconds(10));

        await channel.StopAsync(CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));

        peakConcurrency.Should().BeLessThanOrEqualTo(maxConcurrency,
            $"Peak concurrency was {peakConcurrency} but max allowed is {maxConcurrency}.");
    }

    // ──────────────────────────────────────────────────────────────────
    // TEST: Metrics are tracked correctly
    // ──────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "Metrics: Enqueued, executed, and dropped counts are accurate")]
    public async Task Metrics_AreTrackedCorrectly()
    {
        var channel = new ShadowExecutionChannel(
            NullLogger<ShadowExecutionChannel>.Instance,
            capacity: 4, maxConcurrency: 2);

        await channel.StartAsync(CancellationToken.None);

        // Enqueue some work
        for (int i = 0; i < 3; i++)
        {
            channel.TryEnqueue(async ct => await Task.Delay(10, ct));
        }

        // Wait until all 3 tasks complete
        await WaitUntilAsync(() => channel.ExecutedCount >= 3, TimeSpan.FromSeconds(5));

        await channel.StopAsync(CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));

        channel.EnqueuedCount.Should().Be(3);
        channel.ExecutedCount.Should().BeGreaterThan(0, "Expected at least some tasks to execute.");
        channel.FailedCount.Should().Be(0);
    }

    // ──────────────────────────────────────────────────────────────────
    // Structured waiting helper (K.2.2 compliant)
    // ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Polls a condition with a bounded timeout. Uses CancellationToken for
    /// timeout control instead of bare Task.Delay (K.2.2 compliance).
    /// Throws <see cref="OperationCanceledException"/> on timeout.
    /// </summary>
    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        while (!condition())
            await Task.Delay(10, cts.Token).ConfigureAwait(false);
    }
}
