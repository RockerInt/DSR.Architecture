using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Abstractions;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Repositories;
using Dsr.Architecture.Persistence.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Registers the repositories of one MongoDB context. Every repository is a closed scoped
/// registration over <typeparamref name="TContext"/>, so the container validates it at build time.
/// </summary>
/// <typeparam name="TContext">The MongoDB context the repositories belong to.</typeparam>
public sealed class MongoPersistenceBuilder<TContext>
    where TContext : MongoDbContext
{
    private readonly IServiceCollection _services;

    internal MongoPersistenceBuilder(IServiceCollection services)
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
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>, IMongoEntity<TId>
        => RepositoryRegistration<TId, TAggregate>.Add(
            _services,
            typeof(TContext),
            [
                ServiceDescriptor.Scoped<IRepository<TId, TAggregate>, MongoRepository<TContext, TId, TAggregate>>(),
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
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>, IMongoEntity<TId>
        => RepositoryRegistration<TId, TAggregate>.Add(
            _services,
            typeof(TContext),
            [
                ServiceDescriptor.Scoped<IReadRepository<TId, TAggregate>, MongoReadRepository<TContext, TId, TAggregate>>(),
            ]);

    /// <summary>Registers <see cref="IWriteRepository{TId, TAggregate}"/> only.</summary>
    /// <typeparam name="TId">The aggregate identifier type.</typeparam>
    /// <typeparam name="TAggregate">The aggregate type.</typeparam>
    /// <returns>The registration.</returns>
    /// <exception cref="InvalidOperationException">The aggregate is already registered by another context.</exception>
    public RepositoryRegistration<TId, TAggregate> AddWriteRepository<TId, TAggregate>()
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>, IMongoEntity<TId>
        => RepositoryRegistration<TId, TAggregate>.Add(
            _services,
            typeof(TContext),
            [
                ServiceDescriptor.Scoped<IWriteRepository<TId, TAggregate>, MongoWriteRepository<TContext, TId, TAggregate>>(),
            ]);
}

/// <summary>Start-time check that the Mongo connection settings are present.</summary>
internal sealed class MongoDbContextOptionsValidator : IValidateOptions<MongoDbContextOptions>
{
    public ValidateOptionsResult Validate(string? name, MongoDbContextOptions options)
    {
        var failures = new List<string>();
        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            failures.Add("MongoDbContextOptions.ConnectionString is required; set it in the AddMongoPersistence options callback.");
        }

        if (string.IsNullOrWhiteSpace(options.Database))
        {
            failures.Add("MongoDbContextOptions.Database is required; set it in the AddMongoPersistence options callback.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
