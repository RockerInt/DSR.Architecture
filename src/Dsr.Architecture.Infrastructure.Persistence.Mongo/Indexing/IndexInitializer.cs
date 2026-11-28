using Dsr.Architecture.Infrastructure.Persistence.Mongo.Abstractions;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using System.Reflection;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Indexing;

/// <summary>
/// Hosted service that initializes MongoDB indexes on application startup.
/// Scans entity types for <see cref="MongoIndexAttribute"/> and creates the declared indexes.
/// <para>
/// BUG-14 FIX: Collection name resolution now uses the root-namespace
/// <c>BsonCollectionAttributeExtend.GetCollectionName()</c> extension method, which checks for
/// the <c>CollectionName</c> property on any <c>BsonCollectionAttribute</c> variant.  Previously
/// the code cast to <c>Abstractions.BsonCollectionAttribute</c> and read <c>.CollectionName</c>
/// which did not exist on that type; the cast always produced null, so the initializer fell back
/// to the C# type name and created indexes on the wrong collection.
/// </para>
/// <para>
/// BUG-20 FIX: Assembly scanning is restricted to the assembly that defines <typeparamref name="TContext"/>
/// and the application entry-point assembly, preventing indexes being created for entity types
/// defined in unrelated assemblies that happen to be loaded in the same process.
/// </para>
/// </summary>
/// <typeparam name="TContext">The type of the MongoDB context.</typeparam>
public class IndexInitializer<TContext> : IHostedService
    where TContext : MongoDbContext
{
    private readonly TContext _context;
    private readonly ILogger<IndexInitializer<TContext>> _logger;
    // ISSUE-C5 FIX: Materialized as IReadOnlyList<Type> so Count is O(1) and the LINQ
    // chain (reflection + filtering) runs only once — not twice (once per .Count() call
    // and once per iteration in StartAsync).
    private readonly IReadOnlyList<Type> _entityTypes;

    /// <summary>Initializes a new instance of <see cref="IndexInitializer{TContext}"/>.</summary>
    public IndexInitializer(TContext context, ILogger<IndexInitializer<TContext>> logger)
    {
        _context     = context;
        _logger      = logger;
        // BUG-20 FIX: scan only relevant assemblies.
        // ISSUE-C5 FIX: materialize immediately so reflection runs once.
        _entityTypes = FindEntityTypes(typeof(TContext)).ToList();
    }

    /// <summary>Starts the index initialization process.</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Starting MongoDB index initialization for {Count} entity types.", _entityTypes.Count);

        foreach (var entityType in _entityTypes)
            await InitializeIndexesForTypeAsync(entityType, cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("MongoDB index initialization completed.");
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    // ──────────────────────────────────────────────────────────────────────────────
    // Private helpers
    // ──────────────────────────────────────────────────────────────────────────────

    private async Task InitializeIndexesForTypeAsync(Type entityType, CancellationToken cancellationToken)
    {
        var indexes = entityType
            .GetCustomAttributes(typeof(MongoIndexAttribute), inherit: true)
            .Cast<MongoIndexAttribute>()
            .ToList();

        if (!indexes.Any())
        {
            _logger.LogDebug("No indexes defined for entity type {EntityType}.", entityType.Name);
            return;
        }

        // BUG-14 FIX: use GetCollectionName() extension from root namespace which checks the
        // CollectionName property on any BsonCollectionAttribute variant via reflection.
        var collectionName = ResolveCollectionName(entityType) ?? entityType.Name;
        var collection     = _context.Database.GetCollection<BsonDocument>(collectionName);

        foreach (var index in indexes)
            await CreateIndexAsync(collection, entityType, index, cancellationToken).ConfigureAwait(false);
    }

    private async Task CreateIndexAsync(
        IMongoCollection<BsonDocument> collection,
        Type entityType,
        MongoIndexAttribute indexAttribute,
        CancellationToken cancellationToken)
    {
        var indexKeys   = BuildIndexKeys(indexAttribute.Fields);
        var indexOptions = BuildIndexOptions(indexAttribute);
        var indexModel  = new CreateIndexModel<BsonDocument>(indexKeys, indexOptions);

        try
        {
            var indexName = await collection.Indexes.CreateOneAsync(
                indexModel, cancellationToken: cancellationToken).ConfigureAwait(false);

            _logger.LogInformation(
                "Created index {IndexName} on collection {Collection} for entity {EntityType}.",
                indexName, collection.CollectionNamespace.CollectionName, entityType.Name);
        }
        catch (MongoCommandException ex) when (ex.Code == 85) // IndexAlreadyExists
        {
            _logger.LogDebug(
                "Index already exists on collection {Collection} for entity {EntityType}.",
                collection.CollectionNamespace.CollectionName, entityType.Name);
        }
        catch (MongoCommandException ex) when (ex.Code == 86) // IndexKeySpecsConflict
        {
            _logger.LogWarning(
                "Index key specification conflict on collection {Collection} for entity {EntityType}. " +
                "Drop and recreate the index manually if the spec changed.",
                collection.CollectionNamespace.CollectionName, entityType.Name);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Failed to create index on collection {Collection} for entity {EntityType}.",
                collection.CollectionNamespace.CollectionName, entityType.Name);
        }
    }

    private static IndexKeysDefinition<BsonDocument> BuildIndexKeys(string[] fields)
    {
        var builder = Builders<BsonDocument>.IndexKeys;
        var keys    = fields.Select(f => builder.Ascending(f)).ToList();
        return builder.Combine(keys);
    }

    private static CreateIndexOptions BuildIndexOptions(MongoIndexAttribute attribute)
    {
        var options = new CreateIndexOptions
        {
            Unique     = attribute.Unique,
            Sparse     = attribute.Sparse,
            Background = attribute.Background,
        };

        if (!string.IsNullOrEmpty(attribute.Name))
            options.Name = attribute.Name;

        if (attribute.ExpireAfterSeconds > -1)
            options.ExpireAfter = TimeSpan.FromSeconds(attribute.ExpireAfterSeconds);

        return options;
    }

    /// <summary>
    /// Resolves the MongoDB collection name from any BsonCollectionAttribute variant.
    /// BUG-14 FIX: uses reflection to check both the root-namespace CollectionName property
    /// and the Abstractions-namespace Name property, in that order.
    /// </summary>
    private static string? ResolveCollectionName(Type type)
    {
        foreach (var attr in type.GetCustomAttributes(inherit: true))
        {
            if (!attr.GetType().Name.Equals("BsonCollectionAttribute", StringComparison.Ordinal))
                continue;

            // Prefer CollectionName (root variant and Abstractions fixed variant).
            var collectionNameProp = attr.GetType().GetProperty("CollectionName");
            if (collectionNameProp is not null)
            {
                var value = collectionNameProp.GetValue(attr) as string;
                if (!string.IsNullOrEmpty(value))
                    return value;
            }

            // Fallback to Name (legacy Abstractions variant).
            var nameProp = attr.GetType().GetProperty("Name");
            if (nameProp is not null)
            {
                var value = nameProp.GetValue(attr) as string;
                if (!string.IsNullOrEmpty(value))
                    return value;
            }
        }

        return null;
    }

    /// <summary>
    /// Finds all entity types that declare at least one <see cref="MongoIndexAttribute"/>.
    /// <para>
    /// BUG-20 FIX: scanning is restricted to the assembly containing <paramref name="contextType"/>
    /// and the application entry-point assembly.  Scanning all loaded assemblies previously
    /// caused indexes to be created for types in unrelated assemblies.
    /// </para>
    /// </summary>
    private static IEnumerable<Type> FindEntityTypes(Type contextType)
    {
        var targetAssemblies = new HashSet<Assembly>(new AssemblyEqualityComparer());

        // Always scan the assembly that defines TContext.
        targetAssemblies.Add(contextType.Assembly);

        // Also scan the application entry point (the executable project).
        var entryAssembly = Assembly.GetEntryAssembly();
        if (entryAssembly is not null)
            targetAssemblies.Add(entryAssembly);

        return targetAssemblies
            .SelectMany(a =>
            {
                try { return a.GetTypes(); }
                catch (ReflectionTypeLoadException rtle) { return rtle.Types.OfType<Type>(); }
            })
            .Where(t => t is not null
                && !t.IsAbstract
                && t.GetCustomAttributes<MongoIndexAttribute>(inherit: true).Any());
    }

    // ──────────────────────────────────────────────────────────────────────────────
    // Assembly equality comparer for the HashSet
    // ──────────────────────────────────────────────────────────────────────────────

    private sealed class AssemblyEqualityComparer : IEqualityComparer<Assembly>
    {
        public bool Equals(Assembly? x, Assembly? y) =>
            string.Equals(x?.FullName, y?.FullName, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(Assembly obj) =>
            obj.FullName?.GetHashCode(StringComparison.OrdinalIgnoreCase) ?? 0;
    }
}
