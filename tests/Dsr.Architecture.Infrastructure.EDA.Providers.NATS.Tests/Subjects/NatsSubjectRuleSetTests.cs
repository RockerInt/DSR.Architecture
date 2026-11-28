using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Subjects;
using Xunit.Abstractions;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Subjects;

/// <summary>
/// Contract tests for the single authoritative subject-rule contract.
/// Exercises every rule dimension (non-empty subject, ASCII-only, max token
/// depth, non-empty tokens, reserved characters, wildcard placement) across
/// both <see cref="SubjectContext.Publish"/> and
/// <see cref="SubjectContext.Subscribe"/>. A final seeded fuzz covers the
/// token-depth dimension exhaustively across a deterministic random sample.
/// </summary>
public sealed class NatsSubjectRuleSetTests
{
    private readonly ITestOutputHelper _output;

    public NatsSubjectRuleSetTests(ITestOutputHelper output) => _output = output;

    private static NatsSubjectRuleSet Ruleset(int maxDepth = 16, bool asciiOnly = true)
        => new(maxDepth, asciiOnly);

    // ── Constructor ──────────────────────────────────────────────────────

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_Rejects_NonPositive_MaxTokenDepth(int depth)
    {
        var act = () => new NatsSubjectRuleSet(depth, asciiOnly: true);
        act.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*MaxTokenDepth*");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Stores_Tunables()
    {
        var rs = new NatsSubjectRuleSet(maxTokenDepth: 8, asciiOnly: false);
        rs.MaxTokenDepth.Should().Be(8);
        rs.AsciiOnly.Should().BeFalse();
    }

    // ── Happy paths ──────────────────────────────────────────────────────

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("orders")]
    [InlineData("orders.created")]
    [InlineData("orders.created.v2.eu-west-1")]
    public void Publish_Accepts_Well_Formed_Subject(string subject)
    {
        Ruleset().Validate(subject, SubjectContext.Publish, out var violation).Should().BeTrue(because: violation);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("orders.*.created")]
    [InlineData("orders.>")]
    [InlineData("orders.*.*.*")]
    [InlineData("*")]
    [InlineData(">")]
    public void Subscribe_Accepts_Wildcard_Subjects(string subject)
    {
        Ruleset().Validate(subject, SubjectContext.Subscribe, out var violation).Should().BeTrue(because: violation);
    }

    // ── Rule 1: Non-empty subject ────────────────────────────────────────

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("")]
    public void Rejects_Empty_Subject(string subject)
    {
        Ruleset().Validate(subject, SubjectContext.Publish, out var v).Should().BeFalse();
        v.Should().Contain("non-empty");
    }

    // ── Rule 2: Non-empty tokens ─────────────────────────────────────────

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(".orders")]
    [InlineData("orders.")]
    [InlineData("orders..created")]
    [InlineData(".")]
    public void Rejects_Leading_Trailing_Consecutive_Dots(string subject)
    {
        Ruleset().Validate(subject, SubjectContext.Publish, out var v).Should().BeFalse();
        v.Should().Contain("empty token");
    }

    // ── Rule 3: Max token depth ──────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Rejects_Subject_Exceeding_MaxTokenDepth()
    {
        var rs = Ruleset(maxDepth: 3);
        rs.Validate("a.b.c.d", SubjectContext.Publish, out var v).Should().BeFalse();
        v.Should().Contain("MaxTokenDepth");
        v.Should().Contain("= 3");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Accepts_Subject_At_Exactly_MaxTokenDepth()
    {
        var rs = Ruleset(maxDepth: 3);
        rs.Validate("a.b.c", SubjectContext.Publish, out _).Should().BeTrue();
    }

    // ── Rule 4: Reserved characters ──────────────────────────────────────

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("foo bar")]
    [InlineData("foo\tbar")]
    [InlineData("foo\rbar")]
    [InlineData("foo\nbar")]
    public void Rejects_Whitespace_And_Control_Characters(string subject)
    {
        Ruleset().Validate(subject, SubjectContext.Publish, out var v).Should().BeFalse();
        v.Should().Contain("reserved character");
    }

    // ── Rule 5: ASCII-only ───────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Rejects_NonAscii_When_AsciiOnly_True()
    {
        Ruleset(asciiOnly: true)
            .Validate("órders", SubjectContext.Publish, out var v).Should().BeFalse();
        v.Should().Contain("non-ASCII");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Accepts_NonAscii_When_AsciiOnly_False()
    {
        Ruleset(asciiOnly: false)
            .Validate("órders.created", SubjectContext.Publish, out _).Should().BeTrue();
    }

    // ── Rule 6: Wildcards in publish context ─────────────────────────────

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("orders.*.created")]
    [InlineData("orders.>")]
    [InlineData("*")]
    [InlineData(">")]
    public void Rejects_Wildcards_In_Publish(string subject)
    {
        Ruleset().Validate(subject, SubjectContext.Publish, out var v).Should().BeFalse();
        v.Should().Contain("not permitted in publish");
    }

    // ── Rule 7: Wildcard placement in subscribe ──────────────────────────

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("orders.>.created")]
    [InlineData(">.orders")]
    public void Rejects_Non_Terminal_GreaterThan_In_Subscribe(string subject)
    {
        Ruleset().Validate(subject, SubjectContext.Subscribe, out var v).Should().BeFalse();
        v.Should().Contain("terminal token");
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("orders.foo*bar")]
    [InlineData("orders.foo>bar")]
    [InlineData("order*s")]
    public void Rejects_Embedded_Wildcard_Chars(string subject)
    {
        Ruleset().Validate(subject, SubjectContext.Subscribe, out var v).Should().BeFalse();
        v.Should().Contain("embedded");
    }

    // ── Seeded fuzz over token-depth ─────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Depth_Invariant_Holds_Under_Seeded_Fuzz()
    {
        const int seed = 0x5A4B_3C2D; // fixed seed for reproducibility
        _output.WriteLine($"seed={seed:X}");
        var random = new Random(seed);
        const int iterations = 1_000;
        const int maxDepth = 16;
        var rs = Ruleset(maxDepth, asciiOnly: true);

        for (var i = 0; i < iterations; i++)
        {
            var depth = random.Next(1, 32); // span both sides of maxDepth
            var tokens = new string[depth];
            for (var t = 0; t < depth; t++)
            {
                tokens[t] = RandomToken(random);
            }
            var subject = string.Join('.', tokens);

            var ok = rs.Validate(subject, SubjectContext.Publish, out var violation);

            if (depth > maxDepth)
            {
                ok.Should().BeFalse(
                    $"seed={seed:X} iteration={i} depth={depth} subject='{subject}' should exceed MaxTokenDepth");
                violation.Should().Contain("MaxTokenDepth");
            }
            // If depth <= maxDepth, ok depends on content (could still fail on reserved chars, etc.);
            // we only assert the depth-rule one-direction invariant here.
        }
    }

    /// <summary>Generates a random lowercase-ASCII token of length 1..8, free of reserved chars.</summary>
    private static string RandomToken(Random random)
    {
        const string alphabet = "abcdefghijklmnopqrstuvwxyz0123456789";
        var length = random.Next(1, 9);
        Span<char> buffer = stackalloc char[length];
        for (var i = 0; i < length; i++)
        {
            buffer[i] = alphabet[random.Next(alphabet.Length)];
        }
        return new string(buffer);
    }
}
