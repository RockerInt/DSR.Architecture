using System.Data;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper;

/// <summary>
/// Base class for Dapper database context that manages connections and transactions.
/// </summary>
public abstract class DapperDbContext : IDisposable
{
    protected readonly IDbConnection _connection;
    protected IDbTransaction? _transaction;
    private int _affectedRows;

    /// <summary>
    /// Gets the database connection.
    /// </summary>
    public IDbConnection Connection => _connection;

    /// <summary>
    /// Gets or sets the current transaction.
    /// </summary>
    public IDbTransaction? Transaction => _transaction;

    /// <summary>
    /// Initializes a new instance with the specified connection string.
    /// </summary>
    /// <param name="connectionString">The database connection string.</param>
    protected DapperDbContext(string connectionString)
    {
        _connection = CreateConnection(connectionString);
    }

    /// <summary>
    /// Creates the database connection. Override to use different database providers.
    /// </summary>
    protected abstract IDbConnection CreateConnection(string connectionString);

    /// <summary>
    /// Begins a new database transaction.
    /// </summary>
    public virtual IDbTransaction BeginTransaction()
    {
        if (_connection.State != ConnectionState.Open)
            _connection.Open();
        _transaction = _connection.BeginTransaction();
        return _transaction;
    }

    /// <summary>
    /// Begins a new database transaction with the specified isolation level.
    /// </summary>
    public virtual IDbTransaction BeginTransaction(IsolationLevel isolationLevel)
    {
        if (_connection.State != ConnectionState.Open)
            _connection.Open();
        _transaction = _connection.BeginTransaction(isolationLevel);
        return _transaction;
    }

    /// <summary>
    /// Accumulates the number of rows affected by an executed command into a per-scope counter.
    /// Called by write operations so that <see cref="UnitOfWork{TContext}.SaveChangesAsync"/>
    /// can return a meaningful total. Exposed as <c>protected internal</c> so that custom
    /// Dapper write operations in derived contexts or same-assembly repositories can also
    /// participate in row tracking.
    /// </summary>
    protected internal void TrackAffectedRows(int count) =>
        Interlocked.Add(ref _affectedRows, count);

    /// <summary>
    /// Returns the accumulated affected-row count and atomically resets it to zero.
    /// Only the owning <see cref="UnitOfWork{TContext}"/> should call this.
    /// </summary>
    internal int GetAndResetAffectedRows() =>
        Interlocked.Exchange(ref _affectedRows, 0);

    /// <summary>
    /// Commits the current transaction.
    /// </summary>
    public virtual void Commit()
    {
        _transaction?.Commit();
        _transaction = null;
    }

    /// <summary>
    /// Rolls back the current transaction.
    /// </summary>
    public virtual void Rollback()
    {
        _transaction?.Rollback();
        _transaction = null;
        // Discard accumulated rows — rolled-back operations did not affect the database.
        Interlocked.Exchange(ref _affectedRows, 0);
    }

    public void Dispose()
    {
        _transaction?.Dispose();
        _connection?.Dispose();
        GC.SuppressFinalize(this);
    }
}
