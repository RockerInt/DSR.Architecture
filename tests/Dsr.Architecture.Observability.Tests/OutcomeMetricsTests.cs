using System.Diagnostics.Metrics;
using FluentAssertions;
using Xunit;
using Dsr.Architecture.Observability.Outcome;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Observability.Tests;

/// <summary>
/// Asserts <see cref="OutcomeMetrics"/> emits the counter with the
/// ratified bounded tag set. Uses <see cref="MeterListener"/> to intercept
/// instrument measurements deterministically — no external OTel SDK needed.
/// </summary>
public sealed class OutcomeMetricsTests
{
    [Fact]
    public void Record_Failure_Emits_Four_Tags()
    {
        using var metrics = new OutcomeMetrics();
        var recorded = new List<Measurement>();

        using var listener = BuildListener(metrics.Meter, recorded);

        metrics.Record("CreateOrder", Outcome<int>.Failure(
            new Error(ErrorCatalog.ValidationFailed, ErrorCategory.Validation, "bad")));

        recorded.Should().HaveCount(1);
        var m = recorded[0];
        m.Value.Should().Be(1);
        m.Tags["request"].Should().Be("CreateOrder");
        m.Tags["outcome"].Should().Be("failure");
        m.Tags["category"].Should().Be("Validation");
        m.Tags["code"].Should().Be("dsr.validation.failed");
    }

    [Fact]
    public void Record_Success_Emits_Outcome_Success_With_None_Code_And_Category()
    {
        using var metrics = new OutcomeMetrics();
        var recorded = new List<Measurement>();
        using var listener = BuildListener(metrics.Meter, recorded);

        metrics.Record("ListOrders", Outcome<int>.Success(42));

        recorded.Should().HaveCount(1);
        recorded[0].Tags["outcome"].Should().Be("success");
        recorded[0].Tags["category"].Should().Be("none");
        recorded[0].Tags["code"].Should().Be("none");
    }

    [Fact]
    public void Record_Null_Outcome_Throws()
    {
        using var metrics = new OutcomeMetrics();
        var act = () => metrics.Record("X", null!);
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Record_Blank_Request_Throws()
    {
        using var metrics = new OutcomeMetrics();
        var act = () => metrics.Record("   ", Outcome<int>.Success(1));
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Meter_Name_And_Instrument_Name_Match_Ratified_Contract()
    {
        using var metrics = new OutcomeMetrics();
        metrics.Meter.Name.Should().Be("Dsr.Architecture.Observability");
        metrics.PipelineOutcomes.Name.Should().Be("dsr.application.outcome");
    }

    // -------- MeterListener harness --------------------------------------

    private static MeterListener BuildListener(Meter meter, List<Measurement> sink)
    {
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (ReferenceEquals(instrument.Meter, meter))
                    l.EnableMeasurementEvents(instrument);
            },
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            var map = new Dictionary<string, object?>(tags.Length);
            foreach (var t in tags) map[t.Key] = t.Value;
            sink.Add(new Measurement(instrument.Name, value, map));
        });
        listener.Start();
        return listener;
    }

    private sealed record Measurement(string Name, long Value, IReadOnlyDictionary<string, object?> Tags);
}
