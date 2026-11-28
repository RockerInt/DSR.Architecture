# MongoDB Persistence Layer — Final Hardening Audit

> **Date**: 2026-04-08
> **Scope**: All files under `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/`
> **Auditor**: Principal Engineer Pass
> **Status**: FINDINGS + FIXES APPLIED

---

## Summary

| Severity | Count | Category |
|----------|-------|----------|
| CRITICAL | 7 | Data loss / transaction broken / race condition |
| HIGH | 4 | Silent failures / performance / incorrect behavior |
| MEDIUM | 3 | Architectural weaknesses |

---

## CRITICAL BUGS

---

### BUG-01 · Audit Fields Set AFTER Insert — Inconsistency and Latent Corruption

**File**: `Repositories/MongoWriteRepository.cs` lines 82–98
**Severity**: CRITICAL

**Problem**: In `AddAsync`, `CreatedAt` and `Version` are mutated on the in-memory entity **after** `InsertOneAsync` completes. `AddRangeAsync` does the correct inverse (sets fields before insert). The inconsistency is a latent corruption: an entity modified before being passed to `AddAsync` could carry a stale `Version` or `CreatedAt` into MongoDB before the post-insert overwrite.

```csharp
// WRONG — fields set AFTER insert
await Collection.InsertOneAsync(Context.Session, aggregate, ...);
mongoEntity.CreatedAt = DateTime.UtcNow;  // too late
mongoEntity.Version = 1;                  // too late
```

**Fix**: Set audit fields **before** the insert, matching the `AddRangeAsync` pattern.

---

### BUG-02 · `BuildPartialUpdate` Is A Stub — All Domain Changes Are Lost

**File**: `Repositories/MongoWriteRepository.cs` lines 290–299
**Severity**: CRITICAL — DATA LOSS

**Problem**: `BuildPartialUpdate` only emits `$inc version` and `$set modifiedAt`. It does NOT include any domain fields. `UpdateAsync` succeeds with `MatchedCount=1` and increments the version, but persists **zero domain changes**. The comment "simplified version" confirms it was never finished.

```csharp
// WRONG — only version + timestamp, no domain data
var update = Builders<TAggregate>.Update
    .Inc(e => ((IMongoEntity<TId>)e).Version, 1)
    .Set(e => ((IMongoEntity<TId>)e).ModifiedAt, DateTime.UtcNow);
// missing: all actual property updates
return update;
```

**Fix**: Serialize the aggregate to `BsonDocument` using the registered serializers (which apply camelCase conventions), then build a `$set` from all elements except `_id`, `version`, `createdAt`, `modifiedAt`.

```csharp
private UpdateDefinition<TAggregate> BuildPartialUpdate(TAggregate aggregate)
{
    var doc = aggregate.ToBsonDocument();
    var builder = Builders<TAggregate>.Update;
    var updates = new List<UpdateDefinition<TAggregate>>
    {
        builder.Inc(e => ((IMongoEntity<TId>)e).Version, 1),
        builder.Set(e => ((IMongoEntity<TId>)e).ModifiedAt, DateTime.UtcNow)
    };

    var excluded = new HashSet<string> { "_id", "version", "createdAt", "modifiedAt" };
    foreach (var element in doc.Elements)
    {
        if (!excluded.Contains(element.Name))
            updates.Add(builder.Set(element.Name, element.Value));
    }

    return builder.Combine(updates);
}
```

---

### BUG-03 · Session Never Propagated from UnitOfWork to MongoDbContext — Transactions Broken

**File**: `UnitOfWork/UnitOfWork.cs` line 53, `UnitOfWork/MongoUnitOfWork.cs` line 47
**Severity**: CRITICAL — TRANSACTIONS NEVER EXECUTE

**Problem**: `BeginTransactionAsync` calls `_context.Client.StartSessionAsync()` directly, storing the session in the UoW's own `_session` field. `MongoDbContext._session` is never updated. Repositories check `Context.Session is not null` (the **context's** property). Result: all repository operations always run outside any transaction.

```csharp
// WRONG — bypasses the context's session tracking
_session = await _context.Client.StartSessionAsync(cancellationToken: cancellationToken);
```

**Fix**: Use `_context.StartSessionAsync()` which updates `MongoDbContext._session` and returns the handle:

```csharp
_session = await _context.StartSessionAsync(cancellationToken);
_session.StartTransaction();
```

---

### BUG-04 · `SaveChangesAsync` Commits a Session It Never Started

**File**: `UnitOfWork/UnitOfWork.cs` lines 90–98, `UnitOfWork/MongoUnitOfWork.cs` lines 83–92
**Severity**: CRITICAL — TRANSACTIONS NEVER COMMIT

**Problem**: `SaveChangesAsync` commits `_context.Session` (the context's session). Due to BUG-03, `_context.Session` is always null, so `HasActiveSession` is always false and no commit ever executes. After fixing BUG-03, this becomes correct only if `CommitAsync` hasn't already been called.

---

### BUG-05 · Outbox `AddAsync` Not Transaction-Aware — Atomicity Violated

**File**: `Outbox/MongoOutboxRepository.cs` lines 34–45
**Severity**: CRITICAL — OUTBOX GUARANTEE BROKEN

**Problem**: `IOutboxRepository.AddAsync` inserts without a session. The fundamental guarantee of the outbox pattern is that the outbox write is in the **same transaction** as the domain write. Without this, a successful domain write + failed outbox write (or vice versa) breaks at-least-once delivery.

**Fix**: Accept an optional `IClientSessionHandle?` parameter in `AddAsync` and propagate it to `InsertOneAsync`. Update the interface accordingly.

```csharp
Task<Result> AddAsync(
    OutboxMessage message,
    IClientSessionHandle? session = null,
    CancellationToken cancellationToken = default);
```

---

### BUG-06 · `GetPendingAsync` TOCTOU Race Condition — Duplicate Processing

**File**: `Outbox/MongoOutboxRepository.cs` lines 51–88
**Severity**: CRITICAL — MESSAGE PROCESSED MULTIPLE TIMES

**Problem**: The Find → UpdateMany sequence is NOT atomic. Multiple dispatcher instances reading simultaneously will claim the same messages:

1. Instance A: `Find(Pending)` → [msg1, msg2, msg3]
2. Instance B: `Find(Pending)` → [msg1, msg2, msg3] (before A updates)
3. Both dispatch all 3 messages

**Fix**: Use `FindOneAndUpdate` per message for an atomic claim, or wrap in a transaction. `FindOneAndUpdate` is atomic at the document level and does not require a replica set for atomicity.

```csharp
// Per message — atomic, no transaction required
var options = new FindOneAndUpdateOptions<OutboxMessage>
{
    ReturnDocument = ReturnDocument.After,
    Sort = Builders<OutboxMessage>.Sort.Ascending(m => m.CreatedAt)
};
for (int i = 0; i < maxCount; i++)
{
    var msg = await _collection.FindOneAndUpdateAsync(filter, update, options, cancellationToken);
    if (msg is null) break;
    claimed.Add(msg);
}
```

---

### BUG-07 · C# Property Names Used as BSON Field References — All Aggregations Return Empty

**Files**: `Query/Translators/ExpressionHelper.cs`, `GroupByTranslator.cs`, `SortTranslator.cs`, `ProjectionTranslator.cs`
**Severity**: CRITICAL — SILENT WRONG RESULTS

**Problem**: `ExpressionHelper.GetFieldName` returns `member.Member.Name` (C# PascalCase). `MongoDbConfigurator` registers `CamelCaseElementNameConvention`, so documents are stored with camelCase field names. All manually built `BsonDocument` pipeline stages reference nonexistent PascalCase fields.

Examples:
- C# `OrderDate` → stored as `orderDate` → pipeline references `$OrderDate` → null
- `$group { _id: "$Category" }` → no match → empty groups

`Builders<T>.Filter.Where(expression)` is NOT affected (driver applies conventions internally). Only manual `BsonDocument` construction is broken.

**Fix**: Apply camelCase conversion in `ExpressionHelper.GetFieldName`:

```csharp
public static string GetFieldName(Expression expression)
{
    var member = UnwrapMemberExpression(expression);
    if (member is not null)
        return ToCamelCase(member.Member.Name);

    throw new NotSupportedException(
        $"Expression type '{expression.GetType().Name}' is not supported.");
}

private static string ToCamelCase(string name)
    => string.IsNullOrEmpty(name) ? name : char.ToLowerInvariant(name[0]) + name[1..];
```

**Note**: Having/sort references to `$group` output aliases must NOT be camelCase'd — aliases are output field names controlled by the user. In `HavingTranslator`, `left.Member.Name` references an alias (output field), not a source document field — leave as-is.

---

## HIGH SEVERITY BUGS

---

### BUG-08 · `FilterTranslator.TranslateBinary` Silent Empty Fallback — Data Exposure

**File**: `Query/Translators/FilterTranslator.cs` lines 47–51
**Severity**: HIGH — SILENT WRONG BEHAVIOR

**Problem**: Unsupported `NodeType` returns `Builders<T>.Filter.Empty` (matches ALL documents). Unsupported left-expression also returns `Empty`. This violates the hard requirement of "NO silent fallback" and could expose all records when a filter expression is not translated.

**Fix**: Throw for unsupported expressions:

```csharp
_ => throw new NotSupportedException($"Binary operator '{binary.NodeType}' is not supported in filters.")
```

```csharp
throw new InvalidOperationException(
    $"Cannot translate binary expression with left operand '{left.GetType().Name}'. " +
    "Only MemberExpression is supported.");
```

---

### BUG-09 · `GetAsync` Loads Full Collection Into Memory Before Applying Cardinality

**File**: `Repositories/MongoReadRepository.cs` lines 122–133
**Severity**: HIGH — PERFORMANCE + CORRECTNESS

**Problem**: `Collection.Find(filter).ToListAsync()` fetches ALL matching documents, then applies `FirstOrDefault` / `SingleOrDefault` in C#. For large collections this is catastrophic. `SingleOrDefault` in C# on a server-loaded list also loses the semantic error when multiple documents match.

**Fix**: Apply `.Limit()` before `ToListAsync` based on cardinality:

```csharp
var queryLimit = specification.SpecCardinality switch
{
    SpecificationResultCardinality.First => 1,
    SpecificationResultCardinality.FirstOrDefault => 1,
    SpecificationResultCardinality.Single => 2,   // fetch 2 to detect ambiguity
    SpecificationResultCardinality.SingleOrDefault => 2,
    _ => (int?)null
};

var query = Collection.Find(filter);
if (queryLimit.HasValue)
    query = query.Limit(queryLimit.Value);

var results = await query.ToListAsync(cancellationToken);

if (specification.SpecCardinality is SpecificationResultCardinality.Single
    or SpecificationResultCardinality.SingleOrDefault
    && results.Count > 1)
    throw new InvalidOperationException($"Sequence contains more than one element for {typeof(TAggregate).Name}.");
```

---

### BUG-10 · `ExtractConstantValue` Throws on Closure-Captured Variables

**File**: `Query/Translators/ExpressionHelper.cs` lines 69–78
**Severity**: HIGH — MOST REAL-WORLD QUERIES FAIL

**Problem**: The most common LINQ pattern `x => x.Name == localVariable` compiles the captured variable as a `MemberExpression` on a `ConstantExpression` (the compiler-generated closure class). `ExtractConstantValue` only handles raw `ConstantExpression`, so any specification using a variable — rather than an inline literal — throws `NotSupportedException`.

**Fix**: Compile and invoke the expression when it's a `MemberExpression`:

```csharp
if (expression is MemberExpression member)
{
    try
    {
        return Expression.Lambda(expression).Compile().DynamicInvoke();
    }
    catch (Exception ex)
    {
        throw new NotSupportedException(
            $"Cannot extract value from expression '{expression}'. " +
            "Ensure the expression references a captured variable or constant.", ex);
    }
}
```

---

### BUG-11 · Pipeline Builder Emits Invalid Stages Without Validation

**File**: `Query/Translators/PipelineBuilder.cs`
**Severity**: HIGH — RUNTIME MONGODB ERRORS

**Problem**: No guard rails on stage combinations:
- `HavingExpression != null` with `GroupByExpression == null` → `$match` added with no preceding `$group` → MongoDB error
- `Skip`/`Take` without `OrderBy` → non-deterministic pagination results
- No explicit error, just a broken pipeline sent to MongoDB

**Fix**: Add guards at the top of `BuildAnalyticsPipeline`:

```csharp
if (specification.HavingExpression is not null && specification.GroupByExpression is null)
    throw new InvalidOperationException(
        "Having requires a GroupBy expression. Define GroupBy before using Having.");

if ((specification.Skip.HasValue || specification.Take.HasValue)
    && specification.OrderByExpression is null
    && specification.OrderByDescendingExpression is null)
    throw new InvalidOperationException(
        "Skip/Take requires an OrderBy expression to ensure deterministic pagination.");
```

---

## MEDIUM SEVERITY — ARCHITECTURAL WEAKNESSES

---

### WEAK-01 · Resilience Policy Defined But Never Applied

**File**: `Resilience/MongoResiliencePolicy.cs` (referenced nowhere)
**Severity**: MEDIUM

**Problem**: `MongoResiliencePolicy` with retry, timeout, and circuit breaker is a complete dead-code module. Zero MongoDB operations in repositories, evaluators, or outbox are wrapped in any resilience policy. Transient failures (connection drops, write conflicts code 112) are not retried.

**Fix**: Apply composite policy to critical operations in `MongoWriteRepository` and `MongoOutboxRepository`. The policy factory is static, so create it once per repository instance and wrap execute calls.

---

### WEAK-02 · Outbox Retry Has No Backoff Delay — Tight Retry Loop

**File**: `Outbox/OutboxDispatcher.cs` line 133, `Outbox/MongoOutboxRepository.cs` lines 118–140
**Severity**: MEDIUM

**Problem**: `MarkFailedAsync` resets `Status = Pending` immediately. The next poll (1 second later) will pick it up again. A persistently failing message generates constant noise at full polling rate. The `ScheduledAt` field exists on `OutboxMessage` but is never written during retry.

**Fix**: Pass `scheduledAt` to `MarkFailedAsync` using exponential backoff:

```csharp
// In HandleFailureAsync
var backoffSeconds = (int)Math.Pow(2, message.RetryCount); // 1, 2, 4, 8, 16 seconds
var scheduledAt = DateTime.UtcNow.AddSeconds(backoffSeconds);
await _repository.MarkFailedAsync(message.Id, error, scheduledAt, cancellationToken);
```

Update `IOutboxRepository.MarkFailedAsync` to accept `DateTime scheduledAt` and set `ScheduledAt` on the document.

---

### WEAK-03 · `MongoDbContext` Not `IDisposable` — Session Leak

**File**: `Core/MongoDbContext.cs`
**Severity**: MEDIUM

**Problem**: `MongoDbContext` holds `IClientSessionHandle? _session` with a manual `DisposeSession()` method. It does not implement `IDisposable`, so DI container teardown will not dispose the session. Callers must remember to call `DisposeSession()` explicitly.

**Fix**: Implement `IDisposable`:

```csharp
public void Dispose()
{
    DisposeSession();
    GC.SuppressFinalize(this);
}
```

---

## Issues NOT Requiring Code Changes

| # | Observation | Decision |
|---|-------------|----------|
| DI-01 | Open generic `AddScoped(typeof(IReadRepository<,>), typeof(MongoReadRepository<,,>))` — arity mismatch. DI container cannot map 2-param interface to 3-param implementation automatically. This is by design as a library: consumers register their concrete context explicitly. Document as limitation. | Accept |
| DI-02 | `OutboxDispatcher` registered Singleton, `IOutboxRepository` registered Scoped. Dispatcher should use `IServiceScopeFactory` to create a scope per batch | Noted for WEAK-01 fix |

---

## Fix Application Order

1. BUG-07 — `ExpressionHelper.GetFieldName` (camelCase) — affects all translators
2. BUG-10 — `ExpressionHelper.ExtractConstantValue` (closure support)
3. BUG-08 — `FilterTranslator.TranslateBinary` (remove silent fallback)
4. BUG-11 — `PipelineBuilder` (validation guards)
5. BUG-02 — `MongoWriteRepository.BuildPartialUpdate` (full $set)
6. BUG-01 — `MongoWriteRepository.AddAsync` (audit fields before insert)
7. BUG-09 — `MongoReadRepository.GetAsync` (server-side limit by cardinality)
8. BUG-03 — `UnitOfWork.BeginTransactionAsync` (session propagation)
9. BUG-05 — `IOutboxRepository` + `MongoOutboxRepository.AddAsync` (session param)
10. BUG-06 — `MongoOutboxRepository.GetPendingAsync` (atomic claim)
11. WEAK-02 — `OutboxDispatcher` + `IOutboxRepository.MarkFailedAsync` (backoff)
12. WEAK-03 — `MongoDbContext` (IDisposable)
