using System.Diagnostics.Metrics;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Observability.Outcome;

/// <summary>
/// Owns the framework-wide V2 outcome <see cref="Meter"/> and the
/// <c>dsr.application.outcome</c> counter. Every V2 pipeline (Application
/// use-case pipeline, EDA consumer, API edge) emits through this single seam.
/// </summary>
public sealed class OutcomeMetrics : IDisposable
{
    /// <summary>OTel meter name — registered as the single framework V2 outcome meter.</summary>
    public const string MeterName = "Dsr.Architecture.Observability";

    /// <summary>OTel meter version; bumped when the tag set changes (see <c>docs/Observability/OutcomeTelemetrySchema.md</c>).</summary>
    public const string MeterVersion = "1.0.0";

    /// <summary>Counter instrument name — stable wire contract.</summary>
    public const string OutcomeCounterName = "dsr.application.outcome";

    public Meter          Meter            { get; }
    public Counter<long>  PipelineOutcomes { get; }

    public OutcomeMetrics()
    {
        Meter = new Meter(MeterName, MeterVersion);
        PipelineOutcomes = Meter.CreateCounter<long>(
            OutcomeCounterName,
            unit: "{outcomes}",
            description: "V2 pipeline outcomes: success/failure, catalog-backed ErrorCode + ErrorCategory. Bounded cardinality.");
    }

    /// <summary>
    /// Emits one outcome data point with the bounded tag set from
    /// <c>docs/Observability/OutcomeTelemetrySchema.md §1</c>.
    /// </summary>
    public void Record(string request, IResult outcome)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request);
        ArgumentNullException.ThrowIfNull(outcome);

        var outcomeLabel = outcome.IsSuccess ? "success" : "failure";
        var category     = outcome.PrimaryCategory?.ToString() ?? "none";
        var errorCount   = outcome.Errors?.Count ?? 0;
        var code         = errorCount > 0 ? outcome.Errors![0].Code.ToString() : "none";

        PipelineOutcomes.Add(1,
            new KeyValuePair<string, object?>("request",  request),
            new KeyValuePair<string, object?>("outcome",  outcomeLabel),
            new KeyValuePair<string, object?>("category", category),
            new KeyValuePair<string, object?>("code",     code));
    }

    public void Dispose() => Meter.Dispose();
}
