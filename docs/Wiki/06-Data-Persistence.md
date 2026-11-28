# 06 — Data & Persistence Strategy

## Multi-Persistence Architecture

The framework provides a single set of repository contracts with three concrete implementations:

```mermaid
graph TD
    subgraph "Contracts"
        IR["IReadRepository<TId, TAggregate>"]
        IW["IWriteRepository<TId, TAggregate>"]
        IU["IUnitOfWork"]
        ITU["ITransactionalUnitOfWork"]
    end

    subgraph "EF Core"
        EFR["ReadEFRepository"]
        EFW["WriteEFRepository"]
        EFU["UnitOfWork<TContext>"]
        EFMU["MultiContextUnitOfWork"]
    end

    subgraph "MongoDB"
        MGR["MongoReadRepository"]
        MGW["MongoWriteRepository"]
        MGU["MongoUnitOfWork"]
    end

    subgraph "Dapper"
        DPR["DapperReadRepository"]
        DPW["DapperWriteRepository"]
        DPU["UnitOfWork<TContext>"]
    end

    IR --> EFR
    IR --> MGR
    IR --> DPR
    IW --> EFW
    IW --> MGW
    IW --> DPW
    IU --> EFU
    IU --> MGU
    IU --> DPU
    ITU --> EFMU
```

---

## EF Core Provider

### Compiled Query Engine

The EF Core provider's headline feature is a shape-based compiled query cache that automatically decides whether to compile or use dynamic LINQ.

**Expression Fingerprinting:** `ExpressionFingerprintVisitor` normalizes expression trees by replacing parameters with `p0`, `p1`, ... and constants with `__C{index}_{type}__` placeholders. This ensures structurally identical queries (differing only in constant values) share the same compiled query.

```
x => x.Price > 100 && x.Status == "Active"
x => x.Price > 50  && x.Status == "Pending"
→ Same fingerprint: p0.Price > __C0_Int32__ && p0.Status == __C1_String__
```

**Cache topology:**
- Default: unbounded `ConcurrentDictionary`
- Optional: bounded `IMemoryCache` with 30min absolute / 10min sliding expiration
- Cache key includes: aggregate type, specification type, query kind, tracking state, fingerprint version

**Complexity analysis:** Scoring system determines compiled vs dynamic execution. Simple queries (score ≤ 6) are compiled. Complex queries (analytics, many includes, group by) remain dynamic.

### Shadow Migration Mode

For safely migrating from the legacy query pipeline to the new `SpecificationEvaluator`:

```mermaid
sequenceDiagram
    participant Caller
    participant Shadow as ShadowSpecificationExecutor
    participant Old as AutoCompiledExecutor (primary)
    participant New as SpecificationEvaluator (candidate)
    participant Channel as ShadowExecutionChannel
    participant Compare as CollectionComparer

    Caller->>Shadow: ExecuteListAsync(spec)
    Shadow->>Old: ExecuteListAsync(spec)
    Old-->>Shadow: primary result

    alt Sampled (ShadowSampleRate)
        Shadow->>Channel: Enqueue shadow work
        Channel->>New: ExecuteListAsync(spec, isolated DbContext)
        New-->>Channel: candidate result
        Channel->>Compare: AreEqual(primary, candidate)
        alt Mismatch
            Compare-->>Channel: Log warning with details
        end
    end

    Shadow-->>Caller: primary result (always)
```

**Key design decisions:**
- Bounded channel (capacity 64) with `DropOldest` backpressure — shadow work never blocks the primary path
- Max 4 concurrent shadow workers via semaphore
- Isolated `DbContext` per shadow execution — no cross-contamination
- Deep structural comparison with floating-point tolerance (1e-9 double, 1e-6 float)
- `MaxDeepCompareElements` guard (5,000) prevents LOH pressure

### Circuit Breaker

```mermaid
stateDiagram-v2
    [*] --> Closed
    Closed --> Open : failures >= threshold (5) within window (60s)
    Open --> HalfOpen : after openDuration (30s)
    HalfOpen --> Closed : success
    HalfOpen --> Open : failure
    Open --> Open : CircuitOpenException (fail-fast)
```

**Design:**
- Only transient faults count (`DbException`, `TaskCanceledException`)
- Specification bugs (`InvalidOperationException`) are re-thrown immediately, not counted
- Monotonic clock via `Stopwatch.GetTimestamp()` — immune to system clock adjustments
- Observable gauge: `persistence.circuit_breaker.state`

### Multi-Context Unit of Work

For applications using multiple `DbContext` instances:

```csharp
services.AddMultiContextUnitOfWork();
services.AddTrackedDbContext<OrdersDbContext>(options => ...);
services.AddTrackedDbContext<InventoryDbContext>(options => ...);
```

Transaction sharing: first context opens the transaction, subsequent contexts use `UseTransactionAsync(dbTransaction)`. All contexts save in sequence. Rollback on any failure.

### Abstraction Quality Assessment

**Strengths:**
- Compiled query engine is production-grade — fingerprinting, complexity analysis, cache management
- Shadow mode is a textbook safe migration strategy
- Circuit breaker prevents cascade failures
- Validation mode allows correctness verification before full migration

**Weaknesses:**
- `ICompiledSpecificationExecutor` is an EF-specific abstraction that doesn't exist in other providers — the repository hides this but the execution characteristics differ dramatically
- Sync-over-async in read repository can cause deadlocks in ASP.NET synchronization contexts
- `AnalyticsQueryBuilder` uses reflection for GroupBy dispatch (cached `MethodInfo` but still reflection-based)

---

## MongoDB Provider

### Connection Management

Static `ConcurrentDictionary<string, IMongoClient>` caches one client per connection string. This prevents the "one client per scope" anti-pattern that causes connection pool exhaustion.

### Session & Transaction Model

```mermaid
sequenceDiagram
    participant App
    participant UoW as MongoUnitOfWork
    participant Ctx as MongoDbContext
    participant Driver as MongoDB Driver

    App->>UoW: BeginTransactionAsync()
    UoW->>Ctx: StartSessionAsync()
    Ctx->>Driver: StartSessionAsync()
    Driver-->>Ctx: IClientSessionHandle
    Ctx->>Ctx: session.StartTransaction()

    App->>UoW: (operations via repository)
    Note over App,Driver: All reads/writes pass session handle

    App->>UoW: CommitAsync()
    UoW->>Ctx: CommitTransactionAsync()
    Ctx->>Driver: session.CommitTransactionAsync()
```

**Key: Session ownership** — all session state lives in `MongoDbContext`. The UoW delegates to the context, never holds its own session reference.

### Optimistic Concurrency

```csharp
// Write filter includes version
var filter = Builders<T>.Filter.And(
    Builders<T>.Filter.Eq(e => e.Id, entity.Id),
    Builders<T>.Filter.Eq(e => e.Version, entity.Version)
);
// If MatchedCount == 0 → version conflict → IConcurrencyStrategy
```

Default strategy: `FailFastConcurrencyStrategy` throws `ConcurrencyConflictException`.

### Resilience

Polly composite policy (correct layering order):
```
Retry (3 attempts, exponential backoff)
  └─ Circuit Breaker (5 failures, 30s break)
      └─ Timeout (30s per attempt)
```

**Write conflicts (code 112)** excluded from retry — inside transactions, retry would fail because the transaction is already aborted.

### Outbox Pattern

Built-in outbox dispatcher as `BackgroundService`:
- Polls for pending `OutboxMessage` documents at configurable interval
- Exponential backoff with max retry attempts
- Dead-letter queue for failed messages
- Scoped processing (new DI scope per batch)

### Abstraction Quality Assessment

**Strengths:**
- Session propagation is thorough — all reads/writes enlist in active transactions
- Connection pooling is correctly handled at the static level
- Concurrency strategy is pluggable via interface
- Outbox pattern is a significant value-add over other providers

**Weaknesses:**
- `MongoEntity<TId>` introduces a separate entity hierarchy alongside `Entity<TId>` — consumers must choose one
- `SaveChangesAsync()` semantics differ from EF — returns 1/0 status without committing
- BSON configuration uses a global static singleton — affects all MongoDB clients in the process

---

## Dapper Provider

### SQL Generation

The Dapper provider generates SQL from specifications:

```mermaid
graph LR
    SPEC["ISpecification"] --> EVAL["DapperSpecificationEvaluator"]
    EVAL --> SB["SqlBuilder"]
    SB --> SELECT["SELECT *"]
    SB --> FROM["FROM [TableName]"]
    SB --> WHERE["WHERE (expression → SQL)"]
    SB --> ORDER["ORDER BY"]
    SB --> PAGING["OFFSET/FETCH or LIMIT/OFFSET"]

    EVAL --> EV["SqlExpressionVisitor"]
    EV --> PARAMS["DynamicParameters"]
```

**Multi-provider SQL:**
- SQL Server: `[Brackets]`, `OFFSET ... ROWS FETCH NEXT ... ROWS ONLY`
- PostgreSQL/SQLite/MySQL: `"Quotes"`, `LIMIT ... OFFSET ...`

### Table Name Resolution

Uses `[Table(name, schema)]` attribute or falls back to type name. Schema-qualified for SQL Server.

### Limitations

| Feature | Status |
|---------|--------|
| Expression-to-SQL | Basic binary operators only |
| Projections | In-memory (full row fetch + LINQ Select) |
| Concurrency | Not implemented |
| Resilience | Not implemented |
| Includes | Not applicable (no ORM navigation) |
| Analytics | SQL GROUP BY with aggregate functions |
| Compiled queries | Not applicable |

### Abstraction Quality Assessment

**Strengths:**
- Multi-provider SQL generation is useful
- Simple, predictable execution — no magic
- `TableAttribute` for explicit table mapping

**Weaknesses:**
- Expression-to-SQL supports only basic operators — method calls (`Contains`, `StartsWith`), null comparisons, and complex expressions will fail
- In-memory projection defeats the purpose of using Dapper for performance
- No resilience means consumers must add their own
- `SqlStatementBuilder` uses reflection on every operation — no compiled accessors

---

## Cross-Provider Comparison

| Capability | EF Core | MongoDB | Dapper |
|-----------|---------|---------|--------|
| **Query optimization** | Compiled query cache, complexity analysis | None (driver optimization) | None |
| **Safe migration** | Shadow mode, validation mode | None | None |
| **Resilience** | Circuit breaker | Polly (retry + CB + timeout) | None |
| **Concurrency** | DbContext tracking | Explicit version check + strategy | None |
| **Transactions** | DbContext + multi-context | Session-based | IDbTransaction |
| **Observability** | Metrics, logging, telemetry | Polly metrics | Basic logging |
| **Outbox** | None | Built-in dispatcher | None |
| **Maturity** | Production-grade | Production-ready | Alpha |

---

## Infrastructure Leakage Analysis

| Leak | Severity | Description |
|------|----------|-------------|
| `NoTracking` in ISpecification | Medium | EF-specific concern in domain abstraction |
| `SplitQuery` in ISpecification | Medium | EF-specific concern in domain abstraction |
| EF Core dependency in Domain.Specifications | High | Aggregation specs directly call EF extension methods |
| `MongoEntity<TId>` parallel hierarchy | Medium | Forces consumers to choose between Entity and MongoEntity |
| `[BsonCollection]` attribute | Low | MongoDB-specific but appropriately in Mongo project |
| `[Table]` attribute | Low | Dapper-specific but appropriately in Dapper project |
