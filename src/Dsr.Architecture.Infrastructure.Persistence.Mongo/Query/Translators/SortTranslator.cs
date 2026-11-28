using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Query.Translators;

/// <summary>
/// Translates sort expressions to MongoDB sort definitions or $sort pipeline stages.
/// <para>
/// BUG-09 FIX: Added <see cref="BuildSortStageFromAliases{TId,TAggregate}"/> for sort stages
/// that follow a $group stage.  After $group, the document fields are the user-defined aliases
/// (PascalCase), NOT the source camelCase BSON fields.  Using the regular
/// <see cref="BuildSortStage{TId,TAggregate}"/> post-$group silently sorts on non-existent
/// fields, producing unordered results.
/// </para>
/// <para>
/// BUG-21 FIX: Both BsonDocument-returning overloads now throw
/// <see cref="InvalidOperationException"/> when no sort expressions are provided, preventing
/// the emission of an invalid empty <c>{ $sort: {} }</c> stage that MongoDB rejects.
/// </para>
/// </summary>
public static class SortTranslator
{
    /// <summary>
    /// Builds a SortDefinition from a specification for use with IFindFluent.Sort().
    /// Field names are converted to camelCase to match MongoDB's BSON field names.
    /// </summary>
    public static SortDefinition<TAggregate> BuildSort<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var builder      = Builders<TAggregate>.Sort;
        var definitions  = new List<SortDefinition<TAggregate>>();

        if (specification.OrderByExpression is not null)
        {
            var fieldName = ExpressionHelper.GetFieldName(specification.OrderByExpression.Body);
            definitions.Add(builder.Ascending(fieldName));
        }

        if (specification.OrderByDescendingExpression is not null)
        {
            var fieldName = ExpressionHelper.GetFieldName(specification.OrderByDescendingExpression.Body);
            definitions.Add(builder.Descending(fieldName));
        }

        // Default deterministic ordering when no explicit sort is requested.
        if (definitions.Count == 0)
            return builder.Ascending("_id");

        return builder.Combine(definitions);
    }

    /// <summary>
    /// Builds a $sort pipeline stage for use in aggregation pipelines BEFORE a $group stage.
    /// Field names are converted to camelCase to match source document BSON field names.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when no sort expression is defined on the specification.
    /// BUG-21 FIX: prevents emission of invalid empty <c>{ $sort: {} }</c>.
    /// </exception>
    public static BsonDocument BuildSortStage<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var sortDoc = new BsonDocument();

        if (specification.OrderByExpression is not null)
        {
            var fieldName = ExpressionHelper.GetFieldName(specification.OrderByExpression.Body);
            sortDoc.Add(fieldName, 1);
        }

        if (specification.OrderByDescendingExpression is not null)
        {
            var fieldName = ExpressionHelper.GetFieldName(specification.OrderByDescendingExpression.Body);
            sortDoc.Add(fieldName, -1);
        }

        // BUG-21 FIX: never emit an empty $sort stage.
        if (sortDoc.ElementCount == 0)
            throw new InvalidOperationException(
                "SortTranslator.BuildSortStage requires at least one ordering expression. " +
                "Set OrderByExpression or OrderByDescendingExpression on the specification.");

        return new BsonDocument("$sort", sortDoc);
    }

    /// <summary>
    /// Builds a $sort pipeline stage for use AFTER a $group stage in an aggregation pipeline.
    /// <para>
    /// BUG-09 FIX: After $group, the output document fields are the user-defined aliases
    /// (typically PascalCase), not the original camelCase source field names.  This method
    /// uses the raw C# member name from the expression (without camelCase conversion) so the
    /// sort correctly references the group-output alias.
    /// </para>
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// Thrown when the sort expression is not a MemberExpression.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when no sort expression is defined on the specification.
    /// </exception>
    public static BsonDocument BuildSortStageFromAliases<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var sortDoc = new BsonDocument();

        if (specification.OrderByExpression is not null)
        {
            var member = ExpressionHelper.UnwrapMemberExpression(specification.OrderByExpression.Body)
                ?? throw new NotSupportedException(
                    $"Post-group sort expression type " +
                    $"'{specification.OrderByExpression.Body.GetType().Name}' is not supported. " +
                    "Use a member expression that references a $group output alias.");
            // BUG-09 FIX: keep PascalCase — these are group output alias names, not BSON fields.
            sortDoc.Add(member.Member.Name, 1);
        }

        if (specification.OrderByDescendingExpression is not null)
        {
            var member = ExpressionHelper.UnwrapMemberExpression(specification.OrderByDescendingExpression.Body)
                ?? throw new NotSupportedException(
                    $"Post-group sort expression type " +
                    $"'{specification.OrderByDescendingExpression.Body.GetType().Name}' is not supported. " +
                    "Use a member expression that references a $group output alias.");
            sortDoc.Add(member.Member.Name, -1);
        }

        if (sortDoc.ElementCount == 0)
            throw new InvalidOperationException(
                "SortTranslator.BuildSortStageFromAliases requires at least one ordering expression.");

        return new BsonDocument("$sort", sortDoc);
    }
}
