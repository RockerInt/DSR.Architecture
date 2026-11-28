using System.Diagnostics;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Observability.Outcome;

/// <summary>
/// Activity-span enrichment seam for V2 outcomes. Pure static API — no
/// DI required at the call site. Behaviors / consumers call
/// <see cref="Annotate"/> at exactly one place in the pipeline (outermost
/// behavior) so tags aren't double-written.
/// Tag schema is ratified in
/// <c>docs/Observability/OutcomeTelemetrySchema.md §OTel Activity tags</c>.
/// </summary>
public static class OutcomeTelemetry
{
    /// <summary>Activity tag — success|failure.</summary>
    public const string TagOutcome       = "dsr.outcome";

    /// <summary>Activity tag — catalog ErrorCode dotted form (only on failure).</summary>
    public const string TagErrorCode     = "dsr.error.code";

    /// <summary>Activity tag — ErrorCategory enum name (only on failure).</summary>
    public const string TagErrorCategory = "dsr.error.category";

    /// <summary>
    /// Annotates <paramref name="activity"/> with outcome tags derived
    /// from <paramref name="outcome"/>. No-op when the activity is null.
    /// Never fabricates a span — if the caller hasn't started one,
    /// the annotation is silently dropped (pipeline instrumentation is
    /// the caller's responsibility).
    /// </summary>
    public static void Annotate(Activity? activity, IResult outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (activity is null) return;

        if (outcome.IsSuccess)
        {
            activity.SetTag(TagOutcome, "success");
            return;
        }

        activity.SetTag(TagOutcome, "failure");

        var errorCount = outcome.Errors?.Count ?? 0;
        if (errorCount == 0)
        {
            // default(Outcome) or uninitialized failure — tag with the
            // sentinel Critical category so traces remain classifiable.
            activity.SetTag(TagErrorCode,     "dsr.critical.unknown");
            activity.SetTag(TagErrorCategory, ErrorCategory.Critical.ToString());
            activity.SetStatus(ActivityStatusCode.Error, "uninitialized outcome");
            return;
        }

        var primary = outcome.Errors![0];
        activity.SetTag(TagErrorCode,     primary.Code.ToString());
        activity.SetTag(TagErrorCategory, primary.Category.ToString());

        // Span *status* for failure — OTel convention is to flip the status
        // on handled errors so trace consumers can distinguish them from
        // uncaught exceptions (which activity.RecordException handles).
        activity.SetStatus(ActivityStatusCode.Error, primary.Message);
    }
}
