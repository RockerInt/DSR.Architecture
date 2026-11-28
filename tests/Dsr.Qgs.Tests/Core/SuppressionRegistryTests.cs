using Dsr.Qgs.Core;
using Dsr.Qgs.Tests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace Dsr.Qgs.Tests.Core;

public class SuppressionRegistryTests
{
    private static Suppression Rule(string kind, string srcPattern, string detail,
                                    DateTimeOffset expires) =>
        new(
            Id: $"id-{kind}-{srcPattern}",
            Kind: kind,
            SourcePattern: srcPattern,
            DetailPattern: detail,
            Reason: "test",
            CreatedAt: TestData.FixedTime,
            ExpiresAt: expires,
            CreatedBy: "test");

    [Fact]
    public void ExpiredRule_NeverMatches()
    {
        var rule = Rule("NO_TEST_PROJECT", "**/*.cs", ".*", TestData.FixedTime.AddSeconds(-1));
        var registry = new SuppressionRegistry(new[] { rule }, TestData.Clock);

        var verdict = registry.Classify(new IegFailure("/repo/x.cs", "NO_TEST_PROJECT", "anything"));

        verdict.Should().Be(SuppressionVerdict.Genuine);
    }

    [Fact]
    public void ExactDetailMatch_OnlyMatchesExactString()
    {
        // v1.1 refined rule: ^source file not found on disk$ (anchored)
        var rule = Rule("NO_MAPPING_FOUND", "**/*.cs",
                        "^source file not found on disk$",
                        TestData.FixedTime.AddDays(30));
        var registry = new SuppressionRegistry(new[] { rule }, TestData.Clock);

        registry.Classify(new IegFailure("/repo/x.cs", "NO_MAPPING_FOUND", "source file not found on disk"))
            .Should().Be(SuppressionVerdict.Environmental);

        // Different wording must NOT trigger the suppression — proves the rule
        // can no longer accidentally hide real diagnostics.
        registry.Classify(new IegFailure("/repo/x.cs", "NO_MAPPING_FOUND", "actual diagnostic about a missing on-disk source"))
            .Should().Be(SuppressionVerdict.Genuine);
    }

    [Fact]
    public void Audit_ReportsHits_Unused_ExpiringSoon()
    {
        var rules = new[]
        {
            Rule("NO_MAPPING_FOUND", "**/*.cs", "^source file not found on disk$", TestData.FixedTime.AddDays(60)),
            Rule("NO_TEST_PROJECT", "src/Unused/**/*.cs", ".*", TestData.FixedTime.AddDays(10))
        };
        var registry = new SuppressionRegistry(rules, TestData.Clock);

        var failures = new[]
        {
            new IegFailure("/repo/a.cs", "NO_MAPPING_FOUND", "source file not found on disk"),
            new IegFailure("/repo/b.cs", "NO_MAPPING_FOUND", "source file not found on disk"),
            new IegFailure("/repo/c.cs", "NO_TEST_PROJECT", "no test project") // doesn't match Unused/**
        };

        var audit = registry.Audit(failures, TimeSpan.FromDays(30));

        var hits = audit.Entries.Single(e => e.Rule.Kind == "NO_MAPPING_FOUND");
        hits.MatchCount.Should().Be(2);

        var unused = audit.Entries.Single(e => e.Rule.Kind == "NO_TEST_PROJECT");
        unused.MatchCount.Should().Be(0);

        audit.UnusedActive.Should().HaveCount(1);
        audit.ExpiringSoon.Should().Contain(r => r.Kind == "NO_TEST_PROJECT"); // expires in 10d, horizon 30d
    }
}
