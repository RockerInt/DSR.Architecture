using Testcontainers.MsSql;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

/// <summary>
/// Shared test fixture that spins up a SQL Server 2022 container via Testcontainers.
/// One instance per test class (<see cref="IClassFixture{T}"/>); each test method
/// gets an isolated database via <see cref="CreateDbContextOptions"/> so no shared
/// mutable state exists between tests (K.2.4, K.2.5).
///
/// The container is started once and torn down when the test class completes.
/// Individual databases are created lazily by EF Core's EnsureCreatedAsync and
/// destroyed with the container — no explicit cleanup needed.
/// </summary>
public sealed class SqlServerTestFixture : IAsyncLifetime
{
    private MsSqlContainer _container = null!;

    /// <summary>Base connection string pointing to the container's mapped port.</summary>
    public string ConnectionString { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _container = new MsSqlBuilder()
            .WithImage("mcr.microsoft.com/mssql/server:2022-latest")
            .Build();

        await _container.StartAsync().ConfigureAwait(false);
        ConnectionString = _container.GetConnectionString();
    }

    /// <summary>
    /// Creates <see cref="DbContextOptions{TContext}"/> pointing to a unique database
    /// within the SQL Server container. Each call produces a fresh, isolated database.
    /// Caller must call <c>context.Database.EnsureCreatedAsync()</c> to create the schema.
    /// </summary>
    internal DbContextOptions<TestDbContext> CreateDbContextOptions()
    {
        var dbName = $"test_{Guid.NewGuid():N}";
        return new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlServer($"{ConnectionString};Database={dbName};TrustServerCertificate=True")
            .Options;
    }

    /// <summary>
    /// Creates <see cref="DbContextOptions{TContext}"/> pointing to a specific named
    /// database. Used for concurrency tests where multiple scopes must observe the
    /// same state.
    /// </summary>
    internal DbContextOptions<TestDbContext> CreateDbContextOptionsForDatabase(string databaseName)
    {
        return new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlServer($"{ConnectionString};Database={databaseName};TrustServerCertificate=True")
            .Options;
    }

    public async Task DisposeAsync()
    {
        await _container.DisposeAsync().ConfigureAwait(false);
    }
}
