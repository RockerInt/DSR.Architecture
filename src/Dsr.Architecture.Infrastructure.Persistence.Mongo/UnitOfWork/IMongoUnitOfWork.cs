using Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;
using Dsr.Architecture.Persistence.Abstractions;
using MongoDB.Driver;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.UnitOfWork;

/// <summary>
/// Defines a unit of work interface for managing MongoDB transactions and operations.
/// </summary>
public interface IMongoUnitOfWork : IUnitOfWork
{
    /// <summary>
    /// Gets the MongoDB context associated with this Unit of Work.
    /// </summary>
    MongoDbContext Context { get; }

    /// <summary>
    /// Gets the current session handle, if one is active.
    /// </summary>
    IClientSessionHandle? Session { get; }

    /// <summary>
    /// Begins a new transaction.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task BeginTransactionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Commits the current transaction.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task CommitAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Rolls back the current transaction.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task RollbackAsync(CancellationToken cancellationToken = default);
}
