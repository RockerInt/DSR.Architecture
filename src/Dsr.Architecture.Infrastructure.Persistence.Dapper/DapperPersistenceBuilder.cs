using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Persistence.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper;

/// <summary>
/// Registers the repositories of one Dapper context. Every repository is a closed scoped
/// registration over <typeparamref name="TContext"/>, so the container validates it at build time.
/// </summary>
/// <typeparam name="TContext">The Dapper context the repositories belong to.</typeparam>
public sealed class DapperPersistenceBuilder<TContext>
    where TContext : DapperDbContext
{
    private readonly IServiceCollection _services;

    internal DapperPersistenceBuilder(IServiceCollection services)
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
                ServiceDescriptor.Scoped<IRepository<TId, TAggregate>, DapperRepository<TContext, TId, TAggregate>>(),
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
                ServiceDescriptor.Scoped<IReadRepository<TId, TAggregate>, DapperReadRepository<TContext, TId, TAggregate>>(),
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
                ServiceDescriptor.Scoped<IWriteRepository<TId, TAggregate>, DapperWriteRepository<TContext, TId, TAggregate>>(),
            ]);
}

/// <summary>
/// Connection settings captured for one Dapper context, so two contexts never share a connection string.
/// </summary>
internal sealed class DapperContextOptions<TContext>
    where TContext : DapperDbContext
{
    public DapperDbContextOptions Options { get; } = new();
}
