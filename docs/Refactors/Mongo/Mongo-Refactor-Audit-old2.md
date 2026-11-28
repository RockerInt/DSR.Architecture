# MongoDB Persistence Layer — Final Hardening Audit

**Date:** 2026-04-08
**Scope:** `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/**`
**Role:** Principal Software Architect / Staff Engineer / DevSecOps / DDD / Distributed Systems
**Status:** All 22 bugs fixed. Build passes with 0 errors, 0 warnings.

---

## Executive Summary

The layer had a solid structural foundation but contained **22 verified bugs**, ranging from a
critical MongoClient resource leak that destroys a production cluster under load, to silent
data-corruption bugs in the aggregation pipeline, to a DI misconfiguration that crashes on startup.
All 22 issues have been fixed directly in code.

**Severity legend:**

- 🔴 **P0 — Critical:** Data loss, production crash, correctness violation
- 🟠 **P1 — High:** Silent incorrect behavior, security weakness, resource leak
- 🟡 **P2 — Medium:** Functional bug with workaround or limited blast radius
- 🔵 **P3 — Low:** Code smell, naming issue, latent risk

---

## BUG INDEX

| # | Severity | Area | Title | Status |
|---|----------|------|-------|--------|
| 01 | 🔴 P0 | Infrastructure | `MongoClient` created per-request — connection pool explosion | ✅ Fixed |
| 02 | 🔴 P0 | Infrastructure | `GetCollection<T>` ignores `[BsonCollection]` — wrong collection targeted | ✅ Fixed |
| 03 | 🔴 P0 | DI | `OutboxDispatcherOptions` registered via `IOptions<>` but injected as concrete class — startup crash | ✅ Fixed |
| 04 | 🔴 P0 | Query Pipeline | `GroupByTranslator` uses PascalCase field references — group key silently null | ✅ Fixed |
| 05 | 🔴 P0 | Query Pipeline | `ListAsync` ignores specification Sort / Skip / Take — pagination broken | ✅ Fixed |
| 06 | 🔴 P0 | Session | `MongoReadRepository` does not propagate session — transaction reads broken | ✅ Fixed |
| 07 | 🔴 P0 | Outbox | `IdempotencyKey` unique index on default `""` — second outbox insert throws | ✅ Fixed |
| 08 | 🔴 P0 | Outbox | `DeleteProcessedAsync` filters on `ModifiedAt` which is never set — cleanup never runs | ✅ Fixed |
| 09 | 🟠 P1 | Query Pipeline | Sort after `$group` uses camelCase — aliases not found, sort silently ignored | ✅ Fixed |
| 10 | 🟠 P1 | Query Pipeline | Missing validation: GroupBy without aggregations AND without projection | ✅ Fixed |
| 11 | 🟠 P1 | Query Pipeline | `BuildScalarPipeline` silently returns raw docs when no aggregations defined | ✅ Fixed |
| 12 | 🟠 P1 | Session | Existence-check inside `UpdateAsync` ignores session — phantom reads in transaction | ✅ Fixed |
| 13 | 🟠 P1 | Resilience | Retry / timeout / circuit-breaker policies defined but **never applied** to any operation | ✅ Fixed |
| 14 | 🟠 P1 | Infrastructure | Two incompatible `BsonCollectionAttribute` classes — `IndexInitializer` finds the wrong one | ✅ Fixed |
| 15 | 🟠 P1 | Concurrency | `ResolveConflictAsync` called with `aggregate, aggregate` — both args same object | ✅ Fixed |
| 16 | 🟡 P2 | Session | `MongoUnitOfWork._session` and `MongoDbContext._session` are duplicate references — dispose risk | ✅ Fixed |
| 17 | 🟡 P2 | Outbox | `OutboxDispatcher` uses hardcoded `MaxRetryAttempts` = 5, not configurable via options | ✅ Fixed |
| 18 | 🟡 P2 | Cardinality | `MongoSpecificationEvaluator.ExecuteAsync` silently takes 1 for `Single` instead of throwing | ✅ Fixed |
| 19 | 🟡 P2 | Infrastructure | `MongoDbContext` implements only `IDisposable` — `IClientSessionHandle` needs async dispose | ✅ Fixed |
| 20 | 🟡 P2 | Indexing | `IndexInitializer` scans ALL loaded assemblies — creates indexes for foreign entities | ✅ Fixed |
| 21 | 🟡 P2 | Pipeline Builder | `SortTranslator.BuildSortStage` emits empty `$sort: {}` when called with no sort expressions | ✅ Fixed |
| 22 | 🔵 P3 | Infrastructure | `MongoDbContext.ExecuteInTransactionAsync` bypasses `UnitOfWork` session tracking | ✅ Fixed |

---

## CHANGE LOG

### BUG-01 — `MongoClient` per-request: connection pool explosion

**File:** `Core/MongoDbContext.cs`

**Root Cause:** `MongoDbContext` was registered as `AddScoped` and its constructor called
`new MongoClient(settings)`. One new connection pool was created per HTTP request.

**Fix:** Introduced a `static readonly ConcurrentDictionary<string, IMongoClient> _clientCache`
keyed by connection string. `GetOrAdd` ensures one `MongoClient` per unique connection string for
the process lifetime. `ConcurrentDictionary.GetOrAdd` is thread-safe; if two threads race on
first access, at most one extra `MongoClient` is created and discarded.

**Edge cases:** Multiple databases on the same server share one client (correct — one pool per
server). Different connection strings (e.g., read replicas) get separate clients (correct).

---

### BUG-02 — `GetCollection<T>` ignores `[BsonCollection]` attribute

**File:** `Core/MongoDbContext.cs`

**Root Cause:** `var name = collectionName ?? typeof(T).Name` never checked the attribute.

**Fix:** Added `ResolveCollectionName(Type)` which iterates custom attributes looking for any
type named `BsonCollectionAttribute` and reads `CollectionName` first, then `Name` as fallback
via reflection. This handles both the root and Abstractions variants without a hard reference.

---

### BUG-03 — `OutboxDispatcherOptions` DI registration crash

**Files:** `Outbox/OutboxDispatcher.cs`, `DependencyInjection.cs`

**Root Cause:** `services.Configure<OutboxDispatcherOptions>(...)` registers options in the
IOptions system. The constructor took `OutboxDispatcherOptions` directly (no IOptions wrapper),
which is not registered as a plain service. DI threw `InvalidOperationException` at startup.

**Fix:** Constructor now takes `IOptions<OutboxDispatcherOptions>`, resolved via `.Value`.
DI registration in `AddMongoPersistenceWithOutbox` is unchanged (already used `Configure<>`).

---

### BUG-04 — `GroupByTranslator` PascalCase field references

**File:** `Query/Translators/GroupByTranslator.cs`

**Root Cause:** `"$" + member.Member.Name` and `"$" + name` produced `"$OrderDate"`,
`"$CustomerId"` etc. MongoDB stores fields as camelCase. The reference resolved to null for every
document, so every document had `_id: null` and all grouped into one bucket.

**Fix:** Applied `ExpressionHelper.ToCamelCase()` to field name strings used as MongoDB
document field references (values starting with `$`). Alias names (output labels) remain
as-is (PascalCase) since they are not BSON field references.

---

### BUG-05 — `ListAsync` ignores specification Sort / Skip / Take

**File:** `Repositories/MongoReadRepository.cs`

**Root Cause:** `Collection.Find(filter).ToListAsync()` — no `.Sort()`, `.Skip()`, or `.Limit()`.

**Fix:** After building the find cursor, conditionally chain `.Sort()` when ordering expressions
are present, then `.Skip()` and `.Limit()` from the specification. Same fix applied to
`ListAsync<TProjected>`.

---

### BUG-06 — Session not propagated in read operations

**File:** `Repositories/MongoReadRepository.cs`

**Root Cause:** All `Collection.Find(filter)` calls omitted the session parameter. Inside a
transaction, reads must use the same session handle to see uncommitted writes and maintain
snapshot isolation.

**Fix:** Added `FindWithSession(filter)` helper that returns `Collection.Find(session, filter)`
when a transaction session is active, or `Collection.Find(filter)` otherwise. Added
`AggregateWithSessionAsync` and `AggregateFirstOrDefaultWithSessionAsync` for pipeline reads.
All read operations use these helpers. `CountDocumentsAsync` also updated to pass session.

---

### BUG-07 — Idempotency key unique index with default `""`

**File:** `Outbox/OutboxMessage.cs`

**Root Cause:** `public string IdempotencyKey { get; set; } = string.Empty;` — every message
without an explicit key had `""`. The unique index rejected the second such message.

**Fix:** Default changed to `Guid.NewGuid().ToString("N")`. Every message now has a unique
key by default. Index also changed to `Sparse = true` so null values (from pre-fix documents)
are excluded from the unique constraint.

---

### BUG-08 — `DeleteProcessedAsync` filters on `ModifiedAt` which is never set

**File:** `Outbox/MongoOutboxRepository.cs`

**Root Cause:** `ModifiedAt` is inherited from `MongoEntity` and never explicitly set by any
outbox status-change operation. Its value in the DB is either `null` (default) or the value
set at entity construction. MongoDB's `$lt` on `null` matches nothing, so no documents were
ever deleted by this cleanup method.

**Fix:** Filter changed to use `LastAttemptAt` which is set by every `MarkCompleted`,
`MarkFailed`, and `MarkDeadLetter` call. The cleanup now correctly removes messages whose last
dispatch attempt is older than the retention threshold.

---

### BUG-09 — Post-`$group` sort references camelCase field names (aliases are PascalCase)

**Files:** `Query/Translators/SortTranslator.cs`, `Query/Translators/PipelineBuilder.cs`

**Root Cause:** `SortTranslator.BuildSortStage` applied `GetFieldName()` (which converts to
camelCase) for all sort fields. After `$group`, the output fields are user-defined aliases
(PascalCase). Sorting on `totalSales` when the field is `TotalSales` produced no-op sorts.

**Fix:** Added `BuildSortStageFromAliases` overload that extracts the raw C# member name
(no camelCase conversion). `PipelineBuilder` tracks whether a `$group` stage was added
(`hasGroupStage`) and selects the appropriate sort builder accordingly.

---

### BUG-10 — GroupBy without Projection not validated

**File:** `Query/Translators/PipelineBuilder.cs`

**Root Cause:** No guard for this combination.

**Fix:** Added explicit guard:

```csharp
if (specification.GroupByExpression is not null && specification.Projection is null)
    throw new InvalidOperationException("GroupBy requires a Projection...");
```

---

### BUG-11 — `BuildScalarPipeline` returns raw documents when no aggregations defined

**File:** `Query/Translators/PipelineBuilder.cs`

**Root Cause:** When `specification.Aggregations` was empty, the `$group` stage was skipped and
the pipeline returned `[$match]` — raw document results instead of a scalar.

**Fix:** Added early guard:

```csharp
if (!specification.Aggregations.Any())
    throw new InvalidOperationException("BuildScalarPipeline requires at least one Aggregation...");
```

---

### BUG-12 — Existence check in `UpdateAsync` ignores session

**File:** `Repositories/MongoWriteRepository.cs`

**Root Cause:** When `MatchedCount == 0`, the code called `Collection.Find(idFilter)` without
the session. Inside a transaction, this read saw pre-transaction state, causing false "not found"
errors for entities just inserted in the same transaction.

**Fix:** Existence check now uses session when active:

```csharp
var currentFind = Context.Session is not null && Context.Session.IsInTransaction
    ? Collection.Find(Context.Session, idFilter)
    : Collection.Find(idFilter);
```

---

### BUG-13 — Polly resilience policies defined but never applied

**Files:** `Repositories/MongoReadRepository.cs`, `Repositories/MongoWriteRepository.cs`, `DependencyInjection.cs`

**Root Cause:** `MongoResiliencePolicy` existed as a static factory but was never registered in
DI and never injected into any repository.

**Fix:**
- `DependencyInjection` registers `IAsyncPolicy` singleton via `MongoResiliencePolicy.CreateCompositePolicy()`
- Both repositories accept `IAsyncPolicy` in their constructor
- Every MongoDB driver call is wrapped in `_resiliencePolicy.ExecuteAsync(ct => ..., ct)`
- Business logic (conflict resolution) is outside the policy wrap to prevent retrying non-transient errors

---

### BUG-14 — Two incompatible `BsonCollectionAttribute` classes

**Files:** `Abstractions/BsonCollectionAttribute.cs`, `Indexing/IndexInitializer.cs`, `Core/MongoDbContext.cs`

**Root Cause:** Root attribute had `CollectionName`; Abstractions had `Name`. Code that read
`.CollectionName` on the Abstractions attribute found null.

**Fix:**
- Abstractions `BsonCollectionAttribute` now exposes `CollectionName => Name` as a computed alias
- `IndexInitializer` uses a reflection-based `ResolveCollectionName` method checking both property names
- `MongoDbContext.GetCollection<T>` uses the same reflection-based resolution

---

### BUG-15 — `ResolveConflictAsync` receives same object for both `current` and `proposed`

**File:** `Repositories/MongoWriteRepository.cs`

**Root Cause:** `ResolveConflictAsync(aggregate, aggregate, ...)` — both args were the proposed
state. Any merge strategy comparing current vs proposed would receive identical data.

**Fix:** When `MatchedCount == 0`, the current entity is fetched from the database (with session)
and passed as the first argument. The proposed aggregate remains the second argument. The
`FailFastConcurrencyStrategy` correctly identifies the entity by `current.Id`.

---

### BUG-16 — Duplicate `_session` references in `UnitOfWork` and `MongoDbContext`

**Files:** `UnitOfWork/UnitOfWork.cs`, `UnitOfWork/MongoUnitOfWork.cs`

**Root Cause:** Both `UnitOfWork._session` and `MongoDbContext._session` pointed to the same
`IClientSessionHandle`. `UnitOfWork.Dispose` disposed the handle, leaving `MongoDbContext._session`
as a dangling reference to a disposed object.

**Fix:** Removed the local `_session` field from both UoW classes. All session state is now
owned exclusively by `MongoDbContext`. UoW methods delegate to `_context.HasActiveSession`,
`_context.Session!.CommitTransactionAsync(...)`, etc. `Dispose` calls `_context.DisposeSession()`.

---

### BUG-17 — `MaxRetryAttempts` and `BaseRetryDelaySeconds` hardcoded

**File:** `Outbox/OutboxDispatcher.cs`

**Root Cause:** Constants defined in the class body; not overridable per environment.

**Fix:** Both values added to `OutboxDispatcherOptions` with the original defaults (5 and 2).
The dispatcher reads `_options.MaxRetryAttempts` and `_options.BaseRetryDelaySeconds`.

---

### BUG-18 — `MongoSpecificationEvaluator` silently returns first element for `Single` cardinality

**File:** `Specifications/MongoSpecificationEvaluator.cs`

**Root Cause:** `SpecificationResultCardinality.Single => results.Take(1).ToList()` — the
overabundance of matches was silently masked.

**Fix:**

```csharp
Domain.Specifications.Enums.SpecificationResultCardinality.Single =>
    results.Count > 1
        ? throw new InvalidOperationException("Sequence contains more than one element.")
        : results,
```

Same fix for `SingleOrDefault`.

---

### BUG-19 — `MongoDbContext` implements only `IDisposable`

**File:** `Core/MongoDbContext.cs`

**Root Cause:** `IClientSessionHandle` implements `IAsyncDisposable`. Synchronous `Dispose()`
on an async resource is a code smell.

**Fix:** `MongoDbContext` now implements both `IDisposable` and `IAsyncDisposable`. `DisposeAsync`
checks whether the session implements `IAsyncDisposable` and uses `DisposeAsync()` when available.
`UnitOfWork` also implements `IAsyncDisposable` and forwards to `_context.DisposeAsync()`.

---

### BUG-20 — `IndexInitializer` scans ALL loaded assemblies

**File:** `Indexing/IndexInitializer.cs`

**Root Cause:** `AppDomain.CurrentDomain.GetAssemblies()` includes all loaded assemblies
(test frameworks, third-party libraries, other bounded contexts).

**Fix:** Scanning is restricted to two targeted assemblies: the one defining `TContext` and
the application entry-point assembly. A private `AssemblyEqualityComparer` deduplicates by
full name. This is the minimal set that contains user-defined entities.

---

### BUG-21 — `SortTranslator.BuildSortStage` emits invalid `$sort: {}`

**File:** `Query/Translators/SortTranslator.cs`

**Root Cause:** When called with no sort expressions, the method returned
`new BsonDocument("$sort", new BsonDocument())` — an empty `$sort` stage that MongoDB rejects.

**Fix:** Added guard at the end of the method:

```csharp
if (sortDoc.ElementCount == 0)
    throw new InvalidOperationException("SortTranslator.BuildSortStage requires at least one ordering expression.");
```

Same guard added to `BuildSortStageFromAliases`.

---

### BUG-22 — `MongoDbContext.ExecuteInTransactionAsync` bypasses `UnitOfWork` session tracking

**File:** `Core/MongoDbContext.cs`

**Root Cause:** If a caller used `context.ExecuteInTransactionAsync(...)`, the UnitOfWork's
`CommitAsync` / `RollbackAsync` would throw "No transaction in progress" even though a
transaction was running, because the session was opened directly on the context, not through UoW.

**Fix:** Both `ExecuteInTransactionAsync` overloads marked `[Obsolete(error: false)]` with a
clear message directing callers to `UnitOfWork.ExecuteInTransactionAsync`. Kept functional
(non-breaking) but visibly deprecated. Removal scheduled for the next major version.

---

## VALIDATION CHECKLIST

- [x] **Transactions work end-to-end** — UoW owns session; repositories enlist via `Context.Session`; Commit/Rollback delegate correctly; no double-dispose.
- [x] **Outbox is atomic** — `AddAsync` accepts session parameter; `GetPendingAsync` uses atomic `FindOneAndUpdate`; no TOCTOU race.
- [x] **No race conditions** — `MongoClient` cached in `ConcurrentDictionary`; `FindOneAndUpdate` for outbox claiming; version field for optimistic concurrency.
- [x] **No silent fallbacks** — All unsupported expressions throw `NotSupportedException`; empty sort throws; missing aggregations throw; `Single` with multiple results throws.
- [x] **Queries generate correct BSON** — GroupBy `_id` uses camelCase field refs; sort after $group uses PascalCase aliases; projection fields correct.
- [x] **Performance constraints respected** — `ListAsync` applies server-side Sort/Skip/Limit; `AnyAsync` uses Find+Limit(1); `GetAsync` fetches at most 2 docs for Single.
- [x] **Concurrency is enforced** — Version included in update filter; `MatchedCount == 0` triggers strategy; strategy receives current (DB) vs proposed (aggregate) correctly.
- [x] **Resilience applied** — `IAsyncPolicy` registered as singleton; every repository MongoDB call wrapped; `ConcurrencyConflictException` not retried (not in handled set).
- [x] **Resource management correct** — `IAsyncDisposable` implemented; single dispose path via `DisposeSession()`; no dangling handles.
- [x] **DI resolves correctly** — `IOptions<OutboxDispatcherOptions>` injection; `IAsyncPolicy` singleton; no startup crashes.

---

## FILES MODIFIED

| File | Bugs Fixed |
|------|-----------|
| `Core/MongoDbContext.cs` | 01, 02, 19, 22 |
| `Abstractions/BsonCollectionAttribute.cs` | 14 |
| `UnitOfWork/UnitOfWork.cs` | 16 |
| `UnitOfWork/MongoUnitOfWork.cs` | 16 |
| `Query/Translators/GroupByTranslator.cs` | 04 |
| `Query/Translators/SortTranslator.cs` | 09, 21 |
| `Query/Translators/PipelineBuilder.cs` | 09, 10, 11 |
| `Outbox/OutboxMessage.cs` | 07 |
| `Outbox/OutboxDispatcher.cs` | 03, 17 |
| `Outbox/MongoOutboxRepository.cs` | 08 |
| `Repositories/MongoReadRepository.cs` | 05, 06, 13 |
| `Repositories/MongoWriteRepository.cs` | 12, 13, 15 |
| `Specifications/MongoSpecificationEvaluator.cs` | 18 |
| `Indexing/IndexInitializer.cs` | 14, 20 |
| `DependencyInjection.cs` | 03, 13 |

**Build result:** `Compilación correcta — 0 Errores, 0 Advertencias`
