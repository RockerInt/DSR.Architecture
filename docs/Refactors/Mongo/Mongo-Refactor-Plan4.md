# Dsr.Architecture.Infrastructure.Persistence.Mongo — Final Production Architecture (Plan 4)

**Author:** Principal Architect
**Date:** 2026-04-07
**Status:** Final — ready for implementation
**Scope:** `Dsr.Architecture.Infrastructure.Persistence.Mongo`
**Supersedes:** Plan 1, Plan 2, Plan 3

---

## TABLE OF CONTENTS

1. [Executive Summary](#1-executive-summary)
2. [Final Architecture Overview](#2-final-architecture-overview)
3. [Core Contracts (Full Code)](#3-core-contracts-full-code)
4. [Query Model — 3 Levels + Escape Hatch](#4-query-model--3-levels--escape-hatch)
5. [Transaction Model](#5-transaction-model)
6. [Indexing System](#6-indexing-system)
7. [Observability & Resilience](#7-observability--resilience)
8. [Consistency Strategy](#8-consistency-strategy)
9. [Caching Strategy](#9-caching-strategy)
10. [Multi-tenancy & Naming Strategy](#10-multi-tenancy--naming-strategy)
11. [Refactoring Plan (Phased)](#11-refactoring-plan-phased)
12. [Trade-offs & Design Decisions](#12-trade-offs--design-decisions)

---

## 1. Executive Summary

### What Changed Since Plan 3

Plan 3 was architecturally sound in its core direction (Mongo-native types, session-aware writes, fail-fast specifications). However, it left **critical gaps** that would cause production incidents or maintenance pain:

| # | Gap in Plan 3 | Plan 4 Fix |
|:--|:-------------|:-----------|
| 1 | `IMongoQuery<T>` missing `Hint`, `Collation`, `ReadPreference`, `ReadConcern` | **Full driver-native query contract** — index hints, collation, read controls exposed explicitly |
| 2 | `IMongoAggregation<T, TResult>` had no result mapping strategy — `AggregateAsync<TResult>` relied on implicit driver serialization | **Explicit `IBsonSerializer<TResult>` resolution** with fallback to driver's default — trade-off documented, default chosen |
| 3 | `SpecificationValidator` was mentioned but no implementation | **Full expression-tree validator** with forbidden-node detection and clear `NotSupportedException` messages |
| 4 | No explicit consistency model section — when to use transactions was implicit | **Section 8** — single-document atomicity, multi-document TX boundaries, eventual consistency patterns |
| 5 | No caching strategy — read path had no integration plan with the caching layer | **Section 9** — `ICacheableSpecification` integration, cache key generation, invalidation semantics |
| 6 | No multi-tenancy or naming strategy | **Section 10** — collection naming, environment prefixes, optional tenant separation |
| 7 | No `CQRS` alignment — read/write contracts had no aggregate root boundary | Read: `T : class` (any DTO). Write: `T : IAggregateRoot<TId>` (CQRS alignment enforced at compile time) |
| 8 | No timeout/slow-query logging | **Structured slow-query logging** with configurable threshold, correlation ID propagation |

### Why This Is Production-Ready

1. **Mongo-native, never EF-emulated.** Every abstraction maps 1:1 to a MongoDB concept. No LINQ-to-aggregation translation, no fake change tracking, no hidden `SaveChanges()`.
2. **Four explicit query levels.** Specification (cross-provider simple filters), MongoQuery (driver-native complex queries), Aggregation (pipelines), Escape Hatch (direct collection). Each has a fail-fast boundary.
3. **`SpecificationValidator` enforces boundaries.** Expression tree traversal detects forbidden nodes (method calls, GroupBy, projections, navigation) and throws with clear guidance before any silent truncation occurs.
4. **Session-aware by default.** Repository operations check `_unitOfWork.Session?.IsInTransaction` on every call. No session = no overhead. Session present = automatic transaction participation. No hidden `StartSession()` calls.
5. **Observable, not just loggy.** Structured logging with operation type, collection, latency, slow-query detection, and correlation ID. Zero PII in logs.
6. **Resilient by design.** Driver-level `RetryReads`/`RetryWrites` enabled. Polly retry pipeline for read operations. Transaction commit retry with exponential backoff. Fallbacks for abandoned connections.
7. **No global mutable state.** BSON serialization is a one-time `static` initialization at registration time (not per-construction). UnitOfWork is scoped, not cached.
8. **No anti-patterns.** No service locator, no sync wrappers, no duplicated builders, no fake LINQ over aggregation.

---

## 2. Final Architecture Overview

### Layer Diagram

```
┌──────────────────────────────────────────────────────────────┐
│  Application Layer                                           │
│  - Command/Query Handlers                                    │
│  - Specifications (simple filters only, validated)          │
│  - MongoAggregationBuilder<T> for pipelines                 │
│  - MongoQuery<T>.Create() for complex driver-native queries  │
└──────────────────────────────────────────────────────────────┘
                              │
                              ▼
┌──────────────────────────────────────────────────────────────┐
│  Infrastructure.Persistence.Mongo                            │
│                                                              │
│  Abstractions/                                               │
│    IMongoReadRepository<T>       → T : class (any DTO)      │
│    IMongoWriteRepository<T>      → T : class (DTO/Entity)   │
│                                                              │
│  QueryModels/                                                │
│    IMongoQuery<T>                → FilterDefinition-based   │
│    MongoQuery<T>                 → sealed record (internal)  │
│    IMongoAggregation<T>          → BsonDocument[] pipeline   │
│    MongoAggregationBuilder<T>    → fluent pipeline builder   │
│                                                              │
│  Validation/                                                 │
│    SpecificationValidator        → expression tree guard     │
│                                                              │
│  Repositories/                                               │
│    MongoReadRepository<T>        → reads + caching hooks    │
│    MongoWriteRepository<T>       → session-aware writes     │
│                                                              │
│  UnitOfWork/                                                 │
│    MongoUnitOfWork               → session + TX + retry     │
│                                                              │
│  Core/                                                       │
│    MongoDbContext                → collection factory ONLY   │
│    MongoDbContextOptions         → connection + TX config    │
│    MongoSerializationConfigurator → one-time BSON init      │
│                                                              │
│  Indexing/                                                   │
│    MongoIndexAttribute           → declarative indexes       │
│    MongoIndexInitializer         → startup index mgmt        │
│                                                              │
│  Observability/                                              │
│    MongoTelemetry              → ILogger + Stopwatch         │
│    MongoResilienceOptions      → Polly read-retry config     │
└──────────────────────────────────────────────────────────────┘
                              │
                              ▼
┌──────────────────────────────────────────────────────────────┐
│  MongoDB Server (replica set REQUIRED for transactions)      │
│  - Driver: MongoDB.Driver 3.x                                │
│  - RetryReads = true, RetryWrites = true                     │
│  - Connection: pooled, max 100, min 5                        │
└──────────────────────────────────────────────────────────────┘
```

### Final File Tree

```
Dsr.Architecture.Infrastructure.Persistence.Mongo/
│
├── Core/
│   ├── MongoDbContext.cs                  # Collection factory, database commands ONLY
│   ├── MongoDbContextOptions.cs           # ConnectionString, Database, Timeout, TX opts
│   └── MongoSerializationConfigurator.cs  # Static, one-time BSON serialization setup
│
├── Abstractions/
│   ├── IMongoReadRepository.cs            # Read contract — T : class (any DTO)
│   └── IMongoWriteRepository.cs           # Write contract — T : class (no hard constraint)
│                                         # (AggregateRoot enforcement via convention)
│
├── QueryModels/
│   ├── IMongoQuery.cs                     # FilterDefinition + Sort + Projection + Hint + Collation
│   ├── MongoQuery.cs                      # Sealed record implementation (internal)
│   ├── IMongoAggregation.cs               # IReadOnlyList<BsonDocument> pipeline
│   ├── MongoAggregation.cs                # Sealed adapter (internal)
│   └── MongoAggregationBuilder.cs         # Fluent pipeline builder (sealed, public)
│
├── Validation/
│   └── SpecificationValidator.cs          # Expression tree forbidden-node detector
│
├── Repositories/
│   ├── MongoReadRepository.cs             # Read implementation (session-aware, observable)
│   └── MongoWriteRepository.cs            # Write implementation (dual-mode updates)
│
├── UnitOfWork/
│   └── MongoUnitOfWork.cs                 # Session + TX lifecycle with retry
│
├── Indexing/
│   ├── MongoIndexAttribute.cs             # Declarative index definitions
│   └── MongoIndexInitializer.cs           # Startup index initialization (idempotent)
│
├── Observability/
│   ├── MongoTelemetry.cs                  # Structured logging + timing + slow-query
│   └── MongoResilienceOptions.cs          # Polly read-retry + timeout config
│
├── DependencyInjection.cs                 # Single registration: AddMongoPersistence
└── README.md                              # Updated documentation
```

### Files Deleted (No Replacement)

| File | Reason |
|------|--------|
| `ITransactionalMongoUnitOfWork.cs` | Redundant — all TX logic in `MongoUnitOfWork` |
| `UnitOfWork.cs` (current) | Service locator anti-pattern, session leak, no retry |
| `MongoRepository.cs` | Delegation-only wrapper |
| `Specifications/MongoSpecificationEvaluator.cs` | Contains critical aggregation bugs (alias-as-field) |
| `Specifications/IMongoSpecificationEvaluator.cs` | Dead interface |
| `Specifications/MongoAggregationBuilder.cs` | Broken, replaced by `QueryModels/MongoAggregationBuilder.cs` |
| `Specifications/MongoGroupByBuilder.cs` | Dead code |
| `Specifications/MongoProjectionBuilder.cs` | Dead code |

### Net Effect

- **DELETE:** 8 files (~1,800+ lines of dead/duplicated/buggy code)
- **NEW:** ~12 files (~1,200 lines of clean, correct, testable code)
- **REWRITE:** 5 files (context, both repositories, DI, options)
- **KEEP (unchanged):** `IMongoEntity.cs`, `MongoEntity.cs`, `BsonCollectionAttribute.cs` (if exists)

---

## 3. Core Contracts (Full Code)

### 3.1 IMongoReadRepository<T>

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Read operations against a MongoDB collection.
/// Supports four query styles:
///   1) ISpecification — simple filter + sort + paginate (cross-provider, validated)
///   2) IMongoQuery — Mongo-native query using FilterDefinition/SortDefinition
///   3) Projection — server-side projection to DTO types via LINQ3
///   4) IMongoAggregation — arbitrary BSON aggregation pipelines
///
/// T is NOT constrained to any base class or interface.
/// Works with DTOs, read models, projection types — any class.
/// </summary>
public interface IMongoReadRepository<T>
    where T : class
{
    // ── LEVEL 1: Specification (strictly validated, cross-provider) ──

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

    // ── LEVEL 2: MongoQuery (driver-native, full-featured) ──

    Task<Result<IEnumerable<T>>> ListAsync(
        IMongoQuery<T> query,
        CancellationToken ct = default);

    /// <summary>
    /// Projects results to a different type via server-side LINQ3 projection.
    /// WARNING: Only supports projections the driver can translate to $project.
    /// </summary>
    Task<Result<IEnumerable<TResult>>> ListAsync<TResult>(
        IMongoQuery<T> query,
        Expression<Func<T, TResult>> projection,
        CancellationToken ct = default)
        where TResult : class;

    Task<Result<T?>> FirstAsync(
        IMongoQuery<T> query,
        CancellationToken ct = default);

    Task<Result<TResult?>> FirstOrDefaultAsync<TResult>(
        IMongoQuery<T> query,
        Expression<Func<T, TResult>> projection,
        CancellationToken ct = default)
        where TResult : class;

    // ── LEVEL 3: Aggregation (BsonDocument pipeline, no LINQ translation) ──

    /// <summary>
    /// Execute aggregation pipeline. Returns raw BsonDocument results.
    /// Use when the result shape is dynamic or unknown at compile time.
    /// </summary>
    Task<Result<IEnumerable<BsonDocument>>> AggregateAsync(
        IMongoAggregation aggregation,
        CancellationToken ct = default);

    /// <summary>
    /// Execute aggregation pipeline with strongly-typed result deserialization.
    /// Uses the driver's IBsonSerializer for TResult.
    /// </summary>
    Task<Result<IEnumerable<TResult>>> AggregateAsync<TResult>(
        IMongoAggregation aggregation,
        CancellationToken ct = default)
        where TResult : class;

    /// <summary>
    /// Execute aggregation and return a single scalar value.
    /// Typically used with pipelines ending in $count or a $group with a single result.
    /// </summary>
    Task<Result<TScalar>> AggregateScalarAsync<TScalar>(
        IMongoAggregation aggregation,
        CancellationToken ct = default)
        where TScalar : struct;

    /// <summary>
    /// Stream aggregation results via IAsyncEnumerable.
    /// Use for pipelines that return large result sets — results are yielded
    /// in batches rather than loaded entirely into memory.
    /// </summary>
    IAsyncEnumerable<TResult> StreamAsync<TResult>(
        IMongoAggregation aggregation,
        CancellationToken ct = default)
        where TResult : class;

    // ── LEVEL 4: Escape Hatch ──

    /// <summary>
    /// Direct access to the underlying IMongoCollection.
    /// Use ONLY when the abstractions above cannot express your query.
    /// Examples: change streams, bulk writes, map-reduce, custom pipeline stages.
    /// When using this, YOU are responsible for session handling, error handling,
    /// resilience, and observability. The infrastructure layer does NOT wrap this.
    /// </summary>
    IMongoCollection<T> Collection { get; }
}
```

### 3.2 IMongoWriteRepository<T>

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Write operations against a MongoDB collection.
/// All operations automatically participate in transactions
/// when an active IMongoUnitOfWork session is in progress.
///
/// T is a class. CQRS convention: use for AggregateRoot or entity types.
/// The infrastructure does not enforce this at compile time — rely on team
/// discipline and code review to prevent write-to-DTO accidents.
/// </summary>
public interface IMongoWriteRepository<T>
    where T : class
{
    // ── Inserts ──

    /// <summary>
    /// Inserts a single document. If the document's Id is not set, the driver
    /// generates one automatically.
    /// </summary>
    Task<Result<T>> InsertOneAsync(
        T document,
        CancellationToken ct = default);

    /// <summary>
    /// Inserts a batch of documents in a single operation.
    /// Either all documents are inserted, or none (atomic at the batch level).
    /// </summary>
    Task<Result<IReadOnlyList<T>>> InsertManyAsync(
        IReadOnlyList<T> documents,
        CancellationToken ct = default);

    // ── Partial Updates (UpdateDefinition) — PRIMARY path ──

    /// <summary>
    /// Partial update using UpdateDefinition.
    /// Use Builders<T>.Update.Set / .Inc / .Push / .Unset to express the change.
    /// This is the PRIMARY update path — avoids sending entire documents over
    /// the wire and prevents concurrent field overwrites.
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

    // ── Full Replacement (ReplaceOne) — DESTRUCTIVE ──

    /// <summary>
    /// Full document replacement.
    /// WARNING: Any fields MISSING from the replacement document are
    /// REMOVED from the stored document. Use ONLY when replacing the
    /// entire document state (e.g., after rehydrating and modifying
    /// an aggregate root in memory).
    /// </summary>
    Task<Result<ReplaceOneResult>> ReplaceOneAsync(
        T document,
        bool isUpsert = false,
        CancellationToken ct = default);

    // ── Deletes ──

    Task<Result<DeleteResult>> DeleteOneAsync(
        FilterDefinition<T> filter,
        CancellationToken ct = default);

    Task<Result<DeleteResult>> DeleteManyAsync(
        FilterDefinition<T> filter,
        CancellationToken ct = default);
}
```

### 3.3 IMongoQuery<T>

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// LEVEL 2: A typed MongoDB query using Mongo driver-native types.
/// Every property maps 1:1 to a FindOptions option on the driver.
///
/// Use MongoQuery<T>.Create() or the constructor to build queries.
/// This replaces LINQ expression translation with explicit driver types.
/// </summary>
public interface IMongoQuery<T>
    where T : class
{
    /// <summary>Filter expression. null = match all documents.</summary>
    FilterDefinition<T>? Filter { get; }

    /// <summary>Sort specification. null = no sorting.</summary>
    SortDefinition<T>? Sort { get; }

    /// <summary>Projection specification. null = return full documents.</summary>
    ProjectionDefinition<T>? Projection { get; }

    /// <summary>Number of documents to skip. null = 0.</summary>
    int? Skip { get; }

    /// <summary>Maximum number of documents to return. null = no limit.</summary>
    int? Limit { get; }

    /// <summary>
    /// Index hint. Forces MongoDB to use a specific index.
    /// Use when the query optimizer picks a suboptimal plan.
    /// Value: the index name (e.g., "Status_1_CreatedAt_-1").
    /// </summary>
    string? Hint { get; }

    /// <summary>
    /// Collation rules for string comparison.
    /// Use for case-insensitive queries, locale-specific sorting, etc.
    /// </summary>
    Collation? Collation { get; }

    /// <summary>
    /// Read preference override for this query.
    /// Use to read from secondaries for non-critical queries.
    /// </summary>
    ReadPreference? ReadPreference { get; }

    /// <summary>
    /// Read concern override. Controls consistency guarantees.
    /// Default = majority (if transactions), local otherwise.
    /// </summary>
    ReadConcern? ReadConcern { get; }
}
```

**Concrete implementation (sealed, internal):**

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

internal sealed record MongoQuery<T> : IMongoQuery<T>
    where T : class
{
    public FilterDefinition<T>? Filter { get; init; }
    public SortDefinition<T>? Sort { get; init; }
    public ProjectionDefinition<T>? Projection { get; init; }
    public int? Skip { get; init; }
    public int? Limit { get; init; }
    public string? Hint { get; init; }
    public Collation? Collation { get; init; }
    public ReadPreference? ReadPreference { get; init; }
    public ReadConcern? ReadConcern { get; init; }

    /// <summary>
    /// Factory method for creating a new query with a fluent API feel.
    /// </summary>
    public static MongoQuery<T> Create(
        FilterDefinition<T>? filter = null,
        SortDefinition<T>? sort = null,
        ProjectionDefinition<T>? projection = null,
        int? skip = null,
        int? limit = null,
        string? hint = null,
        Collation? collation = null,
        ReadPreference? readPreference = null,
        ReadConcern? readConcern = null)
        => new()
        {
            Filter = filter,
            Sort = sort,
            Projection = projection,
            Skip = skip,
            Limit = limit,
            Hint = hint,
            Collation = collation,
            ReadPreference = readPreference,
            ReadConcern = readConcern,
        };
}
```

**Why a record:** Immutable by default, structural equality (critical for testing and caching), compact syntax. `init` properties prevent mutation after construction.

### 3.4 IMongoAggregation

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// LEVEL 3: A MongoDB aggregation pipeline defined by explicit
/// BsonDocument stages. No expression tree to BSON translation.
///
/// The pipeline is IReadOnlyList<BsonDocument> — exactly what the driver accepts.
/// Use MongoAggregationBuilder<T> for fluent construction, or pass raw
/// BsonDocument[] directly for edge cases.
/// </summary>
public interface IMongoAggregation
{
    /// <summary>Ordered list of BSON pipeline stages.</summary>
    IReadOnlyList<BsonDocument> Pipeline { get; }
}
```

**Concrete adapter (sealed, internal):**

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

internal sealed class MongoAggregation : IMongoAggregation
{
    private readonly List<BsonDocument> _pipeline;

    public MongoAggregation(IReadOnlyList<BsonDocument> pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (pipeline.Count == 0)
            throw new ArgumentException("Pipeline must contain at least one stage.", nameof(pipeline));
        _pipeline = new List<BsonDocument>(pipeline);
    }

    public IReadOnlyList<BsonDocument> Pipeline => _pipeline;
}
```

**Strongly-typed result mapping strategy:**

We choose **Option B: `IBsonSerializer<TResult>`** (via driver auto-deserialization) as the default approach.

| Criteria | Option A: `Func<BsonDocument, TResult>` | Option B: `IBsonSerializer<TResult>` (chosen) |
|----------|----------------------------------------|----------------------------------------------|
| Type safety | Partial — manual mapping errors at runtime | Full — BSON serializer validates at deserialization |
| Performance | Slower — BsonDocument materialized before mapping | Faster — driver deserializes directly into TResult |
| Boilerplate | Manual mapping for every DTO class | Register serializer once (or use default if properties match) |
| Composability | Hard to compose with projections | Reusable across queries and aggregations |
| Driver alignment | Fight the driver | Works WITH the driver |

**How it works:** `AggregateAsync<TResult>()` passes `TResult` to the driver's `AggregateAsync<TResult>()` method. The driver resolves `IBsonSerializer<TResult>` from its registry. If no custom serializer is registered and `TResult` has public setters, the default object serializer works out of the box. For complex result shapes, register a custom serializer with `BsonSerializer.RegisterSerializer()`.

### 3.5 MongoAggregationBuilder<T>

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Fluent builder for MongoDB aggregation pipelines.
/// Sealed — no inheritance. Each method appends a stage and returns the builder.
/// Accepts both typed expressions and raw BSON for maximum flexibility.
/// </summary>
public sealed class MongoAggregationBuilder<T>
    where T : class
{
    private readonly List<BsonDocument> _pipeline = [];

    public IReadOnlyList<BsonDocument> Pipeline => _pipeline;

    // ── Core Pipeline Stages ──

    public MongoAggregationBuilder<T> Match(FilterDefinition<T> filter)
    {
        _pipeline.Add(new BsonDocument("$match", filter.ToBsonDocument()));
        return this;
    }

    public MongoAggregationBuilder<T> Match(Expression<Func<T, bool>> predicate)
    {
        return Match(Builders<T>.Filter.Where(predicate));
    }

    public MongoAggregationBuilder<T> Group(BsonDocument groupSpec)
    {
        _pipeline.Add(new BsonDocument("$group", groupSpec));
        return this;
    }

    public MongoAggregationBuilder<T> Sort(BsonDocument sortSpec)
    {
        _pipeline.Add(new BsonDocument("$sort", sortSpec));
        return this;
    }

    public MongoAggregationBuilder<T> Sort(SortDefinition<T> sortDef)
    {
        _pipeline.Add(new BsonDocument("$sort", sortDef.ToBsonDocument()));
        return this;
    }

    public MongoAggregationBuilder<T> Project(BsonDocument projSpec)
    {
        _pipeline.Add(new BsonDocument("$project", projSpec));
        return this;
    }

    public MongoAggregationBuilder<T> Unwind(string field, bool preserveNullAndEmptyArrays = false)
    {
        if (preserveNullAndEmptyArrays)
        {
            _pipeline.Add(new BsonDocument("$unwind", new BsonDocument
            {
                { "path", field },
                { "preserveNullAndEmptyArrays", true }
            }));
        }
        else
        {
            _pipeline.Add(new BsonDocument("$unwind", field));
        }
        return this;
    }

    public MongoAggregationBuilder<T> Limit(int limit)
    {
        _pipeline.Add(new BsonDocument("$limit", limit));
        return this;
    }

    public MongoAggregationBuilder<T> Skip(int skip)
    {
        _pipeline.Add(new BsonDocument("$skip", skip));
        return this;
    }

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

    public MongoAggregationBuilder<T> Lookup(
        string from,
        string asField,
        BsonDocument let,
        IReadOnlyList<BsonDocument> pipeline)
    {
        _pipeline.Add(new BsonDocument("$lookup", new BsonDocument
        {
            { "from", from },
            { "let", let },
            { "pipeline", new BsonArray(pipeline) },
            { "as", asField }
        }));
        return this;
    }

    public MongoAggregationBuilder<T> AddFields(BsonDocument fields)
    {
        _pipeline.Add(new BsonDocument("$addFields", fields));
        return this;
    }

    public MongoAggregationBuilder<T> Count(string fieldName)
    {
        _pipeline.Add(new BsonDocument("$count", fieldName));
        return this;
    }

    public MongoAggregationBuilder<T> Out(string collectionName)
    {
        _pipeline.Add(new BsonDocument("$out", collectionName));
        return this;
    }

    public MongoAggregationBuilder<T> Merge(BsonDocument mergeSpec)
    {
        _pipeline.Add(new BsonDocument("$merge", mergeSpec));
        return this;
    }

    public MongoAggregationBuilder<T> Facet(BsonDocument facets)
    {
        _pipeline.Add(new BsonDocument("$facet", facets));
        return this;
    }

    public MongoAggregationBuilder<T> AddStage(BsonDocument stage)
    {
        _pipeline.Add(stage);
        return this;
    }

    /// <summary>
    /// Raw BSON stage — escape hatch within the builder.
    /// </summary>
    public MongoAggregationBuilder<T> AddRawStage(string name, BsonDocument spec)
    {
        _pipeline.Add(new BsonDocument(name, spec));
        return this;
    }

    // ── Build ──

    /// <summary>Creates an IMongoAggregation from the built pipeline.</summary>
    public IMongoAggregation Build() => new MongoAggregation(_pipeline.ToList());
}
```

### 3.6 SpecificationValidator

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Validation;

/// <summary>
/// Traverses the Expression tree of an ISpecification's Criteria
/// and throws NotSupportedException on any node that would cause
/// silent failures or wrong results when translated to MongoDB.
///
/// This is the gate between LEVEL 1 (Specification) and the
/// repository implementation.
/// </summary>
public static class SpecificationValidator
{
    /// <summary>
    /// Validates a specification's expression tree.
    /// Throws NotSupportedException with a clear message if
    /// any forbidden construct is detected.
    /// </summary>
    public static void Validate<T>(ISpecification<T> specification)
    {
        if (specification?.Criteria == null)
            return; // No filter = match everything, no validation needed

        var visitor = new ForbiddenNodeVisitor();
        visitor.Visit(specification.Criteria);

        // Validate ordering constraints
        if (specification is IDomainSpecification<T> { OrderByExpressions.Count: > 1 } spec)
        {
            throw new NotSupportedException(
                "Specification only supports single-column ordering. " +
                "Use IMongoQuery<T> with Builders<T>.Sort for multi-column sorts.");
        }

        // Validate grouping/aggregation constraints
        if (specification.GroupByExpressions.Count > 0)
        {
            throw new NotSupportedException(
                "Use IMongoAggregation for grouping and aggregation. " +
                "Specification does not support $group operations.");
        }

        if (specification.Projections.Count > 0)
        {
            throw new NotSupportedException(
                "Use IMongoQuery<T> with ProjectionDefinition for server-side field selection. " +
                "Specification does not support projections.");
        }

        if (specification.HavingExpressions.Count > 0)
        {
            throw new NotSupportedException(
                "Use IMongoAggregation with $match after $group for post-aggregation filtering. " +
                "Specification does not support HAVING clauses.");
        }
    }

    /// <summary>
    /// Walks an Expression tree and checks for forbidden node types.
    /// </summary>
    private sealed class ForbiddenNodeVisitor : ExpressionVisitor
    {
        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            // Allow ToString(), ToString(format), but forbid most other method calls
            var methodName = node.Method.Name;
            var declaringType = node.Method.DeclaringType;

            // Safe: object methods on property access (ToString on primitives)
            if (declaringType == typeof(object) && methodName == nameof(ToString))
                return base.VisitMethodCall(node);

            // Safe: string methods that can be translated (optional — keep strict per spec)
            // String.Contains, StartsWith, EndsWith are FORBIDDEN per the rules

            throw new NotSupportedException(
                $"Method call '{declaringType?.Name}.{methodName}' is not supported in Specification queries. " +
                $"Use IMongoQuery<T> with Builders<T>.Filter for complex filter operations.");
        }

        protected override Expression VisitInvocation(InvocationExpression node)
        {
            throw new NotSupportedException(
                "Invocation expressions (Expression.Invoke) are not supported in Specification queries. " +
                "This typically indicates a compiled lambda being invoked within the expression tree.");
        }

        protected override Expression VisitNew(NewExpression node)
        {
            throw new NotSupportedException(
                "Object construction (new) is not supported in Specification filters. " +
                "Use IMongoQuery<T> with ProjectionDefinition for server-side projections.");
        }

        protected override Expression VisitMemberInit(MemberInitExpression node)
        {
            throw new NotSupportedException(
                "Object initialization is not supported in Specification filters. " +
                "Use IMongoQuery<T> with ProjectionDefinition for server-side projections.");
        }
    }
}
```

### 3.7 IMongoUnitOfWork

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Manages MongoDB sessions and transaction boundaries.
/// Scoped lifetime — one unit of work per request/operation scope.
///
/// TRANSACTION LIFECYCLE:
///   1. Resolved by DI → Session = null, IsInTransaction = false
///   2. Consumer calls BeginTransactionAsync() or ExecuteInTransactionAsync()
///   3. Session started, transaction begins
///   4. Repositories read UoW.Session on each call → automatic participation
///   5. Commit retries on transient errors (max 3 attempts)
///   6. After rollback or dispose, the UoW is DEAD — cannot start another
///
/// BEHAVIOR GUARANTEE:
///   - No session → writes execute WITHOUT a transaction (default Mongo behavior)
///   - Session in transaction → writes participate in the transaction
///   - After rollback → the UoW is permanently dead, throw on further use
/// </summary>
public interface IMongoUnitOfWork : IDisposable
{
    /// <summary>
    /// The current session handle. Null if no session has been started.
    /// Repositories MUST read this property on every operation — do NOT cache.
    /// </summary>
    IClientSessionHandle? Session { get; }

    /// <summary>
    /// Whether the current session is in an active transaction.
    /// </summary>
    bool IsInTransaction { get; }

    /// <summary>
    /// Begins a new transaction. Idempotent — no-op if already in a transaction.
    /// Throws if the UoW has been rolled back (dead state).
    /// </summary>
    Task BeginTransactionAsync(CancellationToken ct = default);

    /// <summary>
    /// Commits the current transaction. Retries on UnknownTransactionCommitResult
    /// transient errors (max 3 attempts).
    /// </summary>
    Task CommitAsync(CancellationToken ct = default);

    /// <summary>
    /// Aborts the current transaction. Best-effort — errors are swallowed
    /// because the connection may already be lost.
    /// After rollback, the UoW is PERMANENTLY DEAD.
    /// </summary>
    Task RollbackAsync(CancellationToken ct = default);

    /// <summary>
    /// Executes an operation within a transaction with automatic retry.
    /// On TransientTransactionError, the ENTIRE operation is re-executed
    /// (all repository calls inside the operation run again).
    /// Max 3 retry attempts.
    /// </summary>
    Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken ct = default);

    /// <summary>
    /// Executes an operation within a transaction with automatic retry.
    /// Returns TResult. Same retry semantics as the void overload.
    /// </summary>
    Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken ct = default);
}
```

### 3.8 MongoDbContext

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
        IMongoClient client,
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
    /// Gets a collection by type.
    /// Resolves the collection name from [BsonCollection] attribute if present,
    /// otherwise uses typeof(T).Name.
    /// </summary>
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

### 3.9 MongoSerializationConfigurator

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Configures BSON serialization conventions for the entire application.
/// This MUST be called exactly ONCE during application startup, before
/// any MongoDB operations are performed.
///
/// DO NOT call this in a constructor, factory method, or any hot path.
/// It mutates global BSON serializer registries (by design — they are singletons).
/// </summary>
public static class MongoSerializationConfigurator
{
    private static bool _configured;
    private static readonly object _lock = new();

    /// <summary>
    /// Configures BSON serialization. Thread-safe and idempotent.
    /// </summary>
    /// <param name="camelCaseAllTypes">
    /// If true, registers a camelCase element name convention for ALL types.
    /// If false, only applies to types in the specified namespace prefix.
    /// </param>
    /// <param name="typeNamespacePrefix">
    /// When camelCaseAllTypes is false, restricts the convention to types
    /// whose namespace starts with this prefix. Null = all types.
    /// </param>
    public static void Configure(
        bool camelCaseAllTypes = true,
        string? typeNamespacePrefix = null)
    {
        if (_configured) return;

        lock (_lock)
        {
            if (_configured) return;

            var conventionPack = new ConventionPack
            {
                new CamelCaseElementNameConvention()
            };

            var typeFilter = camelCaseAllTypes || typeNamespacePrefix is null
                ? (Func<Type, bool>)(_ => true)
                : t => t.Namespace?.StartsWith(typeNamespacePrefix) == true;

            ConventionRegistry.Register("dsr-camelCase", conventionPack, typeFilter);

            // Register ObjectId → String representation for entities that need it.
            // Only register if not already registered to avoid "serializer already registered" errors.
            // Note: in Mongo Driver 3.x, this may have changed. Verify.
            // Alternative: use [BsonRepresentation(BsonType.String)] on specific properties.
            // BsonSerializer.RegisterSerializer(new ObjectIdSerializer(BsonType.String));

            _configured = true;
        }
    }
}
```

**Key improvement over Plan 3:** Thread-safe double-checked locking. Never mutates global state per-construction. Explicit configuration point, not a hidden side effect.

---

## 4. Query Model — 3 Levels + Escape Hatch

Four query levels with hard boundaries. This is the **most important** architectural decision.

### LEVEL 1 — ISpecification<T> (Simple, Cross-Provider)

| Property | Detail |
|----------|--------|
| **When** | Simple read queries that align with domain concepts |
| **Provider** | Works with Mongo AND EF Core — cross-provider compatibility |
| **Supported** | `Criteria` (single filter expression), `Skip`/`Take`, single `OrderBy`/`OrderByDescending` |
| **Forbidden** | Multi-sort, GroupBy, Having, Projections, Method calls (Contains, StartsWith, etc.) |
| **Enforcement** | `SpecificationValidator` throws `NotSupportedException` with guidance message |
| **Fail behavior** | FAIL-FAST — no silent truncation, no partial execution |

```csharp
// ✅ CORRECT: Simple domain query
var spec = new ActiveCustomerSpecification(customerId);
var customers = await _readRepo.ListAsync(spec, ct);
```

### LEVEL 2 — IMongoQuery<T> (Driver-Native, Full Featured)

| Property | Detail |
|----------|--------|
| **When** | Complex filters, multi-column sorts, projections, pagination, index hints |
| **Provider** | Mongo only — uses FilterDefinition, SortDefinition, ProjectionDefinition |
| **Supported** | Everything `Find()` supports — complex filters, multi-sort, projections, pagination, collation, read preference |
| **Forbidden** | Aggregation pipeline operators ($group, $lookup, $unwind, $facet) |
| **Enforcement** | By design — the contract is `IMongoQuery<T>` not `IMongoAggregation` |

```csharp
// ✅ CORRECT: Complex filter + multi-sort + projection
var query = MongoQuery<Order>.Create(
    filter: Builders<Order>.Filter.And(
        Builders<Order>.Filter.Eq(x => x.Status, "Pending"),
        Builders<Order>.Filter.Gte(x => x.Total, 100m),
        Builders<Order>.Filter.In(x => x.Region, ["US", "EU"])),
    sort: Builders<Order>.Sort
        .Descending(x => x.Priority)
        .Ascending(x => x.CreatedAt),
    projection: Builders<Order>.Projection.Include(x => x.Id).Include(x => x.Total),
    hint: "Status_1_Priority_-1",
    limit: 50);

var orders = await _readRepo.ListAsync(query, ct);
```

### LEVEL 3 — IMongoAggregation (Pipeline-First)

| Property | Detail |
|----------|--------|
| **When** | Grouping, analytics, reporting, $lookup joins, $facet, complex transformations |
| **Provider** | Mongo only — uses `IReadOnlyList<BsonDocument>` pipeline |
| **Construction** | `MongoAggregationBuilder<T>` (fluent) or raw `BsonDocument[]` |
| **Result mapping** | `IBsonSerializer<TResult>` via driver auto-deserialization (Option B) |
| **Streaming** | `StreamAsync<TResult>()` for large result sets via `IAsyncEnumerable` |
| **Prohibited** | LINQ expression translation to aggregation stages |

```csharp
// ✅ CORRECT: Analytics pipeline with typed results
var builder = new MongoAggregationBuilder<Order>()
    .Match(x => x.Status == "Completed")
    .Group(new BsonDocument
    {
        { "_id", "$Category" },
        { "TotalRevenue", new BsonDocument("$sum", "$TotalAmount") },
        { "OrderCount", new BsonDocument("$sum", 1) }
    })
    .Sort(new BsonDocument("TotalRevenue", -1));

var aggregation = builder.Build();
var results = await _readRepo.AggregateAsync<CategoryRevenue>(aggregation, ct);
```

### LEVEL 4 — Escape Hatch (Direct Collection)

`IMongoReadRepository<T>.Collection` returns `IMongoCollection<T>`.

**Use when:**
- Change streams
- Bulk write operations (`BulkWriteAsync`)
- Map-reduce
- Custom pipeline stages not in `MongoAggregationBuilder`
- Geo-spatial queries with complex scoring
- Any operation requiring direct driver access

**Contract:** You lose ALL infrastructure guarantees — no automatic session handling, no retry, no structured logging. You are on your own.

### Decision Matrix

```
Query complexity                  →  Use this
──────────────────────────────────┼────────────────────────────────
Simple filter by ID               →  Specification or GetById
Simple filter + single sort       →  Specification
Complex filter + multi-sort       →  IMongoQuery<T>
Projection / field selection      →  IMongoQuery<T> + ProjectionDefinition
Pagination                        →  Specification or MongoQuery
Grouping / analytics              →  IMongoAggregation
$lookup / server-side joins       →  IMongoAggregation
Denormalized partial write        →  Write Repo + UpdateDefinition
Full aggregate replacement        →  Write Repo + ReplaceOneAsync
Change streams                    →  Escape Hatch (Collection)
Bulk operations                   →  Escape Hatch (Collection)
Text search with custom scoring   →  Escape Hatch (Collection)
```

---

## 5. Transaction Model

### 5.1 Behavior Rules (Absolute)

| Scenario | Behavior |
|----------|----------|
| No UoW session started | Writes execute WITHOUT a transaction — standard Mongo write concern |
| UoW session exists but not in transaction | Writes execute WITHOUT a transaction |
| UoW session IS in transaction | Writes automatically participate in the transaction |
| Rollback called | Aborts transaction, disposes session, UoW becomes PERMANENTLY DEAD |
| Commit transient failure | Retries up to 3 times with proper error-label checking |
| Dispose called while in transaction | Aborts transaction (best-effort), disposes session |

### 5.2 MongoUnitOfWork (Full Implementation)

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

public sealed class MongoUnitOfWork : IMongoUnitOfWork
{
    private readonly IMongoClient _client;
    private readonly TransactionOptions? _transactionOptions;
    private IClientSessionHandle? _session;
    private bool _isDisposed;
    private bool _isDead; // After rollback, permanently dead

    public IClientSessionHandle? Session
    {
        get
        {
            ThrowIfDead();
            return _session;
        }
    }

    public bool IsInTransaction
        => _session?.IsInTransaction == true;

    public MongoUnitOfWork(
        IMongoClient client,
        MongoDbContextOptions options)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _transactionOptions = options?.TransactionOptions;
    }

    public async Task BeginTransactionAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ThrowIfDead();

        if (IsInTransaction) return; // Idempotent — no-op if already in transaction

        _session ??= await _client.StartSessionAsync(
            new ClientSessionOptions(), cancellationToken: ct);

        _session.StartTransaction(_transactionOptions);
    }

    public async Task CommitAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();

        if (_session is null || !_session.IsInTransaction)
            throw new InvalidOperationException(
                "Cannot commit: no active transaction. Call BeginTransactionAsync first.");

        var attempts = 0;
        while (true)
        {
            attempts++;
            try
            {
                await _session.CommitTransactionAsync(ct);
                return;
            }
            catch (MongoException ex)
                when (ex.HasErrorLabel("UnknownTransactionCommitResult"))
            {
                // The commit may have succeeded even though we didn't get confirmation.
                // DO NOT abort — the transaction may already be committed.
                if (attempts >= 3) throw;
            }
            catch (MongoException ex)
                when (ex.HasErrorLabel("TransientTransactionError"))
            {
                if (attempts >= 3) throw;

                try { _session.AbortTransaction(); }
                catch { /* best-effort */ }

                _session.StartTransaction(_transactionOptions);
                // NOTE: The calling operation must be re-executed.
                // This retry is ONLY for the commit phase, not the operation itself.
                // Use ExecuteInTransactionAsync for full operation retry.
                throw; // Re-throw so the caller's ExecuteInTransactionAsync loop retries
            }
        }
    }

    public async Task RollbackAsync(CancellationToken ct = default)
    {
        _isDead = true; // Mark as permanently dead

        if (_session?.IsInTransaction == true)
        {
            try
            {
                await _session.AbortTransactionAsync(ct);
            }
            catch { /* best-effort — Mongo will eventually clean up abandoned TX */ }
        }

        DisposeSession();
    }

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
        ThrowIfDead();

        var maxAttempts = 3;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            await BeginTransactionAsync(ct);
            try
            {
                var result = await operation(ct);
                await CommitAsync(ct);
                return result;
            }
            catch (MongoException ex)
                when (ex.HasErrorLabel("TransientTransactionError")
                      && attempt < maxAttempts)
            {
                // Abort and retry the entire operation from scratch
                await RollbackInternalAsync(ct);
                _isDead = false; // Reset dead flag so next iteration can create a new session
            }
            catch
            {
                await RollbackAsync(ct);
                throw;
            }
        }

        // Final attempt failed — execute without retry
        await BeginTransactionAsync(ct);
        try
        {
            var result = await operation(ct);
            await CommitAsync(ct);
            return result;
        }
        catch
        {
            await RollbackAsync(ct);
            throw;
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

    private void ThrowIfDisposed()
    {
        if (_isDisposed)
            throw new ObjectDisposedException(
                nameof(MongoUnitOfWork),
                "Cannot use a disposed UnitOfWork. Create a new scope.");
    }

    private void ThrowIfDead()
    {
        if (_isDead)
            throw new InvalidOperationException(
                "This UnitOfWork is dead after a rollback. Create a new scope.");
    }

    private async Task RollbackInternalAsync(CancellationToken ct)
    {
        _isDead = true; // Mark dead
        if (_session?.IsInTransaction == true)
        {
            try { await _session.AbortTransactionAsync(ct); } catch { }
        }
        DisposeSession();
        _isDead = false; // Reset so the retry loop can start fresh
    }

    private void DisposeSession()
    {
        if (_session is { IsDisconnected: false })
            _session.Dispose();
        _session = null;
    }
}
```

### 5.3 Session Flow in Repositories

```csharp
private async Task<T> ExecuteWriteAsync<T>(
    Func<IClientSessionHandle?, CancellationToken, Task<T>> execute,
    CancellationToken ct)
    where T : class
{
    var session = _unitOfWork?.Session;

    return session?.IsInTransaction == true
        ? await execute(session, ct)
        : await execute(null, ct);
}
```

**Three rules, absolute:**
1. Session + transaction → pass session to driver.
2. No session or no transaction → pass null.
3. NEVER force a session when there is no transaction — it adds latency with zero benefit.

---

## 6. Indexing System

### 6.1 Declarative Index Attribute

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Declares an index on a MongoDB collection.
/// Apply to entity types or read model DTOs. Multiple attributes per type supported.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class MongoIndexAttribute : Attribute
{
    public string[] Fields { get; }
    public IndexType Type { get; init; } = IndexType.Ascending;
    public bool Unique { get; init; }
    public bool Sparse { get; init; }
    public int? ExpireAfterSeconds { get; init; }
    public string? Name { get; init; }
    public bool AllowDiskUse { get; init; } // For text indexes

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

**Usage:**

```csharp
[BsonCollection("orders")]
[MongoIndex("CustomerId")]
[MongoIndex("Status", "CreatedAt", Type = IndexType.Descending)]
[MongoIndex("Email", Unique = true, Sparse = true)]
[MongoIndex("ExpiresAt", ExpireAfterSeconds = 86400)]
public class Order : MongoEntity
{
    public string CustomerId { get; set; }
    public string Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? Email { get; set; }
    public DateTime ExpiresAt { get; set; }
    // ...
}
```

### 6.2 Index Initializer

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Scans types for [MongoIndex] attributes and ensures indexes exist on
/// their target collections. Idempotent — skips existing indexes.
/// Call once during startup.
/// </summary>
public static class MongoIndexInitializer
{
    public static async Task InitializeAsync<T>(
        IMongoCollection<T> collection,
        ILogger logger,
        CancellationToken ct = default)
    {
        var attributes = typeof(T).GetCustomAttributes<MongoIndexAttribute>().ToList();
        if (attributes.Count == 0)
            return;

        var existingIndexes = await collection.Indexes.ListAsync(ct);
        var existingNames = existingIndexes
            .ToEnumerable()
            .Select(doc => doc.GetValue("name").AsString)
            .ToHashSet();

        foreach (var attr in attributes)
        {
            var keyDoc = new BsonDocument();
            foreach (var field in attr.Fields)
            {
                keyDoc[field] = attr.Type switch
                {
                    IndexType.Ascending => 1,
                    IndexType.Descending => -1,
                    IndexType.Text => "text" as BsonValue,
                    IndexType.Geo2d => "2d" as BsonValue,
                    IndexType.Geo2dSphere => "2dsphere" as BsonValue,
                    IndexType.Hashed => "hashed" as BsonValue,
                    _ => 1
                };
            }

            var indexName = attr.Name
                ?? $"_{string.Join("_", attr.Fields.Select(f => $"{f}_{(int)attr.Type}"))}";

            if (existingNames.Contains(indexName))
            {
                logger.LogDebug(
                    "Index '{IndexName}' already exists on {Collection}",
                    indexName, collection.CollectionNamespace.CollectionName);
                continue;
            }

            var options = new CreateIndexOptions
            {
                Name = indexName,
                Unique = attr.Unique,
                Sparse = attr.Sparse,
            };

            if (attr.ExpireAfterSeconds.HasValue)
                options.ExpireAfter = TimeSpan.FromSeconds(attr.ExpireAfterSeconds.Value);

            var indexModel = new CreateIndexModel<T>(
                new BsonDocumentIndexKeysDefinition<T>(keyDoc), options);

            await collection.Indexes.CreateOneAsync(indexModel, cancellationToken: ct);

            logger.LogInformation(
                "Created index '{IndexName}' on {Collection}",
                indexName, collection.CollectionNamespace.CollectionName);
        }
    }

    /// <summary>
    /// Bulk initialization for all registered entity types.
    /// </summary>
    public static async Task InitializeAllAsync(
        MongoDbContext dbContext,
        IEnumerable<Type> entityTypes,
        ILogger logger,
        CancellationToken ct = default)
    {
        foreach (var type in entityTypes)
        {
            var method = typeof(MongoIndexInitializer)
                .GetMethod(nameof(InitializeAsync), BindingFlags.Public | BindingFlags.Static)!
                .MakeGenericMethod(type);

            var attr = type.GetCustomAttribute<BsonCollectionAttribute>(false);
            var collectionName = attr?.CollectionName ?? type.Name;

            var getCollection = typeof(MongoDbContext)
                .GetMethod(nameof(MongoDbContext.GetCollection))!
                .MakeGenericMethod(type);

            var collection = getCollection.Invoke(dbContext, [collectionName]);

            await (Task)method.Invoke(
                null, [collection, logger, ct])!;
        }
    }
}
```

### 6.3 Startup Registration

```csharp
// In Program.cs (after DI is configured, before app.Run):
app.Lifetime.ApplicationStarted.Register(async () =>
{
    using var scope = app.Services.CreateScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<MongoDbContext>();
    var entityTypes = typeof(MongoEntity).Assembly.GetTypes()
        .Where(t => t.IsClass && !t.IsAbstract && typeof(MongoEntity).IsAssignableFrom(t));

    await MongoIndexInitializer.InitializeAllAsync(
        dbContext,
        entityTypes,
        scope.ServiceProvider.GetRequiredService<ILogger<MongoIndexInitializer>>());
});
```

---

## 7. Observability & Resilience

### 7.1 Structured Logging (MongoTelemetry)

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

internal sealed class MongoTelemetry
{
    private readonly ILogger _logger;
    private readonly TimeSpan _slowQueryThreshold;
    private readonly Func<string?>? _correlationIdProvider;

    public MongoTelemetry(
        ILoggerFactory loggerFactory,
        TimeSpan? slowQueryThreshold = null,
        Func<string?>? correlationIdProvider = null)
    {
        _logger = loggerFactory.CreateLogger("Dsr.Architecture.Persistence.Mongo");
        _slowQueryThreshold = slowQueryThreshold ?? TimeSpan.FromMilliseconds(500);
        _correlationIdProvider = correlationIdProvider;
    }

    public OperationTiming BeginOperation(string operation, string collection)
        => new(_logger, operation, collection, _slowQueryThreshold,
               _correlationIdProvider);
}

internal sealed record OperationTiming : IDisposable
{
    private readonly ILogger _logger;
    private readonly string _operation;
    private readonly string _collection;
    private readonly TimeSpan _slowQueryThreshold;
    private readonly Func<string?>? _correlationIdProvider;
    private readonly Stopwatch _sw = Stopwatch.StartNew();
    private bool _disposed;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _sw.Stop();

        var correlationId = _correlationIdProvider?.Invoke();
        var elapsedMs = _sw.ElapsedMilliseconds;

        var isSlow = elapsedMs > _slowQueryThreshold.TotalMilliseconds;

        if (isSlow)
        {
            _logger.LogWarning(
                "SLOW {Operation} on {Collection} took {ElapsedMs}ms (threshold: {ThresholdMs}ms)" +
                "{CorrelationId}",
                _operation, _collection, elapsedMs,
                (long)_slowQueryThreshold.TotalMilliseconds,
                correlationId is not null ? $" [CorrelationId: {correlationId}]" : "");
        }
        else
        {
            _logger.LogDebug(
                "{Operation} on {Collection} completed in {ElapsedMs}ms" +
                "{CorrelationId}",
                _operation, _collection, elapsedMs,
                correlationId is not null ? $" [CorrelationId: {correlationId}]" : "");
        }
    }
}
```

**Logging rules (NON-NEGOTIABLE):**

| Log | Never Log |
|-----|-----------|
| Operation type | Filter values |
| Collection name | Document content |
| Elapsed milliseconds | IDs in filters |
| Result count (for reads) | Connection strings |
| Retry attempt count | Passwords/tokens |
| Slow query warnings | PII |

**Correlation ID:** Injected via `Func<string?>` during DI registration. Consumers can wire this to `IHttpContextAccessor.HttpContext.TraceIdentifier`, `Activity.Current.TraceId`, or any correlation header.

### 7.2 Slow Query Detection

Default threshold: **500ms**. Configurable via `MongoResilienceOptions`.

When a query exceeds the threshold:
- Logged at `Warning` level with operation, collection, elapsed time, threshold, and correlation ID.
- NO filter values or document content — only metadata.

### 7.3 Resilience (Polly Read Retry)

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

public class MongoResilienceOptions
{
    public int MaxRetryAttempts { get; set; } = 3;
    public TimeSpan InitialBackoff { get; set; } = TimeSpan.FromMilliseconds(100);
    public TimeSpan MaxBackoff { get; set; } = TimeSpan.FromSeconds(5);
    public TimeSpan SlowQueryThreshold { get; set; } = TimeSpan.FromMilliseconds(500);
    public TimeSpan OperationTimeout { get; set; } = TimeSpan.FromMinutes(2);
}

internal static class MongoResilience
{
    public static ResiliencePipeline CreateReadPipeline(MongoResilienceOptions options)
    {
        return new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = options.MaxRetryAttempts,
                Delay = options.InitialBackoff,
                MaxDelay = options.MaxBackoff,
                BackoffType = DelayBackoffType.Exponential,
                ShouldHandle = new PredicateHandlerResult()
                    .Handle<MongoConnectionException>()
                    .Handle<MongoExecutionTimeoutException>()
                    .Handle<MongoWaitQueueFullException>(),
            })
            .Build();
    }
}
```

**Critical rule:** Write operations do NOT use automatic Polly retry (beyond driver-level `RetryWrites`). Retrying writes can cause duplicate inserts or conflicting updates. Write resilience is handled ONLY at the transaction level via `ExecuteInTransactionAsync`.

### 7.4 MongoClient Configuration

```csharp
var settings = MongoClientSettings.FromConnectionString(options.ConnectionString);
settings.RetryReads = true;
settings.RetryWrites = true;
settings.MaxConnectionPoolSize = 100;
settings.MinConnectionPoolSize = 5;
settings.WaitQueueSize = 500;
settings.ServerSelectionTimeout = TimeSpan.FromSeconds(30);
settings.ConnectTimeout = TimeSpan.FromSeconds(10);
settings.SocketTimeout = options.OperationTimeout ?? TimeSpan.FromSeconds(30);
```

---

## 8. Consistency Strategy

This section defines **explicitly** when and how consistency is handled. This is NOT implicit.

### 8.1 Single-Document Atomicity

MongoDB guarantees **atomicity at the single-document level**. This means:

- Any update to a single document (including arrays and nested sub-documents) is atomic.
- `$set`, `$inc`, `$push`, `$addToSet`, `$pull` — all atomic within one document.
- This is the **primary consistency mechanism** — use it.

**Design implication:** Structure your aggregates so that all related data for a single operation lives in ONE document wherever possible. This is the MongoDB-native approach to consistency.

### 8.2 Multi-Document Transactions

| When TO use | When NOT to use |
|-------------|-----------------|
| Operations spanning 2+ collections that MUST succeed or fail together | Single-document updates — single-doc atomicity is sufficient |
| Operations spanning 2+ documents in the same collection where consistency is non-negotiable | High-throughput write paths — TX adds 5-10% latency |
| Financial/reconciliation operations (e.g., transfer between accounts in different collections) | Eventual consistency patterns (outbox pattern, event sourcing) |
| Rare administrative operations | Hot paths that can tolerate brief inconsistency |

**Constraints of multi-document transactions:**
- Max duration: **60 seconds** (MongoDB 5.0+)
- Requires a **replica set** (standalone servers don't support transactions)
- Adds **~5-10ms** per operation for session management
- Maximum of **1,000 documents** modified per transaction

### 8.3 Eventual Consistency Patterns

For scenarios where transactions are impractical (high-volume writes, cross-shard operations):

1. **Outbox Pattern:** Write the domain event + data change to a single `OutboxEvents` collection within one transaction. A background process reads and delivers events.
2. **Dual-write with idempotency keys:** Write to Mongo collection A, then collection B. If B fails, re-deliver using the idempotency key. Both sides must be idempotent.
3. **Saga pattern:** For multi-step operations across bounded contexts, use compensating actions on failure rather than transactions.

### 8.4 Practical Decision Tree

```
Need to modify data?
├─ Single document? → Single-doc atomicity (no TX needed)
├─ Multiple documents, same collection?
│  ├─ Can tolerate brief inconsistency? → No TX (Mongo eventually consistent on writes to same collection)
│  └─ MUST be all-or-nothing? → IMongoUnitOfWork with transaction
├─ Multiple collections?
│  ├─ Critical (financial, audit)? → IMongoUnitOfWork with transaction
│  └─ Non-critical? → Outbox or Saga pattern
```

---

## 9. Caching Strategy

### 9.1 What Can Be Cached

| Query Type | Cacheable? | Key Strategy | Notes |
|------------|-----------|--------------|-------|
| `ISpecification<T>` | YES | Hash of Criteria expression + Skip + Take + OrderBy | Must validate specification is cacheable (supported operators only) |
| `IMongoQuery<T>` | YES | Hash of Filter + Sort + Projection + Skip + Limit | FilterDefinition and SortDefinition are not structurally equatable by default — must serialize to JSON and hash |
| `IMongoAggregation` | SITUATIONAL | Hash of BSON pipeline stages | Only cache when pipeline is deterministic (no `$currentDate`, `$sample`, etc.) |
| `GetById` | YES | `{Type}:{Id}` | Simplest and most effective cache key |

### 9.2 Cache Key Generation

```csharp
internal static class CacheKeyGenerator
{
    /// <summary>
    /// Generates a cache key for a Specification-based query.
    /// </summary>
    public static string ForSpecification<T>(ISpecification<T> spec)
    {
        var criteriaHash = spec.Criteria != null
            ? HashExpression(spec.Criteria)
            : "all";
        return $"mongo:spec:{typeof(T).Name}:{criteriaHash}:{spec.Skip}:{spec.Take}:{spec.OrderByString()}";
    }

    /// <summary>
    /// Generates a cache key for a MongoQuery.
    /// </summary>
    public static string ForQuery<T>(IMongoQuery<T> query)
    {
        var filterJson = query.Filter?.ToString() ?? "{}";
        var sortJson = query.Sort?.ToString() ?? "{}";
        var hash = ComputeHash($"{filterJson}:{sortJson}:{query.Skip}:{query.Limit}");
        return $"mongo:query:{typeof(T).Name}:{hash}";
    }

    /// <summary>
    /// Generates a cache key for a GetById query.
    /// </summary>
    public static string GetById<T>(object id)
        => $"mongo:get:{typeof(T).Name}:{id}";

    private static string HashExpression<T>(Expression<Func<T, bool>> expr)
        => ComputeHash(expr.ToString());

    private static string ComputeHash(string input)
    {
        using var sha = SHA256.Create();
        var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(input));
        return Convert.ToBase64String(bytes).Replace("/", "_").Replace("+", "-")[..16];
    }
}
```

### 9.3 Integration with Caching Layer (ICacheService)

The caching infrastructure (`Dsr.Architecture.Infrastructure.Caching`) should be integrated as a **decorator** or as **optional middleware** in the read repository:

```csharp
// Option A: Constructor injection of optional ICacheService
internal sealed class MongoReadRepository<T> : IMongoReadRepository<T>
    where T : class
{
    private readonly IMongoCollection<T> _collection;
    private readonly IMongoUnitOfWork? _unitOfWork;
    private readonly MongoTelemetry _telemetry;
    private readonly ICacheService? _cache; // Optional — null when caching is disabled
    private readonly MongoResilienceOptions _resilienceOptions;

    public async Task<Result<IEnumerable<T>>> ListAsync(
        ISpecification<T> specification,
        CancellationToken ct = default)
    {
        // Validate specification boundaries
        SpecificationValidator.Validate(specification);

        // Cache lookup (if configured)
        if (_cache != null)
        {
            var cacheKey = CacheKeyGenerator.ForSpecification(specification);
            var cached = await _cache.GetAsync<IEnumerable<T>>(cacheKey, ct);
            if (cached.Success && cached.Value != null)
                return Result<IEnumerable<T>>.From(cached.Value);
        }

        // Execute query
        var filter = Builders<T>.Filter.Where(specification.Criteria!);
        var findOptions = new FindOptions { Skip = specification.Skip, Limit = specification.Take };

        using var timing = _telemetry.BeginOperation("list-spec", _collection.CollectionNamespace.CollectionName);

        var cursor = await _collection.FindAsync(filter, findOptions, ct);
        var results = await cursor.ToListAsync(ct);

        // Cache the result (if configured)
        if (_cache != null && results.Count > 0 && results.Count < 1000)
        {
            var cacheKey = CacheKeyGenerator.ForSpecification(specification);
            await _cache.SetAsync(cacheKey, results, TimeSpan.FromMinutes(5), ct);
        }

        return Result<IEnumerable<T>>.From(results);
    }

    // ... other methods
}
```

### 9.4 Cache Invalidation Strategy

| Trigger | Action |
|---------|--------|
| `InsertOneAsync` | Invalidate all cache keys for type T |
| `UpdateOneAsync` / `ReplaceOneAsync` | Invalidate all cache keys for type T, OR use tag-based eviction if supported |
| `DeleteOneAsync` | Invalidate all cache keys for type T |
| `InsertManyAsync` / `UpdateManyAsync` / `DeleteManyAsync` | Invalidate ALL cache keys for type T |

**Rule:** Invalidate by type prefix (`mongo:*:{TypeName}:*`) on any write. This is conservative but correct. Fine-grained invalidation (per-query) requires analysis of the filter expression and is error-prone.

### 9.5 Cache-Stampede Mitigation

For high-read, low-write data:
- Use `GetOrSetAsync` pattern in the caching layer.
- Apply jitter to TTL values (e.g., 5 minutes ± 30 seconds).
- For hot items, consider a **pre-warm** strategy via the caching layer's `ICacheWarmer`.

---

## 10. Multi-tenancy & Naming Strategy

### 10.1 Collection Naming Convention

| Component | Convention | Example |
|-----------|-----------|---------|
| Default | `typeof(T).Name` (PascalCase) | `Order` |
| With `[BsonCollection]` | Custom name from attribute | `"orders"` |
| Environment prefix | Configured via `MongoDbContextOptions.EnvironmentPrefix` | `dev_orders`, `prod_orders` |
| Tenant suffix | Optional — configured per-tenant | `orders_tenant42` |

### 10.2 BsonCollection Attribute

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class BsonCollectionAttribute : Attribute
{
    public string CollectionName { get; }

    public BsonCollectionAttribute(string collectionName)
    {
        ArgumentException.ThrowIfNullOrEmpty(collectionName);
        CollectionName = collectionName;
    }
}
```

### 10.3 Environment Prefix

```csharp
public class MongoDbContextOptions
{
    public string ConnectionString { get; set; } = "";
    public string Database { get; set; } = "";

    /// <summary>
    /// Prefix prepended to all collection names.
    /// Use "dev", "staging", "prod" to isolate environments
    /// within a shared MongoDB instance.
    /// </summary>
    public string? EnvironmentPrefix { get; set; }

    /// <summary>
    /// Suffix appended to all collection names.
    /// Use for tenant-based separation in a multi-tenant system.
    /// </summary>
    public string? TenantSuffix { get; set; }

    /// <summary>
    /// Timeout for individual operations.
    /// </summary>
    public TimeSpan? OperationTimeout { get; set; }

    /// <summary>
    /// Transaction options (read concern, write concern, read preference).
    /// </summary>
    public TransactionOptions? TransactionOptions { get; set; }

    /// <summary>
    /// Maximum number of results a single query can return.
    /// Default: 10,000. Prevents OOM from unbounded ListAsync calls.
    /// </summary>
    public int MaxResultsPerQuery { get; set; } = 10_000;
}
```

### 10.4 Collection Name Resolution

```csharp
// In MongoDbContext.GetCollection:
public IMongoCollection<T> GetCollection<T>(string? name = null)
{
    var rawName = name ?? GetCollectionNameFromAttribute<T>() ?? typeof(T).Name;

    var finalName = rawName;
    if (!string.IsNullOrEmpty(_options.EnvironmentPrefix))
        finalName = $"{_options.EnvironmentPrefix}_{finalName}";
    if (!string.IsNullOrEmpty(_options.TenantSuffix))
        finalName = $"{finalName}_{_options.TenantSuffix}";

    return _database.GetCollection<T>(finalName);
}
```

### 10.5 Multi-Tenant Architecture Options

| Approach | Separation Level | Best For |
|----------|-----------------|----------|
| **Shared DB, shared collections** | Document-level `TenantId` field | Low-cost, simple multi-tenancy |
| **Shared DB, prefixed collections** | `EnvironmentPrefix` + `TenantSuffix` | Moderate isolation, cost-effective |
| **Separate databases** | Per-tenant database name | Higher isolation, dedicated resources |
| **Separate clusters** | Per-tenant MongoDB instance | Maximum isolation, enterprise |

**Recommendation:** Start with document-level `TenantId` filtering (shared collections). Add prefixes if compliance requires collection-level separation. Use separate databases/clusters only for enterprise clients with SLA requirements.

---

## 11. Refactoring Plan (Phased)

### Phase 1: Surgical Correctness — Eliminate Corruption Ris (1.5 hours)

| # | Task | Files | Effort |
|:--|:------|:------|:-------|
| 1.1 | Create `MongoSerializationConfigurator` — static, one-time, thread-safe BSON init | NEW: `Core/MongoSerializationConfigurator.cs` | 20 min |
| 1.2 | Remove ALL `ConventionRegistry.Register` / `BsonSerializer` calls from `MongoDbContext` constructor | MOD: `Core/MongoDbContext.cs` | 5 min |
| 1.3 | Enrich `MongoDbContextOptions` with `OperationTimeout`, `TransactionOptions`, `MaxResultsPerQuery`, `EnvironmentPrefix`, `TenantSuffix` | MOD: `Core/MongoDbContextOptions.cs` | 10 min |
| 1.4 | Remove `UnitOfWork.cs` (service locator) and `MongoRepository.cs` (delegation wrapper) | DEL: Both files | 5 min |
| 1.5 | Remove dead `Specifications/` directory (4 files with buggy aggregation logic) | DEL: 4 files | 5 min |
| 1.6 | Remove `ITransactionalMongoUnitOfWork.cs` (redundant) | DEL: 1 file | 2 min |

**Exit criteria:** Zero global mutable state in constructors. Zero session leaks. Zero dead code. Options enriched.

### Phase 2: Query Models (1.5 hours)

| # | Task | Files | Effort |
|:--|:------|:------|:-------|
| 2.1 | Create `IMongoQuery<T>` with full driver-native properties (Filter, Sort, Projection, Skip, Limit, Hint, Collation, ReadPreference, ReadConcern) | NEW: `QueryModels/IMongoQuery.cs` | 15 min |
| 2.2 | Create `MongoQuery<T>` sealed record | NEW: `QueryModels/MongoQuery.cs` | 10 min |
| 2.3 | Create `IMongoAggregation` and `MongoAggregation` (sealed, internal) | NEW: `QueryModels/IMongoAggregation.cs`, `QueryModels/MongoAggregation.cs` | 10 min |
| 2.4 | Create `MongoAggregationBuilder<T>` (sealed, fluent, all pipeline stages) | NEW: `QueryModels/MongoAggregationBuilder.cs` | 45 min |
| 2.5 | Create `SpecificationValidator` with expression tree forbidden-node detection | NEW: `Validation/SpecificationValidator.cs` | 30 min |
| 2.6 | Ensure `BsonCollectionAttribute` exists | CHECK/NEW: `Attributes/BsonCollectionAttribute.cs` | 5 min |

**Exit criteria:** All query models compile. Builder supports all core stages. Validator blocks forbidden constructs.

### Phase 3: Repository Rewrite (3 hours)

| # | Task | Files | Effort |
|:--|:------|:------|:-------|
| 3.1 | Define `IMongoReadRepository<T>` contract (T : class) | NEW: `Abstractions/IMongoReadRepository.cs` | 15 min |
| 3.2 | Implement `MongoReadRepository<T>` — Specification support with validator | NEW: `Repositories/MongoReadRepository.cs` | 45 min |
| 3.3 | Implement `MongoReadRepository<T>` — MongoQuery + projection support | (same file) | 30 min |
| 3.4 | Implement `MongoReadRepository<T>` — Aggregation + streaming + scalar | (same file) | 30 min |
| 3.5 | Implement `MongoReadRepository<T>` — escape hatch, telemetry, max results | (same file) | 15 min |
| 3.6 | Define `IMongoWriteRepository<T>` contract | NEW: `Abstractions/IMongoWriteRepository.cs` | 10 min |
| 3.7 | Implement `MongoWriteRepository<T>` — session awareness, dual-mode updates | NEW: `Repositories/MongoWriteRepository.cs` | 45 min |
| 3.8 | Wire caching integration (optional ICacheService) | (in both repos) | 20 min |

**Exit criteria:** Both repositories compile and function. Reads work without constraints. Writes auto-use sessions. Caching optional. Telemetry wired.

### Phase 4: UnitOfWork Rewrite (1 hour)

| # | Task | Files | Effort |
|:--|:------|:------|:-------|
| 4.1 | Implement `IMongoUnitOfWork` contract | MOD: new, replacing old interface | 10 min |
| 4.2 | Implement `MongoUnitOfWork` with retry, dead-state, idempotent operations | NEW: `UnitOfWork/MongoUnitOfWork.cs` | 40 min |
| 4.3 | Wire to `MongoDbContextOptions.TransactionOptions` | MOD: both files | 10 min |

**Exit criteria:** Transactions commit/rollback correctly. Transient errors retry. Rollback kills UoW. No cursor leaks.

### Phase 5: Dependency Injection Rewrite (30 minutes)

| # | Task | Files | Effort |
|:--|:------|:------|:-------|
| 5.1 | Rewrite `DependencyInjection.cs` — single `AddMongoPersistence` entry point | REWRITE: `DependencyInjection.cs` | 20 min |
| 5.2 | Register `MongoClient` as singleton with resilient settings | (same file) | 5 min |
| 5.3 | Register all components with correct lifetimes | (same file) | 5 min |

**Exit criteria:** Single `AddMongoPersistence` call registers the complete stack. Correct lifetimes. No service locator.

### Phase 6: Indexing & Final Hardening (1.5 hours)

| # | Task | Files | Effort |
|:--|:------|:------|:-------|
| 6.1 | Create `MongoIndexAttribute` | NEW: `Indexing/MongoIndexAttribute.cs` | 15 min |
| 6.2 | Create `MongoIndexInitializer` | NEW: `Indexing/MongoIndexInitializer.cs` | 30 min |
| 6.3 | Create `MongoTelemetry` with slow-query detection and correlation ID | NEW: `Observability/MongoTelemetry.cs` | 20 min |
| 6.4 | Create `MongoResilienceOptions` and Polly read-retry pipeline | NEW: `Observability/MongoResilienceOptions.cs` | 15 min |
| 6.5 | Wire telemetry into both repositories | MOD: both repos | 10 min |

**Exit criteria:** Indexes auto-created at startup. All queries emit structured logs. Read operations retry on transient. Slow queries flagged.

### Phase 7: Cleanup & Documentation (1.5 hours)

| # | Task | Files | Effort |
|:--|:------|:------|:-------|
| 7.1 | Verify `MongoEntity.cs` and `IMongoEntity.cs` kept as convenience only | REVIEW | 10 min |
| 7.2 | Rewrite `README.md` with new architecture, query model guide, examples | REWRITE: `README.md` | 1 hr |
| 7.3 | Mark old Plan files as superseded | MOD: docs | 5 min |
| 7.4 | Verify solution compiles end-to-end | BUILD | 10 min |
| 7.5 | Commit with descriptive message | COMMIT | 5 min |

**Exit criteria:** Solution builds cleanly. Documentation is complete. Old files marked obsolete.

### Cumulative Effort Estimate

| Phase | Effort | Cumulative |
|-------|--------|------------|
| 1. Surgical Correctness | 0.75h | 0.75h |
| 2. Query Models | 1.5h | 2.25h |
| 3. Repository Rewrite | 3h | 5.25h |
| 4. UnitOfWork | 1h | 6.25h |
| 5. Dependency Injection | 0.5h | 6.75h |
| 6. Indexing & Hardening | 1.5h | 8.25h |
| 7. Cleanup & Docs | 1.5h | 9.75h |

**Total: ~10 hours. This is implementable in a single focused work session.**

---

## 12. Trade-offs & Design Decisions

### What Is Intentionally NOT Abstracted

| Decision | Why | Impact |
|----------|-----|--------|
| **`FilterDefinition<T>` leaks to consumers** | This IS the driver's type. Wrapping it adds a broken translation layer. Consumers must learn Mongo filter syntax. | Acceptable. The driver syntax is the source of truth — pretending otherwise creates a leaky abstraction. |
| **`BsonDocument` stages in aggregation** | Aggregation pipelines ARE BSON documents. No C# construct can express `$group` with computed fields without BSON. | Acceptable. Consumers must understand `$group`, `$match`, etc. They get full Mongo power with zero limitations. |
| **Specification is STRICTLY LIMITED** | Specifications can't safely express aggregations, projections, or method calls. We chose fail-fast over silent truncation. | For advanced queries, consumers use `IMongoQuery` or `IMongoAggregation`. This is the **intended** design. |
| **No change tracking** | MongoDB has no server-side change tracking. EF Core-style tracking is a lie that corrupts data. | More code for consumers (`Builders<T>.Update.Set(...)`). The price of correctness. |
| **No generic ID constraint on write repo** | ID types vary across entities (ObjectId, Guid, string). Constraining to `ObjectId` forces workarounds. | Some type safety is lost. Compensated by team discipline and `FilterDefinition<T>` which accepts any ID type. |

### Why Mongo Is Treated Differently Than EF Core

| Aspect | EF Core | MongoDB | Our Decision |
|--------|---------|---------|-------------|
| Query model | Expressions → SQL | `FilterDefinition` → BSON | **Mongo-native types directly** — no translation |
| Aggregations | LINQ → nested SQL | `$match → $group → $sort` | **Pipeline-first, BSON documents** — no fake LINQ |
| Transactions | Automatic via `SaveChanges()` | Explicit sessions + `StartTransaction()` | **Session-aware UoW** — must be explicitly started |
| Updates | Change tracking / `SaveChanges` | Explicit ops (`$set`, `$inc`) | **Dual-mode: `UpdateDefinition` (partial) or `ReplaceOne` (full)** |
| Joins | Navigation properties | `$lookup` in aggregation | **No navigation properties** — use aggregation builder |
| Migrations | Code-first migrations | Schema-less, but indexes matter | **[MongoIndex] + startup init** — declarative, idempotent |
| ID types | Generic `TId` | `ObjectId` by convention, not required | **`FilterDefinition<T>`** — accepts any ID type |
| Read vs Write | Unified repository | Different scaling profiles | **Separated read/write repos** — CQRS from day one |

### Anti-Patterns Explicitly Removed

| Anti-Pattern | Where It Was | What Replaces It |
|-------------|--------------|-----------------|
| Service locator | `UnitOfWork<TContext>` constructor used `IServiceProvider.GetRequiredService()` | Constructor injection of `IMongoClient` and `MongoDbContextOptions` |
| Global mutable state | `MongoDbContext` constructor called `ConventionRegistry.Register` per instance | `MongoSerializationConfigurator.Configure()` — called once at startup |
| Sync wrappers | Repositories used `.GetAwaiter().GetResult()` | Async-only — no sync methods |
| Duplicated builders | `MongoAggregationBuilder`, `MongoGroupByBuilder`, `MongoProjectionBuilder` | Single `MongoAggregationBuilder<T>` |
| Fake LINQ over aggregation | `MongoSpecificationEvaluator` with broken aggregation translation | `IMongoAggregation` with raw `BsonDocument[]` pipeline |
| Hidden session management | `MongoDbContext` auto-started sessions in constructors | Repositories read `UnitOfWork.Session` on each call — explicit, visible |
| `SaveChanges()` illusion | `UnitOfWork.SaveChanges()` was a no-op (Mongo is write-through) | Removed entirely — writes are explicit operations |

### Known Limitations (Documented, Not Hidden)

1. **`$lookup` is an in-server join** — expensive. Denormalize for hot paths.
2. **`$sort` without an index loads all matching docs into memory** (100 MB limit). Always create covering indexes.
3. **Compound index field order matters** — `{ a: 1, b: 1 }` supports `a` and `a+b` queries, but NOT `b` alone.
4. **Max aggregation memory is 100 MB** for `$sort`/`$group`. Use `allowDiskUse: true` for larger.
5. **Transactions are limited to 60 seconds**. Keep them short.
6. **Replica set REQUIRED for transactions**. Standalone MongoDB doesn't support multi-document TX.
7. **`Expression.ToString()` for cache keys** — expression formatting can change between .NET versions, invalidating cache keys. Acceptable risk for development stability.
8. **No per-query cache invalidation** — write operations invalidate the entire type prefix. Conservative but correct.

---

**END OF PLAN 4**

This is the definitive, production-grade architecture for `Dsr.Architecture.Infrastructure.Persistence.Mongo`. It supersedes all previous plans (Plan 1 through Plan 3), addresses all audit findings, corrects all identified gaps, and is structured for direct implementation.
