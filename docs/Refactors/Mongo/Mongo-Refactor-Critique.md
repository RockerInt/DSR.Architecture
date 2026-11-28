# Mongo Persistence Layer — Second Pass: Deep Critique & Hardening

**Role:** Principal Software Architect (Staff+ Review)
**Date:** 2026-04-07
**Reviewed Artifact:** `docs/Mongo-Refactor-Plan2.md`
**Verdict:** **APPROVED WITH MANDATORY CORRECTIONS** — 12 issues found, 3 critical

---

# 1. CRITICAL REVIEW OF THE PROPOSED DESIGN

## 1.1 Specification Boundary — Mostly Correct, But Too Permissive

**What's right:** Limiting `ISpecification` to Criteria + Skip + Take + OrderBy is the correct call. Stripping `IAnalyticsSpecification` out is necessary.

**What's wrong:**
- The plan still references `ISpecification<ObjectId, T>` in **every** repository method. This couples the entire infrastructure layer to `ObjectId`. If a consumer uses `Guid` or `string` IDs, the repository is useless. This is a **breaking design flaw**.
- The fallback path (`BuildQueryFromSpecification`) silently drops `OrderBy` expressions that aren't first-class. If someone calls `spec.OrderBy(x => x.Field)`, the plan's implementation only builds `SortDefinition` for single-orderby — but the existing `Specification` class supports `OrderBy` AND `OrderByDescending` together (ThenBy). The plan says "ThenBy / multi-sort: No" but the domain spec supports it. **This is a silent truncation bug.**

**Fix:** Specification must either (a) throw on unsupported features (`ThenBy`, `Select`) with a clear message, OR (b) use Mongo's `SortDefinition` builder directly from the expression tree, iterating ALL order expressions.

## 1.2 IMongoQuery<T> — The Cursor Skip/Limit Bug (CRITICAL)

The plan's `ListAsync(IMongoQuery<T>)` implementation (lines 420-451) has a **hidden correctness bug**:

```csharp
// Plan applies skip/limit via FindOptions:
findOptions.Skip = query.Skip.Value;
findOptions.Limit = query.Limit.Value;
```

But then the plan's OTHER version (lines 432-448) implements a **manual skip/limit in the cursor loop** — iterating and skipping documents one-by-one AFTER the Find. This means:

1. If the plan uses `FindOptions.Skip/Limit`, the manual cursor loop skip is dead code.
2. If the plan uses the cursor-loop skip (to avoid the `FindOptions.Limit` cursor behavior), **`$skip` in MongoDB without a covering index is O(N)** — it loads and skips N documents server-side.

**The real issue:** `FindOptions.Limit` works fine. But `FindOptions.Skip` combined with `Limit` is correct ONLY if you don't also implement manual skip in the cursor. The plan has **both** in different code sections, which is contradictory.

**Fix:** Use server-side skip/limit via `FindOptions`. Delete the manual cursor skip loop entirely. If you need memory-safe streaming with skip/limit, use `$skip/$limit` aggregation stages — not Find.

## 1.3 NoCursorTimeout = true Is a Cursor Leak (CRITICAL)

Every `FindOptions` in the plan sets `NoCursorTimeout = true`. This tells the MongoDB server to **never kill this cursor**. If the client crashes, reconnects, or the consumer forgets to dispose — that cursor sits on the server holding a read lock position and memory **forever** (until server restart).

In production, under load, this is how you exhaust cursor slots on a mongod instance. MongoDB default cursor timeout (10 minutes) exists for a reason.

**Fix:** Set `NoCursorTimeout = false`. For streaming, use `IAsyncEnumerable` with `using` on the cursor (already there). For batch reads, let the cursor timeout normally. If you genuinely need long-lived cursors, make this an opt-in flag — not the default.

## 1.4 IMongoAggregation<T> — BsonDocument Stages Are Unsafe

Returning `IEnumerable<BsonDocument>` from `AggregateAsync` is correct for raw power — but it forces consumers to deal with `BsonDocument` parsing for every single aggregation. This is error-prone at the call site:

```csharp
var result = await repo.AggregateAsync(aggregation);
// Now what? result is IEnumerable<BsonDocument>
// Every consumer manually deserializes:
var sum = doc["totalSales"].ToDecimal();
```

**The plan is missing:** A typed `AggregateAsync<TResult>(...)` overload that lets the driver's serializer handle the result mapping. The C# Mongo driver supports `Aggregate<TResult>()` with LINQ3 serialization. Denying this to all consumers is over-correcting for the broken `AnalyticsSpecification`.

**Fix:** Keep `AggregateAsync(IEnumerable<BsonDocument>)` for raw/unknown shapes. Add `AggregateAsync<TResult>(IMongoAggregation<T>)` for known result types. The pipeline stays as `IReadOnlyList<BsonDocument>` — the result type is what changes.

## 1.5 IMongoAggregation<T> Interface — Missing Type Safety Layer

The plan's `IMongoAggregation<T>` has `IReadOnlyList<BsonDocument> Pipeline`. This means **anyone can hand-write BSON** — which is fine — but there's no way to ensure the pipeline stages are valid. A typo like `$grop` instead of `$group` won't be caught until runtime.

This is acceptable (Mongo's driver has the same property) but MUST be documented. The `MongoAggregationBuilder` should be the primary entry point, with raw BSON as an escape hatch — not the other way around.

## 1.6 UnitOfWork — Transaction Reuse After Rollback Is Broken

In the plan's `MongoUnitOfWork.ExecuteInTransactionAsync<TResult>` (lines 1441-1457):

```csharp
await BeginTransactionAsync(ct);
try {
    var result = await operation(ct);
    await CommitAsync(ct);
    return result;
}
catch {
    await RollbackAsync(ct);
    throw;
}
```

After `RollbackAsync`, `_session` is set to `null` and disposed. If the DI container tries to resolve the same scoped `IMongoUnitOfWork` again **in the same request** for a second transaction, it will create a new session. But any repository that already resolved `Session` during the first operation will have a **disposed handle reference**.

This is actually fine because repositories read `_unitOfWork.Session` on each call (not caching it). But the plan doesn't document this contract clearly. Repositories MUST NOT cache session handles.

**Verdict:** Implementation is correct by accident, but the design isn't resilient to future modifications. Add documentation comment on `IMongoUnitOfWork.Session` stating: "Re-resolve on each repository call. Do not cache."

Actually, re-reading the implementation more carefully: repositories check `Session?.IsInTransaction` on each call. After rollback, Session is null. A second operation in the same request scope would execute **without session context**, which is actually the correct fail-safe behavior. No fix needed — just documentation.

## 1.7 UnitOfWork — ExecuteInTransactionAsync Has NO Retry Logic

MongoDB transactions can fail due to **transient errors** (write conflicts, primary step-down, network blips). The plan's `ExecuteInTransactionAsync` does a single attempt. If the commit fails mid-flight, it rolls back and throws. No retry.

MongoDB's official recommendation: retry transactions on `TransientTransactionError` and `UnknownTransactionCommitResult`.

**Fix:** Either:
a) Use `client.WithSession()` which has built-in retry semantics, OR
b) Implement a manual retry loop (up to 3 attempts) for transient errors.

This is not optional for production at scale. Without it, you'll get random transaction failures under concurrent load.

## 1.8 DI Registration — Collection Per Type Is Wrong

The plan registers `IMongoCollection<T>` as a singleton for a single `T` (the first registration wins). If someone registers the same type twice for different collections:

```csharp
services.AddMongoPersistence<Order>(...);
services.AddMongoPersistence<Order>(...); // same type!
```

The second registration will overwrite the first singleton, or worse, the first registration's singleton will be reused for both.

**Fix:** Collections should not be registered as singletons by type. Instead, use a factory pattern or named collections. Better: don't register `IMongoCollection<T>` at all. Let `MongoDbContext` or a collection factory create it. Only register `MongoClient` as singleton.

## 1.9 ObjectId Hardcoded Everywhere

The plan hardcodes `ObjectId` in:
- `IMongoReadRepository<T>` → `GetByIdAsync(ObjectId id, ...)`
- `IMongoWriteRepository<T>` → `UpdateOneAsync(ObjectId id, ...)` and `DeleteOneAsync(ObjectId id, ...)`
- `ISpecification<ObjectId, T>` everywhere

This makes the entire persistence layer **ObjectId-only**. Consumers with `Guid` or `string` IDs cannot use these repositories. The plan acknowledges this ("TId defaults to ObjectId for simplicity") but this is a **real limitation**, not a design simplification.

**Fix:** Either:
- Make `IMongoReadRepository<T, TId>` and `IMongoWriteRepository<T, TId>` generic over TId.
- OR document clearly that this package is ObjectId-only and create a separate generic variant.

## 1.10 MongoSerializationConfigurator — Thread Race + Mutates Globals

The double-checked lock pattern in `MongoSerializationConfigurator` is correct. But `ConventionRegistry.Register` with `_ => true` matches **every type globally, including types from other libraries**. This will silently camelCase fields in ALL serializers, even for other Mongo clients or libraries that share the static BsonSerializer.

**Fix:** Use a predicate that only matches types from the consumer's assembly or marked with an attribute. Or better: configure serialization per-collection in `MongoClientSettings` instead of globally.

## 1.11 Missing Projection Type Safety

The plan's first pass (section 5.1) had:
```csharp
Task<Result<IEnumerable<TProjected>>> ListAsync<TProjected>(
    IMongoQuery<TAggregate> query,
    Expression<Func<TAggregate, TProjected>> projection, ...);
```

But the **final contract** (section 11.7) dropped this overload entirely. Now there's no way to project to a DTO/ReadModel.

**Fix:** Restore the typed projection overload on `IMongoReadRepository<T>`.

## 1.12 Session Handling — Missing TransactionOptions and ReadConcern

The plan's `BeginTransactionAsync` calls `_session.StartTransaction()` with no options. This means default `ReadConcern.Local` and `WriteConcern.Acknowledged`. For production:

- `ReadConcern` should be configurable (majority for replica sets).
- `WriteConcern` should be configurable (majority for durability).
- `ReadPreference` should be configurable (primary by default, but secondary for read-heavy workloads).

These should be configurable via `MongoDbContextOptions` or `BeginTransactionAsync` overloads.

---

# 2. DESIGN CORRECTIONS (MANDATORY)

## 2.1 Specification Boundary — Final Ruling

| Feature | Allowed? | Mechanism |
|---------|:--------:|-----------|
| `Criteria` (Expression) | YES | `Builders<T>.Filter.Where()` |
| `Skip` / `Take` | YES | Direct |
| `OrderBy` (first) | YES | `SortDefinition<T>` |
| `OrderByDescending` (first) | YES | `SortDefinition<T>` |
| `ThenBy` / multi-sort | **THROWS** | `NotSupportedException("Use IMongoQuery<T> for multi-column sorts")` |
| `Select` / Projection | **THROWS** | `NotSupportedException("Use IMongoQuery<T> with Projection")` |
| `GroupBy` / Aggregation | **THROWS** | `NotSupportedException("Use IMongoAggregation<T>")` |
| `Having` | **THROWS** | `NotSupportedException` |
| `AnalyticsSpecification` | **THROWS** | `NotSupportedException` |

**Rationale:** Fail fast. No silent truncation. If a feature doesn't work, throw with a clear message pointing to the correct alternative.

## 2.2 Query Model Strategy — **Hybrid: FilterDefinition<T> + Expression Support**

**Decision: Option C — Both (Hybrid)**

`IMongoQuery<T>` uses `FilterDefinition<T>`, `SortDefinition<T>`, `ProjectionDefinition<T>` (Mongo-native types) because:

- They're what the driver actually accepts — no translation needed.
- They're serializable and composable.
- They work with Mongo's LINQ3 provider behind the scenes.

But we also provide **extension methods** that accept `Expression<Func<T, bool>>` and convert to `FilterDefinition<T>` via `Builders<T>.Filter.Where()`. This gives consumers the type safety of lambdas with the correctness of native types.

```csharp
// Extension helper:
public static IMongoQuery<T> Where<T>(
    this IMongoQuery<T> query, Expression<Func<T, bool>> predicate) =>
    MongoQuery<T>.Create(Builders<T>.Filter.Where(predicate), query);
```

**Tradeoff accepted:** Still using expressions, but only at the boundary. They're immediately converted to `FilterDefinition` — no expression trees stored, parsed, or translated later.

## 2.3 Aggregation Strategy — Final

**Decision: Typed pipelines with BsonDocument stages + typed result deserialization**

1. **Pipeline definition:** `IReadOnlyList<BsonDocument>` (raw BSON document per stage) — this is what Mongo expects anyway.
2. **Building pipelines:** Provide `MongoAggregationBuilder<T>` (fluent builder) as the primary mechanism. Raw BSON as escape hatch.
3. **Result types:** Two overloads:
   - `AggregateAsync(IEnumerable<BsonDocument> ...)` — for raw/unknown shapes.
   - `AggregateAsync<TResult>(IMongoAggregation<T> ...)` — for known result types, let the driver deserialize.

**What we DON'T do:**
- No `$group` expression translation from LINQ.
- No `$project` from anonymous types.
- No fake `$having`.

**Fluent builder interface:**

```csharp
public sealed class MongoAggregationBuilder<T>
    where T : class
{
    private readonly List<BsonDocument> _pipeline = [];

    public IReadOnlyList<BsonDocument> Pipeline => _pipeline;

    public MongoAggregationBuilder<T> Match(FilterDefinition<T> filter);
    public MongoAggregationBuilder<T> Match(Expression<Func<T, bool>> predicate);
    public MongoAggregationBuilder<T> Group(BsonDocument groupSpec);
    public MongoAggregationBuilder<T> Sort(BsonDocument sortSpec);
    public MongoAggregationBuilder<T> Project(BsonDocument projSpec);
    public MongoAggregationBuilder<T> Unwind(string field);
    public MongoAggregationBuilder<T> Limit(int limit);
    public MongoAggregationBuilder<T> Skip(int skip);
    public MongoAggregationBuilder<T> Lookup(string from, string localField, string foreignField, string asField);
}
```

Note: Each stage returns the builder (fluent), but the class is `sealed` — no inheritance, no surprises.

## 2.4 Transaction Model — With Retry

```
MongoUnitOfWork lifecycle (scoped):
  ┌── HTTP request starts
  ├── IMongoUnitOfWork resolved (session = null)
  │
  ├── Consumer calls ExecuteInTransactionAsync:
  │   ├── StartSessionAsync
  │   ├── StartTransaction with configured options
  │   ├── Consumer operations (all check Session on each call)
  │   ├── CommitTransactionAsync (with retry for transient errors)
  │   │   └── TransientTransactionError → Abort + retry (max 3)
  │   │   └── UnknownTransactionCommitResult → retry commit (max 3)
  │   └── Dispose session
  │
  ├── Consumer calls RollbackAsync:
  │   ├── AbortTransactionAsync (no retry — abort is best-effort)
  │   └── Dispose session
  │
  └── HTTP request ends → Dispose called (aborts if still in transaction)
```

**Key behaviors:**

- `BeginTransactionAsync` is safe to call multiple times (idempotent — no-op if already in transaction).
- `ExecuteInTransactionAsync` wraps begin/commit/rollback and handles retry for transient errors.
- `CommitAsync` retries on `TransientTransactionError` label (max 3 attempts).
- After rollback or dispose, the UoW is **dead** — cannot start another transaction. Force a new scope.
- Repositories always read `unitOfWork.Session` fresh — never cache it.
- When no transaction is active, repositories execute outside transactions (default Mongo behavior: each write is its own transaction with default WriteConcern).

## 2.5 Update Strategy — Explicit, No Change Tracking

**Decision: No change tracking. All updates are explicit.**

MongoDB has no server-side change tracking like EF Core. Attempting to add it adds complexity with marginal benefit. The plan's approach is correct:

- `UpdateOneAsync(id, UpdateDefinition<T>)` — caller specifies explicit `$set`, `$inc`, `$unset` operations. This is the **primary** update path.
- `ReplaceOneAsync(document)` — full document replacement. Opt-in, documented as destructive to unset fields.
- No `SaveOrUpdate` or `Upsert` by default. If upsert is needed, the `UpdateDefinition` can include upsert options.

**Tradeoff:** Consumers must write more code for simple updates (`Builders<T>.Update.Set(x => x.Name, "Joe")`). This is the price of correctness in MongoDB. Accept it.

## 2.6 Read Model Support (CQRS)

**Decision: `IMongoReadRepository<T>` IS the read model repository. T does NOT need to be an aggregate root.**

The current implementation constrains `TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>`. This is wrong for CQRS. Read models are often:
- DTOs that don't inherit from `AggregateRoot`
- Denormalized views with different fields than the aggregate
- Projections with no ID field matching the aggregate's ID

**Fix:**
- `IMongoReadRepository<T>` WHERE `T : class` — no inheritance constraint. Any CLR type works.
- `IMongoWriteRepository<T>` WHERE `T : class, IMongoEntity<TId>` — writes should be typed entities.
- This allows read repositories to work with arbitrary DTOs while write repositories maintain type safety.

**Collection naming:** Use `[BsonCollection]` attribute. If absent, use `typeof(T).Name`. For read models, the attribute should be mandatory to avoid ambiguity.

**Projections:** The `ListAsync<TProjected>(query, projection)` overload uses Mongo's LINQ3 to execute `.Find(filter).Project(projection)` server-side. This is correct and type-safe.

---

# 3. FINAL ARCHITECTURE (REVISED)

```
Dsr.Architecture.Infrastructure.Persistence.Mongo/
│
├── Core/
│   ├── MongoDbContext.cs                  # Collection access helper, database commands
│   └── MongoDbContextOptions.cs           # ConnectionString, Database, OperationTimeout,
│   │                                      # TransactionOptions (ReadConcern, WriteConcern)
│
├── Serialization/
│   └── MongoSerializationConfigurator.cs  # One-time, per-assembly BSON config
│
├── Abstractions/
│   ├── IMongoQuery.cs                     # FilterDefinition + Sort + Projection + Paging
│   └── IMongoAggregation.cs               # IReadOnlyList<BsonDocument> pipeline stages
│
├── Builders/
│   └── MongoAggregationBuilder.cs         # Fluent builder (sealed) — Match, Group, Sort, etc.
│                                          # NOTE: IMongoQueryExtensions is DELETED.
│                                          # Query building is direct via MongoQuery<T> factory.
│
├── Models/
│   ├── MongoQuery.cs                      # Concrete IMongoQuery<T> implementation (sealed)
│   └── MongoAggregation.cs                # Concrete IMongoAggregation<T> adapter (sealed)
│
├── Repositories/
│   ├── IMongoReadRepository.cs            # Read contract — T : class
│   ├── MongoReadRepository.cs             # Read implementation
│   ├── IMongoWriteRepository.cs           # Write contract — T : class
│   └── MongoWriteRepository.cs            # Write implementation (session-aware)
│
├── UnitOfWork/
│   ├── IMongoUnitOfWork.cs                # Transaction contract
│   └── MongoUnitOfWork.cs                 # Transaction implementation (with retry)
│
├── Attributes/
│   └── BsonCollectionAttribute.cs         # Custom collection naming
│
├── DependencyInjection.cs                 # Registration entry point
└── README.md                              # Updated documentation
```

### Changes from the Plan

| Aspect | Plan | Revised |
|--------|------|---------|
| `IMongoQueryExtensions.cs` | Yes (helper) | **DELETED** — redundant, use `MongoQuery<T>.Create()` directly |
| `MongoEntity.cs` | Yes | **KEPT** but only for convenience; not required by repositories |
| `Entities/` folder | Yes | **DELETED** — entities belong in Domain layer, not infra |
| Generic TId support | None (ObjectId only) | `IMongoReadRepository<T>` (no ID constraint), `IMongoWriteRepository<T>` (IMongoEntity) |
| `AggregateAsync<TResult>` | Missing | **ADDED** — typed result deserialization |
| Retry logic | Missing | **ADDED** — transient transaction error handling |
| TransactionOptions | Missing | **ADDED** — `MongoDbContextOptions.Transaction` |
| `NoCursorTimeout = true` | Default | **REMOVED** — let Mongo manage cursor lifecycle |
| Projection overload | In draft, dropped in final | **RESTORED** — `ListAsync<TProjected>` for CQRS DTOs |
| DI: Collection singleton | Per-type singleton | **REMOVED** — only `MongoClient` as singleton; collections resolved by factory |

---

# 4. FINAL CONTRACTS (CODE)

## 4.1 IMongoQuery<T>

No change needed from the plan. It's minimal and correct:

```csharp
public interface IMongoQuery<T> where T : class
{
    FilterDefinition<T>? Filter { get; }
    SortDefinition<T>? Sort { get; }
    ProjectionDefinition<T>? Projection { get; }
    int? Skip { get; }
    int? Limit { get; }
}
```

Concrete implementation (sealed, internal):

```csharp
internal sealed class MongoQuery<T> : IMongoQuery<T> where T : class
{
    public FilterDefinition<T>? Filter { get; init; }
    public SortDefinition<T>? Sort { get; init; }
    public ProjectionDefinition<T>? Projection { get; init; }
    public int? Skip { get; init; }
    public int? Limit { get; init; }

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

## 4.2 IMongoAggregation<T>

No change needed:

```csharp
public interface IMongoAggregation<T> where T : class
{
    IReadOnlyList<BsonDocument> Pipeline { get; }
}
```

Adapter (sealed, internal):

```csharp
internal sealed class MongoAggregation<T> : IMongoAggregation<T> where T : class
{
    private readonly List<BsonDocument> _pipeline;

    public MongoAggregation(IReadOnlyList<BsonDocument> pipeline)
        => _pipeline = [.. pipeline];

    public IReadOnlyList<BsonDocument> Pipeline => _pipeline;
}
```

## 4.3 IMongoReadRepository<T>

```csharp
public interface IMongoReadRepository<T>
    where T : class
{
    // === Specification (simple filter + single sort + pagination) ===

    Task<Result<IEnumerable<T>>> ListAsync(
        ISpecification<ObjectId, T> specification,
        CancellationToken ct = default);

    Task<Result<T?>> GetAsync(
        ISpecification<ObjectId, T> specification,
        CancellationToken ct = default);

    Task<Result<int>> CountAsync(
        ISpecification<ObjectId, T> specification,
        CancellationToken ct = default);

    Task<Result<bool>> ExistsAsync(
        ISpecification<ObjectId, T> specification,
        CancellationToken ct = default);

    // === Mongo-native queries ===

    Task<Result<IEnumerable<T>>> ListAsync(
        IMongoQuery<T> query,
        CancellationToken ct = default);

    /// <summary>Projects results to a different type (server-side projection via LINQ3).</summary>
    Task<Result<IEnumerable<TResult>>> ListAsync<TResult>(
        IMongoQuery<T> query,
        Expression<Func<T, TResult>> projection,
        CancellationToken ct = default);

    Task<Result<T?>> GetByIdAsync<TId>(
        TId id,
        CancellationToken ct = default);

    // === Aggregations ===

    Task<Result<IEnumerable<BsonDocument>>> AggregateAsync(
        IMongoAggregation<T> aggregation,
        CancellationToken ct = default);

    Task<Result<IEnumerable<TResult>>> AggregateAsync<TResult>(
        IMongoAggregation<T> aggregation,
        CancellationToken ct = default);

    Task<TResult> AggregateScalarAsync<TResult>(
        IMongoAggregation<T> aggregation,
        CancellationToken ct = default)
        where TResult : struct;

    // === Streaming (memory-safe for large result sets) ===

    IAsyncEnumerable<T> StreamAsync(
        IMongoQuery<T> query,
        CancellationToken ct = default);

    IAsyncEnumerable<TResult> StreamAsync<TResult>(
        IMongoQuery<T> query,
        Expression<Func<T, TResult>> projection,
        CancellationToken ct = default);
}
```

**Changes from plan:** Moved `ObjectId` to generic `TId` for `GetByIdAsync`. Added `AggregateAsync<TResult>` typed overload. Restored projection overload. Added streaming projection.

## 4.4 IMongoWriteRepository<T>

```csharp
public interface IMongoWriteRepository<T>
    where T : class
{
    // === Inserts ===

    Task<Result<T>> InsertOneAsync(
        T document,
        CancellationToken ct = default);

    Task<Result<ICollection<T>>> InsertManyAsync(
        ICollection<T> documents,
        CancellationToken ct = default);

    // === Updates (explicit — caller provides $set, $inc, etc.) ===

    Task<Result<UpdateResult>> UpdateOneAsync(
        FilterDefinition<T> filter,
        UpdateDefinition<T> update,
        CancellationToken ct = default);

    Task<Result<UpdateResult>> UpdateManyAsync(
        FilterDefinition<T> filter,
        UpdateDefinition<T> update,
        CancellationToken ct = default);

    // === Full replacement (use only when replacing entire document) ===

    Task<Result<T>> ReplaceOneAsync(
        T document,
        bool isUpsert = false,
        CancellationToken ct = default);

    // === Deletes ===

    Task<Result<DeleteResult>> DeleteOneAsync(
        FilterDefinition<T> filter,
        CancellationToken ct = default);

    Task<Result<DeleteResult>> DeleteManyAsync(
        FilterDefinition<T> filter,
        CancellationToken ct = default);
}
```

**Changes from plan:** Removed `ObjectId`-hardcoded `UpdateOneAsync(id, ...)` and `DeleteOneAsync(id, ...)`. Replaced with `FilterDefinition<T>` — caller specifies the filter, making it work with any ID type. Return `UpdateResult`/`DeleteResult` instead of `Result` — consumers need `MatchedCount`, `ModifiedCount`, `DeletedCount` for confirmation logic.

## 4.5 MongoUnitOfWork (with Retry)

```csharp
public sealed class MongoUnitOfWork : IMongoUnitOfWork
{
    private readonly MongoClient _client;
    private readonly TransactionOptions? _transactionOptions;
    private IClientSessionHandle? _session;
    private const int MaxRetries = 3;

    public IClientSessionHandle? Session => _session;
    public bool IsInTransaction => _session?.IsInTransaction == true;

    public MongoUnitOfWork(
        MongoClient client,
        MongoDbContextOptions? options = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _transactionOptions = options?.TransactionOptions;
    }

    public async Task BeginTransactionAsync(CancellationToken ct = default)
    {
        if (IsInTransaction) return;
        if (_session != null && _session.IsDisposed)
            _session = null;

        _session ??= await _client.StartSessionAsync(
            new ClientSessionOptions(), cancellationToken: ct);

        _session.StartTransaction(_transactionOptions);
    }

    public async Task CommitAsync(CancellationToken ct = default)
    {
        if (_session is null || !_session.IsInTransaction)
            throw new InvalidOperationException(
                "Cannot commit: no active transaction.");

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
                ex.HasErrorLabel("TransientTransactionError") ||
                ex.HasErrorLabel("UnknownTransactionCommitResult"))
            {
                if (attempts >= MaxRetries) throw;
                // If the error label is "UnknownTransactionCommitResult",
                // the transaction may have already committed — don't abort.
                if (!ex.HasErrorLabel("TransientTransactionError"))
                    continue; // retry commit
                // For "TransientTransactionError", abort and start over
                try
                {
                    _session.AbortTransaction();
                }
                catch { /* best-effort abort */ }
                _session.StartTransaction(_transactionOptions);
            }
        }
    }

    public async Task RollbackAsync(CancellationToken ct = default)
    {
        if (_session?.IsInTransaction == true)
        {
            try { await _session.AbortTransactionAsync(ct); }
            catch { /* best-effort — connection may be lost */ }
        }
        DisposeSession();
    }

    public async Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken ct = default)
    {
        await ExecuteInTransactionAsync<object?>(
            async innerCt => { await operation(innerCt); return null; },
            ct);
    }

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken ct = default)
    {
        var attempts = 0;
        while (true)
        {
            attempts++;
            await BeginTransactionAsync(ct);
            try
            {
                var result = await operation(ct);
                await CommitAsync(ct);
                return result;
            }
            catch (MongoException ex) when (
                ex.HasErrorLabel("TransientTransactionError") &&
                attempts < MaxRetries)
            {
                // Abort the failed transaction and retry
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

    private void DisposeSession()
    {
        if (_session is { IsDisconnected: false })
        {
            _session.Dispose();
        }
        _session = null;
    }

    public void Dispose()
    {
        if (IsInTransaction)
            _session?.AbortTransaction();
        DisposeSession();
        GC.SuppressFinalize(this);
    }
}
```

## 4.6 MongoDbContext

```csharp
public class MongoDbContext
{
    private readonly IMongoDatabase _database;

    public IMongoDatabase Database => _database;

    public MongoDbContext(MongoClient client, MongoDbContextOptions options)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.ConnectionString))
            throw new ArgumentException("ConnectionString is required.", nameof(options));
        if (string.IsNullOrWhiteSpace(options.Database))
            throw new ArgumentException("Database is required.", nameof(options));

        _database = client.GetDatabase(options.Database);
    }

    public IMongoCollection<T> GetCollection<T>(string? name = null)
    {
        var collectionName = name
            ?? GetCollectionNameFromAttribute<T>()
            ?? typeof(T).Name;
        return _database.GetCollection<T>(collectionName);
    }

    private static string? GetCollectionNameFromAttribute<T>()
    {
        var attr = typeof(T).GetCustomAttributes(typeof(BsonCollectionAttribute), false)
            .FirstOrDefault() as BsonCollectionAttribute;
        return attr?.CollectionName;
    }
}
```

## 4.7 MongoDbContextOptions (revised)

```csharp
public class MongoDbContextOptions
{
    public string ConnectionString { get; set; } = string.Empty;
    public string Database { get; set; } = string.Empty;
    public TimeSpan? OperationTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Transaction options (ReadConcern, WriteConcern, ReadPreference).
    /// If null, uses MongoDB defaults.
    /// </summary>
    public TransactionOptions? TransactionOptions { get; set; }
}
```

---

# 5. REAL-WORLD USAGE EXAMPLES

## Example 1 — Simple Specification

```csharp
public class ActiveOrdersSpec : Specification<ObjectId, Order>
{
    public ActiveOrdersSpec(ObjectId customerId)
    {
        Criteria = x => x.CustomerId == customerId && x.Status == "Active";
        OrderBy(x => x.CreatedAt);
        Paging(1, 20);
    }
}

// In service:
var orders = await _readRepo.ListAsync(new ActiveOrdersSpec(customerId));
```

## Example 2 — MongoQuery (complex filter + sorting)

```csharp
var query = MongoQuery<Order>.Create(
    filter: Builders<Order>.Filter.And(
        Builders<Order>.Filter.Eq(x => x.Status, "Pending"),
        Builders<Order>.Filter.Gte(x => x.Total, 100m),
        Builders<Order>.Filter.In(x => x.Region, new[] { "US", "EU" })
    ),
    sort: Builders<Order>.Sort
        .Descending(x => x.Priority)
        .Ascending(x => x.CreatedAt),
    skip: 0,
    limit: 50
);

var orders = await _readRepo.ListAsync(query);
```

## Example 3 — Aggregation (group + sum)

```csharp
var builder = new MongoAggregationBuilder<Order>()
    .Match(x => x.Status == "Completed")
    .Group(new BsonDocument
    {
        { "_id", "$Category" },
        { "TotalRevenue", new BsonDocument("$sum", "$TotalAmount") },
        { "OrderCount", new BsonDocument("$sum", 1) }
    })
    .Sort(new BsonDocument("TotalRevenue", -1));

var aggregation = new MongoAggregation<Order>(builder.Pipeline);
var rawResults = await _readRepo.AggregateAsync(aggregation);

// Typed version:
var typedResults = await _readRepo.AggregateAsync<CategoryRevenue>(aggregation);
// Where CategoryRevenue has properties: string Category, decimal TotalRevenue, int OrderCount
```

---

# 6. PERFORMANCE & SCALABILITY STRATEGY

## Index Usage

- **Never** run `$match` without a supporting index on large collections. Use `IMongoDatabase.CreateCollection()` with `CreateCollectionOptionsWithIndexes` or `IndexKeysDefinitionBuilder` to create indexes at startup.
- The `MongoDbContext` should NOT create indexes automatically. Index creation is a deployment concern, not a runtime concern. Consider using **MongoDB migrations** (separate package or manual scripts) for index management.
- Compound indexes should match the compound filter order. `Filter.And(a, b)` needs an index `{ a: 1, b: 1 }` for optimal performance.

## Large Dataset Handling

- Use `StreamAsync()` (IAsyncEnumerable) for result sets > 10,000 documents. It uses cursor batch iteration (default BatchSize = 1000).
- Never use `ListAsync` with no limit on unbounded collections — enforce a max limit (e.g., 10,000) in the repository if no limit is specified.
- `AggregateAsync` loads all results into memory — only use for aggregation pipelines that reduce data (group, count, sum). For streaming aggregation, use the aggregation cursor.

## Aggregation Cost

- `$match` should be the **first** stage in every pipeline (allows index use).
- `$group` without `$match` prefix causes a full collection scan — always filter first.
- `$lookup` is an in-server join — it works but is expensive. Consider denormalization or pre-computed collections for hot paths.
- Aggregations that return large result sets should use `AggregateCursorAsync<TResult>()` returning `IAsyncEnumerable` instead of `ToListAsync()`.

## Caching

- Read-heavy workloads should implement caching at the Application layer (not Infrastructure). The `ICacheableSpecification` pattern from the caching module integrates cleanly here.
- Aggregation results are excellent cache candidates — they're expensive and deterministic.

---

# 7. DEVSECOPS CONSIDERATIONS

## Retry Strategy

- MongoDB C# driver 3.x has built-in retry for reads and writes (configurable via `MongoClientSettings`). Enable it: `settings.RetryReads = true; settings.RetryWrites = true;`.
- Transaction retry is handled manually in `MongoUnitOfWork` (section 4.5 above) — it cannot use the driver's automatic retry because transactions require explicit commit/abort semantics.
- Retry is for **transient** errors only. Do NOT retry on: authentication failures, validation errors, duplicate key errors.

## Timeouts

- `MongoDbContextOptions.OperationTimeout` should default to 30 seconds. This configures `MongoClientSettings.MaxConnectingTimeout`, `SocketTimeout`, and per-operation cancellation.
- Individual queries can override via `CancellationToken`. Never rely on server-side timeouts alone.
- Aggregation pipelines may need longer timeouts (60-120 seconds) — pass a custom `CancellationToken` or configure via `AggregateOptions.MaxTime`.

## Logging

- Log ONLY the operation type, collection name, and duration — NEVER log filter values, document content, or IDs.
- Example safe log: `"MongoQuery completed in {DurationMs}ms on collection {CollectionName}"`
- Example unsafe (DON'T DO): `"Query filter: {filter}"` — this leaks PII.
- Log warnings for: queries without results (possible missing index), aggregations exceeding timeout, transaction retries.
- Use structured logging ( ILogger with properties).

## Configuration Best Practices

- Connection strings should come from environment variables or secret management — never from appsettings.json in production.
- `MongoClient` should be a configured singleton with:
  ```csharp
  new MongoClientSettings
  {
      ConnectionString = connectionString,
      RetryReads = true,
      RetryWrites = true,
      MaxConnectionPoolSize = 100,
      MinConnectionPoolSize = 5,
      WaitQueueSize = 500,
      ServerSelectionTimeout = TimeSpan.FromSeconds(30),
      ConnectTimeout = TimeSpan.FromSeconds(10),
      SocketTimeout = TimeSpan.FromSeconds(30),
  }
  ```
- Replica set awareness: ensure the connection string includes `replicaSet=name` for production. Without it, the driver connects to standalone mode.
- Connection string should include `w=majority` for write concern in replica sets.

---

# 8. FINAL VERDICT

## Is This Architecture Ready for Production at Scale?

**Almost.** After applying the corrections above, yes. Without them, no.

### Remaining Gaps Before Production

| Priority | Gap | Effort |
|----------|-----|--------|
| **P0** | Remove `NoCursorTimeout = true` default | 5 min |
| **P0** | Fix `GetByIdAsync` / `UpdateOneAsync` / `DeleteOneAsync` ObjectId hardcoding | 30 min |
| **P0** | Remove DI singleton registration of `IMongoCollection<T>` | 20 min |
| **P1** | Add transaction retry logic (TransientTransactionError) | 45 min |
| **P1** | Add `AggregateAsync<TResult>` typed overload | 20 min |
| **P1** | Add `TransactionOptions` to `MongoDbContextOptions` | 15 min |
| **P1** | Scope `MongoSerializationConfigurator` to consumer assembly, not all types | 20 min |
| **P2** | Add `ListAsync<TResult>` projection overload on read repository | 30 min |
| **P2** | Add max-result enforcement (no unbounded `ListAsync`) | 10 min |
| **P2** | Add streaming aggregation (`AggregateCursorAsync<TResult> → IAsyncEnumerable`) | 30 min |
| **P3** | Add telemetry (diagnostic source / ActivitySource) for query timing | 1 hr |
| **P3** | Add index management documentation/migration pattern | 2 hrs |

### Exact Next Steps

1. Apply all P0 fixes — these are correctness bugs that WILL cause production incidents.
2. Apply P1 fixes — these are durability issues under load.
3. P2 and P3 are enhancements — do them after the core works correctly.
4. Write integration tests against a real MongoDB instance (not mocks) covering:
   - Transaction commit/rollback behavior
   - Concurrent writes to same document (write conflicts)
   - `StreamAsync` with 100K+ documents
   - Aggregation pipeline with typed result deserialization
5. Load test: 100 concurrent requests, 50/50 read/write, measure cursor usage and transaction success rate.

### Summary

The plan's core architecture is sound: native Mongo types over EF emulation, explicit aggregations, session-aware writes, and clean CQRS separation are all the right calls. The flaws are in the details: hardcoded types, missing retry, cursor leaks, and overly broad serialization config. Fix those 12 items and this is a strong, production-grade persistence layer.
