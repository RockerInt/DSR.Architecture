using System.Collections.ObjectModel;
using System.Text;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Serialization;
using NATS.Client.Core;
using Xunit.Abstractions;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Serialization;

/// <summary>
/// Contract tests for the <c>NatsMessageMapper</c>. Exercises:
/// <list type="bullet">
///   <item><description>Round-trip fidelity over a seeded random envelope population.</description></item>
///   <item><description>Required-header rejection on decode (every canonical required key).</description></item>
///   <item><description>Extensions round-trip for non-reserved keys.</description></item>
///   <item><description>Reserved-key collision dropped from extensions on encode.</description></item>
///   <item><description>NATS transport-reserved prefix (<c>Nats-</c>) filtered on both sides.</description></item>
///   <item><description>CR/LF rejection in header values at encode time.</description></item>
///   <item><description>Subject-as-topic fallback when envelope omits the <c>Topic</c> header.</description></item>
/// </list>
/// </summary>
public sealed class NatsMessageMapperTests
{
    private readonly ITestOutputHelper _output;

    public NatsMessageMapperTests(ITestOutputHelper output) => _output = output;

    private const string DefaultSubject = "orders.created.v1";

    // ── Round-trip fidelity ──────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void RoundTrip_Preserves_All_Required_Fields()
    {
        var envelope = BuildEnvelope();

        var (natsHeaders, body) = NatsMessageMapper.ToNatsMessage(envelope);
        var decoded = NatsMessageMapper.FromNatsMessage(DefaultSubject, natsHeaders, body);

        decoded.Headers.MessageId.Should().Be(envelope.Headers.MessageId);
        decoded.Headers.MessageType.Should().Be(envelope.Headers.MessageType);
        decoded.Headers.SchemaVersion.Should().Be(envelope.Headers.SchemaVersion);
        decoded.Headers.CorrelationId.Should().Be(envelope.Headers.CorrelationId);
        decoded.Headers.ContentType.Should().Be(envelope.Headers.ContentType);
        decoded.Headers.OccurredAtUtc.Should().Be(envelope.Headers.OccurredAtUtc);
        decoded.Headers.Topic.Should().Be(envelope.Headers.Topic);
        decoded.Body.ToArray().Should().Equal(envelope.Body.ToArray());
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RoundTrip_Preserves_Optional_Fields_When_Populated()
    {
        var envelope = BuildEnvelope(h => h with
        {
            CausationId = Guid.Parse("11111111-2222-3333-4444-555555555555"),
            UserId = "alice",
            TenantId = "tenant-7",
            Source = "urn:dsr:orders",
            TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01",
            TraceState = "rojo=00f067aa0ba902b7",
            Baggage = "userId=alice",
            Subject = "orders.aggregate-42",
            ContentEncoding = "gzip",
            EnqueuedAtUtc = new DateTime(2026, 3, 15, 12, 0, 0, DateTimeKind.Utc),
            ExpiresAtUtc = new DateTime(2026, 3, 16, 12, 0, 0, DateTimeKind.Utc),
            IdempotencyKey = "idem-abc",
            DeliveryAttempt = 3,
        });

        var (nh, body) = NatsMessageMapper.ToNatsMessage(envelope);
        var decoded = NatsMessageMapper.FromNatsMessage(DefaultSubject, nh, body);

        decoded.Headers.CausationId.Should().Be(envelope.Headers.CausationId);
        decoded.Headers.UserId.Should().Be(envelope.Headers.UserId);
        decoded.Headers.TenantId.Should().Be(envelope.Headers.TenantId);
        decoded.Headers.Source.Should().Be(envelope.Headers.Source);
        decoded.Headers.TraceParent.Should().Be(envelope.Headers.TraceParent);
        decoded.Headers.TraceState.Should().Be(envelope.Headers.TraceState);
        decoded.Headers.Baggage.Should().Be(envelope.Headers.Baggage);
        decoded.Headers.Subject.Should().Be(envelope.Headers.Subject);
        decoded.Headers.ContentEncoding.Should().Be(envelope.Headers.ContentEncoding);
        decoded.Headers.EnqueuedAtUtc.Should().Be(envelope.Headers.EnqueuedAtUtc);
        decoded.Headers.ExpiresAtUtc.Should().Be(envelope.Headers.ExpiresAtUtc);
        decoded.Headers.IdempotencyKey.Should().Be(envelope.Headers.IdempotencyKey);
        decoded.Headers.DeliveryAttempt.Should().Be(envelope.Headers.DeliveryAttempt);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RoundTrip_PartitionKey_Is_Not_Preserved_On_The_NATS_Wire()
    {
        var envelope = BuildEnvelope(h => h with { PartitionKey = "order-42" });

        var (nh, body) = NatsMessageMapper.ToNatsMessage(envelope);
        var decoded = NatsMessageMapper.FromNatsMessage(DefaultSubject, nh, body);

        decoded.Headers.PartitionKey.Should().BeNull(
            "NATS has no native partition primitive; PartitionKey is an explicit transport-limitation.");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RoundTrip_Body_Preserved_Byte_For_Byte()
    {
        var bytes = new byte[256];
        for (var i = 0; i < bytes.Length; i++) bytes[i] = (byte)i;
        var envelope = BuildEnvelope(body: bytes);

        var (nh, body) = NatsMessageMapper.ToNatsMessage(envelope);
        var decoded = NatsMessageMapper.FromNatsMessage(DefaultSubject, nh, body);

        decoded.Body.ToArray().Should().Equal(bytes);
    }

    // ── Required-header rejection ────────────────────────────────────────

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(NatsHeaderKeys.MessageId)]
    [InlineData(NatsHeaderKeys.MessageType)]
    [InlineData(NatsHeaderKeys.SchemaVersion)]
    [InlineData(NatsHeaderKeys.CorrelationId)]
    [InlineData(NatsHeaderKeys.ContentType)]
    [InlineData(NatsHeaderKeys.OccurredAt)]
    public void FromNatsMessage_Rejects_Missing_Required_Header(string missingKey)
    {
        var envelope = BuildEnvelope();
        var (nh, body) = NatsMessageMapper.ToNatsMessage(envelope);
        nh.Remove(missingKey);

        var act = () => NatsMessageMapper.FromNatsMessage(DefaultSubject, nh, body);

        act.Should().Throw<InvalidOperationException>().WithMessage($"*{missingKey}*");
    }

    // ── Extensions round-trip ────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Extensions_NonReserved_Keys_RoundTrip()
    {
        var envelope = BuildEnvelope(h => h with
        {
            Extensions = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "x-tenant-region", "eu-west-1" },
                { "x-feature-flag", "on" },
            }),
        });

        var (nh, body) = NatsMessageMapper.ToNatsMessage(envelope);
        var decoded = NatsMessageMapper.FromNatsMessage(DefaultSubject, nh, body);

        decoded.Headers.Extensions.Should().ContainKey("x-tenant-region").WhoseValue.Should().Be("eu-west-1");
        decoded.Headers.Extensions.Should().ContainKey("x-feature-flag").WhoseValue.Should().Be("on");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Extensions_Collisions_With_Reserved_Keys_Are_Dropped_On_Encode()
    {
        // Attempt to shadow a canonical key via Extensions — canonical field must win.
        var envelope = BuildEnvelope(h => h with
        {
            UserId = "alice",
            Extensions = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { NatsHeaderKeys.UserId, "impersonator" }, // collision
                { "x-allowed", "ok" },
            }),
        });

        var (nh, body) = NatsMessageMapper.ToNatsMessage(envelope);
        var decoded = NatsMessageMapper.FromNatsMessage(DefaultSubject, nh, body);

        decoded.Headers.UserId.Should().Be("alice", "canonical UserId wins over Extensions collision");
        decoded.Headers.Extensions.Should().NotContainKey(NatsHeaderKeys.UserId);
        decoded.Headers.Extensions.Should().ContainKey("x-allowed");
    }

    // ── NATS-reserved prefix filter ──────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Extensions_With_Nats_Prefix_Are_Dropped_On_Encode()
    {
        var envelope = BuildEnvelope(h => h with
        {
            Extensions = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "Nats-Msg-Id", "spoofed" },
                { "nats-expected-stream", "spoofed" }, // case-insensitive
                { "x-legit", "ok" },
            }),
        });

        var (nh, body) = NatsMessageMapper.ToNatsMessage(envelope);

        nh.Should().NotContainKey("Nats-Msg-Id");
        nh.Should().NotContainKey("nats-expected-stream");
        nh.Should().ContainKey("x-legit");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Decode_Drops_Nats_Prefixed_Headers_From_Extensions()
    {
        var envelope = BuildEnvelope();
        var (nh, body) = NatsMessageMapper.ToNatsMessage(envelope);

        // Simulate server-injected NATS metadata on consume.
        nh["Nats-Msg-Id"] = "server-side-id";
        nh["Nats-Stream"] = "orders";
        nh["x-app-custom"] = "preserved";

        var decoded = NatsMessageMapper.FromNatsMessage(DefaultSubject, nh, body);

        decoded.Headers.Extensions.Should().NotContainKey("Nats-Msg-Id");
        decoded.Headers.Extensions.Should().NotContainKey("Nats-Stream");
        decoded.Headers.Extensions.Should().ContainKey("x-app-custom");
    }

    // ── CR/LF rejection at encode ────────────────────────────────────────

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("has\rCR")]
    [InlineData("has\nLF")]
    [InlineData("has\r\nCRLF")]
    public void ToNatsMessage_Rejects_CR_LF_In_Header_Values(string bad)
    {
        var envelope = BuildEnvelope(h => h with { UserId = bad });

        var act = () => NatsMessageMapper.ToNatsMessage(envelope);

        act.Should().Throw<InvalidOperationException>().WithMessage("*CR/LF*");
    }

    // ── Topic fallback to subject ────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void FromNatsMessage_Falls_Back_To_Subject_When_Topic_Header_Missing()
    {
        var envelope = BuildEnvelope();
        var (nh, body) = NatsMessageMapper.ToNatsMessage(envelope);
        nh.Remove(NatsHeaderKeys.Topic); // simulate a producer that omits Topic

        var decoded = NatsMessageMapper.FromNatsMessage("orders.fallback", nh, body);

        decoded.Headers.Topic.Should().Be("orders.fallback");
    }

    // ── DateTime ISO-8601 round-trip precision ───────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void DateTime_Headers_RoundTrip_To_Tick_Precision()
    {
        // Pick a DateTime with sub-second precision the "O" format preserves (100 ns ticks).
        var instant = new DateTime(2026, 4, 23, 18, 45, 12, 345, DateTimeKind.Utc).AddTicks(6789);
        var envelope = BuildEnvelope(h => h with { OccurredAtUtc = instant });

        var (nh, body) = NatsMessageMapper.ToNatsMessage(envelope);
        var decoded = NatsMessageMapper.FromNatsMessage(DefaultSubject, nh, body);

        decoded.Headers.OccurredAtUtc.Should().Be(instant);
        decoded.Headers.OccurredAtUtc.Kind.Should().Be(DateTimeKind.Utc);
    }

    // ── Seeded fuzz round-trip property ──────────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void RoundTrip_Fidelity_Under_Seeded_Fuzz()
    {
        const int seed = 0x0B17_E501;
        _output.WriteLine($"seed={seed:X}");
        var random = new Random(seed);
        const int iterations = 500;

        for (var i = 0; i < iterations; i++)
        {
            var envelope = BuildFuzzEnvelope(random);

            var (nh, body) = NatsMessageMapper.ToNatsMessage(envelope);
            var decoded = NatsMessageMapper.FromNatsMessage(envelope.Headers.Topic, nh, body);

            decoded.Headers.MessageId.Should().Be(envelope.Headers.MessageId, $"iter={i}");
            decoded.Headers.MessageType.Should().Be(envelope.Headers.MessageType, $"iter={i}");
            decoded.Headers.SchemaVersion.Should().Be(envelope.Headers.SchemaVersion, $"iter={i}");
            decoded.Headers.CorrelationId.Should().Be(envelope.Headers.CorrelationId, $"iter={i}");
            decoded.Headers.CausationId.Should().Be(envelope.Headers.CausationId, $"iter={i}");
            decoded.Headers.ContentType.Should().Be(envelope.Headers.ContentType, $"iter={i}");
            decoded.Headers.OccurredAtUtc.Should().Be(envelope.Headers.OccurredAtUtc, $"iter={i}");
            decoded.Headers.Topic.Should().Be(envelope.Headers.Topic, $"iter={i}");
            decoded.Headers.DeliveryAttempt.Should().Be(envelope.Headers.DeliveryAttempt, $"iter={i}");
            decoded.Body.ToArray().Should().Equal(envelope.Body.ToArray(), $"iter={i}");
        }
    }

    // ── Builders ─────────────────────────────────────────────────────────

    private static EventEnvelope BuildEnvelope(Func<EnvelopeHeaders, EnvelopeHeaders>? mutate = null, byte[]? body = null)
    {
        var headers = new EnvelopeHeaders
        {
            MessageId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
            MessageType = "urn:dsr:orders:order-created",
            SchemaVersion = 1,
            CorrelationId = Guid.Parse("00000000-0000-0000-0000-000000000001"),
            Topic = "orders.created",
            ContentType = "application/json",
            OccurredAtUtc = new DateTime(2026, 4, 23, 12, 0, 0, DateTimeKind.Utc),
            DeliveryAttempt = 1,
        };

        if (mutate is not null) headers = mutate(headers);

        return new EventEnvelope(headers, body ?? Encoding.UTF8.GetBytes("{}"));
    }

    private static Guid NextGuid(Random random)
    {
        var bytes = new byte[16];
        random.NextBytes(bytes);
        return new Guid(bytes);
    }

    private static EventEnvelope BuildFuzzEnvelope(Random random)
    {
        var headers = new EnvelopeHeaders
        {
            MessageId = NextGuid(random),
            MessageType = $"urn:dsr:fuzz:type-{random.Next(1, 1000)}",
            SchemaVersion = random.Next(1, 100),
            CorrelationId = NextGuid(random),
            CausationId = random.Next(2) == 0 ? NextGuid(random) : null,
            Topic = $"fuzz.topic.{random.Next(1, 1000)}",
            ContentType = "application/octet-stream",
            OccurredAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(random.NextInt64(1, TimeSpan.TicksPerDay)),
            DeliveryAttempt = random.Next(1, 10),
        };

        var bodyLen = random.Next(0, 1024);
        var body = new byte[bodyLen];
        random.NextBytes(body);

        return new EventEnvelope(headers, body);
    }
}
