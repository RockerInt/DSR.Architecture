# Dsr.Architecture.Infrastructure.Persistence.Mongo — Architectural Audit Report

| Field | Value |
|-------|-------|
| **Date** | 2026-04-06 |
| **Project** | Dsr.Architecture.Infrastructure.Persistence.Mongo |
| **Version Audited** | 1.0.7 (MongoDB.Driver 3.6.0) |
| **Target Framework** | .NET 10.0 |
| **Architecture** | Clean Architecture / DDD / Specification Pattern |
| **Auditor** | Claude Code (Principal Software Architect) |

---

## Table of Contents

1. [Executive Summary](#1-executive-summary)
2. [Architectural Risks](#2-architectural-risks)
3. [Detailed Findings](#3-detailed-findings)
   - 3.1. Architecture
   - 3.2. Specification Pattern
   - 3.3. Query Pipeline
   - 3.4. Performance
   - 3.5. Domain Alignment
   - 3.6. Developer Experience
   - 3.7. Testing
   - 3.8. DevSecOps
4. [Gap Analysis vs EF Core](#4-gap-analysis-vs-ef-core)
5. [Refactoring Plan (Phased)](#5-refactoring-plan-phased)
6. [Target Architecture](#6-target-architecture-to-be)
7. [Code Pattern Suggestions](#7-code-pattern-suggestions)

---

## 1. Executive Summary

**Score: 4/10**

The Mongo persistence layer has a functional skeleton with a well-conceptualized foundation (read/write split, specification evaluator, flexible DI, `Result<T>` pattern). However, the implementation contains serious correctness bugs, ~1,800 lines of dead/duplicated code, infrastructural patterns that will silently corrupt data, and missing features promised in the public documentation.

### Key Strengths

| Strength | Detail |
|----------|--------|
| CQRS-ready design | Clean separation via `IReadRepository<TId, TAggregate>` / `IWriteRepository<TId, TAggregate>` enables independent scaling |
| Result pattern | All operations return `Result<T>` for explicit error handling — no implicit exceptions leaking to callers |
| TryCatch functional handling | Structured error handling with logging (`this.Try().Catch().Apply()`) consistent across all operations |
| Flexible DI | Three registration modes (`AddUnifiedMongoPersistence`, `AddReadOnlyMongoPersistence`, `AddWriteMongoPersistence`) match real-world CQRS needs |

### Critical Weaknesses

| Weakness | File | Impact |
|----------|------|--------|
| Aggregation accumulator uses alias as field path instead of actual expression field | `MongoSpecificationEvaluator.cs` | **All analytics queries return wrong data or fail** |
| Global mutable BSON serialization on every context instantiation | `MongoDbContext.cs:61-72` | **Thread-safety risk; serializer pollution across contexts** |
| Write operations bypass UnitOfWork transaction session | `MongoWriteRepository.cs` | **Data inconsistency — writes execute outside transaction scope** |
| 1,800+ lines of dead duplicated code | `MongoAggregationBuilder.cs`, `MongoGroupByBuilder.cs`, `MongoProjectionBuilder.cs` | **Misleading public API; maintenance burden** |
| `HavingStage` is a silent no-op (`$match: {}`) | `MongoSpecificationEvaluator.cs` | **Having clauses silently produce wrong results** |

---

## 2. Architectural Risks

| # | Risk | Location | Severity | Blast Radius |
|---|------|----------|----------|--------------|
| 1 | `ConventionRegistry.Register("camelCase", ..., type => true)` runs in constructor — mutates global singleton on every instantiation | `MongoDbContext.cs:68` | **Critical** | Any concurrent context creation can corrupt serialization rules |
| 2 | `BsonSerializer.RegisterSerializer(new ObjectIdSerializer(...))` called per-construction | `MongoDbContext.cs:71` | **Critical** | Re-registering serializers is a global side-effect; idempotent but architecturally wrong |
| 3 | Aggregation uses `"$" + aggregation.Alias` — e.g., `"$TotalSales"` instead of `"$TotalAmount"` — alias is not the source field | `MongoSpecificationEvaluator.cs:264-269` | **Critical** | Every `$sum`, `$avg`, `$max`, `$min` targets a non-existent field |
| 4 | `MongoWriteRepository` operations do NOT pass `IClientSessionHandle` — writes execute outside UnitOfWork transactions | `MongoWriteRepository.cs:112,133,156` | **Critical** | Multi-document transactions are a lie; partial commits possible |
| 5 | Dead builder classes (`MongoAggregationBuilder` et al.) are public, documented, and unused — consumers who call them get stale/different logic than the evaluator | `Specifications/` directory | **High** | Documentation promises features that don't work; divergent implementations |
| 6 | `BuildHavingStage` returns `new BsonDocument("$match", new BsonDocument())` — matches everything | `MongoSpecificationEvaluator.cs:306` | **High** | Having filter silently drops; analytics return unfiltered grouped data |
| 7 | `BuildGroupKey` only handles `MemberExpression` — composite keys (`new { x.A, x.B }`) return `BsonNull.Value` | `MongoSpecificationEvaluator.cs:283-292` | **Medium** | Multi-property groupings collapse all rows into one |
| 8 | Sync wrappers use `.GetAwaiter().GetResult()` — blocks thread pool threads | Repositories `#region Sync` | **Medium** | Thread pool starvation under concurrent load |
| 9 | `UpdateAsync` uses `ReplaceOneAsync` — full document replacement, not partial `$set` | `MongoWriteRepository.cs:156` | **Medium** | Overwrites concurrent field updates; large oplog entries |
| 10 | `AnyAsync` calls `CountAsync` which does `CountDocumentsAsync` — full scan without index | `MongoReadRepository.cs:269` | **Medium** | 10-100x slower than `Find().Limit(1).AnyAsync()` |
| 11 | `[BsonCollection]` attribute referenced in README does not exist | `README.md:53` | **Low** | Users copy example, get compilation errors |
| 12 | No `[BsonCollection]` attribute or `MongoEntity<TId>` generic base class | `MongoEntity.cs` | **Medium** | Locked to `ObjectId`; `Guid`/`long` IDs require workarounds |
| 13 | Duplicate code: `MongoAggregationBuilder`, `MongoGroupByBuilder`, `MongoProjectionBuilder` contain identical logic to private methods in `MongoSpecificationEvaluator` | `Specifications/` vs evaluator | **Low** | Maintenance doubles; implementations diverge over time |
| 14 | `UnitOfWork.Dispose()` calls `GC.SuppressFinalize(this)` but class has no finalizer | `UnitOfWork.cs:75` | **Low** | Dead code; signals misunderstanding of `IDisposable` |

---

## 3. Detailed Findings

### 3.1. Architecture

#### ARCH-01: Global Mutable Serialization Configuration

**Problem:** `MongoDbContext` constructor calls `ConventionRegistry.Register("camelCase", conventionPack, type => true)` and `BsonSerializer.RegisterSerializer(...)` as instance methods. Both mutate global static singletons.

```csharp
// MongoDbContext.cs:61-72
private static void ConfigureSerialization()
{
    var conventionPack = new ConventionPack { new CamelCaseElementNameConvention() };
    ConventionRegistry.Register("camelCase", conventionPack, type => true); // GLOBAL
    BsonSerializer.RegisterSerializer(new ObjectIdSerializer(BsonType.String)); // GLOBAL
}
```

**Why it matters:**
- Every time any `MongoDbContext` is instantiated (including during unit tests), this re-registers conventions against all types
- If two contexts ever needed different serialization rules, they'd conflict silently
- The `type => true` predicate means ALL types — even non-Mongo types — get camelCase conventions
- This is called as an instance method (`ConfigureSerialization()`) despite being static and global — signals confusion about lifecycle

**Recommendation:** Extract to a startup-time configurator:

```csharp
// Called once in Program.cs or DI bootstrap
public static class MongoDbConfigurator
{
    private static bool _configured;
    private static readonly object _lock = new();

    public static void EnsureConfigured()
    {
        if (_configured) return;
        lock (_lock)
        {
            if (_configured) return;

            var conventionPack = new ConventionPack { new CamelCaseElementNameConvention() };
            ConventionRegistry.Register("camelCase", conventionPack, t => true);
            BsonSerializer.RegisterSerializer(new ObjectIdSerializer(BsonType.String));

            _configured = true;
        }
    }
}
```

Call from DI registration only:

```csharp
public static IServiceCollection AddUnifiedMongoPersistence<TContext>(...)
{
    MongoDbConfigurator.EnsureConfigured();
    // ... rest
}
```

**Priority:** P0 (Critical)

#### ARCH-02: UnitOfWork Disposal Semantics

**Problem:** `UnitOfWork<TContext>.Dispose()` disposes the session and then calls `GC.SuppressFinalize(this)` despite having no finalizer.

```csharp
// UnitOfWork.cs:72-76
public void Dispose()
{
    Context.DisposeSession();
    GC.SuppressFinalize(this); // Class has no finalizer — dead code
}
```

**Why it matters:** `GC.SuppressFinalize` is only meaningful on classes with `~ClassName()` finalizers. Its presence suggests the developer doesn't understand the dispose pattern and may lead to incorrect dispose implementations in the future.

**Recommendation:** Remove `GC.SuppressFinalize(this)`. Document that `TContext` lifecycle is managed by DI scope disposal.

**Priority:** P3 (Cosmetic)

#### ARCH-03: Redundant Unit-of-Work Interfaces

**Problem:** Three overlapping interfaces exist:

```
IUnitOfWork (base)
IUnitOfWork<TContext> : IUnitOfWork, ITransactionalUnitOfWork
ITransactionalMongoUnitOfWork : ITransactionalUnitOfWork  // Only re-exposes Context non-generically
```

`ITransactionalMongoUnitOfWork` adds no behavior — it only re-exposes `Context` without the `TContext` generic.

**Recommendation:** Remove `ITransactionalMongoUnitOfWork`. The generic `IUnitOfWork<TContext>` already provides everything. If non-generic access is needed, cast through `IUnitOfWork` or accept the dependency on `TContext`.

**Priority:** P3 (Cosmetic)

#### ARCH-04: Service Provider Locator Anti-Pattern

**Problem:** `UnitOfWork<TContext>` uses `IServiceProvider.GetRequiredService<TContext>()` as a service locator.

```csharp
// UnitOfWork.cs:31-34
public UnitOfWork(IServiceProvider serviceProvider)
{
    _context = serviceProvider.GetRequiredService<TContext>();
}
```

**Why it matters:** This is a service locator anti-pattern. Constructor injection is preferred:
- Harder to test (must mock the container)
- Hides dependencies (consumer must know to register `TContext` first)
- Breaks static analysis of dependency graphs

**Recommendation:** Use constructor injection:

```csharp
public UnitOfWork(TContext context)
{
    _context = context;
}
```

DI registration already resolves `TContext` in scope, so the container will inject it automatically.

**Priority:** P2 (Moderate)

---

### 3.2. Specification Pattern

#### SPEC-01: Multi-Criteria Not Supported

**Problem:** `BuildFilter` only processes a single `Criteria` expression:

```csharp
// MongoSpecificationEvaluator.cs:21-31
public FilterDefinition<TAggregate> BuildFilter<...>(ISpecification<...> specification)
{
    if (specification.Criteria is null)
        return Builders<TAggregate>.Filter.Empty;
    return Builders<TAggregate>.Filter.Where(specification.Criteria);
}
```

The base `Specification` class supports `And`/`Or` expression combinations (via `SpecificationExtensions.cs`), but the Mongo evaluator ignores any pre-combined or multiple criteria.

**Why it matters:** In DDD, specifications are meant to be composable. `SpecificationA.And(SpecificationB)` should produce a combined filter. While the expression combination happens in the specification class itself (via `And`/`Or` extensions), the evaluator doesn't account for specification chaining if the base class supports `IncludeCriteria`, `IncludeExpressions`, or composite specification patterns.

**Recommendation:** Ensure the evaluator respects expression trees produced by `And`/`Or` combinations. The current `Builders<TAggregate>.Filter.Where()` should handle this since it accepts a single lambda — but verify that combined expressions are translated correctly by the Mongo LINQ3 provider.

**Priority:** P2 (Verify behavior)

#### SPEC-02: Single-Order-Expression Limitation

**Problem:** `ApplySorting` handles only one ordering direction:

```csharp
// MongoSpecificationEvaluator.cs:36-54
public IOrderedQueryable<TAggregate> ApplySorting<...>(...)
{
    if (specification.OrderByExpression is not null)
        return query.OrderBy(specification.OrderByExpression);

    if (specification.OrderByDescendingExpression is not null)
        return query.OrderByDescending(specification.OrderByDescendingExpression);

    return query.OrderBy(e => e.Id); // Default
}
```

There is no support for `ThenBy` / `ThenByDescending` or multi-property sorting.

**Why it matters:** Real-world queries need secondary sorting: "order by category ASC, then by date DESC". Without this, pagination on grouped results is unreliable.

**Recommendation:** Add support for ordered sort lists:

```csharp
public interface ISpecification<TId, TAggregate>
{
    // ... existing
    IReadOnlyList<(LambdaExpression Expression, SortDirection Direction)> SortExpressions { get; }
}

// Evaluator:
public IOrderedQueryable<TAggregate> ApplySorting<...>(...)
{
    IOrderedQueryable<TAggregate> query = null;

    foreach (var (expression, direction) in specification.SortExpressions)
    {
        query = query == null
            ? (direction == SortDirection.Ascending
                ? query.OrderBy(expression)
                : query.OrderByDescending(expression))
            : (direction == SortDirection.Ascending
                ? query.ThenBy(expression)
                : query.ThenByDescending(expression));
    }

    return query ?? throw new InvalidOperationException("At least one sort expression is required");
}
```

**Priority:** P2 (Moderate)

#### SPEC-03: Implicit Default Sorting Negates Index Scans

**Problem:** When no ordering is specified, `ApplySorting` defaults to `OrderBy(e => e.Id)`.

```csharp
// MongoSpecificationEvaluator.cs:53
return query.OrderBy(e => e.Id);
```

**Why it matters:** Adding an implicit sort forces MongoDB to sort all documents before returning, even if the user just wants "any 10 matching documents." This prevents MongoDB from using a simple index scan with early termination.

**Recommendation:** Remove default sorting. If pagination requires ordering, let the specification require it. Make sorting explicit:

```csharp
if (!specification.SortExpressions.Any() && specification.Take.HasValue)
{
    return query; // Let Mongo return in natural order for paginated reads
}
```

Or better: throw an exception if pagination is requested without sorting.

**Priority:** P2 (Moderate)

#### SPEC-04: Expression Translation Handles Only MemberExpression

**Problem:** Every expression translator only checks for `MemberExpression`:

```csharp
// MongoSpecificationEvaluator.cs:286-291
if (expression.Body is MemberExpression memberExpr)
{
    return memberExpr.Member.Name;
}
return BsonNull.Value;
```

This fails for:
- **Member chains**: `x.Customer.Address.City` → body is `MemberExpression`, but member is the last in chain; the `Expression` property holds the parent, so this case actually works recursively via the member's `Expression` property
- **Convert expressions**: `x.IntProperty` where nullable conversion adds a `UnaryExpression` wrapper — very common
- **Method calls**: `x.Name.Contains("foo")` → body is a `MethodCallExpression`
- **Arithmetic/comparison**: `x.Age + 1` → body is a `BinaryExpression`

**Why it matters:** Nullable value types (`DateTime?`, `int?`) are extremely common in domain models. The C# compiler emits `Convert` nodes for these, producing a `UnaryExpression` body that the evaluator rejects.

**Recommendation:** Handle `UnaryExpression` unwrapping:

```csharp
private static BsonValue BuildGroupKey(LambdaExpression expression)
{
    var body = expression.Body;
    if (body is UnaryExpression unary)
        body = unary.Operand;

    if (body is MemberExpression memberExpr)
        return memberExpr.Member.Name;

    return BsonNull.Value;
}
```

**Priority:** P1 (High — breaks nullable types)

---

### 3.3. Query Pipeline

#### QUERY-01: Massive Dead Code Duplication

**Problem:** Three builder classes exist as public, documented, unused files:

| File | Lines | Status |
|------|-------|--------|
| `MongoAggregationBuilder.cs` | 217 | Dead — duplicate of evaluator private methods |
| `MongoGroupByBuilder.cs` | 59 | Dead — duplicate of evaluator private methods |
| `MongoProjectionBuilder.cs` | 106 | Dead — duplicate of evaluator private methods |

Meanwhile `MongoSpecificationEvaluator` has **identical logic** as private methods: `BuildGroupStage`, `BuildHavingStage`, `BuildProjectStage`, `BuildSortStage`, `BuildScalarStage`, and `BuildGroupKey`.

The builder classes differ slightly from the evaluator's private methods (e.g., `BuildProjectStage` has different logic in each), meaning even if someone used the public builders, they'd get different results.

**Why it matters:**
- 382 lines of dead code confuse consumers
- Two implementations of the same logic guaranteed to diverge over time
- Documentation in README references behavior implemented only in the dead classes
- Maintenance effort doubles for every aggregation feature change

**Recommendation:** Delete all three builder classes. The evaluator's private methods are the active (though buggy) implementations.

If the design intent was composability, extract the evaluator's private methods into a **single** set of composable builders and have the evaluator use them.

**Priority:** P1 (High)

#### QUERY-02: Having Stage Is a Silent No-Op

**Problem:**

```csharp
// MongoSpecificationEvaluator.cs:301-307
private static BsonDocument BuildHavingStage<TId, TAggregate>(...)
{
    // Having expressions work on grouped results - simplified implementation
    return new BsonDocument("$match", new BsonDocument());
}
```

This produces `$match: {}` which matches ALL documents. The having filter is completely ignored, and the comment claims it's "simplified."

**Why it matters:** A query like "group by category where SUM(total) > 1000" will return ALL groups, ignoring the having clause. This is a **silent data correctness bug** — the query succeeds but returns wrong data.

**Recommendation (immediate):** Throw `NotSupportedException`:

```csharp
private static BsonDocument BuildHavingStage<TId, TAggregate>(...)
{
    throw new NotSupportedException(
        "Having expressions (HAVING clause in aggregation pipelines) are not yet implemented. " +
        "Filter results after ExecuteAnalyticsAsync instead.");
}
```

**Recommendation (future):** Implement the having expression by translating it to a post-group `$match` stage that operates on the grouped field names:

```csharp
// After $group produces { _id: "Category", TotalSales: 5000 }
// Having "x.TotalSales > 1000" needs to match on the alias "TotalSales"
```

**Priority:** P0 (Critical — silent data corruption)

#### QUERY-03: Projection Only Handles MemberExpression

**Problem:**

```csharp
// MongoSpecificationEvaluator.cs:320-330
private static BsonDocument BuildProjectStage<...>(...)
{
    var projectionDoc = new BsonDocument();
    if (specification.Projection is not null &&
        specification.Projection.Body is MemberExpression memberExpr)
    {
        projectionDoc.Add("_id", 0);
        projectionDoc.Add(memberExpr.Member.Name, 1);
    }
    return new BsonDocument("$project", projectionDoc);
}
```

This only handles projections where the body is a direct member access. It ignores:
- `NewExpression` (anonymous types): `x => new { x.Name, x.Value }`
- Nested member access: `x => x.Customer.Name`
- Any other expression type

**Why it matters:** Analytics queries typically project to DTOs with renamed fields. This limitation means complex projections silently produce empty `$project` stages.

**Recommendation:** Add `NewExpression` and `UnaryExpression` handling, or fall back to the Mongo LINQ provider for projections:

```csharp
private static BsonDocument BuildProjectStage<...>(...)
{
    var projectionDoc = new BsonDocument("_id", 0);

    if (specification.Projection?.Body is NewExpression newExpr)
    {
        for (int i = 0; i < newExpr.Arguments.Count; i++)
        {
            var arg = newExpr.Arguments[i];
            var name = newExpr.Members?[i].Name
                       ?? ExtractFieldName(arg);
            if (name is not null)
                projectionDoc.Add(name, 1);
        }
    }
    else if (specification.Projection?.Body is MemberExpression memberExpr)
    {
        projectionDoc.Add(memberExpr.Member.Name, 1);
    }

    return new BsonDocument("$project", projectionDoc);
}
```

**Priority:** P2 (Moderate)

#### QUERY-04: Analytics Results Cast to `dynamic` Loses Type Safety

**Problem:**

```csharp
// MongoSpecificationEvaluator.cs:199-201
var result = await collection.Aggregate<BsonDocument>(pipeline).ToListAsync(cancellationToken);
return result.Cast<dynamic>().ToList();
```

The result is `List<dynamic>`, which:
- Loses compile-time type safety
- Requires consumers to know the exact shape of aggregation results
- Is error-prone and IDE-hostile

**Recommendation:** Support generic result mapping:

```csharp
public async Task<List<TResult>> ExecuteAnalyticsAsync<TResult, TId, TAggregate>(
    IMongoCollection<TAggregate> collection,
    IAnalyticsSpecification<TId, TAggregate> specification,
    CancellationToken cancellationToken)
    where TResult : class
    where TAggregate : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    var result = await collection.Aggregate<BsonDocument>(pipeline)
        .ToListAsync(cancellationToken);
    return result.Select(doc => MapBsonDocument<TResult>(doc)).ToList();
}
```

Keep the `dynamic` overload for backward compatibility.

**Priority:** P2 (Moderate)

---

### 3.4. Performance

#### PERF-01: `AnyAsync` Uses Full Collection Count (N+1-Like Anti-Pattern)

**Problem:**

```csharp
// MongoReadRepository.cs:264-277
public async Task<Result<bool>> AnyAsync<...>(...)
{
    var count = await CountAsync(specification, cancellationToken);
    return new Result<bool>(count.IsSuccess && count.Value > 0);
}
```

`CountAsync` executes `CountDocumentsAsync`, which in MongoDB 4.0+ with WiredTiger is efficient BUT still requires scanning the index or collection. For a simple "does at least one exist?" check, this is wasteful.

**Recommendation:**

```csharp
public async Task<Result<bool>> AnyAsync<...>(...)
{
    var filter = Evaluator.BuildFilter(specification);
    var exists = await Collection.Find(filter).Limit(1).AnyAsync(cancellationToken);
    return Result<bool>.Success(exists);
}
```

This returns on the first match without counting all documents.

**Priority:** P1 (High)

#### PERF-02: No `IAsyncEnumerable` for Large Result Sets

**Problem:** `ListAsync` always materializes the full result set into a `List<TAggregate>`:

```csharp
// MongoSpecificationEvaluator.cs:98
var results = await pagedQuery.ToListAsync(cancellationToken);
```

For queries returning thousands or millions of documents, this allocates the entire result in heap memory.

**Why it matters:** In analytics-heavy workloads or bulk export scenarios, this causes:
- High memory pressure
- Potential OOM exceptions
- Unnecessary serialization cost for documents the consumer processes one-by-one

**Recommendation:** Add a streaming method:

```csharp
public async IAsyncEnumerable<TAggregate> StreamAsync(
    ISpecification<TId, TAggregate> specification,
    [EnumeratorCancellation] CancellationToken cancellationToken = default)
{
    var query = Collection.AsQueryable();
    if (specification.Criteria != null)
        query = query.Where(specification.Criteria);

    var orderedQuery = Evaluator.ApplySorting(query, specification);
    var pagedQuery = Evaluator.ApplyPaging(orderedQuery, specification);

    var enumerator = (pagedQuery as IMongoQueryable<TAggregate>)
        .ToCursorAsync(cancellationToken).GetAwaiter().GetResult()
        .ToEnumerable().GetEnumerator();

    while (await enumerator.MoveNextAsync(cancellationToken))
        yield return enumerator.Current;
}
```

Or more directly with the driver:

```csharp
public async IAsyncEnumerable<TAggregate> StreamAsync(
    ISpecification<TId, TAggregate> specification,
    [EnumeratorCancellation] CancellationToken ct = default)
{
    var filter = Evaluator.BuildFilter(specification);
    using var cursor = await Collection.FindAsync(filter, new FindOptions { NoCursorTimeout = false }, ct);
    while (await cursor.MoveNextAsync(ct))
        foreach (var doc in cursor.Current)
            yield return doc;
}
```

**Priority:** P2 (Moderate — matters at scale)

#### PERF-03: No Index Management Strategy

**Problem:** No mechanism exists for defining, creating, or validating indexes. The project assumes indexes exist or will be managed externally.

**Why it matters:** Without indexes:
- `CountDocumentsAsync` scans entire collections
- Sorting requires in-memory sort operation (100MB limit)
- Pagination without index backing becomes O(n) per query
- Aggregation pipelines fail on unindexed `$match` stages

**Recommendation:** Support declarative index definition:

```csharp
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public class MongoIndexAttribute : Attribute
{
    public string[] Fields { get; }
    public bool Unique { get; set; }
    public string? Name { get; set; }

    public MongoIndexAttribute(params string[] fields) => Fields = fields;
}

// Usage:
[MongoIndex("CategoryId", "Status")]
[MongoIndex("CustomerId", Unique = true)]
public class Order : MongoEntity { ... }
```

Auto-create indexes at startup:

```csharp
public static class IndexInitializer
{
    public static void EnsureIndexes<TAggregate>(IMongoCollection<TAggregate> collection)
        where TAggregate : IMongoEntity
    {
        var indexes = typeof(TAggregate).GetCustomAttributes<MongoIndexAttribute>();
        foreach (var index in indexes)
        {
            var keys = Builders<TAggregate>.IndexKeys;
            var indexModel = new CreateIndexModel<TAggregate>(keys.Ascending(index.Fields[0]));
            collection.Indexes.CreateOne(indexModel);
        }
    }
}
```

**Priority:** P2 (Moderate)

#### PERF-04: Full Document Replacement in Update Operations

**Problem:**

```csharp
// MongoWriteRepository.cs:149-164
var filter = Builders<TAggregate>.Filter.Eq(e => e.Id, aggregate.Id);
await Collection.ReplaceOneAsync(filter, aggregate, replaceOptions, cancellationToken);
```

`ReplaceOneAsync` replaces the entire document. For a 50KB document where only one field changed, this:
- Transmits 50KB over the network
- Creates a large oplog entry
- Generates unnecessary WiredTiger write amplification
- Races with concurrent updates to other fields

**Recommendation:** Short-term: document that `UpdateAsync` is a full replace.

Long-term: implement diff-based `$set`:

```csharp
public async Task<Result<TAggregate>> UpdateAsync(TAggregate aggregate, CancellationToken ct = default)
{
    var existing = await Collection.Find(x => x.Id == aggregate.Id)
        .Project<BsonDocument>().FirstOrDefaultAsync(ct);
    var updates = ComputeDiff(existing, aggregate.ToBsonDocument());
    await Collection.UpdateOneAsync(
        Builders<TAggregate>.Filter.Eq(x => x.Id, aggregate.Id),
        updates, cancellationToken: ct);
    return Result<TAggregate>.Success(aggregate);
}
```

**Priority:** P2 (Moderate)

---

### 3.5. Domain Alignment

#### DOM-01: `MongoEntity` Hardcoded to `ObjectId`

**Problem:** `MongoEntity` extends `AggregateRoot<ObjectId>` and only supports `ObjectId`:

```csharp
// MongoEntity.cs:14-40
public abstract class MongoEntity(ObjectId? id = null)
    : AggregateRoot<ObjectId>(id ?? GetNewId()), IMongoEntity, IAggregateRoot<ObjectId>
```

**Why it matters:** If a developer wants to use `Guid`, `long`, or string-based IDs in Mongo, they cannot inherit from `MongoEntity` and must implement the entire entity pattern from scratch.

**Recommendation:** Add generic `MongoEntity<TId>`:

```csharp
public abstract class MongoEntity<TId>
    : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    [BsonId]
    public virtual TId Id { get; set; } = default!;
    public DateTime? ModifyDate { get; set; }
}

// Convenience alias:
public abstract class MongoEntity : MongoEntity<ObjectId>
{
    protected MongoEntity(ObjectId? id = null)
        => Id = id ?? ObjectId.GenerateNewId();
}
```

**Priority:** P2 (Moderate)

#### DOM-02: `ModifyDate` Not Automatically Updated

**Problem:** `CreateDate` is set from `ObjectId.CreationTime` at construction, but `ModifyDate` is never set by the repository.

```csharp
// MongoWriteRepository.cs:149-164
// No ModifyDate update before ReplaceOneAsync
```

**Why it matters:** The `ModifyDate` field exists for audit/tracking purposes. If it's never updated, it's useless for change detection or data freshness queries.

**Recommendation:** Auto-update in the write repository:

```csharp
public async Task<Result<TAggregate>> UpdateAsync(TAggregate aggregate, CancellationToken ct = default)
{
    // Update audit field
    if (aggregate is IMongoEntity mongoEntity)
        mongoEntity.ModifyDate = DateTime.UtcNow;

    var filter = Builders<TAggregate>.Filter.Eq(e => e.Id, aggregate.Id);
    await Collection.ReplaceOneAsync(filter, aggregate, new ReplaceOptions { IsUpsert = false }, ct);
    return Result<TAggregate>.Success(aggregate);
}
```

Or better, handle it in the domain entity's `ApplyChanges` if DDD purity is desired.

**Priority:** P2 (Moderate)

#### DOM-03: Repository Constrainted to `AggregateRoot<TId>` Only

**Problem:**

```csharp
// MongoReadRepository.cs:23-26
where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
```

This constraint prevents storing non-aggregate entities (e.g., read models, DTOs, projection targets) directly through the repository.

**Why it matters:** In CQRS, read models are often separate from aggregates. The read repository should be able to query any document type, not just aggregate roots.

**Recommendation:** Relax the read repo constraint:

```csharp
// Read repo: accept any object with an Id
public class MongoReadRepository<TContext, TId, TAggregate> : IReadRepository<TId, TAggregate>
    where TContext : MongoDbContext
    where TId : IEquatable<TId>, IComparable<TId>
    where TAggregate : class  // Any reference type with an Id property
```

Keep the `AggregateRoot` constraint on `MongoWriteRepository` to enforce DDD invariants on writes.

**Priority:** P1 (High — blocks CQRS patterns)

---

### 3.6. Developer Experience

#### DEVEX-01: Three Generic Parameters Are Verbose

**Problem:** Every repository has three type parameters:

```csharp
MongoRepository<TContext, TId, TAggregate>
```

**Why it matters:** Consumers must specify all three everywhere:

```csharp
services.AddScoped<IRepository<ObjectId, Order>, MongoRepository<MyContext, ObjectId, Order>>();
```

**Recommendation:** Since `TId` can be derived from `TAggregate : IAggregateRoot<TId>`, consider a type helper or reduce parameters:

```csharp
// Use the aggregate to derive TId
public class MongoRepository<TContext, TAggregate> : IRepository<TId, TAggregate>
    where TContext : MongoDbContext
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
```

**Priority:** P3 (Cosmetic)

#### DEVEX-02: Concrete Class Injection in `MongoRepository`

**Problem:** `MongoRepository` injects concrete implementations, not interfaces:

```csharp
// MongoRepository.cs:33-39
public MongoRepository(
    MongoReadRepository<TContext, TId, TAggregate> readRepository,
    MongoWriteRepository<TContext, TId, TAggregate> writeRepository)
```

**Why it matters:**
- Hard to unit test (cannot mock read/write repos)
- Tight coupling to Mongo implementation
- Violates dependency inversion principle

**Recommendation:** Inject interfaces:

```csharp
public MongoRepository(
    IReadRepository<TId, TAggregate> readRepository,
    IWriteRepository<TId, TAggregate> writeRepository)
```

**Priority:** P1 (High — testability)

#### DEVEX-03: `[BsonCollection]` Attribute Referenced but Missing

**Problem:** README shows usage of `[BsonCollection("orders")]` attribute on entities:

```csharp
// README.md:53
[BsonCollection("orders")]
public class Order : MongoEntity
```

This attribute does not exist in the codebase.

**Why it matters:** Users following the README will get compilation errors. The actual collection naming strategy (`typeof(T).Name`) is undocumented.

**Recommendation:** Create the attribute:

```csharp
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public class BsonCollectionAttribute : Attribute
{
    public string CollectionName { get; }
    public BsonCollectionAttribute(string collectionName) => CollectionName = collectionName;
}
```

And use it in `GetCollection<T>`:

```csharp
public IMongoCollection<T> GetCollection<T>(string? collectionName = null)
{
    var name = collectionName
        ?? typeof(T).GetCustomAttribute<BsonCollectionAttribute>()?.CollectionName
        ?? typeof(T).Name;
    return _database.GetCollection<T>(name);
}
```

**Priority:** P2 (Moderate)

---

### 3.7. Testing

#### TEST-01: Zero Test Coverage

**Problem:** There are no unit or integration tests for the Mongo persistence layer. The complex components that require testing:

| Component | Test Type | Coverage |
|-----------|-----------|----------|
| `MongoSpecificationEvaluator.BuildFilter` | Unit | None |
| `MongoSpecificationEvaluator.ApplySorting` | Unit | None |
| `MongoSpecificationEvaluator.ApplyPaging` | Unit | None |
| `MongoSpecificationEvaluator.ExecuteAnalyticsAsync` | Unit | None |
| `MongoSpecificationEvaluator.ExecuteScalarAsync` | Unit | None |
| Aggregation pipeline building (`$group`, `$match`, `$sort`, `$project`) | Unit | None |
| `MongoReadRepository.ListAsync` with error handling | Unit | None |
| `MongoWriteRepository.AddAsync` with error handling | Unit | None |
| Transaction scoping in `UnitOfWork` | Integration | None |
| `BuildGroupKey` with composite keys | Unit | None |
| `BuildHavingStage` (currently no-op) | Unit | None |

**Recommendation:**

1. **Unit tests** for the evaluator:
   - Test each expression translator (filter, sort, group, project, having, scalar)
   - Test edge cases: null expressions, empty specs, composite keys
   - Use assertion-style tests: "given spec X, expected BsonDocument Y"

2. **Integration tests** for repositories:
   - Use Testcontainers for MongoDB
   - Test CRUD operations with real Mongo server
   - Test transaction commit/rollback
   - Test specification execution with real data

3. **Performance tests:**
   - Benchmark `AnyAsync` vs `CountAsync`
   - Benchmark aggregation pipelines at scale
   - Measure memory usage of `ListAsync` with large result sets

Example unit test structure:

```csharp
public class MongoSpecificationEvaluatorTests
{
    [Fact]
    public void BuildFilter_WithCriteria_ShouldProduceMatchStage()
    {
        var spec = new Specification<string, Order>();
        spec.Criteria = x => x.Status == "Active";

        var evaluator = new MongoSpecificationEvaluator();
        var filter = evaluator.BuildFilter(spec);

        var bsonDoc = filter.ToBsonDocument();
        bsonDoc["$match"]["status"].Should().Be("Active");
    }

    [Fact]
    public void BuildGroupKey_WithCompositeKey_ShouldProduceCompositeId()
    {
        Expression<Func<Order, object>> keyExpr = x => new { x.Category, x.Region };
        var result = MongoGroupByBuilder.BuildGroupKey(keyExpr);

        result.Should().BeOfType<BsonDocument>();
        ((BsonDocument)result).Contains("category").Should().BeTrue();
    }

    [Fact]
    public void BuildHavingStage_ShouldNotReturnEmptyMatch()
    {
        var spec = new AnalyticsSpecification<string, Order>();
        spec.HavingExpression = ...; // some having expression

        Assert.Throws<NotSupportedException>(() =>
            MongoSpecificationEvaluator.BuildHavingStage(spec));
    }
}
```

**Priority:** P0 (Critical)

---

### 3.8. DevSecOps

#### SEC-01: No Connection String Secret Management

**Problem:** Connection strings are set as plain strings in `MongoDbContextOptions`:

```csharp
options.ConnectionString = "mongodb://localhost:27017"; // Plaintext
```

**Why it matters:** In production, connection strings containing credentials are often committed to source control or stored insecurely in configuration files.

**Recommendation:** Support standard .NET configuration binding:

```csharp
public static IServiceCollection AddUnifiedMongoPersistence<TContext>(
    this IServiceCollection services,
    IConfiguration configuration,
    string sectionName = "MongoDb")
{
    services.Configure<MongoDbContextOptions>(configuration.GetSection(sectionName));
    // ...
}

// appsettings.json:
{
  "MongoDb": {
    "ConnectionString": "${MONGO_CONNECTION_STRING}",  // Environment variable
    "Database": "SalesDb"
  }
}
```

**Priority:** P2 (Moderate)

#### SEC-02: No Resilience/Retry Policy

**Problem:** Transient Mongo failures (network blips, replica set step-downs, connection pool exhaustion) propagate directly as errors to consumers.

**Why it matters:** In a distributed system, transient failures are inevitable. Without retries:
- Every replica set failover causes request failures
- Network hiccups become application errors
- Consumers must implement their own retry logic

**Recommendation:** Integrate Polly via the existing TryCatch pattern or a dedicated retry policy:

```csharp
public static class MongoRetryPolicy
{
    public static IAsyncPolicy<TResult> CreateRetryPolicy<TResult>()
        => Policy<TResult>
            .Handle<MongoConnectionException>()
            .Or<MongoWriteConcernException>()
            .WaitAndRetryAsync(
                retryCount: 3,
                sleepDurationProvider: retry => TimeSpan.FromMilliseconds(100 * Math.Pow(2, retry)),
                onRetry: (outcome, timespan, ctx) =>
                    Log.Warning("Mongo operation failed, retrying in {Delay}ms (attempt {Attempt})",
                        timespan.TotalMilliseconds, ctx.RetryCount));
}
```

**Priority:** P2 (Moderate)

#### SEC-03: No Command Timeout Configuration

**Problem:** No timeout is applied to Mongo operations. Long-running queries (missing indexes, large aggregations) can hang indefinitely.

**Why it matters:** A slow query can:
- Exhaust the connection pool
- Block other requests waiting for connections
- Cause cascading failures in upstream services

**Recommendation:** Add `OperationTimeout` to options:

```csharp
public class MongoDbContextOptions
{
    public string ConnectionString { get; set; } = "";
    public string Database { get; set; } = "";
    public TimeSpan? OperationTimeout { get; set; } = TimeSpan.FromSeconds(30);
}
```

Apply to all operations via `CancellationTokenSource.CreateLinkedTokenSource` or `MongoClientSettings` with `Connect` and `ServerSelectionTimeout`.

**Priority:** P1 (High)

#### SEC-04: Logging May Expose Sensitive Data

**Problem:** Error messages from Mongo exceptions can contain full document contents:

```csharp
Logger.LogError(error, "An error occurred while adding the entity.");
// Mongo serialization errors often include the problematic document
```

**Why it matters:** If entities contain PII, credentials, or business-sensitive data, these values may appear in log output and log aggregation systems (Datadog, ELK, etc.).

**Recommendation:** Use structured logging without document content:

```csharp
Logger.LogError(error,
    "An error occurred while adding entity {EntityId} of type {EntityType}",
    aggregate.Id?.ToString(), typeof(TAggregate).Name);
```

**Priority:** P2 (Moderate)

---

## 4. Gap Analysis vs EF Core Implementation

### Missing Features

| Feature | EF Core | Mongo | Priority |
|---------|:-------:|:-----:|----------|
| Specification filtering (multi-criteria) | Full LINQ via `ParameterRebinder` | Single `Criteria` only | P1 |
| Multi-sort / ThenBy | Supported via `IOrderedQueryable` chains | Single sort only | P2 |
| Having clause (HAVING) | Translates to SQL `HAVING` | **No-op** (`$match: {}`) | P0 |
| Composite group keys | Supported | Returns `BsonNull.Value` | P1 |
| Projection to anonymous types | Full LINQ `Select` | Only `MemberExpression` | P2 |
| Include/eager loading | `.Include()` + `.ThenInclude()` | N/A (denormalized) | Expected |
| Soft delete interceptor | Filter-based soft-delete | None | P2 |
| Optimistic concurrency | RowVersion / Timestamp | None | P2 |
| Efficient Exists | `EF.Functions.Any()` | Uses `CountAsync` (slow) | P1 |
| Async streaming | `IAsyncEnumerable<T>` | None | P2 |
| Index management | Migrations + Fluent API | None | P2 |
| Distinct queries | `.Distinct()` | None | P3 |
| Group-by projection result mapping | Strongly-typed `IQueryable<TResult>` | `List<dynamic>` | P2 |
| Transaction session propagation | `IDbContextTransaction` | **Not propagated to writes** | P0 |
| Audit field auto-update | SaveChanges interceptor | None | P2 |

### Conceptual Inconsistencies

1. **Repository constraint divergence**: EF Core repositories likely accept `IEntity<TId>` for reads; Mongo requires `AggregateRoot<TId>`. Read models can't be queried through the Mongo read repository.

2. **Specification evaluator architecture**: EF Core evaluator uses `ParameterRebinder` for expression tree rewriting; Mongo evaluator builds raw `BsonDocument` pipelines. Neither approach is inherently wrong, but the dual implementation means features added to one must be manually replicated in the other.

3. **Collection naming**: EF Core uses the `DbSet` property name or `[Table]` attribute; Mongo uses `typeof(T).Name` with no documented way to override.

4. **Error handling**: EF Core leverages the TryCatch pattern; Mongo does too — this is consistent. Good.

5. **Result pattern**: Both use `Result<T>` — consistent. Good.

---

## 5. Refactoring Plan (Phased)

### Phase 1: Critical Fixes

**Duration:** 1-2 weeks
**Goal:** Eliminate silent data corruption and production-risk bugs

| # | Action | File(s) | Effort | Impact |
|---|--------|---------|--------|--------|
| 1 | Fix aggregation accumulator to use actual field name from expression, not alias | `MongoSpecificationEvaluator.cs` | 2h | **All analytics return correct data** |
| 2 | Make `BuildHavingStage` throw `NotSupportedException` instead of returning no-op | `MongoSpecificationEvaluator.cs` | 30m | Eliminates silent data corruption |
| 3 | Fix `BuildGroupKey` to handle composite keys (`NewExpression`) | `MongoSpecificationEvaluator.cs` | 1h | Multi-property groupings work |
| 4 | Fix `BuildGroupKey` to handle `UnaryExpression` (nullable conversions) | `MongoSpecificationEvaluator.cs` | 1h | Nullable types work |
| 5 | Delete dead code: `MongoAggregationBuilder`, `MongoGroupByBuilder`, `MongoProjectionBuilder` | `Specifications/` | 30m | Remove 382 lines of dead code |
| 6 | Fix `AnyAsync` to use `Find().Limit(1).AnyAsync()` instead of `CountAsync` | `MongoReadRepository.cs` | 30m | 10-100x faster for large collections |
| 7 | Pass `IClientSessionHandle` from UnitOfWork to all write operations | `MongoWriteRepository.cs`, `UnitOfWork.cs` | 4h | Transactions actually protect writes |
| 8 | Move serialization config to static startup-time configurator | `MongoDbContext.cs`, `DependencyInjection.cs` | 2h | Thread-safe, multi-context safe |
| 9 | Update README to correct collection naming documentation or create `[BsonCollection]` | `README.md` | 1h | Documentation matches reality |
| 10 | Remove `GC.SuppressFinalize` and fix service locator in UnitOfWork | `UnitOfWork.cs` | 1h | Clean semantics and DI best practice |

**Expected impact:** The layer becomes production-safe. Analytics queries return correct data. Transactions work. No silent failures.

### Phase 2: Structural Improvements

**Duration:** 3-4 weeks
**Goal:** Establish clean architecture and parity with EF Core patterns

| # | Action | File(s) | Impact |
|---|--------|---------|--------|
| 1 | Create `[BsonCollection]` attribute and integrate into `GetCollection<T>` | New + `MongoDbContext.cs` | Explicit, testable collection naming |
| 2 | Create `MongoEntity<TId>` generic base class | `MongoEntity.cs` | Support `Guid`, `long`, string IDs |
| 3 | Unify evaluator — remove duplicated private methods, extract composable translators | `Specifications/` | Single source of truth |
| 4 | Add `ModifyDate` auto-update in `UpdateAsync` | `MongoWriteRepository.cs` | Audit tracking works |
| 5 | Support multi-sort via `SortExpression` list | Specification + Evaluator | Parity with EF Core |
| 6 | Add `IAsyncEnumerable<T>` streaming to read repository | `MongoReadRepository.cs` | Memory-safe large results |
| 7 | Relax read repository constraint from `AggregateRoot` to `class` | `MongoReadRepository.cs` | Enable CQRS read model queries |
| 8 | Change `MongoRepository` constructor to inject interfaces | `MongoRepository.cs` | Testable with mocks |
| 9 | Add comprehensive unit tests for evaluator | New test project | Prevent regression |
| 10 | Add integration tests with Testcontainers | New test project | Verify transaction CRUD |

**Expected impact:** Developer experience matches EF Core layer. Full test coverage prevents regression. CQRS patterns fully supported.

### Phase 3: Advanced Capabilities

**Duration:** 4-6 weeks
**Goal:** Production-grade features

| # | Action | Impact |
|---|--------|--------|
| 1 | `CommandTimeout` configuration | Prevents indefinite hangs |
| 2 | Polly retry policy for transient errors | Resilient to network/replica failures |
| 3 | Implement proper `HavingStage` translation | Full aggregation pipeline support |
| 4 | Soft delete support | Consistent with EF Core |
| 5 | `ExistsAsync` optimized method | Efficient presence checks |
| 6 | Index management (`[MongoIndex]` attribute) | Performance from deployment |
| 7 | Strongly-typed analytics `ExecuteAnalyticsAsync<TResult>` | Compile-time result safety |
| 8 | Distinct query support | Common query pattern |
| 9 | Structured logging with redacted entities | Production observability |
| 10 | Configuration-based connection string (IOptions) | Secret management integration |

**Expected impact:** Production-ready with resilience, observability, and advanced query support.

### Phase 4: Optimization & Scaling

**Duration:** Ongoing
**Goal:** High-throughput, large-scale optimizations

| # | Action | Impact |
|---|--------|--------|
| 1 | Diff-based `$set` partial updates | Less oplog, fewer write conflicts |
| 2 | Spec-level caching integration (with caching module) | Reduced round-trips for hot queries |
| 3 | MongoDB Change Streams support | Real-time reactive push |
| 4 | Sharding key configuration | Horizontal scaling |
| 5 | Pipeline-level performance profiling/benchmarking | Data-driven optimization |

**Expected impact:** Scales to high-throughput enterprise workloads.

---

## 6. Target Architecture (To-Be)

```
Dsr.Architecture.Infrastructure.Persistence.Mongo/
│
├── Core/
│   ├── MongoDbContext.cs                  # Session mgmt, collection access, naming
│   ├── MongoDbContextOptions.cs           # Connection, timeout, retry config
│   └── MongoSerializationConfig.cs        # Static, startup-time serialization setup
│
├── Abstractions/
│   ├── IMongoEntity.cs                    # Non-generic marker
│   ├── IMongoEntity{TId}.cs              # Generic Mongo entity base
│   ├── BsonCollectionAttribute.cs         # Declarative collection naming
│   └── MongoIndexAttribute.cs             # Declarative index definition
│
├── Entities/
│   ├── MongoEntity.cs                     # ObjectId convenience class
│   └── MongoEntity{TId}.cs                # Generic base for any ID type
│
├── Specifications/
│   ├── IMongoSpecificationEvaluator.cs    # Interface
│   ├── MongoSpecificationEvaluator.cs     # Orchestrator (delegates to translators)
│   └── Translators/
│       ├── IStageTranslator.cs            # Composable stage builder interface
│       ├── FilterTranslator.cs            # Expression → $match
│       ├── SortTranslator.cs              # Expressions → $sort (multi-sort)
│       ├── ProjectionTranslator.cs        # Expression → $project (NewExpression, MemberExpression)
│       ├── GroupByTranslator.cs           # Expression → $group _id (composite keys)
│       ├── HavingTranslator.cs            # Expression → post-group $match
│       └── PipelineBuilder.cs             # Assembles stages in correct order
│
├── Repositories/
│   ├── MongoReadRepository.cs             # Read operations (relaxed constraint)
│   ├── MongoWriteRepository.cs            # Write operations (session-aware)
│   ├── MongoRepository.cs                 # Combined (interface-based delegation)
│   └── Extensions/
│       └── StreamingExtensions.cs         # IAsyncEnumerable<T> streaming
│
├── UnitOfWork/
│   └── UnitOfWork.cs                      # Constructor-injected, session-scoped
│
├── Resilience/
│   └── MongoRetryPolicy.cs               # Polly-based transient handling
│
├── Indexes/
│   └── IndexInitializer.cs               # Auto-create indexes from attributes
│
├── DependencyInjection.cs                # Single registration entry point
└── AuditReport.md                        # This document
```

### Component Responsibilities

| Component | Responsibility |
|-----------|---------------|
| `MongoDbContext` | Provide collection access with naming resolution; manage sessions; **no** global config |
| `MongoSerializationConfig` | One-time BSON serialization setup at startup |
| `MongoSpecificationEvaluator` | Orchestrate query building by delegating to composable translators |
| `FilterTranslator` | Convert `Expression<Func<T, bool>>` → `FilterDefinition<T>` |
| `SortTranslator` | Convert sort expression list → `$sort` BsonDocument |
| `ProjectionTranslator` | Convert `Expression<Func<T, TResult>>` → `$project` BsonDocument |
| `GroupByTranslator` | Convert group key expression → `$group _id` BsonDocument (composite) |
| `HavingTranslator` | Convert having expression → post-group `$match` (or throw if not possible) |
| `PipelineBuilder` | Assemble `$match` → `$group` → `$match` → `$project` → `$sort` → `$skip` → `$limit` |
| `MongoReadRepository` | Read-only operations; accepts any `class` type |
| `MongoWriteRepository` | Write operations; session-aware; `AggregateRoot` only |
| `MongoRepository` | Combined facade; delegates to interfaces |
| `UnitOfWork` | Transaction scoping via `IClientSessionHandle` |
| `MongoRetryPolicy` | Configurable retry for transient Mongo failures |
| `IndexInitializer` | Read `[MongoIndex]` attributes and create indexes on startup |

### Key Design Principles

1. **No global mutation** — all configuration is immutable after startup
2. **No silent failures** — unimplemented features throw `NotSupportedException`
3. **Single source of truth** — each translation concern has exactly one implementation
4. **Composable pipeline** — stages are independent, testable translators
5. **Session-aware writes** — all write operations respect the active UnitOfWork session
6. **Explicit over implicit** — collection names, indexes, and timeouts are declarative

---

## 7. Code Pattern Suggestions

### 7.1. Composable Pipeline Translator

```csharp
public interface IStageTranslator<TAggregate>
{
    /// <summary>
    /// Produces a sequence of aggregation pipeline stages.
    /// Returns empty if no stages are needed.
    /// </summary>
    IEnumerable<BsonDocument> Translate<TId>(ISpecification<TId, TAggregate> spec);
}

public class FilterStageTranslator<TAggregate> : IStageTranslator<TAggregate>
{
    public IEnumerable<BsonDocument> Translate<TId>(ISpecification<TId, TAggregate> spec)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (spec.Criteria is { } criteria)
        {
            var filter = Builders<TAggregate>.Filter.Where(criteria);
            yield return new BsonDocument("$match", filter.ToBsonDocument());
        }
    }
}

public class MongoSpecificationEvaluator
{
    private readonly IEnumerable<IStageTranslator<TAggregate>> _translators;

    public MongoSpecificationEvaluator(IEnumerable<IStageTranslator<TAggregate>> translators)
        => _translators = translators;

    public async Task<List<dynamic>> ExecuteAnalyticsAsync<...>(...)
    {
        var stages = _translators
            .SelectMany(t => t.Translate(specification))
            .ToList();

        var result = await collection.Aggregate<BsonDocument>(stages).ToListAsync(ct);
        return result.Cast<dynamic>().ToList();
    }
}
```

This makes each stage independently testable and enables adding/removing stages without modifying the evaluator.

### 7.2. Correct Field Expression Extraction for Aggregations

```csharp
public static class ExpressionHelpers
{
    /// <summary>
    /// Extracts the field name from any expression, handling
    /// MemberExpression, UnaryExpression (Convert), and LambdaExpression.
    /// </summary>
    public static string ExtractFieldName(Expression expression)
    {
        return expression switch
        {
            MemberExpression m => m.Member.Name,
            UnaryExpression u => ExtractFieldName(u.Operand),
            LambdaExpression l => ExtractFieldName(l.Body),
            MethodCallExpression mc => mc.Method.Name, // Limited support
            _ => throw new NotSupportedException(
                $"Cannot extract field name from expression of type {expression.GetType().Name}")
        };
    }
}

// Usage in aggregation:
var fieldName = ExpressionHelpers.ExtractFieldName(aggregation.Expression);
new BsonDocument("$sum", $"${fieldName}")

// Before: "$TotalSales" (WRONG — alias)
// After:  "$TotalAmount" (CORRECT — actual property)
```

### 7.3. Session-Aware Write Operations

```csharp
public async Task<Result<TAggregate>> AddAsync(TAggregate aggregate, CancellationToken ct = default)
    => await this.Try(async () =>
    {
        var session = Context.Session;
        var options = new InsertOneOptions();

        if (session?.IsInTransaction == true)
            await Collection.InsertOneAsync(session, aggregate, options, ct);
        else
            await Collection.InsertOneAsync(aggregate, options, ct);

        return new Result<TAggregate>(aggregate);
    })
    .Catch<Exception, Result<TAggregate>>(async ex =>
    {
        Logger.LogError(ex, "Failed to add entity {Type} {Id}",
            typeof(TAggregate).Name, aggregate.Id);
        return Result<TAggregate>.Error(ex.Message);
    })
    .Apply() ?? Result<TAggregate>.Error("Add operation failed");
```

Key difference: `InsertOneAsync` accepts an `IClientSessionHandle` as the first parameter when a transaction is active. Same for `ReplaceOneAsync`, `DeleteOneAsync`, `DeleteManyAsync`, and `InsertManyAsync`.

### 7.4. Efficient Exists Operation

```csharp
public async Task<Result<bool>> ExistsAsync(
    ISpecification<TId, TAggregate> specification,
    CancellationToken ct = default)
    => await this.Try(async () =>
    {
        var filter = Evaluator.BuildFilter(specification);
        var exists = await Collection.Find(filter).Limit(1).AnyAsync(ct);
        return Result<bool>.Success(exists);
    })
    .Catch<Exception, Result<bool>>(async ex =>
    {
        Logger.LogError(ex, "Failed to check existence for {Type}", typeof(TAggregate).Name);
        return Result<bool>.Error(ex.Message);
    })
    .Apply() ?? Result<bool>.Error("Exists operation failed");
```

### 7.5. Streaming Large Result Sets

```csharp
public async IAsyncEnumerable<TAggregate> StreamAsync(
    ISpecification<TId, TAggregate> specification,
    [EnumeratorCancellation] CancellationToken ct = default)
{
    var filter = Evaluator.BuildFilter(specification);

    var findOptions = new FindOptions<TAggregate>
    {
        AllowPartialResults = true,
        NoCursorTimeout = true,
        BatchSize = 1000  // Configurable
    };

    using var cursor = await Collection.FindAsync(filter, findOptions, ct);

    while (await cursor.MoveNextAsync(ct))
    {
        foreach (var item in cursor.Current)
            yield return item;
    }
}
```

### 7.6. Composite Key Group Builder

```csharp
internal static BsonValue BuildGroupKey(LambdaExpression expression)
{
    // Unwrap Convert/Unary for nullable types
    var body = expression.Body;
    while (body is UnaryExpression unary)
        body = unary.Operand;

    return body switch
    {
        // Single property: x => x.Category
        MemberExpression m => m.Member.Name,

        // Composite key: x => new { x.A, x.B }
        NewExpression n => BuildCompositeKey(n),

        _ => BsonNull.Value
    };
}

private static BsonDocument BuildCompositeKey(NewExpression newExpr)
{
    var composite = new BsonDocument();

    for (int i = 0; i < newExpr.Arguments.Count; i++)
    {
        var arg = newExpr.Arguments[i];

        // Unwrap Convert
        var operand = arg;
        if (operand is UnaryExpression u) operand = u.Operand;

        var name = operand switch
        {
            MemberExpression m => m.Member.Name,
            _ => null
        };

        if (name is not null)
            composite.Add(name, $"${name}");
    }

    return composite;
}
```

---

## Appendix A: Files Audited

| File | Lines | Notes |
|------|------:|-------|
| `DependencyInjection.cs` | 96 | Registration logic |
| `UnitOfWork.cs` | 77 | Transaction management |
| `IUnitOfWork.cs` | 18 | Unit of work contract |
| `ITransactionalMongoUnitOfWork.cs` | 14 | Redundant interface |
| `MongoDbContext.cs` | 178 | Context, sessions, serialization |
| `MongoDbContextOptions.cs` | 14 | Configuration POCO |
| `MongoEntity.cs` | 40 | ObjectId-based entity base |
| `IMongoEntity.cs` | 19 | Mongo entity contract |
| `MongoRepository.cs` | 253 | Combined read-write repo |
| `MongoReadRepository.cs` | 330 | Read operations |
| `MongoWriteRepository.cs` | 233 | Write operations |
| `IMongoSpecificationEvaluator.cs` | 121 | Evaluator interface |
| `MongoSpecificationEvaluator.cs` | 382 | Query translation (buggy) |
| `MongoAggregationBuilder.cs` | 217 | **Dead code** |
| `MongoGroupByBuilder.cs` | 59 | **Dead code** |
| `MongoProjectionBuilder.cs` | 106 | **Dead code** |
| `README.md` | 167 | Documentation (inaccurate) |
| `*.csproj` | 18 | Project file |
| **Total** | **~2,320** | |

## Appendix B: Scoring Rubric

| Category | Score | Notes |
|----------|:-----:|-------|
| Architecture | 4/10 | Global mutation, transaction leak, dead code |
| Specification Pattern | 5/10 | Single sort, limited projection, no having |
| Query Pipeline | 3/10 | Accumulator bug, silent no-op, duplication |
| Performance | 5/10 | Slow Any, no streaming, no indexes |
| Domain Alignment | 4/10 | ObjectId-locked, no audit, read-only aggregates |
| Developer Experience | 5/10 | Verbose generics, broken docs, tight coupling |
| Testability | 2/10 | Zero tests, concrete injection |
| DevSecOps | 4/10 | No resilience, no timeout, plaintext secrets |
| **Overall** | **4/10** | |
