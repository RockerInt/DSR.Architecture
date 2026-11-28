# Dsr.Architecture.Infrastructure.Persistence.Mongo — Production Implementation Plan (v9)

| Field | Value |
|-------|-------|
| **Date** | 2026-04-08 |
| **Status** | IMPLEMENTATION READY |
| **Scope** | Complete production-ready MongoDB persistence layer |
| **Based On** | AuditReport.md, Plans 4-8 |
| **Architecture** | Clean Architecture / DDD / CQRS / Specification Pattern |

---

## 1. Executive Summary

### Current State (Score: 4/10)

The existing implementation has **critical correctness bugs** and **architectural flaws** that make it unsuitable for production:

| Category | Issue | Severity |
|----------|-------|----------|
| **Critical Bug** | Aggregation uses alias as field path (`"$TotalSales"` instead of source field) | Data Corruption |
| **Critical Bug** | `HavingExpression` returns `$match: {}` — silent no-op | Silent Data Error |
| **Critical Bug** | `ConfigureSerialization()` mutates global BSON state per-instance | Thread Safety |
| **Critical Bug** | Write operations bypass UnitOfWork session | Transaction Integrity |
| **High** | 1,800+ lines of dead/duplicated builder code | Maintenance |
| **High** | `UpdateAsync` uses `ReplaceOneAsync` — full document replacement | Concurrency |
| **High** | `AnyAsync` calls `CountDocumentsAsync` — full collection scan | Performance |
| **Medium** | `BuildGroupKey` only handles `MemberExpression` — composite keys fail | Feature Gap |
| **Medium** | No `Version` field for optimistic concurrency | Data Integrity |
| **Medium** | No Outbox pattern implementation | Eventual Consistency |

### Target State (Score: 10/10)

A **production-grade MongoDB persistence layer** with:

- **Correct aggregation pipelines** with proper field translation
- **Full Having support** via post-group `$match`
- **Thread-safe initialization** — one-time BSON configuration
- **Session-aware writes** with proper transaction propagation
- **Optimistic concurrency** via `Version` field with compare-and-swap
- **Outbox pattern** for reliable event publishing
- **MongoQuery<T>** fluent API replacing dead Specification builders
- **Composable pipelines** with proper stage ordering
- **Expression handling** for Unary, Member, and NewExpression types

---

## 2. Final Architecture

### 2.1 Layer Diagram

```
┌─────────────────────────────────────────────────────────────────────┐
│  APPLICATION LAYER                                                  │
│  - Command/Query Handlers                                           │
│  - MongoQuery<T> (fluent queries)                                   │
│  - ISpecification<TId, TAggregate> (simple filters)               │
│  - IAnalyticsSpecification<TId, TAggregate> (aggregations)          │
└─────────────────────────────────────────────────────────────────────┘
                              │
                              ▼
┌─────────────────────────────────────────────────────────────────────┐
│  INFRASTRUCTURE.Persistence.Mongo                                    │
│                                                                      │
│  Core/                                                               │
│    MongoDbContext                 Scoped session, collection factory │
│    MongoDbContextOptions          Connection, timeout, retry config  │
│    MongoDbConfigurator            One-time BSON bootstrap (static)  │
│                                                                      │
│  Abstractions/                                                       │
│    IMongoEntity<TId>              Entity contract with Version       │
│    MongoEntity<TId>               Base entity with audit fields      │
│    BsonCollectionAttribute        Collection name mapping            │
│    MongoIndexAttribute            Declarative index definitions      │
│                                                                      │
│  Query/                                                              │
│    MongoQuery<T>                  Immutable query representation      │
│    MongoQueryBuilder<T>           Fluent builder                     │
│    SortEntry<T>                   Sort direction + expression       │
│                                                                      │
│  Query/Translators/                                                 │
│    FilterTranslator               Expression → FilterDefinition      │
│    SortTranslator                 Multi-sort → SortDefinition       │
│    ProjectionTranslator           NewExpression → ProjectionDef     │
│    GroupByTranslator              Composite keys → BsonDocument      │
│    HavingTranslator               Post-group filter → $match         │
│    PipelineBuilder                Composable aggregation pipeline    │
│    ExpressionHelper               Unary/Member/New expression unwrap │
│                                                                      │
│  Repositories/                                                       │
│    MongoReadRepository<T>         Session-aware reads, streaming    │
│    MongoWriteRepository<T>        Session-aware writes, optimistic   │
│                                                                      │
│  UnitOfWork/                                                        │
│    IMongoUnitOfWork               Session lifecycle + TX             │
│    MongoUnitOfWork                Transaction coordination           │
│                                                                      │
│  Outbox/ (NEW)                                                       │
│    OutboxMessage                  Entity with IdempotencyKey          │
│    IOutboxRepository              Outbox persistence                 │
│    OutboxDispatcher               Background processor + retry       │
│                                                                      │
│  Concurrency/ (NEW)                                                │
│    IConcurrencyStrategy           Strategy interface                 │
│    FailFastConcurrencyStrategy    Throw on conflict (default)        │
│    ConcurrencyConflictException   Typed concurrency error           │
│                                                                      │
│  Resilience/                                                         │
│    MongoResiliencePolicy          Polly retry + timeout              │
│                                                                      │
│  Indexing/                                                           │
│    IndexInitializer               Startup index creation             │
│                                                                      │
│  Specifications/                                                     │
│    MongoSpecificationEvaluator    Delegates to Query/Translators     │
│    IMongoSpecificationEvaluator   Interface (unchanged)             │
│                                                                      │
│  DependencyInjection.cs          Service registration               │
└─────────────────────────────────────────────────────────────────────┘
                              │
                              ▼
┌─────────────────────────────────────────────────────────────────────┐
│  MongoDB Replica Set (REQUIRED for transactions)                   │
│  - Driver: MongoDB.Driver 3.x                                       │
│  - RetryReads=true, RetryWrites=true                                │
└─────────────────────────────────────────────────────────────────────┘
```

### 2.2 File Map

```
src/Dsr.Architecture.Infrastructure.Persistence.Mongo/

├── Core/
│   ├── MongoDbContext.cs              [REWRITE] — scoped session, no global mutation
│   ├── MongoDbContextOptions.cs       [ADD] — timeout, retry, strict mode
│   └── MongoDbConfigurator.cs         [NEW] — one-time static BSON setup
│
├── Abstractions/
│   ├── IMongoEntity.cs                [REWRITE] — add Version, audit fields
│   ├── MongoEntity.cs                 [REWRITE] — implement Version, CreatedAt, ModifiedAt
│   ├── BsonCollectionAttribute.cs     [KEEP] — existing
│   └── MongoIndexAttribute.cs         [NEW] — declarative indexes
│
├── Query/
│   ├── MongoQuery.cs                  [NEW] — immutable query representation
│   ├── MongoQueryBuilder.cs           [NEW] — fluent builder
│   └── SortEntry.cs                   [NEW] — sort entry struct
│
├── Query/Translators/
│   ├── FilterTranslator.cs           [NEW] — Expression → FilterDefinition
│   ├── SortTranslator.cs             [NEW] — multi-sort support
│   ├── ProjectionTranslator.cs       [NEW] — NewExpression/MemberExpression
│   ├── GroupByTranslator.cs          [NEW] — composite key support
│   ├── HavingTranslator.cs           [NEW] — post-group $match
│   ├── PipelineBuilder.cs            [NEW] — composable pipeline
│   └── ExpressionHelper.cs           [NEW] — expression unwrapping
│
├── Repositories/
│   ├── MongoReadRepository.cs         [REWRITE] — session-aware, streaming
│   ├── MongoWriteRepository.cs        [REWRITE] — session-aware, partial update
│   └── MongoRepository.cs             [DELETE] — redundant wrapper
│
├── UnitOfWork/
│   ├── IMongoUnitOfWork.cs           [NEW] — clean interface
│   ├── ITransactionalMongoUnitOfWork.cs [DELETE] — redundant
│   ├── IUnitOfWork.cs                [KEEP] — existing
│   └── UnitOfWork.cs                 [REWRITE] — constructor injection
│
├── Outbox/
│   ├── OutboxMessage.cs              [NEW] — outbox entity
│   ├── IOutboxRepository.cs         [NEW] — persistence contract
│   ├── MongoOutboxRepository.cs      [NEW] — implementation
│   └── OutboxDispatcher.cs           [NEW] — background processor
│
├── Concurrency/
│   ├── IConcurrencyStrategy.cs       [NEW]
│   ├── FailFastConcurrencyStrategy.cs [NEW]
│   └── ConcurrencyConflictException.cs [NEW]
│
├── Resilience/
│   └── MongoResiliencePolicy.cs       [NEW] — Polly retry
│
├── Indexing/
│   └── IndexInitializer.cs            [NEW] — startup index management
│
├── Specifications/
│   ├── MongoSpecificationEvaluator.cs [REWRITE] — use translators
│   ├── IMongoSpecificationEvaluator.cs [KEEP]
│   ├── MongoAggregationBuilder.cs     [DELETE] — dead code
│   ├── MongoGroupByBuilder.cs         [DELETE] — dead code
│   └── MongoProjectionBuilder.cs      [DELETE] — dead code
│
├── DependencyInjection.cs             [REWRITE]
└── README.md                          [UPDATE]
```

---

## 3. Implementation Phases

### Phase 1: Core Infrastructure (P0 — Critical)

**Files:**
- `Core/MongoDbConfigurator.cs` — NEW
- `Core/MongoDbContext.cs` — REWRITE
- `Core/MongoDbContextOptions.cs` — ADD

**Changes:**
1. **Static BSON Configuration** — Move all `ConventionRegistry.Register()` and `BsonSerializer.RegisterSerializer()` calls to a static class with idempotent initialization
2. **Scoped Session Management** — Context holds session per-request scope, not per-instance
3. **Thread-Safe Initialization** — Double-checked locking pattern

### Phase 2: Entity Model (P0 — Critical)

**Files:**
- `Abstractions/IMongoEntity.cs` — REWRITE
- `Abstractions/MongoEntity.cs` — REWRITE
- `Abstractions/MongoIndexAttribute.cs` — NEW

**Changes:**
1. **Generic TId Support** — `IMongoEntity<TId>` with `TId : IEquatable<TId>`
2. **Version Field** — `int Version` for optimistic concurrency
3. **Audit Fields** — `DateTime CreatedAt`, `DateTime? ModifiedAt`
4. **Index Attribute** — Declarative index definitions for startup initialization

### Phase 3: Query System (P0 — Critical)

**Files:**
- `Query/MongoQuery.cs` — NEW
- `Query/MongoQueryBuilder.cs` — NEW
- `Query/SortEntry.cs` — NEW

**Purpose:** Replace dead `MongoAggregationBuilder` with a composable, correct query system.

**MongoQuery<T> Properties:**
```csharp
public sealed class MongoQuery<T>
{
    public FilterDefinition<T> Filter { get; }
    public IReadOnlyList<SortEntry<T>> Sorts { get; }
    public int? Skip { get; }
    public int? Limit { get; }
    public ProjectionDefinition<T>? Projection { get; }
    public string? IndexHint { get; }
    // Immutable — all modifications via builder
}
```

**MongoQueryBuilder<T> Methods:**
```csharp
public sealed class MongoQueryBuilder<T>
{
    public static MongoQueryBuilder<T> Create();
    public MongoQueryBuilder<T> Where(Expression<Func<T, bool>> predicate);
    public MongoQueryBuilder<T> Or(Expression<Func<T, bool>> predicate);
    public MongoQueryBuilder<T> OrderBy(Expression<Func<T, object>> expr);
    public MongoQueryBuilder<T> OrderByDescending(Expression<Func<T, object>> expr);
    public MongoQueryBuilder<T> ThenBy(Expression<Func<T, object>> expr);
    public MongoQueryBuilder<T> ThenByDescending(Expression<Func<T, object>> expr);
    public MongoQueryBuilder<T> Skip(int count);
    public MongoQueryBuilder<T> Limit(int count);
    public MongoQueryBuilder<T> Project<TProj>(Expression<Func<T, TProj>> projection);
    public MongoQuery<T> Build();
}
```

### Phase 4: Translators (P0 — Critical)

**Files:**
- `Query/Translators/ExpressionHelper.cs` — NEW
- `Query/Translators/FilterTranslator.cs` — NEW
- `Query/Translators/SortTranslator.cs` — NEW
- `Query/Translators/ProjectionTranslator.cs` — NEW
- `Query/Translators/GroupByTranslator.cs` — NEW
- `Query/Translators/HavingTranslator.cs` — NEW
- `Query/Translators/PipelineBuilder.cs` — NEW

**ExpressionHelper.cs:**
```csharp
public static class ExpressionHelper
{
    /// <summary>
    /// Unwraps UnaryExpression (nullable conversion) to get underlying MemberExpression.
    /// Throws NotSupportedException for unsupported expression types.
    /// </summary>
    public static MemberExpression? UnwrapMemberExpression(Expression expression)
    {
        return expression switch
        {
            MemberExpression member => member,
            UnaryExpression unary => UnwrapMemberExpression(unary.Operand),
            LambdaExpression lambda => UnwrapMemberExpression(lambda.Body),
            _ => null
        };
    }

    /// <summary>
    /// Extracts field name from expression, handling UnaryExpression wrappers.
    /// </summary>
    public static string GetFieldName(Expression expression)
    {
        var member = UnwrapMemberExpression(expression);
        if (member is not null)
            return member.Member.Name;

        throw new NotSupportedException(
            $"Expression type '{expression.GetType().Name}' is not supported. " +
            $"Only MemberExpression and UnaryExpression are supported.");
    }

    /// <summary>
    /// Handles NewExpression for anonymous type projections.
    /// Returns (fieldNames, expressions) pairs.
    /// </summary>
    public static IReadOnlyList<(string Name, Expression Expr)> GetNewExpressionMembers(NewExpression newExpr)
    {
        var result = new List<(string, Expression)>();
        for (int i = 0; i < newExpr.Arguments.Count; i++)
        {
            var arg = newExpr.Arguments[i];
            var name = newExpr.Members?[i].Name ?? GetFieldName(arg);
            result.Add((name, arg));
        }
        return result;
    }
}
```

**GroupByTranslator.cs — Critical Fix:**
```csharp
public static class GroupByTranslator
{
    /// <summary>
    /// Translates GroupBy expression to $group stage.
    /// CRITICAL: Uses source field, NOT alias.
    /// </summary>
    public static BsonDocument BuildGroupStage<TId, TAggregate>(
        IAnalyticsSpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var groupId = BuildGroupKey(specification.GroupByExpression);
        var groupDoc = new BsonDocument("_id", groupId);

        // CRITICAL FIX: Use FieldName from expression, NOT Alias
        foreach (var agg in specification.Aggregations)
        {
            var fieldName = ExpressionHelper.GetFieldName(agg.Expression.Body);
            var accumulator = agg.Type switch
            {
                AggregationType.Sum => new BsonDocument("$sum", "$" + fieldName),
                AggregationType.Count => new BsonDocument("$sum", 1),
                AggregationType.Avg => new BsonDocument("$avg", "$" + fieldName),
                AggregationType.Max => new BsonDocument("$max", "$" + fieldName),
                AggregationType.Min => new BsonDocument("$min", "$" + fieldName),
                _ => throw new NotSupportedException($"Aggregation type {agg.Type} is not supported.")
            };
            groupDoc.Add(agg.Alias, accumulator); // Alias is the OUTPUT field name
        }

        return new BsonDocument("$group", groupDoc);
    }

    /// <summary>
    /// Builds group key, supporting composite keys via NewExpression.
    /// </summary>
    private static BsonValue BuildGroupKey(LambdaExpression? expression)
    {
        if (expression is null)
            return BsonNull.Value;

        var body = expression.Body;

        // Handle UnaryExpression (nullable conversion)
        if (body is UnaryExpression unary)
            body = unary.Operand;

        // Single property grouping
        if (body is MemberExpression member)
        {
            return "$" + member.Member.Name;
        }

        // Composite key grouping (anonymous type)
        if (body is NewExpression newExpr)
        {
            var compositeKey = new BsonDocument();
            var members = ExpressionHelper.GetNewExpressionMembers(newExpr);
            foreach (var (name, _) in members)
            {
                compositeKey.Add(name, "$" + name);
            }
            return compositeKey;
        }

        throw new NotSupportedException(
            $"GroupBy expression type '{body.GetType().Name}' is not supported. " +
            "Use a single property or anonymous type new {{ x.A, x.B }}.");
    }
}
```

**HavingTranslator.cs — Critical Fix:**
```csharp
public static class HavingTranslator
{
    /// <summary>
    /// CRITICAL FIX: Actually translate Having expression to post-group $match.
    /// </summary>
    public static BsonDocument BuildHavingStage<TId, TAggregate>(
        IAnalyticsSpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (specification.HavingExpression is null)
            return new BsonDocument("$match", new BsonDocument());

        // Translate expression to filter on grouped fields
        // Having works on aggregation aliases (output fields)
        var filter = TranslateHavingFilter(specification.HavingExpression, specification.Aggregations);
        return new BsonDocument("$match", filter);
    }

    private static BsonDocument TranslateHavingFilter(
        LambdaExpression having,
        IEnumerable<AggregationDefinition> aggregations)
    {
        // Having expressions reference the output of aggregations
        // Example: x => x.TotalSales > 1000
        // Must become: { "TotalSales": { "$gt": 1000 } }

        var body = having.Body;
        if (body is BinaryExpression binary)
        {
            var left = binary.Left as MemberExpression;
            var right = ExtractConstantValue(binary.Right);

            if (left is null)
                throw new NotSupportedException("Having expression must compare a field to a constant.");

            var fieldName = left.Member.Name;
            var op = binary.NodeType switch
            {
                ExpressionType.GreaterThan => "$gt",
                ExpressionType.GreaterThanOrEqual => "$gte",
                ExpressionType.LessThan => "$lt",
                ExpressionType.LessThanOrEqual => "$lte",
                ExpressionType.Equal => "$eq",
                ExpressionType.NotEqual => "$ne",
                _ => throw new NotSupportedException($"Operator {binary.NodeType} not supported in Having.")
            };

            return new BsonDocument(fieldName, new BsonDocument(op, BsonValue.Create(right)));
        }

        throw new NotSupportedException(
            $"Having expression '{body}' is not supported. " +
            "Use comparison expressions like x => x.Sum > 100.");
    }

    private static object? ExtractConstantValue(Expression expression)
    {
        if (expression is ConstantExpression constant)
            return constant.Value;

        // Handle conversions
        if (expression is UnaryExpression unary && unary.NodeType == ExpressionType.Convert)
            return ExtractConstantValue(unary.Operand);

        throw new NotSupportedException("Having expression right side must be a constant value.");
    }
}
```

**PipelineBuilder.cs:**
```csharp
public static class PipelineBuilder
{
    /// <summary>
    /// CORRECT PIPELINE ORDER:
    /// 1. $match (filter)
    /// 2. $group (grouping)
    /// 3. $match (having) — CRITICAL: AFTER group
    /// 4. $project (projection)
    /// 5. $sort (sorting)
    /// 6. $skip
    /// 7. $limit
    /// </summary>
    public static List<BsonDocument> BuildAnalyticsPipeline<TId, TAggregate>(
        IMongoCollection<TAggregate> collection,
        IAnalyticsSpecification<TId, TAggregate> specification,
        FilterDefinition<TAggregate> filter)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var pipeline = new List<BsonDocument>();

        // 1. $match — initial filter
        if (filter != Builders<TAggregate>.Filter.Empty)
            pipeline.Add(new BsonDocument("$match", filter.ToBsonDocument()));

        // 2. $group — grouping and aggregations
        if (specification.GroupByExpression is not null || specification.Aggregations.Any())
            pipeline.Add(GroupByTranslator.BuildGroupStage(specification));

        // 3. $match — HAVING (CRITICAL: after $group)
        if (specification.HavingExpression is not null)
            pipeline.Add(HavingTranslator.BuildHavingStage(specification));

        // 4. $project — projection
        if (specification.Projection is not null)
            pipeline.Add(ProjectionTranslator.BuildProjectStage(specification));

        // 5. $sort — sorting
        if (specification.OrderByExpression is not null || specification.OrderByDescendingExpression is not null)
            pipeline.Add(SortTranslator.BuildSortStage(specification));

        // 6. $skip
        if (specification.Skip.HasValue)
            pipeline.Add(new BsonDocument("$skip", specification.Skip.Value));

        // 7. $limit
        if (specification.Take.HasValue)
            pipeline.Add(new BsonDocument("$limit", specification.Take.Value));

        return pipeline;
    }
}
```

### Phase 5: Repository Rewrite (P0 — Critical)

**Files:**
- `Repositories/MongoReadRepository.cs` — REWRITE
- `Repositories/MongoWriteRepository.cs` — REWRITE

**Critical Fixes:**

**MongoWriteRepository.cs — Session Propagation:**
```csharp
public async Task<Result<TAggregate>> AddAsync(
    TAggregate aggregate,
    CancellationToken cancellationToken = default)
{
    return await this.Try(async () =>
    {
        // CRITICAL: Use session if active
        if (Context.Session is not null && Context.Session.IsInTransaction)
        {
            await Collection.InsertOneAsync(Context.Session, aggregate, cancellationToken: cancellationToken);
        }
        else
        {
            await Collection.InsertOneAsync(aggregate, cancellationToken: cancellationToken);
        }

        // Update audit fields
        if (aggregate is IMongoEntity<ObjectId> mongoEntity)
        {
            mongoEntity.CreatedAt = DateTime.UtcNow;
        }

        return new Result<TAggregate>(aggregate);
    })
    .Catch(HandleError)
    .Apply();
}

public async Task<Result<TAggregate>> UpdateAsync(
    TAggregate aggregate,
    CancellationToken cancellationToken = default)
{
    return await this.Try(async () =>
    {
        // CRITICAL FIX: Use $set for partial update, NOT ReplaceOneAsync
        var filter = BuildOptimisticFilter(aggregate);
        var update = BuildPartialUpdate(aggregate);

        ReplaceOneResult result;
        if (Context.Session is not null && Context.Session.IsInTransaction)
        {
            result = await Collection.UpdateOneAsync(Context.Session, filter, update, cancellationToken: cancellationToken);
        }
        else
        {
            result = await Collection.UpdateOneAsync(filter, update, cancellationToken: cancellationToken);
        }

        if (result.MatchedCount == 0)
            throw new ConcurrencyConflictException($"Entity with ID {aggregate.Id} was modified by another process.");

        return new Result<TAggregate>(aggregate);
    })
    .Catch(HandleError)
    .Apply();
}

/// <summary>
/// CRITICAL: Build filter with version check for optimistic concurrency.
/// </summary>
private FilterDefinition<TAggregate> BuildOptimisticFilter(TAggregate aggregate)
{
    var builder = Builders<TAggregate>.Filter;
    var filter = builder.Eq(e => e.Id, aggregate.Id);

    if (aggregate is IMongoEntity<ObjectId> { Version: > 0 } mongoEntity)
    {
        filter &= builder.Eq(e => ((IMongoEntity<ObjectId>)e).Version, mongoEntity.Version);
    }

    return filter;
}

/// <summary>
/// CRITICAL: Use $set for partial updates, increment version.
/// </summary>
private UpdateDefinition<TAggregate> BuildPartialUpdate(TAggregate aggregate)
{
    var update = Builders<TAggregate>.Update
        .Inc(e => ((IMongoEntity<ObjectId>)e).Version, 1)
        .Set(e => ((IMongoEntity<ObjectId>)e).ModifiedAt, DateTime.UtcNow);

    // Use reflection or convention to build partial update
    // This is a simplified version — production would use delta tracking
    return update;
}
```

**MongoReadRepository.cs — Optimized AnyAsync:**
```csharp
public async Task<Result<bool>> AnyAsync(
    ISpecification<TId, TAggregate> specification,
    CancellationToken cancellationToken = default)
{
    return await this.Try(async () =>
    {
        var filter = Evaluator.BuildFilter(specification);

        // CRITICAL FIX: Use Find + Limit(1), NOT CountDocumentsAsync
        var cursor = await Collection.Find(filter)
            .Limit(1)
            .ToListAsync(cancellationToken);

        return new Result<bool>(cursor.Count > 0);
    })
    .Catch(HandleError)
    .Apply();
}
```

### Phase 6: UnitOfWork Rewrite (P1 — High)

**Files:**
- `UnitOfWork/IMongoUnitOfWork.cs` — NEW
- `UnitOfWork/UnitOfWork.cs` — REWRITE

**Critical Fixes:**
```csharp
public class MongoUnitOfWork<TContext> : IMongoUnitOfWork, IDisposable
    where TContext : MongoDbContext
{
    private readonly TContext _context;
    private IClientSessionHandle? _session;
    private bool _disposed;

    // CRITICAL: Constructor injection, NOT service locator
    public MongoUnitOfWork(TContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public TContext Context => _context;

    public async Task BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (_session is not null && _session.IsInTransaction)
            throw new InvalidOperationException("Transaction already in progress.");

        _session = await _context.Client.StartSessionAsync(cancellationToken: cancellationToken);
        _session.StartTransaction();
    }

    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        if (_session is null || !_session.IsInTransaction)
            throw new InvalidOperationException("No transaction in progress.");

        await _session.CommitTransactionAsync(cancellationToken);
    }

    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        if (_session is null || !_session.IsInTransaction)
            return;

        await _session.AbortTransactionAsync(cancellationToken);
    }

    public IClientSessionHandle? Session => _session;

    public void Dispose()
    {
        if (_disposed) return;
        _session?.Dispose();
        _disposed = true;
    }
}
```

### Phase 7: Outbox Pattern (P1 — High)

**Files:**
- `Outbox/OutboxMessage.cs` — NEW
- `Outbox/IOutboxRepository.cs` — NEW
- `Outbox/MongoOutboxRepository.cs` — NEW
- `Outbox/OutboxDispatcher.cs` — NEW

**OutboxMessage.cs:**
```csharp
public class OutboxMessage : IMongoEntity<ObjectId>
{
    public ObjectId Id { get; set; }
    public int Version { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ModifiedAt { get; set; }

    // Message data
    public string MessageType { get; set; } = string.Empty;
    public string Payload { get; set; } = string.Empty;

    // Idempotency
    public string IdempotencyKey { get; set; } = string.Empty;

    // Processing state
    public OutboxMessageStatus Status { get; set; } = OutboxMessageStatus.Pending;
    public int RetryCount { get; set; }
    public DateTime? LastAttemptAt { get; set; }
    public string? LastError { get; set; }

    // Metadata
    public string? CorrelationId { get; set; }
    public string? AggregateId { get; set; }
    public string? AggregateType { get; set; }
}

public enum OutboxMessageStatus
{
    Pending,
    InProgress,
    Completed,
    Failed,
    DeadLetter
}
```

### Phase 8: Concurrency Control (P1 — High)

**Files:**
- `Concurrency/IConcurrencyStrategy.cs` — NEW
- `Concurrency/FailFastConcurrencyStrategy.cs` — NEW
- `Concurrency/ConcurrencyConflictException.cs` — NEW

**IConcurrencyStrategy.cs:**
```csharp
public interface IConcurrencyStrategy
{
    Task ResolveConflictAsync<TId, TAggregate>(
        TAggregate current,
        TAggregate proposed,
        CancellationToken cancellationToken = default)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;
}

public class FailFastConcurrencyStrategy : IConcurrencyStrategy
{
    public Task ResolveConflictAsync<TId, TAggregate>(
        TAggregate current,
        TAggregate proposed,
        CancellationToken cancellationToken = default)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        throw new ConcurrencyConflictException(
            $"Concurrency conflict detected for {typeof(TAggregate).Name} with ID {current.Id}. " +
            "The entity was modified by another process.");
    }
}
```

### Phase 9: Resilience (P2 — Medium)

**Files:**
- `Resilience/MongoResiliencePolicy.cs` — NEW

```csharp
public static class MongoResiliencePolicy
{
    public static IAsyncPolicy CreateRetryPolicy(int retryCount = 3, int initialDelayMs = 100)
    {
        return Policy
            .Handle<MongoConnectionException>()
            .Or<TimeoutException>()
            .Or<MongoCommandException>(ex => ex.Code == 112) // Write conflict
            .WaitAndRetryAsync(
                retryCount,
                retryAttempt => TimeSpan.FromMilliseconds(initialDelayMs * Math.Pow(2, retryAttempt)),
                onRetry: (exception, delay, retryCount, context) =>
                {
                    // Log retry attempt
                    context.TryGetLogger(out var logger);
                    logger?.LogWarning(exception,
                        "MongoDB operation failed, retrying in {Delay}ms (attempt {RetryCount})",
                        delay.TotalMilliseconds, retryCount);
                });
    }
}
```

### Phase 10: Index Management (P2 — Medium)

**Files:**
- `Abstractions/MongoIndexAttribute.cs` — NEW
- `Indexing/IndexInitializer.cs` — NEW

```csharp
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public class MongoIndexAttribute : Attribute
{
    public string[] Fields { get; }
    public bool Unique { get; set; }
    public bool Sparse { get; set; }
    public string? Name { get; set; }
    public int ExpireAfterSeconds { get; set; } = -1; // TTL index

    public MongoIndexAttribute(params string[] fields)
    {
        Fields = fields;
    }
}
```

### Phase 11: Dead Code Removal (P0 — Critical)

**DELETE these files:**
- `Specifications/MongoAggregationBuilder.cs` — 217 lines of dead code
- `Specifications/MongoGroupByBuilder.cs` — 59 lines of dead code
- `Specifications/MongoProjectionBuilder.cs` — 106 lines of dead code
- `ITransactionalMongoUnitOfWork.cs` — redundant interface
- `MongoRepository.cs` — delegation-only wrapper

### Phase 12: Specification Evaluator Rewrite (P0 — Critical)

**Files:**
- `Specifications/MongoSpecificationEvaluator.cs` — REWRITE

**Changes:**
1. Delegate aggregation building to `PipelineBuilder`
2. Use `GroupByTranslator` with field fix
3. Use `HavingTranslator` with actual implementation
4. Remove all duplicate code

---

## 4. Critical Bug Fixes Summary

| Bug | File | Line | Fix |
|-----|------|------|-----|
| Alias as field | `MongoSpecificationEvaluator.cs` | 264-269 | Use `ExpressionHelper.GetFieldName()` instead of `Alias` |
| Having no-op | `MongoSpecificationEvaluator.cs` | 306 | Implement `HavingTranslator.BuildHavingStage()` |
| Global mutation | `MongoDbContext.cs` | 61-72 | Move to `MongoDbConfigurator.EnsureConfigured()` |
| No session propagation | `MongoWriteRepository.cs` | 112,133,156 | Check `Context.Session?.IsInTransaction` before operations |
| Replace instead of $set | `MongoWriteRepository.cs` | 156 | Use `UpdateOneAsync` with `$set` |
| CountDocuments for Any | `MongoReadRepository.cs` | 269 | Use `Find().Limit(1).Any()` |
| Composite key failure | `MongoSpecificationEvaluator.cs` | 283-292 | Handle `NewExpression` in `BuildGroupKey` |

---

## 5. Testing Requirements

### Unit Tests

**Translators:**
```csharp
// GroupByTranslatorTests.cs
[Fact]
public void BuildGroupStage_ShouldUseSourceField_NotAlias()
{
    // Arrange: spec with Alias = "TotalSales", Expression = x => x.Amount
    // Act: BuildGroupStage
    // Assert: accumulator["$sum"] == "$Amount" (NOT "$TotalSales")
}

[Fact]
public void BuildGroupKey_ShouldHandleCompositeKeys()
{
    // Arrange: GroupBy = x => new { x.Category, x.Region }
    // Act: BuildGroupKey
    // Assert: Returns { Category: "$Category", Region: "$Region" }
}

// HavingTranslatorTests.cs
[Fact]
public void BuildHavingStage_ShouldTranslateComparisonExpression()
{
    // Arrange: Having = x => x.TotalSales > 1000
    // Act: BuildHavingStage
    // Assert: $match: { TotalSales: { $gt: 1000 } }
}
```

### Integration Tests

```csharp
// MongoWriteRepositoryTests.cs
[Fact]
public async Task UpdateAsync_ShouldThrowConcurrencyConflictException_WhenVersionMismatch()
{
    // Arrange: Create entity, simulate concurrent update
    // Act: Update with stale version
    // Assert: ConcurrencyConflictException thrown
}

[Fact]
public async Task AddAsync_ShouldUseActiveSession_WhenTransactionInProgress()
{
    // Arrange: Start transaction
    // Act: Add entity
    // Assert: Session.IsInTransaction == true, entity inserted in transaction
}
```

---

## 6. Migration Guide

### Breaking Changes

1. **`IMongoEntity` now requires `Version` field** — All entities must implement `Version`, `CreatedAt`, `ModifiedAt`
2. **`MongoWriteRepository.UpdateAsync` uses partial update** — No longer full document replacement
3. **`AnyAsync` optimized** — Returns immediately on first match, may have different timing
4. **`Having` now works** — Queries with Having will return different results (previously silent no-op)
5. **Composite GroupBy keys now work** — Results may change for multi-field groupings

### Migration Steps

1. Add `Version` property to all `MongoEntity`-derived classes
2. Add `[BsonElement("version")]` and `[BsonElement("createdAt")]` attributes if using different naming
3. Update tests to account for `Having` clause behavior
4. Review aggregation queries that use aliases — field names must match expressions

---

## 7. Dependency Injection

```csharp
public static class MongoDependencyInjection
{
    public static IServiceCollection AddMongoPersistence<TContext>(
        this IServiceCollection services,
        Action<MongoDbContextOptions> configure)
        where TContext : MongoDbContext
    {
        // One-time BSON configuration
        MongoDbConfigurator.EnsureConfigured();

        // Options
        services.Configure<MongoDbContextOptions>(configure);

        // Context (scoped)
        services.AddScoped<TContext>();

        // Unit of Work (scoped)
        services.AddScoped<IMongoUnitOfWork, MongoUnitOfWork<TContext>>();

        // Repositories (scoped)
        services.AddScoped(typeof(MongoReadRepository<,,>));
        services.AddScoped(typeof(MongoWriteRepository<,,>));

        // Concurrency (singleton)
        services.AddSingleton<IConcurrencyStrategy, FailFastConcurrencyStrategy>();

        // Outbox (singleton)
        services.AddSingleton<IOutboxDispatcher, OutboxDispatcher>();
        services.AddScoped<IOutboxRepository, MongoOutboxRepository<TContext>>();

        // Index initialization (hosted service)
        services.AddHostedService<IndexInitializer<TContext>>();

        return services;
    }
}
```

---

## 8. Summary of Changes

| Category | Action | Lines Added | Lines Removed |
|----------|--------|-------------|---------------|
| Core Infrastructure | Rewrite | 150 | 80 |
| Entity Model | Rewrite | 80 | 40 |
| Query System | New | 400 | 0 |
| Translators | New | 500 | 0 |
| Repositories | Rewrite | 250 | 200 |
| UnitOfWork | Rewrite | 100 | 60 |
| Outbox | New | 200 | 0 |
| Concurrency | New | 100 | 0 |
| Resilience | New | 80 | 0 |
| Indexing | New | 60 | 0 |
| Dead Code | Delete | 0 | 382 |
| **Total** | | **~1,920** | **~762** |

**Net Change:** +1,158 lines (but 382 lines of dead code removed)

---

## 9. Acceptance Criteria

The implementation is complete when:

- [ ] All critical bugs fixed (alias, having, global mutation, session, update, any, composite keys)
- [ ] `MongoQuery<T>` and `MongoQueryBuilder<T>` fully implemented
- [ ] All translators implemented with correct expression handling
- [ ] Optimistic concurrency working with `Version` field
- [ ] Outbox pattern implemented and tested
- [ ] Session propagation working in write operations
- [ ] Unit tests pass for all translators
- [ ] Integration tests pass for concurrency, transactions, outbox
- [ ] Dead code removed
- [ ] Documentation updated

---

**END OF PLAN**