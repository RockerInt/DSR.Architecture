using Dsr.Architecture.Persistence.Abstractions;
using System.Data;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper;

/// <summary>
/// Implementation of IUnitOfWork for Dapper.
/// Manages database transactions for atomic operations.
/// </summary>
/// <typeparam name="TContext">The type of the Dapper database context.</typeparam>
public class UnitOfWork<TContext> : IUnitOfWork<TContext>, ITransactionalDapperUnitOfWork
    where TContext : DapperDbContext
{
    private readonly TContext _context;
    private bool _disposed;

    /// <summary>
    /// Gets the Dapper context for this unit of work.
    /// </summary>
    public TContext Context => _context;

    /// <summary>
    /// Gets the current transaction, if any.
    /// </summary>
    public IDbTransaction? CurrentTransaction => _context.Transaction;

    /// <summary>
    /// Initializes a new instance of the <see cref="UnitOfWork{TContext}"/> class.
    /// </summary>
    /// <param name="context">The database context.</param>
    public UnitOfWork(TContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Commits all changes made in the context of this unit of work to the database.
    /// </summary>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/> to observe while waiting for the task to complete.</param>
    /// <returns>A <see cref="Task{Int32}"/> representing the asynchronous operation.</returns>
    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var rowsAffected = _context.GetAndResetAffectedRows();
        _context.Commit();
        return await Task.FromResult(rowsAffected).ConfigureAwait(false);
    }

    /// <summary>
    /// Begins a new database transaction.
    /// </summary>
    /// <returns>The newly created database transaction.</returns>
    public IDbTransaction BeginTransaction() => _context.BeginTransaction();

    /// <summary>
    /// Begins a new database transaction with the specified isolation level.
    /// </summary>
    /// <param name="isolationLevel">The isolation level for the transaction.</param>
    /// <returns>The newly created database transaction.</returns>
    public IDbTransaction BeginTransaction(IsolationLevel isolationLevel) => _context.BeginTransaction(isolationLevel);

    /// <summary>
    /// Executes an operation within a database transaction.
    /// </summary>
    /// <param name="operation">The operation to execute.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/> to observe while waiting for the task to complete.</param>
    public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
    {
        try
        {
            _context.BeginTransaction();
            await operation(cancellationToken).ConfigureAwait(false);
            _context.Commit();
        }
        catch
        {
            _context.Rollback();
            throw;
        }
    }

    /// <summary>
    /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Releases the unmanaged resources used by the unit of work and optionally releases the managed resources.
    /// </summary>
    /// <param name="disposing">True to release both managed and unmanaged resources; false to release only unmanaged resources.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            if (disposing)
            {
                _context?.Dispose();
            }
            _disposed = true;
        }
    }
}
