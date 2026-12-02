using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications;
using Dsr.Architecture.Domain.Specifications.Enums;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Extensions;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.EntityFramework;

/// <summary>
/// REL-069 key-level repro (no query execution: REL-002/003 mask the end-to-end effect). Two specifications that differ
/// only in the named aspect must produce different compiled-query shape keys. Imported from the deep-review harness
/// XCHK-B B7 (commit 8149ea4).
/// </summary>
public sealed class ShapeKeyReproTests(ITestOutputHelper output)
{
    public static TheoryData<string> Aspects => new()
    {
        "IncludeTarget", "PagingValues", "OrderByMember", "OrderByVersusNone", "OrderByDirection",
        "ProjectionResultType", "ProjectionObjectCast", "Cardinality",
    };

    [Theory, MemberData(nameof(Aspects)), Trait("KnownDefect", "REL-069")]
    public void GenerateKey_SpecificationsDifferingOnlyInOneAspect_ProduceDistinctKeys(string aspect)
    {
        var (first, second) = KeysFor(aspect);

        output.WriteLine($"[observed] {aspect}: equal={first == second} key1={first} key2={second}");
        first.Should().NotBe(second, "Contract: specifications that differ in {0} compile to different queries and need different shape keys", aspect);
    }

    // Contract control (moved out of the REL-069 theory: the register's Observed line covers projection result type, not member).
    // Different members of the same result type already produce different keys on main.
    [Fact, Trait("Category", "Contract")]
    public void GenerateKey_ProjectionsOfSameTypeToDifferentMembers_ProduceDistinctKeys()
    {
        var spec = NewSpec();

        var amount = spec.GenerateKey<Guid, ShapeOrder, int>(o => o.Amount);
        var other = spec.GenerateKey<Guid, ShapeOrder, int>(o => o.Other);

        output.WriteLine($"[observed] equal={amount == other} key1={amount} key2={other}");
        amount.Should().NotBe(other, "Contract: projecting different members of the same type must not share a shape key");
    }

    private static (string First, string Second) KeysFor(string aspect)
    {
        var plain = NewSpec();
        switch (aspect)
        {
            case "IncludeTarget":
            {
                var a = NewSpec(); a.AddInclude(o => o.Lines);
                var b = NewSpec(); b.AddInclude(o => o.Customer!);
                return (a.GenerateKey(), b.GenerateKey());
            }
            case "PagingValues":
            {
                var a = NewSpec(); a.Paging(0, 10);
                var b = NewSpec(); b.Paging(20, 5);
                return (a.GenerateKey(), b.GenerateKey());
            }
            case "OrderByMember":
            {
                var a = NewSpec(); a.OrderBy(o => o.Amount);
                var b = NewSpec(); b.OrderBy(o => o.Name);
                return (a.GenerateKey(), b.GenerateKey());
            }
            case "OrderByVersusNone":
            {
                var a = NewSpec(); a.OrderBy(o => o.Amount);
                return (a.GenerateKey(), plain.GenerateKey());
            }
            case "OrderByDirection":
            {
                var a = NewSpec(); a.OrderBy(o => o.Amount);
                var b = NewSpec(); b.OrderByDescending(o => o.Amount);
                return (a.GenerateKey(), b.GenerateKey());
            }
            case "ProjectionResultType":
                return (plain.GenerateKey<Guid, ShapeOrder, int>(o => o.Amount), plain.GenerateKey<Guid, ShapeOrder, long>(o => (long)o.Amount));
            case "ProjectionObjectCast":
                return (plain.GenerateKey<Guid, ShapeOrder, string>(o => o.Name), plain.GenerateKey<Guid, ShapeOrder, object>(o => o.Name));
            case "Cardinality":
            {
                var a = NewSpec(); a.Cardinality(SpecificationResultCardinality.Single);
                return (a.GenerateKey(), plain.GenerateKey());
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(aspect), aspect, "unknown aspect");
        }
    }

    private static Specification<Guid, ShapeOrder> NewSpec() => new(o => o.Name == "n");
}

internal sealed class ShapeCustomer
{
    public string Name { get; set; } = "";
}

internal sealed class ShapeOrder(Guid id) : AggregateRoot<Guid>(id)
{
    public string Name { get; set; } = "";
    public int Amount { get; set; }
    public int Other { get; set; }
    public List<string> Lines { get; set; } = [];
    public ShapeCustomer? Customer { get; set; }
}
