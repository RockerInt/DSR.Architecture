using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Interfaces;
using Dsr.Architecture.Persistence.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework;

/// <summary>
/// Registers the repositories of one EF Core context. Every repository is a closed scoped registration
/// over <typeparamref name="TContext"/> that calls exactly one constructor, so the container never chooses
/// between the <c>IUnitOfWork&lt;TContext&gt;</c> and <c>ITransactionalEFUnitOfWork</c> constructors.
/// </summary>
/// <typeparam name="TContext">The EF Core context the repositories belong to.</typeparam>
public sealed class EfPersistenceBuilder<TContext>
    where TContext : DbContext
{
    private readonly IServiceCollection _services;

    // Read when a repository is resolved, so the result does not depend on call order.
    private bool _enlisted;

    internal EfPersistenceBuilder(IServiceCollection services)
    {
        _services = services;
    }

    /// <summary>
    /// Registers the unified repository: <see cref="IRepository{TId, TAggregate}"/>, with
    /// <see cref="IReadRepository{TId, TAggregate}"/> and <see cref="IWriteRepository{TId, TAggregate}"/>
    /// forwarding to the same scoped instance.
    /// </summary>
    /// <typeparam name="TId">The aggregate identifier type.</typeparam>
    /// <typeparam name="TAggregate">The aggregate type.</typeparam>
    /// <returns>The registration.</returns>
    /// <exception cref="InvalidOperationException">The aggregate is already registered by another context.</exception>
    public RepositoryRegistration<TId, TAggregate> AddRepository<TId, TAggregate>()
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        => RepositoryRegistration<TId, TAggregate>.Add(
            _services,
            typeof(TContext),
            [
                ServiceDescriptor.Scoped(
                    typeof(IRepository<TId, TAggregate>),
                    sp => CreateUnified<TId, TAggregate>(sp)),
                ServiceDescriptor.Scoped(
                    typeof(IReadRepository<TId, TAggregate>),
                    sp => sp.GetRequiredService<IRepository<TId, TAggregate>>()),
                ServiceDescriptor.Scoped(
                    typeof(IWriteRepository<TId, TAggregate>),
                    sp => sp.GetRequiredService<IRepository<TId, TAggregate>>()),
            ]);

    /// <summary>Registers <see cref="IReadRepository{TId, TAggregate}"/> only.</summary>
    /// <typeparam name="TId">The aggregate identifier type.</typeparam>
    /// <typeparam name="TAggregate">The aggregate type.</typeparam>
    /// <returns>The registration.</returns>
    /// <exception cref="InvalidOperationException">The aggregate is already registered by another context.</exception>
    public RepositoryRegistration<TId, TAggregate> AddReadRepository<TId, TAggregate>()
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        => RepositoryRegistration<TId, TAggregate>.Add(
            _services,
            typeof(TContext),
            [
                ServiceDescriptor.Scoped(
                    typeof(IReadRepository<TId, TAggregate>),
                    sp => CreateRead<TId, TAggregate>(sp)),
            ]);

    /// <summary>Registers <see cref="IWriteRepository{TId, TAggregate}"/> only.</summary>
    /// <typeparam name="TId">The aggregate identifier type.</typeparam>
    /// <typeparam name="TAggregate">The aggregate type.</typeparam>
    /// <returns>The registration.</returns>
    /// <exception cref="InvalidOperationException">The aggregate is already registered by another context.</exception>
    public RepositoryRegistration<TId, TAggregate> AddWriteRepository<TId, TAggregate>()
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        => RepositoryRegistration<TId, TAggregate>.Add(
            _services,
            typeof(TContext),
            [
                ServiceDescriptor.Scoped(
                    typeof(IWriteRepository<TId, TAggregate>),
                    sp => CreateWrite<TId, TAggregate>(sp)),
            ]);

    /// <summary>
    /// Makes this context's repositories use the <see cref="ITransactionalEFUnitOfWork"/> constructor and
    /// tracks the context in <see cref="IDbContextAccessor"/>. Registers the accessor and the multi-context
    /// unit of work once per container. May be called before or after the <c>Add*Repository</c> calls.
    /// </summary>
    /// <returns>This builder.</returns>
    public EfPersistenceBuilder<TContext> EnlistInMultiContextUnitOfWork()
    {
        _enlisted = true;
        _services.TryAddScoped<IDbContextAccessor, ScopedDbContextAccessor>();
        _services.TryAddScoped<ITransactionalEFUnitOfWork, MultiContextUnitOfWork>();
        return this;
    }

    private EFRepository<TContext, TId, TAggregate> CreateUnified<TId, TAggregate>(IServiceProvider sp)
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    {
        var executor = sp.GetRequiredService<ICompiledSpecificationExecutor>();
        var readLogger = sp.GetRequiredService<ILogger<ReadEFRepository<TContext, TId, TAggregate>>>();
        var writeLogger = sp.GetRequiredService<ILogger<WriteEFRepository<TContext, TId, TAggregate>>>();

        if (_enlisted)
        {
            return new EFRepository<TContext, TId, TAggregate>(
                ResolveEnlistedUnitOfWork(sp), executor, readLogger, writeLogger);
        }

        return new EFRepository<TContext, TId, TAggregate>(
            sp.GetRequiredService<IUnitOfWork<TContext>>(), executor, readLogger, writeLogger);
    }

    private ReadEFRepository<TContext, TId, TAggregate> CreateRead<TId, TAggregate>(IServiceProvider sp)
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    {
        var executor = sp.GetRequiredService<ICompiledSpecificationExecutor>();
        var logger = sp.GetRequiredService<ILogger<ReadEFRepository<TContext, TId, TAggregate>>>();

        if (_enlisted)
        {
            return new ReadEFRepository<TContext, TId, TAggregate>(ResolveEnlistedUnitOfWork(sp), executor, logger);
        }

        return new ReadEFRepository<TContext, TId, TAggregate>(
            sp.GetRequiredService<IUnitOfWork<TContext>>(), executor, logger);
    }

    private WriteEFRepository<TContext, TId, TAggregate> CreateWrite<TId, TAggregate>(IServiceProvider sp)
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    {
        var logger = sp.GetRequiredService<ILogger<WriteEFRepository<TContext, TId, TAggregate>>>();

        if (_enlisted)
        {
            return new WriteEFRepository<TContext, TId, TAggregate>(ResolveEnlistedUnitOfWork(sp), logger);
        }

        return new WriteEFRepository<TContext, TId, TAggregate>(
            sp.GetRequiredService<IUnitOfWork<TContext>>(), logger);
    }

    // The accessor must track the context before the repository looks it up in the unit of work.
    private static ITransactionalEFUnitOfWork ResolveEnlistedUnitOfWork(IServiceProvider sp)
    {
        sp.GetRequiredService<IDbContextAccessor>().GetOrAdd<TContext>();
        return sp.GetRequiredService<ITransactionalEFUnitOfWork>();
    }
}

/// <summary>Options type that carries the start-time connection check of one EF context.</summary>
internal sealed class EfContextStartupCheck<TContext>
    where TContext : DbContext
{
}

/// <summary>Fails host start when the context has no database provider or no connection string.</summary>
internal sealed class EfContextStartupValidator<TContext>(IServiceScopeFactory scopeFactory)
    : IValidateOptions<EfContextStartupCheck<TContext>>
    where TContext : DbContext
{
    public ValidateOptionsResult Validate(string? name, EfContextStartupCheck<TContext> options)
    {
        using var scope = scopeFactory.CreateScope();
        var dbOptions = scope.ServiceProvider.GetRequiredService<DbContextOptions<TContext>>();

        if (!dbOptions.Extensions.Any(extension => extension.Info.IsDatabaseProvider))
        {
            return ValidateOptionsResult.Fail(
                $"The ConnectionString for {typeof(TContext).Name} is missing: the AddEfPersistence options callback configures no database provider.");
        }

        var relational = dbOptions.Extensions.OfType<RelationalOptionsExtension>().FirstOrDefault();
        if (relational is not null
            && string.IsNullOrWhiteSpace(relational.ConnectionString)
            && relational.Connection is null)
        {
            return ValidateOptionsResult.Fail(
                $"The ConnectionString for {typeof(TContext).Name} is missing: set it in the AddEfPersistence options callback.");
        }

        return ValidateOptionsResult.Success;
    }
}
