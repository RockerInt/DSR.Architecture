using System.Linq.Expressions;
using Dsr.Architecture.Domain.Specifications;
using Dsr.Architecture.Persistence.Abstractions;
using FluentAssertions;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.EntityFramework;

/// <summary>
/// Same contracts as EfReproTests but (a) with an EF command interceptor counting sync vs async
/// commands on the DEFAULT path (REL-002 async purity), and (b) on the documented alternative path
/// FeatureFlags:Persistence:UseNewSpecificationEvaluator=true ("canary"), to separate
/// path-specific defects from semantic ones.
/// </summary>
public sealed class EfAlternatePathTests(SqlServerFixture sql, ITestOutputHelper output) : IClassFixture<SqlServerFixture>
{
    private static Specification<Guid, Order> Spec(Expression<Func<Order, bool>>? c) => new(c);

    [Fact, Trait("KnownDefect", "REL-002")]
    public async Task EF_DefaultPath_ListAsync_ExecutesNoSynchronousCommand()
    {
        var counter = new CommandCounter();
        var sp = await EfHarness.BuildAsync(sql.NewDatabase(), counter: counter);
        await EfHarness.SeedAsync(sp, EfHarness.StandardSeed());
        var syncBefore = counter.Sync;
        using var scope = sp.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>().ListAsync(Spec(x => x.CustomerId == "A"));
        output.WriteLine($"[observed] {OutcomeText.Describe(r)} syncCommands={counter.Sync - syncBefore} asyncCommands={counter.Async}");
        foreach (var s in counter.SyncSql.Skip(syncBefore)) output.WriteLine($"[observed] sync SQL: {s.ReplaceLineEndings(" ")}");
        (counter.Sync - syncBefore).Should().Be(0, "Contract: no synchronous I/O in async paths");
        r.IsSuccess.Should().BeTrue();
    }

    private async Task<ServiceProvider> CanaryAsync()
    {
        var sp = await EfHarness.BuildAsync(sql.NewDatabase(), EfHarness.CanaryFlags);
        await EfHarness.SeedAsync(sp, EfHarness.StandardSeed());
        return sp;
    }

    private async Task<Dsr.Architecture.Result.Outcome<IEnumerable<Order>>> ListAsync(ServiceProvider sp, Specification<Guid, Order> spec)
    {
        using var scope = sp.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>().ListAsync(spec);
        output.WriteLine($"[observed] {OutcomeText.Describe(r)} values=[{(r.IsSuccess ? string.Join(",", r.Value!.Select(o => $"{o.CustomerId}{o.Qty}")) : "")}]");
        return r;
    }

    public static TheoryData<string> Cases => new() { "Cust==A", "Qty>15", "Flag==true", "!Flag", "Discount!=null" };

    private static (Expression<Func<Order, bool>> e, int n) Case(string c) => c switch
    {
        "Cust==A" => (x => x.CustomerId == "A", 2),
        "Qty>15" => (x => x.Qty > 15, 2),
        "Flag==true" => (x => x.Flag == true, 2),
        "!Flag" => (x => !x.Flag, 2),
        "Discount!=null" => (x => x.Discount != null, 2),
        _ => throw new ArgumentOutOfRangeException(nameof(c)),
    };

    [Theory, MemberData(nameof(Cases)), Trait("KnownDefect", "REL-003")]
    public async Task EF_CanaryPath_Literals_ReturnCorrectRows(string c)
    {
        var sp = await CanaryAsync();
        var (e, n) = Case(c);
        var r = await ListAsync(sp, Spec(e));
        r.IsSuccess.Should().BeTrue();
        r.Value!.Should().HaveCount(n);
    }

    [Fact, Trait("KnownDefect", "REL-004")]
    public async Task EF_CanaryPath_CapturedVariable_SameShape_ReturnsEachOwnRows()
    {
        var sp = await CanaryAsync();
        var a = "A"; var b = "B";
        var ra = await ListAsync(sp, Spec(x => x.CustomerId == a));
        var rb = await ListAsync(sp, Spec(x => x.CustomerId == b));
        ra.IsSuccess.Should().BeTrue(); rb.IsSuccess.Should().BeTrue();
        ra.Value!.Should().OnlyContain(o => o.CustomerId == "A");
        rb.Value!.Should().OnlyContain(o => o.CustomerId == "B");
    }

    [Fact, Trait("KnownDefect", "REL-006")]
    public async Task EF_CanaryPath_BothOrderings_Recorded()
    {
        var sp = await CanaryAsync();
        var spec = Spec(null); spec.OrderBy(x => x.Qty); spec.OrderByDescending(x => x.Qty);
        var r = await ListAsync(sp, spec);
        r.IsSuccess.Should().BeTrue();
        output.WriteLine("[observed] order=" + string.Join(",", r.Value!.Select(o => o.Qty)));
        r.Value!.Select(o => o.Qty).Should().BeInAscendingOrder("Contract (proposed parity with Dapper): primary OrderBy wins");
    }

    [Fact, Trait("KnownDefect", "REL-011")]
    public async Task EF_CanaryPath_ProjectedList_ReturnsAllRows()
    {
        var sp = await CanaryAsync();
        using var scope = sp.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>().ListAsync(Spec(null), o => o.Qty);
        output.WriteLine($"[observed] {OutcomeText.Describe(r)} count={(r.IsSuccess ? r.Value!.Count() : -1)}");
        r.IsSuccess.Should().BeTrue();
        r.Value!.Should().HaveCount(4);
    }
}
