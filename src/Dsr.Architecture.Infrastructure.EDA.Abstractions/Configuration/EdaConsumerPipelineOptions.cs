namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;

/// <summary>
/// Mirrors <c>Application.Settings.ApplicationPipelineOptions</c> shape so
/// LLMs and humans recognise the pattern. <c>TraceContext</c>,
/// <c>ExceptionHandling</c>, and <c>RetryClassifier</c> middleware are
/// mandatory and not toggleable. The toggles below control the optional
/// middleware composed by
/// <c>Infrastructure.EDA.Pipeline.ConsumerPipelineFactory.CreatePipelineFactory</c>.
/// </summary>
public sealed class EdaConsumerPipelineOptions
{
    /// <summary>Emit per-handler OTEL span + Consumed counter + ConsumeDuration + ConsumerLag. Default: true.</summary>
    public bool UseMetrics { get; set; } = true;

    /// <summary>Dedup via <c>IInboxStore.TryRecordProcessedAsync</c>. Default: true.</summary>
    public bool UseInboxIdempotency { get; set; } = true;
}
