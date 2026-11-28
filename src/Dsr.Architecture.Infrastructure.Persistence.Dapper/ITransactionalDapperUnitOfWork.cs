using Dsr.Architecture.Persistence.Abstractions;
using System.Data;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper;

/// <summary>
/// Defines a unit of work that supports Dapper transactions.
/// </summary>
public interface ITransactionalDapperUnitOfWork : ITransactionalUnitOfWork
{
    /// <summary>
    /// Begins a new database transaction.
    /// </summary>
    IDbTransaction BeginTransaction();

    /// <summary>
    /// Begins a new database transaction with the specified isolation level.
    /// </summary>
    IDbTransaction BeginTransaction(IsolationLevel isolationLevel);

    /// <summary>
    /// Gets the current transaction, if any.
    /// </summary>
    IDbTransaction? CurrentTransaction { get; }
}
