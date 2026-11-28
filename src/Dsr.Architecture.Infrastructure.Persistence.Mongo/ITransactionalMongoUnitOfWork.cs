using Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;
using Dsr.Architecture.Persistence.Abstractions;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Defines a unit of work interface for managing MongoDB transactions and operations.
/// </summary>
public interface ITransactionalMongoUnitOfWork : ITransactionalUnitOfWork
{
    /// <summary>
    /// Gets the MongoDbContext associated with this Unit of Work.
    /// </summary>
    MongoDbContext Context { get; }
}
