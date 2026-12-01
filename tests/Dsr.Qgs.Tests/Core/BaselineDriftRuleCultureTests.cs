using System.Globalization;
using Dsr.Qgs.Core;
using Dsr.Qgs.Tests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace Dsr.Qgs.Tests.Core;

public class BaselineDriftRuleCultureTests
{
    private const int CommonFiles = 359;

    private static ScoredSetMembership Membership(long priorTenths, long proposedTenths) =>
        new(
            Intersection: Enumerable.Range(0, CommonFiles).Select(i => $"src/c{i}.cs").ToList(),
            Entering: [],
            Leaving: [],
            PriorScoredCount: 0,
            ProposedScoredCount: 0,
            EnteringNoneCount: 0,
            PriorIntersectionTenths: priorTenths,
            ProposedIntersectionTenths: proposedTenths,
            IsBootstrap: false);

    private static BaselineMeta Meta(double score) =>
        new(BaselineMetaIo.CurrentSchemaVersion, TestData.FixedSha,
            TestData.FixedTime, score, 1, 1, 1, 1, 0);

    [Fact]
    public void Evaluate_ShouldPrintDotDecimalSeparator_WhenCurrentCultureIsEsEs()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var esEs = new CultureInfo("es-ES");
            CultureInfo.CurrentCulture = esEs;
            CultureInfo.CurrentUICulture = esEs;

            // Guard: without ICU data es-ES silently behaves like invariant and the test would pass vacuously.
            CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator.Should().Be(",",
                "the pin is meaningless unless es-ES really uses a comma decimal separator");

            var allow = BaselineDriftRule.Evaluate(Meta(36.52), 0, 0, 0, proposedScore: 34.82, Membership(1311, 1398));
            var refuse = BaselineDriftRule.Evaluate(Meta(38.94), 0, 0, 0, proposedScore: 99.0, Membership(1398, 1311));

            allow.Allow.Should().BeTrue();
            allow.Reasons.Should().Equal("allow update: no regressions vs prior baseline (like-for-like proposed 38.94 >= prior 36.52 over 359 common file(s))");
            refuse.Allow.Should().BeFalse();
            refuse.Reasons.Should().Equal("refusing update: like-for-like score dropped (proposed 36.52 < prior 38.94 over 359 common file(s))");
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }
}
