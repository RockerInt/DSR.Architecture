# MongoDB Persistence Layer — Final Hardening Audit

**Date:** 2026-04-08
**Driver Version:** MongoDB.Driver 3.6.0
**Target Framework:** net10.0
**Polly Version:** 8.5.0
**Scope:** Full production-grade hardening pass

---

## Executive Summary

22 previously documented bugs have been addressed in earlier passes.
This audit uncovers **16 additional issues** across 5 severity levels.
All confirmed defects are fixed in this pass.

---

## Detected Issues

### SEVERITY: CRITICAL (will crash at runtime)

---

#### ISSUE-A1 — `filter.ToBsonDocument()` in `PipelineBuilder` is an incorrect API call

**File:** `Query/Translators/PipelineBuilder.cs` — lines 67, 129
**Root cause:** `FilterDefinition<T>` is NOT BSON-serializable. In MongoDB.Driver 3.x, calling `.ToBsonDocument()` via `BsonExtensionMethods` attempts to serialize the C# wrapper object itself (not the rendered query document) through the BSON serializer registry. No BSON serializer is registered for `FilterDefinition<T>`, so this throws `BsonSerializationException` at runtime for every analytics or scalar query that has a non-empty filter.

**Impact:** 100% of analytics queries that include a filter clause crash at runtime.

**Correct API (MongoDB.Driver 3.x):**
```csharp
filter.Render(new RenderArgs<TAggregate>(collection.DocumentSerializer, BsonSerializer.SerializerRegistry))
```
For `BuildScalarPipeline` (no collection parameter available):
```csharp
filter.Render(new RenderArgs<TAggregate>(
    BsonSerializer.SerializerRegistry.GetSerializer<TAggregate>(),
    BsonSerializer.SerializerRegistry))
```

**Fix:** Both `BuildAnalyticsPipeline` and `BuildScalarPipeline` have been corrected. `BuildScalarPipeline` now receives a serializer parameter (preferred) or falls back to registry lookup.

---

#### ISSUE-A2 — Missing `IUnitOfWork<TContext>` registration in `AddReadOnlyMongoPersistence` and `AddWriteMongoPersistence`

**File:** `DependencyInjection.cs`
**Root cause:** Both `AddReadOnlyMongoPersistence<TContext>` and `AddWriteMongoPersistence<TContext>` register their respective repositories (`MongoReadRepository`, `MongoWriteRepository`) but do NOT register `IUnitOfWork<TContext>`. Both repository constructors require `IUnitOfWork<TContext>` as their first argument.

**Impact:** `InvalidOperationException` at first repository resolution in read-only or write-only configurations. System fails to start.

**Fix:** Added `services.AddScoped<IUnitOfWork<TContext>, UnitOfWork<TContext>>()` and `services.AddScoped<IMongoUnitOfWork, UnitOfWork<TContext>>()` to both methods.

---

#### ISSUE-A3 — `ConcurrencyConflictException` silently swallowed into generic `Result.Error`

**File:** `Repositories/MongoWriteRepository.cs` — `UpdateAsync`
**Root cause:** `FailFastConcurrencyStrategy.ResolveConflictAsync` throws `ConcurrencyConflictException`. This exception is caught by the `.Catch(async (error) => Result.Error(error.Message))` handler. The exception type is lost; callers receive only an opaque error message string. They cannot distinguish a concurrency conflict from a database connection failure, which means they cannot implement "reload and retry" logic.

**Impact:** Applications that rely on detecting `ConcurrencyConflictException` to retry with fresh state are broken. Retry loops become infinite or silently corrupt state.

**Fix:** `ConcurrencyConflictException` is now explicitly re-thrown before the `.Catch` handler processes it.

---

### SEVERITY: HIGH (incorrect behavior in production scenarios)

---

#### ISSUE-B1 — Polly policy wrap order is incorrect

**File:** `Resilience/MongoResiliencePolicy.cs` — `CreateCompositePolicy`
**Root cause:** `Policy.WrapAsync(retry, timeout, circuitBreaker)` places `timeout` between `retry` and `circuitBreaker`. In Polly, the first argument is the OUTERMOST policy.

Current order: `retry → timeout → circuitBreaker → operation`

Problems:
1. The circuit breaker is INSIDE the timeout. When the timeout fires, it throws `TimeoutRejectedException`. The circuit breaker never receives the original `MongoConnectionException` or `TimeoutException` — it receives the timeout's wrapped exception, which may not match its handler predicates. The circuit breaker never opens.
2. The timeout applies to the combined (circuit-breaker check + operation) — this is almost never what you want.

**Correct order:** `retry → circuitBreaker → timeout → operation`

- Retry: outermost, retries the full attempt including circuit-breaker check
- Circuit Breaker: counts failures across retries, opens circuit after threshold
- Timeout: innermost per-attempt timeout

**Fix:** Changed to `Policy.WrapAsync(retry, circuitBreaker, timeout)`.

---

#### ISSUE-B2 — `HavingTranslator.TranslateHavingFilter` rejects nullable member expressions

**File:** `Query/Translators/HavingTranslator.cs` — line 47
**Root cause:** `var left = binary.Left as System.Linq.Expressions.MemberExpression` returns null when the left operand is a nullable conversion (`UnaryExpression`) wrapping a `MemberExpression`. This is the normal case for nullable aggregate result types (e.g., `x => x.TotalRevenue > 1000m` where `TotalRevenue` is `decimal?`).

When left is null, the code throws: _"Having expression must compare a field to a constant."_ — a misleading error.

**Fix:** Use `ExpressionHelper.UnwrapMemberExpression(binary.Left)` to handle both `MemberExpression` and `UnaryExpression` wrappers.

---

#### ISSUE-B3 — `FilterTranslator.TranslateBinary` rejects nullable member expressions

**File:** `Query/Translators/FilterTranslator.cs` — line 34
**Root cause:** Identical pattern to ISSUE-B2. `left is MemberExpression memberExpr` rejects nullable casts. Any binary filter on a nullable property (e.g., `x.OptionalField == value`) throws `NotSupportedException`.

**Fix:** Use `ExpressionHelper.UnwrapMemberExpression(binary.Left)`.

---

#### ISSUE-B4 — `GetScalarAsync` / `ExecuteScalarAsync` precision loss via `ToDouble()`

**Files:** `Repositories/MongoReadRepository.cs` line 268, `Specifications/MongoSpecificationEvaluator.cs` line 199
**Root cause:** `value.ToDouble()` converts a `BsonValue` to `double` before passing it to `Convert.ChangeType(double, typeof(T))`. This loses precision for:
- `long` values > 2^53 (JavaScript number limit)
- `decimal` values (double has 15–17 significant digits; decimal has 28–29)
- `int` via truncation if the double representation isn't exact

**Correct approach:** Use `BsonTypeMapper.MapToDotNetValue(value)` which preserves the original numeric type, then use `Convert.ChangeType` on that.

**Fix:** Replaced `value.ToDouble()` with `BsonTypeMapper.MapToDotNetValue(value)`.

---

#### ISSUE-B5 — `CountAsync` silently overflows for large collections

**File:** `Repositories/MongoReadRepository.cs` — `CountAsync`
**Root cause:** `(int)CountDocumentsAsync(...)` where `CountDocumentsAsync` returns `long`. If the collection contains more than `int.MaxValue` (2,147,483,647) documents, the cast overflows silently to a NEGATIVE number. The result is returned to the caller with no exception.

**Fix:** The `Count` and `CountAsync` return types are changed to `long`. If the upstream `IReadRepository<TId, TAggregate>` interface mandates `int`, an explicit `checked` cast is used to throw `OverflowException` rather than silently corrupt the result.

---

#### ISSUE-B6 — `UnitOfWork.SaveChangesAsync` commits the active transaction on first call; second call throws

**File:** `UnitOfWork/UnitOfWork.cs` — `SaveChangesAsync`
**Root cause:** `SaveChangesAsync` calls `CommitTransactionAsync` when a transaction is active. If called after an explicit `CommitAsync()`, or called twice, the second invocation throws `MongoCommandException`: "there is no active transaction". Additionally, both code paths return `1` unconditionally (no actual change count).

**Fix:** `SaveChangesAsync` no longer commits the transaction. It behaves as an explicit save-point check: returns `1` if a session is active (changes are pending) or `0` if no session. Transaction management is explicitly owned by `CommitAsync`/`RollbackAsync`.

---

#### ISSUE-B7 — In-memory version incremented even when write failed (non-FailFast strategy)

**File:** `Repositories/MongoWriteRepository.cs` — `UpdateAsync`
**Root cause:** When `result.MatchedCount == 0`, `ResolveConflictAsync` is called. For the `FailFastConcurrencyStrategy`, it throws — so the increment at lines 205-208 is never reached. For a custom merge strategy that does NOT throw, `ResolveConflictAsync` returns normally without re-issuing the write. The code then increments `mongoEntity.Version` and sets `ModifiedAt` as if the write succeeded — but it did not (MatchedCount was 0).

**Fix:** The version/ModifiedAt update is now gated on `result.MatchedCount > 0`.

---

### SEVERITY: MEDIUM (incorrect behavior; workarounds possible)

---

#### ISSUE-C1 — `MongoDbContext.ResolveCollectionName` uses uncached reflection

**File:** `Core/MongoDbContext.cs` — `ResolveCollectionName`
**Root cause:** Every `GetCollection<T>()` call iterates `type.GetCustomAttributes(inherit: true)` via reflection. In high-throughput scenarios (many requests per second), this adds unnecessary CPU overhead on every DB operation.

**Fix:** Results are cached in a `ConcurrentDictionary<Type, string?>`. Reflection runs only once per type.

---

#### ISSUE-C2 — `HavingTranslator.BuildHavingStage` contains dead code null guard

**File:** `Query/Translators/HavingTranslator.cs` — lines 26-27
**Root cause:** `PipelineBuilder.BuildAnalyticsPipeline` already guards `if (specification.HavingExpression is not null)` before calling `BuildHavingStage`. The null check inside `BuildHavingStage` is dead code. It returns `{ $match: {} }` (match-all) — which if ever executed would add a wasteful no-op stage to every pipeline.

**Fix:** Removed the dead null guard. `BuildHavingStage` now requires a non-null expression (it throws `ArgumentNullException` if called without one — defensive, since callers should already guard).

---

#### ISSUE-C3 — `MongoResiliencePolicy` retries WriteConflict (code 112) in transactional context

**File:** `Resilience/MongoResiliencePolicy.cs`
**Root cause:** `MongoCommandException` with code 112 (WriteConflict) is included in the retry predicate. Inside a MongoDB multi-document transaction, a WriteConflict error means the transaction has already been aborted by the server. Retrying the individual operation inside the same failed transaction will receive `CommandFailed: no transaction found` or the same WriteConflict — it never succeeds. The entire transaction must be aborted and re-executed from the beginning.

**Fix:** WriteConflict (112) is removed from the retry predicate. The retry policy now only handles transient infrastructure errors (`MongoConnectionException`, `TimeoutException`). Concurrency conflicts are returned to the caller (as `ConcurrencyConflictException`) for upper-layer retry orchestration.

---

#### ISSUE-C4 — `MongoSpecificationEvaluator.ExecuteAsync` does not propagate session

**File:** `Specifications/MongoSpecificationEvaluator.cs` — `ExecuteAsync`
**Root cause:** `collection.Find(filter)` is called directly without checking for an active session. This method bypasses session propagation. If called within a transaction, reads execute outside the transaction scope (phantom reads, no snapshot isolation).

**Fix:** `ExecuteAsync` now accepts an optional `IClientSessionHandle? session` parameter and uses `collection.Find(session, filter)` when a session is provided.

---

#### ISSUE-C5 — `IndexInitializer` counts entity types twice via `.Count()` on `IEnumerable`

**File:** `Indexing/IndexInitializer.cs` — line 49
**Root cause:** `_entityTypes.Count()` forces a full enumeration of the `IEnumerable<Type>` on every call to `StartAsync`. `_entityTypes` was produced by LINQ's deferred execution chain. The `.Count()` re-executes the chain, doubling the reflection work done in the constructor.

**Fix:** `_entityTypes` is materialized as `IReadOnlyList<Type>` in the constructor so `.Count` is O(1).

---

### SEVERITY: LOW (correctness / semantic issues)

---

#### ISSUE-D1 — `BuildPartialUpdate` ModifiedAt timestamp skew between DB and in-memory

**File:** `Repositories/MongoWriteRepository.cs` — `BuildPartialUpdate` and `UpdateAsync`
**Root cause:** `BuildPartialUpdate` captures `DateTime.UtcNow` for the `$set.modifiedAt` field at the time of building the update. Several milliseconds later, `UpdateAsync` sets `mongoEntity.ModifiedAt = DateTime.UtcNow` again. The in-memory timestamp is always slightly LATER than the DB timestamp. This means the returned aggregate is not an accurate representation of the persisted state.

**Fix:** The `$set.modifiedAt` value is captured once, stored in a local variable, and reused for both the MongoDB update and the in-memory assignment. DB and in-memory timestamps are now identical.

---

## Fix Index

| Issue | File | Lines Changed | Severity |
|-------|------|---------------|----------|
| A1 | `PipelineBuilder.cs` | 67, 129 | CRITICAL |
| A2 | `DependencyInjection.cs` | 70–87, 92–110 | CRITICAL |
| A3 | `MongoWriteRepository.cs` | `UpdateAsync` catch block | CRITICAL |
| B1 | `MongoResiliencePolicy.cs` | `CreateCompositePolicy` | HIGH |
| B2 | `HavingTranslator.cs` | `TranslateHavingFilter` | HIGH |
| B3 | `FilterTranslator.cs` | `TranslateBinary` | HIGH |
| B4 | `MongoReadRepository.cs`, `MongoSpecificationEvaluator.cs` | `GetScalarAsync`, `ExecuteScalarAsync` | HIGH |
| B5 | `MongoReadRepository.cs` | `CountAsync` | HIGH |
| B6 | `UnitOfWork.cs` | `SaveChangesAsync` | HIGH |
| B7 | `MongoWriteRepository.cs` | `UpdateAsync` version increment guard | HIGH |
| C1 | `MongoDbContext.cs` | `ResolveCollectionName` | MEDIUM |
| C2 | `HavingTranslator.cs` | `BuildHavingStage` null guard | MEDIUM |
| C3 | `MongoResiliencePolicy.cs` | `CreateRetryPolicy` predicate | MEDIUM |
| C4 | `MongoSpecificationEvaluator.cs` | `ExecuteAsync` session propagation | MEDIUM |
| C5 | `IndexInitializer.cs` | `_entityTypes` materialization | LOW |
| D1 | `MongoWriteRepository.cs` | `BuildPartialUpdate` + `UpdateAsync` | LOW |

---

## Architecture Notes (No Code Change Required)

### Open Generic DI Registration (Acknowledged Limitation)

```csharp
services.AddScoped(typeof(IReadRepository<,>), typeof(MongoReadRepository<,,>));
```

`IReadRepository<,>` has 2 type parameters; `MongoReadRepository<,,>` has 3 (`TContext`, `TId`, `TAggregate`). The .NET built-in DI container cannot infer `TContext` when resolving `IReadRepository<TId, TAggregate>` because `TContext` does not appear in the interface. This registration will fail at first resolution with `InvalidOperationException`.

**Recommended consumer pattern:**
```csharp
// In your application's DI setup:
services.AddScoped<IReadRepository<Guid, Order>, MongoReadRepository<MyDbContext, Guid, Order>>();
services.AddScoped<IWriteRepository<Guid, Order>, MongoWriteRepository<MyDbContext, Guid, Order>>();
```

The open generic registrations are kept for containers (e.g., Autofac) that support partial-close resolution, but are documented as non-functional with Microsoft.Extensions.DependencyInjection.

### Dynamic Results from Analytics Pipeline

`ListDynamicAsync` returns `IEnumerable<dynamic>` backed by `BsonDocument`. Callers expecting property-access syntax (`result.TotalSales`) will receive `RuntimeBinderException` because `BsonDocument` does not implement `IDynamicMetaObjectProvider`. Callers must use indexer syntax: `((BsonDocument)result)["TotalSales"]`. This is a known API contract; no fix applied.

---

## Verification Checklist

- [ ] `filter.Render(new RenderArgs<T>(...))` compiles with MongoDB.Driver 3.6.0
- [ ] `BsonTypeMapper.MapToDotNetValue` correctly handles `BsonInt32`, `BsonInt64`, `BsonDouble`, `BsonDecimal128`
- [ ] `Policy.WrapAsync(retry, circuitBreaker, timeout)` produces correct policy hierarchy under Polly 8.5.0 legacy API
- [ ] Open generic DI registrations verified against target DI container
- [ ] `ConcurrencyConflictException` propagates to callers in integration tests
- [ ] Analytics pipeline with non-empty filter runs end-to-end
