using Dsr.Architecture.Infrastructure.Persistence.Dapper.Specifications;
using Dsr.Architecture.Persistence.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using System.Data;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper;

/// <summary>
/// Dependency injection extensions for Dapper persistence.
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds Dapper persistence services with unified repository pattern.
    /// </summary>
    public static IServiceCollection AddUnifiedDapperPersistence<TContext>(
        this IServiceCollection services,
        Action<DapperDbContextOptions> options)
        where TContext : DapperDbContext
    {
        var dapperOptions = new DapperDbContextOptions();
        options(dapperOptions);
        services.AddSingleton(dapperOptions);

        // Register context
        services.AddScoped<TContext>(sp =>
        {
            var options = sp.GetRequiredService<DapperDbContextOptions>();
            return (TContext)Activator.CreateInstance(typeof(TContext), options.ConnectionString)!;
        });

        // Register specification evaluator
        services.AddSingleton<IDapperSpecificationEvaluator, DapperSpecificationEvaluator>();
        services.AddSingleton<ISqlBuilder>(_ => new SqlBuilder(dapperOptions.Provider));
        services.AddSingleton<ISqlStatementBuilder>(_ => new SqlStatementBuilder(dapperOptions.Provider));
        services.AddSingleton(_ => new DapperAnalyticsBuilder(dapperOptions.Provider));

        // Register unit of work
        services.AddScoped<IUnitOfWork<TContext>, UnitOfWork<TContext>>();
        services.AddScoped<Dsr.Architecture.Persistence.Abstractions.IUnitOfWork>(sp => sp.GetRequiredService<IUnitOfWork<TContext>>());

        // Register repositories
        services.AddScoped(typeof(IRepository<,>), typeof(DapperRepository<,,>));
        services.AddScoped(typeof(IReadRepository<,>), typeof(DapperReadRepository<,,>));
        services.AddScoped(typeof(IWriteRepository<,>), typeof(DapperWriteRepository<,,>));

        return services;
    }

    /// <summary>
    /// Adds Dapper read-only persistence services.
    /// </summary>
    public static IServiceCollection AddReadOnlyDapperPersistence<TContext>(
        this IServiceCollection services,
        Action<DapperDbContextOptions> options)
        where TContext : DapperDbContext
    {
        var dapperOptions = new DapperDbContextOptions();
        options(dapperOptions);
        services.AddSingleton(dapperOptions);

        services.AddScoped<TContext>(sp =>
        {
            var opt = sp.GetRequiredService<DapperDbContextOptions>();
            return (TContext)Activator.CreateInstance(typeof(TContext), opt.ConnectionString)!;
        });

        services.AddSingleton<IDapperSpecificationEvaluator, DapperSpecificationEvaluator>();
        services.AddSingleton<ISqlBuilder>(_ => new SqlBuilder(dapperOptions.Provider));
        services.AddSingleton(_ => new DapperAnalyticsBuilder(dapperOptions.Provider));
        
        services.AddScoped<IUnitOfWork<TContext>, UnitOfWork<TContext>>();
        services.AddScoped(typeof(IReadRepository<,>), typeof(DapperReadRepository<,,>));

        return services;
    }

    /// <summary>
    /// Adds Dapper write-only persistence services.
    /// </summary>
    public static IServiceCollection AddWriteDapperPersistence<TContext>(
        this IServiceCollection services,
        Action<DapperDbContextOptions> options)
        where TContext : DapperDbContext
    {
        var dapperOptions = new DapperDbContextOptions();
        options(dapperOptions);
        services.AddSingleton(dapperOptions);

        services.AddScoped<TContext>(sp =>
        {
            var opt = sp.GetRequiredService<DapperDbContextOptions>();
            return (TContext)Activator.CreateInstance(typeof(TContext), opt.ConnectionString)!;
        });

        services.AddSingleton<ISqlBuilder>(_ => new SqlBuilder(dapperOptions.Provider));
        services.AddSingleton<ISqlStatementBuilder>(_ => new SqlStatementBuilder(dapperOptions.Provider));
        services.AddScoped<IUnitOfWork<TContext>, UnitOfWork<TContext>>();
        services.AddScoped(typeof(IWriteRepository<,>), typeof(DapperWriteRepository<,,>));

        return services;
    }

    /// <summary>
    /// Adds transactional unit of work for multi-context scenarios.
    /// </summary>
    public static IServiceCollection AddTransactionalDapperUnitOfWork(this IServiceCollection services)
    {
        services.AddScoped<ITransactionalDapperUnitOfWork, TransactionalDapperUnitOfWork>();
        return services;
    }
}
