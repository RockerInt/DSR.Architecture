namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

/// <summary>
/// Creates fully-wired EF repository instances against a real or in-memory DbContext.
/// Simulates what the DI container produces in production, but without
/// ServiceProvider overhead so each test can create independent scopes easily.
///
/// Mirrors the Mongo test project's RepositoryFactory pattern for cross-provider
/// consistency in the test estate.
/// </summary>
internal static class RepositoryFactory
{
    // ── SQL Server (Testcontainers) — unique DB per test ────────────────────

    /// <summary>
    /// Creates a context, UoW, and repositories backed by a fresh SQL Server database.
    /// The schema is created via EnsureCreatedAsync. Suitable for most integration tests.
    /// The returned UoW owns the DbContext lifetime — dispose it when the test completes.
    /// </summary>
    public static async Task<(
        TestUnitOfWork<TestDbContext> UoW,
        ReadEFRepository<TestDbContext, int, TAggregate> ReadRepo,
        WriteEFRepository<TestDbContext, int, TAggregate> WriteRepo
    )> CreateAsync<TAggregate>(SqlServerTestFixture fixture)
        where TAggregate : AggregateRoot<int>, IAggregateRoot<int>
    {
        var options = fixture.CreateDbContextOptions();
        var ctx = new TestDbContext(options);
        await ctx.Database.EnsureCreatedAsync().ConfigureAwait(false);
        return CreateFromContext<TAggregate>(ctx);
    }

    // ── SQL Server — shared DB (concurrency tests) ──────────────────────────

    /// <summary>
    /// Creates repositories pointing to an EXISTING database. Used in concurrency tests
    /// where multiple independent scopes must share state. Caller is responsible for
    /// ensuring the schema exists before first use.
    /// </summary>
    public static (
        TestUnitOfWork<TestDbContext> UoW,
        ReadEFRepository<TestDbContext, int, TAggregate> ReadRepo,
        WriteEFRepository<TestDbContext, int, TAggregate> WriteRepo
    ) CreateWithSharedDb<TAggregate>(DbContextOptions<TestDbContext> options)
        where TAggregate : AggregateRoot<int>, IAggregateRoot<int>
    {
        var ctx = new TestDbContext(options);
        return CreateFromContext<TAggregate>(ctx);
    }

    // ── InMemory — spec evaluator unit tests only (K.2.10) ──────────────────

    /// <summary>
    /// Creates repositories backed by an EF Core InMemory database.
    /// Permitted ONLY for specification evaluator unit tests per K.2.10.
    /// Integration tests MUST use <see cref="CreateAsync{TAggregate}"/> instead.
    /// </summary>
    public static (
        TestUnitOfWork<TestDbContext> UoW,
        ReadEFRepository<TestDbContext, int, TAggregate> ReadRepo,
        WriteEFRepository<TestDbContext, int, TAggregate> WriteRepo
    ) CreateInMemory<TAggregate>()
        where TAggregate : AggregateRoot<int>, IAggregateRoot<int>
    {
        var dbName = $"test_{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        var ctx = new TestDbContext(options);
        return CreateFromContext<TAggregate>(ctx);
    }

    // ── Private ─────────────────────────────────────────────────────────────

    private static (
        TestUnitOfWork<TestDbContext> UoW,
        ReadEFRepository<TestDbContext, int, TAggregate> ReadRepo,
        WriteEFRepository<TestDbContext, int, TAggregate> WriteRepo
    ) CreateFromContext<TAggregate>(TestDbContext ctx)
        where TAggregate : AggregateRoot<int>, IAggregateRoot<int>
    {
        var uow = new TestUnitOfWork<TestDbContext>(ctx);

        var executor = new AutoCompiledSpecificationExecutor(
            new CompiledQueryCache(),
            new SpecificationAnalysisCache(),
            new FakeComplexityAnalyzer());

        var readRepo = new ReadEFRepository<TestDbContext, int, TAggregate>(
            uow,
            executor,
            NullLogger<ReadEFRepository<TestDbContext, int, TAggregate>>.Instance);

        var writeRepo = new WriteEFRepository<TestDbContext, int, TAggregate>(
            uow,
            NullLogger<WriteEFRepository<TestDbContext, int, TAggregate>>.Instance);

        return (uow, readRepo, writeRepo);
    }
}
