using Dsr.Architecture.Infrastructure.Persistence.Dapper.Specifications;
using Dsr.Architecture.Persistence.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper;

/// <summary>
/// Dependency injection extensions for Dapper persistence.
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Registers the Dapper context, its unit of work and the shared infrastructure, and returns the
    /// builder that registers the repositories of this context.
    /// </summary>
    /// <typeparam name="TContext">The Dapper context type; it needs a public constructor taking the connection string.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="options">Configures the connection settings; validated when the host starts.</param>
    /// <returns>The builder for the repositories of <typeparamref name="TContext"/>.</returns>
    public static DapperPersistenceBuilder<TContext> AddDapperPersistence<TContext>(
        this IServiceCollection services,
        Action<DapperDbContextOptions> options)
        where TContext : DapperDbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.AddOptions<DapperContextOptions<TContext>>()
            .Configure(holder => options(holder.Options))
            .Validate(
                holder => !string.IsNullOrWhiteSpace(holder.Options.ConnectionString),
                "DapperDbContextOptions.ConnectionString is required; set it in the AddDapperPersistence options callback.")
            .ValidateOnStart();

        // Shared by the singleton infrastructure below: the first Dapper context registered wins.
        services.TryAddSingleton(sp =>
            sp.GetRequiredService<IOptions<DapperContextOptions<TContext>>>().Value.Options);

        services.AddScoped<TContext>(sp =>
        {
            var contextOptions = sp.GetRequiredService<IOptions<DapperContextOptions<TContext>>>().Value.Options;
            return (TContext)Activator.CreateInstance(typeof(TContext), contextOptions.ConnectionString)!;
        });

        services.TryAddSingleton<IDapperSpecificationEvaluator, DapperSpecificationEvaluator>();
        services.TryAddSingleton<ISqlBuilder>(sp => new SqlBuilder(sp.GetRequiredService<DapperDbContextOptions>().Provider));
        services.TryAddSingleton<ISqlStatementBuilder>(sp => new SqlStatementBuilder(sp.GetRequiredService<DapperDbContextOptions>().Provider));
        services.TryAddSingleton(sp => new DapperAnalyticsBuilder(sp.GetRequiredService<DapperDbContextOptions>().Provider));

        services.AddScoped<IUnitOfWork<TContext>, UnitOfWork<TContext>>();
        services.TryAddScoped<Dsr.Architecture.Persistence.Abstractions.IUnitOfWork>(
            sp => sp.GetRequiredService<IUnitOfWork<TContext>>());

        return new DapperPersistenceBuilder<TContext>(services);
    }
}
