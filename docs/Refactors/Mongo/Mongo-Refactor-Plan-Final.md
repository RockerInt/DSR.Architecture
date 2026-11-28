# Dsr.Architecture.Infrastructure.Persistence.Mongo — FINAL Architecture (vFinal)

| Field | Value |
|-------|-------|
| **Date** | 2026-04-07 |
| **Status** | FINAL — Platform-Grade Production Architecture |
| **Scope** | Complete redesign around MongoQuery abstraction layer |
| **Incorporates** | AuditReport.md, Plans 1-6, existing codebase realities |
| **Supersedes** | All prior plans (v1-v6) |

---

## 1. Executive Summary

Plans v1-v6 progressively improved the Mongo persistence layer but all shared the same architectural constraint: **query logic was trapped inside the Specification evaluator or scattered across repositories**. The specification evaluator (`MongoSpecificationEvaluator`) had dual personality — it executed LINQ-based queries for `ISpecification` and manually constructed BsonDocument pipelines for `IAnalyticsSpecification`, with incomplete Having support, naive group key extraction, and no extensibility story.

This final plan introduces **`MongoQuery<T>`** — a first-class, composable, provider-agnostic query definition that sits between the domain and the execution layer. Specifications become **one possible input** to `MongoQuery<T>`, not the only one. The translation/execution pipeline becomes composable, testable, and extensible.

### What This Plan Delivers

| Capability | Prior State | Final State |
|-----------|------------|-------------|
| Query abstraction | Specification-only | `MongoQuery<T>` + fluent builder |
| Query composition | Manual LINQ on IQueryable | Dynamic stage translator pipeline |
| Having (post-group filter) | Stub — returns empty `$match` | Full implementation via HavingTranslator |
| Specification usage | Direct execution | Convertible to `MongoQuery<T>` |
| UnitOfWork lifecycle | Implicit session management | Explicit `Begin/Commit/Rollback` |
| Concurrency control | None (full document replace) | Optimistic concurrency via Version compare-and-swap |
| Outbox pattern | Absent | Integrated with transactional commit |
| Repository purity | Contains query logic | Delegates entirely to QueryExecutor |
| Streaming | Absent | `IAsyncEnumerable<T>` support |
| Resilience | Absent | Polly-based retry + timeout |

---

## 2. Architecture Overview

### 2.1 Layer Diagram

```
APPLICATION LAYER
  - Command/Query Handlers
  - ISpecification / IAnalyticsSpecification (Domain)
                      │
                      ▼
MONGO PERSISTENCE LAYER

  ┌── QUERY LAYER (NEW) ──────────────────────────────────┐
  │  IMongoQuery<T> / MongoQuery<T>                       │
  │  - Fluent builder API                                 │
  │  - Immutable query descriptor                         │
  │  - Independent of Specification                       │
  │  - MongoQuery.FromSpecification(spec) adapter         │
  └────────────────────────┬──────────────────────────────┘
                           │
  ┌── TRANSLATION LAYER (NEW) ────────────────────────────┐
  │  IStageTranslator<T>                                  │
  │  ├── FilterTranslator                                 │
  │  ├── SortTranslator                                   │
  │  ├── GroupTranslator                                  │
  │  ├── HavingTranslator  (was stub)                     │
  │  ├── ProjectionTranslator                             │
  │  └── PaginationTranslator                             │
  └────────────────────────┬──────────────────────────────┘
                           │
  ┌── EXECUTION LAYER (NEW) ──────────────────────────────┐
  │  IMongoQueryExecutor                                  │
  │  - ExecuteAsync<T> (List)                             │
  │  - ExecuteScalarAsync<T>                              │
  │  - ExecuteStreamingAsync (IAsyncEnumerable)           │
  │  - ExecuteFirstAsync                                  │
  │  - ExecuteCountAsync                                  │
  │  - Polly retry + timeout                              │
  └────────────────────────┬──────────────────────────────┘
                           │
  ┌── REPOSITORY LAYER (Refined) ─────────────────────────┐
  │  ┌────────────────┐  ┌──────────────────────────────┐ │
  │  │MongoReadRepo   │  │MongoWriteRepo                │ │
  │  │- Delegates to  │  │- Delegates to                │ │
  │  │  QueryExecutor │  │  QueryExecutor               │ │
  │  │- No query logic│  │- Concurrency control         │ │
  │  │                │  │- Outbox integration          │ │
  │  └────────────────┘  └──────────────────────────────┘ │
  └───────────────────────────────────────────────────────┘

  ┌── CROSS-CUTTING ──────────────────────────────────────┐
  │  - UnitOfWork (session-aware, explicit lifecycle)     │
  │  - OutboxStore (transactional)                        │
  │  - MongoOptions (IOptions, validation)                │
  │  - Structured logging                                 │
  └───────────────────────────────────────────────────────┘
```

### 2.2 Folder Structure

```
src/Dsr.Architecture.Infrastructure.Persistence.Mongo/
│
├── Core/
│   ├── MongoDbContext.cs              # Refactored (see Section 8)
│   ├── MongoDbContextOptions.cs       # Extended with options (see Section 10)
│   └── MongoEntity.cs                 # Extended with Version mapping
│
├── Query/                              # NEW — Query Abstraction Layer
│   ├── IMongoQuery.cs                 # Interface
│   ├── MongoQuery.cs                  # Fluent builder implementation
│   ├── MongoQueryType.cs              # Enum: Find / Aggregate
│   └── MongoQueryResult.cs            # Typed result container
│
├── Translators/                        # NEW — Composable Stage Translators
│   ├── IStageTranslator.cs            # Interface
│   ├── FilterTranslator.cs
│   ├── SortTranslator.cs
│   ├── GroupTranslator.cs
│   ├── HavingTranslator.cs
│   ├── ProjectionTranslator.cs
│   └── PaginationTranslator.cs
│
├── Execution/                          # NEW — Query Executor
│   ├── IMongoQueryExecutor.cs         # Interface
│   ├── MongoQueryExecutor.cs          # Implementation
│   └── MongoQueryOptions.cs           # Execution options
│
├── Specifications/                     # REFINED — Adapter for existing specs
│   ├── MongoSpecificationAdapter.cs   # Spec → MongoQuery converter
│   ├── MongoSpecificationEvaluator.cs # Kept for backward compat, delegates to adapter+executor
│   └── [existing builders kept as internal helpers]
│
├── Repositories/                       # REFINED — Delegates to executor
│   ├── MongoReadRepository.cs
│   ├── MongoWriteRepository.cs
│   └── MongoRepository.cs
│
├── UnitOfWork/                         # REFINED — Explicit lifecycle
│   ├── UnitOfWork.cs
│   └── ITransactionalMongoUnitOfWork.cs
│
├── Concurrency/                        # NEW
│   ├── ConcurrencyException.cs        # Thrown on version conflict
│   └── ConcurrencyHelper.cs           # Static helpers for filter + update
│
├── Outbox/                             # NEW
│   ├── OutboxMessage.cs               # Entity
│   ├── IOutboxStore.cs                # Interface
│   └── OutboxStore.cs                 # Implementation
│
├── Resilience/                         # NEW
│   ├── MongoResiliencePipeline.cs     # Polly integration
│   └── MongoRetryOptions.cs           # Configuration
│
├── DependencyInjection.cs              # Updated registrations
└── README.md                           # Updated documentation
```

---

## 3. Core Interfaces

### 3.1 IMongoQuery<T>

```csharp
/// <summary>
/// Represents a composable, immutable MongoDB query definition.
/// Independent of the Specification pattern — can be built fluently
/// or adapted from an existing ISpecification.
/// </summary>
public interface IMongoQuery<T>
{
    /// <summary>
    /// Gets the query type: Find (filter-based) or Aggregate (pipeline-based).
    /// Determined by presence of GroupBy or Having stages.
    /// </summary>
    MongoQueryType QueryType { get; }

    /// <summary>
    /// Gets the filter expression.
    /// </summary>
    Expression<Func<T, bool>>? Filter { get; }

    /// <summary>
    /// Gets the sort descriptors, in order.
    /// </summary>
    IReadOnlyList<SortDescriptor<T>> SortDescriptors { get; }

    /// <summary>
    /// Gets the grouping definition (implies Aggregate query type).
    /// </summary>
    GroupDefinition<T>? GroupDefinition { get; }

    /// <summary>
    /// Gets the having expression — post-group filtering.
    /// </summary>
    Expression<Func<dynamic, bool>>? Having { get; }

    /// <summary>
    /// Gets the projection expression.
    /// </summary>
    LambdaExpression? Projection { get; }

    /// <summary>
    /// Gets the number of records to skip.
    /// </summary>
    int? SkipCount { get; }

    /// <summary>
    /// Gets the maximum number of records to return.
    /// </summary>
    int? TakeCount { get; }

    /// <summary>
    /// Creates a new query with the specified filter applied.
    /// </summary>
    IMongoQuery<T> Where(Expression<Func<T, bool>> predicate);

    /// <summary>
    /// Creates a new query ascending sort on the specified key.
    /// </summary>
    IMongoQuery<T> OrderBy<TKey>(Expression<Func<T, TKey>> keySelector);

    /// <summary>
    /// Creates a new query descending sort on the specified key.
    /// </summary>
    IMongoQuery<T> OrderByDescending<TKey>(Expression<Func<T, TKey>> keySelector);

    /// <summary>
    /// Creates a new query with a grouping definition.
    /// </summary>
    IMongoQuery<T> GroupBy<TKey>(
        Expression<Func<T, TKey>> keySelector,
        params AggregationDescriptor<T>[] aggregations);

    /// <summary>
    /// Creates a new query with post-group filtering.
    /// </summary>
    IMongoQuery<T> Having(Expression<Func<dynamic, bool>> predicate);

    /// <summary>
    /// Creates a new query with a projection.
    /// </summary>
    IMongoQuery<TProjected> Select<TProjected>(Expression<Func<T, TProjected>> projection);

    /// <summary>
    /// Creates a new query with pagination.
    /// </summary>
    IMongoQuery<T> Paginate(int skip, int take);
}
```

### 3.2 Supporting Types for IMongoQuery

```csharp
/// <summary>
/// Describes a single sort operation.
/// </summary>
public sealed record SortDescriptor<T>(LambdaExpression KeySelector, SortDirection Direction);

/// <summary>
/// Sort direction.
/// </summary>
public enum SortDirection { Ascending = 1, Descending = -1 }

/// <summary>
/// Describes a grouping operation with optional aggregations.
/// </summary>
public sealed record GroupDefinition<T>(
    LambdaExpression KeySelector,
    IReadOnlyList<AggregationDescriptor<T>> Aggregations);

/// <summary>
/// Describes a single aggregation (sum, count, avg, etc.).
/// </summary>
public sealed record AggregationDescriptor<T>(
    AggregationType Type,
    LambdaExpression FieldSelector,
    string Alias);

/// <summary>
/// Aggregation types supported in Mongo queries.
/// </summary>
public enum AggregationType { Sum, Count, Avg, Min, Max }

/// <summary>
/// Query execution type — determines driver API used.
/// </summary>
public enum MongoQueryType { Find, Aggregate }
```

### 3.3 IMongoQueryExecutor

```csharp
/// <summary>
/// Executes MongoQuery instances against MongoDB collections.
/// Translates query descriptors into MongoDB pipelines and runs them.
/// </summary>
public interface IMongoQueryExecutor
{
    /// <summary>
    /// Executes a query and returns all matching results as a list.
    /// </summary>
    Task<List<TResult>> ExecuteAsync<TResult>(
        IMongoCollection<TResult> collection,
        IMongoQuery<TResult> query,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes a query with projection and returns matching results.
    /// </summary>
    Task<List<TProjected>> ExecuteAsync<TResult, TProjected>(
        IMongoCollection<TResult> collection,
        IMongoQuery<TResult> query,
        IMongoQuery<TProjected> projectedQuery,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes a query and streams results via IAsyncEnumerable.
    /// </summary>
    IAsyncEnumerable<TResult> ExecuteStreaming<TResult>(
        IMongoCollection<TResult> collection,
        IMongoQuery<TResult> query,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes a query and returns the first matching result.
    /// </summary>
    Task<TResult?> ExecuteFirstAsync<TResult>(
        IMongoCollection<TResult> collection,
        IMongoQuery<TResult> query,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes a query and returns a scalar count of matching results.
    /// </summary>
    Task<long> ExecuteCountAsync<TResult>(
        IMongoCollection<TResult> collection,
        IMongoQuery<TResult> query,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks if any result matches the query (optimized via Limit(1)).
    /// </summary>
    Task<bool> ExecuteExistsAsync<TResult>(
        IMongoCollection<TResult> collection,
        IMongoQuery<TResult> query,
        CancellationToken cancellationToken = default);
}
```

### 3.4 IStageTranslator

```csharp
/// <summary>
/// Translates a portion of an IMongoQuery into MongoDB pipeline stages.
/// Each translator is responsible for a single stage type.
/// </summary>
public interface IStageTranslator<T>
{
    /// <summary>
    /// Translates the query portion this translator handles into pipeline stages.
    /// Returns an empty list if the query has no data for this stage.
    /// </summary>
    IReadOnlyList<BsonDocument> Translate(IMongoQuery<T> query);
}
```

### 3.5 IOutboxStore

```csharp
/// <summary>
/// Manages outbox messages transactionally with aggregate persistence.
/// </summary>
public interface IOutboxStore
{
    /// <summary>
    /// Enqueues messages to be published after the transaction commits.
    /// Messages are written to the same MongoDB session as the aggregate changes.
    /// </summary>
    Task EnqueueAsync(
        IEnumerable<OutboxMessage> messages,
        IClientSessionHandle session,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves messages ready for publishing (Status = Pending, CreatedAt < threshold).
    /// </summary>
    Task<IReadOnlyList<OutboxMessage>> GetPendingAsync(
        int maxBatchSize,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a message as published.
    /// </summary>
    Task MarkPublishedAsync(
        string messageId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a message as failed after exceeding retries.
    /// </summary>
    Task MarkFailedAsync(
        string messageId,
        string errorMessage,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Increments the retry count for a message.
    /// </summary>
    Task IncrementRetryAsync(
        string messageId,
        CancellationToken cancellationToken = default);
}
```

### 3.6 Refined UnitOfWork Contract

The existing `IUnitOfWork`, `ITransactionalUnitOfWork` in `Persistence.Abstractions` remain unchanged to avoid breaking consumers. The Mongo layer adds explicit lifecycle methods:

```csharp
/// <summary>
/// Extended unit of work for MongoDB with explicit transaction lifecycle.
/// Implements ITransactionalMongoUnitOfWork for backward compatibility.
/// </summary>
public interface IMongoUnitOfWork<TContext> : ITransactionalMongoUnitOfWork
    where TContext : MongoDbContext
{
    /// <summary>
    /// Explicitly begins a transaction. Must be called before CommitAsync.
    /// </summary>
    Task BeginTransactionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Commits the active transaction.
    /// Throws if no transaction is active.
    /// </summary>
    Task CommitAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Rolls back the active transaction.
    /// No-op if no transaction is active.
    /// </summary>
    Task RollbackAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the active session, if any.
    /// Repositories use this to pass session context to collection operations.
    /// </summary>
    IClientSessionHandle? ActiveSession { get; }

    /// <summary>
    /// Registers an outbox message to be persisted with the current transaction.
    /// </summary>
    void RegisterOutboxMessage(OutboxMessage message);

    /// <summary>
    /// Gets registered outbox messages for this unit of work.
    /// </summary>
    IReadOnlyList<OutboxMessage> GetPendingOutboxMessages();
}
```

### 3.7 Concurrency Exception

```csharp
/// <summary>
/// Thrown when an optimistic concurrency conflict is detected.
/// </summary>
public class ConcurrencyException : Exception
{
    public string AggregateType { get; }
    public object AggregateId { get; }
    public int ExpectedVersion { get; }
    public int ActualVersion { get; }

    public ConcurrencyException(string aggregateType, object aggregateId, int expectedVersion, int actualVersion)
        : base($"Concurrency conflict on {aggregateType} '{aggregateId}': expected version {expectedVersion}, actual {actualVersion}")
    {
        AggregateType = aggregateType;
        AggregateId = aggregateId;
        ExpectedVersion = expectedVersion;
        ActualVersion = actualVersion;
    }
}
```

### 3.8 BsonCollection Attribute

```csharp
[AttributeUsage(AttributeTargets.Class)]
public sealed class BsonCollectionAttribute : Attribute
{
    public string CollectionName { get; }
    public BsonCollectionAttribute(string collectionName) => CollectionName = collectionName;
}
```

### 3.9 OutboxMessage Entity

```csharp
[BsonCollection("outbox_messages")]
public class OutboxMessage : MongoEntity
{
    public OutboxMessage() : base(null) { }

    public OutboxMessage(string eventType, string aggregateType, string aggregateId, string payload, string? idempotencyKey = null)
        : base(null)
    {
        EventType = eventType;
        AggregateType = aggregateType;
        AggregateId = aggregateId;
        Payload = payload;
        IdempotencyKey = idempotencyKey ?? Guid.NewGuid().ToString("N");
        Status = OutboxMessageStatus.Pending;
        RetryCount = 0;
        CreatedAt = DateTime.UtcNow;
    }

    public string EventType { get; set; } = string.Empty;
    public string AggregateType { get; set; } = string.Empty;
    public string AggregateId { get; set; } = string.Empty;
    public string Payload { get; set; } = string.Empty;
    public string IdempotencyKey { get; set; } = string.Empty;
    public OutboxMessageStatus Status { get; set; }
    public int RetryCount { get; set; }
    public int MaxRetries { get; set; } = 3;
    public DateTime CreatedAt { get; set; }
    public DateTime? LastAttemptAt { get; set; }
    public string? LastError { get; set; }
}

public enum OutboxMessageStatus { Pending, Published, Failed }

---

## 4. Key Implementations

### 4.1 MongoQuery<T> — Fluent Builder

```csharp
using System.Linq.Expressions;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Query;

/// <summary>
/// Immutable, composable query definition for MongoDB.
/// Each mutating operation returns a new instance.
/// </summary>
public sealed class MongoQuery<T> : IMongoQuery<T>
{
    public static IMongoQuery<T> Empty => new MongoQuery<T>();

    public MongoQueryType QueryType { get; }
    public Expression<Func<T, bool>>? Filter { get; }
    public IReadOnlyList<SortDescriptor<T>> SortDescriptors { get; }
    public GroupDefinition<T>? GroupDefinition { get; }
    public Expression<Func<dynamic, bool>>? Having { get; }
    public LambdaExpression? Projection { get; }
    public int? SkipCount { get; }
    public int? TakeCount { get; }

    private MongoQuery(
        MongoQueryType queryType = MongoQueryType.Find,
        Expression<Func<T, bool>>? filter = null,
        IReadOnlyList<SortDescriptor<T>>? sortDescriptors = null,
        GroupDefinition<T>? groupDefinition = null,
        Expression<Func<dynamic, bool>>? having = null,
        LambdaExpression? projection = null,
        int? skipCount = null,
        int? takeCount = null)
    {
        QueryType = ResolveQueryType(queryType, groupDefinition, having);
        Filter = filter;
        SortDescriptors = sortDescriptors ?? Array.Empty<SortDescriptor<T>>();
        GroupDefinition = groupDefinition;
        Having = having;
        Projection = projection;
        SkipCount = skipCount;
        TakeCount = takeCount;
    }

    public IMongoQuery<T> Where(Expression<Func<T, bool>> predicate)
    {
        var combined = Filter == null ? predicate : Filter.And(predicate);
        return new MongoQuery<T>(
            queryType: QueryType,
            filter: combined,
            sortDescriptors: SortDescriptors,
            groupDefinition: GroupDefinition,
            having: Having,
            projection: Projection,
            skipCount: SkipCount,
            takeCount: TakeCount);
    }

    public IMongoQuery<T> OrderBy<TKey>(Expression<Func<T, TKey>> keySelector)
    {
        var descriptors = new List<SortDescriptor<T>>(SortDescriptors)
        {
            new(keySelector, SortDirection.Ascending)
        };
        return new MongoQuery<T>(
            queryType: QueryType,
            filter: Filter,
            sortDescriptors: descriptors,
            groupDefinition: GroupDefinition,
            having: Having,
            projection: Projection,
            skipCount: SkipCount,
            takeCount: TakeCount);
    }

    public IMongoQuery<T> OrderByDescending<TKey>(Expression<Func<T, TKey>> keySelector)
    {
        var descriptors = new List<SortDescriptor<T>>(SortDescriptors)
        {
            new(keySelector, SortDirection.Descending)
        };
        return new MongoQuery<T>(
            queryType: QueryType,
            filter: Filter,
            sortDescriptors: descriptors,
            groupDefinition: GroupDefinition,
            having: Having,
            projection: Projection,
            skipCount: SkipCount,
            takeCount: TakeCount);
    }

    public IMongoQuery<T> GroupBy<TKey>(
        Expression<Func<T, TKey>> keySelector,
        params AggregationDescriptor<T>[] aggregations)
    {
        var groupDef = new GroupDefinition<T>(keySelector, aggregations.ToList().AsReadOnly());
        return new MongoQuery<T>(
            queryType: MongoQueryType.Aggregate,
            filter: Filter,
            sortDescriptors: SortDescriptors,
            groupDefinition: groupDef,
            having: Having,
            projection: Projection,
            skipCount: SkipCount,
            takeCount: TakeCount);
    }

    public IMongoQuery<T> Having(Expression<Func<dynamic, bool>> predicate)
    {
        if (GroupDefinition is null)
            throw new InvalidOperationException("Having requires a GroupBy to be defined first.");

        return new MongoQuery<T>(
            queryType: MongoQueryType.Aggregate,
            filter: Filter,
            sortDescriptors: SortDescriptors,
            groupDefinition: GroupDefinition,
            having: predicate,
            projection: Projection,
            skipCount: SkipCount,
            takeCount: TakeCount);
    }

    public IMongoQuery<TProjected> Select<TProjected>(Expression<Func<T, TProjected>> projection)
    {
        return new MongoQuery<TProjected>(
            queryType: QueryType,
            filter: null,
            projection: Projection ?? projection,
            skipCount: SkipCount,
            takeCount: TakeCount);
    }

    public IMongoQuery<T> Paginate(int skip, int take)
    {
        return new MongoQuery<T>(
            queryType: QueryType,
            filter: Filter,
            sortDescriptors: SortDescriptors,
            groupDefinition: GroupDefinition,
            having: Having,
            projection: Projection,
            skipCount: skip,
            takeCount: take);
    }

    private static MongoQueryType ResolveQueryType(
        MongoQueryType queryType,
        GroupDefinition<T>? groupDefinition,
        Expression<Func<dynamic, bool>>? having)
    {
        if (queryType == MongoQueryType.Aggregate)
            return MongoQueryType.Aggregate;
        if (groupDefinition is not null || having is not null)
            return MongoQueryType.Aggregate;
        return MongoQueryType.Find;
    }
}
```

### 4.2 Translators

#### IStageTranslator<T>

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Translators;

public interface IStageTranslator<T>
{
    IReadOnlyList<BsonDocument> Translate(IMongoQuery<T> query);
}
```

#### FilterTranslator

```csharp
using MongoDB.Bson;
using MongoDB.Driver;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Translators;

public class FilterTranslator<T> : IStageTranslator<T>
{
    public IReadOnlyList<BsonDocument> Translate(IMongoQuery<T> query)
    {
        if (query.Filter is null)
            return Array.Empty<BsonDocument>();

        var filterDef = Builders<T>.Filter.Where(query.Filter);
        return new[] { new BsonDocument("$match", filterDef.ToBsonDocument()) };
    }
}
```

#### SortTranslator

```csharp
using MongoDB.Bson;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Translators;

public class SortTranslator<T> : IStageTranslator<T>
{
    public IReadOnlyList<BsonDocument> Translate(IMongoQuery<T> query)
    {
        if (query.SortDescriptors.Count == 0)
            return Array.Empty<BsonDocument>();

        var sortDoc = new BsonDocument();
        foreach (var descriptor in query.SortDescriptors)
        {
            var fieldName = ExtractFieldName(descriptor.KeySelector);
            if (fieldName is not null)
                sortDoc.Add(fieldName, (int)descriptor.Direction);
        }

        return sortDoc.ElementCount > 0
            ? new[] { new BsonDocument("$sort", sortDoc) }
            : Array.Empty<BsonDocument>();
    }

    private static string? ExtractFieldName(LambdaExpression expression)
    {
        if (expression.Body is MemberExpression member)
            return ToCamelCase(member.Member.Name);
        return null;
    }

    private static string ToCamelCase(string name) =>
        char.ToLowerInvariant(name[0]) + name[1..];
}
```

#### GroupTranslator

```csharp
using MongoDB.Bson;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Translators;

public class GroupTranslator<T> : IStageTranslator<T>
{
    public IReadOnlyList<BsonDocument> Translate(IMongoQuery<T> query)
    {
        if (query.GroupDefinition is null)
            return Array.Empty<BsonDocument>();

        var groupDef = query.GroupDefinition;
        var groupDoc = new BsonDocument("_id", BuildGroupKey(groupDef.KeySelector));

        foreach (var agg in groupDef.Aggregations)
        {
            var accumulator = BuildAccumulator(agg);
            groupDoc.Add(agg.Alias, accumulator);
        }

        return new[] { new BsonDocument("$group", groupDoc) };
    }

    private static BsonValue BuildGroupKey(LambdaExpression expression)
    {
        // Single property: x => x.Category
        if (expression.Body is MemberExpression member)
            return ToCamelCase(member.Member.Name);

        // Composite key: x => new { x.A, x.B }
        if (expression.Body is NewExpression newExpr)
        {
            var composite = new BsonDocument();
            foreach (var arg in newExpr.Arguments)
            {
                if (arg is MemberExpression mem)
                {
                    var fieldName = ToCamelCase(mem.Member.Name);
                    composite.Add(fieldName, "$" + fieldName);
                }
            }
            return composite;
        }

        return BsonNull.Value;
    }

    private static BsonValue BuildAccumulator(AggregationDescriptor<T> agg)
    {
        var fieldName = ExtractFieldName(agg.FieldSelector);

        return agg.Type switch
        {
            AggregationType.Sum => fieldName != null
                ? new BsonDocument("$sum", "$" + fieldName)
                : new BsonDocument("$sum", 0),
            AggregationType.Count => new BsonDocument("$sum", 1),
            AggregationType.Avg => fieldName != null
                ? new BsonDocument("$avg", "$" + fieldName)
                : new BsonDocument("$avg", 0),
            AggregationType.Max => fieldName != null
                ? new BsonDocument("$max", "$" + fieldName)
                : new BsonDocument("$max", BsonNull.Value),
            AggregationType.Min => fieldName != null
                ? new BsonDocument("$min", "$" + fieldName)
                : new BsonDocument("$min", BsonNull.Value),
            _ => new BsonDocument("$sum", 0)
        };
    }

    private static string? ExtractFieldName(LambdaExpression expression)
    {
        if (expression.Body is MemberExpression member)
            return ToCamelCase(member.Member.Name);
        return null;
    }

    private static string ToCamelCase(string name) =>
        char.ToLowerInvariant(name[0]) + name[1..];
}
```

#### HavingTranslator

```csharp
using MongoDB.Bson;
using System.Reflection;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Translators;

/// <summary>
/// Translates the Having property into a $match stage placed after $group.
/// Having expressions filter on aggregated fields (e.g., TotalSum > 1000).
/// </summary>
public class HavingTranslator<T> : IStageTranslator<T>
{
    public IReadOnlyList<BsonDocument> Translate(IMongoQuery<T> query)
    {
        if (query.Having is null)
            return Array.Empty<BsonDocument>();

        var matchDoc = BuildHavingMatch(query.Having);
        return new[] { new BsonDocument("$match", matchDoc) };
    }

    private static BsonDocument BuildHavingMatch(Expression<Func<dynamic, bool>> having)
    {
        var doc = new BsonDocument();

        if (having.Body is BinaryExpression binary)
        {
            var field = ExtractMemberName(binary.Left);
            var value = ExtractConstantValue(binary.Right);

            if (field is not null && value is not null)
            {
                var op = GetMongoOperator(binary.NodeType);
                doc.Add(field, new BsonDocument(op, CoerceBsonValue(value)));
            }
        }

        return doc;
    }

    private static string? ExtractMemberName(Expression expr)
    {
        if (expr is MemberExpression me)
            return me.Member.Name;
        return null;
    }

    private static object? ExtractConstantValue(Expression expr)
    {
        if (expr is ConstantExpression ce)
            return ce.Value;

        if (expr is MemberExpression me2)
        {
            var constantValue = (me2.Expression as ConstantExpression)?.Value;
            if (constantValue != null)
            {
                return me2.Member switch
                {
                    FieldInfo fi => fi.GetValue(constantValue),
                    PropertyInfo pi => pi.GetValue(constantValue),
                    _ => null
                };
            }
        }

        return null;
    }

    private static string GetMongoOperator(ExpressionType nodeType) =>
        nodeType switch
        {
            ExpressionType.GreaterThan => "$gt",
            ExpressionType.GreaterThanOrEqual => "$gte",
            ExpressionType.LessThan => "$lt",
            ExpressionType.LessThanOrEqual => "$lte",
            ExpressionType.Equal => "$eq",
            ExpressionType.NotEqual => "$ne",
            _ => "$eq"
        };

    private static BsonValue CoerceBsonValue(object value) =>
        value switch
        {
            int i => i,
            long l => l,
            double d => d,
            decimal dec => (double)dec,
            string s => s,
            bool b => b,
            DateTime dt => dt,
            _ => BsonValue.Create(value)
        };
}
```

#### PaginationTranslator

```csharp
using MongoDB.Bson;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Translators;

public class PaginationTranslator<T> : IStageTranslator<T>
{
    public IReadOnlyList<BsonDocument> Translate(IMongoQuery<T> query)
    {
        var stages = new List<BsonDocument>();

        if (query.SkipCount.HasValue)
            stages.Add(new BsonDocument("$skip", query.SkipCount.Value));

        if (query.TakeCount.HasValue)
            stages.Add(new BsonDocument("$limit", query.TakeCount.Value));

        return stages;
    }
}
```

#### ProjectionTranslator

```csharp
using MongoDB.Bson;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Translators;

public class ProjectionTranslator<T> : IStageTranslator<T>
{
    public IReadOnlyList<BsonDocument> Translate(IMongoQuery<T> query)
    {
        if (query.Projection is null)
            return Array.Empty<BsonDocument>();

        var projectionDoc = new BsonDocument();

        switch (query.Projection.Body)
        {
            case MemberExpression member:
                projectionDoc.Add(ToCamelCase(member.Member.Name), 1);
                break;

            case NewExpression newExpr when newExpr.Members is not null:
                for (int i = 0; i < newExpr.Members.Count; i++)
                {
                    var memberName = newExpr.Members[i].Name;
                    if (memberName is not null)
                        projectionDoc.Add(memberName, 1);
                }
                break;
        }

        return projectionDoc.ElementCount > 0
            ? new[] { new BsonDocument("$project", projectionDoc) }
            : Array.Empty<BsonDocument>();
    }

    private static string ToCamelCase(string name) =>
        char.ToLowerInvariant(name[0]) + name[1..];
}
```

### 4.3 MongoQueryExecutor

```csharp
using MongoDB.Driver;
using System.Runtime.CompilerServices;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Execution;

public sealed class MongoQueryExecutor : IMongoQueryExecutor
{
    private readonly IEnumerable<IStageTranslator<object>> _translators;

    public MongoQueryExecutor(IEnumerable<IStageTranslator<object>> translators)
    {
        _translators = translators;
    }

    public async Task<List<TResult>> ExecuteAsync<TResult>(
        IMongoCollection<TResult> collection,
        IMongoQuery<TResult> query,
        CancellationToken cancellationToken = default)
    {
        if (query.QueryType == MongoQueryType.Find)
        {
            var find = query.Filter != null
                ? collection.Find(query.Filter)
                : collection.Find(FilterDefinition<TResult>.Empty);

            find = ApplyFindOptions(find, query);
            return await find.ToListAsync(cancellationToken);
        }

        var stages = TranslateStages(query);
        var documents = stages
            .Select(s => BsonDocument.Parse(s.ToJson()))
            .ToList();

        return await collection.Aggregate<TResult>(documents)
            .ToListAsync(cancellationToken);
    }

    public Task<List<TProjected>> ExecuteAsync<TResult, TProjected>(
        IMongoCollection<TResult> collection,
        IMongoQuery<TResult> query,
        IMongoQuery<TProjected> projectedQuery,
        CancellationToken cancellationToken = default)
    {
        throw new NotImplementedException(
            "Use Select on the query to project. This overload exists for specification compatibility.");
    }

    public IAsyncEnumerable<TResult> ExecuteStreaming<TResult>(
        IMongoCollection<TResult> collection,
        IMongoQuery<TResult> query,
        CancellationToken cancellationToken = default)
    {
        return ExecuteStreamingInternal(collection, query, cancellationToken);
    }

    public async Task<TResult?> ExecuteFirstAsync<TResult>(
        IMongoCollection<TResult> collection,
        IMongoQuery<TResult> query,
        CancellationToken cancellationToken = default)
    {
        if (query.QueryType == MongoQueryType.Find)
        {
            var find = query.Filter != null
                ? collection.Find(query.Filter)
                : collection.Find(FilterDefinition<TResult>.Empty);

            if (query.SortDescriptors.Count > 0)
            {
                var sortDef = BuildSortDefinition<TResult>(query.SortDescriptors);
                return await find.Sort(sortDef).Limit(1).FirstOrDefaultAsync(cancellationToken);
            }

            return await find.Limit(1).FirstOrDefaultAsync(cancellationToken);
        }

        var stages = TranslateStages(query);
        var documents = stages
            .Select(s => BsonDocument.Parse(s.ToJson()))
            .Concat([new BsonDocument("$limit", 1)])
            .ToList();

        var results = await collection.Aggregate<TResult>(documents)
            .ToListAsync(cancellationToken);

        return results.FirstOrDefault();
    }

    public async Task<long> ExecuteCountAsync<TResult>(
        IMongoCollection<TResult> collection,
        IMongoQuery<TResult> query,
        CancellationToken cancellationToken = default)
    {
        if (query.QueryType == MongoQueryType.Find)
        {
            var filter = query.Filter != null
                ? Builders<TResult>.Filter.Where(query.Filter)
                : FilterDefinition<TResult>.Empty;

            return await collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
        }

        var stages = TranslateStages(query);
        var documents = stages
            .Select(s => BsonDocument.Parse(s.ToJson()))
            .Concat([new BsonDocument("$count", "Total")])
            .ToList();

        var results = await collection.Aggregate<BsonDocument>(documents)
            .ToListAsync(cancellationToken);

        return results.FirstOrDefault()?["Total"]?.ToInt64() ?? 0;
    }

    public async Task<bool> ExecuteExistsAsync<TResult>(
        IMongoCollection<TResult> collection,
        IMongoQuery<TResult> query,
        CancellationToken cancellationToken = default)
    {
        if (query.QueryType == MongoQueryType.Find)
        {
            var filter = query.Filter != null
                ? Builders<TResult>.Filter.Where(query.Filter)
                : FilterDefinition<TResult>.Empty;

            var result = await collection.Find(filter)
                .Limit(1)
                .FirstOrDefaultAsync(cancellationToken);

            return result != null;
        }

        var stages = TranslateStages(query);
        var docs = stages
            .Select(s => BsonDocument.Parse(s.ToJson()))
            .Concat([new BsonDocument("$limit", 1)])
            .ToList();

        var aggResults = await collection.Aggregate<TResult>(docs)
            .ToListAsync(cancellationToken);

        return aggResults.Count > 0;
    }

    private IEnumerable<BsonDocument> TranslateStages<TResult>(IMongoQuery<TResult> query)
    {
        foreach (var translator in _translators)
        {
            var typedStages = translator.Translate((IMongoQuery<object>)query);
            foreach (var stage in typedStages)
                yield return stage;
        }
    }

    private IFindFluent<T, T> ApplyFindOptions<T>(
        IFindFluent<T, T> find,
        IMongoQuery<T> query)
    {
        if (query.SortDescriptors.Count > 0)
            find = find.Sort(BuildSortDefinition<T>(query.SortDescriptors));

        if (query.SkipCount.HasValue)
            find = find.Skip(query.SkipCount.Value);

        if (query.TakeCount.HasValue)
            find = find.Limit(query.TakeCount.Value);

        return find;
    }

    private static SortDefinition<T> BuildSortDefinition<T>(IReadOnlyList<SortDescriptor<T>> descriptors)
    {
        var first = descriptors[0];
        SortDefinition<T> sort = first.Direction == SortDirection.Ascending
            ? Builders<T>.Sort.Ascending((Expression<Func<T, object>>)first.KeySelector)
            : Builders<T>.Sort.Descending((Expression<Func<T, object>>)first.KeySelector);

        for (int i = 1; i < descriptors.Count; i++)
        {
            var d = descriptors[i];
            sort = d.Direction == SortDirection.Ascending
                ? sort.Ascending((Expression<Func<T, object>>)d.KeySelector)
                : sort.Descending((Expression<Func<T, object>>)d.KeySelector);
        }

        return sort;
    }

    private async IAsyncEnumerable<TResult> ExecuteStreamingInternal<TResult>(
        IMongoCollection<TResult> collection,
        IMongoQuery<TResult> query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var stages = TranslateStages(query);

        if (query.QueryType == MongoQueryType.Find)
        {
            var find = query.Filter != null
                ? collection.Find(query.Filter)
                : collection.Find(FilterDefinition<TResult>.Empty);

            find = ApplyFindOptions(find, query);
            var cursor = await find.ToCursorAsync(cancellationToken);
            while (await cursor.MoveNextAsync(cancellationToken))
            {
                foreach (var item in cursor.Current)
                {
                    yield return item;
                    cancellationToken.ThrowIfCancellationRequested();
                }
            }
        }
        else
        {
            var documents = stages
                .Select(s => BsonDocument.Parse(s.ToJson()))
                .ToList();

            var cursor = await collection.AggregateAsync<TResult>(documents, cancellationToken: cancellationToken);
            while (await cursor.MoveNextAsync(cancellationToken))
            {
                foreach (var item in cursor.Current)
                {
                    yield return item;
                    cancellationToken.ThrowIfCancellationRequested();
                }
            }
        }
    }
}
```

### 4.4 Specification Adapter

```csharp
using Dsr.Architecture.Domain.Specifications;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using DsrAggType = Dsr.Architecture.Domain.Specifications.Enums.AggregationType;
// Query-layer types (IMongoQuery, MongoQuery, AggregationDescriptor, AggregationType)
// are in the same parent namespace and resolve via standard namespace visibility.

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Specifications;

/// <summary>
/// Adapter that converts ISpecification and IAnalyticsSpecification
/// into MongoQuery instances for execution through the new pipeline.
/// </summary>
public static class MongoSpecificationAdapter
{
    public static IMongoQuery<TAggregate> ToMongoQuery<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification)
        where TAggregate : class
    {
        IMongoQuery<TAggregate> query = MongoQuery<TAggregate>.Empty;

        if (specification.Criteria is not null)
            query = query.Where(specification.Criteria);

        if (specification.OrderByExpression is not null)
            query = query.OrderBy((Expression<Func<TAggregate, object>>)specification.OrderByExpression);

        if (specification.OrderByDescendingExpression is not null)
            query = query.OrderByDescending((Expression<Func<TAggregate, object>>)specification.OrderByDescendingExpression);

        if (specification.Skip.HasValue || specification.Take.HasValue)
            query = query.Paginate(specification.Skip ?? 0, specification.Take ?? int.MaxValue);

        if (specification is IAnalyticsSpecification<TId, TAggregate> analyticsSpec)
        {
            var groupExpr = analyticsSpec.GroupByExpression;
            if (groupExpr is not null || analyticsSpec.Aggregations.Count > 0)
            {
                var descriptors = analyticsSpec.Aggregations
                    .Select(a => new AggregationDescriptor<TAggregate>(
                        MapAggregationType(a.Type),
                        a.Selector,
                        a.Alias))
                    .ToArray();

                if (groupExpr is Expression<Func<TAggregate, object>> objKey)
                    query = query.GroupBy(objKey, descriptors);
            }
        }

        return query;
    }

    private static Query.AggregationType MapAggregationType(DsrAggType type) =>
        type switch
        {
            DsrAggType.Sum => Query.AggregationType.Sum,
            DsrAggType.Count => Query.AggregationType.Count,
            DsrAggType.Avg => Query.AggregationType.Avg,
            DsrAggType.Max => Query.AggregationType.Max,
            DsrAggType.Min => Query.AggregationType.Min,
            _ => Query.AggregationType.Sum
        };
}
```

```
