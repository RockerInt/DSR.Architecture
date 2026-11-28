using System.Diagnostics;
using FluentAssertions;
using Xunit;
using Dsr.Architecture.Observability.Outcome;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Observability.Tests;

/// <summary>
/// Asserts <see cref="OutcomeTelemetry.Annotate"/> writes the ratified
/// activity tag set and never fabricates a span when none is active.
/// </summary>
public sealed class OutcomeTelemetryTests
{
    private static readonly ActivitySource TestSource = CreateAlwaysOnSource();

    [Fact]
    public void Annotate_Is_NoOp_When_Activity_Is_Null()
    {
        var outcome = Outcome<int>.Success(42);
        var act = () => OutcomeTelemetry.Annotate(null, outcome);
        act.Should().NotThrow();
    }

    [Fact]
    public void Annotate_Success_Writes_Outcome_Success_Tag_Only()
    {
        using var activity = TestSource.StartActivity("test") ?? Activity.Current!;
        OutcomeTelemetry.Annotate(activity, Outcome<int>.Success(42));

        activity.GetTagItem(OutcomeTelemetry.TagOutcome).Should().Be("success");
        activity.GetTagItem(OutcomeTelemetry.TagErrorCode).Should().BeNull();
        activity.GetTagItem(OutcomeTelemetry.TagErrorCategory).Should().BeNull();
        activity.Status.Should().Be(ActivityStatusCode.Unset);
    }

    [Fact]
    public void Annotate_Failure_Writes_Full_Tag_Set_And_Error_Status()
    {
        using var activity = TestSource.StartActivity("test") ?? Activity.Current!;
        OutcomeTelemetry.Annotate(activity, Outcome<int>.Failure(
            new Error(ErrorCatalog.PersistenceConcurrency, ErrorCategory.Concurrency, "boom")));

        activity.GetTagItem(OutcomeTelemetry.TagOutcome).Should().Be("failure");
        activity.GetTagItem(OutcomeTelemetry.TagErrorCode).Should().Be("dsr.persistence.concurrency");
        activity.GetTagItem(OutcomeTelemetry.TagErrorCategory).Should().Be("Concurrency");
        activity.Status.Should().Be(ActivityStatusCode.Error);
    }

    [Fact]
    public void Annotate_NullOutcome_Throws()
    {
        using var activity = TestSource.StartActivity("test");
        var act = () => OutcomeTelemetry.Annotate(activity, null!);
        act.Should().Throw<ArgumentNullException>();
    }

    private static ActivitySource CreateAlwaysOnSource()
    {
        var src = new ActivitySource("Dsr.Architecture.Observability.Tests");
        // Globally register a listener that samples everything — required
        // for Activity.StartActivity to actually return a live span in
        // non-hosted test contexts.
        ActivitySource.AddActivityListener(new ActivityListener
        {
            ShouldListenTo    = s => s.Name == "Dsr.Architecture.Observability.Tests",
            Sample            = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStarted   = _ => { },
            ActivityStopped   = _ => { },
        });
        return src;
    }
}
