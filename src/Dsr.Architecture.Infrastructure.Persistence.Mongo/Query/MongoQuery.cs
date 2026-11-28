using MongoDB.Driver;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Query;

/// <summary>
/// Represents an immutable MongoDB query definition.
/// All modifications must be done through the MongoQueryBuilder.
/// </summary>
/// <typeparam name="T">The type of the entity being queried.</typeparam>
public sealed class MongoQuery<T>
{
    /// <summary>
    /// Gets the filter definition.
    /// </summary>
    public FilterDefinition<T> Filter { get; }

    /// <summary>
    /// Gets the sort entries.
    /// </summary>
    public IReadOnlyList<SortEntry<T>> Sorts { get; }

    /// <summary>
    /// Gets the number of documents to skip.
    /// </summary>
    public int? Skip { get; }

    /// <summary>
    /// Gets the maximum number of documents to return.
    /// </summary>
    public int? Limit { get; }

    /// <summary>
    /// Gets the projection definition.
    /// </summary>
    public ProjectionDefinition<T>? Projection { get; }

    /// <summary>
    /// Gets the index hint for query optimization.
    /// </summary>
    public string? IndexHint { get; }

    /// <summary>
    /// Initializes a new instance of the MongoQuery class.
    /// </summary>
    public MongoQuery(
        FilterDefinition<T>? filter = null,
        IReadOnlyList<SortEntry<T>>? sorts = null,
        int? skip = null,
        int? limit = null,
        ProjectionDefinition<T>? projection = null,
        string? indexHint = null)
    {
        Filter = filter ?? Builders<T>.Filter.Empty;
        Sorts = sorts ?? Array.Empty<SortEntry<T>>();
        Skip = skip;
        Limit = limit;
        Projection = projection;
        IndexHint = indexHint;
    }

    /// <summary>
    /// Creates a new MongoQuery with the specified filter.
    /// </summary>
    public MongoQuery<T> WithFilter(FilterDefinition<T> filter)
    {
        return new MongoQuery<T>(
            filter: filter,
            sorts: Sorts,
            skip: Skip,
            limit: Limit,
            projection: Projection,
            indexHint: IndexHint);
    }

    /// <summary>
    /// Creates a new MongoQuery with the specified sorts.
    /// </summary>
    public MongoQuery<T> WithSorts(IReadOnlyList<SortEntry<T>> sorts)
    {
        return new MongoQuery<T>(
            filter: Filter,
            sorts: sorts,
            skip: Skip,
            limit: Limit,
            projection: Projection,
            indexHint: IndexHint);
    }

    /// <summary>
    /// Creates a new MongoQuery with the specified skip value.
    /// </summary>
    public MongoQuery<T> WithSkip(int skip)
    {
        return new MongoQuery<T>(
            filter: Filter,
            sorts: Sorts,
            skip: skip,
            limit: Limit,
            projection: Projection,
            indexHint: IndexHint);
    }

    /// <summary>
    /// Creates a new MongoQuery with the specified limit value.
    /// </summary>
    public MongoQuery<T> WithLimit(int limit)
    {
        return new MongoQuery<T>(
            filter: Filter,
            sorts: Sorts,
            skip: Skip,
            limit: limit,
            projection: Projection,
            indexHint: IndexHint);
    }

    /// <summary>
    /// Creates a new MongoQuery with the specified projection.
    /// </summary>
    public MongoQuery<T> WithProjection(ProjectionDefinition<T> projection)
    {
        return new MongoQuery<T>(
            filter: Filter,
            sorts: Sorts,
            skip: Skip,
            limit: Limit,
            projection: projection,
            indexHint: IndexHint);
    }

    /// <summary>
    /// Creates a new MongoQuery with the specified index hint.
    /// </summary>
    public MongoQuery<T> WithIndexHint(string indexHint)
    {
        return new MongoQuery<T>(
            filter: Filter,
            sorts: Sorts,
            skip: Skip,
            limit: Limit,
            projection: Projection,
            indexHint: indexHint);
    }
}
