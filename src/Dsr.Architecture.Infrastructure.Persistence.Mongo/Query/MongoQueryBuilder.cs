using System.Diagnostics.CodeAnalysis;
using MongoDB.Driver;
using System.Linq.Expressions;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Query;

/// <summary>
/// Fluent builder for constructing immutable MongoQuery instances.
/// </summary>
/// <typeparam name="T">The type of the entity being queried.</typeparam>
public sealed class MongoQueryBuilder<T>
{
    private FilterDefinition<T> _filter = Builders<T>.Filter.Empty;
    private readonly List<SortEntry<T>> _sorts = new();
    private int? _skip;
    private int? _limit;
    private ProjectionDefinition<T>? _projection;
    private string? _indexHint;

    /// <summary>
    /// Creates a new MongoQueryBuilder instance.
    /// </summary>
    [SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "Public surface: renaming or reshaping this member is an L3 break (CLAUDE.md §B, §C.3). Existing instance only; new code is still checked.")]
    public static MongoQueryBuilder<T> Create() => new();

    /// <summary>
    /// Adds a filter predicate to the query.
    /// </summary>
    /// <param name="predicate">The filter expression.</param>
    /// <returns>The builder for chaining.</returns>
    public MongoQueryBuilder<T> Where(Expression<Func<T, bool>> predicate)
    {
        _filter = Builders<T>.Filter.And(_filter, Builders<T>.Filter.Where(predicate));
        return this;
    }

    /// <summary>
    /// Adds an OR filter predicate to the query.
    /// </summary>
    /// <param name="predicate">The filter expression.</param>
    /// <returns>The builder for chaining.</returns>
    public MongoQueryBuilder<T> Or(Expression<Func<T, bool>> predicate)
    {
        _filter = Builders<T>.Filter.Or(_filter, Builders<T>.Filter.Where(predicate));
        return this;
    }

    /// <summary>
    /// Adds an ascending sort on the specified expression.
    /// </summary>
    /// <param name="expr">The sort expression.</param>
    /// <returns>The builder for chaining.</returns>
    public MongoQueryBuilder<T> OrderBy(Expression<Func<T, object>> expr)
    {
        _sorts.Add(new SortEntry<T>(expr, SortDirection.Ascending));
        return this;
    }

    /// <summary>
    /// Adds a descending sort on the specified expression.
    /// </summary>
    /// <param name="expr">The sort expression.</param>
    /// <returns>The builder for chaining.</returns>
    public MongoQueryBuilder<T> OrderByDescending(Expression<Func<T, object>> expr)
    {
        _sorts.Add(new SortEntry<T>(expr, SortDirection.Descending));
        return this;
    }

    /// <summary>
    /// Adds a then-by ascending sort on the specified expression.
    /// </summary>
    /// <param name="expr">The sort expression.</param>
    /// <returns>The builder for chaining.</returns>
    public MongoQueryBuilder<T> ThenBy(Expression<Func<T, object>> expr)
    {
        _sorts.Add(new SortEntry<T>(expr, SortDirection.Ascending));
        return this;
    }

    /// <summary>
    /// Adds a then-by descending sort on the specified expression.
    /// </summary>
    /// <param name="expr">The sort expression.</param>
    /// <returns>The builder for chaining.</returns>
    public MongoQueryBuilder<T> ThenByDescending(Expression<Func<T, object>> expr)
    {
        _sorts.Add(new SortEntry<T>(expr, SortDirection.Descending));
        return this;
    }

    /// <summary>
    /// Sets the number of documents to skip.
    /// </summary>
    /// <param name="count">The number of documents to skip.</param>
    /// <returns>The builder for chaining.</returns>
    public MongoQueryBuilder<T> Skip(int count)
    {
        _skip = count;
        return this;
    }

    /// <summary>
    /// Sets the maximum number of documents to return.
    /// </summary>
    /// <param name="count">The maximum number of documents.</param>
    /// <returns>The builder for chaining.</returns>
    public MongoQueryBuilder<T> Limit(int count)
    {
        _limit = count;
        return this;
    }

    /// <summary>
    /// Sets the projection for the query.
    /// </summary>
    /// <typeparam name="TProj">The projected type.</typeparam>
    /// <param name="projection">The projection expression.</param>
    /// <returns>The builder for chaining.</returns>
    public MongoQueryBuilder<T> Project<TProj>(Expression<Func<T, TProj>> projection)
    {
        _projection = (ProjectionDefinition<T>)(object)Builders<T>.Projection.Expression(projection);
        return this;
    }

    /// <summary>
    /// Sets a hint for which index to use for the query.
    /// </summary>
    /// <param name="indexName">The name of the index to use.</param>
    /// <returns>The builder for chaining.</returns>
    public MongoQueryBuilder<T> WithIndexHint(string indexName)
    {
        _indexHint = indexName;
        return this;
    }

    /// <summary>
    /// Builds the immutable MongoQuery instance.
    /// </summary>
    /// <returns>The constructed MongoQuery.</returns>
    public MongoQuery<T> Build()
    {
        return new MongoQuery<T>(
            filter: _filter,
            sorts: _sorts.AsReadOnly(),
            skip: _skip,
            limit: _limit,
            projection: _projection,
            indexHint: _indexHint);
    }
}
