# EF Core Persistence Layer: Execution-Ready Refactoring Roadmap

**Version:** 3.0
**Date:** 2026-04-09
**Based on:** EF-Project-Review.md (Architecture Score: 6.5/10)
**Target:** v2.0.0 of `Dsr.Architecture.Infrastructure.Persistence.EntityFramework`
**Audience:** Staff+ engineers, tech leads, CTO

---

## 1. Executive Summary

The EF Core persistence layer has a solid foundation (Clean Architecture, specification pattern, compiled queries) but carries **~1,300 lines of migration scaffolding (40% of codebase)** and a **dual-pipeline execution model** that creates maintenance drift and cognitive overhead.

**The plan:** In 6 sprints across 8 weeks, consolidate to a single execution pipeline, eliminate reflection-based aggregations, remove sync-over-async APIs, and strip migration infrastructure. The result is a **~1,800-line codebase** (from ~3,200) with zero reflection, one execution path, and architectural parity with the Mongo and Dapper siblings.

**Key constraints:**
- Zero-downtime migration: feature flags already exist and are battle-tested
- No big-bang rewrites: every change is independently deployable
- Behavior preservation: new pipeline has been shadow-tested since Phase 4

**Expected outcome:**
- Architecture score: 6.5/10 -> 8.5/10
- Source lines: 3,200 -> ~1,800 (~44% reduction)
- Reflection call sites: 12+ -> 0
- Execution pipelines: 2 -> 1
- Feature flags: 6 -> 3

---

## 2. Target Architecture (To-Be)

### 2.1 Final Component Structure

```
EntityFramework/ (Target: ~1,800 lines across ~18 files)
├── Repositories/
│   ├── EFRepository.cs              — Composite (read + write) via DI
│   ├── ReadEFRepository.cs          — Depends on ISpecificationEvaluator directly
│   └── WriteEFRepository.cs         — Async-only, no existence check on update
│
├── UnitOfWork/
│   ├── IUnitOfWork.cs
│   ├── UnitOfWork.cs                — IDisposable + IAsyncDisposable
│   ├── ITransactionalUnitOfWork.cs
│   ├── MultiContextUnitOfWork.cs    — IDisposable + IAsyncDisposable
│   ├── IDbContextAccessor.cs
│   └── ScopedDbContextAccessor.cs
│
├── Evaluators/
│   ├── ISpecificationEvaluator.cs   — Sole execution interface
│   ├── SpecificationEvaluator.cs    — Delegates query building to SpecificationQueryBuilder
│   └── AggregationDispatcher.cs     — Static dispatch table (no reflection)
│
├── CompiledQueries/
│   ├── CompiledQueryCache.cs        — Bounded by default
│   ├── BoundedCompiledQueryCache.cs
│   ├── SpecificationComplexityAnalyzer.cs
│   ├── SpecificationAnalysisCache.cs
│   ├── SpecificationComplexityResult.cs
│   ├── SpecificationQueryBuilder.cs — Single source of truth for query building
│   ├── CompiledQueryFactory.cs
│   ├── ExpressionFingerprintVisitor.cs
│   ├── ExpressionStructuralHasher.cs
│   └── SpecificationFingerprintShapeKeyGenerator.cs
│
├── Observability/
│   ├── PersistenceFeatureFlags.cs   — 3 flags only (bounded cache, cardinality, canonical keys)
│   └── LoggingEvaluatorDecorator.cs — Wraps ISpecificationEvaluator (renamed)
│
└── DependencyInjection.cs           — Simplified registration
```

### 2.2 Final Query Execution Flow

```
Consumer (Application Layer)
  │
  ▼
IReadRepository<TId, TAggregate>
  │
  ▼
ReadEFRepository
  │ depends on ISpecificationEvaluator
  ▼
LoggingEvaluatorDecorator  (optional, wraps inner)
  │
  ▼
SpecificationEvaluator
  ├── SpecificationQueryBuilder.BuildQuery()    ← single query-building path
  ├── SpecificationComplexityAnalyzer           ← compile vs. dynamic decision
  ├── CompiledQueryCache (bounded)              ← compiled query storage
  ├── AggregationDispatcher                     ← static dispatch (no reflection)
  └── AnalyticsQueryBuilder                     ← GroupBy + aggregation queries
```

### 2.3 Key Design Decisions

| Decision | Rationale |
|---|---|
| `ISpecificationEvaluator` as sole pipeline | Eliminates dual-pipeline maintenance drift; already validated via shadow/canary |
| `SpecificationQueryBuilder` is the only query builder | Removes duplicated `Apply()` method in `SpecificationEvaluator` |
| Static dispatch for aggregations | Eliminates all 12+ reflection call sites; compile-time safety |
| Bounded cache by default | Prevents unbounded memory growth; 10K entry limit with LRU eviction |
| Async-only public API | Removes sync-over-async deadlock risk; sync methods removed (breaking) |
| `EFRepository` uses DI for inner repos | Enables decoration/interception of read and write repos independently |

### 2.4 Removed Components (post-consolidation)

| Component | Lines | Reason for Removal |
|---|---|---|
| `AutoCompiledSpecificationExecutor.cs` | 398 | Replaced by `SpecificationEvaluator` |
| `ICompiledSpecificationExecutor.cs` | ~50 | Replaced by `ISpecificationEvaluator` |
| `ShadowSpecificationExecutor.cs` | ~387 | Migration-only; no longer needed |
| `CanarySpecificationExecutor.cs` | ~108 | Migration-only; no longer needed |
| `CardinalityTelemetry.cs` | ~30 | Migration-only |
| `CollectionComparer.cs` | ~40 | Used only by shadow executor |
| `TranslationGuard.cs` | ~20 | Placeholder; never implemented |
| All sync methods on interfaces | ~150 | Replaced by async-only API |
| **Total removed** | **~1,183** | |

---

## 3. Epics

### Epic 1: Pipeline Consolidation

| Field | Value |
|---|---|
| **Objective** | Promote `ISpecificationEvaluator` as the sole execution interface; remove `ICompiledSpecificationExecutor` and all its implementations |
| **Business value** | Eliminates 2 parallel execution paths, ~600 lines of duplicate logic, and the largest source of maintenance drift |
| **Dependencies** | None (feature flags already validated in shadow/canary mode) |
| **Risk level** | **MEDIUM** — new pipeline has been shadow-tested; behavioral parity confirmed |
| **Breaking change** | Yes — `ICompiledSpecificationExecutor` is removed from public API (major version bump) |

### Epic 2: Aggregation Engine Refactor

| Field | Value |
|---|---|
| **Objective** | Replace all reflection-based aggregation dispatch with a static dispatch table |
| **Business value** | Eliminates 12+ fragile reflection call sites that break on EF Core version upgrades; ~5x faster aggregation path |
| **Dependencies** | Epic 1 (consolidation reduces the number of aggregation code paths from 2 to 1) |
| **Risk level** | **LOW** — static dispatch is a drop-in replacement with identical behavior |
| **Breaking change** | No |

### Epic 3: Async-Only API Migration

| Field | Value |
|---|---|
| **Objective** | Remove all synchronous methods from repository interfaces and implementations |
| **Business value** | Eliminates thread pool starvation risk from `.GetAwaiter().GetResult()` (14 sync methods across 3 classes) |
| **Dependencies** | None (can run in parallel with Epic 1) |
| **Risk level** | **MEDIUM** — breaking change; all consumers must migrate to async |
| **Breaking change** | Yes — sync methods removed from `IReadRepository`, `IWriteRepository`, `IRepository` |

### Epic 4: Repository & UoW Hardening

| Field | Value |
|---|---|
| **Objective** | Fix `UpdateAsync` extra round-trip, add `ExecuteDeleteAsync`, implement `IAsyncDisposable`, fix ordering logic, improve `EFRepository` DI |
| **Business value** | Reduces write latency (remove SELECT before UPDATE), improves bulk delete performance, aligns with ASP.NET Core disposal patterns |
| **Dependencies** | None (independent quick wins) |
| **Risk level** | **LOW** — each fix is small and independently testable |
| **Breaking change** | Behavioral change on `UpdateAsync` (removes "entity not found" validation) and `RemoveRangeAsync` (uses server-side delete) |

### Epic 5: Migration Infrastructure Cleanup

| Field | Value |
|---|---|
| **Objective** | Remove shadow/canary/migration observability code after pipeline consolidation is validated in production |
| **Business value** | Removes ~600 lines of dead infrastructure code; reduces feature flags from 6 to 3; simplifies DI registration |
| **Dependencies** | Epic 1 must be completed AND validated in production for 2+ weeks |
| **Risk level** | **NONE** — removing unused code |
| **Breaking change** | Yes (major version) — `PersistenceFeatureFlags` surface changes |

### Epic 6: Observability Evolution

| Field | Value |
|---|---|
| **Objective** | Adapt `LoggingSpecificationExecutor` to wrap `ISpecificationEvaluator`; add OpenTelemetry-compatible metrics |
| **Business value** | Preserves production telemetry through the pipeline migration; adds standardized observability |
| **Dependencies** | Epic 1 (interface change from `ICompiledSpecificationExecutor` to `ISpecificationEvaluator`) |
| **Risk level** | **LOW** — decorator pattern; zero behavioral change |
| **Breaking change** | No |

---

## 4. Detailed Tasks (Stories)

### Epic 1: Pipeline Consolidation

#### Story 1.1: Unify query building in SpecificationEvaluator

| Field | Value |
|---|---|
| **Title** | Refactor `SpecificationEvaluator.Apply()` to delegate to `SpecificationQueryBuilder.BuildQuery()` |
| **Description** | `SpecificationEvaluator.Apply()` (lines 45-84) duplicates `SpecificationQueryBuilder.BuildQuery()` (lines 55-89). Replace `Apply()` body with a call to `SpecificationQueryBuilder.BuildQuery()`. This ensures a single query-building code path. |
| **Files affected** | `Evaluators/SpecificationEvaluator.cs` |
| **Type** | Refactor |
| **Complexity** | S |
| **Risk** | LOW |
| **Acceptance criteria** | 1. `Apply()` delegates to `SpecificationQueryBuilder.BuildQuery()` 2. All existing tests pass unchanged 3. Query behavior is identical (verify via integration test) 4. `Apply()` body is < 5 lines |

#### Story 1.2: Switch ReadEFRepository to ISpecificationEvaluator

| Field | Value |
|---|---|
| **Title** | Replace `ICompiledSpecificationExecutor` dependency with `ISpecificationEvaluator` in `ReadEFRepository` |
| **Description** | Change `ReadEFRepository` constructor to accept `ISpecificationEvaluator` instead of `ICompiledSpecificationExecutor`. Rewrite async methods to call the evaluator's typed methods (`ExecuteListAsync`, `ExecuteSingleAsync`, `ExecuteProjectedAsync`, `ExecuteScalarAsync`, `ExecuteAnalyticsAsync`). Route `AnyAsync` and `CountAsync` through the evaluator as well (they currently bypass the executor). |
| **Files affected** | `ReadEFRepository.cs`, `EFRepository.cs` |
| **Type** | Refactor |
| **Complexity** | M |
| **Risk** | MEDIUM |
| **Acceptance criteria** | 1. `ReadEFRepository` constructor takes `ISpecificationEvaluator` 2. All 8 async methods route through the evaluator 3. `AnyAsync`/`CountAsync` benefit from logging decorator 4. All existing tests pass 5. No reference to `ICompiledSpecificationExecutor` remains in repository files |

#### Story 1.3: Update EFRepository to use DI for inner repositories

| Field | Value |
|---|---|
| **Title** | Replace `new ReadEFRepository()` / `new WriteEFRepository()` with DI-resolved instances |
| **Description** | `EFRepository` currently creates inner repositories via `new` (lines 41-42, 59-60), bypassing DI. Change to accept `IReadRepository` and `IWriteRepository` via constructor injection so that decorators and interceptors can be applied. |
| **Files affected** | `EFRepository.cs`, `DependencyInjection.cs` |
| **Type** | Refactor |
| **Complexity** | S |
| **Risk** | LOW |
| **Acceptance criteria** | 1. `EFRepository` constructor accepts `IReadRepository<TId, TAggregate>` and `IWriteRepository<TId, TAggregate>` 2. No `new ReadEFRepository` or `new WriteEFRepository` in the codebase 3. DI registration in `AddUnifiedPersistence` correctly resolves the composite 4. All existing tests pass |

#### Story 1.4: Remove ICompiledSpecificationExecutor and AutoCompiledSpecificationExecutor

| Field | Value |
|---|---|
| **Title** | Delete old pipeline interface and implementation |
| **Description** | Remove `ICompiledSpecificationExecutor`, `AutoCompiledSpecificationExecutor`, and all code referencing them. Update `DependencyInjection.cs` to register `ISpecificationEvaluator` directly (no canary/shadow wrappers). |
| **Files affected** | `CompiledQueries/Interfaces/ICompiledSpecificationExecutor.cs` (delete), `CompiledQueries/AutoCompiledSpecificationExecutor.cs` (delete), `DependencyInjection.cs`, any remaining references |
| **Type** | Breaking Change |
| **Complexity** | M |
| **Risk** | MEDIUM |
| **Acceptance criteria** | 1. `ICompiledSpecificationExecutor` interface deleted 2. `AutoCompiledSpecificationExecutor` class deleted 3. No compiler errors 4. `DependencyInjection.cs` registers `ISpecificationEvaluator` as the sole executor 5. All tests pass 6. Solution builds clean |

#### Story 1.5: Update DependencyInjection registration

| Field | Value |
|---|---|
| **Title** | Simplify `AddCompiledQueriesPersistence` to register single pipeline |
| **Description** | Replace the complex conditional registration (canary/shadow/logging decorator chain) with: register `SpecificationEvaluator` as `ISpecificationEvaluator`, optionally wrapped in `LoggingEvaluatorDecorator`. Remove shadow mode and canary code paths. |
| **Files affected** | `DependencyInjection.cs` |
| **Type** | Refactor |
| **Complexity** | S |
| **Risk** | LOW |
| **Acceptance criteria** | 1. `AddCompiledQueriesPersistence` is < 40 lines 2. No reference to shadow/canary executors 3. `ISpecificationEvaluator` is the only scoped executor registered 4. Feature flags for shadow/canary are not read 5. Bounded cache registration still works |

---

### Epic 2: Aggregation Engine Refactor

#### Story 2.1: Create AggregationDispatcher with static dispatch

| Field | Value |
|---|---|
| **Title** | Implement `AggregationDispatcher` with type-switch instead of reflection |
| **Description** | Create `Evaluators/AggregationDispatcher.cs` that maps `(AggregationType, Type returnType)` to direct EF Core extension method calls for `int`, `long`, `decimal`, `double`, `float`. Covers `Sum`, `Avg`, `Min`, `Max`, `Count`. No reflection. |
| **Files affected** | New file: `Evaluators/AggregationDispatcher.cs` |
| **Type** | Feature |
| **Complexity** | M |
| **Risk** | LOW |
| **Acceptance criteria** | 1. Supports `int`, `long`, `decimal`, `double`, `float` for Sum/Avg/Min/Max 2. Count returns `int` always 3. Throws `NotSupportedException` for unsupported types with a clear message 4. Zero reflection (no `GetMethods`, `MakeGenericMethod`, `Invoke`) 5. Unit tests for each aggregation type + each numeric type |

#### Story 2.2: Replace reflection in SpecificationEvaluator

| Field | Value |
|---|---|
| **Title** | Wire `AggregationDispatcher` into `SpecificationEvaluator` scalar and analytics paths |
| **Description** | Replace `ExecuteAggregationAsync`, `ExecuteSumInternal`, `ExecuteAvgInternal`, `ExecuteMaxInternal`, `ExecuteMinInternal` (lines 291-378) with calls to `AggregationDispatcher`. Remove all `typeof(EntityFrameworkQueryableExtensions).GetMethods()` calls. |
| **Files affected** | `Evaluators/SpecificationEvaluator.cs` |
| **Type** | Refactor |
| **Complexity** | M |
| **Risk** | LOW |
| **Acceptance criteria** | 1. Zero `GetMethods()` / `MakeGenericMethod()` / `.Invoke()` in the file 2. All aggregation tests pass (same results) 3. Aggregation helper methods reduced from ~90 lines to ~20 lines 4. Existing analytics integration tests pass |

---

### Epic 3: Async-Only API Migration

#### Story 3.1: Remove sync methods from repository interfaces

| Field | Value |
|---|---|
| **Title** | Remove sync methods from `IReadRepository`, `IWriteRepository`, `IRepository` |
| **Description** | Delete `List()`, `Get()`, `GetById()`, `GetScalar()`, `Any()`, `Count()`, `ListDynamic()`, `Add()`, `AddRange()`, `Update()`, `Remove()`, `RemoveById()`, `RemoveRange()` from their respective interfaces. This is in `Dsr.Architecture.Persistence.Abstractions`. |
| **Files affected** | `Persistence.Abstractions/IReadRepository.cs`, `Persistence.Abstractions/IWriteRepository.cs`, `Persistence.Abstractions/IRepository.cs` |
| **Type** | Breaking Change |
| **Complexity** | S |
| **Risk** | MEDIUM (all consumers must be async) |
| **Acceptance criteria** | 1. No sync method signatures in any repository interface 2. Compiler errors appear in all sync implementations (expected — fixed in 3.2) |

#### Story 3.2: Remove sync implementations from EF repositories

| Field | Value |
|---|---|
| **Title** | Remove sync method implementations from `ReadEFRepository`, `WriteEFRepository`, `EFRepository` |
| **Description** | Delete all methods that call `.GetAwaiter().GetResult()`. In `ReadEFRepository`: lines 70, 79-80, 87, 94, 101, 109, 116, 123. In `WriteEFRepository`: lines 66, 73, 80, 87, 94, 101. In `EFRepository`: all sync delegates. |
| **Files affected** | `ReadEFRepository.cs`, `WriteEFRepository.cs`, `EFRepository.cs` |
| **Type** | Breaking Change |
| **Complexity** | S |
| **Risk** | LOW (once interfaces are updated, this is mechanical) |
| **Acceptance criteria** | 1. No `.GetAwaiter().GetResult()` in the codebase 2. No `#region Sync` blocks remain 3. Solution builds clean 4. All async tests pass |

---

### Epic 4: Repository & UoW Hardening

#### Story 4.1: Remove UpdateAsync existence check

| Field | Value |
|---|---|
| **Title** | Remove `AnyAsync` pre-check from `WriteEFRepository.UpdateAsync` |
| **Description** | Remove lines 162-163 from `WriteEFRepository.UpdateAsync` that perform `_dbSet.AnyAsync(e => e.Id!.Equals(entity.Id))` before setting `EntityState.Modified`. This eliminates an extra SELECT round-trip on every update. If callers need existence validation, they should do it at the application layer. |
| **Files affected** | `WriteEFRepository.cs` |
| **Type** | Fix |
| **Complexity** | S |
| **Risk** | LOW |
| **Acceptance criteria** | 1. `UpdateAsync` does NOT query the database before setting `EntityState.Modified` 2. Null and ID checks remain 3. Integration test: update non-existent entity results in `DbUpdateConcurrencyException` at `SaveChangesAsync` (expected EF behavior) |

#### Story 4.2: Use ExecuteDeleteAsync for bulk removes

| Field | Value |
|---|---|
| **Title** | Replace `ToListAsync` + `RemoveRange` with `ExecuteDeleteAsync` in `RemoveRangeAsync` |
| **Description** | Change `WriteEFRepository.RemoveRangeAsync` (lines 237-239) from materializing all entities to using `ExecuteDeleteAsync()` (EF Core 7+). Document the trade-off: domain events on removed entities will NOT fire since `ExecuteDeleteAsync` bypasses the change tracker. |
| **Files affected** | `WriteEFRepository.cs` |
| **Type** | Feature |
| **Complexity** | S |
| **Risk** | LOW |
| **Acceptance criteria** | 1. `RemoveRangeAsync` uses `ExecuteDeleteAsync` 2. Returns the count of deleted rows (wrapped in `Result`) 3. No `ToListAsync` call in the method 4. XML doc explicitly states change tracker bypass 5. Integration test confirms server-side delete |

#### Story 4.3: Fix ordering logic in SpecificationQueryBuilder

| Field | Value |
|---|---|
| **Title** | Change `if`/`if` to `if`/`else if` for OrderBy/OrderByDescending |
| **Description** | In `SpecificationQueryBuilder.BuildQuery` (lines 70-74), both `OrderBy` and `OrderByDescending` can apply simultaneously, with the second silently overriding the first. Change to mutually exclusive `if`/`else if` to match `SpecificationEvaluator.Apply()` (line 65-68) which already uses `else if`. |
| **Files affected** | `CompiledQueries/Extensions/SpecificationQueryBuilder.cs` |
| **Type** | Fix |
| **Complexity** | S |
| **Risk** | NONE |
| **Acceptance criteria** | 1. `OrderByDescendingExpression` check uses `else if` 2. Unit test: spec with both OrderBy and OrderByDescending uses OrderBy only 3. Existing ordering tests pass |

#### Story 4.4: Default UseBoundedCache to true

| Field | Value |
|---|---|
| **Title** | Change `UseBoundedCache` default from `false` to `true` |
| **Description** | In `PersistenceFeatureFlags`, change `public bool UseBoundedCache { get; set; } = false;` to `= true;`. This prevents unbounded memory growth from compiled query cache. The bounded cache (10K entries with LRU) is already implemented and tested. |
| **Files affected** | `Observability/PersistenceFeatureFlags.cs` |
| **Type** | Fix |
| **Complexity** | S |
| **Risk** | LOW |
| **Acceptance criteria** | 1. Default value is `true` 2. Integration test: no explicit config results in bounded cache being used 3. Consumers can still override to `false` via configuration |

#### Story 4.5: Implement IAsyncDisposable on UnitOfWork classes

| Field | Value |
|---|---|
| **Title** | Add `IAsyncDisposable` to `UnitOfWork<TContext>` and `MultiContextUnitOfWork` |
| **Description** | Implement `DisposeAsync()` on both UoW classes, calling `context.DisposeAsync()`. ASP.NET Core's DI container prefers `IAsyncDisposable` for scope disposal in async pipelines. |
| **Files affected** | `UnitOfWork.cs`, `MultiContextUnitOfWork.cs`, `IUnitOfWork.cs`, `ITransactionalUnitOfWork.cs` |
| **Type** | Feature |
| **Complexity** | S |
| **Risk** | NONE |
| **Acceptance criteria** | 1. Both classes implement `IAsyncDisposable` 2. `DisposeAsync` calls `context.DisposeAsync()` + `GC.SuppressFinalize(this)` 3. Interfaces extend `IAsyncDisposable` 4. Existing disposal tests still pass |

---

### Epic 5: Migration Infrastructure Cleanup

#### Story 5.1: Remove ShadowSpecificationExecutor

| Field | Value |
|---|---|
| **Title** | Delete `ShadowSpecificationExecutor.cs` and `CollectionComparer.cs` |
| **Description** | These files exist solely for shadow-mode comparison during pipeline migration. After pipeline consolidation is validated, they serve no purpose. |
| **Files affected** | `Observability/ShadowSpecificationExecutor.cs` (delete), `Observability/CollectionComparer.cs` (delete) |
| **Type** | Refactor |
| **Complexity** | S |
| **Risk** | NONE |
| **Acceptance criteria** | 1. Files deleted 2. No references in remaining code 3. Solution builds clean |

#### Story 5.2: Remove CanarySpecificationExecutor

| Field | Value |
|---|---|
| **Title** | Delete `CanarySpecificationExecutor.cs` |
| **Description** | The canary executor is an adapter that wraps `ISpecificationEvaluator` to expose `ICompiledSpecificationExecutor`. After the old interface is removed, this adapter has no purpose. |
| **Files affected** | `Observability/CanarySpecificationExecutor.cs` (delete) |
| **Type** | Refactor |
| **Complexity** | S |
| **Risk** | NONE |
| **Acceptance criteria** | 1. File deleted 2. No references in remaining code 3. Solution builds clean |

#### Story 5.3: Remove migration-only observability

| Field | Value |
|---|---|
| **Title** | Delete `CardinalityTelemetry.cs`, `TranslationGuard.cs`, and migration-only feature flags |
| **Description** | Remove `CardinalityTelemetry.cs` (migration telemetry), `TranslationGuard.cs` (placeholder, never implemented). Remove `ShadowModeEnabled`, `ShadowSampleRate`, `UseNewSpecificationEvaluator` from `PersistenceFeatureFlags`. Keep `UseBoundedCache`, `EnableCanonicalCacheKeys`, `EnforceSpecCardinality`. |
| **Files affected** | `Observability/CardinalityTelemetry.cs` (delete), `Observability/TranslationGuard.cs` (delete), `Observability/PersistenceFeatureFlags.cs`, `DependencyInjection.cs` |
| **Type** | Breaking Change |
| **Complexity** | S |
| **Risk** | NONE |
| **Acceptance criteria** | 1. Files deleted 2. `PersistenceFeatureFlags` has exactly 3 properties 3. `DependencyInjection.ReadFeatureFlags` does not read shadow/canary/evaluator flags 4. Solution builds clean |

#### Story 5.4: Update DependencyInjection.cs to final form

| Field | Value |
|---|---|
| **Title** | Simplify `DependencyInjection.cs` to remove all migration-related code |
| **Description** | Rewrite `AddCompiledQueriesPersistence` to register: `PersistenceFeatureFlags`, `CompiledQueryCache` (bounded by default), `SpecificationAnalysisCache`, `ISpecificationComplexityAnalyzer`, `ISpecificationEvaluator` (with optional logging decorator). Remove all shadow/canary conditional paths. Target: < 60 lines for the method. |
| **Files affected** | `DependencyInjection.cs` |
| **Type** | Refactor |
| **Complexity** | S |
| **Risk** | LOW |
| **Acceptance criteria** | 1. `AddCompiledQueriesPersistence` is < 60 lines 2. No reference to Shadow, Canary, or `ICompiledSpecificationExecutor` 3. Integration test: DI container resolves `ISpecificationEvaluator` correctly 4. All DI-related tests pass |

---

### Epic 6: Observability Evolution

#### Story 6.1: Adapt LoggingSpecificationExecutor to ISpecificationEvaluator

| Field | Value |
|---|---|
| **Title** | Rename and rewrite `LoggingSpecificationExecutor` as `LoggingEvaluatorDecorator` wrapping `ISpecificationEvaluator` |
| **Description** | The current `LoggingSpecificationExecutor` implements `ICompiledSpecificationExecutor`. Rewrite it to implement `ISpecificationEvaluator`, wrapping an inner `ISpecificationEvaluator`. Preserve all existing telemetry (stopwatch timing, structured logging, cardinality recording). |
| **Files affected** | `Observability/LoggingSpecificationExecutor.cs` -> `Observability/LoggingEvaluatorDecorator.cs` (rename + rewrite) |
| **Type** | Refactor |
| **Complexity** | M |
| **Risk** | LOW |
| **Acceptance criteria** | 1. Class implements `ISpecificationEvaluator` (6 methods) 2. Each method logs: aggregate type, spec type, cardinality, elapsed ms, result count 3. Error logging preserved with exception details 4. Registered as decorator in DI 5. All telemetry integration tests pass |

#### Story 6.2: Add OpenTelemetry-compatible metrics

| Field | Value |
|---|---|
| **Title** | Add `System.Diagnostics.Metrics` counters to `LoggingEvaluatorDecorator` |
| **Description** | Add standard .NET metrics: `dsr.persistence.query.duration` (histogram), `dsr.persistence.query.count` (counter), `dsr.persistence.query.errors` (counter). Tag with: aggregate type, spec type, operation (list/single/scalar/analytics). |
| **Files affected** | `Observability/LoggingEvaluatorDecorator.cs` |
| **Type** | Feature |
| **Complexity** | S |
| **Risk** | NONE |
| **Acceptance criteria** | 1. Three metrics instruments registered 2. Tags include aggregate type, spec type, operation 3. Duration histogram records elapsed milliseconds 4. Error counter increments on exceptions 5. No external dependencies added (uses `System.Diagnostics.Metrics`) |

---

## 5. Safe Migration Strategy

### 5.1 Feature Flag Transition Plan

The codebase already has 6 feature flags. The migration leverages these to ensure zero-downtime:

| Phase | Flag State | Effect |
|---|---|---|
| **Current** | All flags `false` | Old pipeline active; zero behavioral change |
| **Pre-migration** | `ShadowModeEnabled=true`, `ShadowSampleRate=0.1` | 10% of queries run new pipeline in background; results compared |
| **Canary** | `UseNewSpecificationEvaluator=true` (canary instances only) | New pipeline is primary on canary; old pipeline still registered |
| **Full rollout** | `UseNewSpecificationEvaluator=true` (all instances) | New pipeline is primary everywhere |
| **Consolidation** | Deploy code with old pipeline removed | Only new pipeline exists; shadow/canary flags removed |
| **Final** | `UseBoundedCache=true`, `EnforceSpecCardinality=true` | Bounded cache default; cardinality enforcement active |

### 5.2 Backward Compatibility Plan

| Change | Compatibility approach |
|---|---|
| Remove `ICompiledSpecificationExecutor` | Consumers should depend on `IReadRepository`/`IWriteRepository`, NOT on the executor directly. If any consumer takes `ICompiledSpecificationExecutor` as a dependency, they must migrate to `ISpecificationEvaluator`. Ship as major version (2.0.0). |
| Remove sync methods | Ship deprecation warnings in v1.1.0. Remove in v2.0.0. Consumers have at least one release cycle to migrate. |
| `UpdateAsync` behavioral change | Document in release notes: "Entity existence is no longer validated before update. EF Core will throw `DbUpdateConcurrencyException` at `SaveChangesAsync` if entity does not exist." |
| `RemoveRangeAsync` behavioral change | Document: "Now uses server-side `ExecuteDeleteAsync`. Domain events on removed entities will not fire. If you need domain events, use `RemoveAsync` in a loop." |

### 5.3 Rollback Strategy

| Scenario | Rollback action | Time to recover |
|---|---|---|
| New pipeline produces wrong results | Set `UseNewSpecificationEvaluator=false` (config change, no deploy) | < 1 minute |
| New pipeline performance degradation | Set `UseNewSpecificationEvaluator=false` | < 1 minute |
| Post-consolidation regression (code deployed without old pipeline) | Revert deployment to previous version | Standard deploy time |
| Bounded cache causes latency spikes | Set `UseBoundedCache=false` | < 1 minute |

### 5.4 Validation Approach

1. **Shadow mode (2 weeks):** Compare old vs. new pipeline results on 10% of queries. Log divergences. Target: 0 divergences.
2. **Canary (1 week):** Run new pipeline as primary on 1 canary instance. Monitor error rates, latency p50/p95/p99, and result correctness.
3. **Full rollout:** Expand to all instances. Monitor for 1 week.
4. **Consolidation:** Only after 3 weeks of zero-divergence operation, deploy code that removes old pipeline.

---

## 6. Testing Strategy

### 6.1 Unit Tests

| Area | What to test | Priority |
|---|---|---|
| `AggregationDispatcher` | Every combination of `AggregationType` x `{int, long, decimal, double, float}` | HIGH |
| `AggregationDispatcher` | `NotSupportedException` for unsupported types (e.g., `string`, `DateTime`) | HIGH |
| `SpecificationEvaluator.Apply()` | Delegates to `SpecificationQueryBuilder.BuildQuery()` (verify via mock) | MEDIUM |
| `SpecificationEvaluator.ExecuteSingleAsync` | Cardinality enforcement: `First` throws on empty, `Single` throws on >1 | HIGH |
| `SpecificationEvaluator.ExecuteListAsync` | Compiled vs. dynamic path selection based on complexity score | MEDIUM |
| `LoggingEvaluatorDecorator` | Logs correct structured fields; timing is recorded; errors logged with exception | LOW |
| `PersistenceFeatureFlags` | Default values after removal of migration flags | LOW |

### 6.2 Integration Tests (EF Core + Real DB)

Use **Testcontainers** for SQL Server or PostgreSQL. Each test class gets a fresh container.

| Test | Description | Priority |
|---|---|---|
| `ListAsync_WithCriteria_ReturnsFilteredResults` | Seed data, query with spec, verify filtered results | HIGH |
| `ListAsync_WithOrderingAndPaging` | Verify `OrderBy` + `Skip` + `Take` produce correct SQL | HIGH |
| `GetAsync_WithCardinality_Single_ThrowsOnMultiple` | Seed 2 matching rows, spec with `Single`, verify exception | HIGH |
| `UpdateAsync_WithoutExistenceCheck_SavesDirectly` | Update without prior read; verify single SQL statement in log | HIGH |
| `RemoveRangeAsync_UsesServerSideDelete` | Seed 100 rows, delete via spec, verify `ExecuteDeleteAsync` generates `DELETE FROM` (not `SELECT` + `DELETE`) | HIGH |
| `ExecuteScalarAsync_Sum_Int` | Seed data with known values, verify sum | HIGH |
| `ExecuteAnalyticsAsync_GroupBy_WithAggregations` | GroupBy + Sum + Count, verify grouped results | MEDIUM |
| `MultiContextUnitOfWork_TransactionRollback` | Two contexts, fail in second, verify first is rolled back | HIGH |
| `BoundedCache_EvictsOldEntries` | Populate > 10K cache entries, verify memory is bounded | MEDIUM |
| `CompiledQueryCache_SameSpecShape_ReusesCachedQuery` | Two specs with different parameter values but same shape, verify cache hit | MEDIUM |

### 6.3 Regression Tests

| Scenario | How to verify |
|---|---|
| Specification criteria with `Expression.Invoke` | Test combined specifications (And/Or combinators) translate to SQL without client evaluation |
| Include chains (flat) | Verify `Include(x => x.Navigation)` generates correct JOIN |
| NoTracking flag | Verify entities returned from `ListAsync` with `NoTracking=true` are not tracked |
| SplitQuery flag | Verify `AsSplitQuery()` is applied (check SQL log for multiple queries) |
| Analytics with Having clause | Verify `Having` predicate is applied server-side |

### 6.4 Performance Benchmarks

Use **BenchmarkDotNet** with a local SQL Server (Testcontainers).

| Benchmark | Before | Expected After | Measurement |
|---|---|---|---|
| Simple `ListAsync` (10 rows) | Baseline | No regression (< 5%) | Latency (ms), allocations |
| `ExecuteScalarAsync` (Sum, 10K rows) | Baseline + reflection overhead | > 50% faster (no reflection) | Latency (ms) |
| `UpdateAsync` (single entity) | 2 round-trips | 1 round-trip | SQL statement count |
| `RemoveRangeAsync` (1K entities) | SELECT + DELETE (materializes all) | Single DELETE statement | Memory allocation, SQL statement count |
| Compiled query cache hit | Baseline | No regression | Latency (ns) |

### 6.5 Recommended Test Infrastructure

| Tool | Purpose |
|---|---|
| **xUnit** | Test framework (already in use) |
| **Testcontainers.MsSql** or **Testcontainers.PostgreSql** | Real database for integration tests |
| **NSubstitute** | Mocking (already in use) |
| **BenchmarkDotNet** | Performance benchmarks |
| **Verify** (optional) | Snapshot testing for SQL output verification |
| **Microsoft.EntityFrameworkCore.InMemory** | Fast unit tests (already in use, keep for unit tests only) |

---

## 7. DevSecOps & Production Readiness

### 7.1 Observability Improvements

| Area | Current | Target |
|---|---|---|
| **Structured logging** | `LoggingSpecificationExecutor` logs aggregate type, spec type, elapsed ms, result count | Preserve all; add operation type (list/single/scalar/analytics) |
| **Metrics** | None (only logs) | `System.Diagnostics.Metrics`: query duration histogram, query count counter, error counter |
| **Tracing** | None | Add `ActivitySource` for distributed tracing: one `Activity` per query execution with spec metadata as tags |
| **Health checks** | None | Add `IHealthCheck` that verifies DbContext connectivity |

### 7.2 Performance Monitoring Plan

| Metric | Alert threshold | Action |
|---|---|---|
| `dsr.persistence.query.duration` p99 | > 500ms for 5 minutes | Investigate slow queries; check if compiled cache is being evicted |
| `dsr.persistence.query.errors` rate | > 1% for 5 minutes | Check DB connectivity, query translation errors |
| Memory usage (process) | > 20% growth over 24h | Check if unbounded cache was accidentally enabled |
| `dsr.persistence.query.count` | Unexpected drop > 50% | Possible DI registration issue; verify evaluator is resolved |

### 7.3 Safe Rollout Strategy

| Environment | Duration | Criteria to proceed |
|---|---|---|
| **Dev/Test** | 2 days | All tests pass; no compilation errors |
| **Staging** | 1 week | Shadow mode: 0 divergences on 10% sample |
| **Canary (1 prod instance)** | 1 week | p99 latency within 10% of baseline; error rate < 0.1% |
| **Full production** | Ongoing | 2 weeks stable before consolidation deployment |
| **Post-consolidation** | 2 weeks monitoring | No regressions; old pipeline code removed |

### 7.4 Alerts to Detect Regressions

| Alert | Condition | Severity |
|---|---|---|
| Query latency spike | p99 > 2x baseline for > 5 min | HIGH |
| Error rate increase | > 0.5% error rate for > 3 min | HIGH |
| Shadow divergence | Any divergence during shadow phase | MEDIUM |
| Memory growth | RSS > 20% above 7-day average | MEDIUM |
| Compiled cache miss rate | > 30% miss rate for > 10 min | LOW |

---

## 8. Risk Mitigation Plan

### R1: Sync-over-async deadlock under load

| | |
|---|---|
| **Mitigation** | Remove all sync methods (Epic 3). Ship deprecation in v1.1.0, remove in v2.0.0. |
| **Detection** | Thread pool exhaustion metrics; ASP.NET Core `ThreadPool.PendingWorkItemCount` alert |
| **Fallback** | If consumers cannot migrate to async immediately, provide a `SyncAdapter<T>` utility that uses `Task.Run` wrapper (document as temporary) |

### R2: Reflection aggregation breaks on EF Core update

| | |
|---|---|
| **Mitigation** | Replace all reflection with `AggregationDispatcher` static dispatch (Epic 2). |
| **Detection** | `MissingMethodException` or `TargetInvocationException` in aggregation paths |
| **Fallback** | Pin EF Core version until migration complete; `AggregationDispatcher` eliminates this risk entirely |

### R3: Shadow mode doubles DB load

| | |
|---|---|
| **Mitigation** | Use `ShadowSampleRate=0.1` (10%) during validation; never 100% in production. Remove shadow mode entirely after consolidation (Epic 5). |
| **Detection** | DB CPU/connection count metrics; query rate doubling |
| **Fallback** | Disable shadow mode via config (`ShadowModeEnabled=false`) — immediate, no deploy |

### R4: Unbounded cache memory leak

| | |
|---|---|
| **Mitigation** | Default `UseBoundedCache=true` (Story 4.4). Bounded cache uses `IMemoryCache` with 10K entry limit. |
| **Detection** | Process RSS growing linearly over time; cache size metrics |
| **Fallback** | Already mitigated by default change; consumers can increase limit via config |

### R5: Dual pipeline maintenance drift

| | |
|---|---|
| **Mitigation** | Consolidate to single pipeline (Epic 1). This is the highest-priority epic. |
| **Detection** | Divergent behavior between shadow and primary results |
| **Fallback** | Feature flags allow instant rollback to old pipeline |

### R6: UpdateAsync extra round-trip

| | |
|---|---|
| **Mitigation** | Remove existence check (Story 4.1). Let EF Core handle it at `SaveChangesAsync`. |
| **Detection** | Extra SELECT statements in query logs before UPDATE |
| **Fallback** | If consumers depend on the pre-check, they can add it at the application layer |

### R7: Breaking changes in v2.0.0

| | |
|---|---|
| **Mitigation** | Ship v1.1.0 with `[Obsolete]` attributes on sync methods and `ICompiledSpecificationExecutor`. Give consumers a release cycle to migrate. Provide a migration guide. |
| **Detection** | Compilation warnings in consumer projects |
| **Fallback** | Consumers can stay on v1.x until they're ready to migrate |

---

## 9. Timeline & Execution Plan

### Sprint Allocation (2-week sprints, 3 engineers)

```
Week 1-2: Sprint 1 — Foundation
├── Engineer A: Epic 4 (Stories 4.1, 4.2, 4.3, 4.4, 4.5) — Quick wins [PARALLELIZABLE]
├── Engineer B: Epic 2 (Story 2.1) — AggregationDispatcher [PARALLELIZABLE]
└── Engineer C: Epic 3 (Story 3.1) — Deprecate sync methods (v1.1.0) [PARALLELIZABLE]
    + Set up Testcontainers integration test infrastructure

Week 3-4: Sprint 2 — Pipeline Consolidation
├── Engineer A: Epic 1 (Stories 1.1, 1.2) — Unify query building + switch ReadEFRepository
├── Engineer B: Epic 2 (Story 2.2) — Wire AggregationDispatcher into evaluator [DEPENDS ON 2.1]
└── Engineer C: Epic 1 (Story 1.3) — DI for EFRepository inner repos + integration tests

    >>> Deploy v1.1.0 with deprecations + quick wins <<<
    >>> Enable shadow mode in staging (ShadowModeEnabled=true, ShadowSampleRate=0.1) <<<

Week 5-6: Sprint 3 — Consolidation + Canary
├── Engineer A: Epic 1 (Stories 1.4, 1.5) — Remove old pipeline [DEPENDS ON 1.1, 1.2, 1.3]
├── Engineer B: Epic 6 (Story 6.1) — Logging decorator for ISpecificationEvaluator [DEPENDS ON 1.4]
└── Engineer C: Epic 3 (Story 3.2) — Remove sync implementations [DEPENDS ON 3.1 in v1.1.0]
    + Performance benchmarks (before vs after)

    >>> Deploy canary in production (UseNewSpecificationEvaluator=true on 1 instance) <<<
    >>> Monitor for 1 week <<<

Week 7-8: Sprint 4 — Cleanup + Release
├── Engineer A: Epic 5 (Stories 5.1, 5.2, 5.3, 5.4) — Remove migration infrastructure
├── Engineer B: Epic 6 (Story 6.2) — OpenTelemetry metrics
└── Engineer C: Documentation, migration guide, version bump to 2.0.0

    >>> Full production rollout <<<
    >>> Monitor for 2 weeks <<<
    >>> Deploy v2.0.0 (consolidation complete) <<<
```

### Dependency Graph

```
                    ┌─────────────┐
                    │  Epic 4     │  (Quick wins — no dependencies)
                    │  Sprint 1   │
                    └─────────────┘

┌─────────────┐     ┌─────────────┐     ┌─────────────┐
│  Epic 2.1   │────▶│  Epic 2.2   │     │  Epic 3.1   │  (Deprecations)
│  Sprint 1   │     │  Sprint 2   │     │  Sprint 1   │
└─────────────┘     └─────────────┘     └──────┬──────┘
                                               │
┌─────────────┐     ┌─────────────┐     ┌──────▼──────┐
│  Epic 1.1   │────▶│  Epic 1.4   │     │  Epic 3.2   │  (Remove sync)
│  Epic 1.2   │────▶│  Epic 1.5   │     │  Sprint 3   │
│  Epic 1.3   │────▶│  Sprint 3   │     └─────────────┘
│  Sprint 2   │     └──────┬──────┘
└─────────────┘            │
                    ┌──────▼──────┐     ┌─────────────┐
                    │  Epic 5     │     │  Epic 6.1   │
                    │  Sprint 4   │     │  Sprint 3   │
                    └─────────────┘     └──────┬──────┘
                                               │
                                        ┌──────▼──────┐
                                        │  Epic 6.2   │
                                        │  Sprint 4   │
                                        └─────────────┘
```

### What Can Be Parallelized

| Parallel tracks | Stories |
|---|---|
| Track A: Quick wins | 4.1, 4.2, 4.3, 4.4, 4.5 (all independent) |
| Track B: Aggregation | 2.1 (independent of everything) |
| Track C: Async migration | 3.1 deprecation (independent) |
| Sprints 1-2 tracks | A, B, C are fully parallelizable |

### What Must Be Sequential

| Dependency | Reason |
|---|---|
| 1.1 before 1.4 | Must unify query building before removing old pipeline |
| 1.2 before 1.4 | Must switch `ReadEFRepository` before removing old interface |
| 1.4 before 5.x | Must remove old pipeline before cleaning up migration infrastructure |
| 1.4 before 6.1 | Must have new interface before adapting logging decorator |
| 3.1 before 3.2 | Must deprecate before removing |
| 2.1 before 2.2 | Must create dispatcher before wiring it in |

---

## 10. Definition of Done

### Technical Metrics

| Metric | Current | Target | How to measure |
|---|---|---|---|
| Total source lines | ~3,200 | < 1,900 | `find . -name '*.cs' \| xargs wc -l` |
| Number of executor/evaluator classes | 7 | 2 (`SpecificationEvaluator` + `LoggingEvaluatorDecorator`) | File count |
| Feature flags | 6 | 3 | Count in `PersistenceFeatureFlags` |
| Reflection call sites | 12+ | 0 | `grep -r 'GetMethods\|MakeGenericMethod\|\.Invoke(' --include='*.cs'` |
| Duplicated query-building code paths | 2 | 1 | Only `SpecificationQueryBuilder.BuildQuery` builds queries |
| Sync-over-async methods | 14 | 0 | `grep -r 'GetAwaiter().GetResult()' --include='*.cs'` |
| Files in project | ~31 | ~18 | `find . -name '*.cs' \| wc -l` |

### Performance

| Metric | Target |
|---|---|
| `ListAsync` latency | No regression vs. baseline (< 5% variance) |
| `ExecuteScalarAsync` latency | > 50% improvement (no reflection) |
| `UpdateAsync` SQL round-trips | 1 (was 2) |
| `RemoveRangeAsync` memory | Constant (was O(n) for n entities) |
| Compiled query cache memory | Bounded at 10K entries |

### Stability

| Indicator | Target |
|---|---|
| Shadow mode divergences | 0 for 2+ weeks |
| Canary error rate | < 0.1% |
| Production p99 latency | Within 10% of pre-refactor baseline |
| Test coverage (new code) | > 90% line coverage |
| Integration test suite | Passes against SQL Server, PostgreSQL, SQLite |

### Developer Experience

| Indicator | Target |
|---|---|
| Onboarding: "How does a query execute?" | Single code path to follow (1 pipeline, not 2) |
| Adding a new aggregation type | Add 1 case to `AggregationDispatcher` switch (was: copy reflection in 2 files) |
| DI registration understanding | `AddCompiledQueriesPersistence` < 60 lines (was: 95 lines with 3 conditional branches) |
| API surface | Async-only; no ambiguity about sync vs. async |
| Consistent with sibling providers | Mongo, Dapper, and EF all use `ISpecificationEvaluator` pattern |

### Release Checklist

- [ ] All unit tests pass
- [ ] All integration tests pass (Testcontainers + SQL Server)
- [ ] BenchmarkDotNet results show no regression on critical paths
- [ ] `grep` confirms 0 reflection call sites, 0 `.GetAwaiter().GetResult()`
- [ ] `ICompiledSpecificationExecutor` does not exist in the solution
- [ ] Shadow/Canary/CardinalityTelemetry/CollectionComparer/TranslationGuard files deleted
- [ ] README.md updated with new architecture
- [ ] Migration guide written for v1.x -> v2.0.0 consumers
- [ ] NuGet version bumped to 2.0.0
- [ ] CHANGELOG.md documents all breaking changes
- [ ] OpenTelemetry metrics registered and tested

---

*This plan is ready for sprint planning. Each story has clear acceptance criteria and can be picked up independently within its dependency constraints.*
