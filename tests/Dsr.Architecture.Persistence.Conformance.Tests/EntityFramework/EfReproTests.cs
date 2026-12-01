using System.Linq.Expressions;
using Dsr.Architecture.Domain.Specifications;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Errors;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using FluentAssertions;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.EntityFramework;

public sealed class EfReproTests(SqlServerFixture sql, ITestOutputHelper output) : IClassFixture<SqlServerFixture>
{
    private static Specification<Guid, Order> Spec(Expression<Func<Order, bool>>? c) => new(c);

    private async Task<(ServiceProvider sp, Order[] seed)> ArrangeAsync(IDictionary<string, string?>? flags = null)
    {
        var sp = await EfHarness.BuildAsync(sql.NewDatabase(), flags);
        var seed = EfHarness.StandardSeed();
        await EfHarness.SeedAsync(sp, seed);
        return (sp, seed);
    }

    private async Task<Outcome<IEnumerable<Order>>> ListAsync(ServiceProvider sp, Specification<Guid, Order> spec)
    {
        using var scope = sp.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>();
        var result = await repo.ListAsync(spec);
        output.WriteLine($"[observed] {OutcomeText.Describe(result)} count={(result.IsSuccess ? result.Value!.Count() : -1)}");
        return result;
    }

    // REL-002: default read path (string literal criterion — the simplest case).
    [Fact, Trait("KnownDefect", "REL-002")]
    public async Task EF_DefaultReadPath_ListAsync_StringLiteral_ReturnsRows()
    {
        var (sp, _) = await ArrangeAsync();
        var result = await ListAsync(sp, Spec(x => x.CustomerId == "A"));
        result.IsSuccess.Should().BeTrue("Contract: a valid spec over existing rows succeeds");
        result.Value!.Should().HaveCount(2);
    }

    [Fact, Trait("KnownDefect", "REL-002")]
    public async Task EF_DefaultReadPath_ListAsync_NullCriteria_ReturnsAll()
    {
        var (sp, _) = await ArrangeAsync();
        var result = await ListAsync(sp, Spec(null));
        result.IsSuccess.Should().BeTrue();
        result.Value!.Should().HaveCount(4);
    }

    // REL-003: non-string literals.
    public static TheoryData<string> LiteralCases => new() { "Qty>15", "Flag==true", "!Flag", "Discount!=null", "Qty>15&&Flag", "Qty<6||Flag" };

    private static (Expression<Func<Order, bool>> expr, int expected) Case(string name) => name switch
    {
        "Qty>15" => (x => x.Qty > 15, 2),
        "Flag==true" => (x => x.Flag == true, 2),
        "!Flag" => (x => !x.Flag, 2),
        "Discount!=null" => (x => x.Discount != null, 2),
        "Qty>15&&Flag" => (x => x.Qty > 15 && x.Flag, 1),
        "Qty<6||Flag" => (x => x.Qty < 6 || x.Flag, 3),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory, MemberData(nameof(LiteralCases)), Trait("KnownDefect", "REL-003")]
    public async Task EF_NonStringLiteral_ReturnsCorrectRows(string caseName)
    {
        var (sp, _) = await ArrangeAsync();
        var (expr, expected) = Case(caseName);
        var result = await ListAsync(sp, Spec(expr));
        result.IsSuccess.Should().BeTrue("Contract: {0} is a supported criterion", caseName);
        result.Value!.Should().HaveCount(expected);
    }

    // REL-004: captured variables — two specs of identical shape with different captured values.
    [Fact, Trait("KnownDefect", "REL-004")]
    public async Task EF_CapturedVariable_SameShapeDifferentValue_ReturnsEachOwnRows()
    {
        var (sp, _) = await ArrangeAsync();
        var a = "A"; var b = "B";
        var ra = await ListAsync(sp, Spec(x => x.CustomerId == a));
        var rb = await ListAsync(sp, Spec(x => x.CustomerId == b));
        ra.IsSuccess.Should().BeTrue(); rb.IsSuccess.Should().BeTrue();
        ra.Value!.Should().OnlyContain(o => o.CustomerId == "A").And.HaveCount(2);
        rb.Value!.Should().OnlyContain(o => o.CustomerId == "B").And.HaveCount(2);
    }

    [Fact, Trait("KnownDefect", "REL-004")]
    public async Task EF_CapturedInt_ReturnsCorrectRows()
    {
        var (sp, _) = await ArrangeAsync();
        var min = 15;
        var result = await ListAsync(sp, Spec(x => x.Qty > min));
        result.IsSuccess.Should().BeTrue();
        result.Value!.Should().HaveCount(2);
    }

    // Control: EF Count/Any do not use the compiled path and are correct.
    [Fact, Trait("Control", "EF-count-any"), Trait("Category", "Contract")]
    public async Task EF_CountAndAny_ReturnCorrectValues()
    {
        var (sp, _) = await ArrangeAsync();
        using var scope = sp.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>();
        var count = await repo.CountAsync(Spec(x => x.CustomerId == "A"));
        var any = await repo.AnyAsync(Spec(x => x.CustomerId == "Z"));
        output.WriteLine($"[observed] count={OutcomeText.Describe(count)}:{count.Value} any={OutcomeText.Describe(any)}:{any.Value}");
        count.IsSuccess.Should().BeTrue(); count.Value.Should().Be(2);
        any.IsSuccess.Should().BeTrue(); any.Value.Should().BeFalse();
    }

    // REL-006: ordering when both OrderBy and OrderByDescending are set (parity with Dapper recorded there).
    [Fact, Trait("KnownDefect", "REL-006")]
    public async Task EF_BothOrderings_BehaviourRecorded()
    {
        var (sp, _) = await ArrangeAsync();
        var spec = Spec(null);
        spec.OrderBy(x => x.Qty); spec.OrderByDescending(x => x.Qty);
        var result = await ListAsync(sp, spec);
        result.IsSuccess.Should().BeTrue();
        output.WriteLine("[observed] order=" + string.Join(",", result.Value!.Select(o => o.Qty)));
        // Contract (proposed, ADR-REL destructive/semantics): ambiguous ordering is rejected or defined identically across providers.
        // Recorded here; parity comparison lives in DapperReproTests.
    }

    // REL-007: destructive operations with null criteria.
    [Fact, Trait("Control", "EF-null-criteria-rejected"), Trait("Category", "Contract")]
    public async Task EF_RemoveAsync_NullCriteria_DoesNotDeleteEverything()
    {
        var (sp, _) = await ArrangeAsync();
        using (var scope = sp.CreateScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>();
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork<HarnessEfContext>>();
            var r = await repo.RemoveAsync(Spec(null));
            output.WriteLine($"[observed] RemoveAsync(null)={OutcomeText.Describe(r)}");
            try { await uow.SaveChangesAsync(); } catch (Exception ex) { output.WriteLine($"[observed] SaveChanges threw {ex.GetType().Name}"); }
        }
        using var verify = sp.CreateScope();
        (await verify.ServiceProvider.GetRequiredService<HarnessEfContext>().Orders.CountAsync()).Should().Be(4, "Contract: null criteria never becomes an unrestricted delete");
    }

    [Fact, Trait("KnownDefect", "REL-006")]
    public async Task EF_RemoveAsync_SpecMatchingTwo_DeletesBothAfterSave()
    {
        var (sp, _) = await ArrangeAsync();
        using (var scope = sp.CreateScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>();
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork<HarnessEfContext>>();
            var r = await repo.RemoveAsync(Spec(x => x.CustomerId == "A"));
            output.WriteLine($"[observed] RemoveAsync(A)={OutcomeText.Describe(r)}");
            var before = await scope.ServiceProvider.GetRequiredService<HarnessEfContext>().Orders.AsNoTracking().CountAsync();
            output.WriteLine($"[observed] rows before SaveChanges={before}");
            await uow.SaveChangesAsync();
        }
        using var verify = sp.CreateScope();
        var remaining = await verify.ServiceProvider.GetRequiredService<HarnessEfContext>().Orders.CountAsync();
        output.WriteLine($"[observed] rows after SaveChanges={remaining}");
        remaining.Should().Be(2, "Contract (proposed): RemoveAsync(spec) removes every matching aggregate");
    }

    // REL-008: unique violation translation on SQL Server (PostgreSQL in Dapper/EF-PG tests).
    [Fact, Trait("Control", "EF-sqlserver-unique"), Trait("Category", "Contract")]
    public async Task EF_SqlServer_DuplicateKey_TranslatesToUniqueViolation()
    {
        var (sp, seed) = await ArrangeAsync();
        using var scope = sp.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork<HarnessEfContext>>();
        var dup = new Order(seed[0].Id, "X", 1, false);
        var add = await repo.AddAsync(dup);
        output.WriteLine($"[observed] AddAsync={OutcomeText.Describe(add)}");
        Exception? thrown = null;
        try { await uow.SaveChangesAsync(); } catch (Exception ex) { thrown = ex; }
        output.WriteLine($"[observed] SaveChanges threw {thrown?.GetType().Name}: {thrown?.InnerException?.GetType().Name}");
        var translated = EfErrorTranslator.Translate(thrown!);
        output.WriteLine($"[observed] translated={translated.Code}/{translated.Category}");
        translated.Code.Should().Be(ErrorCatalog.PersistenceUniqueViolation);
    }

    // REL-009: connection failure must be classified transient.
    [Fact, Trait("KnownDefect", "REL-009")]
    public async Task EF_ConnectionFailure_TranslatesToTransient()
    {
        var unreachable = "Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true;Connect Timeout=2";
        // WORKAROUND REL-001 (removed by FS-REL-02-COMPOSITION): the closed repository registration below stands in for the broken open-generic one.
        var services = new ServiceCollection().AddLogging();
        services.AddCompiledQueriesPersistence();
        services.AddDbContext<HarnessEfContext>(o => o.UseSqlServer(unreachable));
        services.AddScoped<IUnitOfWork<HarnessEfContext>, UnitOfWork<HarnessEfContext>>();
        services.AddScoped<IRepository<Guid, Order>, EFRepository<HarnessEfContext, Guid, Order>>();
        await using var sp = services.BuildServiceProvider();
        using var scope = sp.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>().GetByIdAsync(Guid.NewGuid());
        output.WriteLine($"[observed] {OutcomeText.Describe(r)}");
        r.IsFailure.Should().BeTrue();
        r.Errors[0].Code.Should().Be(ErrorCatalog.PersistenceTransient);
    }
}
