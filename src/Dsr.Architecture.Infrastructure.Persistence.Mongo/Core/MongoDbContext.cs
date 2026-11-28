using MongoDB.Driver;
using MongoDB.Bson;
using System.Collections.Concurrent;
using System.Reflection;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;

/// <summary>
/// Represents the MongoDB database context for managing collections and sessions.
/// <para>
/// BUG-01 FIX: MongoClient is cached per connection-string in a static ConcurrentDictionary so
/// one connection-pool is shared across all scoped context instances.  Previously a new
/// MongoClient (and therefore a new pool) was created on every request.
/// </para>
/// <para>
/// BUG-02 FIX: GetCollection&lt;T&gt;() now resolves the collection name from the
/// [BsonCollection] attribute before falling back to the C# type name.
/// </para>
/// <para>
/// BUG-19 FIX: Implements IAsyncDisposable so IClientSessionHandle is disposed correctly.
/// </para>
/// <para>
/// BUG-22 FIX: ExecuteInTransactionAsync is marked [Obsolete]. All transaction orchestration
/// must go through UnitOfWork to avoid bypassing session tracking.
/// </para>
/// </summary>
public abstract class MongoDbContext : IAsyncDisposable, IDisposable
{
    // BUG-01 FIX: One MongoClient (= one connection pool) per unique connection string,
    // shared across all context instances for the lifetime of the process.
    private static readonly ConcurrentDictionary<string, IMongoClient> _clientCache = new();

    // ISSUE-C1 FIX: Cache reflection results for collection name resolution.
    // GetCustomAttributes() is O(n) reflection on every call; hot-path GetCollection<T>()
    // is called per-operation.  null sentinel is stored when no attribute is found so the
    // fallback (type name) is applied without re-running reflection.
    private static readonly ConcurrentDictionary<Type, string?> _collectionNameCache = new();

    private readonly IMongoDatabase _database;
    private readonly IMongoClient _client;
    private IClientSessionHandle? _session;
    private bool _disposed;

    /// <summary>Gets the MongoDB client instance.</summary>
    public IMongoClient Client => _client;

    /// <summary>Gets the MongoDB database instance.</summary>
    public IMongoDatabase Database => _database;

    /// <summary>Gets the current session handle, if one is active.</summary>
    public IClientSessionHandle? Session => _session;

    /// <summary>Gets whether an active transaction session currently exists.</summary>
    public bool HasActiveSession => _session is not null && _session.IsInTransaction;

    /// <summary>
    /// Initializes a new instance of the MongoDbContext class.
    /// The underlying <see cref="MongoClient"/> is reused across instances that share the
    /// same connection string, preventing connection-pool explosion under load.
    /// </summary>
    /// <param name="options">Action to configure MongoDB context options.</param>
    protected MongoDbContext(Action<MongoDbContextOptions> options)
    {
        var mongoOptions = new MongoDbContextOptions();
        options(mongoOptions);

        if (!ValidateOptions(mongoOptions))
            throw new ArgumentException(
                "Invalid MongoDB options: ConnectionString and Database are required.",
                nameof(options));

        // Ensure BSON conventions are registered exactly once.
        MongoDbConfigurator.EnsureConfigured();

        // BUG-01 FIX: reuse or create a MongoClient for this connection string.
        _client = _clientCache.GetOrAdd(mongoOptions.ConnectionString, _ =>
        {
            var settings = MongoClientSettings.FromConnectionString(mongoOptions.ConnectionString);
            settings.ServerSelectionTimeout  = TimeSpan.FromMilliseconds(mongoOptions.ServerSelectionTimeoutMs);
            settings.ConnectTimeout          = TimeSpan.FromMilliseconds(mongoOptions.ConnectionTimeoutMs);
            settings.SocketTimeout           = TimeSpan.FromMilliseconds(mongoOptions.SocketTimeoutMs);
            settings.RetryReads              = mongoOptions.RetryReads;
            settings.RetryWrites             = mongoOptions.RetryWrites;
            settings.MaxConnectionPoolSize   = mongoOptions.MaxConnectionPoolSize;
            settings.MinConnectionPoolSize   = mongoOptions.MinConnectionPoolSize;
            settings.MaxConnectionIdleTime   = TimeSpan.FromMilliseconds(mongoOptions.MaxIdleTimeMs);
            settings.WaitQueueTimeout        = TimeSpan.FromMilliseconds(mongoOptions.WaitQueueTimeMs);
            return new MongoClient(settings);
        });

        _database = _client.GetDatabase(mongoOptions.Database);
    }

    // ──────────────────────────────────────────────────────────────────────────────
    // Collection resolution
    // ──────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Gets a MongoDB collection.
    /// BUG-02 FIX: Resolves the collection name from [BsonCollection] attribute first;
    /// only falls back to the C# type name when no attribute is present.
    /// </summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="collectionName">Optional explicit collection name override.</param>
    public IMongoCollection<T> GetCollection<T>(string? collectionName = null)
    {
        var name = collectionName
            ?? ResolveCollectionName(typeof(T))
            ?? typeof(T).Name;
        return _database.GetCollection<T>(name);
    }

    /// <summary>
    /// Gets a MongoDB collection with the specified name and custom settings.
    /// </summary>
    public IMongoCollection<T> GetCollection<T>(string collectionName, MongoCollectionSettings? settings)
        => _database.GetCollection<T>(collectionName, settings);

    /// <summary>
    /// Resolves the MongoDB collection name from [BsonCollection] attributes.
    /// Checks both the root-namespace and Abstractions-namespace variants.
    /// <para>
    /// ISSUE-C1 FIX: Results are cached in a static ConcurrentDictionary so reflection
    /// runs only once per type.  Subsequent calls are O(1) dictionary lookups.
    /// </para>
    /// </summary>
    private static string? ResolveCollectionName(Type type)
        => _collectionNameCache.GetOrAdd(type, ResolveCollectionNameCore);

    private static string? ResolveCollectionNameCore(Type type)
    {
        foreach (var attr in type.GetCustomAttributes(inherit: true))
        {
            // Root BsonCollectionAttribute — CollectionName property
            var collectionNameProp = attr.GetType().GetProperty("CollectionName");
            if (collectionNameProp is not null)
            {
                var value = collectionNameProp.GetValue(attr) as string;
                if (!string.IsNullOrEmpty(value))
                    return value;
            }

            // Abstractions BsonCollectionAttribute — Name property (fallback)
            var nameProp = attr.GetType().GetProperty("Name");
            if (nameProp is not null
                && attr.GetType().Name == "BsonCollectionAttribute"
                && !string.IsNullOrEmpty(nameProp.GetValue(attr) as string))
            {
                return nameProp.GetValue(attr) as string;
            }
        }

        return null;
    }

    // ──────────────────────────────────────────────────────────────────────────────
    // Session / transaction management
    // ──────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Starts a new client session and stores it as the active session for this context.
    /// Repositories check <see cref="Session"/> to decide whether to enlist in the session.
    /// </summary>
    public async Task<IClientSessionHandle> StartSessionAsync(CancellationToken cancellationToken = default)
    {
        // Dispose any pre-existing session before starting a new one.
        if (_session is not null)
        {
            _session.Dispose();
            _session = null;
        }

        _session = await _client.StartSessionAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return _session;
    }

    /// <summary>
    /// Executes an operation within a MongoDB transaction.
    /// </summary>
    /// <remarks>
    /// DEPRECATED (BUG-22): Using this method bypasses UnitOfWork session tracking and can
    /// cause CommitAsync / RollbackAsync on UnitOfWork to throw "No transaction in progress"
    /// even though a transaction is active.  Use <see cref="UnitOfWork.UnitOfWork{TContext}"/>
    /// or its <c>ExecuteInTransactionAsync</c> overload instead.
    /// </remarks>
    [Obsolete(
        "Use UnitOfWork.ExecuteInTransactionAsync instead. " +
        "Calling this method bypasses UnitOfWork session tracking. " +
        "This method will be removed in a future version.",
        error: false)]
    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<Task<TResult>> func,
        CancellationToken cancellationToken = default)
    {
        if (_session is null)
            await StartSessionAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            _session!.StartTransaction();
            var result = await func().ConfigureAwait(false);
            await _session.CommitTransactionAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch
        {
            if (_session!.IsInTransaction)
                await _session.AbortTransactionAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Executes a void operation within a MongoDB transaction.
    /// </summary>
    /// <inheritdoc cref="ExecuteInTransactionAsync{TResult}(Func{Task{TResult}},CancellationToken)"/>
    [Obsolete(
        "Use UnitOfWork.ExecuteInTransactionAsync instead. " +
        "Calling this method bypasses UnitOfWork session tracking. " +
        "This method will be removed in a future version.",
        error: false)]
    public async Task ExecuteInTransactionAsync(
        Func<Task> func,
        CancellationToken cancellationToken = default)
    {
        if (_session is null)
            await StartSessionAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            _session!.StartTransaction();
            await func().ConfigureAwait(false);
            await _session.CommitTransactionAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            if (_session!.IsInTransaction)
                await _session.AbortTransactionAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Disposes the active session synchronously and nulls the reference.
    /// Called by UnitOfWork.Dispose to release the session through a single code path.
    /// </summary>
    public void DisposeSession()
    {
        _session?.Dispose();
        _session = null;
    }

    // ──────────────────────────────────────────────────────────────────────────────
    // Lifecycle — BUG-19 FIX: implement IAsyncDisposable
    // ──────────────────────────────────────────────────────────────────────────────

    /// <summary>Asynchronously disposes the session handle.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;

        if (_session is not null)
        {
            // IClientSessionHandle implements IAsyncDisposable in the MongoDB driver.
            if (_session is IAsyncDisposable asyncSession)
                await asyncSession.DisposeAsync().ConfigureAwait(false);
            else
                _session.Dispose();

            _session = null;
        }

        _disposed = true;
        GC.SuppressFinalize(this);
    }

    /// <summary>Synchronously disposes the session handle.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _session?.Dispose();
        _session = null;
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    // ──────────────────────────────────────────────────────────────────────────────
    // Validation
    // ──────────────────────────────────────────────────────────────────────────────

    private static bool ValidateOptions(MongoDbContextOptions mongoOptions) =>
        !string.IsNullOrWhiteSpace(mongoOptions.ConnectionString) &&
        !string.IsNullOrWhiteSpace(mongoOptions.Database);
}
