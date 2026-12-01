using System.Linq.Expressions;
using Dapper;
using Dsr.Architecture.Domain.Specifications;
using Dsr.Architecture.Infrastructure.Persistence.Dapper;
using Dsr.Architecture.Infrastructure.Persistence.Dapper.Errors;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using FluentAssertions;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Dapper;

public sealed class DapperReproTests(SqlServerFixture sqlServer, PostgresFixture pg, ITestOutputHelper output)
    : IClassFixture<SqlServerFixture>, IClassFixture<PostgresFixture>
{
    public static TheoryData<string> Dialects => new() { nameof(Dialect.SqlServer), nameof(Dialect.PostgreSql) };

    private async Task<(ServiceProvider sp, string cs)> ArrangeAsync(Dialect d, bool seed = true)
    {
        var server = d == Dialect.SqlServer ? sqlServer.ServerConnectionString : pg.ConnectionString;
        var cs = await DapperHarness.CreateDatabaseAsync(d, server);
        if (seed) await DapperHarness.SeedOrdersAsync(d, cs);
        return (DapperHarness.Build(d, cs), cs);
    }

    private static Specification<Guid, Order> Spec(Expression<Func<Order, bool>>? c) => new(c);

    private async Task<Outcome<IEnumerable<Order>>> ListAsync(ServiceProvider sp, Specification<Guid, Order> spec)
    {
        using var scope = sp.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>().ListAsync(spec);
        output.WriteLine($"[observed] {OutcomeText.Describe(r)} values=[{(r.IsSuccess ? string.Join(",", r.Value!.Select(o => $"{o.CustomerId}{o.Qty}{(o.Flag ? "T" : "F")}")) : "")}]");
        return r;
    }

    // REL-012: AddAsync persists AND reports success (int identity key).
    [Theory, MemberData(nameof(Dialects)), Trait("KnownDefect", "REL-012")]
    public async Task Dapper_AddAsync_IntIdentity_PersistsAndSucceeds(string dialect)
    {
        var d = Enum.Parse<Dialect>(dialect);
        var (sp, cs) = await ArrangeAsync(d, seed: false);
        using var scope = sp.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IRepository<int, Counter>>().AddAsync(new Counter(0, "c1"));
        var rows = await DapperHarness.CountAsync(d, cs, "Counter");
        output.WriteLine($"[observed] {d} AddAsync={OutcomeText.Describe(r)} rowsInTable={rows} id={(r.IsSuccess ? r.Value!.Id : -1)}");
        (r.IsSuccess, rows).Should().Be((true, 1), "Contract: no failure after persistence; no success without persistence");
        r.Value!.Id.Should().BeGreaterThan(0);
    }

    // REL-013: Guid keys (SCOPE_IDENTITY / RETURNING).
    [Theory, MemberData(nameof(Dialects)), Trait("KnownDefect", "REL-013")]
    public async Task Dapper_AddAsync_GuidKey_PersistsClientIdAndSucceeds(string dialect)
    {
        var d = Enum.Parse<Dialect>(dialect);
        var (sp, cs) = await ArrangeAsync(d, seed: false);
        using var scope = sp.CreateScope();
        var id = Guid.NewGuid();
        var r = await scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>().AddAsync(new Order(id, "A", 1, true));
        await using var c = DapperHarness.Open(d, cs);
        var stored = await c.QueryAsync<Guid>($"SELECT {DapperHarness.Q(d, "Id")} FROM {DapperHarness.Q(d, "Order")}");
        output.WriteLine($"[observed] {d} AddAsync={OutcomeText.Describe(r)} storedIds=[{string.Join(",", stored)}] clientId={id}");
        r.IsSuccess.Should().BeTrue();
        stored.Should().ContainSingle().Which.Should().Be(id, "Contract: the aggregate's own identity is persisted");
    }

    // REL-014: UpdateAsync.
    [Theory, MemberData(nameof(Dialects)), Trait("KnownDefect", "REL-014")]
    public async Task Dapper_UpdateAsync_ChangesRow(string dialect)
    {
        var d = Enum.Parse<Dialect>(dialect);
        var (sp, cs) = await ArrangeAsync(d);
        await using var c = DapperHarness.Open(d, cs);
        var id = await c.ExecuteScalarAsync<Guid>($"SELECT {DapperHarness.Q(d, "Id")} FROM {DapperHarness.Q(d, "Order")} WHERE {DapperHarness.Q(d, "Qty")} = 10");
        using var scope = sp.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>().UpdateAsync(new Order(id, "A", 99, true) { Enable = true });
        var qty = await c.ExecuteScalarAsync<int>($"SELECT {DapperHarness.Q(d, "Qty")} FROM {DapperHarness.Q(d, "Order")} WHERE {DapperHarness.Q(d, "Id")} = @id", new { id });
        output.WriteLine($"[observed] {d} UpdateAsync={OutcomeText.Describe(r)} qtyAfter={qty}");
        r.IsSuccess.Should().BeTrue(); qty.Should().Be(99);
    }

    // REL-015 / REL-003 parity: criteria translation.
    // FS-REL-01a remediation (maintainer-authorized deviation from criterion a, "traits unchanged"): the 16 cases are split by
    // executed result. The 8 that reproduce stay quarantined here; the 8 that pass are in CriteriaContractCases below.
    public static TheoryData<string, string> CriteriaCases() => new()
    {
        { nameof(Dialect.SqlServer), "!Flag" }, { nameof(Dialect.SqlServer), "Flag" }, { nameof(Dialect.SqlServer), "Discount!=null" },
        { nameof(Dialect.SqlServer), "Qty<6||Flag" }, { nameof(Dialect.SqlServer), "captured" },
        { nameof(Dialect.PostgreSql), "!Flag" }, { nameof(Dialect.PostgreSql), "Discount!=null" }, { nameof(Dialect.PostgreSql), "captured" },
    };

    public static TheoryData<string, string> CriteriaContractCases() => new()
    {
        { nameof(Dialect.PostgreSql), "Cust==A" }, { nameof(Dialect.PostgreSql), "Qty<6||Flag" }, { nameof(Dialect.PostgreSql), "Qty>15" },
        { nameof(Dialect.PostgreSql), "Flag==true" }, { nameof(Dialect.PostgreSql), "Flag" },
        { nameof(Dialect.SqlServer), "Cust==A" }, { nameof(Dialect.SqlServer), "Qty>15" }, { nameof(Dialect.SqlServer), "Flag==true" },
    };

    private static (Expression<Func<Order, bool>> e, int n, Func<Order, bool> f) Case(string c)
    {
        var captured = "B";
        return c switch
        {
            "Cust==A" => (x => x.CustomerId == "A", 2, o => o.CustomerId == "A"),
            "Qty>15" => (x => x.Qty > 15, 2, o => o.Qty > 15),
            "Flag==true" => (x => x.Flag == true, 2, o => o.Flag),
            "!Flag" => (x => !x.Flag, 2, o => !o.Flag),
            "Flag" => (x => x.Flag, 2, o => o.Flag),
            "Discount!=null" => (x => x.Discount != null, 2, o => o.Discount != null),
            "Qty<6||Flag" => (x => x.Qty < 6 || x.Flag, 3, o => o.Qty < 6 || o.Flag),
            "captured" => (x => x.CustomerId == captured, 2, o => o.CustomerId == "B"),
            _ => throw new ArgumentOutOfRangeException(nameof(c)),
        };
    }

    [Theory, MemberData(nameof(CriteriaCases)), Trait("KnownDefect", "REL-015")]
    public async Task Dapper_Criteria_ReturnCorrectRows(string dialect, string c)
    {
        var d = Enum.Parse<Dialect>(dialect);
        var (sp, _) = await ArrangeAsync(d);
        var (e, n, f) = Case(c);
        var r = await ListAsync(sp, Spec(e));
        r.IsSuccess.Should().BeTrue("Contract: {0} is a supported criterion on {1}", c, d);
        r.Value!.Should().HaveCount(n).And.OnlyContain(o => f(o));
    }

    // Contract sibling of REL-015 (maintainer-authorized a2 extension): verifies Dapper criteria translation only, not composition.
    // The repository is resolved through DapperHarness.Build, which uses the labelled REL-001 closed-generic workaround; the
    // workaround and this use of it are removed by FS-REL-02-COMPOSITION. No KnownDefect: these cases pass today.
    [Theory, MemberData(nameof(CriteriaContractCases)), Trait("Category", "Contract")]
    public async Task Dapper_Criteria_ReturnCorrectRows_Contract(string dialect, string c)
    {
        var d = Enum.Parse<Dialect>(dialect);
        var (sp, _) = await ArrangeAsync(d);
        var (e, n, f) = Case(c);
        var r = await ListAsync(sp, Spec(e));
        r.IsSuccess.Should().BeTrue("Contract: {0} is a supported criterion on {1}", c, d);
        r.Value!.Should().HaveCount(n).And.OnlyContain(o => f(o));
    }

    // REL-007: null criteria delete.
    [Theory, MemberData(nameof(Dialects)), Trait("KnownDefect", "REL-007")]
    public async Task Dapper_RemoveAsync_NullCriteria_DoesNotEmptyTable(string dialect)
    {
        var d = Enum.Parse<Dialect>(dialect);
        var (sp, cs) = await ArrangeAsync(d);
        using var scope = sp.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>().RemoveAsync(Spec(null));
        var rows = await DapperHarness.CountAsync(d, cs, "Order");
        output.WriteLine($"[observed] {d} RemoveAsync(null)={OutcomeText.Describe(r)} rowsLeft={rows}");
        rows.Should().Be(4, "Contract: null criteria never becomes an unrestricted delete");
    }

    [Theory, MemberData(nameof(Dialects)), Trait("KnownDefect", "REL-007")]
    public async Task Dapper_RemoveRangeAsync_NullCriteria_DoesNotEmptyTable(string dialect)
    {
        var d = Enum.Parse<Dialect>(dialect);
        var (sp, cs) = await ArrangeAsync(d);
        using var scope = sp.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>().RemoveRangeAsync(Spec(null));
        var rows = await DapperHarness.CountAsync(d, cs, "Order");
        output.WriteLine($"[observed] {d} RemoveRangeAsync(null)={OutcomeText.Describe(r)} rowsLeft={rows}");
        rows.Should().Be(4);
    }

    // REL-006: RemoveAsync(spec) semantics vs EF (EF removes ONE, deferred).
    [Theory, MemberData(nameof(Dialects)), Trait("KnownDefect", "REL-006")]
    public async Task Dapper_RemoveAsync_SpecMatchingTwo_RecordsParityWithEf(string dialect)
    {
        var d = Enum.Parse<Dialect>(dialect);
        var (sp, cs) = await ArrangeAsync(d);
        using var scope = sp.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>().RemoveAsync(Spec(x => x.CustomerId == "A"));
        var rows = await DapperHarness.CountAsync(d, cs, "Order");
        output.WriteLine($"[observed] {d} RemoveAsync(A)={OutcomeText.Describe(r)} rowsLeft(no SaveChanges)={rows}");
        rows.Should().Be(3, "Parity with EF (observed: EF removes exactly one row, deferred to SaveChanges)");
    }

    [Theory, MemberData(nameof(Dialects)), Trait("KnownDefect", "REL-006")]
    public async Task Dapper_BothOrderings_ParityWithEf(string dialect)
    {
        var d = Enum.Parse<Dialect>(dialect);
        var (sp, _) = await ArrangeAsync(d);
        var spec = Spec(null); spec.OrderBy(x => x.Qty); spec.OrderByDescending(x => x.Qty);
        var r = await ListAsync(sp, spec);
        r.IsSuccess.Should().BeTrue();
        output.WriteLine($"[observed] {d} order=" + string.Join(",", r.Value!.Select(o => o.Qty)));
        r.Value!.Select(o => o.Qty).Should().BeInDescendingOrder("Parity with EF SpecificationQueryBuilder (DESC applied last wins)");
    }

    [Theory, MemberData(nameof(Dialects)), Trait("KnownDefect", "REL-016")]
    public async Task Dapper_CountAsync_PlainSpec_ReturnsCount(string dialect)
    {
        var d = Enum.Parse<Dialect>(dialect);
        var (sp, _) = await ArrangeAsync(d);
        using var scope = sp.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>().CountAsync(Spec(x => x.CustomerId == "A"));
        output.WriteLine($"[observed] {d} CountAsync={OutcomeText.Describe(r)} value={r.Value}");
        r.IsSuccess.Should().BeTrue("Parity with EF: CountAsync accepts any ISpecification");
        r.Value.Should().Be(2);
    }

    // REL-008: unique violation (PostgreSql only; the SqlServer case passes and is the Contract sibling below).
    [Theory, InlineData(nameof(Dialect.PostgreSql)), Trait("KnownDefect", "REL-008")]
    public async Task Dapper_UniqueViolation_TranslatesToUniqueViolation(string dialect)
    {
        var d = Enum.Parse<Dialect>(dialect);
        var (_, cs) = await ArrangeAsync(d, seed: false);
        await using var c = DapperHarness.Open(d, cs);
        var sql = $"INSERT INTO {DapperHarness.Q(d, "Counter")} ({DapperHarness.Q(d, "Name")},{DapperHarness.Q(d, "Enable")},{DapperHarness.Q(d, "CreateDate")}) VALUES ('x', @e, @t)";
        await c.ExecuteAsync(sql, new { e = true, t = TimeProvider.System.GetUtcNow().UtcDateTime });
        Exception? ex = null;
        try { await c.ExecuteAsync(sql, new { e = true, t = TimeProvider.System.GetUtcNow().UtcDateTime }); } catch (Exception e) { ex = e; }
        var err = DapperErrorTranslator.Translate(ex!);
        output.WriteLine($"[observed] {d} {ex?.GetType().Name} -> {err.Code}/{err.Category}");
        err.Code.Should().Be(ErrorCatalog.PersistenceUniqueViolation);
        err.Category.Should().Be(ErrorCategory.Conflict);
    }

    // Contract sibling of REL-008 (SqlServer, maintainer-authorized deviation from criterion a): verifies Dapper error translation
    // only, not composition. ArrangeAsync/DapperHarness use the labelled REL-001 workaround (a2 extension), removed by
    // FS-REL-02-COMPOSITION. Verbatim body of the quarantined case; no KnownDefect: it passes today.
    [Theory, InlineData(nameof(Dialect.SqlServer)), Trait("Category", "Contract")]
    public async Task Dapper_UniqueViolation_TranslatesToUniqueViolation_Contract(string dialect)
    {
        var d = Enum.Parse<Dialect>(dialect);
        var (_, cs) = await ArrangeAsync(d, seed: false);
        await using var c = DapperHarness.Open(d, cs);
        var sql = $"INSERT INTO {DapperHarness.Q(d, "Counter")} ({DapperHarness.Q(d, "Name")},{DapperHarness.Q(d, "Enable")},{DapperHarness.Q(d, "CreateDate")}) VALUES ('x', @e, @t)";
        await c.ExecuteAsync(sql, new { e = true, t = TimeProvider.System.GetUtcNow().UtcDateTime });
        Exception? ex = null;
        try { await c.ExecuteAsync(sql, new { e = true, t = TimeProvider.System.GetUtcNow().UtcDateTime }); } catch (Exception e) { ex = e; }
        var err = DapperErrorTranslator.Translate(ex!);
        output.WriteLine($"[observed] {d} {ex?.GetType().Name} -> {err.Code}/{err.Category}");
        err.Code.Should().Be(ErrorCatalog.PersistenceUniqueViolation);
        err.Category.Should().Be(ErrorCategory.Conflict);
    }

    // REL-009: connection failure transient (Dapper).
    [Theory, MemberData(nameof(Dialects)), Trait("KnownDefect", "REL-009")]
    public async Task Dapper_ConnectionFailure_TranslatesToTransient(string dialect)
    {
        var d = Enum.Parse<Dialect>(dialect);
        var bad = d == Dialect.SqlServer
            ? "Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true;Connect Timeout=2"
            : "Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=2";
        await using var sp = DapperHarness.Build(d, bad);
        using var scope = sp.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>().ListAsync(Spec(x => x.CustomerId == "A"));
        output.WriteLine($"[observed] {d} {OutcomeText.Describe(r)}");
        r.IsFailure.Should().BeTrue();
        r.Errors[0].Code.Should().Be(ErrorCatalog.PersistenceTransient);
    }
}
