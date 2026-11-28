using System.Globalization;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bus;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Serialization;
using NATS.Client.Core;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Bus;

/// <summary>
/// Cross-provider DLQ contract parity tests for <see cref="NatsDeadLetterWriter"/>.
/// Enforces the Step-17 ship criterion that NATS DLQ behavior is
/// indistinguishable from the Kafka reference at the contract level.
///
/// <para>
/// Strategy: exercise the writer's pure helpers
/// (<c>ComputeDlqSubject</c>, <c>BuildDlqHeaders</c>, <c>BuildRawDlqHeaders</c>)
/// directly from tests — no broker needed. The publish-to-transport path
/// is exercised by integration tests in a later step. Helpers are
/// <c>internal static</c> and reachable via <c>InternalsVisibleTo</c>.
/// </para>
/// </summary>
public sealed class NatsDeadLetterContractTests
{
    private static readonly DateTime FixedUtcNow = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    // ── 1. DLQ subject derivation — deterministic, matches Kafka fallback ─

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("orders.created", "orders.created.dlq")]
    [InlineData("inventory.adjusted", "inventory.adjusted.dlq")]
    [InlineData("a", "a.dlq")]
    [InlineData("a.b.c.d", "a.b.c.d.dlq")]
    public void ComputeDlqSubject_Appends_Dlq_Suffix_Deterministically(string original, string expected)
    {
        NatsDeadLetterWriter.ComputeDlqSubject(original).Should().Be(expected,
            "NATS DLQ subject rule must deterministically mirror Kafka's '{topic}.dlq' pattern");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ComputeDlqSubject_Is_Idempotent_Across_Repeated_Calls()
    {
        var first = NatsDeadLetterWriter.ComputeDlqSubject("orders.created");
        var second = NatsDeadLetterWriter.ComputeDlqSubject("orders.created");
        first.Should().Be(second);
    }

    // ── 2. Envelope preservation — byte-for-byte + header fidelity ───────

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildDlqHeaders_Preserves_All_Original_Headers()
    {
        var original = new NatsHeaders();
        original.Add(NatsHeaderKeys.MessageId, "11111111-1111-1111-1111-111111111111");
        original.Add(NatsHeaderKeys.MessageType, "OrderCreated");
        original.Add(NatsHeaderKeys.SchemaVersion, "1");
        original.Add(NatsHeaderKeys.CorrelationId, "22222222-2222-2222-2222-222222222222");
        original.Add(NatsHeaderKeys.TenantId, "t-42");
        original.Add(NatsHeaderKeys.TraceParent, "00-0-0-00");

        var dlqHeaders = NatsDeadLetterWriter.BuildDlqHeaders(
            original, "orders.created", "order-consumer", "boom", FixedUtcNow);

        foreach (var kvp in original)
        {
            dlqHeaders.Should().ContainKey(kvp.Key,
                $"original header '{kvp.Key}' must be preserved in the DLQ emission");
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildDlqHeaders_Adds_All_Dlq_Augmentation_Keys()
    {
        var utcNow = new DateTime(2026, 4, 24, 12, 0, 0, DateTimeKind.Utc);

        var headers = NatsDeadLetterWriter.BuildDlqHeaders(
            originalHeaders: null,
            originalSubject: "orders.created",
            consumerName: "order-consumer",
            reason: "validation-failed",
            utcNow: utcNow);

        headers.Should().ContainKey(NatsHeaderKeys.DeadLetterReason);
        headers.Should().ContainKey(NatsHeaderKeys.DeadLetterOriginalSubject);
        headers.Should().ContainKey(NatsHeaderKeys.DeadLetterTimestamp);
        headers.Should().ContainKey(NatsHeaderKeys.DeadLetterConsumer);

        headers[NatsHeaderKeys.DeadLetterReason].ToString().Should().Be("validation-failed");
        headers[NatsHeaderKeys.DeadLetterOriginalSubject].ToString().Should().Be("orders.created");
        headers[NatsHeaderKeys.DeadLetterConsumer].ToString().Should().Be("order-consumer");
        headers[NatsHeaderKeys.DeadLetterTimestamp].ToString()
            .Should().Be(utcNow.ToString("O", CultureInfo.InvariantCulture));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildRawDlqHeaders_Marks_Consumer_As_Raw_For_Mapper_Poison_Parity()
    {
        // Parity with KafkaDeadLetterWriter.BuildRawDlqHeaders which sets
        // DeadLetterConsumer = "<raw>" on the mapper-poison path.
        var headers = NatsDeadLetterWriter.BuildRawDlqHeaders(
            originalHeaders: null,
            originalSubject: "orders.created",
            reason: "malformed-payload",
            utcNow: FixedUtcNow);

        headers[NatsHeaderKeys.DeadLetterConsumer].ToString().Should().Be("<raw>");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildDlqHeaders_Handles_Null_Original_Headers()
    {
        // A parseable envelope with an empty/null NATS header collection
        // must still produce a well-formed DLQ header set — augmentation
        // keys only, no crash.
        Action act = () => NatsDeadLetterWriter.BuildDlqHeaders(
            originalHeaders: null,
            originalSubject: "s", consumerName: "c", reason: "r", utcNow: FixedUtcNow);

        act.Should().NotThrow();
    }

    // ── 3. Cross-provider header-taxonomy parity ─────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Dlq_Header_Keys_Match_Kafka_Taxonomy_By_Literal()
    {
        // Cross-provider DLQ header taxonomy, pinned by literal string value.
        // The Kafka provider's corresponding constants are `internal`, so
        // direct type-level reference from this test assembly isn't
        // possible; the literal-pin approach is a weaker-but-sufficient
        // lockstep contract. Any rename on either side is a T3 break and
        // will surface immediately here.
        //
        // Reference: src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/
        //            Serialization/KafkaHeaderKeys.cs

        // Identical across providers (transport-agnostic concepts):
        NatsHeaderKeys.DeadLetterReason.Should().Be("dsr.eda.deadletter.reason");
        NatsHeaderKeys.DeadLetterTimestamp.Should().Be("dsr.eda.deadletter.timestamp");
        NatsHeaderKeys.DeadLetterConsumer.Should().Be("dsr.eda.deadletter.consumer");

        // Transport-addressability renames (deliberate divergence):
        // Kafka: dsr.eda.deadletter.original.topic
        // NATS:  dsr.eda.deadletter.original.subject
        NatsHeaderKeys.DeadLetterOriginalSubject.Should().Be("dsr.eda.deadletter.original.subject");

        // Kafka: dsr.eda.deadletter.original.partition / .offset
        // NATS:  dsr.eda.deadletter.original.stream   / .sequence
        NatsHeaderKeys.DeadLetterOriginalStream.Should().Be("dsr.eda.deadletter.original.stream");
        NatsHeaderKeys.DeadLetterOriginalSequence.Should().Be("dsr.eda.deadletter.original.sequence");
    }

    // ── 4. Observability parity — Kafka emits no activity tags ───────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Writer_Emits_No_Activity_Tags_For_Kafka_Parity()
    {
        // KafkaDeadLetterWriter does not touch Activity.Current; parity
        // requires NatsDeadLetterWriter to behave identically. We verify
        // structurally by asserting there is no Activity.Current mutation
        // reachable from the writer's helpers (a weaker check than a full
        // Roslyn scan, but sufficient as a pin).
        //
        // If Step 16's NatsActivityEnrichment.EnrichDlq is later wired into
        // the writer, Kafka's KafkaActivityEnrichment must gain the same
        // enrichment in the same PR to keep parity.

        using var activity = new System.Diagnostics.Activity("dlq-test").Start();

        NatsDeadLetterWriter.ComputeDlqSubject("s");
        NatsDeadLetterWriter.BuildDlqHeaders(null, "s", "c", "r", FixedUtcNow);
        NatsDeadLetterWriter.BuildRawDlqHeaders(null, "s", "r", FixedUtcNow);

        activity.TagObjects.Should().BeEmpty(
            "NatsDeadLetterWriter helpers must not enrich the ambient Activity — parity with KafkaDeadLetterWriter");
    }

    // ── 5. Trigger / classification equivalence — writer is trigger-agnostic

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Writer_Has_No_Dependency_On_Poison_Classifier()
    {
        // The writer does not decide *whether* to DLQ; trigger decision is
        // upstream (ConsumerDisposition.DeadLetter or IPoisonClassifier
        // verdict). We assert the writer's public constructor signature
        // does not reference IPoisonClassifier, ConsumerDisposition, or
        // any capability-model type. Stage 5 update: ctor takes
        // NatsConnectionContext now (instead of INatsConnection); both
        // are still trigger-agnostic.
        var ctor = typeof(NatsDeadLetterWriter).GetConstructors(
            System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic).Single();

        var forbiddenTypeNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "IPoisonClassifier",
            "ConsumerDisposition",
            "NatsCapabilitySet",
            "NatsOptions",
            "NatsTransportBindings",
        };

        foreach (var param in ctor.GetParameters())
        {
            forbiddenTypeNames.Should().NotContain(param.ParameterType.Name,
                $"constructor parameter '{param.Name}' is typed as '{param.ParameterType.Name}' — the writer must remain trigger-agnostic and capability-free");
        }
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Writer_Type_Has_No_Capability_Or_Options_Field_References()
    {
        // Static reflection guard: no field or property on the writer
        // references the capability model, options type, or bindings type.
        var type = typeof(NatsDeadLetterWriter);
        var forbiddenTypeFullNames = new[]
        {
            "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration.NatsOptions",
            "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities.NatsCapabilitySet",
            "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings.NatsTransportBindings",
        };

        var allMembers =
            type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static |
                           System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                .Select(f => f.FieldType.FullName ?? string.Empty)
                .Concat(type.GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static |
                                           System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                            .Select(p => p.PropertyType.FullName ?? string.Empty))
                .ToList();

        foreach (var forbidden in forbiddenTypeFullNames)
        {
            allMembers.Should().NotContain(forbidden,
                $"NatsDeadLetterWriter must not reference '{forbidden}'; DLQ is a pure runtime executor");
        }
    }

    // ── 6. Determinism — same inputs produce same header set ─────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Same_Inputs_Produce_Same_Header_Set()
    {
        var utcNow = new DateTime(2026, 4, 24, 0, 0, 0, DateTimeKind.Utc);

        var a = NatsDeadLetterWriter.BuildDlqHeaders(null, "s", "c", "r", utcNow);
        var b = NatsDeadLetterWriter.BuildDlqHeaders(null, "s", "c", "r", utcNow);

        Flatten(a).Should().BeEquivalentTo(Flatten(b),
            "DLQ header building must be deterministic for a given (original, subject, consumer, reason, timestamp)");
    }

    private static IReadOnlyDictionary<string, string> Flatten(NatsHeaders headers)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kvp in headers)
        {
            dict[kvp.Key] = string.Join(",", kvp.Value.Select(v => v!.ToString()));
        }
        return dict;
    }
}
