using System.Diagnostics;
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Dsr.Architecture.Infrastructure.Caching.Observability;
using Dsr.Architecture.Infrastructure.Caching.Tests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace Dsr.Architecture.Infrastructure.Caching.Tests.Observability;

/// <summary>
/// Validates that <see cref="CacheTelemetry"/> emits correct System.Diagnostics.Metrics
/// counters and histograms for cache operations (K.3.4 compliance).
///
/// Uses <see cref="TestTelemetryCollector"/> with <c>MeterListener</c> integration
/// (Testing-Governance-Plan §5.5, Phase 5) to capture metric measurements from
/// the <c>Dsr.Architecture.Caching</c> meter.
///
/// Assertions verify:
///   - Counter names match production instrument names
///   - Hit/miss operations emit correct counters with bounded tags
///   - Histogram records duration values
///   - Resilience events (circuit breaker, fallback, retry) emit counters
///   - Cache warming lifecycle emits start/complete/failure counters
///   - Tags use bounded sets (observability-standards rule 5-6)
/// </summary>
[Trait("Category", "Observability")]
public class CacheMetricsTelemetryTests
{
    private const string MeterName = CacheTelemetry.ServiceName; // "Dsr.Architecture.Caching"
    private const string ActivitySourceName = CacheTelemetry.ServiceName;

    // ── Hit / Miss counters ─────────────────────────────────────────────

    [Fact(DisplayName = "RecordHit emits cache.hits counter with layer tag")]
    public void RecordHit_ShouldEmit_HitCounter_WithLayerTag()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName, MeterName);

        CacheTelemetry.RecordHit("orders:123", layer: "L1");
        CacheTelemetry.RecordHit("orders:456", layer: "L2");

        var hits = collector.FindMeasurements("cache.hits");
        hits.Should().HaveCount(2, "each RecordHit call should produce one measurement");

        var l1Hit = collector.FindMeasurements("cache.hits", "layer", "L1");
        l1Hit.Should().ContainSingle("one hit was tagged as L1");
        l1Hit[0].GetTag("key").Should().Be("orders:123");

        var l2Hit = collector.FindMeasurements("cache.hits", "layer", "L2");
        l2Hit.Should().ContainSingle("one hit was tagged as L2");
    }

    [Fact(DisplayName = "RecordMiss emits cache.misses counter")]
    public void RecordMiss_ShouldEmit_MissCounter()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName, MeterName);

        CacheTelemetry.RecordMiss("products:789", layer: "L1");

        var misses = collector.FindMeasurements("cache.misses");
        misses.Should().ContainSingle();
        misses[0].GetTag("layer").Should().Be("L1");
    }

    // ── Layer-specific counters ─────────────────────────────────────────

    [Fact(DisplayName = "RecordL1Hit and RecordL2Hit emit layer-specific counters")]
    public void LayerSpecific_ShouldEmit_DedicatedCounters()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName, MeterName);

        CacheTelemetry.RecordL1Hit("key-a");
        CacheTelemetry.RecordL1Hit("key-b");
        CacheTelemetry.RecordL2Hit("key-c");

        collector.SumCounter("cache.l1.hits").Should().Be(2);
        collector.SumCounter("cache.l2.hits").Should().Be(1);
    }

    [Fact(DisplayName = "RecordL1Miss and RecordL2Miss emit layer-specific miss counters")]
    public void LayerMiss_ShouldEmit_DedicatedMissCounters()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName, MeterName);

        CacheTelemetry.RecordL1Miss("key-x");
        CacheTelemetry.RecordL2Miss("key-y");
        CacheTelemetry.RecordL2Miss("key-z");

        collector.SumCounter("cache.l1.misses").Should().Be(1);
        collector.SumCounter("cache.l2.misses").Should().Be(2);
    }

    // ── Duration histogram ──────────────────────────────────────────────

    [Fact(DisplayName = "RecordHit with duration emits cache.operation.duration.ms histogram")]
    public void RecordHit_WithDuration_ShouldEmit_DurationHistogram()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName, MeterName);

        CacheTelemetry.RecordHit("key-1", layer: "L1", duration: TimeSpan.FromMilliseconds(2.5));
        CacheTelemetry.RecordHit("key-2", layer: "L2", duration: TimeSpan.FromMilliseconds(15.0));

        var durations = collector.GetHistogramValues("cache.operation.duration.ms");
        durations.Should().HaveCount(2);
        durations.Should().Contain(2.5);
        durations.Should().Contain(15.0);
    }

    [Fact(DisplayName = "RecordHit with zero duration does not emit histogram")]
    public void RecordHit_WithZeroDuration_ShouldNotEmit_Histogram()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName, MeterName);

        CacheTelemetry.RecordHit("key-no-dur", layer: "L1", duration: TimeSpan.Zero);

        collector.GetHistogramValues("cache.operation.duration.ms").Should().BeEmpty(
            "zero-duration hits should not pollute the duration histogram");
    }

    // ── Resilience counters ─────────────────────────────────────────────

    [Fact(DisplayName = "RecordCircuitBreakerOpen emits counter with state=open tag")]
    public void CircuitBreakerOpen_ShouldEmit_CounterWithStateTag()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName, MeterName);

        CacheTelemetry.RecordCircuitBreakerOpen();

        var measurements = collector.FindMeasurements(
            "cache.circuit_breaker.opened", "state", "open");
        measurements.Should().ContainSingle();
    }

    [Fact(DisplayName = "RecordFallback emits counter with reason tag")]
    public void Fallback_ShouldEmit_CounterWithReasonTag()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName, MeterName);

        CacheTelemetry.RecordFallback("distributed-timeout");

        var measurements = collector.FindMeasurements(
            "cache.fallback.used", "reason", "distributed-timeout");
        measurements.Should().ContainSingle();
    }

    [Fact(DisplayName = "RecordRetry emits counter with attempt and outcome tags")]
    public void Retry_ShouldEmit_CounterWithAttemptAndOutcome()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName, MeterName);

        CacheTelemetry.RecordRetry(attempt: 1, RetryOutcome.Succeeded);
        CacheTelemetry.RecordRetry(attempt: 2, RetryOutcome.Failed);

        var retries = collector.FindMeasurements("cache.retry.attempts");
        retries.Should().HaveCount(2);

        // ConcurrentBag does not guarantee insertion order — query by tag value
        var succeeded = collector.FindMeasurements(
            "cache.retry.attempts", "outcome", "Succeeded");
        succeeded.Should().ContainSingle();
        succeeded[0].GetTag("attempt").Should().Be(1);

        var failed = collector.FindMeasurements(
            "cache.retry.attempts", "outcome", "Failed");
        failed.Should().ContainSingle();
        failed[0].GetTag("attempt").Should().Be(2);
    }

    // ── Invalidation counters ───────────────────────────────────────────

    [Fact(DisplayName = "Invalidation broadcast and receive emit separate counters")]
    public void Invalidation_ShouldEmit_SentAndReceivedCounters()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName, MeterName);

        CacheTelemetry.RecordInvalidationBroadcast("orders:*");
        CacheTelemetry.RecordInvalidationReceived("instance-02");

        collector.SumCounter("cache.invalidation.sent").Should().Be(1);
        collector.SumCounter("cache.invalidation.received").Should().Be(1);

        var sent = collector.FindMeasurements(
            "cache.invalidation.sent", "pattern", "orders:*");
        sent.Should().ContainSingle();

        var received = collector.FindMeasurements(
            "cache.invalidation.received", "source", "instance-02");
        received.Should().ContainSingle();
    }

    // ── Warming lifecycle counters ──────────────────────────────────────

    [Fact(DisplayName = "Warming lifecycle emits start, complete, and failure counters")]
    public void WarmingLifecycle_ShouldEmit_AllPhaseCounters()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName, MeterName);

        CacheTelemetry.RecordWarmingStart(entryCount: 50);
        CacheTelemetry.RecordWarmingComplete(duration: TimeSpan.FromSeconds(3));
        CacheTelemetry.RecordWarmingFailure("stale-key", new TimeoutException("warming timeout"));

        var warming = collector.FindMeasurements("cache.warming.operations");
        warming.Should().HaveCount(3, "start + complete + failure = 3 measurements");

        var starts = collector.FindMeasurements(
            "cache.warming.operations", "type", "start");
        starts.Should().ContainSingle();
        starts[0].GetTag("entries").Should().Be(50);

        var completions = collector.FindMeasurements(
            "cache.warming.operations", "type", "complete");
        completions.Should().ContainSingle();

        var failures = collector.FindMeasurements(
            "cache.warming.operations", "type", "failure");
        failures.Should().ContainSingle();
        failures[0].GetTag("key").Should().Be("stale-key");
    }

    [Fact(DisplayName = "Warming complete records duration in histogram")]
    public void WarmingComplete_ShouldRecord_DurationHistogram()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName, MeterName);

        CacheTelemetry.RecordWarmingComplete(duration: TimeSpan.FromMilliseconds(1500));

        var durations = collector.FindMeasurements(
            "cache.operation.duration.ms", "operation", "warming");
        durations.Should().ContainSingle();
        durations[0].Value.Should().Be(1500.0);
    }

    // ── Combined: spans + metrics in same collector ─────────────────────

    [Fact(DisplayName = "Collector captures both spans and metrics simultaneously")]
    public void Collector_ShouldCapture_SpansAndMetrics_Simultaneously()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName, MeterName);

        // Trigger a metric
        CacheTelemetry.RecordL1Hit("dual-test-key");

        // Trigger a span via the ActivitySource
        using (var activity = CacheTelemetry.ActivitySource.StartActivity(
            "cache.test.dual", ActivityKind.Internal))
        {
            activity?.SetTag("cache.key", "dual-test-key");
            activity?.SetStatus(ActivityStatusCode.Ok);
        }

        // Both should be captured
        collector.SumCounter("cache.l1.hits").Should().Be(1,
            "metric should be captured alongside spans");

        var span = collector.FindByName("cache.test.dual");
        span.Should().NotBeNull("span should be captured alongside metrics");
        span!.GetTagItem("cache.key").Should().Be("dual-test-key");
        span.Status.Should().Be(ActivityStatusCode.Ok);
    }
}
