using Dsr.Architecture.Conformance.Core.Tests.Infrastructure;
using Dsr.Architecture.Domain.Specifications;
using Dsr.Architecture.Domain.Specifications.Enums;
using FluentAssertions;
using FluentAssertions.Execution;

namespace Dsr.Architecture.Conformance.Core.Tests.Specifications;

public sealed class SpecificationCompositionReproTests
{
    private static Specification<Guid, CoreOrder> ShapedLeft()
    {
        var left = new Specification<Guid, CoreOrder>(o => o.Amount > 10);
        left.AddInclude(o => o.Lines);
        left.OrderBy(o => o.Amount);
        left.Paging(5, 10);
        left.Cardinality(SpecificationResultCardinality.Single);
        return left;
    }

    private static Specification<Guid, CoreOrder> PlainRight() => new(o => o.Name == "large");

    private static void AssertLeftShapeKept(Specification<Guid, CoreOrder> combined)
    {
        using var scope = new AssertionScope();
        combined.Includes.Should().HaveCount(1, "the left operand's Includes must survive");
        combined.OrderByExpression.Should().NotBeNull("the left operand's OrderBy must survive");
        combined.Skip.Should().Be(5, "the left operand's paging must survive");
        combined.Take.Should().Be(10, "a paged spec composed with And/Or must not become unbounded");
        combined.SpecCardinality.Should().Be(SpecificationResultCardinality.Single);
    }

    [Fact]
    [Trait("Category", "Contract")]
    public void And_ShouldRequireBothCriteria_WhenBothSidesHaveCriteria()
    {
        var combined = new Specification<Guid, CoreOrder>(o => o.Amount > 10).And(PlainRight());

        combined.IsSatisfiedBy(CoreOrder.Large()).Should().BeTrue();
        combined.IsSatisfiedBy(CoreOrder.Small()).Should().BeFalse();
    }

    [Fact]
    [Trait("KnownDefect", "REL-065")]
    public void And_ShouldKeepLeftShape_WhenRightHasNoShape() => AssertLeftShapeKept(ShapedLeft().And(PlainRight()));

    [Fact]
    [Trait("KnownDefect", "REL-065")]
    public void Or_ShouldKeepLeftShape_WhenRightHasNoShape() => AssertLeftShapeKept(ShapedLeft().Or(PlainRight()));

    [Fact]
    [Trait("KnownDefect", "REL-065")]
    public void Or_ShouldBeSatisfiedByEverything_WhenLeftIsUnrestricted()
    {
        var all = new Specification<Guid, CoreOrder>();
        var onlyLarge = new Specification<Guid, CoreOrder>(o => o.Amount > 100);
        var small = CoreOrder.Small();

        all.IsSatisfiedBy(small).Should().BeTrue("precondition: a null criterion means all");
        all.Or(onlyLarge).IsSatisfiedBy(small).Should().BeTrue("all OR x is all");
    }

    [Fact]
    [Trait("KnownDefect", "REL-065")]
    public void Or_ShouldBeSatisfiedByEverything_WhenRightIsUnrestricted()
    {
        var all = new Specification<Guid, CoreOrder>();
        var onlyLarge = new Specification<Guid, CoreOrder>(o => o.Amount > 100);
        var small = CoreOrder.Small();

        onlyLarge.Or(all).IsSatisfiedBy(small).Should().BeTrue("x OR all is all");
    }
}
