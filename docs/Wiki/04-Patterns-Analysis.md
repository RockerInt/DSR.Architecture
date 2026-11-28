# 04 — Patterns Analysis

Quality and consistency evaluation of each architectural pattern implemented in the framework.

---

## 1. Domain-Driven Design

### Where It Exists
- `Dsr.Architecture.Domain` — core tactical patterns

### What Is Implemented

| Tactical Pattern | Implementation | Quality |
|-----------------|---------------|---------|
| Entity | `Entity<TId>` with identity equality | Good |
| Aggregate Root | `AggregateRoot<TId>` with events + version | Good |
| Value Object | `ValueObject` with component equality | Good |
| Domain Event | `DomainEvent` record with metadata | Good |
| Domain Service | `IDomainService` marker interface | Minimal |
| Domain Policy | `IDomainPolicy<TInput, TResult>` | Good |
| Domain Exception | `DomainException` abstract base | Adequate |

### Consistency Assessment

**Strengths:**
- Clean separation — Domain has zero external dependencies
- `AggregateRoot` properly encapsulates event management and versioning
- `ValueObject` uses the canonical `GetEqualityComponents()` approach
- `DomainEvent` as a record enforces immutability

**Weaknesses:**
- `IDomainService` is a marker interface with no contract — it provides no value beyond documentation intent
- No `IAggregate` concept distinct from `IAggregateRoot` — the framework conflates persistence boundaries with aggregate boundaries
- `Enable` property on `IEntity` is a framework-imposed persistence concern (soft-delete) leaking into the domain model
- No factory pattern support for aggregate creation
- No domain event handler abstraction — only `IDomainEventDispatcher` exists, consumers must wire handlers themselves

### Verdict: **Solid foundation, some domain purity compromises**

---

## 2. CQRS

### Where It Exists
- `Dsr.Architecture.Application` — `ICommand<TResponse>` / `IQuery<TResponse>`

### Implementation Analysis

**Separation enforcement:**
- `TransactionBehavior` is constrained to `ICommand<TResponse>` — queries are never wrapped in UoW commits
- Both share the same validation, authorization, logging, and metrics pipeline

**Design:**
```
IUseCase<TResponse> : IRequest<TResponse>
  ├── ICommand<TResponse>   → triggers TransactionBehavior
  └── IQuery<TResponse>     → no transaction
```

### Consistency Assessment

**Strengths:**
- Type-system enforcement of command/query separation via generic constraints
- Transaction commitment is automatic for commands via pipeline — not manual
- `IIdempotentCommand` extends the command concept with replay protection

**Weaknesses:**
- `IUseCase<TResponse>` has a `dynamic? Request` property — this undermines the strong typing that CQRS intends
- Commands and queries share the same `IReadRepository` — no separate read model concept
- No explicit write-model / read-model separation at the persistence level
- The pattern is "lite CQRS" — command/query pipeline separation without distinct data stores

### Verdict: **Correct pipeline separation, but no true read-model/write-model split**

---

## 3. Specification Pattern

### Where It Exists
- `Dsr.Architecture.Domain.Specifications` — specification definitions
- Each persistence provider — specification evaluators

### Implementation Analysis

The specification pattern is the **most extensively implemented** pattern in the framework.

```mermaid
classDiagram
    class ISpecification~TId,TAggregate~ {
        +Criteria
        +Includes
        +OrderBy/OrderByDesc
        +Skip/Take
        +NoTracking
        +SplitQuery
        +SpecCardinality
        +Where()
        +AddInclude()
        +Paging()
        +And() / Or()
    }

    class IAnalyticsSpecification~TId,TAggregate~ {
        <<obsolete>>
        +GroupByExpression
        +Aggregations
        +HavingExpression
        +Projection
    }

    class IAggregationSpecification~TId,TAggregate,TResult~ {
        +ExecuteAsync()
    }

    class IGroupedAnalyticsSpecification~TId,TAggregate,TKey,TResult~ {
        +GroupByExpression
        +ResultProjection
    }

    ISpecification <|-- IAnalyticsSpecification
    ISpecification <.. IAggregationSpecification : uses criteria from
    ISpecification <.. IGroupedAnalyticsSpecification : uses criteria from
```

### Provider Translation

| Specification Feature | EF Core | MongoDB | Dapper |
|----------------------|---------|---------|--------|
| Where (criteria) | LINQ `Where()` | `Builders<T>.Filter.Where()` | SQL `WHERE` via expression visitor |
| Includes | `.Include()` / `.ThenInclude()` | N/A (embedded docs) | N/A |
| OrderBy | LINQ `OrderBy()` | `SortDefinition<T>` | SQL `ORDER BY` |
| Paging | LINQ `Skip().Take()` | MongoDB `Skip/Limit` | SQL `OFFSET/FETCH` or `LIMIT/OFFSET` |
| NoTracking | `.AsNoTracking()` | Ignored | Ignored |
| SplitQuery | `.AsSplitQuery()` | Ignored | Ignored |
| Composition (And/Or) | `ParameterRebinder` | Re-evaluates filter | Re-generates SQL |
| Scalar aggregations | `TypedAggregationDispatcher` | Aggregation pipeline | SQL aggregate functions |
| GroupBy | `AnalyticsQueryBuilder` | `PipelineBuilder` | SQL `GROUP BY` |

### Consistency Assessment

**Strengths:**
- Single specification definition works across three providers
- Expression composition via `ParameterRebinder` is EF-safe (no `Expression.Invoke`)
- Modern typed aggregation specs (`IAggregationSpecification`) eliminate reflection
- `SpecificationResultCardinality` enum allows caller to declare intent (First, Single, List, etc.)

**Weaknesses:**
- **EF leakage**: `NoTracking` and `SplitQuery` are EF-specific concerns in a domain abstraction
- **EF dependency in Domain.Specifications**: The package directly references `Microsoft.EntityFrameworkCore` for `SumAsync`, `AverageAsync`, etc. in aggregation specs
- Three levels of analytics APIs coexist: obsolete `IAnalyticsSpecification`, modern `IAggregationSpecification`, and `IGroupedAnalyticsSpecification` — confusing API surface
- Dapper's expression-to-SQL visitor supports only basic binary operators — complex expressions will fail silently or produce incorrect SQL

### Verdict: **Most sophisticated pattern implementation, but EF leakage is a design flaw**

---

## 4. Unit of Work

### Where It Exists
- `Persistence.Abstractions` — `IUnitOfWork`, `ITransactionalUnitOfWork`
- Each provider — concrete implementations

### Implementation Analysis

| Provider | UoW Implementation | Transaction Model |
|----------|-------------------|-------------------|
| EF Core | `UnitOfWork<TContext>` + `MultiContextUnitOfWork` | DbContext.SaveChanges / Shared IDbTransaction |
| MongoDB | `UnitOfWork<TContext>` / `MongoUnitOfWork<TContext>` | Session-based with explicit Begin/Commit/Rollback |
| Dapper | `UnitOfWork<TContext>` | IDbTransaction with explicit Begin/Commit/Rollback |

**Multi-context (EF):** `MultiContextUnitOfWork` shares a single `IDbTransaction` across multiple `DbContext` instances via `UseTransactionAsync`.

### Consistency Assessment

**Strengths:**
- Abstraction is simple and correct — `SaveChangesAsync()` is universal
- `ITransactionalUnitOfWork.ExecuteInTransactionAsync()` provides a convenient wrapper
- Multi-context support in EF is production-aware (execution strategy, rollback)

**Weaknesses:**
- MongoDB's `SaveChangesAsync()` returns 1/0 as a status indicator but **does not commit** — this violates the abstraction's documented contract ("commits all changes in single atomic transaction")
- The `IUnitOfWork` in Persistence.Abstractions vs provider-specific `IUnitOfWork<TContext>` vs `IMongoUnitOfWork` creates a confusing hierarchy
- Dapper's UoW is synchronous internally (wrapping `context.Commit()`) despite the async interface

### Verdict: **Correct at EF level, semantic mismatch in MongoDB implementation**

---

## 5. Repository Pattern

### Where It Exists
- `Persistence.Abstractions` — contracts
- Three providers — implementations

### Implementation Analysis

All three providers implement the same `IReadRepository` / `IWriteRepository` interfaces:

| Feature | EF Core | MongoDB | Dapper |
|---------|---------|---------|--------|
| Compiled queries | Yes (shape-based cache) | No | No |
| Projection | Server-side via EF | Server-side via $project | **In-memory** after fetch |
| Concurrency | Via DbContext tracking | Explicit version check | Not implemented |
| Resilience | Circuit breaker | Polly composite policy | None |
| Sync methods | Sync-over-async | Sync-over-async | Sync-over-async |

### Consistency Assessment

**Strengths:**
- Interface compliance is consistent — all three providers implement the full contract
- `Result<T>` wrapping is consistent across providers
- Error handling patterns are similar (TryCatch + logging)

**Weaknesses:**
- **Sync-over-async everywhere** — all sync methods block on async internally, which can cause deadlocks in certain hosting environments
- Dapper projection is done in-memory, not at the SQL level — significant performance difference vs EF/Mongo
- No concurrency support in Dapper — unlike MongoDB's explicit `IConcurrencyStrategy`
- EF repository delegates to `ICompiledSpecificationExecutor` which is unique to EF — the abstraction masks very different execution strategies

### Verdict: **Interface consistency is strong, but implementation quality varies significantly**

---

## 6. Feature Flags

### Where They Exist
- `Persistence.EntityFramework/Observability/PersistenceFeatureFlags.cs`

### Implementation Analysis

```csharp
public class PersistenceFeatureFlags
{
    public bool UseBoundedCache { get; set; }
    public bool EnableCanonicalCacheKeys { get; set; }
    public bool UseNewSpecificationEvaluator { get; set; }
    public bool EnforceSpecCardinality { get; set; }
    public bool ShadowModeEnabled { get; set; }
    public double ShadowSampleRate { get; set; }
    public bool EnableValidationMode { get; set; }
    public bool FailOnValidationMismatch { get; set; }
}
```

### Consistency Assessment

**Strengths:**
- Feature flags enable safe, gradual migration of critical query infrastructure
- Shadow mode with sampling is a production-grade migration strategy
- Validation mode with mismatch detection is excellent for correctness verification

**Weaknesses:**
- Feature flags exist only in the EF provider — no framework-wide feature flag abstraction
- Flags are POCO properties — no runtime toggle mechanism, no flag management UI
- `EnableCanonicalCacheKeys` is documented as "CRITICAL: changes all keys" but has no migration path guidance

### Verdict: **EF-specific, well-designed for its purpose, but not a general feature flag system**

---

## 7. Caching Strategies

### Where They Exist
- `Dsr.Architecture.Infrastructure.Caching` — comprehensive caching library

### Implementation Analysis

```mermaid
graph TD
    APP["Application Code"] --> COORD["MultiLayerCacheCoordinator"]
    COORD --> L1["L1: MemoryCacheService"]
    COORD --> L2["L2: RedisCacheService"]
    COORD --> RES["Resilience Pipeline"]
    RES --> CB["Circuit Breaker"]
    RES --> RT["Retry"]
    RES --> FB["Fallback"]
    COORD --> WARM["Cache Warmer"]
    COORD --> INV["Invalidation Bus"]
    INV --> REDIS["Redis Pub/Sub"]
```

**Cache profiles:** ShortLived (5min), Aggressive (1hr), Analytics (30min), NoCache, MemoryOnly, DistributedOnly

### Consistency Assessment

**Strengths:**
- Multi-layer coordination (L1 memory → L2 Redis) with L1 repopulation
- Version-based keys enable safe deployments
- Resilience pipeline is composable (circuit breaker + retry + fallback)
- `CachedReadRepositoryDecorator` is a clean decorator pattern
- Health checks and OpenTelemetry metrics are built-in

**Weaknesses:**
- The caching project depends on `Application` — this couples it to the application layer when it should be a standalone infrastructure concern
- `ICacheService` is defined in both `Application/Abstractions/` and `Infrastructure.Caching/Abstractions/` — interface duplication
- Cache warming uses a custom scheduling mechanism rather than leveraging the existing `BackgroundService` pattern consistently

### Verdict: **Production-grade caching with minor coupling issues**

---

## Pattern Consistency Matrix

| Pattern | Design Quality | Implementation Quality | Cross-Provider Consistency | Overall |
|---------|---------------|----------------------|---------------------------|---------|
| DDD | Good | Good | N/A | **B+** |
| CQRS | Good | Good | N/A | **B** |
| Specification | Excellent | Very Good | Good | **A-** |
| Unit of Work | Good | Mixed | Poor (Mongo semantics differ) | **B-** |
| Repository | Good | Mixed | Fair (feature disparity) | **B** |
| Feature Flags | N/A | EF-only | N/A | **C+** |
| Caching | Very Good | Very Good | N/A | **A-** |
