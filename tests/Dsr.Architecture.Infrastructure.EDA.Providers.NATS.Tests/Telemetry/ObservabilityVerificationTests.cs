using System.Diagnostics;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Telemetry;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Telemetry;

/// <summary>
/// Stage 6 — TASK 3. Observability verification: traces emitted correctly,
/// DLQ events observable, no missing attributes.
/// </summary>
/// <remarks>
/// Builds on Step 16's <see cref="NatsActivityEnrichmentTests"/> by asserting
/// the <em>completeness</em> of the attribute set across the three enrichment
/// surfaces (publish, consume, DLQ). For every enrichment call, every
/// required attribute (per the Kafka-parity taxonomy) must be present.
/// </remarks>
public sealed class ObservabilityVerificationTests
{
    // ── Required attributes per enrichment surface ───────────────────────

    private static readonly string[] PublishRequiredKeys =
    [
        NatsActivityEnrichment.MessagingSystem,
        NatsActivityEnrichment.MessagingDestinationName,
        NatsActivityEnrichment.MessagingOperation,
        NatsActivityEnrichment.NatsSubject,
    ];

    private static readonly string[] ConsumeRequiredKeys =
    [
        NatsActivityEnrichment.MessagingSystem,
        NatsActivityEnrichment.MessagingDestinationName,
        NatsActivityEnrichment.MessagingOperation,
        NatsActivityEnrichment.NatsSubject,
    ];

    private static readonly string[] DlqRequiredKeys =
    [
        NatsActivityEnrichment.MessagingSystem,
        NatsActivityEnrichment.MessagingDestinationName,
        NatsActivityEnrichment.MessagingOperation,
        NatsActivityEnrichment.NatsSubject,
        NatsActivityEnrichment.NatsDlqReason,
    ];

    // ── Trace verification — publish ─────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichPublish_Emits_All_Required_Attributes_When_Stream_Is_Null()
    {
        using var activity = new Activity("publish").Start();

        NatsActivityEnrichment.EnrichPublish(activity, "orders.created", stream: null);

        AssertAllPresent(activity, PublishRequiredKeys);
        // Stream is optional; verify it's absent when null.
        activity.GetTagItem(NatsActivityEnrichment.NatsStream).Should().BeNull();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichPublish_Emits_Stream_When_Provided()
    {
        using var activity = new Activity("publish").Start();

        NatsActivityEnrichment.EnrichPublish(activity, "orders.created", stream: "ORDERS");

        AssertAllPresent(activity, PublishRequiredKeys);
        activity.GetTagItem(NatsActivityEnrichment.NatsStream).Should().Be("ORDERS");
    }

    // ── Trace verification — consume ─────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichConsume_Emits_All_Required_Attributes()
    {
        using var activity = new Activity("consume").Start();

        NatsActivityEnrichment.EnrichConsume(activity, "orders.created", consumer: "order-worker");

        AssertAllPresent(activity, ConsumeRequiredKeys);
        activity.GetTagItem(NatsActivityEnrichment.NatsConsumer).Should().Be("order-worker");
    }

    // ── Trace verification — DLQ events observable ───────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichDlq_Emits_All_Required_Attributes_Including_Reason()
    {
        using var activity = new Activity("dlq").Start();

        NatsActivityEnrichment.EnrichDlq(activity, "orders.created", reason: "validation-failed");

        AssertAllPresent(activity, DlqRequiredKeys);
        activity.GetTagItem(NatsActivityEnrichment.NatsDlqReason).Should().Be("validation-failed");
        activity.GetTagItem(NatsActivityEnrichment.MessagingOperation).Should().Be(NatsActivityEnrichment.OperationDlq);
    }

    // ── No missing attributes — operation values are pinned ─────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Operation_Values_Are_Per_Kafka_Parity_Taxonomy()
    {
        // Pin the operation values that ops dashboards filter on.
        NatsActivityEnrichment.OperationPublish.Should().Be("publish");
        NatsActivityEnrichment.OperationConsume.Should().Be("receive",
            "Kafka uses 'receive' for consumer side; parity directive overrides 'process'");
        NatsActivityEnrichment.OperationDlq.Should().Be("dlq");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void System_Value_Is_Nats_Verbatim()
    {
        NatsActivityEnrichment.SystemValue.Should().Be("nats");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Cross_Provider_Attribute_Keys_Match_Kafka_Stable_OTEL_Form()
    {
        // The cross-provider keys must be observable under the same names
        // dashboards use for Kafka. Pinning by literal value because
        // KafkaHeaderKeys is internal in the Kafka provider.
        NatsActivityEnrichment.MessagingSystem.Should().Be("messaging.system");
        NatsActivityEnrichment.MessagingDestinationName.Should().Be("messaging.destination.name");
        NatsActivityEnrichment.MessagingOperation.Should().Be("messaging.operation");
    }

    // ── Trace verification — same enrichment for parity inputs ──────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Same_Enrichment_Call_Twice_Produces_Same_Tag_Snapshot()
    {
        // Determinism check — identical inputs yield identical tag sets
        // across two activities.
        using var a = new Activity("publish").Start();
        using var b = new Activity("publish").Start();

        NatsActivityEnrichment.EnrichPublish(a, "orders.created", "ORDERS");
        NatsActivityEnrichment.EnrichPublish(b, "orders.created", "ORDERS");

        SnapshotOf(a).Should().BeEquivalentTo(SnapshotOf(b));
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static void AssertAllPresent(Activity activity, IReadOnlyCollection<string> requiredKeys)
    {
        foreach (var key in requiredKeys)
        {
            activity.GetTagItem(key).Should().NotBeNull(
                $"required tag '{key}' must be set after enrichment");
        }
    }

    private static IReadOnlyDictionary<string, object?> SnapshotOf(Activity activity) =>
        activity.TagObjects.ToDictionary(t => t.Key, t => t.Value, StringComparer.Ordinal);
}
