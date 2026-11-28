using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Subjects;
using Xunit.Abstractions;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Subjects;

/// <summary>
/// Enforcer contract + single-source guard. The enforcer is the only runtime
/// entry point to subject validation; by Micro Plan vNext+6 Step 5 it must
/// contain zero local rule logic and every decision it makes must be
/// bit-for-bit equivalent to a direct call into the bound ruleset.
/// </summary>
/// <remarks>
/// The guard here is behavioral rather than AST-based: we prove equivalence
/// by exhaustively driving the enforcer and the ruleset with identical
/// inputs and asserting identical outputs. Any drift between the two — a
/// local <c>if</c>, a cached heuristic, a short-circuit — would break the
/// equivalence on at least one input in the coverage grid.
/// </remarks>
public sealed class NatsSubjectRuleEnforcerTests
{
    private readonly ITestOutputHelper _output;

    public NatsSubjectRuleEnforcerTests(ITestOutputHelper output) => _output = output;

    private static readonly NatsSubjectRuleSet Rules = new(maxTokenDepth: 16, asciiOnly: true);

    // ── Constructor ──────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_Ruleset()
    {
        var act = () => new NatsSubjectRuleEnforcer(null!);
        act.Should().Throw<ArgumentNullException>();
    }

    // ── Single-source guard: reference equality ──────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Enforcer_Exposes_Constructor_Ruleset_By_Reference()
    {
        var rs = new NatsSubjectRuleSet(8, asciiOnly: true);
        var enforcer = new NatsSubjectRuleEnforcer(rs);

        ReferenceEquals(enforcer.RuleSet, rs).Should().BeTrue(
            "the single-source invariant requires the enforcer to expose the exact instance it was constructed with, not a copy");
    }

    // ── Behavioral delegation: publish ───────────────────────────────────

    [Theory]
    [Trait("Category", "FitnessFunction")]
    [InlineData("orders.created")]
    [InlineData("orders.*.created")]
    [InlineData("")]
    [InlineData(".foo")]
    [InlineData("foo bar")]
    [InlineData("orders.foo*bar")]
    public void TryEnforcePublish_Matches_Ruleset_Validate(string subject)
    {
        var enforcer = new NatsSubjectRuleEnforcer(Rules);

        var expected = Rules.Validate(subject, SubjectContext.Publish, out var expectedViolation);
        var actual = enforcer.TryEnforcePublish(subject, out var actualViolation);

        actual.Should().Be(expected);
        actualViolation.Should().Be(expectedViolation);
    }

    // ── Behavioral delegation: subscribe ─────────────────────────────────

    [Theory]
    [Trait("Category", "FitnessFunction")]
    [InlineData("orders.created")]
    [InlineData("orders.*.created")]
    [InlineData("orders.>")]
    [InlineData("orders.>.bad")]
    [InlineData("orders.foo>bar")]
    [InlineData("")]
    public void TryEnforceSubscription_Matches_Ruleset_Validate(string subject)
    {
        var enforcer = new NatsSubjectRuleEnforcer(Rules);

        var expected = Rules.Validate(subject, SubjectContext.Subscribe, out var expectedViolation);
        var actual = enforcer.TryEnforceSubscription(subject, out var actualViolation);

        actual.Should().Be(expected);
        actualViolation.Should().Be(expectedViolation);
    }

    // ── Throw variants ───────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void EnforcePublish_Throws_On_Invalid_Subject()
    {
        var enforcer = new NatsSubjectRuleEnforcer(Rules);

        var act = () => enforcer.EnforcePublish("orders.*.created");

        act.Should().Throw<ArgumentException>()
           .Where(e => e.ParamName == "subject")
           .WithMessage("*not permitted in publish*");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EnforcePublish_Passes_Silently_For_Valid_Subject()
    {
        var enforcer = new NatsSubjectRuleEnforcer(Rules);
        var act = () => enforcer.EnforcePublish("orders.created");
        act.Should().NotThrow();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EnforceSubscription_Throws_On_Invalid_Subject()
    {
        var enforcer = new NatsSubjectRuleEnforcer(Rules);

        var act = () => enforcer.EnforceSubscription("orders.>.bad");

        act.Should().Throw<ArgumentException>()
           .Where(e => e.ParamName == "subject")
           .WithMessage("*terminal token*");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EnforceSubscription_Passes_Silently_For_Valid_Subject()
    {
        var enforcer = new NatsSubjectRuleEnforcer(Rules);
        var act = () => enforcer.EnforceSubscription("orders.>");
        act.Should().NotThrow();
    }

    // ── Single-source guard: behavioral equivalence under fuzz ───────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Enforcer_And_Ruleset_Agree_Under_Seeded_Fuzz()
    {
        const int seed = 0x1337_BEEF;
        _output.WriteLine($"seed={seed:X}");
        var random = new Random(seed);
        const int iterations = 2_000;
        var enforcer = new NatsSubjectRuleEnforcer(Rules);

        for (var i = 0; i < iterations; i++)
        {
            var subject = RandomSubject(random);

            // Publish context.
            var expectedPub = Rules.Validate(subject, SubjectContext.Publish, out var expectedPubViolation);
            var actualPub = enforcer.TryEnforcePublish(subject, out var actualPubViolation);
            actualPub.Should().Be(expectedPub, $"seed={seed:X} iter={i} subject='{Escape(subject)}' [publish]");
            actualPubViolation.Should().Be(expectedPubViolation);

            // Subscribe context.
            var expectedSub = Rules.Validate(subject, SubjectContext.Subscribe, out var expectedSubViolation);
            var actualSub = enforcer.TryEnforceSubscription(subject, out var actualSubViolation);
            actualSub.Should().Be(expectedSub, $"seed={seed:X} iter={i} subject='{Escape(subject)}' [subscribe]");
            actualSubViolation.Should().Be(expectedSubViolation);
        }
    }

    /// <summary>Generates a random subject that covers normal tokens, wildcards, dots, and reserved characters.</summary>
    private static string RandomSubject(Random random)
    {
        const string tokenAlphabet = "abcdefghijklmnopqrstuvwxyz0123456789*>";
        var length = random.Next(0, 20);
        Span<char> buffer = stackalloc char[length];
        for (var i = 0; i < length; i++)
        {
            var choice = random.Next(0, 32);
            buffer[i] = choice switch
            {
                < 20 => tokenAlphabet[random.Next(tokenAlphabet.Length)],
                20 or 21 => '.',
                22 => ' ',
                23 => '\t',
                _ => tokenAlphabet[random.Next(tokenAlphabet.Length)],
            };
        }
        return new string(buffer);
    }

    private static string Escape(string s) => s.Replace("\t", "\\t", StringComparison.Ordinal)
                                                .Replace("\r", "\\r", StringComparison.Ordinal)
                                                .Replace("\n", "\\n", StringComparison.Ordinal);
}
