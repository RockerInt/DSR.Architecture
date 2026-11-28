# Mongo Persistence Layer — Final Architectural Redesign (Plan 3)

**Author:** Principal Architect
**Date:** 2026-04-07
**Status:** Draft — pending review
**Scope:** `Dsr.Architecture.Infrastructure.Persistence.Mongo`
**Supersedes:** `Mongo-Refactor-Plan.md`, `Mongo-Refactor-Plan2.md`

---

## TABLE OF CONTENTS

1. [Executive Summary](#1--executive-summary)
2. [Final Architecture Overview](#2--final-architecture-overview)
3. [Core Contracts](#3--core-contracts)
4. [Query Model — 3 Levels + Escape Hatch](#4--query-model--3-levels--escape-hatch)
5. [Pipeline Design](#5--pipeline-design)
6. [Transaction Model](#6--transaction-model)
7. [Indexing Strategy](#7--indexing-strategy)
8. [Observability & Resilience](#8--observability--resilience)
9. [Refactoring Plan (Phased)](#9--refactoring-plan-phased)
10. [Risks & Trade-offs](#10--risks--trade-offs)

---

## 1 - Executive Summary

### What Changed vs Previous Plans

Plan 2 was solid in its core direction (native Mongo types over EF emulation, explicit aggregations, session-aware writes). However, it still left **critical architectural gaps** that would cause production incidents:

| # | Gap in Plan 2 | Plan 3 Fix |
|:--|:-------------|:-----------|
| 1 | `IMongoReadRepository<T>` still hardcoded `ISpecification<ObjectId, T>` — ObjectId-only repositories | **Decoupled Specification from repository** — Specification becomes a thin filter adapter; IDs are never exposed on the contract |
| 2 | No formal level separation between Specification / Query / Aggregation — risk of misuse | **Explicit 3-level model** (Specification → MongoQuery → Aggregation) with documented boundaries and compile-time contracts |
| 3 | No dual-mode update strategy — only implicit $set via `UpdateDefinition` | **Both `ReplaceOneAsync` and `UpdateOneAsync(UpdateDefinition)`** explicitly exposed in the write contract |
| 4 | Escape hatch not formally defined — developers would bypass the layer entirely | **`IMongoDbContext.GetCollection<T>()`** is a first-class citizen, documented for edge cases |
| 5 | No index management strategy — collections grow without index governance | **Declarative `[MongoIndex]` attribute** + startup initialization system |
| 6 | Observability was mentioned but not structured | **Structured logging + operation timing + Polly-based retry for reads** — all built-in, zero effort for consumers |
| 7 | `MongoAggregationBuilder` existed but no streaming aggregation cursor | **Added `AggregateStreamAsync<TResult>()`** → `IAsyncEnumerable<TResult>` for large aggregation result sets |
| 8 | No max-result enforcement on `ListAsync` — unbounded queries possible | **Hard cap enforcement** (configurable, default 10,000) to prevent OOM |

### Why This Design Is Production-Safe

1. **Mongo-native, not EF-emulated.** Every abstraction maps 1:1 to a MongoDB concept. No LINQ-to-aggregation magic that breaks silently.
2. **Fail-fast boundaries.** Specifications throw on unsupported features instead of silently truncating.
3. **Session-aware by default.** All write operations automatically participate in transactions if one is active.
4. **Observable by default.** Every query emits structured logs with operation type, collection, and duration. No PII.
5. **Resilient.** Transient transaction errors are retried with exponential backoff. Read operations use Polly retry on transient failures.
6. **No cursor leaks.** `NoCursorTimeout = false`. Streaming uses `IAsyncEnumerable` with proper disposal.
7. **CQRS-aligned.** Read repositories accept `T : class` (any DTO). Write repositories are constrained to entities via `IMongoEntity`.

---

## 2 - Final Architecture Overview

### Layer Responsibilities

```
┌─────────────────────────────────────────────────────┐
│  Application Layer                                  │
│  - Command/Query Handlers                           │
│  - Specifications (simple filters only)             │
│  - MongoAggregationBuilder for pipelines            │
│  - MongoQuery<T>.Create() for complex queries       │
└─────────────────────────────────────────────────────┘
                          │
                          ▼
┌─────────────────────────────────────────────────────┐
│  Infrastructure.Persistence.Mongo                   │
│                                                     │
│  Abstractions/                                      │
│    IMongoQuery<T>        ← FilterDefinition-based   │
│    IMongoAggregation<T>  ← BsonDocument pipeline    │
│                                                     │
│  Repositories/                                      │
│    IMongoReadRepository<T>    → T : class (any DTO) │
│    IMongoWriteRepository<T>   → T : IMongoEntity    │
│                                                     │
│  UnitOfWork/                                        │
│    IMongoUnitOfWork           → session + retry     │
│                                                     │
│  Core/                                              │
│    MongoDbContext             → collection factory   │
│    MongoDbContextOptions      → config + TX options  │
│                                                     │
│  Observability/                                     │
│    MongoTelemetry             → ILogger + Stopwatch  │
│    MongoResilienceOptions     → Polly policies       │
│                                                     │
│  Indexing/                                          │
│    MongoIndexAttribute        → declarative indexes  │
│    MongoIndexInitializer      → startup index mgmt   │
└─────────────────────────────────────────────────────┘
                          │
                          ▼
┌─────────────────────────────────────────────────────┐
│  MongoDB Server (replica set recommended)           │
│  - Driver: MongoDB.Driver 3.x                       │
│  - RetryReads = true, RetryWrites = true            │
|  - Connection: pooled, max 100                      │
└─────────────────────────────────────────────────────┘
```

### Final File Tree

```
Dsr.Architecture.Infrastructure.Persistence.Mongo/
│
├── Core/
│   ├── MongoDbContext.cs                  # Collection factory, database commands, NO global config
│   └── MongoDbContextOptions.cs           # ConnectionString, Database, OperationTimeout,
│   │                                      # TransactionOptions, MaxResultsPerQuery
│
├── Serialization/
│   └── MongoSerializationConfigurator.cs  # Static, one-time, assembly-scoped BSON setup
│
├── Abstractions/
│   ├── IMongoQuery.cs                     # FilterDefinition + Sort + Projection + Skip/Limit
│   └── IMongoAggregation.cs               # IReadOnlyList<BsonDocument> pipeline stages
│
├── Builders/
│   └── MongoAggregationBuilder.cs         # Fluent pipeline builder (sealed)
│                                          # Match, Group, Sort, Project, Unwind, Limit, Skip,
│                                          # Lookup, AddFields, Out, Merge, Count
│
├── Models/
│   ├── MongoQuery.cs                      # Concrete IMongoQuery<T> (sealed, internal)
│   └── MongoAggregation.cs                # Concrete IMongoAggregation<T> adapter (sealed, internal)
│
├── Repositories/
│   ├── IMongoReadRepository.cs            # Read contract — T : class
│   ├── MongoReadRepository.cs             # Read implementation
│   ├── IMongoWriteRepository.cs           # Write contract — T : class
│   └── MongoWriteRepository.cs            # Write implementation (session-aware)
│
├── UnitOfWork/
│   ├── IMongoUnitOfWork.cs                # Session + transaction contract
│   └── MongoUnitOfWork.cs                 # Transaction implementation (with retry)
│
├── Indexing/
│   ├── MongoIndexAttribute.cs             # Declarative index definitions
│   └── MongoIndexInitializer.cs           # Startup index initialization
│
├── Observability/
│   ├── MongoTelemetry.cs                  # Structured logging + timing
│   └── MongoResilienceOptions.cs          # Polly retry configuration
│
├── Attributes/
│   └── BsonCollectionAttribute.cs         # Custom collection naming
│
├── Entities/
│   ├── IMongoEntity.cs                    # Convenience interface — ObjectId-based
│   └── MongoEntity.cs                     # Convenience base class — ObjectId-based
│
├── DependencyInjection.cs                 # Single registration entry point
└── README.md                              # Updated documentation
```

### Files Deleted (No Replacement)

| File | Reason |
|------|--------|
| `ITransactionalMongoUnitOfWork.cs` | Redundant — all transaction logic in `IMongoUnitOfWork` |
| `UnitOfWork.cs` (current) | Service locator anti-pattern, session leak, no retry |
| `MongoRepository.cs` | Delegation-only wrapper |
| `Specifications/MongoSpecificationEvaluator.cs` | Dead code with aggregation bugs |
| `Specifications/IMongoSpecificationEvaluator.cs` | Dead code |
| `Specifications/MongoAggregationBuilder.cs` | Broken, replaced by new builder |
| `Specifications/MongoGroupByBuilder.cs` | Dead code |
| `Specifications/MongoProjectionBuilder.cs` | Dead code |

### Net Effect

- **DELETE:** 8 files (~1,000+ lines of dead/duplicated code)
- **REWRITE:** 5 files (`MongoDbContext`, `MongoReadRepository`, `MongoWriteRepository`, `UnitOfWork`, `DependencyInjection`)
- **NEW:** 7 files (~800 lines of clean, correct code)
- **KEEP (minor tweaks):** `IMongoEntity`, `MongoEntity`, `MongoDbContextOptions`, `BsonCollectionAttribute`

---

## 3 - Core Contracts

### 3.1 IMongoReadRepository<T>

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Read operations against a MongoDB collection.
/// Supports four query styles:
/// 1) ISpecification — simple filter + sort + page (backed by domain specs)
/// 2) IMongoQuery — Mongo-native query using FilterDefinition
/// 3) Server-side projection to DTO types via LINQ3
/// 4) IMongoAggregation — arbitrary aggregation pipelines
///
/// T is NOT constrained to AggregateRoot or IMongoEntity.
/// Works with arbitrary DTOs for CQRS read models.
/// </summary>
public interface IMongoReadRepository<T>
    where T : class
{
    // ─── LEVEL 1: Specification (simple filter + sort + paginate) ───
    // Strictly limited: Criteria (Expression), Skip, Take, single OrderBy.
    // Throws NotSupportedException on unsupported features.

    Task<Result<IEnumerable<T>>> ListAsync(
        ISpecification<T> specification,
        CancellationToken ct = default);

    Task<Result<T?>> FirstAsync(
        ISpecification<T> specification,
        CancellationToken ct = default);

    Task<Result<int>> CountAsync(
        ISpecification<T> specification,
        CancellationToken ct = default);

    Task<Result<bool>> AnyAsync(
        ISpecification<T> specification,
        CancellationToken ct = default);

    // ─── LEVEL 2: MongoQuery (driver-native Find abstraction) ───
    // FilterDefinition, SortDefinition, ProjectionDefinition.
    // Cover 80% of real-world queries safely and efficiently.

    Task<Result<IEnumerable<T>>> ListAsync(
        IMongoQuery<T> query,
        CancellationToken ct = default);

    /// <summary>
    /// Projects results to a different type via server-side LINQ3 projection.
    /// </summary>
    Task<Result<IEnumerable<TResult>>> ListAsync<TResult>(
        IMongoQuery<T> query,
        Expression<Func<T, TResult>> projection,
        CancellationToken ct = default)
        where TResult : class;

    Task<Result<T?>> FirstAsync(
        IMongoQuery<T> query,
        CancellationToken ct = default);

    Task<Result<TProjected?>> FirstOrDefaultAsync<TResult, TProjected>(
        IMongoQuery<T> query,
        Expression<Func<T, TProjected>> projection,
        CancellationToken ct = default)
        where TResult : class
        where TProjected : class;

    // ─── LEVEL 3: Aggregation (advanced / real power) ───
    // Pipeline-based, no LINQ-to-aggregation translation.

    /// <summary>
    /// Execute aggregation pipeline. Returns raw BsonDocument results.
    /// Use when result shape is unknown or dynamic.
    /// </summary>
    Task<Result<IEnumerable<BsonDocument>>> AggregateAsync(
        IMongoAggregation<T> aggregation,
        CancellationToken ct = default);

    /// <summary>
    /// Execute aggregation pipeline and deserialize to typed results.
    /// Uses MongoDB driver's serializer for automatic deserialization.
    /// </summary>
    Task<Result<IEnumerable<TResult>>> AggregateAsync<TResult>(
        IMongoAggregation<T> aggregation,
        CancellationToken ct = default)
        where TResult : class;

    Task<TResult> AggregateScalarAsync<TResult>(
        IMongoAggregation<T> aggregation,
        CancellationToken ct = default)
        where TResult : struct;

    // ─── LEVEL 3 (Streaming): Aggregation cursor for large result sets ───

    /// <summary>
    /// Stream aggregation results via IAsyncEnumerable.
    /// Use for pipelines that return large result sets.
    /// </summary>
    IAsyncEnumerable<TResult> StreamAsync<TResult>(
        IMongoAggregation<T> aggregation,
        CancellationToken ct = default)
        where TResult : class;

    // ─── LEVEL 4: Escape Hatch ───
    // Direct access to underlying IMongoCollection for edge cases
    // not covered by the above abstractions.

    /// <summary>
    /// Provides direct access to the underlying IMongoCollection.
    /// Use ONLY when the provided abstractions cannot express your query.
    /// Bypassing the abstraction means you are responsible for
    /// session handling, error handling, and resilience.
    /// </summary>
    IMongoCollection<T> Collection { get; }
}
```

**Key Design Decisions:**
- `T : class` — no inheritance constraint. Works with DTOs, read models, projection types.
- No sync wrappers — MongoDB is async-native; blocking calls cause thread pool starvation.
- `FirstAsync` instead of `GetAsync` — clearer intent, returns single result.
- The `Collection` property is the **escape hatch**: documented, intentional, and explicit.
- `ISpecification` uses a **thin adapter** — the repository translates only `Criteria`, `Skip`, `Take`, and single `OrderBy`.
- All specification methods throw on unsupported features: multi-sort, GroupBy, analytics.

### 3.2 IMongoWriteRepository<T>

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Write operations against a MongoDB collection.
/// All operations automatically participate in transactions
/// when an active session is present via IMongoUnitOfWork.
///
/// T is constrained to IMongoEntity — writes must be typed entities.
/// </summary>
public interface IMongoWriteRepository<T>
    where T : class, IMongoEntity
{
    // ─── Inserts ───

    Task<Result<T>> InsertOneAsync(
        T document,
        CancellationToken ct = default);

    Task<Result<IReadOnlyList<T>>> InsertManyAsync(
        IReadOnlyList<T> documents,
        CancellationToken ct = default);

    // ─── Updates — Dual Mode (Required) ───

    /// <summary>
    /// Partial update using UpdateDefinition.
    /// Caller specifies explicit $set, $inc, $unset operations.
    /// This is the PRIMARY update path — avoids sending entire documents.
    /// </summary>
    Task<Result<UpdateResult>> UpdateOneAsync(
        FilterDefinition<T> filter,
        UpdateDefinition<T> update,
        CancellationToken ct = default);

    /// <summary>
    /// Partial update affecting multiple matching documents.
    /// </summary>
    Task<Result<UpdateResult>> UpdateManyAsync(
        FilterDefinition<T> filter,
        UpdateDefinition<T> update,
        CancellationToken ct = default);

    /// <summary>
    /// Full document replacement.
    /// WARNING: Destructive — fields not present in the replacement document
    /// will be REMOVED from the stored document. Use ONLY when replacing
    /// the entire document state (e.g., aggregate root rehydration).
    /// </summary>
    Task<Result<ReplaceOneResult>> ReplaceOneAsync(
        T document,
        bool isUpsert = false,
        CancellationToken ct = default);

    // ─── Deletes ───

    Task<Result<DeleteResult>> DeleteOneAsync(
        FilterDefinition<T> filter,
        CancellationToken ct = default);

    Task<Result<DeleteResult>> DeleteManyAsync(
        FilterDefinition<T> filter,
        CancellationToken ct = default);
}
```

**Key Design Decisions:**
- `T : class, IMongoEntity` — write operations constrain to known entity types.
- **Dual-mode updates**: `UpdateOneAsync` (partial, $set-based) and `ReplaceOneAsync` (full replacement).
- `FilterDefinition<T>` for filters — no ObjectId hardcoding. Works with any ID type.
- `UpdateResult` and `DeleteResult` returned directly — consumers need `MatchedCount`, `ModifiedCount`, `DeletedCount`.

### 3.3 IMongoQuery<T>

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// LEVEL 2: A typed MongoDB query using Mongo driver-native types.
/// Uses FilterDefinition, SortDefinition, and ProjectionDefinition —
/// the types the driver actually accepts. No expression-to-BSON translation.
///
/// This covers ~80% of real-world queries: complex filters, multi-column
/// sorts, projections, and pagination — all safely and explicitly.
/// </summary>
public interface IMongoQuery<T>
    where T : class
{
    FilterDefinition<T>? Filter { get; }
    SortDefinition<T>? Sort { get; }
    ProjectionDefinition<T>? Projection { get; }
    int? Skip { get; }
    int? Limit { get; }
}
```

**Concrete implementation (sealed, internal):**

```csharp
internal sealed record MongoQuery<T> : IMongoQuery<T>
    where T : class
{
    public FilterDefinition<T>? Filter { get; init; }
    public SortDefinition<T>? Sort { get; init; }
    public ProjectionDefinition<T>? Projection { get; init; }
    public int? Skip { get; init; }
    public int? Limit { get; init; }

    /// <summary>
    /// Factory method for creating a new query.
    /// </summary>
    public static MongoQuery<T> Create(
        FilterDefinition<T>? filter = null,
        SortDefinition<T>? sort = null,
        ProjectionDefinition<T>? projection = null,
        int? skip = null,
        int? limit = null)
        => new()
        {
            Filter = filter,
            Sort = sort,
            Projection = projection,
            Skip = skip,
            Limit = limit
        };
}
```

**Why a record:** `record` gives us value-based equality by default, useful for testing and caching. The `init` properties ensure immutability after construction.

### 3.4 IMongoAggregation<T>

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// LEVEL 3: A typed MongoDB aggregation pipeline defined by explicit
/// BSON document stages. No expression tree → BSON translations.
/// The pipeline is a list of BsonDocument stages — what Mongo expects.
///
/// Use MongoAggregationBuilder for type-safe construction, or the
/// constructor directly for raw BSON (escape hatch within the escape hatch).
/// </summary>
public interface IMongoAggregation<T>
    where T : class
{
    IReadOnlyList<BsonDocument> Pipeline { get; }
}
```

**Concrete adapter (sealed, internal):**

```csharp
internal sealed class MongoAggregation<T> : IMongoAggregation<T>
    where T : class
{
    private readonly List<BsonDocument> _pipeline;

    public MongoAggregation(IReadOnlyList<BsonDocument> pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        _pipeline = new List<BsonDocument>(pipeline);
    }

    public IReadOnlyList<BsonDocument> Pipeline => _pipeline;
}
```

### 3.5 IMongoUnitOfWork

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Manages MongoDB sessions and transaction boundaries.
/// Scoped lifetime — one unit of work per request/operation scope.
///
/// IMPORTANT: Repositories MUST NOT cache session handles.
/// Always re-read UnitOfWork.Session on each operation.
/// After a rollback, the UoW is DEAD — cannot start another transaction.
/// </summary>
public interface IMongoUnitOfWork : IDisposable
{
    /// <summary>
    /// The current session handle. Null if no session has been started.
    /// Re-resolve on each repository call. Do not cache this reference.
    /// </summary>
    IClientSessionHandle? Session { get; }

    /// <summary>
    /// Whether the current session is in an active transaction.
    /// </summary>
    bool IsInTransaction { get; }

    /// <summary>
    /// Begins a new transaction. Idempotent — no-op if already in a transaction.
    /// </summary>
    Task BeginTransactionAsync(CancellationToken ct = default);

    /// <summary>
    /// Commits the current transaction. Retries on transient errors (max 3 attempts).
    /// </summary>
    Task CommitAsync(CancellationToken ct = default);

    /// <summary>
    /// Aborts the current transaction. Best-effort — errors are swallowed.
    /// After rollback, the UoW is permanently dead.
    /// </summary>
    Task RollbackAsync(CancellationToken ct = default);

    /// <summary>
    /// Executes an operation within a transaction with automatic retry logic.
    /// Retries up to 3 times on TransientTransactionError.
    /// </summary>
    Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken ct = default);

    /// <summary>
    /// Executes an operation within a transaction with automatic retry logic.
    /// Returns TResult. Retries up to 3 times on TransientTransactionError.
    /// </summary>
    Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken ct = default);
}
```

### 3.6 MongoDbContext

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Provides access to MongoDB collections and database-level operations.
/// Does NOT manage sessions or transactions — that's IMongoUnitOfWork's job.
/// Does NOT mutate global BSON configuration — that's MongoSerializationConfigurator's job.
/// </summary>
public class MongoDbContext
{
    private readonly IMongoDatabase _database;
    private readonly MongoDbContextOptions _options;

    public IMongoDatabase Database => _database;

    public MongoDbContext(
        MongoClient client,
        MongoDbContextOptions options)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.ConnectionString))
            throw new ArgumentException("ConnectionString is required.", nameof(options));
        if (string.IsNullOrWhiteSpace(options.Database))
            throw new ArgumentException("Database is required.", nameof(options));

        _options = options;
        _database = client.GetDatabase(options.Database);
    }

    /// <summary>
    /// Gets a MongoDB collection by type.
    /// Resolves the collection name from BsonCollectionAttribute if present,
    /// otherwise uses typeof(T).Name.
    /// </summary>
    /// <remarks>
    /// This is the LEVEL 4 escape hatch. Documented, intentional, and explicit.
    /// Consumers can use this for any MongoDB operation not covered by the
    /// repository abstractions.
    /// </remarks>
    public IMongoCollection<T> GetCollection<T>(string? name = null)
    {
        var collectionName = name
            ?? GetCollectionNameFromAttribute<T>()
            ?? typeof(T).Name;

        return _database.GetCollection<T>(collectionName);
    }

    private static string? GetCollectionNameFromAttribute<T>()
    {
        var attr = typeof(T).GetCustomAttribute<BsonCollectionAttribute>(false);
        return attr?.CollectionName;
    }
}
```

---

## 4 - Query Model — 3 Levels + Escape Hatch

This is the **most important** design decision. We define **four** query levels with explicit boundaries:

### LEVEL 1 — ISpecification<T>

**When to use:** Simple read queries that align with domain concepts.

**What it gives you:**
- `Criteria`: `Expression<Func<T, bool>>` — translated to `Builders<T>.Filter.Where()`
- `Skip` / `Take`: Pagination
- `OrderBy` / `OrderByDescending`: Single-column sorting

**What it DOES NOT support (throws NotSupportedException):**

| Feature | Exception Message |
|---------|------------------|
| ThenBy / multi-sort | `"Use IMongoQuery<T> for multi-column sorts. Specification only supports single-column ordering."` |
| GroupBy | `"Use IMongoAggregation<T> for grouping and aggregation. Specification does not support aggregations."` |
| Select/Projection | `"Use IMongoQuery<T> with projection for server-side field selection."` |
| Having | `"Use IMongoAggregation<T> with $match after $group for post-aggregation filtering."` |
| AnalyticsSpecification | `"AnalyticsSpecification is deprecated. Use IMongoAggregation<T> instead."` |

**Rationale:** No silent truncation. If a consumer asks for something the Specification layer can't do, they get a clear error pointing them to the right tool.

```csharp
// ✅ CORRECT: Simple domain query
var spec = new ActiveCustomerSpecification(customerId);
var customers = await _readRepo.ListAsync(spec);

// ❌ WRONG: This throws — multi-sort not supported in Specification
spec.OrderBy(x => x.Name);
spec.OrderBy(x => x.CreatedAt); // Throws

// ✅ CORRECT: Use MongoQuery for multi-sort
var query = MongoQuery<Customer>.Create(
    sort: Builders<Customer>.Sort.Ascending(x => x.Name).Descending(x => x.CreatedAt));
```

### LEVEL 2 — IMongoQuery<T>

**When to use:** 80% of real-world queries — complex filters, multi-column sorts, projections, pagination.

**What it gives you:**
- `FilterDefinition<T>` — any Mongo filter (Eq, Gt, In, RegEx, Geospatial, etc.)
- `SortDefinition<T>` — multi-column sorting
- `ProjectionDefinition<T>` — field selection and server-side projection
- `Skip` / `Limit` — pagination (applied via FindOptions, server-side)

**What it does NOT support:**
- Aggregations ($group, $lookup, $unwind, etc.)
- Complex pipeline operations

**Rationale:** This is Mongo-native. Consumers use the driver's `Builders<T>.Filter` and `Builders<T>.Sort` directly. No translation magic. No fake LINQ.

```csharp
// ✅ CORRECT: Complex filter + multi-sort + projection
var query = MongoQuery<Order>.Create(
    filter: Builders<Order>.Filter.And(
        Builders<Order>.Filter.Eq(x => x.Status, "Pending"),
        Builders<Order>.Filter.Gte(x => x.Total, 100m),
        Builders<Order>.Filter.In(x => x.Region, new[] { "US", "EU" })
    ),
    sort: Builders<Order>.Sort
        .Descending(x => x.Priority)
        .Ascending(x => x.CreatedAt),
    limit: 50
);

var orders = await _readRepo.ListAsync(query);
```

### LEVEL 3 — IMongoAggregation<T>

**When to use:** Aggregations, analytics, reporting, $group/$lookup/$unwind operations.

**What it gives you:**
- Full MongoDB aggregation pipeline power
- Any number of stages in any order
- Typed result deserialization via `AggregateAsync<TResult>()`
- Raw BsonDocument results via `AggregateAsync()` (for dynamic shapes)
- Streaming results via `StreamAsync<TResult>()` (for large result sets)

**Construction:**
1. **Primary:** `MongoAggregationBuilder<T>` — fluent, sealed, type-safe-ish
2. **Escape hatch:** Pass `BsonDocument[]` directly to `MongoAggregation<T>` constructor

```csharp
// ✅ CORRECT: Aggregation with typed results
var builder = new MongoAggregationBuilder<Order>()
    .Match(x => x.Status == "Completed")
    .Group(new BsonDocument
    {
        { "_id", "$Category" },
        { "totalRevenue", new BsonDocument("$sum", "$TotalAmount") },
        { "orderCount", new BsonDocument("$sum", 1) }
    })
    .Sort(new BsonDocument("totalRevenue", -1));

var aggregation = new MongoAggregation<Order>(builder.Pipeline);
var results = await _readRepo.AggregateAsync<CategoryRevenue>(aggregation);
```

### LEVEL 4 — Escape Hatch

**When to use:** Edge cases not covered by the above abstractions. Examples:
- MongoDB-specific features (change streams, bulk operations, map-reduce)
- Geo-spatial queries with complex pipeline stages
- Text search with custom scoring
- Any operation requiring direct driver access

**How:**

```csharp
// Direct collection access — you own the session, error handling, and resilience
var collection = _readRepo.Collection;
var result = await collection.FindAsync(filter, null, ct);
```

**Contract:** Once you use the escape hatch, you're on your own. The infrastructure guarantees (session handling, retry, logging) don't apply.

### Decision Matrix

```
Query complexity          →  Use this
────────────────────────────┼──────────────────────────
Simple filter by ID       →  Specification or GetById
Simple filter (+ sorting) →  Specification
Complex filter + sort     →  IMongoQuery<T>
Projection / field select  →  IMongoQuery<T>
Pagination                →  Specification or MongoQuery
Grouping / analytics      →  IMongoAggregation<T>
$lookup / joins           →  IMongoAggregation<T>
Denormalized writes       →  IMongoUpdate + Write Repo
Full aggregate replace    →  ReplaceOneAsync + Write Repo
Change streams            →  Escape Hatch (Collection)
Bulk operations           →  Escape Hatch (Collection)
Text search with scoring  →  Escape Hatch (Collection)
```

---

## 5 - Pipeline Design

### 5.1 MongoAggregationBuilder (Sealed)

The **only** sanctioned way to build aggregation pipelines within the architecture.

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Fluent builder for MongoDB aggregation pipelines.
/// Sealed — no inheritance. Each method adds a stage and returns the builder.
/// </summary>
public sealed class MongoAggregationBuilder<T>
    where T : class
{
    private readonly List<BsonDocument> _pipeline = [];

    public IReadOnlyList<BsonDocument> Pipeline => _pipeline;

    // ─── Core Pipeline Stages ───

    /// <summary>$match — filter documents.</summary>
    public MongoAggregationBuilder<T> Match(FilterDefinition<T> filter)
    {
        _pipeline.Add(new BsonDocument("$match", filter.ToBsonDocument()));
        return this;
    }

    /// <summary>$match — filter using an expression (converted via Builders).</summary>
    public MongoAggregationBuilder<T> Match(Expression<Func<T, bool>> predicate)
    {
        var filter = Builders<T>.Filter.Where(predicate);
        return Match(filter);
    }

    /// <summary>$group — group documents by a specified expression.</summary>
    public MongoAggregationBuilder<T> Group(BsonDocument groupSpec)
    {
        _pipeline.Add(new BsonDocument("$group", groupSpec));
        return this;
    }

    /// <summary>$sort — sort documents.</summary>
    public MongoAggregationBuilder<T> Sort(BsonDocument sortSpec)
    {
        _pipeline.Add(new BsonDocument("$sort", sortSpec));
        return this;
    }

    /// <summary>$project — reshape each document.</summary>
    public MongoAggregationBuilder<T> Project(BsonDocument projSpec)
    {
        _pipeline.Add(new BsonDocument("$project", projSpec));
        return this;
    }

    /// <summary>$unwind — deconstruct an array field.</summary>
    public MongoAggregationBuilder<T> Unwind(BsonDocument unwindSpec)
    {
        _pipeline.Add(new BsonDocument("$unwind", unwindSpec));
        return this;
    }

    /// <summary>$unwind — deconstruct an array field by field name.</summary>
    public MongoAggregationBuilder<T> Unwind(string field)
    {
        _pipeline.Add(new BsonDocument("$unwind", field));
        return this;
    }

    /// <summary>$limit — restrict the number of documents.</summary>
    public MongoAggregationBuilder<T> Limit(int limit)
    {
        _pipeline.Add(new BsonDocument("$limit", limit));
        return this;
    }

    /// <summary>$skip — skip a number of documents.</summary>
    public MongoAggregationBuilder<T> Skip(int skip)
    {
        _pipeline.Add(new BsonDocument("$skip", skip));
        return this;
    }

    /// <summary>$lookup — left outer join with another collection.</summary>
    public MongoAggregationBuilder<T> Lookup(
        string from,
        string localField,
        string foreignField,
        string asField)
    {
        _pipeline.Add(new BsonDocument("$lookup", new BsonDocument
        {
            { "from", from },
            { "localField", localField },
            { "foreignField", foreignField },
            { "as", asField }
        }));
        return this;
    }

    /// <summary>$lookup — with complex pipeline (MongoDB 3.6+).</summary>
    public MongoAggregationBuilder<T> Lookup(
        string from,
        string asField,
        IEnumerable<BsonDocument> let,
        IEnumerable<BsonDocument> pipeline)
    {
        _pipeline.Add(new BsonDocument("$lookup", new BsonDocument
        {
            { "from", from },
            { "let", new BsonDocument(let.Select(d => new BsonElement(d[0].AsString, d[1]))) },
            { "pipeline", new BsonArray(pipeline) },
            { "as", asField }
        }));
        return this;
    }

    /// <summary>$addFields — add new fields to documents.</summary>
    public MongoAggregationBuilder<T> AddFields(BsonDocument fields)
    {
        _pipeline.Add(new BsonDocument("$addFields", fields));
        return this;
    }

    /// <summary>$count — count documents and output as a field.</summary>
    public MongoAggregationBuilder<T> Count(string fieldName)
    {
        _pipeline.Add(new BsonDocument("$count", fieldName));
        return this;
    }

    /// <summary>$out — write results to a collection.</summary>
    public MongoAggregationBuilder<T> Out(string collectionName)
    {
        _pipeline.Add(new BsonDocument("$out", collectionName));
        return this;
    }

    /// <summary>$merge — merge results into a collection.</summary>
    public MongoAggregationBuilder<T> Merge(BsonDocument mergeSpec)
    {
        _pipeline.Add(new BsonDocument("$merge", mergeSpec));
        return this;
    }

    /// <summary>$facet — multi-faceted aggregation.</summary>
    public MongoAggregationBuilder<T> Facet(BsonDocument facets)
    {
        _pipeline.Add(new BsonDocument("$facet", facets));
        return this;
    }

    // ─── Convenience Methods ───

    /// <summary>Execute the built pipeline on the given collection.</summary>
    public IAsyncCursor<TResult> Execute<TResult>(
        IMongoCollection<T> collection,
        AggregateOptions? options = null,
        CancellationToken ct = default)
    {
        return collection.Aggregate<TResult>(_pipeline, options, ct);
    }

    /// <summary>Create an IMongoAggregation from the current pipeline.</summary>
    public IMongoAggregation<T> Build()
        => new MongoAggregation<T>(_pipeline);
}
```

### 5.2 Pipeline Execution in Repository

The `MongoReadRepository` executes aggregations with proper session and timeout handling:

```csharp
public async Task<Result<IEnumerable<TResult>>> AggregateAsync<TResult>(
    IMongoAggregation<T> aggregation,
    CancellationToken ct = default)
    where TResult : class
{
    using var activity = _telemetry.BeginOperation("aggregate", CollectionName);

    var options = new AggregateOptions
    {
        MaxTime = _options.OperationTimeout,
    };

    var session = _unitOfWork.Session;
    var cursor = session?.IsInTransaction == true
        ? await Collection.AggregateAsync<TResult>(aggregation.Pipeline, options, ct)
        : await Collection.AggregateAsync<TResult>(aggregation.Pipeline, options, ct);

    var results = (await cursor.ToListAsync(ct)).ToList();

    _telemetry.Complete(activity, CollectionName, results.Count);
    return Result<IEnumerable<TResult>>.From(results);
}
```

### 5.3 Streaming Pipeline Execution

For large aggregation result sets:

```csharp
public async IAsyncEnumerable<TResult> StreamAsync<TResult>(
    IMongoAggregation<T> aggregation,
    [EnumeratorCancellation] CancellationToken ct = default)
    where TResult : class
{
    var options = new AggregateOptions
    {
        BatchSize = 1000,
        MaxTime = _options.OperationTimeout,
        // NoCursorTimeout — default false — is correct here.
        // Let Mongo manage cursor lifecycle.
    };

    await using var cursor = await Collection.AggregateAsync<TResult>(
        aggregation.Pipeline, options, ct);

    while (await cursor.MoveNextAsync(ct))
    {
        foreach (var doc in cursor.Current)
        {
            yield return doc;
        }
    }
}
```

---

## 6 - Transaction Model

### 6.1 MongoUnitOfWork Implementation

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Session-aware MongoDB unit of work with automatic retry for transient errors.
/// Scoped lifetime — resolved once per request/operation scope.
///
/// LIFECYCLE:
///   1. Resolved by DI (session = null, no transaction)
///   2. Consumer calls ExecuteInTransactionAsync (or BeginTransactionAsync)
///   3. Session started, transaction begins
///   4. Operations automatically use session
///   5. Commit retried on transient errors (max 3 attempts)
///   6. After commit or rollback, the UoW is DEAD
/// </summary>
public sealed class MongoUnitOfWork : IMongoUnitOfWork
{
    private readonly MongoClient _client;
    private readonly TransactionOptions? _transactionOptions;
    private IClientSessionHandle? _session;
    private bool _isDisposed;

    // ─── Public Properties ───

    /// <summary>
    /// Current session handle. Null if no session.
    /// REPOSITORIES: Read this on every operation. Do not cache.
    /// </summary>
    public IClientSessionHandle? Session => _session;

    public bool IsInTransaction => _session?.IsInTransaction == true;

    public MongoUnitOfWork(
        MongoClient client,
        MongoDbContextOptions? options = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _transactionOptions = options?.TransactionOptions;
    }

    // ─── Transaction Control ───

    public async Task BeginTransactionAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();

        if (IsInTransaction) return; // Idempotent

        // Discard disposed session from previous transaction
        if (_session != null && _session.IsDisposed)
            _session = null;

        _session ??= await _client.StartSessionAsync(
            new ClientSessionOptions(), cancellationToken: ct);

        _session.StartTransaction(_transactionOptions);
    }

    public async Task CommitAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();

        if (_session is null || !_session.IsInTransaction)
            throw new InvalidOperationException("Cannot commit: no active transaction.");

        var attempts = 0;
        while (true)
        {
            attempts++;
            try
            {
                await _session.CommitTransactionAsync(ct);
                return;
            }
            catch (MongoException ex) when (
                ex.HasErrorLabel("UnknownTransactionCommitResult"))
            {
                // The commit may have succeeded even though we didn't get confirmation.
                // DO NOT abort — the transaction may already be committed.
                // Just retry.
                if (attempts >= 3) throw;
                // Continue retry loop
            }
            catch (MongoException ex) when (
                ex.HasErrorLabel("TransientTransactionError"))
            {
                if (attempts >= 3) throw;
                // For transient errors during commit, we need to abort
                // the current transaction and start a new one.
                try { _session.AbortTransaction(); }
                catch { /* best-effort — connection may be lost */ }

                _session.StartTransaction(_transactionOptions);
                // The operations must be re-executed by the caller
                // via ExecuteInTransactionAsync.
            }
        }
    }

    public async Task RollbackAsync(CancellationToken ct = default)
    {
        if (_session?.IsInTransaction == true)
        {
            try
            {
                await _session.AbortTransactionAsync(ct);
            }
            catch
            {
                // Best-effort — connection may be lost.
                // MongoDB will eventually clean up abandoned transactions.
            }
        }
        DisposeSession();
    }

    // ─── Transaction Execution with Retry ───

    public Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken ct = default)
        => ExecuteInTransactionAsync<object?>(
            async innerCt => { await operation(innerCt); return null; }, ct);

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();

        var attempts = 0;
        while (true)
        {
            attempts++;
            await BeginTransactionAsync(ct);
            try
            {
                var result = await operation(ct);

                // Commit with its own retry logic
                await CommitAsync(ct);
                return result;
            }
            catch (MongoException ex) when (
                ex.HasErrorLabel("TransientTransactionError") &&
                attempts < 3)
            {
                // Abort and retry the entire transaction from scratch.
                // NOTE: The caller's operation is re-executed.
                await RollbackAsync(ct);
                continue;
            }
            catch
            {
                await RollbackAsync(ct);
                throw;
            }
        }
    }

    public void Dispose()
    {
        if (_isDisposed) return;

        if (IsInTransaction)
        {
            try { _session?.AbortTransaction(); } catch { }
        }
        DisposeSession();
        _isDisposed = true;
    }

    private void DisposeSession()
    {
        if (_session is { IsDisconnected: false })
            _session.Dispose();
        _session = null;
    }

    private void ThrowIfDisposed()
    {
        if (_isDisposed)
            throw new ObjectDisposedException(
                nameof(MongoUnitOfWork),
                "Cannot use a disposed unit of work. Create a new scope.");
    }
}
```

### 6.2 Session Flow in Repositories

Every write operation in `MongoWriteRepository` follows this pattern:

```csharp
private async Task<Result<T>> ExecuteWriteAsync<T>(string operationName,
    Func<IClientSessionHandle?, Task<T>> execute,
    CancellationToken ct)
{
    var session = _unitOfWork.Session;

    T result;
    if (session?.IsInTransaction == true)
    {
        result = await execute(session);
    }
    else
    {
        result = await execute(null); // Non-transactional execution
    }

    return Result<T>.From(result);
}
```

**Rules:**
1. If a session exists and is in a transaction → use it.
2. If no session or not in a transaction → execute without session.
3. Never force a session when there is no transaction — it adds overhead for no benefit.
4. Repositories read `_unitOfWork.Session` on every call — never cache it.

---

## 7 - Indexing Strategy

### 7.1 Declarative Index Attribute

Indexes are defined declaratively on entity classes:

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Declares an index to be created on the MongoDB collection for the decorated type.
/// Applied to entity types or read model DTOs.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class MongoIndexAttribute : Attribute
{
    /// <summary>
    /// The field names to include in the index (dot notation supported).
    /// </summary>
    public string[] Fields { get; }

    /// <summary>
    /// Index type: ascending (1), descending (-1), text (1), or geospatial (2d/2dsphere).
    /// Length must match Fields.
    /// For ascending/descending, use IndexType.Ascending or IndexType.Descending.
    /// For text search, use IndexType.Text.
    /// For geospatial, use IndexType.Geo2d or IndexType.Geo2dSphere.
    /// </summary>
    public IndexType Type { get; init; } = IndexType.Ascending;

    /// <summary>
    /// Whether this index should be unique.
    /// </summary>
    public bool Unique { get; init; }

    /// <summary>
    /// Whether the index should be sparse (only indexes documents with the field).
    /// </summary>
    public bool Sparse { get; init; }

    /// <summary>
    /// TTL in seconds for documents. Only applicable for single-field indexes on date types.
    /// Documents are automatically removed after this many seconds.
    /// </summary>
    public int? ExpireAfterSeconds { get; init; }

    /// <summary>
    /// Optional index name. If not specified, MongoDB auto-generates one.
    /// </summary>
    public string? Name { get; init; }

    public MongoIndexAttribute(params string[] fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (fields.Length == 0)
            throw new ArgumentException("At least one field is required.", nameof(fields));
        Fields = fields;
    }
}

public enum IndexType
{
    Ascending = 1,
    Descending = -1,
    Text = 2,
    Geo2d = 3,
    Geo2dSphere = 4,
    Hashed = 5
}
```

### 7.2 Usage Example

```csharp
[BsonCollection("orders")]
[MongoIndex("CustomerId")]                                          // Single field
[MongoIndex("Status", "CreatedAt", Type = IndexType.Descending)]      // Compound
[MongoIndex("Email", Unique = true)]                                  // Unique
[MongoIndex("Location", Type = IndexType.Geo2dSphere)]               // Geo
[MongoIndex("Description", Type = IndexType.Text)]                   // Full-text
[MongoIndex("ExpiresAt", ExpireAfterSeconds = 86400)]               // TTL (24h)
public class Order : MongoEntity
{
    public ObjectId CustomerId { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string Email { get; set; } = string.Empty;
    // ...
}
```

### 7.3 Index Initialization

Startup system that scans registered types and ensures indexes exist:

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Initializes MongoDB indexes based on [MongoIndex] attributes.
/// Called once at application startup (hosted service or startup hook).
/// Idempotent — skip if indexes already exist.
/// </summary>
public static class MongoIndexInitializer
{
    public static async Task InitializeAsync(
        MongoDbContext dbContext,
        IEnumerable<Type> entityTypes,
        ILogger logger,
        CancellationToken ct = default)
    {
        foreach (var type in entityTypes)
        {
            var attributes = type.GetCustomAttributes<MongoIndexAttribute>().ToList();
            if (attributes.Count == 0) continue;

            var collectionMethod = typeof(MongoDbContext).GetMethod(
                nameof(MongoDbContext.GetCollection));
            var collectionType = collectionMethod!.MakeGenericMethod(type);
            var collection = collectionType.Invoke(dbContext, []);

            var indexManagerType = typeof(IndexManager<>)
                .MakeGenericType(type);

            var method = indexManagerType.GetMethod("EnsureIndexesAsync");
            await (Task)method!.Invoke(null, [collection, attributes, logger, ct])!;
        }
    }
}

internal static class IndexManager<T>
{
    public static async Task EnsureIndexesAsync(
        IMongoCollection<T> collection,
        IEnumerable<MongoIndexAttribute> attributes,
        ILogger logger,
        CancellationToken ct = default)
    {
        var existingIndexes = await collection.Indexes.ListAsync(ct);
        var existingNames = existingIndexes
            .ToEnumerable()
            .Select(doc => doc.GetValue("name").AsString)
            .ToHashSet();

        foreach (var attr in attributes)
        {
            // MongoDB auto-creates the _id index — skip it
            var autoName = $"_{string.Join("_", attr.Fields.Select(f => $"{f}_{(int)attr.Type}"))}";
            var indexName = attr.Name ?? autoName;

            if (existingNames.Contains(indexName))
            {
                logger.LogDebug("Index '{IndexName}' already exists on {Collection}",
                    indexName, collection.CollectionNamespace.CollectionName);
                continue;
            }

            var keys = new IndexKeysDefinitionBuilder<T>();
            var keyDoc = new BsonDocument();

            foreach (var field in attr.Fields)
            {
                // For compound indexes, all fields should share the same type
                // unless we want to support per-field types (future enhancement)
                keyDoc[field] = attr.Type switch
                {
                    IndexType.Ascending => 1,
                    IndexType.Descending => -1,
                    IndexType.Text => "text",
                    IndexType.Geo2d => "2d",
                    IndexType.Geo2dSphere => "2dsphere",
                    IndexType.Hashed => "hashed",
                    _ => 1
                };
            }

            var options = new CreateIndexOptions
            {
                Name = indexName,
                Unique = attr.Unique,
                Sparse = attr.Sparse,
            };

            if (attr.ExpireAfterSeconds.HasValue)
            {
                options.ExpireAfter = TimeSpan.FromSeconds(attr.ExpireAfterSeconds.Value);
            }

            var indexModel = new CreateIndexModel<T>(new BsonDocumentIndexKeysDefinition<T>(keyDoc), options);
            await collection.Indexes.CreateOneAsync(indexModel, cancellationToken: ct);

            logger.LogInformation("Created index '{IndexName}' on {Collection}",
                indexName, collection.CollectionNamespace.CollectionName);
        }
    }
}
```

**Registration:** Call during startup, typically after DI setup:

```csharp
// In Program.cs or Startup
app.Lifetime.ApplicationStarted.Register(async () =>
{
    using var scope = app.Services.CreateScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<MongoDbContext>();
    var entityTypes = typeof(MongoEntity).Assembly.GetTypes()
        .Where(t => t.IsClass && !t.IsAbstract && typeof(MongoEntity).IsAssignableFrom(t));

    await MongoIndexInitializer.InitializeAsync(
        dbContext,
        entityTypes,
        scope.ServiceProvider.GetRequiredService<ILogger<MongoIndexInitializer>>());
});
```

---

## 8 - Observability & Resilience

### 8.1 Structured Logging (MongoTelemetry)

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

internal sealed class MongoTelemetry
{
    private readonly ILogger _logger;

    public MongoTelemetry(ILoggerFactory loggerFactory)
    {
        _logger = loggerFactory.CreateLogger("Dsr.Architecture.Persistence.Mongo");
    }

    public IDisposable BeginOperation(string operation, string collection)
    {
        return new OperationScope(_logger, operation, collection);
    }

    public void Complete(IDisposable scope, string collection, int affectedCount)
    {
        // OperationScope.Dispose already logs on completion
    }

    public void Warning(string message, string collection, Exception? ex = null)
    {
        if (ex != null)
            _logger.LogWarning(ex, "Mongo warning on {Collection}: {Message}", collection, message);
        else
            _logger.LogWarning("Mongo warning on {Collection}: {Message}", collection, message);
    }
}

internal sealed class OperationScope : IDisposable
{
    private readonly ILogger _logger;
    private readonly string _operation;
    private readonly string _collection;
    private readonly Stopwatch _sw;
    private bool _disposed;

    public OperationScope(ILogger logger, string operation, string collection)
    {
        _logger = logger;
        _operation = operation;
        _collection = collection;
        _sw = Stopwatch.StartNew();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _sw.Stop();

        // SAFE: Never log filter values, document content, or IDs
        _logger.LogDebug(
            "Mongo {Operation} on {Collection} completed in {ElapsedMs}ms",
            _operation, _collection, _sw.ElapsedMilliseconds);
    }
}
```

**Logging rules (NON-NEGOTIABLE):**
- Log: operation type, collection name, duration
- NEVER log: filter values, document content, IDs, connection strings
- WARN on: queries with 0 results (possible missing index), transaction retries, aggregations exceeding timeout

### 8.2 Resilience (Polly-based Retry for Reads)

Read operations should use Polly retry for transient failures:

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

public class MongoResilienceOptions
{
    /// <summary>
    /// Max retry attempts for read operations on transient failures.
    /// Default: 3.
    /// </summary>
    public int MaxRetryAttempts { get; set; } = 3;

    /// <summary>
    /// Initial delay between retries (exponential backoff starts here).
    /// Default: 100ms.
    /// </summary>
    public TimeSpan InitialBackoff { get; set; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Maximum delay between retries.
    /// Default: 5 seconds.
    /// </summary>
    public TimeSpan MaxBackoff { get; set; } = TimeSpan.FromSeconds(5);
}
```

**Polly retry policy for read operations:**

```csharp
internal static ResiliencePipeline<T> CreateReadPipeline<T>(MongoResilienceOptions options)
{
    return new ResiliencePipelineBuilder<T>()
        .AddRetry(new RetryStrategyOptions<T>
        {
            MaxRetryAttempts = options.MaxRetryAttempts,
            Delay = options.InitialBackoff,
            MaxDelay = options.MaxBackoff,
            BackoffType = DelayBackoffType.Exponential,
            ShouldHandle = static args => ValueTask.FromResult(args.Outcome.Exception is MongoException ex &&
                IsTransientReadError(ex)),
            OnRetry = static args =>
            {
                // Log retry attempts for observability
                return ValueTask.CompletedTask;
            }
        })
        .Build();
}

private static bool IsTransientReadError(MongoException ex)
{
    return ex is MongoConnectionException
        or MongoExecutionTimeoutException
        or MongoWaitQueueFullException;
}
```

**Note:** Write operations do NOT use automatic retry (beyond what the driver provides) because retrying writes can cause duplicates. Write retries are ONLY handled at the transaction level via `ExecuteInTransactionAsync`.

### 8.3 Configure MongoClient with Resilience

```csharp
var mongoSettings = MongoClientSettings.FromConnectionString(connectionString);
mongoSettings.RetryReads = true;
mongoSettings.RetryWrites = true;
mongoSettings.MaxConnectionPoolSize = 100;
mongoSettings.MinConnectionPoolSize = 5;
mongoSettings.WaitQueueSize = 500;
mongoSettings.ServerSelectionTimeout = TimeSpan.FromSeconds(30);
mongoSettings.ConnectTimeout = TimeSpan.FromSeconds(10);
mongoSettings.SocketTimeout = TimeSpan.FromSeconds(30);

var client = new MongoClient(mongoSettings);
```

---

## 9 - Refactoring Plan (Phased)

### Phase 1: Surgical Correctness (Foundation)

**Goal:** Eliminate data corruption and thread-safety risks. No API surface changes.

| # | Task | Files | Est. Effort |
|:--|:------|:------|:-----------|
| 1.1 | Extract BSON serialization to `MongoSerializationConfigurator` (one-time, assembly-scoped) | NEW: `Serialization/MongoSerializationConfigurator.cs`, MOD: `MongoDbContext.cs` | 30 min |
| 1.2 | Remove ALL `ConventionRegistry.Register` / `BsonSerializer` calls from `MongoDbContext` constructor | MOD: `MongoDbContext.cs` | 10 min |
| 1.3 | Remove `ITransactionalMongoUnitOfWork` (redundant) | DEL: `ITransactionalMongoUnitOfWork.cs` | 5 min |
| 1.4 | Enrich `MongoDbContextOptions` with `OperationTimeout`, `TransactionOptions`, `MaxResultsPerQuery` | MOD: `MongoDbContextOptions.cs` | 10 min |
| 1.5 | Remove existing `UnitOfWork.cs` and `MongoRepository.cs` (prepare for rewrite) | DEL: `UnitOfWork.cs`, `MongoRepository.cs` | 5 min |
| 1.6 | Remove dead spec evaluator files | DEL: `Specifications/*` (4 files) | 5 min |

**Exit criteria:** No global mutable state in constructors. No session leaks. No dead code. Options enriched.

### Phase 2: Core Abstractions

**Goal:** Define query models that are Mongo-native, not EF-emulated.

| # | Task | Files | Est. Effort |
|:--|:------|:------|:-----------|
| 2.1 | Create `IMongoQuery<T>` and `MongoQuery<T>` record | NEW: `Abstractions/IMongoQuery.cs`, `Models/MongoQuery.cs` | 20 min |
| 2.2 | Create `IMongoAggregation<T>` and `MongoAggregation<T>` | NEW: `Abstractions/IMongoAggregation.cs`, `Models/MongoAggregation.cs` | 15 min |
| 2.3 | Create `MongoAggregationBuilder<T>` (sealed, fluent) | NEW: `Builders/MongoAggregationBuilder.cs` | 45 min |
| 2.4 | Create `BsonCollectionAttribute` (if not already present) | NEW: `Attributes/BsonCollectionAttribute.cs` | 5 min |

**Exit criteria:** Query models compile. Builder supports all core pipeline stages. No expression-to-BSON translation.

### Phase 3: Repository Rewrite

**Goal:** Clean, session-aware, Mongo-native repositories.

| # | Task | Files | Est. Effort |
|:--|:------|:------|:-----------|
| 3.1 | Define `IMongoReadRepository<T>` contract (T : class) | NEW: `Repositories/IMongoReadRepository.cs` | 20 min |
| 3.2 | Implement `MongoReadRepository<T>` — Specification support with fail-fast | NEW: `Repositories/MongoReadRepository.cs` | 60 min |
| 3.3 | Implement `MongoReadRepository<T>` — MongoQuery support | (same file) | 30 min |
| 3.4 | Implement `MongoReadRepository<T>` — Aggregation + streaming | (same file) | 30 min |
| 3.5 | Define `IMongoWriteRepository<T>` contract (T : class, IMongoEntity) | NEW: `Repositories/IMongoWriteRepository.cs` | 15 min |
| 3.6 | Implement `MongoWriteRepository<T>` — with session awareness | NEW: `Repositories/MongoWriteRepository.cs` | 45 min |
| 3.7 | Dual-mode updates: UpdateOneAsync (partial) + ReplaceOneAsync (full) | (same file) | 15 min |

**Exit criteria:** Both repositories compile and function. Reads work without AggregateRoot constraint. Writes auto-use sessions.

### Phase 4: Unit of Work Rewrite

**Goal:** Correct session and transaction handling with retry.

| # | Task | Files | Est. Effort |
|:--|:------|:------|:-----------|
| 4.1 | Define `IMongoUnitOfWork` contract | NEW: `UnitOfWork/IMongoUnitOfWork.cs` | 10 min |
| 4.2 | Implement `MongoUnitOfWork` with retry and dead-state after rollback | NEW: `UnitOfWork/MongoUnitOfWork.cs` | 45 min |
| 4.3 | Add `TransactionOptions` support (ReadConcern, WriteConcern) | MOD: `MongoDbContextOptions.cs`, `MongoUnitOfWork.cs` | 15 min |

**Exit criteria:** Transactions commit/rollback correctly. Transient errors retry. Rollback kills the UoW. No cursor leaks.

### Phase 5: Dependency Injection

**Goal:** Clean registration with correct lifetimes.

| # | Task | Files | Est. Effort |
|:--|:------|:------|:-----------|
| 5.1 | Rewrite `DependencyInjection.cs` — single entry point | REWRITE: `DependencyInjection.cs` | 30 min |
| 5.2 | Register `MongoClient` as singleton | (same file) | 5 min |
| 5.3 | Register `MongoDbContext` as scoped | (same file) | 5 min |
| 5.4 | Register `IMongoUnitOfWork` as scoped | (same file) | 5 min |
| 5.5 | Register repositories as open generics | (same file) | 10 min |
| 5.6 | Call `MongoSerializationConfigurator.Configure()` during registration | (same file) | 5 min |

```csharp
public static class DependencyInjection
{
    /// <summary>
    /// Registers the complete Mongo persistence stack.
    /// This is the SINGLE entry point — no partial registration methods.
    /// </summary>
    public static IServiceCollection AddMongoPersistence(
        this IServiceCollection services,
        Action<MongoDbContextOptions> configureOptions,
        Action<MongoResilienceOptions>? configureResilience = null)
    {
        var options = new MongoDbContextOptions();
        configureOptions(options);

        var resilienceOptions = new MongoResilienceOptions();
        configureResilience?.Invoke(resilienceOptions);

        // 1. Configuration
        services.Configure<MongoDbContextOptions>(o =>
        {
            o.ConnectionString = options.ConnectionString;
            o.Database = options.Database;
            o.OperationTimeout = options.OperationTimeout;
            o.TransactionOptions = options.TransactionOptions;
            o.MaxResultsPerQuery = options.MaxResultsPerQuery;
        });

        services.Configure<MongoResilienceOptions>(o =>
        {
            o.MaxRetryAttempts = resilienceOptions.MaxRetryAttempts;
            o.InitialBackoff = resilienceOptions.InitialBackoff;
            o.MaxBackoff = resilienceOptions.MaxBackoff;
        });

        // 2. Serialization (one-time, assembly-scoped)
        MongoSerializationConfigurator.Configure(
            typeNamespacePrefix: null);

        // 3. MongoClient — singleton with resilient settings
        services.AddSingleton<IMongoClient>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<MongoDbContextOptions>>().Value;
            var settings = MongoClientSettings.FromConnectionString(opts.ConnectionString);
            settings.RetryReads = true;
            settings.RetryWrites = true;
            settings.MaxConnectionPoolSize = 100;
            settings.MinConnectionPoolSize = 5;
            settings.WaitQueueSize = 500;
            settings.ServerSelectionTimeout = TimeSpan.FromSeconds(30);
            settings.ConnectTimeout = TimeSpan.FromSeconds(10);
            settings.SocketTimeout = opts.OperationTimeout ?? TimeSpan.FromSeconds(30);
            return new MongoClient(settings);
        });

        // 4. Context — scoped
        services.AddScoped<MongoDbContext>(sp =>
        {
            var client = (MongoClient)sp.GetRequiredService<IMongoClient>();
            var opts = sp.GetRequiredService<IOptions<MongoDbContextOptions>>().Value;
            return new MongoDbContext(client, opts);
        });

        // 5. UnitOfWork — scoped, session-aware
        services.AddScoped<IMongoUnitOfWork>(sp =>
        {
            var client = (MongoClient)sp.GetRequiredService<IMongoClient>();
            var opts = sp.GetRequiredService<IOptions<MongoDbContextOptions>>().Value;
            return new MongoUnitOfWork(client, opts);
        });

        // 6. Repositories — open generics
        services.AddScoped(typeof(IMongoReadRepository<>), typeof(MongoReadRepository<>));
        services.AddScoped(typeof(IMongoWriteRepository<>), typeof(MongoWriteRepository<>));

        return services;
    }
}
```

**Exit criteria:** A single `AddMongoPersistence` call registers the entire stack. No partial registrations. Correct lifetimes.

### Phase 6: Indexing & Observability

**Goal:** Production hardening with index management and structured logging.

| # | Task | Files | Est. Effort |
|:--|:------|:------|:-----------|
| 6.1 | Create `MongoIndexAttribute` | NEW: `Indexing/MongoIndexAttribute.cs` | 20 min |
| 6.2 | Create `MongoIndexInitializer` | NEW: `Indexing/MongoIndexInitializer.cs` | 30 min |
| 6.3 | Create `MongoTelemetry` | NEW: `Observability/MongoTelemetry.cs` | 20 min |
| 6.4 | Integrate telemetry into repositories | MOD: `MongoReadRepository.cs`, `MongoWriteRepository.cs` | 15 min |
| 6.5 | Add Polly retry policy for read operations | NEW: `Observability/MongoResilienceOptions.cs` | 20 min |

**Exit criteria:** Indexes auto-created at startup. All queries emit structured logs. Read operations retry on transient failures.

### Phase 7: Cleanup & Documentation

**Goal:** Remove all legacy artifacts and update documentation.

| # | Task | Files | Est. Effort |
|:--|:------|:------|:-----------|
| 7.1 | Update `MongoEntity.cs` and `IMongoEntity.cs` — keep as convenience only | MOD: `Entities/MongoEntity.cs`, `Entities/IMongoEntity.cs` | 15 min |
| 7.2 | Rewrite `README.md` with new architecture documentation | REWRITE: `README.md` | 1 hr |
| 7.3 | Add usage examples to README | (same file) | 30 min |
| 7.4 | Remove old Plan files (Plan, Plan2) from docs (or mark as superseded) | MOD: docs | 5 min |

---

## 10 - Risks & Trade-offs

### What Is Intentionally NOT Abstracted

| Decision | Why | Impact |
|----------|-----|--------|
| **FilterDefinition<T> leaks to consumers** | This IS the Mongo driver's type. Wrapping it would be a fake abstraction. | Consumers learn Mongo filter syntax. Worth it for correctness and performance. |
| **BsonDocument stages in aggregation** | Aggregation pipelines ARE BSON documents. No amount of C# sugar changes this. | Consumers must understand $group, $match, etc. But get full MongoDB power with zero limitations. |
| **Specification is LIMITED** | Specifications can't safely express aggregations, projections, or complex sorts. | For advanced queries, consumers must use `IMongoQuery` or `IMongoAggregation`. This is the intended design. |
| **No change tracking** | MongoDB has no server-side change tracking. EF Core style tracking is a lie. | More code for consumers (`Builders<T>.Update.Set(...)`). The price of correctness. |
| **ReadRepository has no ID constraint** | Read models are DTOs that don't inherit from anything. | Some type safety is lost. Compensated by CQRS discipline and `IMongoWriteRepository` constraint. |

### Why Mongo Is Treated Differently Than EF Core

| Aspect | EF Core | MongoDB | Our Design Decision |
|--------|---------|---------|---------------------|
| **Query model** | Expressions → SQL | `FilterDefinition` → BSON | Mongo-native types directly — no translation layer |
| **Aggregations** | LINQ → nested SQL | `$match → $group → $sort → $project` | Pipeline-first, BSON documents, no fake LINQ |
| **Transactions** | Automatic (unit of work pattern) | Explicit sessions + `StartTransaction` | Session-aware UoW with retry — must be explicitly started |
| **Updates** | Change tracking / `SaveChanges` | Explicit operations (`$set`, `$inc`, etc.) | Dual-mode: `UpdateDefinition` (partial) or `ReplaceOne` (full) |
| **Joins** | Navigation properties | `$lookup` in aggregation | No navigation properties — use aggregation builder |
| **Migration** | Code-first migrations | Schema-less, but indexes matter | Declarative `[MongoIndex]` + startup initialization |
| **Sorting** | Any column, any order | Requires index for large datasets | Documents clearly — `$sort` without index = O(N) memory |
| **ID type** | Generic (`TId`) | Typically `ObjectId`, but not required | Repositories accept any ID type via `FilterDefinition<T>` |

### Known Limitations

1. **`$lookup` is in-server join** — works but is expensive. Consider denormalization for hot paths.
2. **`$sort` without index** — loads all matching documents into memory (100 MB limit). Always ensure covering indexes.
3. **Compound index field order matters** — `{ a: 1, b: 1 }` supports queries on `a` AND `a+b`, but NOT `b` alone.
4. **MongoDB max aggregation memory** — 100 MB for `$sort`/`$group` stages. Use `allowDiskUse: true` for larger datasets.
5. **Transactions limited to 60 seconds** — long-running transactions will time out. Keep them short.
6. **Replica set required for transactions** — standalone MongoDB doesn't support multi-document transactions.

### Migration Path

For consumers currently using `IRepository<TId, T>` / `IReadRepository<TId, T>`:

1. **Simple filter queries** → Keep using `ISpecification` (API unchanged on repository level)
2. **Complex queries** → Migrate to `IMongoQuery<T>.Create(...)` with `Builders<T>.Filter`
3. **Analytics/GroupBy** → Migrate to `IMongoAggregation<T>` with `MongoAggregationBuilder<T>`
4. **Change-tracking updates** → Replace with explicit `$set` via `UpdateDefinition<T>`
5. **Sync methods** → If currently using Dapper sync methods on Mongo repo, migrate to async (sync wrappers removed)

---

**END OF PLAN 3**

This plan represents the definitive architectural direction for `Dsr.Architecture.Infrastructure.Persistence.Mongo`. It supersedes all previous plans and incorporates all audit findings and critical corrections.
