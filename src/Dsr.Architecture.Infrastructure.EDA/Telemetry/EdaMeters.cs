using System.Diagnostics.Metrics;

namespace Dsr.Architecture.Infrastructure.EDA.Telemetry;

/// <summary>
/// Single canonical <see cref="Meter"/> for EDA metrics. Providers and
/// custom middleware MUST emit on this meter; OTEL listeners subscribe
/// by <see cref="Name"/>. Tag cardinality is bounded — no user/tenant tags.
/// </summary>
public static class EdaMeters
{
    /// <summary>Stable name registered with OTEL listeners.</summary>
    public const string Name = "Dsr.Architecture.Infrastructure.EDA";

    /// <summary>Meter version, advanced with the EDA core package version.</summary>
    public const string Version = "1.0.0";

    /// <summary>The shared <see cref="Meter"/> instance.</summary>
    public static readonly Meter Meter = new(Name, Version);

    /// <summary>Count of publish attempts. Tags: topic, message_type, result.</summary>
    public static readonly Counter<long> Published =
        Meter.CreateCounter<long>("dsr.eda.published", unit: "{message}");

    /// <summary>Latency histogram of publish enqueue. Tags: topic, message_type, result.</summary>
    public static readonly Histogram<double> PublishDuration =
        Meter.CreateHistogram<double>("dsr.eda.publish.duration", unit: "s");

    /// <summary>Outbox enqueued-to-published lag (seconds). Tags: topic.</summary>
    public static readonly Histogram<double> OutboxLag =
        Meter.CreateHistogram<double>("dsr.eda.outbox.lag", unit: "s");

    /// <summary>Count of dispatcher retries scheduled. Tags: topic.</summary>
    public static readonly Counter<long> Retries =
        Meter.CreateCounter<long>("dsr.eda.retries", unit: "{retry}");

    /// <summary>Count of messages moved to DLQ. Tags: topic, reason.</summary>
    public static readonly Counter<long> DeadLetters =
        Meter.CreateCounter<long>("dsr.eda.deadletters", unit: "{message}");

    /// <summary>Count of consumer handler invocations completed. Tags: topic, consumer, result.</summary>
    public static readonly Counter<long> Consumed =
        Meter.CreateCounter<long>("dsr.eda.consumed", unit: "{message}");

    /// <summary>Latency histogram of the consumer pipeline (excluding inbox-skip). Tags: topic, consumer, result.</summary>
    public static readonly Histogram<double> ConsumeDuration =
        Meter.CreateHistogram<double>("dsr.eda.consume.duration", unit: "s");

    /// <summary>Producer-to-consumer end-to-end lag (DequeuedAtUtc - OccurredAtUtc). Tags: topic, consumer.</summary>
    public static readonly Histogram<double> ConsumerLag =
        Meter.CreateHistogram<double>("dsr.eda.consumer.lag", unit: "s");

    /// <summary>Number of records leased per dispatcher batch iteration. Tags: (none — global tuning signal).</summary>
    public static readonly Histogram<long> LeasedBatchSize =
        Meter.CreateHistogram<long>("dsr.eda.outbox.leased_batch_size", unit: "{message}");

    /// <summary>Count of inbox dedup short-circuits (duplicate deliveries skipped). Tags: topic, consumer.</summary>
    public static readonly Counter<long> InboxDedupHits =
        Meter.CreateCounter<long>("dsr.eda.inbox.dedup_hits", unit: "{message}");
}
