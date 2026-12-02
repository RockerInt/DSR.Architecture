namespace Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure.ReadmeSnippets;

/// <summary>The provider a README snippet belongs to; selects the sample source, using list and connection string.</summary>
internal enum SnippetProvider
{
    EntityFramework,
    Mongo,
    Dapper,
}

/// <summary>
/// The canonical sample set the README registration snippets may reference (FS-REL-02a). The samples are C# SOURCE
/// compiled together with each snippet, never test-assembly types, so a snippet that names any other consumer type
/// fails compilation with CS0246. Parts b/c/d extend the set only through their own spec.
/// </summary>
internal static class ReadmeSampleSources
{
    /// <summary>Closed local port, so no connection can be opened (no I/O).</summary>
    public const string SqlServerConnectionString = "Server=127.0.0.1,1;Database=readme;User Id=sa;Password=NotUsed1!;TrustServerCertificate=True;Connect Timeout=1";

    public const string MongoConnectionString = "mongodb://127.0.0.1:1/?serverSelectionTimeoutMS=500&connectTimeoutMS=500";

    /// <summary>Usings every snippet is compiled under (the documented fixed list; provider-specific entries follow).</summary>
    public static IReadOnlyList<string> Usings(SnippetProvider provider) => provider switch
    {
        SnippetProvider.EntityFramework =>
        [
            "System", "System.Collections.Generic", "System.Linq", "System.Threading.Tasks",
            "Microsoft.Extensions.DependencyInjection", "Microsoft.EntityFrameworkCore",
            "Dsr.Architecture.Infrastructure.Persistence.EntityFramework",
        ],
        SnippetProvider.Mongo =>
        [
            "System", "System.Collections.Generic", "System.Linq", "System.Threading.Tasks",
            "Microsoft.Extensions.DependencyInjection", "MongoDB.Bson",
            "Dsr.Architecture.Infrastructure.Persistence.Mongo",
        ],
        SnippetProvider.Dapper =>
        [
            "System", "System.Collections.Generic", "System.Linq", "System.Threading.Tasks",
            "Microsoft.Extensions.DependencyInjection",
            "Dsr.Architecture.Infrastructure.Persistence.Dapper",
        ],
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
    };

    public static string ConnectionString(SnippetProvider provider) =>
        provider == SnippetProvider.Mongo ? MongoConnectionString : SqlServerConnectionString;

    /// <summary>Sample types for the provider, as C# source (global namespace, public).</summary>
    public static string Source(SnippetProvider provider) => provider switch
    {
        SnippetProvider.EntityFramework => EntityFrameworkSource,
        SnippetProvider.Mongo => MongoSource,
        SnippetProvider.Dapper => DapperSource,
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
    };

    private const string EntityFrameworkSource = """
        using System;
        using Microsoft.EntityFrameworkCore;
        using Dsr.Architecture.Domain.Aggregates;
        using Dsr.Architecture.Result.Validation;

        internal sealed class Order : AggregateRoot<Guid>
        {
            public Order() : base(Guid.Empty) { }
        }

        internal sealed class Report : AggregateRoot<Guid>
        {
            public Report() : base(Guid.Empty) { }
        }

        internal sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
        {
            public DbSet<Order> Orders => Set<Order>();

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                modelBuilder.Ignore<ValidationCollector>();
                modelBuilder.Entity<Order>(b =>
                {
                    b.HasKey(e => e.Id);
                    b.Property(e => e.Id).ValueGeneratedNever();
                    b.Ignore(e => e.DomainEvents);
                });
            }
        }

        internal sealed class ReportingDbContext(DbContextOptions<ReportingDbContext> options) : DbContext(options)
        {
            public DbSet<Report> Reports => Set<Report>();

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                modelBuilder.Ignore<ValidationCollector>();
                modelBuilder.Entity<Report>(b =>
                {
                    b.HasKey(e => e.Id);
                    b.Property(e => e.Id).ValueGeneratedNever();
                    b.Ignore(e => e.DomainEvents);
                });
            }
        }
        """;

    private const string MongoSource = """
        using System;
        using Microsoft.Extensions.Options;
        using MongoDB.Bson;
        using Dsr.Architecture.Infrastructure.Persistence.Mongo.Abstractions;
        using Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;

        internal sealed class Order : MongoEntity
        {
            public Order() { }
        }

        internal sealed class AppDbContext : MongoDbContext
        {
            public AppDbContext(IOptions<MongoDbContextOptions> options)
                : base(o =>
                {
                    o.ConnectionString = options.Value.ConnectionString;
                    o.Database = options.Value.Database;
                })
            {
            }
        }
        """;

    private const string DapperSource = """
        using System;
        using Dsr.Architecture.Infrastructure.Persistence.Dapper;
        using Dsr.Architecture.Infrastructure.Persistence.Dapper.Providers;

        internal sealed class Order : DapperEntity<Guid>
        {
            public Order() { }
        }

        internal sealed class AppDbContext(string connectionString) : SqlServerDapperDbContext(connectionString);
        """;
}
