using System.Diagnostics;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Telemetry;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Telemetry;

/// <summary>
/// Unit tests for <see cref="NatsActivityEnrichment"/>. Covers the five
/// Step-16 contract invariants:
/// <list type="number">
///   <item><description>Required attributes always set on every enrichment call.</description></item>
///   <item><description>Attribute names match the Kafka provider's taxonomy.</description></item>
///   <item><description>NATS-specific attributes are set only when applicable (stream / consumer parameters non-null).</description></item>
///   <item><description>No null or invalid values emitted — argument null checks throw; nullable optional parameters silently skip.</description></item>
///   <item><description>Deterministic output — identical inputs yield identical tag sets.</description></item>
/// </list>
/// </summary>
public sealed class NatsActivityEnrichmentTests
{
    // ── 1. Required attributes always set ────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichPublish_Sets_All_Cross_Provider_And_Nats_Attributes()
    {
        using var activity = StartActivity("publish");

        NatsActivityEnrichment.EnrichPublish(activity, "orders.created", stream: null);

        activity.GetTagItem(NatsActivityEnrichment.MessagingSystem).Should().Be(NatsActivityEnrichment.SystemValue);
        activity.GetTagItem(NatsActivityEnrichment.MessagingDestinationName).Should().Be("orders.created");
        activity.GetTagItem(NatsActivityEnrichment.MessagingOperation).Should().Be(NatsActivityEnrichment.OperationPublish);
        activity.GetTagItem(NatsActivityEnrichment.NatsSubject).Should().Be("orders.created");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichConsume_Sets_All_Cross_Provider_And_Nats_Attributes()
    {
        using var activity = StartActivity("consume");

        NatsActivityEnrichment.EnrichConsume(activity, "orders.created", consumer: null);

        activity.GetTagItem(NatsActivityEnrichment.MessagingSystem).Should().Be(NatsActivityEnrichment.SystemValue);
        activity.GetTagItem(NatsActivityEnrichment.MessagingDestinationName).Should().Be("orders.created");
        activity.GetTagItem(NatsActivityEnrichment.MessagingOperation).Should().Be(NatsActivityEnrichment.OperationConsume);
        activity.GetTagItem(NatsActivityEnrichment.NatsSubject).Should().Be("orders.created");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichDlq_Sets_All_Cross_Provider_Nats_And_Reason_Attributes()
    {
        using var activity = StartActivity("dlq");

        NatsActivityEnrichment.EnrichDlq(activity, "orders.created", reason: "poison-verdict");

        activity.GetTagItem(NatsActivityEnrichment.MessagingSystem).Should().Be(NatsActivityEnrichment.SystemValue);
        activity.GetTagItem(NatsActivityEnrichment.MessagingDestinationName).Should().Be("orders.created");
        activity.GetTagItem(NatsActivityEnrichment.MessagingOperation).Should().Be(NatsActivityEnrichment.OperationDlq);
        activity.GetTagItem(NatsActivityEnrichment.NatsSubject).Should().Be("orders.created");
        activity.GetTagItem(NatsActivityEnrichment.NatsDlqReason).Should().Be("poison-verdict");
    }

    // ── 2. Attribute-name / value taxonomy is pinned ─────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Attribute_Keys_Match_Cross_Provider_Taxonomy_Contract()
    {
        NatsActivityEnrichment.MessagingSystem.Should().Be("messaging.system");
        NatsActivityEnrichment.MessagingDestinationName.Should().Be("messaging.destination.name");
        NatsActivityEnrichment.MessagingOperation.Should().Be("messaging.operation");
        NatsActivityEnrichment.NatsSubject.Should().Be("messaging.nats.subject");
        NatsActivityEnrichment.NatsStream.Should().Be("messaging.nats.stream");
        NatsActivityEnrichment.NatsConsumer.Should().Be("messaging.nats.consumer");
        NatsActivityEnrichment.NatsDeliveryCount.Should().Be("messaging.nats.delivery_count");
        NatsActivityEnrichment.NatsDlqReason.Should().Be("messaging.nats.dlq_reason");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void System_Value_Is_Nats()
    {
        NatsActivityEnrichment.SystemValue.Should().Be("nats");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Operation_Values_Are_Publish_Receive_Dlq()
    {
        NatsActivityEnrichment.OperationPublish.Should().Be("publish");
        NatsActivityEnrichment.OperationConsume.Should().Be("receive");
        NatsActivityEnrichment.OperationDlq.Should().Be("dlq");
    }

    // ── 3. NATS-specific attributes only when applicable ─────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichPublish_Omits_Stream_When_Null()
    {
        using var activity = StartActivity("publish");

        NatsActivityEnrichment.EnrichPublish(activity, "orders.created", stream: null);

        activity.GetTagItem(NatsActivityEnrichment.NatsStream).Should().BeNull(
            "stream tag must be absent when the core-NATS path is used (no stream)");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichPublish_Sets_Stream_When_Provided()
    {
        using var activity = StartActivity("publish");

        NatsActivityEnrichment.EnrichPublish(activity, "orders.created", stream: "ORDERS");

        activity.GetTagItem(NatsActivityEnrichment.NatsStream).Should().Be("ORDERS");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichConsume_Omits_Consumer_When_Null()
    {
        using var activity = StartActivity("consume");

        NatsActivityEnrichment.EnrichConsume(activity, "orders.created", consumer: null);

        activity.GetTagItem(NatsActivityEnrichment.NatsConsumer).Should().BeNull(
            "consumer tag must be absent on queue-group subscriptions with no durable consumer");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichConsume_Sets_Consumer_When_Provided()
    {
        using var activity = StartActivity("consume");

        NatsActivityEnrichment.EnrichConsume(activity, "orders.created", consumer: "orders-workers");

        activity.GetTagItem(NatsActivityEnrichment.NatsConsumer).Should().Be("orders-workers");
    }

    // ── 4. No null/invalid values emitted ────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichPublish_Rejects_Null_Activity()
    {
        Action act = () => NatsActivityEnrichment.EnrichPublish(null!, "s", null);

        act.Should().Throw<ArgumentNullException>().WithParameterName("activity");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichPublish_Rejects_Null_Subject()
    {
        using var activity = StartActivity("publish");

        Action act = () => NatsActivityEnrichment.EnrichPublish(activity, null!, null);

        act.Should().Throw<ArgumentNullException>().WithParameterName("subject");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichConsume_Rejects_Null_Activity()
    {
        Action act = () => NatsActivityEnrichment.EnrichConsume(null!, "s", null);

        act.Should().Throw<ArgumentNullException>().WithParameterName("activity");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichConsume_Rejects_Null_Subject()
    {
        using var activity = StartActivity("consume");

        Action act = () => NatsActivityEnrichment.EnrichConsume(activity, null!, null);

        act.Should().Throw<ArgumentNullException>().WithParameterName("subject");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichDlq_Rejects_Null_Activity()
    {
        Action act = () => NatsActivityEnrichment.EnrichDlq(null!, "s", "r");

        act.Should().Throw<ArgumentNullException>().WithParameterName("activity");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichDlq_Rejects_Null_Subject()
    {
        using var activity = StartActivity("dlq");

        Action act = () => NatsActivityEnrichment.EnrichDlq(activity, null!, "r");

        act.Should().Throw<ArgumentNullException>().WithParameterName("subject");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EnrichDlq_Rejects_Null_Reason()
    {
        using var activity = StartActivity("dlq");

        Action act = () => NatsActivityEnrichment.EnrichDlq(activity, "s", null!);

        act.Should().Throw<ArgumentNullException>().WithParameterName("reason");
    }

    // ── 5. Deterministic output ──────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Same_Publish_Inputs_Produce_Same_Tag_Set()
    {
        using var a = StartActivity("publish");
        using var b = StartActivity("publish");

        NatsActivityEnrichment.EnrichPublish(a, "orders.created", "ORDERS");
        NatsActivityEnrichment.EnrichPublish(b, "orders.created", "ORDERS");

        TagsOf(a).Should().BeEquivalentTo(TagsOf(b),
            "enrichment must be deterministic — identical inputs yield identical tag sets");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Same_Consume_Inputs_Produce_Same_Tag_Set()
    {
        using var a = StartActivity("consume");
        using var b = StartActivity("consume");

        NatsActivityEnrichment.EnrichConsume(a, "orders.created", "orders-workers");
        NatsActivityEnrichment.EnrichConsume(b, "orders.created", "orders-workers");

        TagsOf(a).Should().BeEquivalentTo(TagsOf(b));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Same_Dlq_Inputs_Produce_Same_Tag_Set()
    {
        using var a = StartActivity("dlq");
        using var b = StartActivity("dlq");

        NatsActivityEnrichment.EnrichDlq(a, "orders.created", "poison-verdict");
        NatsActivityEnrichment.EnrichDlq(b, "orders.created", "poison-verdict");

        TagsOf(a).Should().BeEquivalentTo(TagsOf(b));
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    private static Activity StartActivity(string name)
    {
        // Activity.Start populates its own Id and timestamps; we don't need an
        // ActivitySource + listener just to hold tags. SetTag writes are
        // unconditional regardless of IsAllDataRequested.
        var activity = new Activity(name);
        activity.Start();
        return activity;
    }

    private static IReadOnlyDictionary<string, object?> TagsOf(Activity activity) =>
        activity.TagObjects.ToDictionary(t => t.Key, t => t.Value, StringComparer.Ordinal);
}
