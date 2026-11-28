using Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;
using Dsr.Architecture.Persistence.Abstractions;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Defines a unit of work interface for managing MongoDB transactions and operations.
/// This interface provides methods for completing transactions and accessing the underlying MongoDbContext.
/// </summary>
/// <typeparam name="TContext">The type of the MongoDB context.</typeparam>
public interface IUnitOfWork<TContext> : IUnitOfWork, ITransactionalUnitOfWork
    where TContext : MongoDbContext
{
    /// <summary>
    /// Gets the MongoDbContext associated with this Unit of Work.
    /// This property provides access to the underlying database context for performing operations.
    /// </summary>
    TContext Context { get; }
}
