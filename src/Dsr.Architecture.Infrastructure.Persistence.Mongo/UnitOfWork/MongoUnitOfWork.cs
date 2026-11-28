using Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;
using MongoDB.Driver;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.UnitOfWork;

/// <summary>
/// Implementation of the unit-of-work pattern for MongoDB.
/// <para>
/// BUG-16 FIX: Removed the local <c>_session</c> field.  Previously this class and
/// MongoDbContext both held references to the same IClientSessionHandle, creating a
/// double-dispose race and a state desync.  All session state is now owned exclusively by
/// MongoDbContext; this class delegates to it through the existing context API.
/// </para>
/// </summary>
/// <typeparam name="TContext">The concrete MongoDbContext type.</typeparam>
public class MongoUnitOfWork<TContext> : IMongoUnitOfWork, IAsyncDisposable, IDisposable
    where TContext : MongoDbContext
{
    private readonly TContext _context;
    private bool _disposed;

    /// <summary>Initializes a new instance using constructor injection.</summary>
    public MongoUnitOfWork(TContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <inheritdoc/>
    public MongoDbContext Context => _context;

    /// <summary>
    /// Gets the current session handle from the context, if one is active.
    /// </summary>
    public IClientSessionHandle? Session => _context.Session;

    // ──────────────────────────────────────────────────────────────────────────────
    // Transaction management
    // ──────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Begins a new MongoDB session and starts a transaction.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when a transaction is already in progress.
    /// </exception>
    public async Task BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (_context.HasActiveSession)
            throw new InvalidOperationException(
                "A transaction is already in progress for this context.");

        var session = await _context.StartSessionAsync(cancellationToken).ConfigureAwait(false);
        session.StartTransaction();
    }

    /// <summary>Commits the active transaction.</summary>
    /// <exception cref="InvalidOperationException">Thrown when no transaction is in progress.</exception>
    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        if (!_context.HasActiveSession)
            throw new InvalidOperationException("No transaction is currently in progress.");

        await _context.Session!.CommitTransactionAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Rolls back the active transaction. No-op if no transaction is in progress.</summary>
    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        if (_context.HasActiveSession)
            await _context.Session!.AbortTransactionAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Commits the active transaction if one is in progress and returns 1.
    /// Returns 0 when no session is active (no pending changes).
    /// </summary>
    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        if (_context.HasActiveSession)
        {
            await _context.Session!.CommitTransactionAsync(cancellationToken).ConfigureAwait(false);
            return 1;
        }

        return 0;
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
    /// BUG-16 FIX: only one Dispose path, delegated to context.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _context.DisposeSession();
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}
