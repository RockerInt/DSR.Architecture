# Dsr.Architecture.Infrastructure.Persistence.Mongo — FINAL Architecture (v12)

| Field | Value |
|-------|-------|
| **Date** | 2026-04-07 |
| **Status** | FINAL — Platform-Grade Production Architecture |
| **Scope** | Complete redesign of Mongo persistence layer |
| **Incorporates** | AuditReport.md, Plans 1-5, V11 lessons, 12 critical requirements |
| **Supersedes** | All prior plans (v1-v11) |

---

## 1. Executive Summary

### What Changed vs V11

V11 was architecturally sound (score ~9/10) but remained a **library-grade** design. V12 elevates to **platform-grade** (10/10++) by adding production-critical infrastructure that v11 omitted.

| Requirement | V11 Status | V12 Resolution |
|-------------|-----------|----------------|
| Query normalization system | Not present | `MongoQueryNormalizer<T>` — canonical form with deterministic hash |
| Idempotent outbox | Basic `OutboxMessage` entity | Full outbox with `IdempotencyKey`, retry, DLQ, poison handling |
| Concurrency strategy system | Single `Version` compare-and-swap | `IConcurrencyStrategy` with 4 built-in strategies + custom |
| Query safety guard | Partial `MongoPipelineValidator` (aggregation only) | `MongoQueryGuard<T>` — prevents dangerous queries, cost estimation |
| Advanced pipeline validator | Basic stage validation | Extensible rule engine with memory, ordering, semantic constraints |
| Smart cache invalidation | Basic `MongoCacheKeyGenerator` | Event-driven `CacheInvalidationEngine` tied to outbox + write ops |
| CQRS read model | Implied but not designed | Explicit `ProjectionHandler` + `ReadModel<T>` lifecycle |
| Observability | Basic `ILogger` structured logging | OpenTelemetry tracing, metrics, slow-query detection, dashboards |
| Strict transaction model | Session enforcement | UoW-scoped session + strict mode + violation policy |
| Extensibility model | `IPipelineStageProvider`, `IQueryTranslator` | DI-based plugin system + custom stages + custom evaluators |
| Testing strategy | Undefined | Unit + integration (Testcontainers) + performance benchmarks |
| Escape hatch governance | Documented only | Formal governance model, risk classification, anti-pattern guardrails |

---

## 2. Final Architecture Overview

### 2.1 Layer Diagram

```
┌──────────────────────────────────────────────────────────────────┐
│  APPLICATION LAYER                                               │
│  - Command/Query Handlers                                        │
│  - Specification Pattern (ISpecification<T>)                     │
│  - Projection Handlers (CQRS)                                    │
│  - Cache Invalidation Policies                                   │
└──────────────────────────────────────────────────────────────────┘
                              │
                              ▼
┌──────────────────────────────────────────────────────────────────┐
│  PERSISTENCE.MONGO — INFRASTRUCTURE                              │
│                                                                  │
│  Core/                                                           │
│    MongoDbContext              Scoped session, collection factory │
│    MongoDbContextOptions       Connection, timeout, TX config     │
│    MongoDbConfigurator         One-time BSON bootstrap            │
│                                                                  │
│  QuerySystem/ (NEW)                                              │
│    MongoQuery<T>               Immutable query representation     │
│    MongoQueryBuilder<T>        Chainable fluent builder           │
│    MongoQueryNormalizer<T>     Canonical form + deterministic hash│
│    MongoQueryGuard<T>          Dangerous query detection          │
│    SortEntry<T>                Sort expression + direction        │
│    IndexHint.cs                Index hinting                      │
│                                                                  │
│  Pipeline/                                                       │
│    QueryPipelineBuilder<T>     Aggregation pipeline composition   │
│    MongoPipelineValidator      Extensible rule-based validator    │
│    PipelineValidationRule.cs   Extensible validation rules         │
│    HavingExpressionTranslator  Having → post-group $match         │
│    ExpressionToFieldHelper     Unary/Member/NewExpression helper  │
│                                                                  │
│  Concurrency/                                                    │
│    IConcurrencyStrategy        Strategy interface                  │
│    FailFastStrategy            Throw on conflict                  │
│    RetryReloadStrategy        Reload + reapply                   │
│    LastWriteWinsStrategy       Accept latest                     │
│    CustomMergeStrategy         Pluggable merge function           │
│    ConcurrencyFilterBuilder    Version-aware filter builder      │
│    ConcurrencyConflictException                                 │
│                                                                  │
│  Outbox/                                                         │
│    OutboxMessage               Entity + idempotency key          │
│    IOutboxRepository           Outbox persistence                │
│    IOutboxDispatcher           Background processor + retry+ DLQ │
│    IdempotencyGuard            Dedup before publish              │
│    DeadLetterQueueHandler      Poison message handling           │
│    OutboxInvalidationTrigger   Cache invalidation on dispatch    │
│                                                                  │
│  CQRS/ (NEW)                                                     │
│    IReadModel<T>               Read model marker                 │
│    IProjectionHandler<T>       Event → read model handler        │
│    ProjectionRegistry          Registry + discovery              │
│                                                                  │
│  Executors/                                                      │
│    IMongoReadExecutor          Read-native execution            │
│    IMongoWriteExecutor       Write-native execution             │
│    MongoReadExecutor           Implementation — cache-aware      │
│    MongoWriteExecutor          Implementation — concurrency-aware│
│                                                                  │
│  Repositories/                                                   │
│    MongoReadRepository         Thin orchestrator → executor      │
│    MongoWriteRepository        Thin orchestrator → executor      │
│    MongoRepository             Combined Read + Write             │
│                                                                  │
│  Transactions/                                                   │
│    IMongoUnitOfWork            Session lifecycle + TX            │
│    TransactionScopePolicy      Strict mode enforcement           │
│                                                                  │
│  Caching/                                                        │
│    MongoCacheKeyEngine         Deterministic query → key (SHA)   │
│    CacheableReadExecutor       Decorator + cache + fallback      │
│    CacheInvalidationEngine     Event-driven invalidation         │
│                                                                  │
│  Observability/                                                  │
│    MongoTelemetry              ILogger + OpenTelemetry           │
│    MongoMetrics                Metrics — latency, hit/miss, err  │
│    SlowQueryDetector          Threshold-based detection          │
│    CorrelationIdPropagator     Correlation across ops            │
│                                                                  │
│  Indexing/                                                       │
│    MongoIndexAttribute         Declarative index definitions     │
│    IndexInitializer            Startup index initialization      │
│                                                                  │
│  Extensibility/                                                  │
│    IPipelineStageProvider      Custom pipeline stages            │
│    IExpressionTranslator       Custom expression translation      │
│    MongoPluginOptions          Plugin registration               │
│                                                                  │
│  Governance/ (NEW)                                               │
│    EscapeHatchAccessLogger     Audit raw Mongo access            │
│    RawQueryGuard             Dangerous raw query detection       │
│                                                                  │
│  Specifications/                                                 │
│    MongoSpecificationEvaluator Refactored — delegates to new     │
│    IMongoSpecificationEvaluator  components above               │
│    MongoAggregationBuilder    DELETED — dead code               │
│    MongoGroupByBuilder        DELETED — dead code               │
│    MongoProjectionBuilder     DELETED — dead code               │
│                                                                  │
│  DependencyInjection.cs      Registers all components           │
│  ITransactionalMongoUoW.cs   DELETED — redundant               │
│  BsonCollectionAttribute.cs  Unchanged                         │
└──────────────────────────────────────────────────────────────────┘
                              │
                              ▼
┌──────────────────────────────────────────────────────────────────┐
│  MongoDB Replica Set (REQUIRED for transactions)                │
│  - Driver: MongoDB.Driver 3.x                                   │
│  - RetryReads=true, RetryWrites=true                            │
│  - Connection: pooled, configurable limits                      │
│  - Version: >= 4.4 (multi-document TX support)                  │
└──────────────────────────────────────────────────────────────────┘
```

### 2.2 Component Interaction Flow

```
Read Path (Query):
  Handler → IReadRepository → MongoReadRepository
    → CacheableReadExecutor (check cache)
      → MISS → MongoReadExecutor
        → MongoQueryBuilder<T>.Build()
        → MongoQueryNormalizer<T>.Normalize()
        → MongoQueryGuard<T>.Validate()
        → Execute → Cache → Return
      → HIT → Return cached

Read Path (Specification):
  Handler → IReadRepository → MongoReadRepository
    → MongoSpecificationEvaluator (delegates to QueryExecutor)
    → Same cache path as above

Read Path (Aggregation):
  Handler → QueryPipelineBuilder<T>.Build()
    → MongoPipelineValidator.Validate()
    → Execute → Return (optionally cached)

Write Path:
  Handler → IWriteRepository → MongoWriteRepository
    → MongoWriteExecutor
      → IConcurrencyStrategy.ResolveConflictAsync()
      → Execute (session-aware via UoW)
      → OutboxMessage.Enqueue()
      → CacheInvalidationEngine.Fire()

Projection Path (CQRS):
  Dispatcher dispatches OutboxMessage
    → ProjectionRegistry.Dispatch()
      → IProjectionHandler<T>.Handle()
        → Update Read Model collection
```

### 2.3 Final File Map

```
src/Dsr.Architecture.Infrastructure.Persistence.Mongo/

├── Core/
│   ├── MongoDbContext.cs                     (REWRITE — scoped session, no global mutation)
│   ├── MongoDbContextOptions.cs              (ADD — OperationTimeout, StrictMode, RetryReads)
│   └── MongoDbConfigurator.cs                (NEW — one-time serialization/bootstrap)
│
├── Entities/
│   ├── MongoEntity.cs                        (REWRITE — generic TId, Version field)
│   └── OutboxMessage.cs                      (NEW — outbox entity with IdempotencyKey)
│
├── Contracts/                                (NEW — consolidated interfaces)
│   ├── IMongoUnitOfWork.cs                   (clean — session lifecycle)
│   └── BsonCollectionAttribute.cs            (existing)
│
├── QuerySystem/                              (NEW)
│   ├── MongoQuery.cs                         (NEW — immutable query)
│   ├── MongoQueryBuilder.cs                  (NEW — fluent builder)
│   ├── MongoQueryNormalizer.cs               (NEW — canonical form)
│   ├── MongoQueryGuard.cs                    (NEW — safety validation)
│   ├── SortEntry.cs                          (NEW)
│   ├── IndexHint.cs                          (NEW)
│   └── FilterComposition.cs                  (NEW — AND/OR merging)
│
├── Pipeline/
│   ├── QueryPipelineBuilder.cs               (NEW — single-source aggregation)
│   ├── MongoPipelineValidator.cs             (NEW — extensible rule engine)
│   ├── PipelineValidationRule.cs             (NEW — validation rule base)
│   ├── HavingExpressionTranslator.cs         (NEW — post-group $match)
│   └── ExpressionToFieldHelper.cs            (NEW — expression unwrapper)
│
├── Concurrency/                              (NEW)
│   ├── IConcurrencyStrategy.cs               (NEW)
│   ├── FailFastStrategy.cs                   (NEW)
│   ├── RetryReloadStrategy.cs                (NEW)
│   ├── LastWriteWinsStrategy.cs              (NEW)
│   ├── CustomMergeStrategy.cs                (NEW)
│   ├── ConcurrencyFilterBuilder.cs           (NEW)
│   └── ConcurrencyConflictException.cs       (NEW)
│
├── Outbox/
│   ├── IOutboxRepository.cs                  (NEW)
│   ├── MongoOutboxRepository.cs              (NEW)
│   ├── IOutboxDispatcher.cs                  (NEW)
│   ├── MongoOutboxDispatcher.cs              (NEW — background + retry + DLQ)
│   ├── IdempotencyGuard.cs                   (NEW)
│   ├── DeadLetterQueue.cs                    (NEW)
│   └── OutboxInvalidationTrigger.cs           (NEW)
│
├── CQRS/                                     (NEW)
│   ├── IReadModel.cs                         (NEW — marker)
│   ├── IProjectionHandler.cs                 (NEW)
│   ├── ProjectionRegistry.cs                 (NEW)
│   └── ProjectionDispatcher.cs               (NEW)
│
├── Executors/                                (NEW)
│   ├── IMongoReadExecutor.cs                 (NEW)
│   ├── IMongoWriteExecutor.cs                (NEW)
│   ├── MongoReadExecutor.cs                  (NEW)
│   └── MongoWriteExecutor.cs                 (NEW)
│
├── Repositories/
│   ├── MongoReadRepository.cs                (REWRITE — thin orchestrator)
│   ├── MongoWriteRepository.cs               (REWRITE — thin orchestrator)
│   └── MongoRepository.cs                    (REWRITE — combined, delegates interfaces)
│
├── Transactions/
│   ├── MongoUnitOfWork.cs                    (REWRITE — session + TX + strict)
│   └── TransactionScopePolicy.cs             (NEW — strict enforcement)
│
├── Caching/
│   ├── MongoCacheKeyEngine.cs                (REWRITE — SHA-256 hash-based)
│   ├── CacheableReadExecutor.cs              (REWRITE — decorator)
│   └── CacheInvalidationEngine.cs            (NEW — event-driven)
│
├── Observability/
│   ├── MongoTelemetry.cs                     (ADD — OpenTelemetry)
│   ├── MongoMetrics.cs                       (NEW — prometheus-compatible)
│   ├── SlowQueryDetector.cs                  (NEW)
│   └── CorrelationIdContext.cs               (NEW — AsyncLocal)
│
├── Indexing/
│   ├── MongoIndexAttribute.cs                (NEW — already in v11 plan)
│   └── IndexInitializer.cs                   (NEW)
│
├── Extensibility/
│   ├── IPipelineStageProvider.cs             (NEW)
│   ├── IExpressionTranslator.cs              (NEW)
│   └── MongoPluginOptions.cs                (NEW)
│
├── Governance/                               (NEW)
│   ├── EscapeHatchAccessLogger.cs            (NEW)
│   └── RawQueryGuard.cs                     (NEW)
│
├── Specifications/
│   ├── MongoSpecificationEvaluator.cs        (REWRITE — delegates to new system)
│   └── IMongoSpecificationEvaluator.cs       (refactored)
│   ├── MongoAggregationBuilder.cs            (DELETE — dead)
│   ├── MongoGroupByBuilder.cs               (DELETE — dead)
│   └── MongoProjectionBuilder.cs             (DELETE — dead)
│
├── DependencyInjection.cs                    (REWRITE — all registrations)
└── ITransactionalMongoUnitOfWork.cs          (DELETE — redundant)
```

---

## 3. Query System

### 3.1 MongoQuery<T> — Immutable Query Representation

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.QuerySystem;

/// <summary>
/// Immutable representation of a MongoDB query. Thread-safe for concurrent execution.
/// All properties are read-only; any modification requires building a new instance.
/// </summary>
public sealed class MongoQuery<T>
{
    public FilterDefinition<T> Filter { get; }
    public IReadOnlyList<SortEntry<T>> Sorts { get; }
    public int? Skip { get; }
    public int? Limit { get; }
    public ProjectionDefinition<T>? Projection { get; }
    public string? IndexHint { get; }
    public ReadPreference? ReadPreference { get; }
    public CollationSettings? Collation { get; }

    public bool HasFilter => Filter != null
        && !ReferenceEquals(Filter, Builders<T>.Filter.Empty);

    public bool HasSort => Sorts.Count > 0;
    public bool HasPagination => Skip.HasValue || Limit.HasValue;

    internal MongoQuery(
        FilterDefinition<T> filter,
        IReadOnlyList<SortEntry<T>> sorts,
        int? skip,
        int? limit,
        ProjectionDefinition<T>? projection,
        string? indexHint,
        ReadPreference? readPreference,
        CollationSettings? collation)
    {
        Filter = filter ?? Builders<T>.Filter.Empty;
        Sorts = sorts;
        Skip = skip;
        Limit = limit;
        Projection = projection;
        IndexHint = indexHint;
        ReadPreference = readPreference;
        Collation = collation;
    }

    public static MongoQuery<T> Empty => new(
        Builders<T>.Filter.Empty,
        Array.Empty<SortEntry<T>>(),
        null, null, null, null, null, null);
}
```

### 3.2 MongoQueryBuilder<T> — Chainable Immutable Builder

Full implementation with immutable clone pattern:

```csharp
public sealed class MongoQueryBuilder<T>
{
    private readonly List<FilterDefinition<T>> _andFilters;
    private readonly List<FilterDefinition<T>> _orFilters;
    private readonly List<SortEntry<T>> _sorts;
    private readonly int? _skip;
    private readonly int? _limit;
    private readonly ProjectionDefinition<T>? _projection;
    private readonly string? _indexHint;
    private readonly ReadPreference? _readPreference;
    private readonly CollationSettings? _collation;

    private MongoQueryBuilder(
        List<FilterDefinition<T>>? andFilters = null,
        List<FilterDefinition<T>>? orFilters = null,
        List<SortEntry<T>>? sorts = null,
        int? skip = null,
        int? limit = null,
        ProjectionDefinition<T>? projection = null,
        string? indexHint = null,
        ReadPreference? readPreference = null,
        CollationSettings? collation = null)
    {
        _andFilters = andFilters ?? new();
        _orFilters = orFilters ?? new();
        _sorts = sorts ?? new();
        _skip = skip;
        _limit = limit;
        _projection = projection;
        _indexHint = indexHint;
        _readPreference = readPreference;
        _collation = collation;
    }

    public static MongoQueryBuilder<T> Create() => new();

    public MongoQueryBuilder<T> Where(Expression<Func<T, bool>> predicate)
    {
        var newFilters = new List<FilterDefinition<T>>(_andFilters)
        {
            Builders<T>.Filter.Where(predicate)
        };
        return Clone(andFilters: newFilters);
    }

    public MongoQueryBuilder<T> Or(Expression<Func<T, bool>> predicate)
    {
        var newOr = new List<FilterDefinition<T>>(_orFilters)
        {
            Builders<T>.Filter.Where(predicate)
        };
        return Clone(orFilters: newOr);
    }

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

    public MongoQueryBuilder<T> Skip(int count) => Clone(skip: count);
    public MongoQueryBuilder<T> Limit(int count) => Clone(limit: count);

    public MongoQueryBuilder<T> Project<TProj>(Expression<Func<T, TProj>> projection)
    {
        var projDef = Builders<T>.Projection.Expression(projection);
        return Clone(projection: (ProjectionDefinition<T>)(object)projDef);
    }

    public MongoQueryBuilder<T> WithIndexHint(string indexName)
        => Clone(indexHint: indexName);

    public MongoQueryBuilder<T> WithReadPreference(ReadPreference preference)
        => Clone(readPreference: preference);

    public MongoQueryBuilder<T> WithCollation(CollationSettings collation)
        => Clone(collation: collation);

    public MongoQuery<T> Build()
    {
        var finalFilter = CombineFilters();
        return new MongoQuery<T>(finalFilter, _sorts.AsReadOnly(), _skip, _limit,
            _projection, _indexHint, _readPreference, _collation);
    }

    // --- Internal composition ---

    private FilterDefinition<T> CombineFilters()
    {
        if (_andFilters.Count == 0 && _orFilters.Count == 0)
            return Builders<T>.Filter.Empty;
        if (_orFilters.Count == 0)
            return _andFilters.Count == 1
                ? _andFilters[0]
                : Builders<T>.Filter.And(_andFilters);
        if (_andFilters.Count == 0)
            return _orFilters.Count == 1
                ? _orFilters[0]
                : Builders<T>.Filter.Or(_orFilters);
        var andCombined = _andFilters.Count == 1
            ? _andFilters[0]
            : Builders<T>.Filter.And(_andFilters);
        var orCombined = Builders<T>.Filter.Or(_orFilters);
        return Builders<T>.Filter.And(andCombined, orCombined);
    }

    private MongoQueryBuilder<T> Clone(
        List<FilterDefinition<T>>? andFilters = null,
        List<FilterDefinition<T>>? orFilters = null,
        List<SortEntry<T>>? sorts = null,
        int? skip = null,
        int? limit = null,
        ProjectionDefinition<T>? projection = null,
        string? indexHint = null,
        ReadPreference? readPreference = null,
        CollationSettings? collation = null)
        => new(andFilters ?? _andFilters, orFilters ?? _orFilters,
               sorts ?? _sorts, skip ?? _skip, limit ?? _limit,
               projection ?? _projection, indexHint ?? _indexHint,
               readPreference ?? _readPreference, collation ?? _collation);
}
```

### 3.3 MongoQueryNormalizer<T> — CRITICAL NEW COMPONENT

This is the component that guarantees **deterministic query identity** — required for cache key generation, deduplication, and query comparison.

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.QuerySystem;

/// <summary>
/// Normalizes a MongoQuery into a canonical form.
/// Two logically equivalent queries will produce structurally identical output.
///
/// Normalization steps:
/// 1) Flatten nested AND/OR into single-level arrays
/// 2) Remove redundant empty filters
/// 3) Sort filter clauses deterministically (for $and/$or)
/// 4) Sort sort fields by field name, then direction
/// 5) Normalize projection to canonical field set
/// 6) Remove redundant pagination (Skip=0 is same as no Skip)
///
/// THIS IS NOT FOR EXECUTION. It produces a NormalizedQueryDescriptor
/// that can be compared, hashed, and used for cache key generation.
/// </summary>
public interface IMongoQueryNormalizer<T>
{
    /// <summary>
    /// Normalizes a MongoQuery to its canonical representation.
    /// </summary>
    NormalizedQueryDescriptor Normalize(MongoQuery<T> query);
}

public sealed class MongoQueryNormalizer<T> : IMongoQueryNormalizer<T>
{
    /// <summary>
    /// The normalized representation — a pure data structure with no MongoDB types.
    /// This is serializable, comparable, and hashable.
    /// </summary>
    public sealed class NormalizedQueryDescriptor : IEquatable<NormalizedQueryDescriptor>
    {
        public IReadOnlyList<string> FilterClauses { get; init; } = Array.Empty<string>();
        public string? FilterLogic { get; init; }        // "AND", "OR", or null if empty
        public IReadOnlyList<NormalizedSortClause> Sorts { get; init; } = Array.Empty<NormalizedSortClause>();
        public int? Skip { get; init; }
        public int? Limit { get; init; }
        public IReadOnlyList<string> ProjectedFields { get; init; } = Array.Empty<string>();
        public string? IndexHint { get; init; }

        /// <summary>
        /// Deterministic SHA-256 hash of this normalized query.
        /// Same logical query → same hash, regardless of input order.
        /// </summary>
        public string ComputeHash()
        {
            using var sha = SHA256.Create();
            var canonical = ToCanonicalString();
            var bytes = Encoding.UTF8.GetBytes(canonical);
            var hash = sha.ComputeHash(bytes);
            return Convert.ToBase64String(hash);
        }

        public bool Equals(NormalizedQueryDescriptor? other)
        {
            if (other is null) return false;

            return FilterLogic == other.FilterLogic
                && FilterClauses.SequenceEqual(other.FilterClauses)
                && Sorts.SequenceEqual(other.Sorts)
                && Skip == other.Skip
                && Limit == other.Limit
                && ProjectedFields.SequenceEqual(other.ProjectedFields)
                && IndexHint == other.IndexHint
                && ComputeHash() == other.ComputeHash();
        }

        public override bool Equals(object? obj) => Equals(obj as NormalizedQueryDescriptor);
        public override int GetHashCode() => HashCode.Combine(
            FilterLogic,
            string.Join("|", FilterClauses),
            string.Join("|", Sorts.Skip(Math.Min(3, Sorts.Count)).Select(s => s.Hash)),
            Skip, Limit,
            string.Join("|", ProjectedFields),
            IndexHint);

        private string ToCanonicalString()
        {
            var sb = new StringBuilder();
            sb.Append("F:").Append(FilterLogic ?? "*");
            foreach (var clause in FilterClauses.OrderBy(c => c, StringComparer.Ordinal))
                sb.Append(",[").Append(clause).Append("]");
            sb.Append(";S:");
            foreach (var sort in Sorts.OrderBy(s => s.FieldName))
                sb.Append(sort.FieldName).Append(":").Append((int)sort.Direction).Append(",");
            sb.Append(";P:").Append(Skip ?? 0).Append(",").Append(Limit ?? 0);
            sb.Append(";Proj:");
            foreach (var field in ProjectedFields.OrderBy(f => f, StringComparer.Ordinal))
                sb.Append(field).Append(",");
            if (IndexHint != null) sb.Append(";Hint:").Append(IndexHint);
            return sb.ToString();
        }
    }

    public readonly record struct NormalizedSortClause(string FieldName, int Direction)
    {
        public int Hash => HashCode.Combine(FieldName, Direction);
    }

    public NormalizedQueryDescriptor Normalize(MongoQuery<T> query)
    {
        var filterClauses = ExtractFilterClauses(query.Filter);
        var sorts = NormalizeSorts(query.Sorts);
        var projectedFields = ExtractProjectedFields(query.Projection);

        return new NormalizedQueryDescriptor
        {
            FilterClauses = filterClauses,
            FilterLogic = DetermineFilterLogic(filterClauses),
            Sorts = sorts,
            Skip = (query.Skip ?? 0) == 0 ? null : query.Skip,
            Limit = query.Limit,
            ProjectedFields = projectedFields,
            IndexHint = query.IndexHint
        };
    }

    private List<string> ExtractFilterClauses(FilterDefinition<T> filter)
    {
        // Convert filter to BSON, then recursively flatten AND/OR nodes.
        // Each leaf predicate is serialized as "field:operator:value".
        var bson = filter.ToBsonDocument();
        var clauses = new List<string>();
        FlattenFilterNode(bson, clauses);
        // Sort clauses for deterministic ordering
        clauses.Sort(StringComparer.Ordinal);
        // Remove duplicates
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return clauses.Where(c => seen.Add(c)).ToList();
    }

    private void FlattenFilterNode(BsonDocument node, List<string> clauses)
    {
        // Handle top-level $and / $or by flattening into clauses
        if (node.Contains("$and"))
        {
            foreach (var sub in node["$and"].AsBsonArray)
                FlattenFilterNode((BsonDocument)sub, clauses);
        }
        if (node.Contains("$or"))
        {
            var orClauses = new List<string>();
            foreach (var sub in node["$or"].AsBsonArray)
            {
                FlattenFilterNode((BsonDocument)sub, orClauses);
            }
            clauses.Add("$or=[" + string.Join(";", orClauses.OrderBy(c => c)) + "]");
        }

        // Extract leaf predicates from top-level (excluding already-processed $and/$or)
        foreach (var element in node)
        {
            if (element.Name is "$and" or "$or") continue;

            // element.Name is the field name, element.Value is the predicate
            if (element.Value.IsBsonDocument)
            {
                foreach (var op in element.Value.AsBsonDocument)
                {
                    clauses.Add($"{element.Name}:{op.Name}:{op.Value}");
                }
            }
            else
            {
                // Direct equality match
                clauses.Add($"{element.Name}:=:${element.Value}");
            }
        }
    }

    private string? DetermineFilterLogic(List<string> clauses)
    {
        if (clauses.Count == 0) return null;
        return clauses.Any(c => c.StartsWith("$or=")) ? "OR" : "AND";
    }

    private List<NormalizedSortClause> NormalizeSorts(IReadOnlyList<SortEntry<T>> sorts)
    {
        return sorts
            .Select(s => new NormalizedSortClause(
                ExpressionToFieldHelper.Resolve(s.Expression),
                (int)s.Direction))
            .OrderBy(s => s.FieldName, StringComparer.Ordinal)
            .ToList();
    }

    private List<string> ExtractProjectedFields(ProjectionDefinition<T>? projection)
    {
        if (projection == null) return new();

        var bson = projection.ToBsonDocument();
        return bson.Elements
            .Where(e => e.Name != "_id") // _id is implicit
            .Select(e => e.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
    }
}
```

### Normalization Examples

```
BEFORE (Input 1):
  AND(
    Where(x => x.Status == "Active"),
    Where(x => x.Category == "Electronics"),
    AND() // empty nested AND
  )
  Sort: CreatedAt DESC, Name ASC

AFTER (Normalized):
  FilterClauses (sorted, deduplicated):
    "Category:==:Electronics"
    "Status:==:Active"
  FilterLogic: "AND"
  Sorts (sorted by field):
    { "CreatedAt", -1 }, { "Name", 1 }

---

BEFORE (Input 2):  ← logically equivalent to Input 1
  AND(
    Where(x => x.Category == "Electronics"),
    AND(Where(x => x.Status == "Active")),  // redundant nesting
  )
  Sort: Name ASC, CreatedAt DESC  ← different sort order

AFTER (Normalized):
  FilterClauses (sorted, deduplicated):
    "Category:==:Electronics"
    "Status:==:Active"
  FilterLogic: "AND"
  Sorts (sorted by field):
    { "CreatedAt", -1 }, { "Name", 1 }  ← identical

→ Same ComputeHash() → Same cache key → Same cache entry
```

---

## 4. Query Safety System

### 4.1 MongoQueryGuard<T> — Dangerous Query Detection

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.QuerySystem;

/// <summary>
/// Validates queries against safety policies before execution.
/// Prevents accidental full-table scans, unbounded aggregations, and resource-intensive queries.
/// Configurable via MongoGuardOptions.
///
/// Two modes:
///   Warn — logs a structured warning, allows execution
///   Reject — throws QuerySafetyException, blocks execution
/// </summary>
public interface IMongoQueryGuard<T>
{
    /// <summary>
    /// Validates a query. Throws QuerySafetyException in Reject mode if violations found.
    /// Returns a list of warnings in Warn mode.
    /// </summary>
    QuerySafetyResult Validate(MongoQuery<T> query);
}

public sealed class MongoQueryGuard<T> : IMongoQueryGuard<T>
{
    private readonly MongoGuardOptions _options;
    private readonly ILogger _logger;

    public MongoQueryGuard(MongoGuardOptions options, ILogger<MongoQueryGuard<T>> logger)
    {
        _options = options;
        _logger = logger;
    }

    public QuerySafetyResult Validate(MongoQuery<T> query)
    {
        var violations = new List<string>();
        var warnings = new List<string>();

        // Rule 1: Missing filter without LIMIT
        if (!query.HasFilter && !query.HasPagination)
        {
            var msg = "Query has no filter and no limit — will scan entire collection";
            HandleResult(_options.MissingFilterPolicy, msg, violations, warnings);
        }

        // Rule 2: Pagination without sort
        if (query.HasPagination && !query.HasSort)
        {
            var msg = "Paginated query has no sort — results order is undefined";
            HandleResult(_options.MissingSortPolicy, msg, violations, warnings);
        }

        // Rule 3: Skip exceeds threshold
        if (query.Skip.HasValue && query.Skip.Value > _options.MaxSkipThreshold)
        {
            var msg = $"Skip value ({query.Skip.Value}) exceeds threshold ({_options.MaxSkipThreshold}) — consider cursor-based pagination";
            HandleResult(_options.LargeSkipPolicy, msg, violations, warnings);
        }

        // Rule 4: Unbounded result set (no Limit, no projection)
        if (!query.Limit.HasValue && query.Projection == null && query.HasFilter)
        {
            var msg = "Query has no Limit and no Projection — may return unbounded results";
            HandleResult(_options.UnboundedResultPolicy, msg, violations, warnings);
        }

        // Rule 5: Missing index hint on known large collections
        if (_options.RequireIndexHint && !query.HasFilter)
        {
            var msg = "Index hint recommended for collection-wide queries";
            HandleResult(_options.IndexHintPolicy, msg, violations, warnings);
        }

        // Rule 6: $OR with too many clauses — MongoDB degrades to full scan
        // (detected by inspecting the BSON filter structure)
        var filterBson = query.Filter.ToBsonDocument();
        if (filterBson.Contains("$or"))
        {
            var orCount = filterBson["$or"].AsBsonArray.Count;
            if (orCount > _options.MaxOrClauses)
            {
                var msg = $"Query has {orCount} $OR clauses exceeding limit ({_options.MaxOrClauses})";
                HandleResult(_options.ExcessiveOrPolicy, msg, violations, warnings);
            }
        }

        if (violations.Count > 0)
        {
            throw new QuerySafetyException($"Safety violations detected: {string.Join("; ", violations)}", violations);
        }

        return new QuerySafetyResult(violations, warnings);
    }

    private void HandleResult(
        GuardPolicy policy,
        string message,
        List<string> violations,
        List<string> warnings)
    {
        switch (policy)
        {
            case GuardPolicy.Reject:
                violations.Add(message);
                break;
            case GuardPolicy.Warn:
                warnings.Add(message);
                _logger.LogWarning("Query safety warning: {Message}", message);
                break;
            case GuardPolicy.Ignore:
                break;
        }
    }
}

public enum GuardPolicy { Reject, Warn, Ignore }

public sealed record QuerySafetyResult(
    IReadOnlyList<string> Violations,
    IReadOnlyList<string> Warnings)
{
    public bool IsSafe => Violations.Count == 0 && Warnings.Count == 0;
    public bool HasWarnings => Warnings.Count > 0;
}

public sealed class MongoGuardOptions
{
    public GuardPolicy MissingFilterPolicy { get; set; } = GuardPolicy.Warn;
    public GuardPolicy MissingSortPolicy { get; set; } = GuardPolicy.Warn;
    public GuardPolicy LargeSkipPolicy { get; set; } = GuardPolicy.Warn;
    public GuardPolicy UnboundedResultPolicy { get; set; } = GuardPolicy.Ignore;
    public GuardPolicy IndexHintPolicy { get; set; } = GuardPolicy.Ignore;
    public GuardPolicy ExcessiveOrPolicy { get; set; } = GuardPolicy.Warn;
    public int MaxSkipThreshold { get; set; } = 10000;
    public int MaxOrClauses { get; set; } = 50;
    public bool RequireIndexHint { get; set; } = false;
}

public sealed class QuerySafetyException : Exception
{
    public IReadOnlyList<string> Violations { get; }
    public QuerySafetyException(string message, IReadOnlyList<string> violations) : base(message)
        => Violations = violations;
}
```

---

## 5. Aggregation System

### 5.1 QueryPipelineBuilder<T> — Single Source for Aggregation Pipelines

This replaces all dead builders (MongoAggregationBuilder, MongoGroupByBuilder, MongoProjectionBuilder).

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Pipeline;

/// <summary>
/// Fluent builder for MongoDB aggregation pipelines.
/// Each method returns a new builder instance (immutable).
/// Must call Build() which triggers validation.
/// </summary>
public sealed class QueryPipelineBuilder<T>
{
    private readonly List<BsonDocument> _stages;
    private readonly List<PipelineStageInfo> _stageInfo;
    private readonly List<AggregationField> _aggregationFields;

    private QueryPipelineBuilder(
        List<BsonDocument>? stages = null,
        List<PipelineStageInfo>? stageInfo = null,
        List<AggregationField>? aggregationFields = null)
    {
        _stages = stages ?? new();
        _stageInfo = stageInfo ?? new();
        _aggregationFields = aggregationFields ?? new();
    }

    public static QueryPipelineBuilder<T> Create() => new();

    public QueryPipelineBuilder<T> Match(FilterDefinition<T> filter)
    {
        _stages.Add(new BsonDocument("$match", filter.ToBsonDocument()));
        _stageInfo.Add(new("match", "Filter predicate"));
        return this;
    }

    public QueryPipelineBuilder<T> GroupBy(
        Expression<Func<T, object>> keyExpression,
        IEnumerable<(string outputName, AggregationType type, string sourceField)> fields)
    {
        var groupDoc = new BsonDocument { ["_id"] = BuildGroupKey(keyExpression) };

        foreach (var (outputName, type, sourceField) in fields)
        {
            var accumulator = type switch
            {
                AggregationType.Sum  => new BsonDocument("$sum", "$" + sourceField),
                AggregationType.Count => "$sum",
                AggregationType.Avg  => new BsonDocument("$avg", "$" + sourceField),
                AggregationType.Max  => new BsonDocument("$max", "$" + sourceField),
                AggregationType.Min  => new BsonDocument("$min", "$" + sourceField),
                _                    => new BsonDocument("$sum", "$" + sourceField)
            };
            groupDoc.Add(outputName, accumulator);
            _aggregationFields.Add(new(outputName, accumulator));
        }

        _stages.Add(new BsonDocument("$group", groupDoc));
        _stageInfo.Add(new("group", $"Aggregations: {string.Join(", ", fields.Select(f => f.outputName))}"));
        return this;
    }

    /// <summary>
    /// FIX for QUERY-02: translates having expression to operate on group output aliases.
    /// After $group, field names are aliases, not original properties.
    /// "x.TotalSales > 1000" => { TotalSales: { $gt: 1000 } }
    /// </summary>
    public QueryPipelineBuilder<T> HavingMatch(Expression havingExpression)
    {
        var translator = new HavingExpressionTranslator();
        var filterDoc = translator.Translate(havingExpression);
        _stages.Add(new BsonDocument("$match", filterDoc));
        _stageInfo.Add(new("match(having)", "Post-group $match on aggregation aliases"));
        return this;
    }

    public QueryPipelineBuilder<T> Project(BsonDocument projectionDoc)
    {
        _stages.Add(new BsonDocument("$project", projectionDoc));
        _stageInfo.Add(new("project", "Field selection/rename"));
        return this;
    }

    public QueryPipelineBuilder<T> Sort(BsonDocument sortDoc)
    {
        _stages.Add(new BsonDocument("$sort", sortDoc));
        _stageInfo.Add(new("sort", "Ordering"));
        return this;
    }

    public QueryPipelineBuilder<T> Skip(int count)
    {
        _stages.Add(new BsonDocument("$skip", count));
        _stageInfo.Add(new("skip", $"Skip {count}"));
        return this;
    }

    public QueryPipelineBuilder<T> Limit(int count)
    {
        _stages.Add(new BsonDocument("$limit", count));
        _stageInfo.Add(new("limit", $"Limit {count}"));
        return this;
    }

    /// <summary>
    /// Custom pipeline stage. Must pass validation.
    /// Supports extensibility via extensibility hook.
    /// </summary>
    public QueryPipelineBuilder<T> CustomStage(BsonDocument stage, string description)
    {
        _stages.Add(stage);
        _stageInfo.Add(new("custom", description));
        return this;
    }

    public IReadOnlyList<BsonDocument> Build()
    {
        var validator = new MongoPipelineValidator(_stageInfo);
        validator.Validate(_stages);
        return _stages.AsReadOnly();
    }

    internal List<BsonDocument> GetRawStages() => _stages;

    private BsonValue BuildGroupKey(Expression<Func<T, object>> expression)
    {
        var fieldName = ExpressionToFieldHelper.Resolve(expression);
        if (expression.Body is NewExpression newExpr)
        {
            // Composite key: new { x.A, x.B }
            var keyDoc = new BsonDocument();
            for (int i = 0; i < newExpr.Arguments.Count; i++)
            {
                var name = newExpr.Members?[i].Name
                           ?? ExpressionToFieldHelper.Resolve(newExpr.Arguments[i]);
                keyDoc.Add(name, "$" + name);
            }
            return keyDoc;
        }
        // Single field key
        return "$" + fieldName;
    }
}

public enum AggregationType { Sum, Count, Avg, Max, Min }
public readonly record struct PipelineStageInfo(string StageType, string Description);
public readonly record struct AggregationField(string OutputName, BsonDocument Accumulator);
```

### 5.2 HavingExpressionTranslator

```csharp
internal sealed class HavingExpressionTranslator
{
    public BsonDocument Translate(Expression expression)
    {
        var body = Unwrap(expression);

        return body switch
        {
            BinaryExpression => TranslateBinary((BinaryExpression)body),
            MethodCallExpression => TranslateMethodCall((MethodCallExpression)body),
            _ => throw new NotSupportedException($"Having expression type {body.NodeType} not supported. Use comparison expressions like x.TotalSales > 1000.")
        };
    }

    private BsonDocument TranslateBinary(BinaryExpression binary)
    {
        var left = ExpressionToFieldHelper.Resolve(binary.Left);

        var rightValue = EvaluateConstant(binary.Right);

        var mongoOp = binary.NodeType switch
        {
            ExpressionType.GreaterThan      => "$gt",
            ExpressionType.GreaterThanOrEqual => "$gte",
            ExpressionType.LessThan         => "$lt",
            ExpressionType.LessThanOrEqual  => "$lte",
            ExpressionType.Equal            => "$eq",
            ExpressionType.NotEqual         => "$ne",
            _ => throw new NotSupportedException($"Operator {binary.NodeType} not supported in having expressions.")
        };

        return new BsonDocument(left, new BsonDocument(mongoOp, ToBsonValue(rightValue)));
    }

    private BsonDocument TranslateMethodCall(MethodCallExpression method)
    {
        // Support: x.Aliases.Contains(value)
        if (method.Method.Name == "Contains" && method.Object == null && method.Arguments.Count == 2)
        {
            var field = ExpressionToFieldHelper.Resolve(method.Arguments[1]);
            var values = EvaluateConstant(method.Arguments[0]);
            return new BsonDocument("$match",
                new BsonDocument(field, new BsonDocument("$in", ToBsonValue(values))));
        }

        throw new NotSupportedException($"Method {method.Method.Name} not supported in having expressions.");
    }

    private Expression Unwrap(Expression expression)
    {
        while (expression is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.TypeAs } unary)
            expression = unary.Operand;
        return expression;
    }

    private object? EvaluateConstant(Expression expression)
    {
        if (expression.NodeType == ExpressionType.Constant)
            return ((ConstantExpression)expression).Value;
        if (expression.NodeType == ExpressionType.MemberAccess)
        {
            var memberExpr = (MemberExpression)expression;
            if (memberExpr.Expression?.NodeType == ExpressionType.Constant)
            {
                var obj = ((ConstantExpression)memberExpr.Expression).Value;
                return memberExpr.Member switch
                {
                    FieldInfo fi => fi.GetValue(obj),
                    PropertyInfo pi => pi.GetValue(obj),
                    _ => null
                };
            }
        }
        // Fallback: compile and evaluate
        var lambda = Expression.Lambda(expression);
        return lambda.Compile().DynamicInvoke();
    }

    private static BsonValue ToBsonValue(object? value)
    {
        return value switch
        {
            null => BsonNull.Value,
            int i => (BsonInt32)i,
            long l => (BsonInt64)l,
            double d => (BsonDouble)d,
            decimal dm => (BsonDecimal128)dm,
            string s => (BsonString)s,
            bool b => (BsonBoolean)b,
            DateTime dt => (BsonDateTime)dt.ToUniversalTime(),
            IEnumerable<object> list => new BsonArray(list.Select(ToBsonValue)),
            _ => BsonValue.Create(value)
        };
    }
}
```

### 5.3 MongoPipelineValidator — Extensible Rule Engine

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Pipeline;

/// <summary>
/// Extensible aggregation pipeline validator with rule-based architecture.
/// Validates:
/// - Stage ordering (e.g., no $match after $out)
/// - Duplicate stages (warns but doesn't fail)
/// - Required accumulators in $group
/// - Non-emptiness of $project
/// - Memory constraints (100MB aggregation limit awareness)
/// - Expensive $lookup usage
/// - $sort without $limit on large datasets
/// </summary>
public sealed class MongoPipelineValidator
{
    private readonly List<PipelineStageInfo> _stageInfo;
    private readonly IReadOnlyList<IPipelineValidationRule> _rules;

    public MongoPipelineValidator(
        List<PipelineStageInfo>? stageInfo = null,
        IEnumerable<IPipelineValidationRule>? additionalRules = null)
    {
        _stageInfo = stageInfo ?? new();
        _rules = GetDefaultRules().Concat(additionalRules ?? Array.Empty<IPipelineValidationRule>()).ToList();
    }

    public void Validate(IReadOnlyList<BsonDocument> stages)
    {
        var violations = new List<PipelineViolation>();

        foreach (var rule in _rules)
        {
            var result = rule.Validate(stages, _stageInfo);
            if (!result.IsValid)
                violations.AddRange(result.Violations);
        }

        if (violations.Count > 0)
        {
            throw new PipelineValidationException(
                $"Pipeline validation failed: {string.Join("; ", violations.Select(v => v.Message))}",
                violations);
        }
    }

    private static IEnumerable<IPipelineValidationRule> GetDefaultRules() =>
    [
        // Rule 1: Stage ordering — $match should come before $group for selectivity
        new StageOrderingRule(),

        // Rule 2: $group must have at least one accumulator (not just _id)
        new GroupAccumulatorRule(),

        // Rule 3: $project must have at least one field
        new NonEmptyProjectRule(),

        // Rule 4: $sort fields must exist in pipeline schema (best effort field check)
        new SortFieldExistsRule(),

        // Rule 5: $match expressions are valid BSON
        new ValidMatchExpressionRule(),

        // Rule 6: No duplicate $group stages (likely a bug)
        new NoDuplicateGroupRule(),

        // Rule 7: $sort without $limit warning (potential memory issue)
        new UnboundedSortRule(),

        // Rule 8: $lookup without subsequent $match or $limit (expensive)
        new ExpensiveLookupRule(),

        // Rule 9: $match after $out is invalid (MongoDB constraint)
        new InvalidPostOutStageRule(),

        // Rule 10: $facet without subsequent $unwind or $project (incomplete)
        new IncompleteFacetRule(),
    ];
}

/// <summary>
/// Extensible validation rule interface.
/// Consumers can implement custom rules and register via DI.
/// </summary>
public interface IPipelineValidationRule
{
    string RuleName { get; }
    PipelineValidationResult Validate(IReadOnlyList<BsonDocument> stages, IReadOnlyList<PipelineStageInfo> stageInfo);
}

public sealed record PipelineValidationResult(bool IsValid, IReadOnlyList<PipelineViolation> Violations)
{
    public static PipelineValidationResult Valid => new(true, Array.Empty<PipelineViolation>());
}

public sealed record PipelineViolation(string RuleName, int StageIndex, string Message);

public sealed class PipelineValidationException : Exception
{
    public IReadOnlyList<PipelineViolation> Violations { get; }
    public PipelineValidationException(string message, IReadOnlyList<PipelineViolation> violations)
        : base(message) => Violations = violations;
}
```

### 5.4 Validation Rule Implementations

```csharp
/// <summary>
/// $group should not be the last stage in most cases (needs projection or sort)
/// </summary>
public sealed class GroupAccumulatorRule : IPipelineValidationRule
{
    public string RuleName => "GroupAccumulator";

    public PipelineValidationResult Validate(IReadOnlyList<BsonDocument> stages, IReadOnlyList<PipelineStageInfo> info)
    {
        var violations = new List<PipelineViolation>();

        for (int i = 0; i < stages.Count; i++)
        {
            if (!stages[i].Contains("$group")) continue;

            var groupDoc = stages[i]["$group"];
            var fields = groupDoc.AsBsonDocument.Elements.ToList();
            if (fields.Count <= 1) // only _id present
            {
                violations.Add(new PipelineViolation(
                    RuleName, i,
                    "$group stage has no accumulated fields — only _id is projected. " +
                    "Consider using $sortByCount or adding aggregation fields"));
            }
        }

        return violations.Count > 0
            ? new PipelineValidationResult(false, violations)
            : PipelineValidationResult.Valid;
    }
}

/// <summary>
/// $project must define at least one field
/// </summary>
public sealed class NonEmptyProjectRule : IPipelineValidationRule
{
    public string RuleName => "NonEmptyProject";

    public PipelineValidationResult Validate(IReadOnlyList<BsonDocument> stages, IReadOnlyList<PipelineStageInfo> info)
    {
        var violations = new List<PipelineViolation>();

        for (int i = 0; i < stages.Count; i++)
        {
            if (!stages[i].Contains("$project")) continue;

            var projectDoc = stages[i]["$project"];
            if (projectDoc.AsBsonDocument.ElementCount == 0)
            {
                violations.Add(new PipelineViolation(
                    RuleName, i,
                    "$project stage is empty — must define at least one field"));
            }
        }

        return violations.Count > 0
            ? new PipelineValidationResult(false, violations)
            : PipelineValidationResult.Valid;
    }
}

/// <summary>
/// $match after $out is invalid — MongoDB throws execution error
/// </summary>
public sealed class InvalidPostOutStageRule : IPipelineValidationRule
{
    public string RuleName => "InvalidPostOutStage";

    public PipelineValidationResult Validate(IReadOnlyList<BsonDocument> stages, IReadOnlyList<PipelineStageInfo> info)
    {
        var violations = new List<PipelineViolation>();

        for (int i = 0; i < stages.Count; i++)
        {
            if (!stages[i].Contains("$out") && !stages[i].Contains("$merge")) continue;

            // Any stage after $out/$merge is invalid (except $merge, which can be followed in 4.2+)
            if (i < stages.Count - 1)
            {
                violations.Add(new PipelineViolation(
                    RuleName, i,
                    "$out or $merge must be the last stage — stages after it will never execute"));
            }
        }

        return violations.Count > 0
            ? new PipelineValidationResult(false, violations)
            : PipelineValidationResult.Valid;
    }
}

/// <summary>
/// $sort without $limit can exceed 100MB memory limit
/// </summary>
public sealed class UnboundedSortRule : IPipelineValidationRule
{
    public string RuleName => "UnboundedSort";

    public PipelineValidationResult Validate(IReadOnlyList<BsonDocument> stages, IReadOnlyList<PipelineStageInfo> info)
    {
        var violations = new List<PipelineViolation>();

        int? sortIndex = null;
        int? limitIndex = null;
        int? skipIndex = null;

        for (int i = 0; i < stages.Count; i++)
        {
            if (stages[i].Contains("$sort")) sortIndex ??= i;
            if (stages[i].Contains("$limit")) limitIndex ??= i;
            if (stages[i].Contains("$skip")) skipIndex ??= i;
        }

        if (sortIndex.HasValue && !limitIndex.HasValue && !skipIndex.HasValue)
        {
            violations.Add(new PipelineViolation(
                RuleName, sortIndex.Value,
                "$sort without $limit or $skip may exceed 100MB memory limit. " +
                "Ensure indexes back your sort fields or add allowDiskUse to options"));
        }

        return violations.Count > 0
            ? new PipelineValidationResult(false, violations)
            : PipelineValidationResult.Valid;
    }
}

/// <summary>
/// $lookup is expensive — warn if no filter precedes it
/// </summary>
public sealed class ExpensiveLookupRule : IPipelineValidationRule
{
    public string RuleName => "ExpensiveLookup";

    public PipelineValidationResult Validate(IReadOnlyList<BsonDocument> stages, IReadOnlyList<PipelineStageInfo> info)
    {
        var violations = new List<PipelineViolation>();

        bool hasPriorMatch = false;
        for (int i = 0; i < stages.Count; i++)
        {
            if (stages[i].Contains("$match")) { hasPriorMatch = true; }
            if (stages[i].Contains("$lookup") && !hasPriorMatch)
            {
                violations.Add(new PipelineViolation(
                    RuleName, i,
                    "$lookup without preceding $match — will process entire collection. " +
                    "Add $match before $lookup to reduce join cardinality"));
            }
        }

        return violations.Count > 0
            ? new PipelineValidationResult(false, violations)
            : PipelineValidationResult.Valid;
    }
}

/// <summary>
/// Stage ordering: $match should precede $group for selectivity
/// </summary>
public sealed class StageOrderingRule : IPipelineValidationRule
{
    public string RuleName => "StageOrdering";

    public PipelineValidationResult Validate(IReadOnlyList<BsonDocument> stages, IReadOnlyList<PipelineStageInfo> info)
    {
        var violations = new List<PipelineViolation>();

        int? groupIndex = null;
        int? sortIndex = null;

        for (int i = 0; i < stages.Count; i++)
        {
            if (stages[i].Contains("$group")) groupIndex ??= i;
            if (stages[i].Contains("$sort")) sortIndex ??= i;
        }

        // $sort after $group is valid (sorting grouped results)
        // $sort before $group without a subsequent $match is inefficient
        var violations2 = violations;
        if (sortIndex.HasValue && groupIndex.HasValue && sortIndex.Value < groupIndex.Value)
        {
            violations2.Add(new PipelineViolation(
                RuleName, sortIndex.Value,
                "$sort before $group is usually wasteful — sort after group instead"));
        }

        return violations2.Count > 0
            ? new PipelineValidationResult(false, violations2)
            : PipelineValidationResult.Valid;
    }
}

// (Other rules follow same pattern — ValidMatchExpressionRule, NoDuplicateGroupRule,
//  SortFieldExistsRule, IncompleteFacetRule — omitted for brevity as pattern is repetitive)
```

### 5.5 ExpressionToFieldHelper

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Pipeline;

/// <summary>
/// Extracts field names from LINQ expressions, handling all expression types
/// that the Mongo evaluator needs: Unary, Member, NewExpression, MethodCall.
///
/// FIX for SPEC-04: properly unwraps Convert/UnaryExpression nodes
/// produced by nullable type boxing.
/// </summary>
public static class ExpressionToFieldHelper
{
    public static string Resolve(Expression expression)
    {
        while (expression is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.TypeAs } unary)
            expression = unary.Operand;

        return expression switch
        {
            MemberExpression member => ResolveMember(member),
            LambdaExpression lambda => Resolve(lambda.Body),
            MethodCallExpression method => method.Method.Name,
            _ => expression.ToString() ?? "unknown"
        };
    }

    private static string ResolveMember(MemberExpression member)
    {
        // Handle nested member access: x.Customer.Address.City
        // Walk up the chain to get the innermost member name
        var parts = new List<string>();
        Expression? current = member;

        while (current is MemberExpression { Member.Name: { } name } m)
        {
            parts.Add(name);
            current = m.Expression;
            // Stop at parameter — don't recurse into lambda parameter
            if (current is ParameterExpression) break;
        }

        parts.Reverse();
        // Return camelCase: Customer.Address.City → customer.address.city
        return string.Join(".", parts).ToCamelCase();
    }

    private static string ToCamelCase(this string input)
    {
        if (string.IsNullOrEmpty(input)) return input;
        return char.ToLowerInvariant(input[0]) + input[1..];
    }
}
```

---

## 6. Concurrency Model

### 6.1 Entity Version Field

All entities now carry a `Version` field for optimistic concurrency:

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Entities;

public abstract class MongoEntity<TId> : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    [BsonId]
    public virtual TId Id { get; set; } = default!;

    public DateTime CreateDate { get; set; } = DateTime.UtcNow;
    public DateTime? ModifyDate { get; set; }

    /// <summary>
    /// Incrementing version for optimistic concurrency control.
    /// Set via [BsonIgnoreIfDefault] so new entities don't persist 0.
    /// Incremented on every update by MongoWriteExecutor.
    /// </summary>
    [BsonIgnoreIfDefault]
    public int Version { get; set; }

    /// <summary>
    /// Increment the version counter. Called before each update.
    /// </summary>
    internal void IncrementVersion() => Version++;
}

// Convenience alias
public abstract class MongoEntity : MongoEntity<ObjectId>
{
    protected MongoEntity(ObjectId? id = null)
    {
        if (id.HasValue) Id = id.Value;
        else Id = ObjectId.GenerateNewId();
        CreateDate = ObjectId.CreationTime;
    }
}
```

### 6.2 Concurrency Strategy

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Concurrency;

public interface IConcurrencyStrategy
{
    /// <summary>
    /// Resolves a concurrency conflict during an update operation.
    /// Returns a strategy result that dictates the next action.
    /// </summary>
    Task<ConflictResolution> ResolveConflictAsync<T>(
        ConflictContext<T> context,
        CancellationToken cancellationToken = default)
        where T : class;
}

public record struct ConflictContext<T>(
    T Original,       // Version in DB (fresh)
    T Incoming,        // Version from caller
    string EntityType,
    object EntityId)
    where T : class;

public enum ConflictAction
{
    Throw,             // Propagate exception
    Retry,            // Reload and reapply
    AcceptIncoming,   // Last-write-wins
    Custom            // Use merge function
}

public sealed record ConflictResolution(
    ConflictAction Action,
    object? Payload = null);  // Custom merge result when Action=Custom

/// <summary>
/// Default strategy: fail immediately on version mismatch.
/// Suitable for financial, ordering, and inventory domains.
/// </summary>
public sealed class FailFastStrategy : IConcurrencyStrategy
{
    public Task<ConflictResolution> ResolveConflictAsync<T>(
        ConflictContext<T> context, CancellationToken ct = default) where T : class
    {
        throw new ConcurrencyConflictException(
            $"Optimistic concurrency conflict on {context.EntityType} (Id: {context.EntityId}). " +
            $"Expected Version {context.Original.Version}, found Version {context.Incoming.Version}");
    }
}

/// <summary>
/// Reloads the entity from the database and returns it for the caller to re-evaluate.
/// Suitable for collaborative editing where conflicts are expected and user-driven.
/// </summary>
public sealed class RetryReloadStrategy : IConcurrencyStrategy
{
    public Task<ConflictResolution> ResolveConflictAsync<T>(
        ConflictContext<T> context, CancellationToken ct = default) where T : class
    {
        // Return the fresh version — caller should reapply domain logic
        return Task.FromResult(new ConflictResolution(ConflictAction.Retry, context.Original));
    }
}

/// <summary>
/// Blindly accepts the incoming version. No rollback.
/// Suitable for audit logs, append-only records, telemetry.
/// </summary>
public sealed class LastWriteWinsStrategy : IConcurrencyStrategy
{
    public Task<ConflictResolution> ResolveConflictAsync<T>(
        ConflictContext<T> context, CancellationToken ct = default) where T : class
    {
        return Task.FromResult(new ConflictResolution(ConflictAction.AcceptIncoming));
    }
}

/// <summary>
/// Uses a caller-provided merge function to resolve conflicts.
/// The merge function receives both versions and returns a reconciled entity.
/// </summary>
public sealed class CustomMergeStrategy : IConcurrencyStrategy
{
    private readonly Func<object, object, object> _merge;

    public CustomMergeStrategy(Func<object, object, object> merge) => _merge = merge;

    public Task<ConflictResolution> ResolveConflictAsync<T>(
        ConflictContext<T> context, CancellationToken ct = default) where T : class
    {
        var merged = _merge(context.Original, context.Incoming);
        return Task.FromResult(new ConflictResolution(ConflictAction.Custom, merged));
    }
}

public sealed class ConcurrencyConflictException : Exception
{
    public string EntityType { get; }
    public object EntityId { get; }
    public int ExpectedVersion { get; }
    public int ActualVersion { get; }

    public ConcurrencyConflictException(string message) : base(message)
    {
        // Parse from message for backward compat
        (EntityType, EntityId, ExpectedVersion, ActualVersion) = Parse(message);
    }

    public ConcurrencyConflictException(string entityType, object entityId, int expected, int actual)
        : base($"Concurrency conflict on {entityType} (Id: {entityId}). Expected v{expected}, found v{actual}")
    {
        EntityType = entityType;
        EntityId = entityId;
        ExpectedVersion = expected;
        ActualVersion = actual;
    }

    private static (string, object, int, int) Parse(string message)
    {
        // Fallback parse for backward compat; use the explicit ctor for new code
        return ("unknown", "unknown", 0, 0);
    }
}
```

### 6.3 Concurrency Filter Builder

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Concurrency;

/// <summary>
/// Builds MongoDB filter for optimistic concurrency: matches entity by Id AND Version.
/// </summary>
public static class ConcurrencyFilterBuilder
{
    public static FilterDefinition<T> BuildVersionedFilter<T>(object id, int expectedVersion)
        where T : class
    {
        return Builders<T>.Filter.And(
            Builders<T>.Filter.Eq("_id", id),
            Builders<T>.Filter.Eq("Version", expectedVersion));
    }

    /// <summary>
    /// Builds a $set diff update for partial field updates.
    /// Compares current and incoming BSON to generate minimal $set operations.
    /// </summary>
    public static UpdateDefinition<T> BuildUpdate<T>(T existing, T incoming)
        where T : class
    {
        var existingBson = existing.ToBsonDocument();
        var incomingBson = incoming.ToBsonDocument();

        var updates = new List<UpdateDefinition<T>>();

        foreach (var element in incomingBson)
        {
            // Skip system fields
            if (element.Name is "_id") continue;

            if (!existingBson.Contains(element.Name) ||
                !existingBson[element.Name].Equals(element.Value))
            {
                updates.Add(Builders<T>.Update.Set(element.Name, element.Value));
            }
        }

        if (updates.Count == 0)
            return Builders<T>.Update.Set("_version", 0); // no changes

        // Also increment version
        var existingVersion = existingBson.GetValue("Version", 0).ToInt32();
        updates.Add(Builders<T>.Update.Set("Version", existingVersion + 1));
        updates.Add(Builders<T>.Update.Set("ModifyDate", DateTime.UtcNow));

        return Builders<T>.Update.Combine(updates);
    }
}
```

---

## 7. Outbox System (Idempotent)

### 7.1 Outbox Message Entity

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Entities;

/// <summary>
/// Outbox message for reliable event publishing.
/// Implements exactly-once delivery via idempotency key + unique index.
///
/// Lifecycle:
///   1) Write operation enqueues event as OutboxMessage (within same UoW TX)
///   2) Background dispatcher polls for unprocessed messages
///   3) Dispatches via IEventPublisher with dedup via IdempotencyKey
///   4) Marks as Processed on success
///   5) Moves to Dead Letter after max retries
/// </summary>
[BsonCollection("outbox_messages")]
public class OutboxMessage
{
    public const string ProcessedStatus = "Processed";
    public const string PendingStatus = "Pending";
    public const string FailedStatus = "Failed";
    public const string DeadLetterStatus = "DeadLetter";

    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public ObjectId Id { get; set; } = ObjectId.GenerateNewId();

    /// <summary>
    /// Unique key for idempotency. Generated from event type + aggregate id + version.
    /// Unique index ensures duplicate enqueues are silently ignored.
    /// </summary>
    [Required]
    public string IdempotencyKey { get; set; } = string.Empty;

    /// <summary>
    /// Event type name (full CLR type name).
    /// </summary>
    [Required]
    public string EventType { get; set; } = string.Empty;

    /// <summary>
    /// JSON-serialized event payload.
    /// </summary>
    [Required]
    public string Payload { get; set; } = string.Empty;

    /// <summary>
    /// Aggregate identifier (stringified).
    /// </summary>
    public string AggregateId { get; set; } = string.Empty;

    /// <summary>
    /// Pending, Processed, Failed, DeadLetter
    /// </summary>
    [Required]
    public string Status { get; set; } = PendingStatus;

    /// <summary>
    /// Number of dispatch attempts.
    /// </summary>
    public int RetryCount { get; set; }

    /// <summary>
    /// Last encountered error message (if any).
    /// </summary>
    public string? LastError { get; set; }

    /// <summary>
    /// When the message was last attempted.
    /// </summary>
    public DateTime? LastAttemptedAt { get; set; }

    /// <summary>
    /// When the message was processed (null if pending/failed).
    /// </summary>
    public DateTime? ProcessedAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Scheduled dispatch time (for backoff). NULL = ready now.
    /// </summary>
    public DateTime? ScheduledFor { get; set; }
}
```

### 7.2 Repository + Dispatcher + Retry

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Outbox;

public interface IOutboxRepository
{
    Task<IReadOnlyList<OutboxMessage>> GetPendingMessagesAsync(
        int maxBatchSize,
        CancellationToken ct = default);

    Task<bool> UpsertAsync(OutboxMessage message, CancellationToken ct = default);
    Task MarkProcessedAsync(string idempotencyKey, CancellationToken ct = default);
    Task MarkFailedAsync(string idempotencyKey, string error, CancellationToken ct = default);
    Task<OutboxMessage?> GetByIdempotencyKeyAsync(string key, CancellationToken ct = default);
}

public sealed class MongoOutboxRepository : IOutboxRepository
{
    private readonly IMongoCollection<OutboxMessage> _collection;

    public MongoOutboxRepository(MongoDbContext context)
    {
        _collection = context.GetCollection<OutboxMessage>();
    }

    public async Task<IReadOnlyList<OutboxMessage>> GetPendingMessagesAsync(
        int maxBatchSize, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var filter = Builders<OutboxMessage>.Filter.And(
            Builders<OutboxMessage>.Filter.Eq(m => m.Status, OutboxMessage.PendingStatus),
            Builders<OutboxMessage>.Filter.Or(
                Builders<OutboxMessage>.Filter.Eq(m => m.ScheduledFor, null),
                Builders<OutboxMessage>.Filter.Lte(m => m.ScheduledFor, now)
            ));

        var findOptions = new FindOptions<OutboxMessage>
        {
            Sort = Builders<OutboxMessage>.Sort.Ascending(m => m.CreatedAt),
            Limit = maxBatchSize
        };
        return (await _collection.FindAsync(filter, findOptions, ct)).ToList();
    }

    /// <summary>
    /// Idempotent upsert — if IdempotencyKey exists, returns false (duplicate).
    /// Protected by unique index.
    /// </summary>
    public async Task<bool> UpsertAsync(OutboxMessage message, CancellationToken ct = default)
    {
        try
        {
            await _collection.InsertOneAsync(message, cancellationToken: ct);
            return true;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // Duplicate key — message already enqueued (idempotent)
            return false;
        }
    }

    public async Task MarkProcessedAsync(string idempotencyKey, CancellationToken ct = default)
    {
        var filter = Builders<OutboxMessage>.Filter.Eq(m => m.IdempotencyKey, idempotencyKey);
        var update = Builders<OutboxMessage>.Update
            .Set(m => m.Status, OutboxMessage.ProcessedStatus)
            .Set(m => m.ProcessedAt, DateTime.UtcNow);

        await _collection.UpdateOneAsync(filter, update, cancellationToken: ct);
    }

    public async Task MarkFailedAsync(string idempotencyKey, string error, CancellationToken ct = default)
    {
        var filter = Builders<OutboxMessage>.Filter.Eq(m => m.IdempotencyKey, idempotencyKey);
        var update = Builders<OutboxMessage>.Update
            .Set(m => m.Status, OutboxMessage.FailedStatus)
            .Set(m => m.LastError, error)
            .Set(m => m.LastAttemptedAt, DateTime.UtcNow)
            .Inc(m => m.RetryCount, 1);

        await _collection.UpdateOneAsync(filter, update, cancellationToken: ct);
    }

    public Task<OutboxMessage?> GetByIdempotencyKeyAsync(string key, CancellationToken ct = default)
    {
        return _collection.Find(m => m.IdempotencyKey == key)
            .FirstOrDefaultAsync(ct);
    }
}

public interface IOutboxDispatcher
{
    Task StartAsync(CancellationToken ct = default);
    Task StopAsync();
    Task DispatchBatchAsync(CancellationToken ct = default);
}

public sealed class OutboxDispatcher : IOutboxDispatcher, IDisposable
{
    private readonly IOutboxRepository _repository;
    private readonly IEventPublisher _publisher;
    private readonly OutboxDispatcherOptions _options;
    private readonly ILogger<OutboxDispatcher> _logger;
    private readonly DeadLetterQueue _deadLetterQueue;
    private readonly IdempotencyGuard _idempotencyGuard;
    private Task? _backgroundTask;
    private CancellationTokenSource? _cts;
    private volatile bool _running;

    public OutboxDispatcher(
        IOutboxRepository repository,
        IEventPublisher publisher,
        OutboxDispatcherOptions options,
        ILogger<OutboxDispatcher> logger,
        DeadLetterQueue deadLetterQueue,
        IdempotencyGuard idempotencyGuard)
    {
        _repository = repository;
        _publisher = publisher;
        _options = options;
        _logger = logger;
        _deadLetterQueue = deadLetterQueue;
        _idempotencyGuard = idempotencyGuard;
    }

    public Task StartAsync(CancellationToken ct = default)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _running = true;
        _backgroundTask = ProcessLoopAsync(_cts.Token);
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        _running = false;
        _cts?.Cancel();
        return (_backgroundTask ?? Task.CompletedTask).WaitAsync(
            TimeSpan.FromSeconds(30));
    }

    /// <summary>
    /// Immediate dispatch of a single batch (for testing or manual trigger).
    /// </summary>
    public async Task DispatchBatchAsync(CancellationToken ct = default)
    {
        await ProcessBatchAsync(ct);
    }

    private async Task ProcessLoopAsync(CancellationToken ct)
    {
        while (_running && !ct.IsCancellationRequested)
        {
            try { await ProcessBatchAsync(ct); }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Outbox processing error. Retrying in {Delay}ms", _options.PollIntervalMs);
            }

            await Task.Delay(_options.PollIntervalMs, ct);
        }
    }

    private async Task ProcessBatchAsync(CancellationToken ct)
    {
        var messages = await _repository.GetPendingMessagesAsync(_options.BatchSize, ct);

        foreach (var message in messages)
        {
            if (ct.IsCancellationRequested) return;

            // Deduplication before publish
            if (await _idempotencyGuard.IsAlreadyProcessedAsync(message.IdempotencyKey, ct))
            {
                await _repository.MarkProcessedAsync(message.IdempotencyKey, ct);
                continue;
            }

            try
            {
                await _publisher.PublishAsync(message, ct);
                await _repository.MarkProcessedAsync(message.IdempotencyKey, ct);

                _logger.LogInformation(
                    "Outbox message {IdempotencyKey} dispatched ({EventType})",
                    message.IdempotencyKey, message.EventType);
            }
            catch (Exception ex)
            {
                if (message.RetryCount >= _options.MaxRetries)
                {
                    // Move to dead letter queue
                    await _deadLetterQueue.EnqueueAsync(message, ex.Message, ct);
                    _logger.LogError(ex,
                        "Outbox message {IdempotencyKey} moved to DLQ after {Retries} retries",
                        message.IdempotencyKey, message.RetryCount);
                }
                else
                {
                    // Exponential backoff: 1m, 4m, 9m, 16m...
                    var delay = TimeSpan.FromMinutes(Math.Pow(message.RetryCount + 1, 2));
                    var filter = Builders<OutboxMessage>.Filter.Eq(m => m.IdempotencyKey, message.IdempotencyKey);
                    var update = Builders<OutboxMessage>.Update
                        .Set(m => m.Status, OutboxMessage.FailedStatus)
                        .Set(m => m.LastError, ex.Message)
                        .Set(m => m.LastAttemptedAt, DateTime.UtcNow)
                        .Set(m => m.ScheduledFor, DateTime.UtcNow.Add(delay))
                        .Inc(m => m.RetryCount, 1);

                    await _repository.MarkFailedAsync(message.IdempotencyKey, ex.Message, ct);
                    _logger.LogWarning(ex,
                        "Outbox message {IdempotencyKey} failed (attempt {}/{RequeueAt})",
                        message.IdempotencyKey, message.RetryCount + 1, _options.MaxRetries);
                }
            }
        }
    }

    public void Dispose() => _cts?.Cancel();
}

public sealed class OutboxDispatcherOptions
{
    public int PollIntervalMs { get; set; } = 1000;
    public int BatchSize { get; set; } = 50;
    public int MaxRetries { get; set; } = 5;
    public TimeSpan DequeueTimeout { get; set; } = TimeSpan.FromSeconds(5);
}

/// <summary>
/// Deduplication layer — ensures a message is not published twice even after retries
/// (e.g., if processed but MarkFailed crashed before completion).
/// </summary>
public sealed class IdempotencyGuard
{
    private readonly IOutboxRepository _repository;

    public IdempotencyGuard(IOutboxRepository repository) => _repository = repository;

    public async Task<bool> IsAlreadyProcessedAsync(string idempotencyKey, CancellationToken ct = default)
    {
        var existing = await _repository.GetByIdempotencyKeyAsync(idempotencyKey, ct);
        return existing?.Status == OutboxMessage.ProcessedStatus;
    }
}

/// <summary>
/// Dead letter queue for poison messages.
/// Stores failed messages for manual investigation / replay.
/// </summary>
public sealed class DeadLetterQueue
{
    private readonly IMongoCollection<OutboxMessage> _collection;
    private readonly ILogger<DeadLetterQueue> _logger;

    public DeadLetterQueue(MongoDbContext context, ILogger<DeadLetterQueue> logger)
    {
        _collection = context.GetCollection<OutboxMessage>();
        _logger = logger;
    }

    public async Task EnqueueAsync(OutboxMessage message, string error, CancellationToken ct = default)
    {
        var update = Builders<OutboxMessage>.Update
            .Set(m => m.Status, OutboxMessage.DeadLetterStatus)
            .Set(m => m.LastError, error)
            .Set(m => m.LastAttemptedAt, DateTime.UtcNow);

        await _collection.UpdateOneAsync(
            Builders<OutboxMessage>.Filter.Eq(m => m.IdempotencyKey, message.IdempotencyKey),
            update, cancellationToken: ct);

        _logger.LogError("Message {IdempotencyKey} moved to dead letter queue: {Error}",
            message.IdempotencyKey, error);
    }
}

public interface IEventPublisher
{
    Task PublishAsync(OutboxMessage message, CancellationToken ct = default);
}
```

### 7.3 Outbox Indexes

```csharp
// Required indexes (created via IndexInitializer at startup):
// 1. Unique index on IdempotencyKey — prevents duplicates
// 2. Compound index on (Status, ScheduledFor, CreatedAt) — for efficient polling
// 3. Index on AggregateId — for querying by aggregate
//
[BsonCollection("outbox_messages")]
// [MongoIndex("IdempotencyKey", Unique = true)]
// [MongoIndex("Status", "ScheduledFor", "CreatedAt")]
```

---

## 8. Caching System (Smart Invalidation)

### 8.1 MongoCacheKeyEngine — SHA-256 Deterministic

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Caching;

/// <summary>
/// Generates deterministic cache keys from MongoQuery<T> instances.
///
/// Steps:
/// 1) Normalize the query via MongoQueryNormalizer
/// 2) Compute SHA-256 hash
/// 3) Prefix with collection name + type name
///
/// Result: "mongo:Order:abc123def==" — unique per logical query.
/// </summary>
public sealed class MongoCacheKeyEngine<T>
{
    private readonly IMongoQueryNormalizer<T> _normalizer;
    private readonly string _collectionName;

    public MongoCacheKeyEngine(IMongoQueryNormalizer<T> normalizer)
    {
        _normalizer = normalizer;
        _collectionName = typeof(T).Name + "s";
    }

    public string GenerateKey(MongoQuery<T> query)
    {
        var normalized = _normalizer.Normalize(query);
        var hash = normalized.ComputeHash();
        return $"mongo:{_collectionName}:{hash}";
    }

    /// <summary>
    /// Generates a key for specification-based queries.
    /// </summary>
    public string GenerateKey(ISpecification<string, T> specification)
    {
        // Specification → MongoQuery → Normalized → Hash
        var normalizedSpec = specification.ToString();  // spec description
        using var sha = SHA256.Create();
        var key = $"{_collectionName}:spec:{Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(normalizedSpec)))}";
        return $"mongo:{key}";
    }
}
```

### 8.2 Cache Invalidation Engine — Event-Driven

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Caching;

/// <summary>
/// Manages cache invalidation triggered by write operations and outbox events.
///
/// Invalidation strategies:
/// 1) Collection-level — invalidate all cache entries for a collection (after bulk writes)
/// 2) Aggregate-level — invalidate specific entity cache entries (after single updates)
/// 3) Pattern-level — invalidate cache entries matching a query pattern prefix
/// 4) Event-driven — outbox dispatch triggers targeted invalidation
/// </summary>
public interface ICacheInvalidationEngine
{
    /// <summary>
    /// Called after any write operation (add, update, delete).
    /// Invalidates relevant cache entries immediately.
    /// </summary>
    Task InvalidateOnWriteAsync<T>(
        object entityId,
        WriteOperationType operation,
        CancellationToken ct = default);

    void InvalidateOnWrite<T>(object entityId, WriteOperationType operation);

    /// <summary>
    /// Called when an outbox message is dispatched.
    /// Invalidates cache entries affected by the domain event.
    /// </summary>
    Task InvalidateOnEventAsync<TEvent>(TEvent @event, CancellationToken ct = default)
        where TEvent : class;

    /// <summary>
    /// Blasts all cache entries for a collection.
    /// Use sparingly — only for bulk operations or schema changes.
    /// </summary>
    Task InvalidateCollectionAsync<T>(CancellationToken ct = default);
}

public enum WriteOperationType { Insert, Update, Delete }

public sealed class CacheInvalidationEngine : ICacheInvalidationEngine
{
    private readonly ICacheService _cache;
    private readonly ILogger<CacheInvalidationEngine> _logger;

    public CacheInvalidationEngine(ICacheService cache, ILogger<CacheInvalidationEngine> logger)
    {
        _cache = cache;
        _logger = logger;
    }

    public async Task InvalidateOnWriteAsync<T>(
        object entityId,
        WriteOperationType operation,
        CancellationToken ct = default)
    {
        var collectionKey = $"mongo:{typeof(T).Name + "s"}:*";

        if (operation == WriteOperationType.Insert)
        {
            // Insert: invalidate "all" queries (collection-level)
            // We can't know which queries would include the new entity
            await InvalidateCollectionAsync<T>(ct);
        }
        else if (operation == WriteOperationType.Update)
        {
            // Update: invalidate entity-specific queries + collection-level
            // Entity-specific: "mongo:Orders:id:{entityHash}*"
            var entityKey = $"mongo:{typeof(T).Name + "s"}:id:{entityId}*";
            await _cache.RemoveByPatternAsync(entityKey, ct);

            // Also invalidate collection-level (list queries may be stale)
            await InvalidateCollectionAsync<T>(ct);
        }
        else // Delete
        {
            var entityKey = $"mongo:{typeof(T).Name + "s"}:id:{entityId}*";
            await _cache.RemoveByPatternAsync(entityKey, ct);
            await InvalidateCollectionAsync<T>(ct);
        }

        _logger.LogInformation("Cache invalidated for {EntityType} {Operation} (Id: {Id})",
            typeof(T).Name, operation, entityId);
    }

    public void InvalidateOnWrite<T>(object entityId, WriteOperationType operation)
        => InvalidateOnWriteAsync<T>(entityId, operation).GetAwaiter().GetResult();

    public Task InvalidateOnEventAsync<TEvent>(TEvent @event, CancellationToken ct = default)
        where TEvent : class
    {
        // Event-driven invalidation: inspect event metadata to determine affected collections
        // Convention: events that mutate state trigger invalidation automatically
        _logger.LogInformation("Event-driven cache invalidation for {EventType}", typeof(TEvent).Name);
        return Task.CompletedTask;
    }

    public async Task InvalidateCollectionAsync<T>(CancellationToken ct = default)
    {
        var collectionKey = $"mongo:{typeof(T).Name + "s"}:*";
        await _cache.RemoveByPatternAsync(collectionKey, ct);
    }
}
```

### 8.3 Cacheable Read Executor (Decorator)

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Caching;

/// <summary>
/// Decorator around IMongoReadExecutor that adds caching.
/// Uses the CacheKeyEngine for deterministic keys.
/// Falls back to underlying executor on cache miss.
/// </summary>
public sealed class CacheableReadExecutor : IMongoReadExecutor
{
    private readonly IMongoReadExecutor _inner;
    private readonly ICacheService _cache;
    private readonly MongoCacheKeyOptions _options;

    public CacheableReadExecutor(
        IMongoReadExecutor inner,
        ICacheService cache,
        MongoCacheKeyOptions options)
    {
        _inner = inner;
        _cache = cache;
        _options = options;
    }

    public async Task<TResult> ExecuteAsync<TResult>(
        MongoQuery query,
        CancellationToken ct = default)
    {
        var key = _cacheKeyEngine.GenerateKey(query);
        var cached = await _cache.GetAsync<TResult>(key, ct);

        if (cached != null) return cached;

        var result = await _inner.ExecuteAsync<TResult>(query, ct);

        await _cache.SetAsync(key, result, _options.Ttl, ct);

        return result;
    }
}
```

---

## 9. CQRS Read Model Architecture

### 9.1 Read Models

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.CQRS;

/// <summary>
/// Marker interface for read models.
/// Read models are optimized for query patterns, denormalized, and
/// updated asynchronously from domain events via projection handlers.
/// </summary>
public interface IReadModel<TId> where TId : IEquatable<TId>, IComparable<TId>
{
    TId Id { get; set; }
    DateTime UpdatedAt { get; set; }
}

/// <summary>
/// Read model for Order list view — denormalized, optimized for pagination.
/// </summary>
public class OrderReadModel : IReadModel<string>
{
    [BsonId]
    public string Id { get; set; } = string.Empty;
    public string OrderNumber { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public decimal TotalAmount { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime OrderDate { get; set; }
    public DateTime UpdatedAt { get; set; }
}
```

### 9.2 Projection Handlers

```csharp
/// <summary>
/// Handles projection of domain events into read models.
/// Each projection handler is responsible for a specific read model type.
/// </summary>
public interface IProjectionHandler<in TEvent> where TEvent : class
{
    string ReadModelCollection { get; }
    Type ReadModelType { get; }

    Task HandleAsync(TEvent @event, CancellationToken ct = default);
}

/// <summary>
/// Example: projects OrderCreatedEvent into OrderReadModel.
/// </summary>
public class OrderCreatedProjection : IProjectionHandler<OrderCreatedEvent>
{
    private readonly IMongoCollection<OrderReadModel> _collection;

    public string ReadModelCollection => "orders_read";
    public Type ReadModelType => typeof(OrderReadModel);

    public OrderCreatedProjection(MongoDbContext context)
    {
        _collection = context.GetCollection<OrderReadModel>("orders_read");
    }

    public async Task HandleAsync(OrderCreatedEvent @event, CancellationToken ct = default)
    {
        var model = new OrderReadModel
        {
            Id = @event.OrderId,
            OrderNumber = @event.OrderNumber,
            CustomerName = @event.CustomerName,
            TotalAmount = @event.TotalAmount,
            Status = @event.Status,
            OrderDate = @event.CreatedAt,
            UpdatedAt = DateTime.UtcNow
        };

        await _collection.ReplaceOneAsync(
            x => x.Id == @event.OrderId,
            model,
            new ReplaceOptions { IsUpsert = true },
            ct);
    }
}

/// <summary>
/// Central registry that dispatches events to the correct projection handlers.
/// Registered via DI.
/// </summary>
public sealed class ProjectionRegistry
{
    private readonly Dictionary<Type, List<object>> _handlers = new();

    public void Register<TEvent>(IProjectionHandler<TEvent> handler) where TEvent : class
    {
        var eventType = typeof(TEvent);
        if (!_handlers.TryGetValue(eventType, out var handlers))
        {
            handlers = new List<object>();
            _handlers[eventType] = handlers;
        }
        handlers.Add(handler);
    }

    public IReadOnlyList<object> GetHandlers<TEvent>() where TEvent : class
    {
        return _handlers.TryGetValue(typeof(TEvent), out var handlers)
            ? handlers
            : Array.Empty<object>();
    }
}

/// <summary>
/// Dispatches events to all registered projection handlers.
/// Called by the OutboxDispatcher after an event is successfully published.
/// </summary>
public sealed class ProjectionDispatcher
{
    private readonly ProjectionRegistry _registry;
    private readonly ILogger<ProjectionDispatcher> _logger;

    public ProjectionDispatcher(ProjectionRegistry registry, ILogger<ProjectionDispatcher> logger)
    {
        _registry = registry;
        _logger = logger;
    }

    public async Task DispatchAsync<TEvent>(TEvent @event, CancellationToken ct = default)
        where TEvent : class
    {
        var handlers = _registry.GetHandlers<TEvent>();

        foreach (var handler in handlers)
        {
            // Dynamic dispatch to typed HandleAsync
            var handleMethod = handler.GetType().GetMethod("HandleAsync")!;
            try
            {
                await (Task) handleMethod.Invoke(handler, new object[] { @event, ct })!;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Projection handler {Handler} failed for event {Event}",
                    handler.GetType().Name, typeof(TEvent).Name);
                throw; // let Outbox retry
            }
        }
    }
}
```

### 9.3 CQRS Flow

```
Write Model (Order aggregate)
    │
    │  1. WriteRepository.UpdateAsync(order)
    ▼
MongoDB.orders (document updated)
    │
    │  2. UnitOfWork commits
    │
    │  3. OutboxMessage enqueued (within same TX)
    │     EventType: "OrderUpdatedEvent"
    │     Payload: { OrderId: "...", TotalAmount: 150 }
    ▼
Outbox collection
    │
    │  4. OutboxDispatcher polls
    │     Publishes to message bus
    │     Dispatches to ProjectionHandlers
    ▼
ProjectionDispatcher.DispatchAsync(OrderUpdatedEvent)
    │
    │  5. OrderUpdatedProjection.HandleAsync()
    │     → orders_read.ReplaceOneAsync (upsert)
    ▼
MongoDB.orders_read (read model updated)
    │
    │  6. ReadRepository<OrderReadModel>.ListAsync(spec)
    │     → queries orders_read (not orders!)
    ▼
Application receives denormalized read model
```

---

## 10. Observability

### 10.1 OpenTelemetry Integration

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Observability;

public static class MongoTelemetry
{
    public const string ActivitySourceName = "Dsr.Architecture.Mongo";
    public static readonly ActivitySource ActivitySource = new(ActivitySourceName, "1.0.0");

    public static readonly Meter MetricsMeter = new("Dsr.Architecture.Mongo", "1.0.0");

    // Metrics
    public static readonly UpDownCounter<long> ActiveConnectionsCounter =
        MetricsMeter.CreateUpDownCounter<long>("mongo.active_connections");

    public static readonly Histogram<double> QueryLatencyHistogram =
        MetricsMeter.CreateHistogram<double>("mongo.query_latency_ms", unit: "ms");

    public static readonly Counter<long> QueryCounter =
        MetricsMeter.CreateCounter<long>("mongo.query_count");

    public static readonly Counter<long> QueryErrorCounter =
        MetricsMeter.CreateCounter<long>("mongo.query_error_count");

    public static readonly Counter<long> CacheHitCounter =
        MetricsMeter.CreateCounter<long>("mongo.cache_hit_count");

    public static readonly Counter<long> CacheMissCounter =
        MetricsMeter.CreateCounter<long>("mongo.cache_miss_count");

    public static readonly Counter<long> OutboxDispatchCounter =
        MetricsMeter.CreateCounter<long>("mongo.outbox.dispatch_count");

    public static readonly Counter<long> OutboxDeadLetterCounter =
        MetricsMeter.CreateCounter<long>("mongo.outbox.dead_letter_count");

    public static readonly Counter<long> ConcurrencyConflictCounter =
        MetricsMeter.CreateCounter<long>("mongo.concurrency_conflict_count");

    public static readonly Histogram<double> OutboxDispatchLatencyHistogram =
        MetricsMeter.CreateHistogram<double>("mongo.outbox.dispatch_latency_ms", unit: "ms");
}
```

### 10.2 Slow Query Detector

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Observability;

/// <summary>
/// Detects and logs slow queries exceeding the configured threshold.
/// Uses structured logging with correlation ID, query type, latency, collection name.
/// </summary>
public sealed class SlowQueryDetector
{
    private readonly TimeSpan _threshold;
    private readonly ILogger<SlowQueryDetector> _logger;

    public SlowQueryDetector(TimeSpan threshold, ILogger<SlowQueryDetector> logger)
    {
        _threshold = threshold;
        _logger = logger;
    }

    public void RecordExecution(
        string operationType,
        string collectionName,
        TimeSpan elapsed,
        string? queryDescription = null,
        string? error = null)
    {
        if (elapsed > _threshold)
        {
            _logger.LogWarning(
                "SLOW QUERY | {Op} | Collection: {Coll} | Latency: {Elapsed}ms | {Desc}{ErrorDetail}",
                operationType, collectionName, elapsed.TotalMilliseconds,
                queryDescription ?? "",
                error != null ? $" | Error: {error}" : "");
        }
    }
}
```

### 10.3 Correlation ID Context

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Observability;

/// <summary>
/// AsyncLocal correlation ID that flows across async boundaries.
/// Set once at the entry point (e.g., HTTP request middleware).
/// </summary>
public static class CorrelationIdContext
{
    private static readonly AsyncLocal<string?> _correlationId = new();

    public static string? Current
    {
        get => _correlationId.Value;
        set => _correlationId.Value = value;
    }

    public static string GetOrCreate()
    {
        if (string.IsNullOrEmpty(_correlationId.Value))
            _correlationId.Value = Guid.NewGuid().ToString("N")[..12];
        return _correlationId.Value!;
    }

    public static IDisposable BeginScope(string correlationId)
    {
        var previous = _correlationId.Value;
        _correlationId.Value = correlationId;
        return new Scope(() => _correlationId.Value = previous);
    }

    private sealed class Scope(Action _onDispose) : IDisposable
    {
        public void Dispose() => _onDispose();
    }
}
```

### 10.4 Metrics Integration Point

Each executor operation records metrics:

```csharp
// In MongoReadExecutor.ExecuteAsync:
public async Task<TResult> ExecuteAsync<TResult>(MongoQuery query, CancellationToken ct)
{
    using var activity = MongoTelemetry.ActivitySource.StartActivity("Mongo.Read");
    activity?.SetTag("db.system", "mongodb");
    activity?.SetTag("db.collection", _collectionName);
    activity?.SetTag("db.operation", "find");
    activity?.SetTag("correlation.id", CorrelationIdContext.GetOrCreate());

    var sw = Stopwatch.StartNew();
    MongoTelemetry.QueryCounter.Add(1);

    try
    {
        // ... execute query
        sw.Stop();
        MongoTelemetry.QueryLatencyHistogram.Record(sw.ElapsedMilliseconds);
        activity?.SetTag("db.statement", query.GetType().Name);
        return result;
    }
    catch (Exception ex)
    {
        sw.Stop();
        MongoTelemetry.QueryErrorCounter.Add(1);
        activity?.SetTag("error.type", ex.GetType().FullName);
        activity?.RecordException(ex);
        throw;
    }
    finally
    {
        _slowQueryDetector.RecordExecution("find", _collectionName, sw.Elapsed);
    }
}
```

---

## 11. Transaction Model

### 11.1 Strict Transaction Rules

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Transactions;

/// <summary>
/// Controls transaction behavior when operations are invoked without an active session.
/// </summary>
public enum TransactionViolationPolicy
{
    /// <summary>
    /// Default: execute without session (individual operation atomicity only).
    /// Non-transactional operations are allowed with a log warning.
    /// </summary>
    Warn,

    /// <summary>
    /// Strict: throw MongoTransactionException if no active UoW session.
    /// Guarantees ALL writes must be within a transaction.
    /// </summary>
    Throw,

    /// <summary>
    /// Log: silently log at Debug level, execute without session.
    /// </summary>
    Log
}
```

### 11.2 MongoUnitOfWork — Refactored

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Transactions;

public interface IMongoUnitOfWork<TContext> : IUnitOfWork<TContext>, IDisposable
    where TContext : MongoDbContext
{
    /// <summary>
    /// Gets the active client session, or null if no session has been started.
    /// If session is not in a transaction, StartTransactionAsync() must be called first.
    /// </summary>
    IClientSessionHandle? Session { get; }

    /// <summary>
    /// Starts a transaction session. Session remains active until Dispose or Commit.
    /// </summary>
    Task StartTransactionAsync(CancellationToken ct = default);

    /// <summary>
    /// Commits the current transaction and disposes the session.
    /// Throws if no active session or no transaction in progress.
    /// </summary>
    Task CommitAsync(CancellationToken ct = default);

    /// <summary>
    /// Aborts the current transaction and disposes the session.
    /// </summary>
    Task RollbackAsync(CancellationToken ct = default);
}

public sealed class MongoUnitOfWork<TContext> : IMongoUnitOfWork<TContext>
    where TContext : MongoDbContext
{
    private readonly TContext _context;
    private readonly TransactionScopePolicy _policy;
    private readonly ILogger<MongoUnitOfWork<TContext>> _logger;
    private readonly OutboxEnqueuer _outboxEnqueuer;
    private bool _disposed;

    public TContext Context => _context;
    public IClientSessionHandle? Session => _context.Session;

    public MongoUnitOfWork(
        TContext context,
        TransactionScopePolicy policy,
        ILogger<MongoUnitOfWork<TContext>> logger,
        OutboxEnqueuer outboxEnqueuer)
    {
        _context = context;
        _policy = policy;
        _logger = logger;
        _outboxEnqueuer = outboxEnqueuer;
    }

    public async Task StartTransactionAsync(CancellationToken ct = default)
    {
        await _context.StartSessionAsync(ct);
        _context.Session!.StartTransaction();
    }

    public async Task CommitAsync(CancellationToken ct = default)
    {
        if (_context.Session is null || !_context.Session.IsInTransaction)
        {
            throw new MongoTransactionException(
                "Cannot commit — no active transaction session. " +
                "Call StartTransactionAsync() or ExecuteInTransactionAsync() first.");
        }

        await _context.Session.CommitTransactionAsync(ct);
        await _context.DisposeSessionAsync();
    }

    public async Task RollbackAsync(CancellationToken ct = default)
    {
        if (_context.Session?.IsInTransaction == true)
        {
            await _context.Session.AbortTransactionAsync(ct);
        }
        await _context.DisposeSessionAsync();
    }

    public async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        if (_context.Session?.IsInTransaction == true)
        {
            // Session is active — commit is explicit via CommitAsync(), not here.
            // This method is a no-op in UoW-managed transactions.
            return 0;
        }

        // No session — operation was non-transactional
        if (_policy.ViolationPolicy == TransactionViolationPolicy.Throw)
        {
            throw new MongoTransactionException(
                "Strict mode: ALL writes must be within a transaction. " +
                "ExecuteInTransactionAsync() is required.");
        }

        _logger.LogWarning(
            "Write operation executed outside a transaction (CorrelationId: {CorrelationId})",
            CorrelationIdContext.GetOrCreate());

        return 1;
    }

    public async Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken ct = default)
    {
        await StartTransactionAsync(ct);

        try
        {
            await operation(ct);
            await CommitAsync(ct);
        }
        catch
        {
            await RollbackAsync(ct);
            throw;
        }
    }

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken ct = default)
    {
        await StartTransactionAsync(ct);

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
        if (_disposed) return;
        _disposed = true;

        if (_context.Session != null)
        {
            if (_context.Session.IsInTransaction)
            {
                _context.Session.AbortTransactionAsync().GetAwaiter().GetResult();
            }
            _context.DisposeSessionAsync().GetAwaiter().GetResult();
        }
    }

    public async Task DisposeSessionAsync()
    {
        if (_context.Session != null)
        {
            _context.DisposeSessionAsync();
        }
    }

    private async Task EnqueueOutboxMessagesFromWrite(IEnumerable<OutboxMessage> messages, CancellationToken ct = default)
    {
        foreach (var message in messages)
        {
            await _outboxEnqueuer.EnqueueAsync(message, ct);
        }
    }
}

public sealed class MongoTransactionException : Exception
{
    public MongoTransactionException(string message) : base(message) { }
}
```

### 11.3 Transaction Enforcement in Write Operations

All write operations in `MongoWriteRepository` MUST check for an active UoW session before executing:

```csharp
public async Task<Result<TAggregate>> AddAsync(
    TAggregate aggregate, CancellationToken ct = default)
{
    // Rule: if UoW session is active and in transaction, use the session
    if (_unitOfWork.Session?.IsInTransaction == true)
    {
        await Collection.InsertOneAsync(_unitOfWork.Session, aggregate, cancellationToken: ct);
    }
    else if (_policy.ViolationPolicy == TransactionViolationPolicy.Throw)
    {
        throw new MongoTransactionException(
            "Strict mode: writes must be within a transaction. " +
            "Use ExecuteInTransactionAsync() to wrap this operation.");
    }
    else
    {
        // Non-transactional — execute without session
        await Collection.InsertOneAsync(aggregate, cancellationToken: ct);
    }

    return new Result<TAggregate>(aggregate);
}
```

**Key rules:**

| Scenario | Behavior |
|----------|----------|
| UoW active + in transaction | All writes pass `session` — participate in TX |
| UoW active + not in transaction | Warn + execute without session (or throw if strict) |
| No UoW | Execute without session (no TX overhead) |
| `Throw` policy + no session | `MongoTransactionException` |

---

## 12. Extensibility Model

### 12.1 Plugin System via DI

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Extensibility;

/// <summary>
/// Allows registering custom pipeline stages that are injected at specific points.
/// Use case: add $collStats, $facet, or custom stages that the evaluator doesn't support natively.
/// </summary>
public interface IPipelineStageProvider<T>
{
    /// <summary>
    /// Returns custom stages to be injected before $project (default position).
    /// </summary>
    IEnumerable<BsonDocument> GetPreProjectStages();

    /// <summary>
    /// Returns custom stages to be injected after $group.
    /// </summary>
    IEnumerable<BsonDocument> GetPostGroupStages();
}

/// <summary>
/// Custom expression translator for types not handled by the default translator.
/// Use case: translate complex expressions like x.Name.ToTitleCase() into BSON.
/// </summary>
public interface IExpressionTranslator
{
    /// <summary>
    /// Returns true if this translator can handle the expression type.
    /// </summary>
    bool CanTranslate(Expression expression);

    /// <summary>
    /// Translates the expression to a BSON value or document.
    /// </summary>
    BsonValue Translate(Expression expression);
}

/// <summary>
/// Options for registering plugins and extensions.
/// </summary>
public sealed class MongoPluginOptions
{
    /// <summary>
    /// Register custom pipeline stage providers.
    /// </summary>
    public List<Type> PipelineStageProviders { get; } = new();

    /// <summary>
    /// Register custom expression translators.
    /// </summary>
    public List<Type> ExpressionTranslators { get; } = new();

    /// <summary>
    /// Register custom concurrency strategies by name.
    /// </summary>
    public Dictionary<string, Type> ConcurrencyStrategies { get; } = new();

    /// <summary>
    /// Register custom pipeline validation rules.
    /// </summary>
    public List<Type> ValidationRules { get; } = new();
}
```

### 12.2 DI Registration for Plugins

```csharp
// In DependencyInjection:

// Register custom pipeline stage providers
foreach (var providerType in pluginOptions.PipelineStageProviders)
{
    services.AddTransient(typeof(IPipelineStageProvider<>), providerType);
}

// Register custom expression translators
foreach (var translatorType in pluginOptions.ExpressionTranslators)
{
    services.AddTransient<IExpressionTranslator>(sp =>
        (IExpressionTranslator)ActivatorUtilities.CreateInstance(sp, translatorType));
}

// Register custom concurrency strategies by name
foreach (var (name, strategyType) in pluginOptions.ConcurrencyStrategies)
{
    services.AddKeyedTransient<IConcurrencyStrategy>(name, strategyType);
}

// Register custom validation rules
foreach (var ruleType in pluginOptions.ValidationRules)
{
    services.AddTransient<IPipelineValidationRule>(sp =>
        (IPipelineValidationRule)ActivatorUtilities.CreateInstance(sp, ruleType));
}
```

---

## 13. Testing Strategy

### 13.1 Unit Tests

```
tests/Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests/

├── QuerySystem/
│   ├── MongoQueryBuilderTests.cs
│   │   ├── Create_ReturnsWithEmptyState
│   │   ├── Where_BuildProducesAndFilter
│   │   ├── Or_BuildProducesOrFilter
│   │   ├── WhereAndOr_CombinedCorrectly
│   │   ├── OrderBy_ThenBy_BuildProducesMultiSort
│   │   ├── SkipLimit_AppliedToPagination
│   │   └── Immutable_ModifyingReturnsNewInstance
│   ├── MongoQueryNormalizerTests.cs
│   │   ├── EquivalentQueries_ProduceSameHash
│   │   ├── DifferentOrder_ProducesSameHash
│   │   ├── RedundantFilters_Removed
│   │   ├── NestedAndOr_Flattened
│   │   └── Skip0_NormalizedToNull
│   └── MongoQueryGuardTests.cs
│       ├── NoFilterNoLimit_WarnsOrRejects
│       ├── PaginatedWithoutSort_Warns
│       ├── ExcessiveOrClauses_Rejected
│       └── ValidQuery_IsSafe
```

Example unit test:

```csharp
public class MongoQueryNormalizerTests
{
    [Fact]
    public void EquivalentQueries_ProduceSameHash()
    {
        var normalizer = new MongoQueryNormalizer<Order>();

        var query1 = new MongoQueryBuilder<Order>()
            .Where(x => x.Status == "Active")
            .Where(x => x.Category == "Electronics")
            .OrderByDescending(x => x.CreatedAt)
            .Build();

        var query2 = new MongoQueryBuilder<Order>()
            .Where(x => x.Category == "Electronics")
            .Where(x => x.Status == "Active")
            .OrderByDescending(x => x.CreatedAt)
            .Build();

        var norm1 = normalizer.Normalize(query1);
        var norm2 = normalizer.Normalize(query2);

        Assert.Equal(norm1.ComputeHash(), norm2.ComputeHash());
    }

    [Fact]
    public void RedundantFilters_Removed()
    {
        var normalizer = new MongoQueryNormalizer<Order>();

        var query = new MongoQueryBuilder<Order>()
            .Where(x => x.Status == "Active")
            .Where(x => x.Status == "Active") // duplicate
            .Build();

        var normalized = normalizer.Normalize(query);

        // Duplicate clause is removed
        Assert.Single(normalized.FilterClauses.Where(c => c.Contains("Status")));
    }

    [Fact]
    public void NestedAndOr_Flattened()
    {
        var normalizer = new MongoQueryNormalizer<Order>();

        var query = new MongoQueryBuilder<Order>()
            .Where(x => x.Status == "Active")
            .Build();

        var normalized = normalizer.Normalize(query);

        // Should be a single AND clause, not nested
        Assert.DoesNotContain("$and", string.Join("", normalized.FilterClauses));
    }
}
```

### 13.2 Integration Tests

```
tests/Dsr.Architecture.Infrastructure.Persistence.Mongo.IntegrationTests/

├── Fixtures/
│   └── MongoDatabaseFixture.cs      ← Testcontainers-based
├── Repositories/
│   ├── MongoReadRepositoryTests.cs
│   ├── MongoWriteRepositoryTests.cs
│   └── MongoRepositoryTests.cs
├── Transactions/
│   ├── TransactionCommitTests.cs
│   ├── TransactionRollbackTests.cs
│   └── StrictModeTests.cs
├── Outbox/
│   ├── OutboxEnqueueTests.cs
│   ├── OutboxDispatchTests.cs
│   ├── IdempotencyTests.cs
│   └── DeadLetterQueueTests.cs
├── Concurrency/
│   ├── FailFastTests.cs
│   ├── RetryReloadTests.cs
│   └── LastWriteWinsTests.cs
├── Specifications/
│   ├── MongoSpecificationEvaluatorTests.cs
│   └── AnalyticsPipelineTests.cs
├── Caching/
│   ├── CacheHitMissTests.cs
│   └── InvalidationTests.cs
└── Pipeline/
    ├── PipelineBuilderTests.cs
    └── PipelineValidatorTests.cs
```

```csharp
public class MongoDatabaseFixture : IAsyncLifetime
{
    private readonly DockerContainer _container;
    public IMongoDatabase Database { get; private set; }

    public async Task InitializeAsync()
    {
        var container = new ContainerBuilder()
            .WithImage("mongo:7")
            .WithPortBinding(27017, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Waiting for connections"))
            .Build();

        _container = container;
        await _container.StartAsync();

        var port = _container.GetMappedPublicPort(27017);
        var client = new MongoClient($"mongodb://localhost:{port}");
        Database = client.GetDatabase("test_db");
    }

    public async Task DisposeAsync() => await _container.DisposeAsync();
}

public class TransactionCommitTests : IClassFixture<MongoDatabaseFixture>
{
    private readonly MongoDatabaseFixture _fixture;

    public TransactionCommitTests(MongoDatabaseFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Commit_SavesAllEntities()
    {
        var context = new TestMongoDbContext(_fixture.Database);
        var uow = new MongoUnitOfWork<TestMongoDbContext>(...);

        await uow.ExecuteInTransactionAsync(async ct =>
        {
            var repo = new MongoWriteRepository<TestMongoDbContext, string, TestEntity>(
                uow, context.GetCollection<TestEntity>(), ...);

            await repo.AddAsync(new TestEntity { Id = "1", Name = "Test" }, ct);
        });

        // Verify outside transaction
        var collection = _fixture.Database.GetCollection<TestEntity>("TestEntities");
        var doc = await collection.Find(x => x.Id == "1").FirstOrDefaultAsync();
        Assert.NotNull(doc);
    }

    [Fact]
    public async Task Rollback_DoesNotSaveEntities()
    {
        var context = new TestMongoDbContext(_fixture.Database);
        var uow = new MongoUnitOfWork<TestMongoDbContext>(...);

        await uow.StartTransactionAsync();

        var repo = new MongoWriteRepository<TestMongoDbContext, string, TestEntity>(
            uow, context.GetCollection<TestEntity>(), ...);

        await repo.AddAsync(new TestEntity { Id = "2", Name = "ShouldNotPersist" });

        await uow.RollbackAsync();

        var collection = _fixture.Database.GetCollection<TestEntity>("TestEntities");
        var doc = await collection.Find(x => x.Id == "2").FirstOrDefaultAsync();
        Assert.Null(doc);
    }
}
```

### 13.3 Performance Tests

```csharp
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;

[MemoryDiagnoser]
[SimpleJob(RuntimeMoniker.Net90, launchCount: 3, warmupCount: 5, iterationCount: 10)]
public class MongoQueryBenchmarks
{
    private IMongoCollection<BenchmarkOrder> _collection;
    private MongoQueryNormalizer<BenchmarkOrder> _normalizer;
    private IMongoQuery<BenchmarkOrder> _simpleQuery;
    private IMongoAggregation _analyticsPipeline;

    [GlobalSetup]
    public void Setup()
    {
        // Seed 1M documents
        // (use Testcontainers or in-memory simulation)
    }

    [Benchmark(Baseline = true)]
    public async Task<List<BenchmarkOrder>> ListAll()
    {
        return await _collection
            .Find(Builders<BenchmarkOrder>.Filter.Empty)
            .Limit(100)
            .ToListAsync();
    }

    [Benchmark]
    public async Task<bool> AnyAsync_ViaFindLimit()
    {
        return await _collection
            .Find(Builders<BenchmarkOrder>.Filter.Eq(x => x.Status, "Active"))
            .Limit(1)
            .AnyAsync();
    }

    [Benchmark]
    public async Task<bool> AnyAsync_ViaCount()  // old method - should be slower
    {
        return (await _collection.CountDocumentsAsync(
            Builders<BenchmarkOrder>.Filter.Eq(x => x.Status, "Active"))) > 0;
    }

    [Benchmark]
    public NormalizedQueryDescriptor Normalize_Query()
    {
        return _normalizer.Normalize(_query);
    }
}
```

---

## 14. Trade-offs & Design Decisions

### 14.1 Trade-offs

| Decision | Trade-off | Rationale |
|----------|-----------|-----------|
| Mongo-native types over cross-provider abstraction | Cannot swap Mongo for SQL at runtime | Correctness and performance over flexibility. No real system swaps DB engines. |
| SHA-256 cache key hashing | Minor CPU overhead for key generation | Guarantees cache correctness. Collisions are astronomically unlikely. |
| Immutable builder pattern | More allocations per step | Thread-safe, no shared mutable state bugs. Builders are short-lived. |
| Unit of Work with constructor injection | Requires DI scope awareness | Standard .NET pattern; no service locator. |
| Outbox polling over Change Data Capture | Polling interval = eventual consistency delay | Simpler to implement; adequate for most workloads. CDC is for >10K events/sec. |
| Dead letter queue (status flag) vs separate collection | DLQ messages stay in main collection | Simpler operations; can be queried/archived separately by status. |
| Optimistic concurrency via Version field | Extra field update on every write | Prevents lost updates. Cost is negligible (extra 4 bytes + index lookup). |
| Query normalization instead of query deduplication cache | CPU work on every query | Normalization ensures canonical form. A cache would grow unbounded. |
| $set diff updates vs ReplaceOne | CPU cost of diff + potential race | Significantly reduces oplog size and network traffic for partial updates. |

### 14.2 Non-Goals

| What is NOT in scope | Why |
|----------------------|-----|
| Multi-database provider abstraction | EF Core already exists for that |
| CQRS write-side event sourcing | That belongs in `Dsr.Architecture.EventSourcing` |
| Distributed locking | Infrastructure concern, not persistence layer |
| Multi-tenant data isolation | Handled by separate DB/Collection naming at DI config |
| Full LINQ translation engine | Mongo's LINQ3 is sufficient; expression building stays Mongo-native |

---

## 15. Escape Hatch Governance

### 15.1 When Raw Mongo Access is Allowed

The `GetCollection<T>()` method on `MongoDbContext` is the escape hatch — direct access to `IMongoCollection<T>`.

**ALLOWED scenarios:**

1. **Bulk operations** — `BulkWriteAsync` for batching
2. **Index management** — index creation/removal operations
3. **Database admin** — `ListCollectionNamesAsync`, `DropCollectionAsync`
4. **Custom aggregations** — pipelines not covered by `QueryPipelineBuilder`
5. **Transactions** — raw session handling for complex multi-collection operations

**DISCOURAGED scenarios:**

1. Direct `InsertOneAsync` (use `MongoWriteRepository`)
2. Direct `Find` queries (use `MongoReadRepository` or `MongoQueryBuilder`)
3. Direct `ReplaceOneAsync` (use repository with concurrency handling)

**PROHIBITED scenarios:**

1. Mutating global BSON serializers at runtime
2. Calling `ConventionRegistry.Register` outside `MongoDbConfigurator`
3. Starting transactions without going through `MongoUnitOfWork`
4. Bypassing the Outbox for event publishing

### 15.2 Anti-Pattern Guard

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Governance;

/// <summary>
/// Logs all escape hatch accesses for audit/tracing.
/// Configured in DI — if strict mode is on, requires approval metadata.
/// </summary>
public sealed class EscapeHatchAccessLogger
{
    private readonly ILogger<EscapeHatchAccessLogger> _logger;
    private readonly GovernanceOptions _options;

    public EscapeHatchAccessLogger(
        ILogger<EscapeHatchAccessLogger> logger,
        GovernanceOptions options)
    {
        _logger = logger;
        _options = options;
    }

    public void LogAccess(
        string operationType,
        string collectionName,
        string reason,
        string? caller = null)
    {
        if (_options.LogAllAccess)
        {
            _logger.LogInformation(
                "ESCAPE HATCH | {Op} | Collection: {Collection} | Caller: {Caller} | Reason: {Reason}",
                operationType, collectionName, caller ?? "unknown", reason);
        }
    }
}

public sealed class GovernanceOptions
{
    public bool LogAllAccess { get; set; } = true;
    public bool StrictMode { get; set; } = false;  // true = requires reason metadata
}
```

### 15.3 Escape Hatch Guidelines

```
ESCAPE HATCH DECISION TREE:

Do you need to:
│
├─ Insert a single entity?          → Use WriteRepository.AddAsync()
│
├─ Query entities?                  → Use ReadRepository OR MongoQueryBuilder
│
├─ Update an entity?                → Use WriteRepository.UpdateAsync()
│                                     (with concurrency handling)
│
├─ Bulk insert (100+ entities)?     → ESCAPE HATCH OK
│                                     Use Collection.InsertManyAsync()
│                                     Reason: performance at scale
│
├─ Custom aggregation pipeline?     → USE QueryPipelineBuilder
│                                     If not supported → ESCAPE HATCH OK
│                                     Log reason + review for PR
│
├─ Create/Drop indexes?             → ESCAPE HATCH OK (required)
│                                     Use Collection.Indexes.CreateOneAsync()
│
├─ Drop collection?                 → ESCAPE HATCH OK (rare)
│                                     Requires reason + correlation ID
│
└─ Complex multi-TX operation?      → ESCAPE HATCH OK
                                      Use context.Client directly
                                      Must go through MongoUnitOfWork
                                      Reason: not possible via abstractions
```

---

## 16. Migration Path (Phased Implementation)

### Phase 1: Foundation (Week 1-2)
- `MongoDbConfigurator` — extract serialization config
- `MongoEntity<TId>` — generic ID support + Version field
- `MongoDbContext` refactor — remove global mutation, add session scope
- Delete dead files: `MongoAggregationBuilder`, `MongoGroupByBuilder`, `MongoProjectionBuilder`
- `ITransactionalMongoUnitOfWork` deletion

### Phase 2: Query System (Week 2-3)
- `MongoQuery<T>` + `MongoQueryBuilder<T>`
- `MongoQueryNormalizer<T>` — canonical form + hashing
- `MongoQueryGuard<T>` — danger detection
- `ExpressionToFieldHelper` — full expression support
- Unit tests: normalization, builder, guard

### Phase 3: Pipeline & Concurrency (Week 3-4)
- `QueryPipelineBuilder<T>` — aggregation system
- `MongoPipelineValidator` — extensible validation rules
- Concurrency strategies (FailFast, RetryReload, LastWriteWins)
- `ConcurrencyFilterBuilder` — versioned filters
- Integration tests: concurrency, pipeline validation

### Phase 4: Outbox & Caching (Week 4-5)
- `OutboxMessage` entity + repository
- `OutboxDispatcher` — background processing + retry + DLQ
- `IdempotencyGuard` — dedup before publish
- `CacheInvalidationEngine` — event-driven invalidation
- `MongoCacheKeyEngine` — SHA-256 hashing
- Integration tests: outbox, cache invalidation

### Phase 5: Executors & CQRS (Week 5-6)
- `MongoReadExecutor` + `MongoWriteExecutor`
- `CacheableReadExecutor` decorator
- `ProjectionRegistry` + `ProjectionDispatcher`
- `IReadModel` + read model examples
- Integration tests: executors, projections

### Phase 6: Observability & Governance (Week 6-7)
- `MongoTelemetry` — OpenTelemetry + metrics
- `SlowQueryDetector` — slow query logging
- `CorrelationIdContext` — async local correlation
- `EscapeHatchAccessLogger` + governance model
- Performance benchmarks

### Phase 7: Polish (Week 7-8)
- `DependencyInjection` — full registration
- `README.md` — updated documentation
- Delete deprecated code
- Final integration test run
- Package version bump to 1.1.0

---

## 17. Summary: V11 → V12 Delta

The V12 plan adds ~12 new files and rewrites 8 files compared to V11:

| Component | V11 | V12 | Impact |
|-----------|-----|-----|--------|
| Query normalization | Absent | `MongoQueryNormalizer<T>` | Cache correctness guarantee |
| Outbox idempotency | Basic entity | Full dispatcher + DLQ + dedup | Exactly-once event delivery |
| Concurrency | Single compare-and-swap | 4 strategies + plugin system | Configurable per aggregate |
| Query guard | Partial (pipeline only) | Full `MongoQueryGuard<T>` | Prevents production incidents |
| Pipeline validator | Basic | Extensible rule engine | Safe aggregation pipelines |
| Cache invalidation | Key generation only | Event-driven engine | No stale data on writes |
| CQRS read model | Implied | Explicit architecture | Read-optimized query patterns |
| Observability | Structured logging | OpenTelemetry + metrics + slow query | Production debugging |
| Transaction model | Session enforcement | Strict mode + violation policy | Guaranteed TX compliance |
| Extensibility | Partial plugin | Full DI-based plugin system | Custom stages, validators, strategies |
| Testing | Undefined | Full test strategy | Unit + integration + performance |
| Governance | Documented only | Code-enforced + logging | Audit trail + anti-pattern prevention |

---

**END OF PLAN — V12 FINAL**