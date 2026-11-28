using Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;
using Dsr.Architecture.Persistence.Abstractions;
using MongoDB.Driver;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.UnitOfWork;

/// <summary>
/// Implementation of the unit-of-work pattern for a specific MongoDbContext.
/// <para>
/// BUG-16 FIX: Removed the local <c>_session</c> field.  Previously this class kept its own
/// IClientSessionHandle reference in parallel with MongoDbContext._session, causing a dispose
/// conflict (both objects would call Dispose on the same handle) and a state desync where
/// the UoW thought no transaction was active while the context had one open.
/// All session state is now owned exclusively by MongoDbContext; this class delegates to it.
/// </para>
/// </summary>
/// <typeparam name="TContext">The concrete MongoDbContext type.</typeparam>
public class UnitOfWork<TContext> : IUnitOfWork<TContext>, IMongoUnitOfWork, IAsyncDisposable, IDisposable
    where TContext : MongoDbContext
{
    private readonly TContext _context;
    private bool _disposed;

    /// <summary>Initializes a new instance using constructor injection.</summary>
    public UnitOfWork(TContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <inheritdoc/>
    public TContext Context => _context;

    /// <inheritdoc/>
    MongoDbContext IMongoUnitOfWork.Context => _context;

    /// <summary>
    /// Gets the current session handle from the context, if one is active.
    /// Provided for callers that need to pass the session to other components directly.
    /// </summary>
    public IClientSessionHandle? Session => _context.Session;

    // ──────────────────────────────────────────────────────────────────────────────
    // Transaction management — delegates entirely to MongoDbContext
    // ──────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Begins a new MongoDB session and starts a transaction.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when a transaction is already in progress in this context.
    /// </exception>
    public async Task BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        // BUG-16 FIX: guard uses context state, not a local field.
        if (_context.HasActiveSession)
            throw new InvalidOperationException(
                "A transaction is already in progress for this context. " +
                "Commit or roll back the current transaction before starting a new one.");

        // StartSessionAsync stores the handle inside the context.
        // Repositories check Context.Session to enlist in the transaction automatically.
        var session = await _context.StartSessionAsync(cancellationToken).ConfigureAwait(false);
        session.StartTransaction();
    }

    /// <summary>
    /// Commits the active transaction.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when no transaction is currently in progress.
    /// </exception>
    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        if (!_context.HasActiveSession)
            throw new InvalidOperationException(
                "No transaction is currently in progress. " +
                "Call BeginTransactionAsync before CommitAsync.");

        await _context.Session!.CommitTransactionAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Rolls back the active transaction. No-op if no transaction is in progress.
    /// </summary>
    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        if (_context.HasActiveSession)
            await _context.Session!.AbortTransactionAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns 1 when an active transaction session is present (changes are pending commit),
    /// or 0 when no session is active (auto-commit mode, no pending changes).
    /// <para>
    /// ISSUE-B6 FIX: This method no longer commits the transaction.  Previously calling
    /// CommitTransactionAsync here meant that:
    /// (a) A second call to SaveChangesAsync would throw "no transaction found".
    /// (b) An explicit CommitAsync() call after SaveChangesAsync would also throw.
    /// Transaction lifecycle is exclusively owned by CommitAsync / RollbackAsync /
    /// ExecuteInTransactionAsync.  SaveChangesAsync is a lightweight status indicator.
    /// </para>
    /// </summary>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(_context.HasActiveSession ? 1 : 0);

    /// <summary>
    /// Executes <paramref name="operation"/> inside a new transaction, committing on success
    /// and rolling back on any exception.
    /// </summary>
    public async Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken = default)
    {
        await BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await operation(cancellationToken).ConfigureAwait(false);
            await CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    // ──────────────────────────────────────────────────────────────────────────────
    // Lifecycle
    // ──────────────────────────────────────────────────────────────────────────────

    /// <summary>Asynchronously disposes the session via the context.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        await _context.DisposeAsync().ConfigureAwait(false);
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Disposes the unit of work and releases the session through the context.
    /// BUG-16 FIX: Only one code path disposes the session — the context itself.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        // BUG-16 FIX: delegate to context; do NOT dispose a local _session field.
        _context.DisposeSession();
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}
