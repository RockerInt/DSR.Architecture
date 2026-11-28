# EF Core Persistence Layer: Production-Hardened Execution Strategy

**Version:** 4.0
**Date:** 2026-04-09
**Based on:** EF-Refactor-Plan3.md (v3.0) + EF-Project-Review.md (Architecture Score: 6.5/10)
**Target:** v2.0.0 of `Dsr.Architecture.Infrastructure.Persistence.EntityFramework`
**Audience:** CTO, Staff+ Engineers, Security & Compliance

---

## 1. Executive Summary

The EF Core persistence layer is architecturally sound but burdened by **~1,300 lines of dual-pipeline migration scaffolding (40% of codebase)**, reflection-heavy aggregation paths, and sync-over-async APIs that pose thread pool starvation risks under load.

**This plan upgrades the v3.0 roadmap** with architectural decision traceability, domain impact analysis, data consistency guarantees, API governance, advanced validation, and a long-term extensibility model. It is designed to survive audits, scale reviews, and multi-year evolution.

**What stays from v3.0:** Epics 1-6, stories, timeline, testing strategy, rollback plan -- all remain valid and are retained. This document adds the missing layers needed for production-grade excellence.

**What is new in v4.0:**

| Section | Purpose |
| --- | --- |
| Architectural Decision Records (ADRs) | Traceability for every major design choice |
| Domain Impact Analysis | How refactoring affects aggregates, events, invariants |
| Data Consistency & Concurrency Strategy | Optimistic concurrency, conflict resolution, multi-context guarantees |
| API Governance & Versioning | Public vs internal, deprecation lifecycle, backward compat |
| Advanced Testing Strategy | Contract tests, snapshot SQL, mutation testing |
| Deep Validation Strategy | Proving zero behavioral divergence with data |
| Roll Forward Strategy | What to do when rollback is not possible |
| Long-Term Architecture (post-v2.0) | Extensibility model, complexity avoidance |
| AI-Assisted Engineering | Leveraging AI for validation, generation, regression detection |

**Expected outcome (unchanged from v3.0):**

- Architecture score: 6.5/10 --> 8.5/10
- Source lines: 3,200 --> ~1,800 (~44% reduction)
- Reflection call sites: 12+ --> 0
- Execution pipelines: 2 --> 1
- Feature flags: 6 --> 3

---

## 2. Architectural Decision Records (ADRs)

### ADR-001: Consolidate to Single Specification Evaluator Pipeline

**Status:** Accepted

**Context:** Two complete, independent execution pipelines coexist: `AutoCompiledSpecificationExecutor` (OLD, 398 lines) and `SpecificationEvaluator` (NEW, 379 lines). Both build queries, both handle aggregations, both are registered in DI with decorator chains. The dual pipeline accounts for ~780 lines of duplicated logic and creates a persistent maintenance drift risk -- any bug fix must be applied in two places.

**Decision:** Promote `ISpecificationEvaluator` as the sole execution interface. Remove `ICompiledSpecificationExecutor` and all its implementations (`AutoCompiledSpecificationExecutor`, `CanarySpecificationExecutor`). Have `SpecificationEvaluator` delegate query building to the single `SpecificationQueryBuilder.BuildQuery()`.

**Alternatives considered:**

1. **Keep both, share query builder:** Extract shared query building but keep both interfaces. Rejected: still two code paths to reason about; half the benefit for marginal reduction in risk.
2. **Keep old pipeline, delete new:** The old pipeline is battle-tested. Rejected: the new pipeline already supports `SpecCardinality`, is cleaner, and has been validated via shadow/canary. Rolling backward increases long-term debt.
3. **Abstract both behind a common base class:** Rejected: adds a third abstraction layer; increases coupling without reducing the pipeline count.

**Trade-offs:**

- (+) Single code path reduces cognitive load and maintenance burden by ~600 lines
- (+) Eliminates maintenance drift between two query-building implementations
- (+) `SpecCardinality` support comes standard (not gated behind feature flag)
- (-) Breaking change: consumers depending on `ICompiledSpecificationExecutor` must migrate
- (-) Shadow/canary comparison infrastructure is lost (acceptable: it served its purpose)

**Rationale:** The new pipeline has been validated for 2+ weeks via shadow mode with zero divergences. The dual-pipeline design was correct during migration but is now pure liability. Consolidation removes the single largest source of complexity in the codebase.

---

### ADR-002: Async-Only Public API

**Status:** Accepted

**Context:** Every sync method in `ReadEFRepository` (8 methods) and `WriteEFRepository` (6 methods) calls `.GetAwaiter().GetResult()`. Under ASP.NET Core's `SynchronizationContext`-free model, this won't deadlock per se, but it blocks a ThreadPool thread for the duration of every I/O operation. Under load, this leads to thread pool starvation and cascading latency increases.

**Decision:** Remove all synchronous methods from repository interfaces and implementations. Async-only API surface.

**Alternatives considered:**

1. **Mark `[Obsolete]` only, keep indefinitely:** Rejected: leaves the risk in production; consumers with good intent still call sync paths.
2. **Use `Task.Run` wrappers for sync methods:** Rejected: still consumes a thread; adds deceptive "async wrapping" that hides the actual blocking.
3. **Provide a `SyncAdapter<T>` utility:** Considered as a transitional measure. If consumers absolutely cannot migrate, they can implement their own `Task.Run` wrapper outside the library. We will not ship it as part of the library to avoid legitimizing sync-over-async.

**Trade-offs:**

- (+) Eliminates thread pool starvation risk entirely
- (+) Reduces API surface area by 14 methods (cleaner, less ambiguous)
- (-) Breaking change: all sync callers must migrate
- (-) Consumers in non-async contexts (console apps, legacy code) lose convenience

**Rationale:** This is an infrastructure library consumed by application layers that should always be async. The risk of thread pool starvation in production outweighs the convenience of sync methods. Ship deprecation in v1.1.0, remove in v2.0.0.

---

### ADR-003: Static Dispatch for Aggregations (No Reflection)

**Status:** Accepted

**Context:** Both pipelines use `typeof(EntityFrameworkQueryableExtensions).GetMethods().Where(...).First().MakeGenericMethod(...).Invoke(...)` to dynamically dispatch `Sum`, `Avg`, `Min`, `Max` calls. This is ~80 lines of fragile reflection duplicated across pipelines. It breaks silently when EF Core upgrades change method signatures (new overloads, parameter reordering).

**Decision:** Create `AggregationDispatcher` with a `(ReturnType, AggregationType)` type-switch that calls EF Core extension methods directly. Support `int`, `long`, `decimal`, `double`, `float`. Throw `NotSupportedException` for unsupported types with an actionable error message.

**Alternatives considered:**

1. **Source generators:** Generate dispatch code at compile time from specification metadata. Rejected: adds build complexity; overkill for ~5 numeric types x 4 operations.
2. **Expression tree rewriting:** Build the aggregation expression dynamically at the LINQ level. Rejected: complex, harder to debug, and doesn't eliminate the fundamental dispatch problem.
3. **Keep reflection, add version pinning:** Pin EF Core version and add integration tests that verify reflection targets exist. Rejected: fragile; defers the problem to every EF Core upgrade cycle.

**Trade-offs:**

- (+) Compile-time safety: unsupported type/operation combinations fail at build time
- (+) ~5x faster than reflection dispatch (no `GetMethods()` scanning)
- (+) Single location to add new types or operations
- (-) Switch statement must be updated manually when new numeric types are needed (rare: .NET numeric types are stable)
- (-) Slightly more verbose than a generic reflection dispatch for the happy path

**Rationale:** Reflection is the antithesis of the compiled query optimization the library provides. Static dispatch is simple, fast, safe, and maintainable.

---

### ADR-004: ExecuteDeleteAsync for Bulk Removes

**Status:** Accepted

**Context:** `RemoveRangeAsync` currently materializes all matching entities into memory (`ToListAsync`), then calls `RemoveRange`. For large result sets (1K+ entities), this is O(n) memory and generates SELECT + DELETE SQL.

**Decision:** Use `ExecuteDeleteAsync` (EF Core 7+) for `RemoveRangeAsync`. This generates a single server-side `DELETE FROM ... WHERE` statement without materializing entities.

**Alternatives considered:**

1. **Keep current implementation, add batch size parameter:** Rejected: still materializes entities; just in smaller batches. O(n) memory becomes O(batchSize) but total SQL round-trips increase.
2. **Offer both paths via method overload:** `RemoveRangeAsync` uses `ExecuteDeleteAsync`, `RemoveRangeTrackedAsync` materializes. Rejected: API surface bloat for a niche use case.

**Trade-offs:**

- (+) Constant memory usage regardless of result set size
- (+) Single SQL statement instead of SELECT + DELETE
- (+) Dramatically faster for large deletes (10x+ for 1K+ entities)
- (-) **Bypasses change tracker**: domain events attached to removed entities will NOT fire
- (-) EF Core interceptors (`SaveChanges` pipeline) are not invoked
- (-) Requires EF Core 7+ (already a dependency)

**When NOT to use `ExecuteDeleteAsync`:**

- When domain events must fire on deletion (e.g., `OrderCancelled` event)
- When cascade deletes through navigation properties require change tracker awareness
- When audit logging relies on `SaveChanges` interceptors
- When optimistic concurrency tokens (`RowVersion`) must be checked per entity

**Mitigation:** Document the trade-off in XML docs. For aggregate roots that produce domain events on deletion, consumers should use `RemoveAsync` (single entity, tracked) instead.

---

### ADR-005: Bounded Compiled Query Cache by Default

**Status:** Accepted

**Context:** The default `CompiledQueryCache` uses an unbounded `ConcurrentDictionary`. In systems with dynamic filtering (e.g., user-defined search criteria generating unique specification shapes), each unique shape creates a permanent cache entry. This is a memory leak in long-running services.

**Decision:** Change `UseBoundedCache` default from `false` to `true`. The bounded cache uses `IMemoryCache` with 10K entry limit and LRU eviction.

**Alternatives considered:**

1. **TTL-based expiration only:** Rejected: stale entries for rarely-used spec shapes still accumulate within the TTL window. Doesn't solve the cardinality problem.
2. **Weak references in ConcurrentDictionary:** Rejected: compiled query delegates are small but the GC behavior is unpredictable; hard to reason about cache effectiveness.

**Trade-offs:**

- (+) Prevents unbounded memory growth
- (+) 10K entries is generous for most applications (covers all realistic spec shapes)
- (-) Cache eviction on hot systems with >10K unique shapes could cause recompilation latency spikes
- (-) LRU overhead is slightly higher than bare `ConcurrentDictionary` (negligible in practice)

**Rationale:** Safety-by-default. Consumers who need unbounded caching can set `UseBoundedCache=false`, but the default should protect against the common failure mode.

---

## 3. Domain Impact Analysis

### 3.1 How Refactoring Affects Domain Events

| Change | Domain Event Impact | Risk | Mitigation |
| --- | --- | --- | --- |
| Pipeline consolidation (Epic 1) | **None.** Domain events are dispatched by `SaveChangesAsync`, not by the query pipeline. Consolidation only affects the read path. | NONE | N/A |
| Remove sync methods (Epic 3) | **None.** Domain events are already dispatched asynchronously. Sync callers were blocking on the same async dispatch. | NONE | N/A |
| `ExecuteDeleteAsync` (Story 4.2) | **HIGH RISK.** Bypasses change tracker entirely. Entities are deleted server-side without being loaded. Any `IDomainEvent` attached to removed entities will NOT fire. | HIGH | Document constraint. Provide guidance: use `RemoveAsync` for aggregate roots with deletion events. Reserve `ExecuteDeleteAsync` for value-object-like bulk deletes (audit logs, expired tokens, etc.). |
| Remove `UpdateAsync` existence check (Story 4.1) | **LOW RISK.** The existence check never interacted with domain events. Removing it means `SaveChangesAsync` throws `DbUpdateConcurrencyException` instead of returning `Result.Invalid`. The domain event dispatch still happens normally for successful updates. | LOW | Document the new exception behavior. |

### 3.2 Aggregate Invariant Safety

| Concern | Current State | Post-Refactor State | Risk |
| --- | --- | --- | --- |
| Aggregate boundaries respected | Repositories are per-aggregate-root. `IReadRepository<TId, TAggregate>` enforces typed access. | **Unchanged.** Generic constraints remain. | NONE |
| Invariant enforcement on write | `WriteEFRepository.UpdateAsync` marks entire entity as `Modified` (all properties). This can silently overwrite properties changed by concurrent writes. | **Unchanged but documented.** See Section 4 for concurrency strategy. | MEDIUM |
| Child entity updates | No explicit support. Callers must load the aggregate, modify children, and save the root. | **Unchanged.** EF Core's change tracker handles child entities through navigation properties. | LOW |
| Specification criteria on aggregate root only | Specifications operate on `TAggregate` (root entity). No direct querying of child entities. | **Unchanged.** `SpecificationQueryBuilder.BuildQuery` still applies `Where(spec.Criteria)` on `DbSet<TAggregate>`. | NONE |

### 3.3 Consistency Rules Impact

| Rule | Impact | Mitigation |
| --- | --- | --- |
| An aggregate root must be loaded in its entirety before modification | **Not enforced by the library.** `ReadEFRepository` returns whatever the specification includes. A specification with no `Include` returns a bare root without children. | Post-refactor: consider adding a `MustIncludeChildren` flag to specifications used for write operations. Defer to v2.1+ (not scope of this refactor). |
| Domain events must be dispatched exactly once per successful save | **Safe.** Domain event dispatch is coupled to `SaveChangesAsync` (via `IMediator` dispatch in the pipeline), not to the query execution path being refactored. | No action needed. |
| Specification composition (And/Or) must preserve criteria semantics | **Risk area.** `SpecificationQueryBuilder.BuildQuery` applies `spec.Criteria` via `Where()`. Combined specifications using `Expression.Invoke` can trigger client-side evaluation if EF Core cannot translate the composed expression. | Add regression test: verify combined specification criteria are translated to SQL without client evaluation warnings. See Section 7 (Validation). |

### 3.4 When NOT to Use Certain Optimizations

| Optimization | Do NOT use when... |
| --- | --- |
| `ExecuteDeleteAsync` | The aggregate root publishes domain events on deletion; cascade deletes require tracker awareness; audit interceptors rely on `SaveChanges` pipeline |
| Compiled queries (complexity > 6) | The specification uses `Expression.Invoke` with complex combinators that may not compile correctly; dynamic projections with runtime-selected members |
| `AsNoTracking` | The query result will be immediately modified and saved back (need change tracking) |
| Bounded cache | System has >10K truly unique specification shapes that are ALL hot paths (rare; typically means the specification design needs review) |

---

## 4. Data Consistency & Concurrency Strategy

### 4.1 Optimistic Concurrency

**Current state:** `WriteEFRepository.UpdateAsync` sets `EntityState.Modified` on all properties. There is NO optimistic concurrency enforcement -- concurrent writes silently overwrite each other (last-write-wins).

**Post-refactor recommendation (document, defer implementation to v2.1):**

```csharp
// Entity base class should support:
public abstract class Entity<TId> : IEntity<TId>
{
    public TId Id { get; protected set; }

    [Timestamp]  // EF Core concurrency token
    public byte[] RowVersion { get; private set; }
}
```

**Strategy matrix:**

| Scenario | Behavior | Implementation |
| --- | --- | --- |
| Concurrent update, same aggregate | `DbUpdateConcurrencyException` at `SaveChangesAsync` | EF Core `[Timestamp]`/`[ConcurrencyCheck]` on entity |
| Concurrent update, different aggregates | No conflict (correct: different aggregate boundaries) | N/A |
| Read-then-update race condition | `RowVersion` mismatch triggers retry or failure | Application layer retry policy |
| Bulk update via specification | Not supported (no `ExecuteUpdateAsync` yet) | Defer to v2.1 |

**Why this is NOT in scope for v2.0:** Adding `RowVersion` to `Entity<TId>` is a domain-level change that requires database migrations across all consumers. The refactoring plan focuses on infrastructure consolidation. However, the design MUST accommodate concurrency tokens -- nothing in the refactored pipeline should prevent their use.

**Verification:** Integration test confirming that `SaveChangesAsync` with a stale `RowVersion` throws `DbUpdateConcurrencyException` (this works today with EF Core; we just need to verify the refactored write path doesn't interfere).

### 4.2 Update Conflict Resolution Strategy

| Conflict Type | Resolution | Owner |
| --- | --- | --- |
| Optimistic concurrency violation | Reload entity, re-apply domain logic, retry save | Application layer (MediatR behavior pipeline) |
| Database constraint violation (unique, FK) | Return error result to caller | Repository (wrapped in `Result.Error`) |
| Transaction timeout | Retry with exponential backoff | Application layer |
| Connection failure mid-transaction | EF Core auto-rollback; retry entire operation | Application layer + Polly integration |

### 4.3 Multi-Context Transaction Guarantees

`MultiContextUnitOfWork` wraps multiple `DbContext` instances in a single `IDbContextTransaction` using a shared connection with execution strategy support.

**Guarantees that MUST be preserved post-refactor:**

1. All contexts within a `MultiContextUnitOfWork` share the same connection string (enforced at runtime; consider compile-time constraint in v2.1)
2. `SaveChangesAsync` on all contexts is called within the transaction scope
3. Failure in ANY context's `SaveChangesAsync` rolls back the entire transaction
4. `DisposeAsync` (new in v2.0) properly disposes all contexts and the transaction

**Failure scenarios and expected behavior:**

| Scenario | Expected Behavior | Verification |
| --- | --- | --- |
| Second context fails after first succeeds | First context changes rolled back | Integration test: verify row count after rollback |
| Connection drops mid-transaction | `TransactionAbortedException`; all changes lost | Integration test with Testcontainers network interruption |
| Context disposed before commit | Transaction rolled back on dispose | Unit test |
| Mixed read/write contexts | Read contexts are not enrolled in transaction | Architecture constraint: document that only write contexts should be enrolled |

### 4.4 SaveChangesAsync and Domain Event Dispatch Ordering

**Critical invariant:** Domain events MUST be dispatched AFTER `SaveChangesAsync` succeeds, not before. This ensures that events reflect committed state.

**Post-refactor verification:**

- The dispatch mechanism (typically via EF Core `SaveChangesInterceptor` or `IMediator` in `UnitOfWork`) is NOT affected by the query pipeline refactoring
- Add an integration test: publish a domain event on save, verify the event handler can read the committed entity from the database

---

## 5. API Governance & Versioning

### 5.1 Public vs Internal API Surface

| API Layer | Visibility | Stability Contract |
| --- | --- | --- |
| `IReadRepository<TId, TAggregate>` | **Public** | Stable. Breaking changes only in major versions. |
| `IWriteRepository<TId, TAggregate>` | **Public** | Stable. Breaking changes only in major versions. |
| `IRepository<TId, TAggregate>` | **Public** | Stable. Composite of read + write. |
| `IUnitOfWork<TContext>` | **Public** | Stable. |
| `ITransactionalUnitOfWork` | **Public** | Stable. |
| `ISpecificationEvaluator` | **Internal** (post-v2.0) | Semi-stable. Consumers should NOT depend on this directly; depend on `IReadRepository`. |
| `SpecificationQueryBuilder` | **Internal** | Unstable. Implementation detail. |
| `AggregationDispatcher` | **Internal** | Unstable. Implementation detail. |
| `CompiledQueryCache` | **Internal** | Unstable. Implementation detail. |
| `PersistenceFeatureFlags` | **Public** (configuration) | Stable properties; new flags may be added in minor versions. |
| `DependencyInjection` (`AddUnifiedPersistence`) | **Public** | Stable method signature; internal registration details may change. |

### 5.2 Breaking Change Strategy

**Versioning policy:** Semantic Versioning 2.0.0

| Change Type | Version Impact | Process |
| --- | --- | --- |
| Remove public interface/method | **Major** (v2.0.0) | Deprecate in previous minor, document migration, provide 1 release cycle |
| Change method signature | **Major** | Same as above |
| Add method to interface | **Minor** (v1.x.0) with default implementation | Consumers may need recompilation but not code changes |
| Behavioral change (e.g., `UpdateAsync` no longer checks existence) | **Minor** with release notes | Document clearly; consider feature flag for transition |
| Internal refactoring | **Patch** (v1.x.y) | No external visibility |

### 5.3 v1.1.0 --> v2.0.0 Deprecation Lifecycle

```
v1.0.5 (current)
  |
  v-- v1.1.0: Deprecation Release
  |   - [Obsolete("Use async methods. Will be removed in v2.0.0")]
  |     on all sync methods
  |   - [Obsolete("Use ISpecificationEvaluator. Will be removed in v2.0.0")]
  |     on ICompiledSpecificationExecutor
  |   - Quick wins (Stories 4.1-4.5) shipped
  |   - No breaking changes
  |
  v-- v2.0.0: Consolidation Release
      - Sync methods removed
      - ICompiledSpecificationExecutor removed
      - Shadow/Canary infrastructure removed
      - Async-only API
      - Bounded cache default
      - AggregationDispatcher (no reflection)
```

### 5.4 Backward Compatibility Contracts

**For v2.0.0, the following contracts are guaranteed:**

1. Any code that depends only on `IReadRepository`, `IWriteRepository`, or `IRepository` and uses async methods will compile without changes
2. `AddUnifiedPersistence<TContext>()` method signature is unchanged
3. `PersistenceFeatureFlags` retains `UseBoundedCache`, `EnforceSpecCardinality`, `EnableCanonicalCacheKeys` with the same types and semantics
4. Specification classes (`Specification<TId, TAggregate>`) are unchanged (domain layer, not part of this package)
5. `IUnitOfWork<TContext>` adds `IAsyncDisposable` (additive, not breaking)

**Migration guide deliverables (Story in Epic 5):**

- Search-and-replace instructions for `ICompiledSpecificationExecutor` --> `ISpecificationEvaluator`
- Sync-to-async migration patterns
- `UpdateAsync` behavioral change documentation
- `RemoveRangeAsync` change tracker bypass documentation

---

## 6. Advanced Testing Strategy

### 6.1 Contract Tests: Old vs New Pipeline Equivalence

**Purpose:** Prove that the consolidated pipeline produces identical results to the old pipeline for every query shape.

**Approach:**

```csharp
[Theory]
[MemberData(nameof(AllSpecificationShapes))]
public async Task Pipeline_Equivalence_Test<TAggregate>(
    ISpecification<Guid, TAggregate> specification)
{
    // Arrange: seed database with deterministic data
    await SeedTestData();

    // Act: execute via old pipeline
    var oldResult = await _oldExecutor.ExecuteAsync(specification);

    // Act: execute via new pipeline
    var newResult = await _newEvaluator.ExecuteListAsync(specification);

    // Assert: identical results
    newResult.Should().BeEquivalentTo(oldResult,
        options => options.WithStrictOrdering());
}
```

**Specification shapes to cover:**

| Shape | Criteria | Includes | Ordering | Paging | Aggregation |
| --- | --- | --- | --- | --- | --- |
| Bare minimum | Single property filter | None | None | None | None |
| Full graph | Multi-property filter | 2+ includes | OrderBy + Skip + Take | Yes | None |
| Scalar | Range filter | None | None | None | Sum/Avg/Min/Max |
| Analytics | GroupBy | None | None | None | GroupBy + Sum + Count |
| Composed | `spec1.And(spec2)` | Inherited | Inherited | None | None |
| Empty criteria | `_ => true` | None | OrderByDescending | None | None |
| No results | `_ => false` | None | None | None | None |

**When to run:** In CI during Sprint 2 (pipeline consolidation). Keep running until old pipeline is deleted. Then archive the tests.

### 6.2 Snapshot Testing for Generated SQL

**Purpose:** Detect unintended SQL changes when modifying query building logic.

**Approach:** Use [Verify](https://github.com/VerifyTests/Verify) to snapshot the SQL generated by `SpecificationQueryBuilder.BuildQuery()`.

```csharp
[Fact]
public async Task ListAsync_WithCriteriaAndOrdering_GeneratesExpectedSql()
{
    var spec = new OrderByStatusSpec(OrderStatus.Pending);
    var query = _queryBuilder.BuildQuery(_dbContext.Orders, spec);

    var sql = query.ToQueryString();

    await Verify(sql);  // Stored in .verified.txt file
}
```

**Snapshots to capture:**

- Simple criteria (WHERE clause)
- Criteria + Include (JOIN)
- Criteria + OrderBy + Skip + Take (ORDER BY ... OFFSET ... FETCH)
- Composed specification (AND / OR in WHERE)
- Scalar aggregation (SELECT SUM/AVG/MIN/MAX)
- GroupBy with Having (GROUP BY ... HAVING)

**When to update snapshots:** Only when a SQL change is intentional. PR reviewers should verify snapshot diffs.

### 6.3 Mutation Testing Strategy

**Purpose:** Verify that tests actually catch bugs, not just exercise code paths.

**Tool:** [Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/)

**Targets (mutation score > 80%):**

| Component | Mutations to Catch |
| --- | --- |
| `SpecificationQueryBuilder.BuildQuery()` | Removing `Where`, `OrderBy`, `Skip`, `Take`, `Include` clauses |
| `AggregationDispatcher` | Swapping `Sum`/`Avg`/`Min`/`Max`; wrong return type |
| `SpecificationEvaluator.ExecuteSingleAsync` | Removing cardinality checks (`First` vs `Single`) |
| `WriteEFRepository.UpdateAsync` | Removing `EntityState.Modified` assignment |

**When to run:** Weekly in CI (mutation testing is slow). Gate on mutation score for `AggregationDispatcher` and `SpecificationQueryBuilder` (these are the most critical new paths).

### 6.4 Edge-Case Scenarios

| Scenario | Expected Behavior | Test Type |
| --- | --- | --- |
| Specification with `null` Criteria | Returns all entities (no WHERE clause) | Unit |
| Specification with `Expression.Invoke` (combined specs) | Translates to SQL without client evaluation | Integration |
| `ExecuteDeleteAsync` on empty result set | Returns 0 deleted rows, no error | Integration |
| `ExecuteScalarAsync` (Sum) on empty result set | Returns 0 (default for `int`), not exception | Integration |
| `ListAsync` with `Take(0)` | Returns empty list, not error | Unit |
| Concurrent `UpdateAsync` on same entity (no RowVersion) | Last write wins (no error) | Integration |
| Concurrent `UpdateAsync` on same entity (with RowVersion) | `DbUpdateConcurrencyException` on second write | Integration |
| Specification ordering: both `OrderBy` AND `OrderByDescending` set | Only `OrderBy` applies (post-fix, `else if`) | Unit |
| Compiled query cache at capacity (10K) | LRU eviction; new query still works | Integration |
| Aggregate with no primary key configured | `InvalidOperationException` at query time (EF Core behavior) | Integration (negative test) |

---

## 7. Deep Validation Strategy

### 7.1 Proving Zero Behavioral Divergence

**Goal:** Mathematical certainty that the consolidated pipeline produces identical results to the old pipeline for all query shapes in the production workload.

**Three-layer validation:**

#### Layer 1: Static Analysis

- Diff `SpecificationEvaluator.Apply()` against `SpecificationQueryBuilder.BuildQuery()` line-by-line
- Verify that every clause (Where, OrderBy, Skip, Take, Include, AsNoTracking, AsSplitQuery) is applied in the same order
- Verify that the `else if` fix for ordering is the ONLY behavioral difference
- **Deliverable:** Side-by-side comparison document signed off by 2 engineers

#### Layer 2: Shadow Mode Validation (Runtime)

- Enable `ShadowModeEnabled=true`, `ShadowSampleRate=1.0` in staging
- Run full integration test suite + load test (synthetic production traffic)
- Shadow executor compares results from both pipelines
- **Target:** 0 divergences over 100K+ query executions
- **Deliverable:** Shadow mode report with divergence count = 0

#### Layer 3: Production Canary Validation

- Deploy new pipeline to 1 canary instance
- Compare metrics (latency p50/p95/p99, error rate, result counts) against baseline instances
- **Target:** All metrics within 5% of baseline for 1 week
- **Deliverable:** Grafana dashboard screenshots showing metric parity

### 7.2 Aggregation Correctness Validation

**Goal:** Prove that `AggregationDispatcher` produces identical results to reflection-based dispatch for all supported types and operations.

**Data set:**

```
Test entities: 1,000 rows with known values
- IntField:     1 to 1000 (Sum=500500, Avg=500.5, Min=1, Max=1000)
- DecimalField: 0.01 to 10.00 (known Sum, Avg, Min, Max)
- DoubleField:  IEEE 754 edge cases (NaN, Infinity, -0.0, very small/large)
- LongField:    Values near int.MaxValue to test overflow
- FloatField:   Values with precision loss to test rounding
```

**Comparison technique:**

```csharp
[Theory]
[InlineData(AggregationType.Sum)]
[InlineData(AggregationType.Avg)]
[InlineData(AggregationType.Min)]
[InlineData(AggregationType.Max)]
public async Task AggregationDispatcher_MatchesReflectionResult(AggregationType type)
{
    var reflectionResult = await ReflectionAggregation.ExecuteAsync(query, type, selector, ct);
    var staticResult = await AggregationDispatcher.ExecuteAsync(query, type, selector, ct);

    staticResult.Should().Be(reflectionResult);
}
```

**Run for:** `int` x 4 ops + `long` x 4 + `decimal` x 4 + `double` x 4 + `float` x 4 = **20 test cases minimum**.

### 7.3 Query Equivalence Validation

**Goal:** Prove that queries generated by `SpecificationQueryBuilder.BuildQuery()` produce identical SQL regardless of whether they are called from the old or new pipeline.

**Technique:** Capture SQL via `ToQueryString()` on the `IQueryable` produced by both paths. Normalize whitespace and compare.

```csharp
var oldQuery = SpecificationQueryBuilder.BuildQuery(dbSet, spec);
var newQuery = SpecificationQueryBuilder.BuildQuery(dbSet, spec); // same method, but called from new pipeline path

oldQuery.ToQueryString().NormalizeWhitespace()
    .Should().Be(newQuery.ToQueryString().NormalizeWhitespace());
```

**After consolidation:** This test is trivially true (same code path). It is valuable BEFORE consolidation to prove that switching `ReadEFRepository` from `ICompiledSpecificationExecutor` to `ISpecificationEvaluator` doesn't change the SQL.

### 7.4 Automation Strategy

| Validation | Automation | When |
| --- | --- | --- |
| Static analysis diff | Manual (one-time) | Sprint 2, before merging Story 1.1 |
| Shadow mode validation | Automated via existing `ShadowSpecificationExecutor` | Sprint 2-3, continuous |
| Contract tests | xUnit test suite, runs in CI | Every PR during Sprints 1-4 |
| Aggregation correctness | xUnit test suite, Testcontainers | Every PR |
| SQL snapshot tests | Verify library, runs in CI | Every PR |
| Production canary metrics | Grafana alerts, manual review | Sprint 3, daily review |
| Mutation testing | Stryker.NET, weekly CI job | Sprint 2 onwards |

---

## 8. Roll Forward Strategy

### 8.1 When Rollback is Not Possible

After v2.0.0 is deployed and the old pipeline code is deleted, rollback to v1.x requires redeploying the previous version. If the database schema has changed (e.g., new columns, migrations), a v1.x deployment may not be compatible.

**Roll forward strategy for post-consolidation issues:**

| Scenario | Roll Forward Action | Recovery Time |
| --- | --- | --- |
| Query produces wrong results | Hotfix `SpecificationQueryBuilder.BuildQuery()`. The single code path means the fix is in ONE place. | Hours (standard deploy) |
| Performance regression | Add feature flag to disable compiled queries (`UseCompiledQueries=false`). All queries go through dynamic `IQueryable` path. Already supported by complexity analyzer (threshold = 0 means "never compile"). | Minutes (config change) |
| Aggregation failure for unsupported type | Add the type to `AggregationDispatcher` switch. Deploy hotfix. | Hours |
| `ExecuteDeleteAsync` causes data integrity issue | Revert `RemoveRangeAsync` to materialization path (one-line change: `ToListAsync` + `RemoveRange` instead of `ExecuteDeleteAsync`). | Hours |
| Memory pressure from bounded cache eviction churn | Increase cache limit via config (`BoundedCacheMaxEntries`). No code change needed. | Minutes (config change) |

### 8.2 Data-Safe Deployment Strategies

1. **No schema changes in v2.0.0:** The refactoring is code-only. No database migrations. No schema changes. This means v1.x and v2.0 can run side-by-side against the same database.

2. **Feature flag progression:** Even in v2.0.0, retain `UseBoundedCache`, `EnforceSpecCardinality`, and `EnableCanonicalCacheKeys` as emergency levers.

3. **Blue-green deployment compatibility:** Since there are no schema changes, blue-green deployments can run v1.x (blue) and v2.0 (green) simultaneously. Route traffic gradually.

### 8.3 Progressive Hardening

After v2.0.0 is stable:

| Week | Action | Risk |
| --- | --- | --- |
| Week 1 | Deploy v2.0.0 to staging. Run full test suite + load test. | NONE |
| Week 2 | Deploy to 1 production canary. Monitor metrics. | LOW |
| Week 3 | Expand to 25% of production. Monitor. | LOW |
| Week 4 | Expand to 100%. Monitor for 1 week. | LOW |
| Week 5 | Declare v2.0.0 stable. Begin v2.1 planning. | NONE |

---

## 9. Long-Term Architecture Strategy (Post-v2.0)

### 9.1 What Happens After v2.0.0

v2.0.0 delivers a clean, consolidated persistence layer. The following capabilities are deferred to future versions to avoid scope creep:

| Version | Capability | Rationale |
| --- | --- | --- |
| **v2.1** | `ThenInclude` support for nested navigation properties | Cross-project change (Domain.Specifications); needs design review |
| **v2.1** | Optimistic concurrency via `RowVersion` support in `Entity<TId>` | Domain-level change; requires consumer migrations |
| **v2.1** | `ExecuteUpdateAsync` for bulk updates without materialization | Same pattern as `ExecuteDeleteAsync`; document tracker bypass |
| **v2.2** | Resilience integration (Polly) for transient fault handling | Align with Mongo provider which already has Polly |
| **v2.2** | L2 cache integration (Redis) via `CachedReadRepositoryDecorator` | Wire with sibling Caching project |
| **v3.0** | Pipeline middleware/interceptor pattern | Only if proven need; evaluate after v2.x adoption |
| **v3.0** | Source-generated specification evaluators (.NET 10 interceptors) | Experimental; wait for .NET 10 GA |
| **v3.0** | Multi-tenancy support (global query filters + specification enrichment) | Architecture decision needed at application level |

### 9.2 Extensibility Model

**Principle:** Extension via composition, not inheritance.

| Extension Point | Mechanism | Example |
| --- | --- | --- |
| New query behavior (e.g., soft delete) | `ISpecificationEvaluator` decorator | `SoftDeleteEvaluatorDecorator` adds `Where(x => !x.IsDeleted)` |
| New aggregation type | Add case to `AggregationDispatcher` | Support `Median` (would need custom SQL) |
| New data provider | Implement `ISpecificationEvaluator` for the provider | Already done for Mongo, Dapper |
| Custom telemetry | `ISpecificationEvaluator` decorator | Already done via `LoggingEvaluatorDecorator` |
| Cross-cutting concerns | EF Core interceptors | Audit logging, multi-tenancy filters |

### 9.3 Avoiding Re-Introduction of Complexity

**Guardrails to enforce:**

1. **One pipeline rule:** There must be exactly ONE `ISpecificationEvaluator` implementation per provider. No shadow/canary/dual-pipeline patterns. If a migration is needed in the future, use feature flags within the SINGLE implementation.

2. **No reflection rule:** `AggregationDispatcher` and all dispatch mechanisms must use static dispatch. Add a Roslyn analyzer or grep-based CI check: `GetMethods|MakeGenericMethod|\.Invoke\(` in `*.cs` files should return 0 matches.

3. **Bounded cache by default:** Any new caching mechanism must be bounded. Review PRs that add `ConcurrentDictionary` without eviction.

4. **Async-only rule:** No new sync methods. Add a Roslyn analyzer or CI check for `GetAwaiter().GetResult()`.

5. **Maximum file size:** No single file > 300 lines. The 379-line `SpecificationEvaluator` is at the boundary. If it grows, extract a collaborator.

**CI enforcement:**

```yaml
# .github/workflows/architecture-guard.yml
- name: No reflection in persistence
  run: |
    if grep -rn 'GetMethods\|MakeGenericMethod\|\.Invoke(' src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/ --include='*.cs'; then
      echo "FAIL: Reflection detected in persistence layer"
      exit 1
    fi

- name: No sync-over-async
  run: |
    if grep -rn 'GetAwaiter().GetResult()' src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/ --include='*.cs'; then
      echo "FAIL: Sync-over-async detected"
      exit 1
    fi
```

---

## 10. AI-Assisted Engineering

### 10.1 Specification Validation with AI

**Use case:** When adding or modifying a specification, use AI to verify that the LINQ expression tree will translate to valid SQL.

**Approach:**

- Integrate an AI-assisted code review step in PRs that touch specification files
- Prompt: "Given this specification's `Criteria` expression, will EF Core translate it to server-side SQL? If not, which parts will trigger client evaluation?"
- **Tool:** Claude Code in CI (via `claude-code` CLI) or PR review hook

**Example workflow:**

```bash
# In CI pipeline, after build succeeds:
claude-code --query "Review these specification changes for EF Core translation safety" \
  --files $(git diff --name-only HEAD~1 | grep 'Specification')
```

### 10.2 Query Correctness Verification

**Use case:** After modifying `SpecificationQueryBuilder.BuildQuery()`, use AI to verify that the generated SQL is semantically equivalent to the previous version.

**Approach:**

- Capture SQL snapshots (via Verify library) before and after changes
- Use AI to compare SQL semantics (not just text equality) -- handles cosmetic differences like alias changes, whitespace, clause reordering that are semantically identical
- Flag semantic differences for human review

### 10.3 Code Generation & Refactoring Assistance

**Use case:** Automate mechanical refactoring steps.

| Task | AI Assistance |
| --- | --- |
| Remove sync methods across 3 files | Generate the diff: identify all sync methods, remove them, update interface files |
| Create `AggregationDispatcher` | Generate the type-switch from the existing reflection code. AI reads reflection calls and produces equivalent static dispatch. |
| Update DI registration | Generate simplified `DependencyInjection.cs` from the target architecture description |
| Migration guide for consumers | Generate v1.x --> v2.0 migration guide from the breaking changes list |
| Contract test generation | Given old and new interfaces, generate equivalence tests for all method signatures |

**Workflow:**

- Engineer describes the transformation intent
- AI generates the code change as a PR draft
- Engineer reviews, tests, and merges
- AI-generated code MUST pass the same CI checks as human-written code

### 10.4 Regression Detection

**Use case:** Detect regressions before they reach production.

**Approach:**

1. **SQL drift detection:** Compare SQL snapshots in CI. If a snapshot changes, AI reviews whether the change is intentional or accidental.
2. **Performance regression detection:** BenchmarkDotNet results are compared across PRs. AI flags regressions > 5% with analysis of what changed.
3. **API surface scanning:** On every PR, enumerate all public types and methods. AI compares against the previous release. Flag any unintentional public API additions or removals.

**Integration with existing tools:**

| Tool | AI Enhancement |
| --- | --- |
| Verify (snapshot tests) | AI reviews `.verified.txt` diffs for semantic significance |
| BenchmarkDotNet | AI correlates performance changes with code changes |
| Stryker.NET (mutation testing) | AI identifies surviving mutants and suggests missing test cases |
| Testcontainers | AI generates edge-case test scenarios from specification analysis |

### 10.5 Specification Correctness Auditing

**Periodic (weekly or per-release) AI audit:**

- Scan all `Specification<TId, TAggregate>` implementations
- Verify: no client-evaluation-prone expressions (e.g., `.ToString()`, custom methods in `Where`)
- Verify: `Include` chains cover the aggregate boundary for write-path specs
- Verify: ordering is deterministic (has a tiebreaker on ID for paging correctness)
- **Output:** Report with findings, categorized as CRITICAL/WARNING/INFO

---

## 11. Epics, Stories, Timeline, and Testing (Retained from v3.0)

All epics (1-6), stories (1.1-6.2), timeline (8 weeks / 4 sprints), testing strategy (unit, integration, regression, benchmarks), rollback strategy, feature flag transition plan, risk mitigation plan, and definition of done are **retained from EF-Refactor-Plan3.md without modification**. They remain the execution backbone of this plan.

**Additions from v4.0 that augment the v3.0 execution:**

| v3.0 Section | v4.0 Enhancement |
| --- | --- |
| Testing Strategy (Section 6) | Add contract tests (6.1), snapshot tests (6.2), mutation testing (6.3), edge cases (6.4) |
| Safe Migration (Section 5) | Add roll forward strategy (Section 8), progressive hardening (Section 8.3) |
| Risk Mitigation (Section 8) | Add domain impact analysis (Section 3), data consistency (Section 4) |
| Definition of Done (Section 10) | Add API governance checks, AI-assisted validation pass, architecture guard CI |

### Additional Definition of Done (v4.0)

In addition to the v3.0 release checklist:

- [ ] All ADRs reviewed and signed off by 2 staff+ engineers
- [ ] Domain impact analysis validated: no domain event regression
- [ ] Contract tests pass: 0 divergences between old and new pipeline
- [ ] SQL snapshot tests baselined and passing
- [ ] Architecture guard CI checks enabled (no reflection, no sync-over-async)
- [ ] API governance: public API surface documented, no unintentional additions
- [ ] Migration guide reviewed by 1 consumer team
- [ ] Concurrency behavior documented (last-write-wins acknowledged, RowVersion deferred to v2.1)
- [ ] Roll forward playbook reviewed by on-call team
- [ ] AI-assisted specification audit run on all existing specs (0 CRITICAL findings)

---

*This plan upgrades v3.0 from an execution-ready roadmap to a production-hardened strategy suitable for scale, audits, and long-term evolution. All v3.0 content remains valid and is incorporated by reference.*
