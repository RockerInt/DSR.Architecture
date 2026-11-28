using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Query.Translators;

/// <summary>
/// Builds MongoDB aggregation pipelines from analytics specifications.
/// Enforces strict stage ordering: $match → $group → $match (having) → $project → $sort → $skip → $limit.
/// <para>
/// BUG-09 FIX: Sort stages that follow a $group stage now use
/// <see cref="SortTranslator.BuildSortStageFromAliases{TId,TAggregate}"/> so that sort field names
/// reference the group output aliases (PascalCase) rather than the source document camelCase fields.
/// </para>
/// <para>
/// BUG-10 FIX: Validates that GroupBy is always accompanied by a Projection; GroupBy without a
/// Projection produces an untyped result shape that callers cannot reasonably consume.
/// </para>
/// <para>
/// BUG-11 FIX: BuildScalarPipeline now throws when no aggregations are defined, preventing it
/// from returning raw documents instead of a scalar value.
/// </para>
/// </summary>
public static class PipelineBuilder
{
    /// <summary>
    /// Builds the complete aggregation pipeline from an analytics specification.
    /// Stage order: $match → $group → $match (having) → $project → $sort → $skip → $limit.
    /// </summary>
    public static List<BsonDocument> BuildAnalyticsPipeline<TId, TAggregate>(
        IMongoCollection<TAggregate> collection,
        IAnalyticsSpecification<TId, TAggregate> specification,
        FilterDefinition<TAggregate> filter)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        // ── VALIDATION ─────────────────────────────────────────────────────────

        // Having requires GroupBy.
        if (specification.HavingExpression is not null && specification.GroupByExpression is null)
            throw new InvalidOperationException(
                "Having requires a GroupBy expression. " +
                "Define GroupBy before using Having on an analytics specification.");

        // Skip/Take require deterministic ordering.
        if ((specification.Skip.HasValue || specification.Take.HasValue)
            && specification.OrderByExpression is null
            && specification.OrderByDescendingExpression is null)
            throw new InvalidOperationException(
                "Skip/Take requires an OrderBy or OrderByDescending expression " +
                "to ensure deterministic pagination results.");

        // BUG-10 FIX: GroupBy without Projection produces an untyped, unusable result shape.
        if (specification.GroupByExpression is not null && specification.Projection is null)
            throw new InvalidOperationException(
                "GroupBy requires a Projection to define the output shape. " +
                "Define a Projection when using GroupBy on an analytics specification.");

        // ── PIPELINE BUILD ──────────────────────────────────────────────────────

        var pipeline = new List<BsonDocument>();

        // 1. $match — initial filter (only when criteria exist; empty $match is wasteful)
        // ISSUE-A1 FIX: FilterDefinition<T> is not BSON-serializable via ToBsonDocument().
        // Must render through the driver's Render() API so the LINQ/expression tree is
        // properly compiled to a BSON query document.
        if (!IsEmptyFilter(filter))
        {
            var rendered = filter.Render(new RenderArgs<TAggregate>(
                collection.DocumentSerializer,
                BsonSerializer.SerializerRegistry));
            pipeline.Add(new BsonDocument("$match", rendered));
        }

        // 2. $group — grouping and aggregations
        var hasGroupStage = specification.GroupByExpression is not null
                            || specification.Aggregations.Count > 0;
        if (hasGroupStage)
            pipeline.Add(GroupByTranslator.BuildGroupStage(specification));

        // 3. $match — HAVING (MUST come after $group)
        if (specification.HavingExpression is not null)
            pipeline.Add(HavingTranslator.BuildHavingStage(specification));

        // 4. $project — projection (only when defined)
        if (specification.Projection is not null)
            pipeline.Add(ProjectionTranslator.BuildProjectStage(specification));

        // 5. $sort
        // BUG-09 FIX: post-$group sorts reference alias names (PascalCase).
        //             pre-$group sorts reference source document field names (camelCase).
        if (specification.OrderByExpression is not null
            || specification.OrderByDescendingExpression is not null)
        {
            var sortStage = hasGroupStage
                ? SortTranslator.BuildSortStageFromAliases(specification)
                : SortTranslator.BuildSortStage(specification);

            pipeline.Add(sortStage);
        }

        // 6. $skip
        if (specification.Skip.HasValue)
            pipeline.Add(new BsonDocument("$skip", specification.Skip.Value));

        // 7. $limit
        if (specification.Take.HasValue)
            pipeline.Add(new BsonDocument("$limit", specification.Take.Value));

        return pipeline;
    }

    /// <summary>
    /// Builds a scalar aggregation pipeline ($match → $group with a single accumulator).
    /// Returns a document with a single field named "Value".
    /// <para>BUG-11 FIX: Throws when no aggregations are defined on the specification.</para>
    /// <para>
    /// ISSUE-A1 FIX: filter is now rendered via Render(RenderArgs) so LINQ/expression
    /// filters are correctly compiled to BSON query documents.
    /// </para>
    /// </summary>
    public static List<BsonDocument> BuildScalarPipeline<T, TId, TAggregate>(
        IAnalyticsSpecification<TId, TAggregate> specification,
        FilterDefinition<TAggregate> filter,
        IBsonSerializer<TAggregate>? documentSerializer = null)
        where T : struct
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        // BUG-11 FIX: explicit validation; callers get a clear error instead of wrong results.
        if (specification.Aggregations.Count == 0)
            throw new InvalidOperationException(
                "BuildScalarPipeline requires at least one Aggregation definition on the specification. " +
                "Add a Sum, Count, Avg, Max, or Min aggregation before calling GetScalarAsync.");

        var pipeline = new List<BsonDocument>();

        // 1. $match
        // ISSUE-A1 FIX: render the filter correctly using the driver's Render() API.
        if (!IsEmptyFilter(filter))
        {
            var serializer = documentSerializer
                ?? BsonSerializer.SerializerRegistry.GetSerializer<TAggregate>();
            var rendered = filter.Render(new RenderArgs<TAggregate>(
                serializer,
                BsonSerializer.SerializerRegistry));
            pipeline.Add(new BsonDocument("$match", rendered));
        }

        // 2. $group — scalar aggregation with _id: null (aggregate the entire result set)
        var aggregation = specification.Aggregations.First();
        pipeline.Add(BuildScalarGroupStage(aggregation));

        return pipeline;
    }

    // ──────────────────────────────────────────────────────────────────────────────
    // Private helpers
    // ──────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Builds a $group stage for a scalar aggregation with _id: null.
    /// The result document contains a single field "Value" with the accumulated result.
    /// </summary>
    private static BsonDocument BuildScalarGroupStage(AggregationDefinition aggregation)
    {
        // Count uses a literal selector (o => 1) — field name is not needed.
        // Compute fieldName only for types that reference a document field.
        BsonDocument accumulator;
        if (aggregation.Type == Dsr.Architecture.Domain.Specifications.Enums.AggregationType.Count)
        {
            accumulator = new BsonDocument("$sum", 1);
        }
        else
        {
            var fieldName = ExpressionHelper.GetFieldName(aggregation.Selector.Body);
            accumulator = aggregation.Type switch
            {
                Dsr.Architecture.Domain.Specifications.Enums.AggregationType.Sum => new BsonDocument("$sum", "$" + fieldName),
                Dsr.Architecture.Domain.Specifications.Enums.AggregationType.Avg => new BsonDocument("$avg", "$" + fieldName),
                Dsr.Architecture.Domain.Specifications.Enums.AggregationType.Max => new BsonDocument("$max", "$" + fieldName),
                Dsr.Architecture.Domain.Specifications.Enums.AggregationType.Min => new BsonDocument("$min", "$" + fieldName),
                _ => throw new NotSupportedException(
                    $"Aggregation type '{aggregation.Type}' is not supported in scalar pipelines.")
            };
        }

        var groupDoc = new BsonDocument("_id", BsonNull.Value)
            .Add("Value", accumulator);

        return new BsonDocument("$group", groupDoc);
    }

    /// <summary>
    /// Determines whether a filter definition represents an empty filter.
    /// Uses reference equality against the well-known Empty singleton from the MongoDB driver.
    /// </summary>
    private static bool IsEmptyFilter<T>(FilterDefinition<T> filter)
    {
        // The MongoDB driver returns a cached static instance for Filter.Empty.
        // Reference equality is safe and intentional here.
        return ReferenceEquals(filter, Builders<T>.Filter.Empty);
    }
}
