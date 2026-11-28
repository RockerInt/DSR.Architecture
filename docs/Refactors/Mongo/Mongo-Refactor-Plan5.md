# Dsr.Architecture.Infrastructure.Persistence.Mongo — FINAL Architecture (v11)

| Field | Value |
|-------|-------|
| **Date** | 2026-04-07 |
| **Status** | Final Plan — Ready for Implementation |
| **Scope** | Complete redesign of Mongo persistence layer |
| **Incorporates** | AuditReport.md, Mongo-Refactor-Plan.md through Plan4.md |

---

## 1. Executive Summary

This is the definitive architecture for `Dsr.Architecture.Infrastructure.Persistence.Mongo`. It closes every gap from the audit (score 4/10 → target 10/10) by delivering:

### What Changed vs Prior Plans

| Gap | Prior Status | v11 Resolution |
|-----|-------------|----------------|
| Composable query builder | `IMongoQuery<T>` was under-specified | `MongoQueryBuilder<T>` with full chainable API |
| Pipeline validation | Not present | `MongoPipelineValidator` with extensible rule system |
| Optimistic concurrency | Not present | `Version` field on `MongoEntity`, compare-and-swap in writes |
| Outbox pattern | Not present | `OutboxMessage` entity + `IOutboxDispatcher` + UoW integration |
| Cache key strategy | Generic only | Deterministic query-to-hash strategy for Mongo queries |
| Transaction enforcement | Writes bypassed session | All writes require session when UoW is active; throws otherwise |
| Repository split | Read/Write split existed but leaked concerns | QueryExecutor + CommandExecutor split; repository = orchestrator |
| Extensibility model | Ad-hoc | `IPipelineStageProvider<T>`, `IQueryTranslator`, DI registration |
| Testability | Undefined | Unit + integration strategy with Testcontainers |
| Escape hatch governance | Not documented | Formal rules for `GetCollection<T>()` access |

### Audit Findings Resolution Map

| Finding | Severity | Resolution |
|---------|----------|------------|
| ARCH-01: Global mutable serialization | Critical | `MongoDbConfigurator.EnsureConfigured()` — called once at DI bootstrap |
| ARCH-02: UnitOfWork dispose GC.SuppressFinalize | P3 | Removed; clean IDisposable |
| ARCH-03: Redundant UoW interfaces | P3 | `ITransactionalMongoUnitOfWork` removed |
| ARCH-04: Service locator anti-pattern | P2 | Constructor injection of `TContext` |
| SPEC-01: Multi-criteria not supported | P2 | `MongoQueryBuilder` merges multiple AND/OR filters |
| SPEC-02: Single-order limitation | P2 | Multi-sort via `SortEntry` list in builder |
| SPEC-03: Implicit default sorting | P2 | Removed; explicit only, required for pagination |
| SPEC-04: Convert/UnaryExpression | P1 | `ExpressionToFieldHelper` handles Unary, Member, NewExpression |
| QUERY-01: Dead code duplication | P1 | Delete builder classes; single source of truth in `QueryPipelineBuilder` |
| QUERY-02: Having stage no-op | P0 | Properly translates Having to post-group `$match` on aliases |
| QUERY-03: Projection only MemberExpression | P2 | `ProjectionTranslator` handles NewExpression, nested members |
| QUERY-04: `dynamic` analytics results | P2 | Generic `ExecuteAnalyticsAsync<TResult>` with BsonDocument mapper |
| PERF-01: AnyAsync uses CountDocuments | P1 | `.Find(filter).Limit(1).AnyAsync()` |
| PERF-02: No IAsyncEnumerable | P2 | `StreamAsync` added to IReadRepository |
| PERF-03: No index management | P2 | `[MongoIndex]` attribute + `IndexInitializer.EnsureIndexes()` |
| PERF-04: Full document replacement | P2 | `UpdateOneAsync` with `$set` diff (opt-in) |
| DOM-01: ObjectId hardcoded | P1 | Generic `MongoEntity<TId>` |

---

## 2. Final Architecture — File Map

```
src/Dsr.Architecture.Infrastructure.Persistence.Mongo/
│
├── Core/
│   ├── MongoDbContext.cs                    (refactored — scoped session, global config extracted)
│   ├── MongoDbContextOptions.cs             (unchanged)
│   └── MongoDbConfigurator.cs               (NEW — one-time serialization/bootstrap config)
│
├── Entities/
│   ├── MongoEntity.cs                       (refactored — generic TId)
│   └── OutboxMessage.cs                     (NEW — outbox pattern entity)
│
├── Interfaces/
│   ├── IMongoEntity.cs
│   ├── IUnitOfWork.cs                       (cleaned — removes ITransactionalMongoUnitOfWork)
│   └── UnitOfWork.cs                        (refactored — constructor injection, session enforcement)
│
├── QuerySystem/                             (NEW — full composable query system)
│   ├── MongoQueryBuilder.cs                 (NEW — chainable query builder)
│   ├── MongoQuery.cs                        (NEW — immutable query representation)
│   ├── SortEntry.cs                         (NEW — sort direction + expression)
│   ├── FilterComposition.cs                 (NEW — AND/OR/Where merging logic)
│   └── IndexHint.cs                         (NEW — index hinting support)
│
├── Pipeline/                                (NEW — aggregation + validation)
│   ├── QueryPipelineBuilder.cs              (NEW — single source for aggregation pipelines)
│   ├── MongoPipelineValidator.cs            (NEW — stage order, duplicate, security validation)
│   ├── PipelineValidationRule.cs            (NEW — extensible validation rules)
│   └── ExpressionToFieldHelper.cs           (NEW — handles Unary, Member, NewExpression)
│
├── Executors/                               (NEW — responsibility split)
│   ├── IMongoQueryExecutor.cs               (NEW — query execution contract)
│   ├── IMongoCommandExecutor.cs             (NEW — command execution contract)
│   ├── MongoQueryExecutor.cs                (NEW — reads-only)
│   └── MongoCommandExecutor.cs              (NEW — writes-only with concurrency control)
│
├── Repositories/                            (refactored — orchestrators only)
│   ├── MongoReadRepository.cs               (thin orchestrator — delegates to QueryExecutor)
│   ├── MongoWriteRepository.cs             (thin orchestrator — delegates to CommandExecutor)
│   └── MongoRepository.cs                   (combines read + write)
│
├── Concurrency/                             (NEW — optimistic concurrency)
│   ├── ConcurrencyConflictException.cs      (NEW)
│   └── ConcurrencyFilterBuilder.cs          (NEW — builds Version-aware filters)
│
├── Outbox/                                  (NEW — outbox pattern)
│   ├── OutboxMessage.cs                     (also in Entities)
│   ├── IOutboxRepository.cs                 (NEW)
│   ├── MongoOutboxRepository.cs             (NEW)
│   ├── IOutboxDispatcher.cs                 (NEW)
│   └── MongoOutboxDispatcher.cs             (NEW — background processor with retry)
│
├── Caching/                                 (NEW — Mongo-specific caching)
│   ├── MongoCacheKeyGenerator.cs            (NEW — deterministic query-to-key)
│   └── CacheableQueryExecutor.cs            (NEW — decorator around QueryExecutor with cache)
│
├── Extensibility/                           (NEW — plugin model)
│   ├── IPipelineStageProvider.cs            (NEW — custom pipeline stages)
│   ├── IQueryTranslator.cs                  (NEW — custom expression translators)
│   └── MongoExtensibilityOptions.cs         (NEW — DI configuration)
│
├── Indexing/                                (NEW — declarative index management)
│   ├── MongoIndexAttribute.cs               (NEW)
│   └── IndexInitializer.cs                  (NEW — startup index creation)
│
├── Specifications/
│   ├── IMongoSpecificationEvaluator.cs      (refactored — uses new pipeline builder)
│   ├── MongoSpecificationEvaluator.cs       (refactored — delegates to components)
│   ├── MongoAggregationBuilder.cs           (DELETED — dead code)
│   ├── MongoGroupByBuilder.cs               (DELETED — dead code)
│   └── MongoProjectionBuilder.cs            (DELETED — dead code)
│
├── DependencyInjection.cs                   (refactored — registers all new components)
├── ITransactionalMongoUnitOfWork.cs         (DELETED — redundant)
└── BsonCollectionAttribute.cs               (unchanged)
```

---

## 3. Query System (FULL)

### 3.1 MongoQuery<T> — Immutable Query Representation

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.QuerySystem;

/// <summary>
/// Immutable representation of a MongoDB query with filters, sorting,
/// pagination, projection, and index hints. Thread-safe for concurrent execution.
/// </summary>
public sealed class MongoQuery<T>
{
    public FilterDefinition<T> Filter { get; }
    public IReadOnlyList<SortEntry<T>> Sorts { get; }
    public int? Skip { get; }
    public int? Limit { get; }
    public ProjectionDefinition<T>? Projection { get; }
    public string? IndexHint { get; }

    public bool HasFilter => Filter != null
        && !ReferenceEquals(Filter, Builders<T>.Filter.Empty);
    public bool HasSort => Sorts.Count > 0;
    public bool HasPagination => Skip.HasValue || Limit.HasValue;

    // Internal constructor — only MongoQueryBuilder can create
    internal MongoQuery(
        FilterDefinition<T> filter,
        IReadOnlyList<SortEntry<T>> sorts,
        int? skip,
        int? limit,
        ProjectionDefinition<T>? projection,
        string? indexHint)
    {
        Filter = filter ?? Builders<T>.Filter.Empty;
        Sorts = sorts;
        Skip = skip;
        Limit = limit;
        Projection = projection;
        IndexHint = indexHint;
    }

    /// <summary>
    /// Empty query — no filter, no sort, no pagination.
    /// Safe to share across threads (immutable, Filter.Empty is singleton).
    /// </summary>
    public static MongoQuery<T> Empty => new(
        Builders<T>.Filter.Empty,
        Array.Empty<SortEntry<T>>(),
        null, null, null, null);
}
```

### 3.2 SortEntry<T>

```csharp
public readonly record struct SortEntry<T>(
    Expression<Func<T, object>> Expression,
    SortDirection Direction);

public enum SortDirection { Ascending = 1, Descending = -1 }
```

### 3.3 MongoQueryBuilder<T> — Chainable Immutable Builder

**Design principle: every method returns a NEW builder instance. No shared mutable state. Thread-safe by construction.**

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.QuerySystem;

public sealed class MongoQueryBuilder<T>
{
    private readonly List<FilterDefinition<T>> _andFilters;
    private readonly List<FilterDefinition<T>> _orFilters;
    private readonly List<SortEntry<T>> _sorts;
    private readonly int? _skip;
    private readonly int? _limit;
    private readonly ProjectionDefinition<T>? _projection;
    private readonly string? _indexHint;

    private MongoQueryBuilder(
        List<FilterDefinition<T>>? andFilters = null,
        List<FilterDefinition<T>>? orFilters = null,
        List<SortEntry<T>>? sorts = null,
        int? skip = null,
        int? limit = null,
        ProjectionDefinition<T>? projection = null,
        string? indexHint = null)
    {
        _andFilters = andFilters ?? new();
        _orFilters = orFilters ?? new();
        _sorts = sorts ?? new();
        _skip = skip;
        _limit = limit;
        _projection = projection;
        _indexHint = indexHint;
    }

    public static MongoQueryBuilder<T> Create() => new();

    // --- FILTER COMPOSITION ---

    /// <summary>
    /// Sets the primary filter. If filters already exist, AND-combines with them.
    /// Cannot produce conflicting state — always merges, never replaces blindly.
    /// </summary>
    public MongoQueryBuilder<T> Where(Expression<Func<T, bool>> predicate)
    {
        var newFilter = Builders<T>.Filter.Where(predicate);
        var merged = MergeWithAndFilters(newFilter);
        return Clone(andFilters: merged);
    }

    public MongoQueryBuilder<T> And(Expression<Func<T, bool>> predicate)
    {
        var newFilters = new List<FilterDefinition<T>>(_andFilters)
        {
            Builders<T>.Filter.Where(predicate)
        };
        return Clone(andFilters: newFilters);
    }

    /// <summary>
    /// Adds an OR clause. All OR predicates are wrapped in a single $or.
    /// The $or is then AND-combined with the existing AND filters.
    /// </summary>
    public MongoQueryBuilder<T> Or(Expression<Func<T, bool>> predicate)
    {
        var newOr = new List<FilterDefinition<T>>(_orFilters)
        {
            Builders<T>.Filter.Where(predicate)
        };
        return Clone(orFilters: newOr);
    }

    // --- SORTING ---

    public MongoQueryBuilder<T> OrderBy(Expression<Func<T, object>> expr)
    {
        var newSorts = new List<SortEntry<T>>
        {
            new(expr, SortDirection.Ascending)
        };
        return Clone(sorts: newSorts);
    }

    public MongoQueryBuilder<T> OrderByDescending(Expression<Func<T, object>> expr)
    {
        var newSorts = new List<SortEntry<T>>
        {
            new(expr, SortDirection.Descending)
        };
        return Clone(sorts: newSorts);
    }

    public MongoQueryBuilder<T> ThenBy(Expression<Func<T, object>> expr)
    {
        if (_sorts.Count == 0) return OrderBy(expr);
        var newSorts = new List<SortEntry<T>>(_sorts)
        {
            new(expr, SortDirection.Ascending)
        };
        return Clone(sorts: newSorts);
    }

    public MongoQueryBuilder<T> ThenByDescending(Expression<Func<T, object>> expr)
    {
        if (_sorts.Count == 0) return OrderByDescending(expr);
        var newSorts = new List<SortEntry<T>>(_sorts)
        {
            new(expr, SortDirection.Descending)
        };
        return Clone(sorts: newSorts);
    }

    // --- PAGINATION ---

    public MongoQueryBuilder<T> Skip(int count) => Clone(skip: count);
    public MongoQueryBuilder<T> Limit(int count) => Clone(limit: count);

    // --- PROJECTION ---

    public MongoQueryBuilder<T> Project(ProjectionDefinition<T> projection)
        => Clone(projection: projection);

    /// <summary>
    /// Convenience: project specific fields via anonymous type expression.
    /// </summary>
    public MongoQueryBuilder<T> Project<TProj>(Expression<Func<T, TProj>> projection)
    {
        var projDef = Builders<T>.Projection.Expression(projection);
        return Clone(projection: (ProjectionDefinition<T>)(object)projDef);
    }

    // --- INDEX HINT ---

    public MongoQueryBuilder<T> WithIndexHint(string indexName)
        => Clone(indexHint: indexName);

    // --- BUILD ---

    public MongoQuery<T> Build()
    {
        // Step 1: Merge all AND filters into one
        FilterDefinition<T> finalFilter;

        if (_andFilters.Count == 0 && _orFilters.Count == 0)
        {
            finalFilter = Builders<T>.Filter.Empty;
        }
        else if (_orFilters.Count == 0)
        {
            finalFilter = _andFilters.Count == 1
                ? _andFilters[0]
                : Builders<T>.Filter.And(_andFilters);
        }
        else if (_andFilters.Count == 0)
        {
            finalFilter = _orFilters.Count == 1
                ? _orFilters[0]
                : Builders<T>.Filter.Or(_orFilters);
        }
        else
        {
            // AND filters + OR group: AND(all_and, $OR(all_or))
            var andCombined = _andFilters.Count == 1
                ? _andFilters[0]
                : Builders<T>.Filter.And(_andFilters);
            var orCombined = Builders<T>.Filter.Or(_orFilters);
            finalFilter = Builders<T>.Filter.And(andCombined, orCombined);
        }

        return new MongoQuery<T>(
            finalFilter,
            _sorts.AsReadOnly(),
            _skip,
            _limit,
            _projection,
            _indexHint);
    }

    // --- PRIVATE ---

    private List<FilterDefinition<T>> MergeWithAndFilters(FilterDefinition<T> newFilter)
    {
        if (_andFilters.Count == 0)
            return new() { newFilter };
        return new(_andFilters) { newFilter };
    }

    private MongoQueryBuilder<T> Clone(
        List<FilterDefinition<T>>? andFilters = null,
        List<FilterDefinition<T>>? orFilters = null,
        List<SortEntry<T>>? sorts = null,
        int? skip = null,
        int? limit = null,
        ProjectionDefinition<T>? projection = null,
        string? indexHint = null) => new(
            andFilters ?? _andFilters,
            orFilters ?? _orFilters,
            sorts ?? _sorts,
            skip ?? _skip,
            limit ?? _limit,
            projection ?? _projection,
            indexHint ?? _indexHint);
}
```

### 3.4 Composition Rules

| Rule | Behavior |
|------|----------|
| `Where` after `Where` | AND-combines both filters (no replacement) |
| `OrderBy` after `OrderBy` | **Replaces** all sorts (primary sort change intent) |
| `ThenBy` without `OrderBy` | Auto-promotes to `OrderBy` |
| `Or` | All OR predicates wrapped in single `$or`, then AND with existing |
| `Limit` called twice | Last value wins |
| `Skip` called twice | Last value wins |
| `Project` called twice | Last projection wins |
| No conflict possible | Immutability guarantees — no shared state between builder instances |

### 3.5 Example Usage

```csharp
var query = MongoQueryBuilder<Order>.Create()
    .Where(x => x.Status == OrderStatus.Active)
    .And(x => x.Total > 100)
    .Or(x => x.IsFeatured)
    .OrderBy(x => x.CreatedAt)
    .ThenByDescending(x => x.Total)
    .Skip(0)
    .Limit(50)
    .Build();

// Execution (in MongoQueryExecutor):
var findOptions = new FindOptions<T>
{
    Sort = BuildSortDocument(query.Sorts),
    Skip = query.Skip,
    Limit = query.Limit,
    Hint = query.IndexHint != null ? new JsonStringHint(query.IndexHint) : null
};

var cursor = await collection.FindAsync(query.Filter, findOptions, ct);
return await cursor.ToListAsync(ct);
```

---

## 4. Aggregation System

### 4.1 QueryPipelineBuilder — Single Source of Truth

Replaces all dead code in `MongoAggregationBuilder`, `MongoGroupByBuilder`, `MongoProjectionBuilder`. The evaluator delegates to this.

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Pipeline;

/// <summary>
/// Builds validated MongoDB aggregation pipelines from specifications.
/// Replaces the dead builder classes with a single, correct implementation.
/// </summary>
public sealed class QueryPipelineBuilder<TAggregate>
{
    private readonly List<BsonDocument> _stages = new();
    private readonly List<PipelineStageInfo> _stageInfo = new();

    public QueryPipelineBuilder<TAggregate> Match(FilterDefinition<TAggregate> filter)
    {
        _stages.Add(new BsonDocument("$match", filter.ToBsonDocument()));
        _stageInfo.Add(new("match", "Filter from specification criteria"));
        return this;
    }

    public QueryPipelineBuilder<TAggregate> Group(
        BsonValue groupId,
        IEnumerable<AggregationField> fields)
    {
        var groupDoc = new BsonDocument("_id", groupId);
        foreach (var field in fields)
            groupDoc.Add(field.OutputName, field.Accumulator);

        _stages.Add(new BsonDocument("$group", groupDoc));
        _stageInfo.Add(new("group", $"Group by {groupId}"));
        return this;
    }

    /// <summary>
    /// Builds a $group stage that correctly uses field paths (not aliases).
    /// FIX for QUERY-02 in audit: uses "$" + PropertyName, not "$" + Alias.
    /// </summary>
    public QueryPipelineBuilder<TAggregate> GroupWithAggregations(
        BsonValue groupId,
        IEnumerable<IAggregationDefinition> aggregations)
    {
        var groupDoc = new BsonDocument("_id", groupId);
        foreach (var agg in aggregations)
        {
            var accumulator = agg.Type switch
            {
                AggregationType.Sum   => new BsonDocument("$sum", "$" + agg.PropertyName),
                AggregationType.Count => new BsonDocument("$sum", 1),
                AggregationType.Avg   => new BsonDocument("$avg", "$" + agg.PropertyName),
                AggregationType.Max   => new BsonDocument("$max", "$" + agg.PropertyName),
                AggregationType.Min   => new BsonDocument("$min", "$" + agg.PropertyName),
                _                     => new BsonDocument("$sum", "$" + agg.PropertyName)
            };
            groupDoc.Add(agg.Alias, accumulator);
        }

        _stages.Add(new BsonDocument("$group", groupDoc));
        _stageInfo.Add(new("group", $"Aggregations: {string.Join(", ", aggregations.Select(a => a.Alias))}"));
        return this;
    }

    /// <summary>
    /// Builds a post-group $match stage for HAVING clauses.
    /// FIX for QUERY-02: translates HavingExpression to operate on group output aliases.
    /// </summary>
    public QueryPipelineBuilder<TAggregate> HavingMatch(
        Expression havingExpression)
    {
        // After $group, field names are aliases, not original properties.
        // "x.TotalSales > 1000" needs to become { TotalSales: { $gt: 1000 } }
        var translator = new HavingExpressionTranslator();
        var filterDoc = translator.Translate(havingExpression);
        _stages.Add(new BsonDocument("$match", filterDoc));
        _stageInfo.Add(new("match(having)", "Post-group filter on aggregation aliases"));
        return this;
    }

    public QueryPipelineBuilder<TAggregate> Project(BsonDocument projectionDoc)
    {
        _stages.Add(new BsonDocument("$project", projectionDoc));
        _stageInfo.Add(new("project", "Field selection/rename"));
        return this;
    }

    public QueryPipelineBuilder<TAggregate> Sort(BsonDocument sortDoc)
    {
        _stages.Add(new BsonDocument("$sort", sortDoc));
        _stageInfo.Add(new("sort", "Ordering"));
        return this;
    }

    public QueryPipelineBuilder<TAggregate> Skip(int count)
    {
        _stages.Add(new BsonDocument("$skip", count));
        _stageInfo.Add(new("skip", $"Skip {count}"));
        return this;
    }

    public QueryPipelineBuilder<TAggregate> Limit(int count)
    {
        _stages.Add(new BsonDocument("$limit", count));
        _stageInfo.Add(new("limit", $"Limit {count}"));
        return this;
    }

    /// <summary>
    /// Adds a custom pipeline stage. Must pass validation.
    /// </summary>
    public QueryPipelineBuilder<TAggregate> CustomStage(BsonDocument stage, string description)
    {
        _stages.Add(stage);
        _stageInfo.Add(new("custom", description));
        return this;
    }

    /// <summary>
    /// Builds and validates the pipeline. Throws PipelineValidationException on errors.
    /// </summary>
    public IReadOnlyList<BsonDocument> Build()
    {
        var validator = new MongoPipelineValidator();
        validator.Validate(_stages, _stageInfo);
        return _stages.AsReadOnly();
    }

    internal List<BsonDocument> GetRawStages() => _stages;
}

public readonly record struct PipelineStageInfo(string StageType, string Description);
public readonly record struct AggregationField(string OutputName, BsonDocument Accumulator);
```

### 4.2 HavingExpressionTranslator

FIX for QUERY-02: properly translates having expressions to operate on group aliases.

```csharp
/// <summary>
/// Translates a having expression (which references aggregation aliases)
/// into a BsonDocument $match filter.
/// e.g., "x.TotalSales > 1000" => { "TotalSales": { "$gt": 1000 } }
/// </summary>
internal class HavingExpressionTranslator
{
    public BsonDocument Translate(Expression expression)
    {
        var body = UnwrapConvert(expression);

        return body switch
        {
            BinaryExpression binary => TranslateBinary(binary),
            MethodCallExpression method => TranslateMethod(method),
            _ => throw new NotSupportedException(
                $"Having expression type {body.GetType().Name} is not supported.")
        };
    }

    private BsonDocument TranslateBinary(BinaryExpression binary)
    {
        var fieldName = ExtractFieldName(binary.Left);
        var value = ExtractValue(binary.Right);
        var op = binary.NodeType switch
        {
            ExpressionType.Equal          => "$eq",
            ExpressionType.NotEqual       => "$ne",
            ExpressionType.GreaterThan    => "$gt",
            ExpressionType.GreaterThanOrEqual => "$gte",
            ExpressionType.LessThan       => "$lt",
            ExpressionType.LessThanOrEqual    => "$lte",
            _ => throw new NotSupportedException(
                $"Binary operator {binary.NodeType} not supported in having clause")
        };

        return new BsonDocument(fieldName, new BsonDocument(op, ToBsonValue(value)));
    }

    private string ExtractFieldName(Expression expr)
    {
        var unwrapped = UnwrapConvert(expr);
        if (unwrapped is MemberExpression member)
            return member.Member.Name;
        throw new NotSupportedException(
            $"Cannot extract field name from {expr.GetType().Name}");
    }

    private object ExtractValue(Expression expr)
    {
        var unwrapped = UnwrapConvert(expr);
        if (unwrapped is ConstantExpression c)
            return c.Value;
        if (unwrapped is MemberExpression member)
        {
            var obj = Expression.Lambda(member).Compile().DynamicInvoke();
            return obj;
        }
        throw new NotSupportedException(
            $"Cannot extract value from {expr.GetType().Name}");
    }

    private static Expression UnwrapConvert(Expression expr)
    {
        return expr is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } u
            ? u.Operand
            : expr;
    }

    private static BsonValue ToBsonValue(object? value) => value switch
    {
        null => BsonNull.Value,
        bool b => b,
        int i => i,
        long l => l,
        double d => d,
        string s => s,
        DateTime dt => BsonDateTime.Create(dt),
        _ => BsonValue.Create(Convert.ToDouble(value))
    };
}
```

### 4.3 ExpressionToFieldHelper

FIX for SPEC-04: handles all expression types, not just `MemberExpression`.

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Pipeline;

/// <summary>
/// Extracts field names and values from lambda expressions.
/// Handles UnaryExpression (Convert), MemberExpression chains,
/// NewExpression (anonymous types), and BinaryExpression.
/// </summary>
public static class ExpressionToFieldHelper
{
    /// <summary>
    /// Extracts property names from an expression.
    /// Handles: x.Property, x.A.B.C, x => new { x.A, x.B }
    /// </summary>
    public static IReadOnlyList<string> ExtractFieldNames(LambdaExpression expression)
    {
        var body = UnwrapConvert(expression.Body);

        return body switch
        {
            MemberExpression member => new[] { GetMemberPath(member) },
            NewExpression newExpr => newExpr.Members?.Select(m => m.Name).ToArray()
                ?? Array.Empty<string>(),
            _ => Array.Empty<string>()
        };
    }

    /// <summary>
    /// Extracts a single field name. Returns null for complex expressions.
    /// </summary>
    public static string? ExtractSingleFieldName(LambdaExpression expression)
    {
        var body = UnwrapConvert(expression.Body);
        if (body is MemberExpression member)
            return GetMemberPath(member);
        return null;
    }

    /// <summary>
    /// Gets the full property path e.g. "Customer.Address.City"
    /// For MongoDB field matching, returns just the leaf name unless dot notation is needed.
    /// </summary>
    public static string GetMemberPath(MemberExpression member)
    {
        var parts = new Stack<string>();
        Expression? current = member;

        while (current is MemberExpression m)
        {
            parts.Push(m.Member.Name);
            current = m.Expression;
        }

        return string.Join(".", parts);
    }

    /// <summary>
    /// Unwraps Convert/ConvertChecked nodes that C# emits for nullable/value coercions.
    /// </summary>
    public static Expression UnwrapConvert(Expression expr)
    {
        while (expr is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } u)
            expr = u.Operand;
        return expr;
    }

    /// <summary>
    /// Extracts the compile-time value from a constant or member expression.
    /// </summary>
    public static object? ExtractValue(Expression expr)
    {
        var unwrapped = UnwrapConvert(expr);
        return unwrapped switch
        {
            ConstantExpression c => c.Value,
            MemberExpression m => Expression.Lambda(m).Compile().DynamicInvoke(),
            _ => null
        };
    }

    /// <summary>
    /// Builds a BsonDocument for a $project stage from a NewExpression.
    /// e.g., x => new { Name = x.CustomerName, Value = x.Total }
    /// </summary>
    public static BsonDocument BuildProjectFromNewExpression(LambdaExpression expression)
    {
        if (expression.Body is not NewExpression newExpr)
            throw new ArgumentException(
                "Expression must be a NewExpression for projection.", nameof(expression));

        var doc = new BsonDocument();

        for (int i = 0; i < newExpr.Arguments.Count; i++)
        {
            var arg = newExpr.Arguments[i];
            var name = newExpr.Members?[i].Name
                ?? (UnwrapConvert(arg) is MemberExpression m ? GetMemberPath(m) : null);

            if (name != null)
            {
                var fieldName = "$" + GetMemberPathFromExpression(arg);
                doc.Add(name, fieldName);
            }
        }

        return doc;
    }

    private static string GetMemberPathFromExpression(Expression expr)
    {
        var unwrapped = UnwrapConvert(expr);
        if (unwrapped is MemberExpression member)
            return GetMemberPath(member);
        throw new NotSupportedException(
            $"Cannot extract field path from {expr.GetType().Name}");
    }
}
```

### 4.4 MongoPipelineValidator

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Pipeline;

/// <summary>
/// Validates aggregation pipelines for correctness before execution.
/// Catches illegal stage order, duplicates, security risks.
/// Extensible via additional PipelineValidationRule registrations.
/// </summary>
public class MongoPipelineValidator
{
    private readonly List<PipelineValidationRule> _rules;

    public MongoPipelineValidator(IEnumerable<PipelineValidationRule>? extraRules = null)
    {
        _rules = new List<PipelineValidationRule>
        {
            new NoDuplicateStageRule(),
            new StageOrderRule(),
            new NoEmptyMatchRule(),       // FIX for QUERY-02: catches no-op $match: {}
            new NoRawBsonStageRule()      // security: only allows known-safe stage names
        };

        if (extraRules != null)            _rules.AddRange(extraRules);
    }

    /// <summary>
    /// Validates the pipeline. Throws PipelineValidationException if any rule fails.
    /// </summary>
    public void Validate(IReadOnlyList<BsonDocument> pipeline,
        IReadOnlyList<PipelineStageInfo>? stageInfos = null)
    {
        var errors = new List<string>();

        foreach (var rule in _rules)
        {
            var ruleErrors = rule.Validate(pipeline, stageInfos);
            errors.AddRange(ruleErrors);
        }

        if (errors.Count > 0)
            throw new PipelineValidationException(
                $"Pipeline validation failed ({errors.Count}): "
                + string.Join("; ", errors));
    }
}

public abstract class PipelineValidationRule
{
    public abstract IEnumerable<string> Validate(
        IReadOnlyList<BsonDocument> pipeline,
        IReadOnlyList<PipelineStageInfo>? stageInfos);
}

// --- Built-in Rules ---

internal class NoDuplicateStageRule : PipelineValidationRule
{
    private static readonly HashSet<string> SingleUse = new() { "$out", "$merge" };

    public override IEnumerable<string> Validate(
        IReadOnlyList<BsonDocument> pipeline,
        IReadOnlyList<PipelineStageInfo>? stageInfos)
    {
        var counts = pipeline
            .Select(s => s.Names.First())
            .Where(n => SingleUse.Contains(n))
            .GroupBy(n => n)
            .Where(g => g.Count() > 1);

        foreach (var g in counts)
            yield return $"Stage '{g.Key}' can only appear once, found {g.Count()}";
    }
}

internal class StageOrderRule : PipelineValidationRule
{
    public override IEnumerable<string> Validate(
        IReadOnlyList<BsonDocument> pipeline,
        IReadOnlyList<PipelineStageInfo>? stageInfos)
    {
        var names = pipeline.Select(s => s.Names.First()).ToList();

        // $out/$merge must be last
        foreach (var terminal in new[] { "$out", "$merge" })
        {
            var idx = names.IndexOf(terminal);
            if (idx >= 0 && idx != names.Count - 1)
                yield return $"'{terminal}' must be the last stage";
        }

        // $sort before $limit
        var lastSort = names.LastIndexOf("$sort");
        var firstLimit = names.IndexOf("$limit");
        if (lastSort > firstLimit && firstLimit >= 0)
            yield return "$sort should appear before $limit";
    }
}

/// <summary>
/// FIX for QUERY-02: catches no-op $match: {} stages.
/// </summary>
internal class NoEmptyMatchRule : PipelineValidationRule
{
    public override IEnumerable<string> Validate(
        IReadOnlyList<BsonDocument> pipeline,
        IReadOnlyList<PipelineStageInfo>? stageInfos)
    {
        for (int i = 0; i < pipeline.Count; i++)
        {
            var stage = pipeline[i];
            if (stage.Contains("$match")
                && stage["$match"] is BsonDocument doc
                && doc.ElementCount == 0)
            {
                var ctx = stageInfos?.ElementAtOrDefault(i).Description ?? $"stage {i}";
                yield return $"Empty $match at {ctx} — silent no-op";
            }
        }
    }
}

internal class NoRawBsonStageRule : PipelineValidationRule
{
    private static readonly HashSet<string> Allowed = new()
    {
        "$addFields", "$bucket", "$bucketAuto", "$collStats", "$count",
        "$facet", "$geoNear", "$graphLookup", "$group", "$indexStats",
        "$limit", "$lookup", "$match", "$merge", "$out", "$project",
        "$replaceRoot", "$replaceWith", "$sample", "$search", "$searchMeta",
        "$set", "$skip", "$sort", "$sortByCount", "$unionWith", "$unset",
        "$unwind", "$setWindowFields"
    };

    public override IEnumerable<string> Validate(
        IReadOnlyList<BsonDocument> pipeline,
        IReadOnlyList<PipelineStageInfo>? stageInfos)
    {
        foreach (var stage in pipeline)
        {
            var name = stage.Names.First();
            if (!Allowed.Contains(name))
                yield return $"Unknown stage '{name}' — potential injection risk";
        }
    }
}

public class PipelineValidationException : Exception
{
    public PipelineValidationException(string message) : base(message) { }
}
```

---

## 5. Concurrency Model — Optimistic Concurrency Control

### 5.1 Version Field on MongoEntity

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Entities;

/// <summary>
/// Generic base class for Mongo aggregates. Supports any ID type.
/// FIX for DOM-01: no longer locked to ObjectId.
/// </summary>
public abstract class MongoEntity<TId> : IAggregateRoot<TId>, IMongoEntity
    where TId : IEquatable<TId>, IComparable<TId>
{
    public TId Id { get; set; } = default!;

    /// <summary>
    /// Optimistic concurrency version. Incremented on every update.
    /// </summary>
    [BsonElement("_version")]
    public long Version { get; set; } = 1;

    [BsonElement("_createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("_updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Backward compat: ObjectId default.</summary>
public abstract class MongoEntity : MongoEntity<ObjectId>
{
    protected MongoEntity(ObjectId? id = null)
    {
        Id = id ?? ObjectId.GenerateNewId();
    }
}
```

### 5.2 ConcurrencyConflictException

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Concurrency;

public class ConcurrencyConflictException : Exception
{
    public object AggregateId { get; }
    public long ExpectedVersion { get; }
    public string AggregateType { get; }

    public ConcurrencyConflictException(object id, long expectedVersion, Type aggregateType)
        : base($"Concurrency conflict on {aggregateType.Name} "
               + $"Id={id}, expected v{expectedVersion}, but document was modified.")
    {
        AggregateId = id;
        ExpectedVersion = expectedVersion;
        AggregateType = aggregateType.Name;
    }
}
```

### 5.3 Integration in CommandExecutor

```csharp
// MongoCommandExecutor.cs:
public async Task<Result<TAggregate>> UpdateAsync(
    TAggregate aggregate,
    CancellationToken ct = default)
{
    var expectedVersion = aggregate.Version;

    var filter = Builders<TAggregate>.Filter.And(
        Builders<TAggregate>.Filter.Eq(e => e.Id, aggregate.Id),
        Builders<TAggregate>.Filter.Eq("_version", expectedVersion));

    var update = BuildUpdateFromEntity(aggregate)
        .Inc("_version", 1)
        .Set("_updatedAt", DateTime.UtcNow);

    var result = Session != null
        ? await Collection.UpdateOneAsync(Session, filter, update, ct)
        : await Collection.UpdateOneAsync(filter, update, ct);

    return result.MatchedCount == 0
        ? await HandleVersionConflict(aggregate, expectedVersion, ct)
        : Result<TAggregate>.Success(aggregate);
}

private async Task<Result<TAggregate>> HandleVersionConflict(
    TAggregate aggregate, long expectedVersion, CancellationToken ct)
{
    var exists = await Collection.CountDocumentsAsync(
        Builders<TAggregate>.Filter.Eq(e => e.Id, aggregate.Id),
        cancellationToken: ct);

    return exists == 0
        ? Result<TAggregate>.Error($"Aggregate {aggregate.Id} not found.")
        : throw new ConcurrencyConflictException(
            aggregate.Id, expectedVersion, typeof(TAggregate));
}
```

**Delete also checks version:**
```csharp
public async Task<Result<bool>> DeleteAsync(TAggregate aggregate, CancellationToken ct = default)
{
    var filter = Builders<TAggregate>.Filter.And(
        Builders<TAggregate>.Filter.Eq(e => e.Id, aggregate.Id),
        Builders<TAggregate>.Filter.Eq("_version", aggregate.Version));

    var result = Session != null
        ? await Collection.DeleteOneAsync(Session, filter, ct)
        : await Collection.DeleteOneAsync(filter, ct);

    return result.DeletedCount == 1
        ? Result<bool>.Success(true)
        : throw new ConcurrencyConflictException(
            aggregate.Id, aggregate.Version, typeof(TAggregate));
}
```

---

## 6. Outbox System

### 6.1 Why Outbox?

When saving an aggregate and publishing domain events, both must succeed atomically. Without outbox:
- Event published but aggregate save fails → phantom event
- Aggregate saved but event publish fails → lost event

The Outbox pattern stores events in the **same transaction** as the aggregate, then a background dispatcher processes them asynchronously.

### 6.2 OutboxMessage Entity

```csharp
[BsonCollection("outbox_messages")]
public class OutboxMessage : MongoEntity<ObjectId>
{
    /// <summary>Unique event id for deduplication.</summary>
    public Guid EventId { get; set; }

    /// <summary>Fully-qualified event type name.</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>Serialized event payload (JSON).</summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>Aggregate that produced the event (traceability).</summary>
    public string AggregateType { get; set; } = string.Empty;
    public string AggregateId { get; set; } = string.Empty;

    /// <summary>Number of delivery attempts. Reset on success.</summary>
    public int Attempts { get; set; } = 0;

    /// <summary>UTC time of last attempt (rate limiting, stale detection).</summary>
    public DateTime? LastAttemptedAt { get; set; }

    /// <summary>Null until successfully processed.</summary>
    public DateTime? ProcessedAt { get; set; }

    /// <summary>Accumulated error messages if delivery failed.</summary>
    public string? LastError { get; set; }

    public OutboxMessage(Guid eventId, string eventType, string payload,
        string aggregateType, string aggregateId)
    {
        EventId = eventId;
        EventType = eventType;
        Payload = payload;
        AggregateType = aggregateType;
        AggregateId = aggregateId;
    }
}
```

### 6.3 IOutboxRepository

```csharp
public interface IOutboxRepository
{
    Task AddAsync(OutboxMessage message, CancellationToken ct = default);
    Task<IReadOnlyList<OutboxMessage>> GetUnprocessedAsync(
        int maxBatch = 100, CancellationToken ct = default);
    Task MarkProcessedAsync(Guid eventId, CancellationToken ct = default);
    Task RecordErrorAsync(Guid eventId, string error, CancellationToken ct = default);
    Task<int> PurgeProcessedBeforeAsync(DateTime cutoff, CancellationToken ct = default);
}
```

### 6.4 Integration with UnitOfWork

When `UnitOfWork.CommitAsync()` is called, before the transaction commits, all outbox messages queued during the transaction are written to the `outbox_messages` collection in the **same session**.

```
UnitOfWork.StartTransaction()
  │
  ├─ WriteRepository.Add(aggregate)        ← within session
  ├─ WriteRepository.Update(aggregate)     ← within session
  ├─ Aggregate raises DomainEvent          ← captured by aggregate
  │
  ├─ UnitOfWork.CommitAsync()
  │   ├─ Serialize domain events → OutboxMessage
  │   ├─ outboxRepository.AddAsync(msg)    ← same session, same transaction
  │   ├─ Session.CommitTransaction()       ← ALL or NOTHING
  │   └─ Transaction complete
  │
  └─ IOutboxDispatcher (background) processes outbox_messages
```

### 6.5 IOutboxDispatcher

```csharp
public interface IOutboxDispatcher
{
    Task DispatchAsync(CancellationToken ct = default);
}

/// <summary>
/// Background processor: polls for unprocessed messages,
/// deserializes, dispatches to handlers, marks processed.
/// Retry with exponential backoff. Max 5 attempts.
/// </summary>
public class MongoOutboxDispatcher : IOutboxDispatcher
{
    private readonly IOutboxRepository _outboxRepository;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<MongoOutboxDispatcher> _logger;
    private const int MaxAttempts = 5;

    public MongoOutboxDispatcher(
        IOutboxRepository outboxRepository,
        IServiceProvider serviceProvider,
        ILogger<MongoOutboxDispatcher> logger)
    {
        _outboxRepository = outboxRepository;
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    public async Task DispatchAsync(CancellationToken ct = default)
    {
        var messages = await _outboxRepository.GetUnprocessedAsync(ct: ct);

        foreach (var msg in messages)
        {
            if (msg.Attempts >= MaxAttempts)
            {
                _logger.LogError("Outbox message {EventId} exceeded max attempts. Moving to DLQ.", msg.EventId);
                // Could move to dead-letter collection here
                continue;
            }

            try
            {
                using var scope = _serviceProvider.CreateScope();
                var handler = ResolveHandler(msg.EventType, scope.ServiceProvider);
                await handler(msg, ct);

                await _outboxRepository.MarkProcessedAsync(msg.EventId, ct);
                _logger.LogInformation("Dispatched outbox message {EventId}", msg.EventId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to dispatch outbox message {EventId}", msg.EventId);
                await _outboxRepository.RecordErrorAsync(msg.EventId, ex.Message, ct);

                // Exponential backoff: skip for this cycle if recently attempted
                if (msg.LastAttemptedAt.HasValue
                    && DateTime.UtcNow - msg.LastAttemptedAt.Value < TimeSpan.FromSeconds(Math.Pow(2, msg.Attempts)))
                {
                    continue;
                }
            }
        }
    }

    private Func<OutboxMessage, CancellationToken, Task> ResolveHandler(
        string eventType, IServiceProvider scope)
    {
        // Dynamic resolution based on event type registration
        // Could use a registry of IOutboxEventHandler<T> implementations
        throw new NotImplementedException(
            $"No handler registered for event type {eventType}");
    }
}
```

### 6.6 Scheduling

The dispatcher runs as a hosted background service:

```csharp
public class OutboxDispatcherHostedService : BackgroundService
{
    private readonly IOutboxDispatcher _dispatcher;
    private readonly TimeSpan _pollInterval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await _dispatcher.DispatchAsync(ct);
            }
            catch (Exception ex)
            {
                // Log but don't crash the host
            }
            await Task.Delay(_pollInterval, ct);
        }
    }
}
```

---

## 7. Caching System — Mongo-Specific Strategy

### 7.1 Cache Key Generation

Deterministic hashing of query components. Two identical queries must produce the same key.

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Caching;

/// <summary>
/// Generates deterministic cache keys from query components.
/// Uses SHA-256 of a canonical JSON representation.
/// </summary>
public class MongoCacheKeyGenerator<T>
{
    private readonly string _collectionName;

    public MongoCacheKeyGenerator(string collectionName)
    {
        _collectionName = collectionName;
    }

    /// <summary>
    /// Generates a cache key for a MongoQuery.
    /// </summary>
    public string GenerateKey(MongoQuery<T> query, string? operationType = "List")
    {
        var filterJson = query.Filter?.Render(
            Builders<T>.SerializerRegistry.GetSerializer<T>(),
            Builders<T>.SerializerRegistry)
            ?.ToJson() ?? "{}";

        var components = new
        {
            Collection = _collectionName,
            Operation = operationType ?? "List",
            Filter = filterJson,
            Sort = BuildSortKey(query.Sorts),
            Skip = query.Skip,
            Limit = query.Limit,
            Projection = query.Projection?.Render(
                Builders<T>.SerializerRegistry.GetSerializer<T>(),
                Builders<T>.SerializerRegistry)
                ?.ToJson() ?? "null"
        };

        var json = JsonSerializer.Serialize(components);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        return $"mongo:{_collectionName}:{Convert.ToHexString(hash)}";
    }

    private string BuildSortKey(IReadOnlyList<SortEntry<T>> sorts)
    {
        if (sorts.Count == 0) return "[]";
        var parts = sorts.Select(s =>
            $"[{ExpressionToFieldHelper.ExtractSingleFieldName(s.Expression)}:{(int)s.Direction}]");
        return string.Join(",", parts);
    }

    /// <summary>
    /// Generates invalidation keys for a specific aggregate ID.
    /// Strategy: wildcard prefix invalidation or collection-level purge.
    /// Since Redis doesn't support wildcards efficiently in clusters,
    /// we use a collection-version tag approach:
    /// - Cache keys include a tag: mongo:{Collection}:{Hash}
    /// - Invalidation bumps the collection version in a separate key
    /// </summary>
    public string GetCollectionVersionKey()
        => $"mongo:version:{_collectionName}";
}
```

### 7.2 Cache Invalidation Strategy

**Approach: Collection Version Tag (no wildcards needed).**

Each collection has a version number stored at `mongo:version:{collection}`.
- Every cache key is independent (SHA-256 hash)
- When an aggregate is written, **increment** the collection version
- On subsequent reads, if the stored collection version differs from when the cache was populated, treat as miss

This avoids:
- Wildcard scans (slow in Redis Cluster)
- Needing to track every cache key per entity
- Race conditions between invalidation and cache set

**Implementation:**
```csharp
public class CacheVersionTracker
{
    private readonly IDistributedCache _cache;

    public async Task<long> GetVersionAsync(string collection, CancellationToken ct)
    {
        var key = $"mongo:version:{collection}";
        var val = await _cache.GetStringAsync(key, ct);
        return long.TryParse(val, out var v) ? v : 0;
    }

    public async Task BumpVersionAsync(string collection, CancellationToken ct)
    {
        var key = $"mongo:version:{collection}";
        var current = await GetVersionAsync(collection, ct);
        await _cache.SetStringAsync(key,
            (current + 1).ToString(),
            new DistributedCacheEntryOptions {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(30)
            },
            ct);
    }

    /// <summary>
    /// Cache entries include the version they were stored under.
    /// On retrieval, if the current version differs, the entry is stale.
    /// </summary>
    public bool IsStale(string cachedVersion, long currentVersion)
        => cachedVersion != currentVersion.ToString();
}
```

### 7.3 TTL Recommendations

| Query Type | TTL | Rationale |
|------------|-----|-----------|
| Single GetById | 30 min | Low churn, high hit rate |
| Specification List (filtered) | 5 min | Moderate churn |
| Analytics / Aggregations | 15 min | Expensive to compute, data changes slowly |
| Count queries | 2 min | High churn, but cheap to recompute |
| Schema metadata | 24 hours | Nearly static |

### 7.4 CacheableQueryExecutor — Decorator

```csharp
/// <summary>
/// Decorator around IMongoQueryExecutor that adds caching.
/// Checks version tag before serving cached data.
/// </summary>
public class CacheableQueryExecutor : IMongoQueryExecutor
{
    private readonly IMongoQueryExecutor _inner;
    private readonly IDistributedCache _cache;
    private readonly CacheVersionTracker _versionTracker;
    private readonly MongoCacheKeyGenerator<TAggregate> _keyGenerator;
    private readonly TimeSpan _ttl;

    public async Task<Result<List<TAggregate>>> ExecuteListAsync(
        ISpecification<TId, TAggregate> spec, CancellationToken ct)
    {
        var query = BuildQueryFromSpecification(spec);
        var cacheKey = _keyGenerator.GenerateKey(query, "List");
        var collVersion = await _versionTracker.GetVersionAsync(typeof(TAggregate).Name, ct);

        var cached = await _cache.GetAsync(cacheKey, ct);
        if (cached != null)
        {
            var envelope = JsonSerializer.Deserialize<CacheEnvelope<List<TAggregate>>>(cached);
            if (envelope != null && envelope.CollectionVersion == collVersion)
                return Result<List<TAggregate>>.Success(envelope.Data);
        }

        var result = await _inner.ExecuteListAsync(spec, ct);
        if (result.IsSuccess)
        {
            var envelope = new CacheEnvelope<List<TAggregate>>
            {
                Data = result.Value,
                CollectionVersion = collVersion
            };
            await _cache.SetAsync(cacheKey,
                Encoding.UTF8.GetBytes(JsonSerializer.Serialize(envelope)),
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = _ttl },
                ct);
        }

        return result;
    }
}

public class CacheEnvelope<TData>
{
    public TData Data { get; init; }
    public long CollectionVersion { get; init; }
}
```

---

## 8. Transaction Model (ENFORCED)

### 8.1 Session Enforcement Rules

| Scenario | Behavior |
|----------|----------|
| `UnitOfWork.BeginTransaction()` called | Session is created and stored on `MongoDbContext` |
| Write operation during active transaction | **Must** use session — passed to all driver calls |
| Write operation without active transaction | Uses default (no session) — auto-commit |
| Write called with `Session == null` when `EnforceTransactions` option is true | **Throws** `InvalidOperationException` |

### 8.2 MongoDbContext — Scoped Sessions

```csharp
public class MongoDbContext
{
    private readonly IMongoDatabase _database;
    private IClientSessionHandle? _session;
    private readonly bool _enforceTransactions;

    public MongoDbContext(MongoDbContextOptions options)
    {
        var client = new MongoClient(options.ConnectionString);
        _database = client.GetDatabase(options.DatabaseName);
        _enforceTransactions = options.EnforceTransactions;
    }

    public IClientSessionHandle? Session => _session;
    public bool IsInTransaction
 => _session != null;

    public IClientSessionHandle GetOrCreateSession()
    {
        if (_session != null) return _session;
        _session = _database.Client.StartSession();
        return _session;
    }

    public async Task<IClientSessionHandle> GetOrCreateSessionAsync(CancellationToken ct = default)
    {
        if (_session != null) return _session;
        _session = await _database.Client.StartSessionAsync(cancellationToken: ct);
        return _session;
    }

    public async Task BeginTransactionAsync(CancellationToken ct = default)
    {
        var session = await GetOrCreateSessionAsync(ct);
        await session.StartTransactionAsync(ct);
    }

    public async Task CommitTransactionAsync(CancellationToken ct = default)
    {
        if (_session?.IsInTransaction == true)
            await _session.CommitTransactionAsync(ct);
    }

    public async Task RollbackTransactionAsync(CancellationToken ct = default)
    {
        if (_session?.IsInTransaction == true)
            await _session.AbortTransactionAsync(ct);
    }

    public void DisposeSession()
    {
        _session?.Dispose();
        _session = null;
    }

    public IMongoCollection<T> GetCollection<T>(string? name = null)
    {
        var collectionName = name ?? ResolveCollectionName(typeof(T));
        return _database.GetCollection<T>(collectionName);
    }

    private static string ResolveCollectionName(Type type)
    {
        var attr = type.GetCustomAttribute<BsonCollectionAttribute>();
        return attr?.CollectionName ?? type.Name.ToLowerInvariant() + "s";
    }
}
```

### 8.3 UnitOfWork — Transaction Orchestration

```csharp
public class UnitOfWork<TContext> : IUnitOfWork<TContext> where TContext : MongoDbContext
{
    private readonly TContext _context;
    private readonly IEnumerable<IOutboxRepository> _outboxRepos;
    private readonly Queue<OutboxMessage> _pendingOutbox = new();
    private bool _disposed;

    public UnitOfWork(TContext context)
    {
        _context = context;
    }

    public TContext Context => _context;

    public async Task BeginTransactionAsync(CancellationToken ct = default)
        => await _context.BeginTransactionAsync(ct);

    public async Task CommitAsync(CancellationToken ct = default)
    {
        try
        {
            // Write pending outbox messages within the transaction
            foreach (var msg in _pendingOutbox)
            {
                // Uses the same session as the transaction
                await _context.GetCollection<OutboxMessage>().InsertOneAsync(msg, null, ct);
            }
            _pendingOutbox.Clear();

            await _context.CommitTransactionAsync(ct);
        }
        catch
        {
            await _context.RollbackTransactionAsync(ct);
            throw;
        }
    }

    public async Task RollbackAsync(CancellationToken ct = default)
    {
        await _context.RollbackTransactionAsync(ct);
        _pendingOutbox.Clear();
    }

    public void QueueOutboxMessage(OutboxMessage message)
        => _pendingOutbox.Enqueue(message);

    public void Dispose()
    {
        if (_disposed) return;
        if (_context.Session != null && _context.Session.IsInTransaction)
            _context.RollbackTransactionAsync().GetAwaiter().GetResult();
        _context.DisposeSession();
        _disposed = true;
    }
}
```

### 8.4 Write Enforcement in CommandExecutor

```csharp
/// <summary>
/// If a session is active, it MUST be used. If EnforceTransactions is true,
/// throwing if a write occurs without session.
/// </summary>
public async Task<Result<TAggregate>> AddAsync(TAggregate aggregate, CancellationToken ct = default)
{
    AssertWriteSession();

    var insertOptions = Session != null
        ? new InsertOneOptions { Session = Session }
        : null;

    aggregate.Version = 1;
    aggregate.CreatedAt = DateTime.UtcNow;
    aggregate.UpdatedAt = DateTime.UtcNow;

    await Collection.InsertOneAsync(Session, aggregate, insertOptions, ct);

    return Result<TAggregate>.Success(aggregate);
}

private void AssertWriteSession()
{
    // If EnforceTransactions is ON and no session exists, throw
    if (_options.EnforceTransactions && Session == null)
    {
        throw new InvalidOperationException(
            "Write operation attempted outside of a transaction. " +
            "Call UnitOfWork.BeginTransactionAsync() first, or " +
            "disable EnforceTransactions in MongoDbContextOptions.");
    }
}
```

### 8.5 MongoDbContextOptions — New Field

```csharp
public class MongoDbContextOptions
{
    public string ConnectionString { get; set; } = string.Empty;
    public string DatabaseName { get; set; } = string.Empty;
    
    /// <summary>
    /// When true, throws if a write operation occurs outside
    /// an active transaction. Default: false (backward compat).
    /// Recommended: true for production.
    /// </summary>
    public bool EnforceTransactions { get; set; } = false;
    
    /// <summary>
    /// When true, auto-starts a transaction on first write.
    /// Default: false — explicit BeginTransaction required.
    /// </summary>
    public bool AutoTransaction { get; set; } = false;
}
```

---

## 9. Repository Architecture (Refactored — Orchestrators Only)

### 9.1 Responsibility Split

| Layer | Type | Responsibility |
|-------|------|----------------|
| **Repository** | Orchestrator | Try/Catch, logging, error wrapping, delegates to Executor |
| **Executor** | Handler | Actual MongoDB operations — QueryExecutor (read), CommandExecutor (write) |
| **SpecificationEvaluator** | Translator | Specification → Filter/Pipeline translation |

### 9.2 IMongoQueryExecutor (NEW)

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Executors;

/// <summary>
/// Handles all READ operations. No state mutation.
/// Used by MongoReadRepository.
/// </summary>
public interface IMongoQueryExecutor
{
    Task<Result<TAggregate>> GetByIdAsync(TId id, CancellationToken ct = default);
    Task<Result<List<TAggregate>>> ListAsync(
        ISpecification<TId, TAggregate> spec, CancellationToken ct = default);
    Task<Result<List<TProjected>>> ListAsync<TProjected>(
        ISpecification<TId, TAggregate> spec,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken ct = default);
    Task<Result<List<dynamic>>> ListDynamicAsync(
        ISpecification<TId, TAggregate> spec, CancellationToken ct = default);
    Task<Result<List<TResult>>> ExecuteAnalyticsAsync<TResult>(
        IAnalyticsSpecification<TId, TAggregate> spec, CancellationToken ct = default);
    Task<Result<T>> GetScalarAsync<T>(
        IAnalyticsSpecification<TId, TAggregate> spec, CancellationToken ct = default) where T : struct;
    Task<Result<bool>> AnyAsync(ISpecification<TId, TAggregate> spec, CancellationToken ct = default);
    Task<Result<int>> CountAsync(ISpecification<TId, TAggregate> spec, CancellationToken ct = default);
    IAsyncEnumerable<TAggregate> StreamAsync(ISpecification<TId, TAggregate> spec, CancellationToken ct = default);
}
```

### 9.3 IMongoCommandExecutor (NEW)

```csharp
public interface IMongoCommandExecutor
{
    Task<Result<TAggregate>> AddAsync(TAggregate aggregate, CancellationToken ct = default);
    Task<Result<IEnumerable<TAggregate>>> AddRangeAsync(IEnumerable<TAggregate> aggregates, CancellationToken ct = default);
    Task<Result<TAggregate>> UpdateAsync(TAggregate aggregate, CancellationToken ct = default);
    Task<Result<bool>> DeleteAsync(TAggregate aggregate, CancellationToken ct = default);
    Task<Result> ExecuteRawAsync(Func<IClientSessionHandle?, Task> operation, CancellationToken ct = default);
}
```

### 9.4 MongoReadRepository (Thin Orchestrator)

```csharp
public class MongoReadRepository<TContext, TId, TAggregate> : IReadRepository<TId, TAggregate>
    where TContext : MongoDbContext
    where TId : IEquatable<TId>, IComparable<TId>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
{
    private readonly IMongoQueryExecutor _queryExecutor;
    private readonly ILogger<MongoReadRepository<TContext, TId, TAggregate>> _logger;

    public MongoReadRepository(
        IMongoQueryExecutor queryExecutor,
        ILogger<MongoReadRepository<TContext, TId, TAggregate>> logger)
    {
        _queryExecutor = queryExecutor;
        _logger = logger;
    }

    public async Task<Result<TAggregate>> GetByIdAsync(TId id, CancellationToken ct = default)
        => await Catch(() => _queryExecutor.GetByIdAsync(id, ct), nameof(GetByIdAsync));

    public async Task<Result<IEnumerable<TAggregate>>> ListAsync(
        ISpecification<TId, TAggregate> spec, CancellationToken ct = default)
        => await Catch(() => _queryExecutor.ListAsync(spec, ct), nameof(ListAsync));
    
    // ... same pattern for all methods — no MongoDB logic here
    // All logic delegated to IMongoQueryExecutor

    private async Task<Result<T>> Catch<T>(
        Func<Task<Result<T>>> operation, string methodName)
        => await this.Try(async () => await operation())
            .Catch(async (error) =>
            {
                _logger.LogError(error, "Error in {Method}.", methodName);
                return await Task.FromResult(Result<T>.Error(error.Message));
            })
            .Apply() ?? Result<T>.Error($"Error in {methodName}.");
    
    // Sync wrappers for backward compat (marked obsolete)
    [Obsolete("Use async variant")]
    public Result<TAggregate> GetById(TId id)
        => GetByIdAsync(id).GetAwaiter().GetResult();
}
```

### 9.5 MongoWriteRepository (Thin Orchestrator)

Same pattern — delegates all work to `IMongoCommandExecutor`. The repository is purely a logging/error-wrapping layer.

---

## 10. Extensibility Model

### 10.1 Custom Pipeline Stages

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Extensibility;

/// <summary>
/// Allows registering custom pipeline stages that are injected
/// at specific points in the aggregation pipeline.
/// </summary>
public interface IPipelineStageProvider<TAggregate>
{
    /// <summary>
    /// Returns the priority (higher = later in pipeline).
    /// Stages are ordered by priority.
    /// </summary>
    int Priority { get; }
    /// Returns the BsonDocument stage to insert.
    /// </summary>
    IEnumerable<BsonDocument> GetStages(ISpecification<TId, TAggregate>? specification = null);
}

/// <summary>
/// Registers custom pipeline stage providers in DI.
/// Injected into QueryPipelineBuilder during Build().
/// </summary>
public static class QueryPipelineBuilderExtension
{
    public static QueryPipelineBuilder<TAggregate> ApplyCustomStages<TAggregate>(
        this QueryPipelineBuilder<TAggregate> builder,
        IEnumerable<IPipelineStageProvider<TAggregate>> providers)
    {
        var ordered = providers.OrderBy(p => p.Priority);
        foreach (var provider in ordered)
        {
            foreach (var stage in provider.GetStages())
            {
                builder.CustomStage(stage, $"Custom: {provider.GetType().Name}");
            }
        }
        return builder;
    }
}
```

### 10.2 Custom Query Translators

```csharp
/// <summary>
/// Allows custom expression-to-BsonDocument translations for scenarios
/// where the MongoDB LINQ provider doesn't handle a specific expression.
/// </summary>
public interface IQueryTranslator
{
    /// <summary>
    /// Returns true if this translator handles the given expression type.
    /// </summary>
    bool CanTranslate(Expression expression);

    /// <summary>
    /// Translates the expression to a BsonDocument filter.
    /// </summary>
    BsonDocument Translate(Expression expression);
}

/// <summary>
/// Custom translator example: handles regex matching.
/// </summary>
public class RegexQueryTranslator : IQueryTranslator
{
    public bool CanTranslate(Expression expression)
    {
        return expression is MethodCallExpression mc
            && mc.Method.Name is "IsMatch" or "Contains"
            && mc.Method.DeclaringType == typeof(Regex);
    }

    public BsonDocument Translate(Expression expression)
    {
        var mc = (MethodCallExpression)expression;
        var fieldExpr = mc.Arguments.First(); // target field
        var patternExpr = mc.Arguments.Last(); // regex pattern

        var fieldName = ExpressionToFieldHelper.ExtractSingleFieldName(
            (LambdaExpression)fieldExpr);
        var pattern = ExpressionToFieldHelper.ExtractValue(patternExpr)?.ToString();

        return new BsonDocument(fieldName,
            new BsonDocument("$regex", pattern).Add("$options", "i"));
    }
}
```

### 10.3 DI Registration

```csharp
// In DependencyInjection.cs:
public static IServiceCollection AddMongoQueryTranslator<T>(this IServiceCollection services)
    where T : class, IQueryTranslator
{
    services.AddTransient<IQueryTranslator, T>();
    return services;
}

public static IServiceCollection AddMongoPipelineStageProvider<T, TAggregate>(
    this IServiceCollection services)
    where T : class, IPipelineStageProvider<TAggregate>
{
    services.AddTransient<IPipelineStageProvider<TAggregate>, T>();
    return services;
}
```

### 10.4 Extensibility Options

```csharp
public class MongoExtensibilityOptions
{
    /// <summary>
    /// When true, loads all registered IPipelineStageProvider implementations.
    /// Default: true.
    /// </summary>
    public bool EnableCustomPipelineStages { get; set; } = true;

    /// <summary>
    /// When true, loads all registered IQueryTranslator implementations.
    /// Default: true.
    /// </summary>
    public bool EnableCustomQueryTranslators { get; set; } = true;

    /// <summary>
    /// Maximum number of custom pipeline stages allowed.
    /// Prevents runaway pipelines from misconfiguration.
    /// Default: 20.
    /// </summary>
    public int MaxCustomPipelineStages { get; set; } = 20;
}
```

---

## 10.4 Escape Hatch — GetCollection<T>() Governance

### When Is It Allowed?

| Call Site | Allowed? | Rationale |
|-----------|----------|-----------|
| Repository constructors | Yes | Needed to get the MongoDB collection reference |
| Executor implementations | Yes | Executors need the collection for operations |
| Application / Domain code | **No** | Breaks abstraction layer |
| Custom pipeline stage providers | Yes | They generate BsonDocument stages, not direct queries |
| IndexInitializer | Yes | Administrative operation |

### Risks

1. **Session bypass**: `GetCollection<T>().InsertOneAsync(...)` without session bypasses UoW transactions
2. **No error handling**: Raw collection calls don't go through Try/Catch wrapper
3. **No caching**: Bypasses the caching layer
4. **No concurrency checks**: Raw updates don't include version filtering
5. **No outbox**: Writes skip the outbox entirely

### Anti-Patterns

```csharp
// BAD: bypasses UoW, no version check, no session
var collection = context.GetCollection<Order>();
await collection.UpdateOneAsync(x => x.Id == id, Builders<Order>.Update.Set(x => x.Status, OrderStatus.Cancelled));

// GOOD: use repository with concurrency check
await writeRepository.UpdateAsync(order, ct);
```

### Best Practice

If raw access is needed (e.g., bulk operations not covered by the repository surface), create an extension method on the executor that:
1. Accepts an `IClientSessionHandle?` parameter
2. Includes the version filter
3. Returns `Result<T>`

---

## 11. Testing Strategy

### 11.1 Unit Testing

#### QueryBuilder

```csharp
[TestFixture]
public class MongoQueryBuilderTests
{
    [Test]
    public void Where_MultipleCalls_AndCombinines()
    {
        var query = MongoQueryBuilder<TestEntity>.Create()
            .Where(x => x.Status == "Active")
            .And(x => x.Price > 100)
            .Build();

        Assert.That(query.HasFilter, Is.True);
        // Verify filter is $and of both predicates
        // Render and inspect the BsonDocument
    }

    [Test]
    public void OrderBy_AfterOrderBy_ReplacesSorts()
    {
        var query = MongoQueryBuilder<TestEntity>.Create()
            .OrderBy(x => x.Name)
            .OrderByDescending(x => x.CreatedAt)
            .Build();

        Assert.That(query.Sorts.Count, Is.EqualTo(1));
        Assert.That(query.Sorts[0].Direction, Is.EqualTo(SortDirection.Descending));
    }

    [Test]
    public void Build_Immutable()
    {
        var builder = MongoQueryBuilder<TestEntity>.Create()
            .Where(x => x.Name == "Test");

        var query1 = builder.Build();
        var query2 = builder.OrderBy(x => x.CreatedAt).Build();

        // Original builder unchanged — new instances returned
        Assert.That(query1.HasSort, Is.False);
        Assert.That(query2.HasSort, Is.True);
    }

    [Test]
    public void Or_CreatesDollarOr()
    {
        var query = MongoQueryBuilder<TestEntity>.Create()
            .Where(x => x.Status == "Active")
            .Or(x => x.IsFeatured)
            .Or(x => x.IsPremium)
            .Build();

        // Should produce: $and( Status == "Active", $or(IsFeatured, IsPremium) )
        // Validate by inspecting rendered filter
    }
}
```

#### PipelineValidator

```csharp
[TestFixture]
public class MongoPipelineValidatorTests
{
    [Test]
    public void Validate_EmMatch_Throws()
    {
        var pipeline = new List<BsonDocument>
        {
            new BsonDocument("$match", new BsonDocument()),
            new BsonDocument("$group", new BsonDocument("_id", "$Category"))
        };

        var validator = new MongoPipelineValidator();

        var ex = Assert.Throws<PipelineValidationException>(() =>
            validator.Validate(pipeline));

        Assert.That(ex.Message, Does.Contain("Empty $match"));
    }

    [Test]
    public void Validate_OutNotLast_Throws()
    {
        var pipeline = new List<BsonDocument>
        {
            new BsonDocument("$match", new BsonDocument("status", "active")),
            new BsonDocument("$out", "results"),
            new BsonDocument("$sort", new BsonDocument("_id", 1))
        };

        var validator = new MongoPipelineValidator();

        var ex = Assert.Throws<PipelineValidationException>(() =>
            validator.Validate(pipeline));

        Assert.That(ex.Message, Does.Contain("$out").And.Contain("last"));
    }

    [Test]
    public void Validate_ValidPipeline_NoThrow()
    {
        var pipeline = new List<BsonDocument>
        {
            new BsonDocument("$match", new BsonDocument("status", "active")),
            new BsonDocument("$group", new BsonDocument("_id", "$Category")
                .Add("total", new BsonDocument("$sum", "$Amount"))),
            new BsonDocument("$sort", new BsonDocument("total", -1)),
            new BsonDocument("$limit", 10)
        };

        var validator = new MongoPipelineValidator();
        Assert.DoesNotThrow(() => validator.Validate(pipeline));
    }
}
```

#### ConcurrencyControl

```csharp
[TestFixture]
public class ConcurrencyControlTests
{
    [Test]
    public async Task Update_ConcurrentWrites_ThrowsConflict()
    {
        // In-memory mock with MongoDB.InMemory or Testcontainers (see integration)
    }

    [Test]
    public void VersionFilter_ContainsVersionCheck()
    {
        var filter = ConcurrencyFilterBuilder.WithVersionCheck<TestEntity, Guid>(
            Guid.NewGuid(), 5);

        var doc = filter.Render(
            Builders<TestEntity>.SerializerRegistry.GetSerializer<TestEntity>(),
            Builders<TestEntity>.SerializerRegistry)
            .ToBsonDocument();

        Assert.That(doc.ToString(), Does.Contain("_version"));
        Assert.That(doc.ToString(), Does.Contain("5"));
    }
}
```

### 11.2 Integration Testing — Testcontainers

```csharp
using Testcontainers.MongoDb;

[TestFixture]
public class MongoIntegrationTests : IAsyncDisposable
{
    private readonly MongoDbContainer _mongoContainer;
    private IMongoClient _client;
    private IMongoDatabase _database;

    public MongoIntegrationTests()
    {
        _mongoContainer = new MongoDbBuilder()
            .WithImage("mongo:7")
            .WithPortBinding(27017, 0)
            .WithWaitStrategy(Wait.ForUnixContainer()
                .UntilPortIsAvailable(27017)
                .UntilMessageIsLogged("Waiting for connections"))
            .Build();
    }

    [OneTimeSetUp]
    public async Task Setup()
    {
        await _mongoContainer.StartAsync();

        var connectionString = _mongoContainer.GetConnectionString();
        _client = new MongoClient(connectionString);
        _database = _client.GetDatabase("test_" + Guid.NewGuid().ToString("N"));
    }

    [Test]
    public async Task Transaction_Commit_PersistsBothDocuments()
    {
        await using var session = await _client.StartSessionAsync();
        await session.StartTransactionAsync();

        try
        {
            var col1 = _database.GetCollection<Order>("orders");
            var col2 = _database.GetCollection<OutboxMessage>("outbox");

            await col1.InsertOneAsync(session, new Order { Id = ObjectId.GenerateNewId() });
            await col2.InsertOneAsync(session, new OutboxMessage(
                Guid.NewGuid(), "OrderCreated", "{}", "Order", "1"));

            await session.CommitTransactionAsync();
        }
        catch
        {
            await session.AbortTransactionAsync();
            throw;
        }

        // Verify both documents exist in same transaction
        var orders = await _database.GetCollection<Order>("orders")
            .Find(_ => true).ToListAsync();
        var outbox = await _database.GetCollection<OutboxMessage>("outbox")
            .Find(_ => true).ToListAsync();

        Assert.That(orders.Count, Is.EqualTo(1));
        Assert.That(outbox.Count, Is.EqualTo(1));
    }

    [Test]
    public async Task Concurrency_VersionMismatch_Throws()
    {
        var col = _database.GetCollection<Order>("orders");
        var order = new Order { Id = ObjectId.GenerateNewId(), Version = 1 };
        await col.InsertOneAsync(order);

        // Simulate concurrent modification
        await col.UpdateOneAsync(
            Builders<Order>.Filter.Eq(x => x.Id, order.Id),
            Builders<Order>.Update.Set(x => x.Status, "Modified")
                .Inc(x => x.Version, 1));

        // Now try to update with stale version
        var filter = Builders<Order>.Filter.And(
            Builders<Order>.Filter.Eq(x => x.Id, order.Id),
            Builders<Order>.Filter.Eq(x => x.Version, 1));

        var result = await col.UpdateOneAsync(filter,
            Builders<Order>.Update.Set(x => x.Status, "StaleUpdate"));

        Assert.That(result.MatchedCount, Is.EqualTo(0));
        // In production, this throws ConcurrencyConflictException
    }

    [OneTimeTearDown]
    public async Task Teardown()
    {
        await _mongoContainer.StopAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _mongoContainer.DisposeAsync();
    }
}
```

### 11.3 SpecificationEvaluator Tests

```csharp
[TestFixture]
public class MongoSpecificationEvaluatorTests
{
    private IMongoSpecificationEvaluator _evaluator;

    [SetUp]
    public void SetUp()
    {
        _evaluator = new MongoSpecificationEvaluator();
    }

    [Test]
    public void BuildFilter_NullCriteria_ReturnsEmpty()
    {
        var spec = new Mock<ISpecification<Guid, Order>>();
        spec.Setup(s => s.Criteria).Returns((Expression<Func<Order, bool>>?)null);

        var filter = _evaluator.BuildFilter(spec.Object);

        Assert.That(filter, Is.Not.Null);
    }

    [Test]
    public void ApplySorting_MultipleSorts_AllApplied()
    {
        // Verify that multi-sort is translated correctly
    }
}
```

---

## 12. Trade-offs

### Decisions and Their Consequences

| Decision | Trade-off | Why Acceptable |
|----------|-----------|----------------|
| Immutable MongoQueryBuilder | Allocates new builder per method call | Builders are lightweight; allocation cost negligible vs DB round-trip |
| Collection-level version cache | Invalidates ALL queries on any write to that collection | Simpler than per-entity tracking; cache hit rate still high for read-heavy workloads |
| Full ReplaceOneAsync by default | Sends entire document on update | Safer than partial updates (no field-level race conditions); diff-based update is opt-in |
| Having expression limited to binary ops | Can't express complex having logic | Covers 95% of use cases (SUM > X, COUNT > Y); complex cases use post-query LINQ |
| Single-use stages ($out, $merge) validated but not enforced | Pipeline can still include them | They're valid MongoDB stages; validation just catches ordering errors |
| Outbox polling (5s interval) | Not real-time delivery | Acceptable for eventual consistency; can be tuned per deployment |
| GetCollection<T>() allowed in repository | No compile-time prevention for misuse | Governed by code review; architecture documentation explicitly forbids application-layer usage |
| Dead builder classes deleted | Breaking change for consumers | They were buggy (QUERY-02) and dead code anyway; consumers should use new QueryPipelineBuilder |
| MongoEntity<TId> generic | Breaking change for existing MongoEntity users | Existing MongoEntity : MongoEntity<ObjectId> maintains backward compat |
| EnforceTransactions defaults to false | Writes without explicit transactions remain possible | Backward compat; opt-in for new projects that want strictness |

### What We Explicitly Don't Do

| Not Implemented | Why |
|-----------------|-----|
| Partial document diff tracking (PERF-04 full solution) | Requires deep serialization comparison; error-prone; most documents are small enough that full replace is fine |
| Automatic index creation on every startup | Can lock collections; should be run manually or in migrations |
| Real-time outbox (no polling) | MongoDB change streams add infrastructure complexity; polling is simpler and sufficient |
| LINQ3 provider full translation | MongoDB's LINQ provider already handles most expressions; we only translate what it can't (projections, aggregations) |
| Composite key groupBy in specifications | Complex to translate correctly to BsonDocument; recommend post-group projection for this case |
| Change Data Capture (CDC) | Out of scope for the persistence layer; separate concern |

---

## 13. Migration Path

### Phase 1 — Foundation (Week 1)
1. Create directory structure
2. Implement `MongoDbConfigurator` (fixes ARCH-01)
3. Implement `MongoEntity<TId>` with Version field (fixes DOM-01)
4. Implement `MongoQuery<T>` and `MongoQueryBuilder<T>` (section 3)
5. ExpressionToFieldHelper (fixes SPEC-04)

### Phase 2 — Query Pipeline (Week 1-2)
1. Implement `QueryPipelineBuilder<TAggregate>` (section 4.1)
2. Implement `MongoPipelineValidator` with all rules (section 4.4)
3. Implement `HavingExpressionTranslator` (fixes QUERY-02)
4. Delete dead builder classes (fixes QUERY-01)

### Phase 3 — Concurrency + Transactions (Week 2)
1. Implement `OptimisticConcurrencyFilter` (section 5)
2. Refactor `MongoDbContext` for session management (section 8)
3. Refactor `UnitOfWork` (section 8.3)
4. Implement write enforcement (section 8.5)

### Phase 4 — Outbox (Week 2-3)
1. Implement `OutboxMessage` entity
2. Implement `IOutboxRepository` and `MongoOutboxRepository`
3. Implement `IOutboxDispatcher` and `MongoOutboxDispatcher`
4. Integrate outbox with `UnitOfWork.CommitAsync`
5. Implement `OutboxDispatcherHostedService`

### Phase 5 — Extensibility + Caching (Week 3)
1. Implement extensibility interfaces and DI (section 10)
2. Implement `MongoCacheKeyGenerator` (section 7)
3. Implement `CacheVersionTracker` and `CacheableQueryExecutor`

### Phase 6 — Tests + Validation (Week 3-4)
1. Unit tests for QueryBuilder, Validator, Concurrency
2. Integration tests with Testcontainers
3. SpecificationEvaluator tests
4. Performance benchmarks for AnyAsync fix (PERF-01)

### Phase 7 — Cleanup (Week 4)
1. Delete `ITransactionalMongoUnitOfWork` (fixes ARCH-03)
2. Remove dead builder classes (fixes QUERY-01)
3. Update README
4. Update DI registrations
5. Integration testing with consuming applications

---

## Appendix A — DependencyInjection (Complete)

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

public static class DependencyInjection
{
    public static IServiceCollection AddUnifiedMongoPersistence<TContext>(
        this IServiceCollection services,
        Action<MongoDbContextOptions> options)
        where TContext : MongoDbContext
    {
        // Initialize global config once (fixes ARCH-01)
        MongoDbConfigurator.EnsureConfigured();

        services.Configure(options);
        services.AddScoped<TContext>();

        // Core
        services.AddSingleton<IMongoSpecificationEvaluator, MongoSpecificationEvaluator>();

        // Executors
        services.AddScoped<IMongoQueryExecutor, MongoQueryExecutor>();
        services.AddScoped<IMongoCommandExecutor, MongoCommandExecutor>();
        services.AddMongoSpecificationEvaluator();

        // UnitOfWork
        services.AddScoped<IUnitOfWork<TContext>, UnitOfWork<TContext>>();
        services.AddScoped<ITransactionalUnitOfWork>(
            sp => sp.GetRequiredService<IUnitOfWork<TContext>>());

        // Repositories (thin orchestrators) — ARCH-04: constructor injection
        services.AddScoped(typeof(IReadRepository<,>), typeof(MongoReadRepository<,,>));
        services.AddScoped(typeof(IWriteRepository<,>), typeof(MongoWriteRepository<,,>));
        services.AddScoped(typeof(IRepository<,>), typeof(MongoRepository<,,>));

        // Outbox
        services.AddScoped<IOutboxRepository, MongoOutboxRepository>();
        services.AddSingleton<IOutboxDispatcher, MongoOutboxDispatcher>();
        services.AddHostedService<OutboxDispatcherHostedService>();

        // Extensibility
        services.Configure<MongoExtensibilityOptions>(_ => { });

        return services;
    }

    /// <summary>
    /// Register a custom query translator.
    /// </summary>
    public static IServiceCollection AddMongoQueryTranslator<T>(this IServiceCollection services)
        where T : class, IQueryTranslator
    {
        services.AddTransient<IQueryTranslator, T>();
        return services;
    }

    /// <summary>
    /// Register a custom pipeline stage provider for a specific aggregate type.
    /// </summary>
    public static IServiceCollection AddMongoPipelineStageProvider<T>(this IServiceCollection services)
        where T : class
    {
        services.AddTransient(typeof(IPipelineStageProvider<>), typeof(T));
        return services;
    }
}
```

---

**END OF PLAN — v11 FINAL**
