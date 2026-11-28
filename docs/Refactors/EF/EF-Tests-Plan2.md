# EF Persistence Layer: Governed "Break the Engine" Test Platform

**Version:** 2.0 (Governed)
**Date:** 2026-04-14
**Engine Version:** V14.4.3
**Governance Model:** CLAUDE.md Sections A-J
**Target:** `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/`

---

## 1. Governance Validation

### 1.1 Tier 0 Risk Inventory

Before any design work, all potential Tier 0 violations are identified and mitigated.

| Tier 0 Invariant | Risk in Test Platform | Mitigation | Enforcement Skill |
|---|---|---|---|
| **No breaking public abstractions** | Test infrastructure could accidentally expose types that become de-facto public API | All test types are `internal`. No `[InternalsVisibleTo]` added. | `governance/abstraction-leakage-detector` |
| **No leaky abstractions** | Test harness could depend on EF Core internals (expression tree structure, cache key format) | Harness consumes only `ISpecificationEvaluator` (public interface). Internal access via `InternalsVisibleTo` already exists in csproj for `CompiledQueryCache` (internal but in same test assembly). | `governance/abstraction-leakage-detector` |
| **No non-deterministic tests** | Random-based fuzzing, timing-dependent concurrency assertions | ALL randomness flows through `DeterministicSeedProvider` with `DSR_TEST_SEED` env var. NO timing assertions -- only state/counter assertions. `Barrier` for synchronized start. | `governance/concurrency-safety` |
| **No hidden side effects** | Static `Meter` in `QueryCircuitBreaker` leaks across test instances. `CompiledQueryCache` static state. | Circuit breaker tests use `[Collection("CircuitBreaker")]` for sequential execution. Cache tests use isolated instances per test. | `governance/test-contract-enforcer` |
| **No EF Core undefined behavior** | InMemory provider does not support `EF.CompileAsyncQuery`, has incomplete GroupBy | `FakeComplexityAnalyzer.ShouldUseCompiledQuery = false` (forces dynamic path). GroupBy tests gated behind `[Trait("Category", "RequiresPostgres")]`. | `persistence/expression-translation-safety` |
| **No uncontrolled cache growth** | Test creates many `CompiledQueryCache` instances, each with unbounded `ConcurrentDictionary` | Each harness instance creates fresh caches. `IAsyncDisposable` pattern ensures cleanup. `BoundedCompiledQueryCache` tests use `UseBoundedCache=true`. | `performance/cache-correctness` |
| **No silent failures** | Shadow channel drops tasks silently. Circuit breaker swallows exceptions. | Every test asserts on explicit outcome. `dropped + executed == enqueued` invariant enforced. Exception type filtering explicitly tested. | `observability/observability-standards` |

### 1.2 Tier 1 Guardrails

| Guideline | How Enforced |
|---|---|
| Deterministic systems | `DeterministicSeedProvider` with `XxHash32` (not `string.GetHashCode` which is randomized per-process). All seeds logged for replay. |
| Composable abstractions | `EngineTestHarness` is the single entry point. `SpecScenarioBuilder` composes data + spec + assertion. No test constructs evaluators directly. |
| Observability-first | `TelemetryCollector` wraps `MeterListener` for in-process metric assertion. Every pillar asserts on at least one metric. |
| Minimal EF Core coupling | Tests consume `ISpecificationEvaluator` interface, not `SpecificationEvaluator` concrete. Only `Infrastructure/` files touch internals. |
| Explicit over implicit | No default-true flags. No auto-seeding. Every test explicitly seeds data, creates specs, and asserts outcomes. |

### 1.3 Tier 2 Flexibility

| Area | Decision | Rationale |
|---|---|---|
| Naming | `*Tests.cs` suffix, `Infrastructure/` for shared types | Matches existing convention in `FitnessFunctions/`, `Regression/`, `Observability/` |
| Internal structure | One file per test class, one class per concern | Existing pattern: `ShadowExecutionChannelTests.cs` = one class, one file |
| BenchmarkDotNet placement | Same test project, `[Trait("Category", "Benchmark")]` | Avoids project proliferation. Conditional compilation guards Debug mode. |

### 1.4 Dependency Direction Validation

```
Test Infrastructure → ISpecificationEvaluator (public interface)
Test Infrastructure → CompiledQueryCache (internal, same assembly)
Test Infrastructure → PersistenceFeatureFlags (public)
Test Infrastructure → QueryCircuitBreaker (public IQueryCircuitBreaker)
Test Infrastructure → CircuitBreakerSpecificationEvaluator (internal, same assembly)
Test Infrastructure → ValidationMode (internal, same assembly)

Direction: Tests → Production (correct, inward-flowing)
Violation: NONE
```

**Governance Skill:** `governance/dependency-direction-enforcer` -- PASS

---

## 2. Multi-Agent Design Discussion

### 2.1 Harness Designer (Lead) Opens

**Proposal:** Shared harness in `Infrastructure/` that wires both pipelines against isolated InMemory databases. Key design:

1. `EngineTestHarness` owns `DbContextOptions<RichTestDbContext>` lifecycle, two separate `CompiledQueryCache` instances (one per pipeline), `PersistenceFeatureFlags` overrides.
2. Tests never construct evaluators directly -- they call `harness.ExecuteNewAsync()`, `harness.ExecuteLegacyAsync()`, or `harness.ExecuteDualAsync()`.
3. `SpecScenarioBuilder` provides fluent data+spec+assertion construction with deterministic seeding.
4. `ParallelExecutionRunner` uses `Barrier(N)` for synchronized start and CAS-based peak tracking.

**Governance check:** Does this introduce new abstractions?

> **Architecture Skill (`architecture/abstraction-designer`):** The harness is test-only infrastructure. It does not extend the public API surface. `RichTestAggregate` is `internal` and lives in the test project. No governance concern.

---

### 2.2 EF Core & Query Engine Expert Critiques

**CHALLENGE 1 -- Compiled query path untestable on InMemory.**

`SpecificationEvaluator.ExecuteListAsync` (line 119) calls `ShouldCompile()`, which delegates to `ISpecificationComplexityAnalyzer`. With `FakeComplexityAnalyzer.ShouldUseCompiledQuery = false`, the compiled path (`_cache.GetOrAdd`) is NEVER reached. This means:

- Cache hit/miss stats are never incremented through the evaluator
- `_cache.GetOrAdd(key, () => spec.Create())` is never called
- The `InvalidOperationException` on line 125 (bad delegate type) is never tested

**Resolution:** Provide a second analyzer stub: `CompiledPathAnalyzer` with `ShouldUseCompiledQuery = true`. BUT: on InMemory, `spec.Create()` returns null or a non-functional delegate. So the compiled-path tests must:
1. Use `CompiledPathAnalyzer` only for cache key generation and stats tests
2. Accept that the actual delegate execution will fail on InMemory
3. For end-to-end compiled query correctness, require Testcontainers.PostgreSql (Phase 9 stretch goal)

**Governance Skill (`persistence/expression-translation-safety`):** InMemory is not a real provider. Tests that assert on SQL translation correctness MUST NOT use InMemory. The plan correctly gates GroupBy and compiled-query execution behind `[Trait("Category", "RequiresPostgres")]`.

**CHALLENGE 2 -- `BuildCacheKey` suffix logic (line 287-295) is `private static`.**

Tests cannot directly validate cache key format. But they CAN validate the *effect*: same spec with `NoTracking=true` vs `false` must produce different cache entries. The `CacheKeyCollisionTests` assert on `CompiledQueryCache.GetStats().EntryCount` after two calls with different tracking states.

**Governance Skill (`api-contract/public-surface-diff`):** `BuildCacheKey` is private. Testing it through its public effects (cache entry count, hit/miss) is correct. No abstraction leakage.

**CHALLENGE 3 -- `ExecuteAnalyticsAsync` returns `IReadOnlyList<dynamic>`.**

The `dynamic` return type (line 230) makes comparison non-trivial. The `ResultComparerFactory` dispatches to `GroupedComparer<T>` for `QueryKind.Grouped`, but `T` is `IReadOnlyList<dynamic>` which has no structural equality.

**Resolution:** Analytics tests use `JsonSerializer.Serialize()` for structural comparison. This is explicitly a Tier 2 concern (naming/structure) not a Tier 0 violation, because `ExecuteAnalyticsAsync` is the legacy obsolete path scheduled for V15 removal.

---

### 2.3 SRE & Concurrency Engineer Critiques

**CHALLENGE 1 -- `QueryCircuitBreaker._lock` is `Lock` (not `SemaphoreSlim`).**

The .NET 9+ `Lock` type (line 44 of `QueryCircuitBreaker.cs`) is a thin wrapper over `Monitor.Enter`/`Exit`. Key implications:
- Non-reentrant -- same thread taking the lock twice deadlocks
- Lock acquisition order is non-deterministic under contention
- `RecordFailure` and `RecordSuccess` both acquire the lock

Tests must:
- Assert on *outcomes* (final state, counter values), never on *ordering*
- Use `Barrier` to maximize contention, not `Task.Delay` to simulate it
- Set timeout to 10s (100x expected for 100ms `openDuration`)

**Governance Skill (`governance/concurrency-safety`):** No `Task.Run` without structured concurrency. All concurrent tests use `ParallelExecutionRunner` which tracks every task to completion or timeout. No fire-and-forget.

**CHALLENGE 2 -- Static `_currentState` field (line 29).**

`QueryCircuitBreaker._currentState` is `static volatile int`. Multiple breaker instances in different tests SHARE this field. The observable gauge reads it via static lambda.

**Resolution:** Circuit breaker telemetry tests must run in `[Collection("CircuitBreaker")]` to ensure sequential execution. Alternatively, use delta-based assertions: snapshot before, act, snapshot after, assert on delta.

**Governance Correction:** Harness Designer proposed running all concurrency tests in parallel. **REJECTED for circuit breaker tests.** The static state means concurrent circuit breaker tests corrupt each other. This is a Tier 0 violation (non-deterministic tests).

> **Correction applied:** `CircuitBreakerBehaviorTests` and `CircuitBreakerConcurrencyTests` are in `[Collection("CircuitBreaker")]`. All other concurrency tests run in parallel.

**CHALLENGE 3 -- `ShadowExecutionChannel` CRIT-01 regression guard.**

The existing `ShadowExecutionChannelTests.SemaphoreSlots_NeverLeaked_UnderRapidCancellation` (100 tasks) is the regression guard. Adding 500-task stress tests must NOT weaken this guard. The new stress tests are ADDITIVE, not replacement.

**Governance Skill (`governance/test-contract-enforcer`):** Existing test files are immutable. New tests extend coverage, never modify or replace existing tests.

---

### 2.4 Observability & Performance Engineer Critiques

**CHALLENGE 1 -- `MeterListener` lifecycle vs. static `Meter`.**

`QueryCircuitBreaker` creates a static `Meter` on line 22:
```csharp
private static readonly Meter _meter = new("Dsr.Architecture.Persistence.EF", "1.0");
```

`MeterListener.InstrumentPublished` fires only for instruments created AFTER the listener starts. Since the breaker's meter is static (created at class load), the listener must be started BEFORE any breaker instance is created.

**Resolution:** `TelemetryCollector` must be instantiated before the test's `QueryCircuitBreaker`. Test fixture construction order: `TelemetryCollector` first, then production types. Add a fitness function: `FF-070: TelemetryCollector must be constructed before production types in chaos tests`.

**Actually, correction:** `MeterListener.InstrumentPublished` also fires for already-published instruments when `Start()` is called. The `MeterListener` enumerates all existing instruments at `Start()` time. So construction order doesn't matter. But the listener must subscribe to the correct meter name: `"Dsr.Architecture.Persistence.EF"`.

**CHALLENGE 2 -- BenchmarkDotNet in Debug mode.**

BenchmarkDotNet throws `InvalidOperationException` when run in Debug configuration. The xUnit wrapper must handle this gracefully.

**Resolution:** Use `[Fact(Skip = "Requires Release configuration")]` with a runtime check:
```csharp
#if !RELEASE
    [Fact(Skip = "Benchmarks require Release configuration")]
#else
    [Fact]
#endif
```

**Governance Skill (`performance/compiled-query-stability`):** Benchmark baselines must be stored as JSON artifacts, not hardcoded thresholds. Performance regressions are detected by trend, not by absolute value.

---

### 2.5 DevEx & CI/CD Engineer Critiques

**CHALLENGE 1 -- `string.GetHashCode()` is randomized per-process.**

`DeterministicSeedProvider` in Plan v1 used `string.GetHashCode()` for seed derivation. In .NET, this is randomized per-process (DOTNET_HASHCODE_RANDOMIZATION is on by default). Two runs of the same test on the same machine can produce different seeds.

**GOVERNANCE VIOLATION (Tier 0): Non-deterministic tests.**

**Resolution:** Use `System.IO.Hashing.XxHash32` or a manual FNV-1a hash. XxHash32 is deterministic, fast, and available in .NET 10.

```csharp
private static int StableHash(string input)
{
    var bytes = System.Text.Encoding.UTF8.GetBytes(input);
    var hash = System.IO.Hashing.XxHash32.HashToUInt32(bytes);
    return unchecked((int)hash);
}
```

**CHALLENGE 2 -- Test execution time budget.**

Current CI: fitness-functions (~5s) + unit-tests (~30s) + 3 scanners (~5s each) = ~50s.
New additions: Fast (~30s) + Heavy (~120s) + Chaos (~60s) + Benchmark (~120s) = ~330s.

Heavy + Chaos + Benchmark only run on main/nightly, not PRs. PR-blocking tests: existing + Fast = ~80s total. Acceptable.

**CHALLENGE 3 -- Category enforcement.**

If a new test lacks `[Trait("Category", "...")]`, it runs in ALL filter modes, potentially slowing PRs.

**Resolution:** Add fitness function `FF-080: All [Fact] methods in new test directories must have a Category trait`. Scan `Correctness/`, `Concurrency/`, `CacheStress/`, `ValidationMode/`, `Aggregations/`, `Fuzzing/`, `Benchmarks/`, `Chaos/` directories.

---

### 2.6 Conflict Resolution Summary

| Conflict | Agents | Resolution | Governance Ref |
|---|---|---|---|
| Shared vs separate caches | Harness Designer vs SRE | **Separate caches per pipeline** -- shared cache causes false hits | Tier 0: No hidden side effects |
| Parallel vs sequential circuit breaker tests | Harness Designer vs SRE | **Sequential** (`[Collection("CircuitBreaker")]`) -- static `_currentState` field | Tier 0: No non-deterministic tests |
| `string.GetHashCode` for seed derivation | Harness Designer vs DevEx | **XxHash32** -- deterministic across processes and platforms | Tier 0: No non-deterministic tests |
| BenchmarkDotNet in same project vs separate | Observability vs DevEx | **Same project**, conditional compilation guard | Tier 2: Internal structure |
| 500 vs 5000 stress tasks | SRE vs DevEx | **500 default (Heavy), 5000 nightly (StressExtended)** | Tier 1: Composable, no flaky tests |
| InMemory for compiled-query tests | EF Expert vs Harness Designer | **InMemory + FakeComplexityAnalyzer for unit tests. Testcontainers for integration** | Tier 0: No EF Core undefined behavior |

**Governance Skills applied:** `governance/concurrency-safety`, `governance/test-contract-enforcer`, `persistence/expression-translation-safety`, `performance/cache-correctness`, `governance/abstraction-leakage-detector`

---

## 3. Final Governed Architecture

### 3.1 System Boundary Diagram

```
                    ┌─────────────────────────────────────┐
                    │           Test Layer                 │
                    │  (Internal, no public surface)       │
                    │                                      │
                    │  ┌────────────────────────────────┐  │
                    │  │     Infrastructure/             │  │
                    │  │  EngineTestHarness              │  │
                    │  │  SpecScenarioBuilder            │  │
                    │  │  ParallelExecutionRunner        │  │
                    │  │  ValidationComparator           │  │
                    │  │  CacheInspectionTools           │  │
                    │  │  SpecFuzzer                     │  │
                    │  │  TelemetryCollector             │  │
                    │  │  FaultInjector                  │  │
                    │  │  ChaosSpecificationEvaluator    │  │
                    │  │  DeterministicSeedProvider      │  │
                    │  └──────────┬─────────────────────┘  │
                    │             │ consumes                │
                    │  ┌──────────▼─────────────────────┐  │
                    │  │  Pillar Test Classes (8)        │  │
                    │  │  Correctness/ Concurrency/      │  │
                    │  │  CacheStress/ ValidationMode/   │  │
                    │  │  Aggregations/ Fuzzing/         │  │
                    │  │  Benchmarks/ Chaos/             │  │
                    │  └──────────┬─────────────────────┘  │
                    └─────────────┼─────────────────────────┘
                                  │ depends on (inward)
                    ┌─────────────▼─────────────────────────┐
                    │        Production Layer                │
                    │  ISpecificationEvaluator (public)      │
                    │  IQueryCircuitBreaker (public)         │
                    │  PersistenceFeatureFlags (public)      │
                    │  CompiledQueryCache (internal)         │
                    │  SpecificationEvaluator (internal)     │
                    │  CircuitBreakerSpecEval (internal)     │
                    │  ValidationMode (internal)             │
                    │  MigrationValidationStrategy (internal)│
                    │  ResultComparerFactory (internal)      │
                    │  QueryCircuitBreaker (public)          │
                    │  ShadowExecutionChannel (internal)     │
                    └───────────────────────────────────────┘
```

**Governance enforcement point:** The boundary between test layer and production layer is the `ISpecificationEvaluator` public interface. Internal types are accessed only within `Infrastructure/` files, never in pillar test classes. This is verified by fitness function `FF-075`.

### 3.2 Folder Organization

```
tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/
  # ─── EXISTING (IMMUTABLE per governance/test-contract-enforcer) ───
  SpecificationEvaluatorTests.cs                  # TestDbContext, TestAggregate, TestSpecification,
                                                   # TestAnalyticsSpec, FakeComplexityAnalyzer
  FitnessFunctions/
    ArchitecturalFitnessTests.cs                  # FF-001 through FF-007
    QueryPlanFitnessTests.cs                      # FF-063 through FF-069
    ConcurrencySafetyFitnessTests.cs              # FF-008 through FF-011
    ReflectionEliminationFitnessTests.cs          # FF-020 through FF-026
  Regression/
    CompiledQueryRegressionTests.cs               # 1000-thread safety, cache stats
  Observability/
    ShadowExecutionChannelTests.cs                # CRIT-01 semaphore, bounded concurrency
    ShadowSpecificationExecutorTests.cs           # CRIT-02 fail-fast, CRIT-03 thread-safe sampling

  # ─── NEW: INFRASTRUCTURE (consumes internal production types) ───
  Infrastructure/
    RichTestAggregate.cs                          # AggregateRoot<int> with decimal Price, int Quantity,
                                                   # DateTime CreatedAt, string Category
    RichTestDbContext.cs                           # DbSet<RichTestAggregate>, ignores validation types
    TestDbContextFactory.cs                        # IDbContextFactory<RichTestDbContext> using InMemory
    DeterministicSeedProvider.cs                   # XxHash32-based, DSR_TEST_SEED env var
    EngineTestHarness.cs                           # Dual-pipeline orchestrator, IAsyncDisposable
    SpecScenarioBuilder.cs                         # Fluent: data + spec + assertion
    ParallelExecutionRunner.cs                     # Barrier + CAS peak tracking
    ValidationComparator.cs                        # IResultComparer<T> assertion wrapper
    CacheInspectionTools.cs                        # Stats snapshot, hit rate assertion
    SpecFuzzer.cs                                  # Deterministic spec generation
    TelemetryCollector.cs                          # MeterListener wrapper for metric assertion
    FaultInjector.cs                               # Deterministic fault injection (every Nth call)
    ChaosSpecificationEvaluator.cs                 # Decorates ISpecificationEvaluator with FaultInjector

  # ─── NEW: PILLAR TESTS (consumes only Infrastructure/ types) ───
  Correctness/                                     # [Trait("Category", "Fast")]
    DualEngineCorrectnessTests.cs
    CardinalityCorrectnessTests.cs
    ProjectionCorrectnessTests.cs

  Concurrency/                                     # [Trait("Category", "Heavy")]
    CacheThreadSafetyTests.cs
    EvaluatorConcurrencyTests.cs
    CircuitBreakerConcurrencyTests.cs              # [Collection("CircuitBreaker")]
    ShadowChannelStressTests.cs

  CacheStress/                                     # [Trait("Category", "Fast")] or "Heavy"
    CacheEvictionCorrectnessTests.cs
    CacheKeyCollisionTests.cs
    CacheStatsAccuracyTests.cs

  ValidationMode/                                  # [Trait("Category", "Fast")]
    ValidationModeIntegrationTests.cs
    MismatchDetectionTests.cs
    SamplingDistributionTests.cs
    ComparerCorrectnessTests.cs

  Aggregations/                                    # [Trait("Category", "Fast")]
    TypedAggregationTests.cs
    LegacyAnalyticsTests.cs
    GroupByCorrectnessTests.cs
    AggregationEdgeCaseTests.cs

  Fuzzing/                                         # [Trait("Category", "Heavy")]
    SpecFuzzerTests.cs
    InvalidQueryGenerationTests.cs
    ExpressionBoundaryTests.cs

  Benchmarks/                                      # [Trait("Category", "Benchmark")]
    EvaluatorBenchmarks.cs
    CacheBenchmarks.cs
    BenchmarkHarness.cs

  Chaos/                                           # [Trait("Category", "Chaos")]
    CircuitBreakerBehaviorTests.cs                 # [Collection("CircuitBreaker")]
    FailureInjectionTests.cs                       # [Collection("CircuitBreaker")]
    GracefulDegradationTests.cs                    # [Collection("CircuitBreaker")]
    FeatureFlagToggleTests.cs                      # [Trait("Category", "Fast")]

  FitnessFunctions/                                # EXTENDED (new fitness functions only)
    TestGovernanceFitnessTests.cs                  # FF-070+: Category trait enforcement,
                                                   # internal-only types, no direct evaluator construction
```

### 3.3 Governance Enforcement Points

| Enforcement Point | Location | Skill |
|---|---|---|
| All new types are `internal` | `Infrastructure/*.cs` | `governance/abstraction-leakage-detector` |
| No `Task.Run` without structured tracking | `ParallelExecutionRunner.cs` | `governance/concurrency-safety` |
| All randomness via `DeterministicSeedProvider` | `SpecFuzzer.cs`, all test files | `governance/concurrency-safety` |
| Circuit breaker tests are sequential | `[Collection("CircuitBreaker")]` | `governance/test-contract-enforcer` |
| Existing test files immutable | All existing `*.cs` files | `governance/test-contract-enforcer` |
| Category trait on every `[Fact]` | `FitnessFunctions/TestGovernanceFitnessTests.cs` | `ai-usability/cognitive-load-budget` |
| InMemory provider limitations documented | Test comments + `RequiresPostgres` trait | `persistence/expression-translation-safety` |

---

## 4. Phased Implementation Roadmap

### Phase 0: Infrastructure Foundation

**Objective:** Establish all shared test infrastructure. Every subsequent phase depends on this.

**Governance checks:**
- [ ] All new types are `internal`
- [ ] No `InternalsVisibleTo` added to production projects
- [ ] `DeterministicSeedProvider` uses `XxHash32`, not `string.GetHashCode()`
- [ ] `EngineTestHarness` creates separate `CompiledQueryCache` per pipeline
- [ ] `ParallelExecutionRunner` uses `Barrier`, no `Task.Delay`

| # | Task | File | Dependencies |
|---|------|------|-------------|
| 0.1 | Add `FluentAssertions 8.5.0`, `BenchmarkDotNet 0.14.x`, `System.IO.Hashing` (if not transitive) to csproj | `*.csproj` | None |
| 0.2 | Create `RichTestAggregate` -- `internal sealed class`, `AggregateRoot<int>`, properties: `Name`, `Price` (decimal), `Quantity` (int), `CreatedAt` (DateTime), `Category` (string) | `Infrastructure/RichTestAggregate.cs` | None |
| 0.3 | Create `RichTestDbContext` -- `internal class`, `DbSet<RichTestAggregate>`, ignores `ValidationCollector` and `DomainError` (same pattern as existing `TestDbContext` line 204) | `Infrastructure/RichTestDbContext.cs` | 0.2 |
| 0.4 | Create `TestDbContextFactory` -- `internal sealed class`, implements `IDbContextFactory<RichTestDbContext>`, each `CreateDbContext()` returns fresh InMemory DB with unique name | `Infrastructure/TestDbContextFactory.cs` | 0.3 |
| 0.5 | Create `DeterministicSeedProvider` -- `internal static class`, reads `DSR_TEST_SEED` env var (default: `20260414`), `GetSeed(string)` uses `XxHash32`, `CreateRandom(string)` returns `new Random(GetSeed(s))` | `Infrastructure/DeterministicSeedProvider.cs` | None |
| 0.6 | Create `EngineTestHarness` -- dual-pipeline orchestrator with `ExecuteNewAsync`, `ExecuteLegacyAsync`, `ExecuteDualAsync`, separate `CompiledQueryCache` per pipeline, `IAsyncDisposable` | `Infrastructure/EngineTestHarness.cs` | 0.3, 0.5 |
| 0.7 | Create `SpecScenarioBuilder` -- fluent builder with `WithData()`, `WithGeneratedData(count, seed)`, `WithSpec()`, `ExpectCount()`, `Build()` | `Infrastructure/SpecScenarioBuilder.cs` | 0.2 |
| 0.8 | Create `ParallelExecutionRunner` -- `internal static class`, `RunAsync(concurrency, work, timeout)`, `Barrier`-based start, CAS peak tracking, `ConcurrentBag<Exception>` error collection | `Infrastructure/ParallelExecutionRunner.cs` | None |
| 0.9 | Create `ValidationComparator` -- `internal static class`, `AssertEqual<T>()` and `AssertNotEqual<T>()` wrapping production `IResultComparer<T>` | `Infrastructure/ValidationComparator.cs` | 0.1 |
| 0.10 | Create `CacheInspectionTools` -- `internal static class`, `TakeSnapshot(cache)`, `AssertHitRate(cache, rate)`, `Delta(before, after)` | `Infrastructure/CacheInspectionTools.cs` | None |
| 0.11 | Create `SpecFuzzer` -- `internal sealed class`, constructor takes `int seed`, `GenerateValid()`, `GenerateEmpty()`, `GenerateExtreme()`, `GenerateInvalid()`, `GenerateBatch(count)` | `Infrastructure/SpecFuzzer.cs` | 0.5 |
| 0.12 | Create `TelemetryCollector` -- `internal sealed class : IDisposable`, wraps `MeterListener`, subscribes to named meters, accumulates `Counter<long>` and `Counter<int>`, `GetCounter()`, `GetGauge()`, `AssertCounterAtLeast()` | `Infrastructure/TelemetryCollector.cs` | None |
| 0.13 | Create `FaultInjector` -- `internal sealed class`, throws on every Nth call via `Interlocked.Increment`, `Enable()`/`Disable()`, default exception: `DbUpdateException` | `Infrastructure/FaultInjector.cs` | None |
| 0.14 | Create `ChaosSpecificationEvaluator` -- `internal sealed class : ISpecificationEvaluator`, decorates inner evaluator, calls `FaultInjector.MaybeThrow()` before each DB call, `Apply()` bypasses injector (pure expression) | `Infrastructure/ChaosSpecificationEvaluator.cs` | 0.13 |

**Exit criteria:**
- `dotnet build` succeeds
- `dotnet test --filter "Category!=Benchmark"` passes (all existing tests green)
- Zero modifications to existing files
- `grep -r "public class" Infrastructure/` returns zero matches (all `internal`)

---

### Phase 1: Correctness (Pillar 1)

**Objective:** Prove `SpecificationEvaluator` produces identical results to itself under different flag configurations for all 6 terminal operations on `ISpecificationEvaluator`.

**Governance checks:**
- [ ] Tests cover all 6 methods: `Apply`, `ExecuteListAsync`, `ExecuteProjectedAsync`, `ExecuteSingleAsync`, `ExecuteScalarAsync`, `ExecuteAnalyticsAsync`
- [ ] `DualEngineResult.Differences` provides field-level diagnostics (not just boolean)
- [ ] At least one "corruption canary" test: modify one result and assert `AreEqual == false`
- [ ] All tests have `[Trait("Category", "Fast")]`

| # | Task | File | Tests |
|---|------|------|-------|
| 1.1 | Dual-engine comparison for all terminal operations | `Correctness/DualEngineCorrectnessTests.cs` | 6 [Fact]: List (no criteria, with criteria), Single, Projected (name-only DTO), Scalar (Count via TestAnalyticsSpec), Analytics (scalar Count without GroupBy). Each seeds 3 aggregates, asserts `DualEngineResult.AreEqual`. |
| 1.2 | Cardinality enforcement matrix | `Correctness/CardinalityCorrectnessTests.cs` | 8 [Fact]: 4 cardinalities (First, FirstOrDefault, Single, SingleOrDefault) x 2 flag states (EnforceSpecCardinality true/false). Covers: First on empty (throws), Single on 3 (throws), FirstOrDefault on empty (null), SingleOrDefault on 3 (throws). References `ExecuteSingleAsync` lines 163-176. |
| 1.3 | Projection correctness | `Correctness/ProjectionCorrectnessTests.cs` | 3 [Fact]: Simple projection (Name only), compound (Name + Id anonymous type), empty result set (returns null per line 145 `FirstOrDefault()`). |
| 1.4 | Corruption canary | In `DualEngineCorrectnessTests.cs` | 1 [Fact]: Execute dual, manually tamper with `NewResult`, assert `AreEqual == false` and `Differences.Count > 0`. |

**Exit criteria:**
- Minimum 18 `[Fact]` methods
- `dotnet test --filter "Category=Fast"` passes
- Corruption canary catches the tampering

**Governance Skill applied:** `persistence/expression-translation-safety` -- all specs use InMemory-compatible expressions only.

---

### Phase 2: Concurrency (Pillar 2)

**Objective:** Prove thread safety under 1000 concurrent executions.

**Governance checks:**
- [ ] No `Task.Delay` or `Thread.Sleep` in assertions
- [ ] No timing-dependent assertions (only state/counter)
- [ ] `Barrier` for synchronized start
- [ ] Circuit breaker tests in `[Collection("CircuitBreaker")]`
- [ ] All tests have `[Trait("Category", "Heavy")]`

| # | Task | File | Tests |
|---|------|------|-------|
| 2.1 | Cache thread safety | `Concurrency/CacheThreadSafetyTests.cs` | 1 [Fact]: 1000 concurrent `GetOrAdd` with 50 unique keys. Assert: factory count per key <= 5 (ConcurrentDictionary race window). Assert: `TotalHits + TotalMisses == 1000`. Assert: `ParallelResult.Completed == true`. |
| 2.2 | Evaluator concurrency | `Concurrency/EvaluatorConcurrencyTests.cs` | 1 [Fact]: 1000 concurrent `ExecuteListAsync` on shared `DbContextOptions`. Assert: all 1000 return exactly 3 results (seeded data). Assert: no exceptions. Assert: completes within 30s. |
| 2.3 | Circuit breaker contention | `Concurrency/CircuitBreakerConcurrencyTests.cs` | 1 [Fact] `[Collection("CircuitBreaker")]`: 500 concurrent tasks -- mix of `RecordFailure(DbUpdateException)` and `RecordSuccess()` and `IsAllowed()`. Assert: no deadlock (completes within 10s). Assert: final state is valid enum value. Assert: no exceptions from the breaker itself. |
| 2.4 | Shadow channel stress | `Concurrency/ShadowChannelStressTests.cs` | 2 [Fact]: (a) 500 `TryEnqueue` with capacity=64, maxConcurrency=4. Assert: `dropped + executed + inFlight == enqueued`. Assert: peak concurrency <= 4. (b) `[Trait("Category", "StressExtended")]` variant at 5000 tasks. |

**Exit criteria:**
- All pass 10 consecutive runs without flake
- `ParallelExecutionRunner` used in all tests
- Circuit breaker tests are sequential

**Governance Skills applied:** `governance/concurrency-safety` (no untracked tasks), `governance/test-contract-enforcer` (existing shadow channel tests untouched).

---

### Phase 3: Cache Stress (Pillar 3)

**Objective:** Prove cache correctness under eviction and key edge cases.

**Governance checks:**
- [ ] `BoundedCompiledQueryCache` exercised via `PersistenceFeatureFlags.UseBoundedCache = true`
- [ ] Cache key differentiation covers all `BuildCacheKey` suffixes: `:nt`, `:t`, `:sq`
- [ ] Stats accuracy test allows 0.1% tolerance under concurrency

| # | Task | File | Tests |
|---|------|------|-------|
| 3.1 | Eviction behavior | `CacheStress/CacheEvictionCorrectnessTests.cs` | `[Trait("Category", "Fast")]`: Configure `BoundedCompiledQueryCache` with `IMemoryCache` SizeLimit=10. Insert 100 entries. Assert eviction count > 0. Re-access evicted key. Assert factory re-invoked. |
| 3.2 | Key collision prevention | `CacheStress/CacheKeyCollisionTests.cs` | `[Trait("Category", "Fast")]`: 3 [Fact]: (a) Same spec, `NoTracking=true` vs `false` -> 2 cache entries. (b) Same spec, `SplitQuery=true` -> `:sq` suffix, 2 entries. (c) Two different criteria specs -> different fingerprints -> different entries. |
| 3.3 | Stats accuracy | `CacheStress/CacheStatsAccuracyTests.cs` | `[Trait("Category", "Heavy")]`: 10000 operations under 100 concurrent tasks. Assert `|TotalHits + TotalMisses - totalOps| <= totalOps * 0.001`. |

**Exit criteria:**
- `BoundedCompiledQueryCache` path tested
- All 3 `BuildCacheKey` suffix combinations (`:nt`, `:t`, `:sq`) verified
- Stats tolerance: exact under sequential, 0.1% under concurrent

**Governance Skill applied:** `performance/cache-correctness` -- no uncontrolled cache growth, bounded eviction verified.

---

### Phase 4: Validation Mode (Pillar 4)

**Objective:** Exercise V14.4.3 validation pipeline end-to-end.

**Governance checks:**
- [ ] `MigrationValidationStrategy<RichTestDbContext>` wired via `IDbContextFactory`
- [ ] Mismatch tests do NOT use sampling (rate = 1.0)
- [ ] `MigrationMismatchException` thrown when `FailOnValidationMismatch = true`
- [ ] All 5 comparers tested: `ScalarComparer`, `EntityComparer`, `CollectionComparer`, `ProjectionComparer`, `GroupedComparer`

| # | Task | File | Tests |
|---|------|------|-------|
| 4.1 | Full pipeline integration | `ValidationMode/ValidationModeIntegrationTests.cs` | `[Trait("Category", "Fast")]`: Wire `ValidationMode` with `EnableValidationMode=true`, `ShadowSampleRate=1.0`, `FailOnValidationMismatch=false`. Execute query. Assert validation runs (no exception). |
| 4.2 | Mismatch detection | `ValidationMode/MismatchDetectionTests.cs` | `[Trait("Category", "Fast")]`: 2 [Fact]: (a) `FailOnValidationMismatch=true` with rigged legacy evaluator -> throws `MigrationMismatchException`. (b) `FailOnValidationMismatch=false` -> logged but not thrown. |
| 4.3 | Sampling determinism | `ValidationMode/SamplingDistributionTests.cs` | `[Trait("Category", "Fast")]`: Call `ShouldSample()` (via `ValidationMode.ValidateIfActiveAsync`) 10000 times with `ShadowSampleRate=0.1`. Assert exactly 1000 validations. This works because `ShouldSample()` uses `count % (long)(1.0 / rate) == 0` (line 62 of `ValidationMode.cs`), which is `count % 10 == 0`. Deterministic. |
| 4.4 | Comparer coverage | `ValidationMode/ComparerCorrectnessTests.cs` | `[Trait("Category", "Fast")]`: 10 [Fact]: 5 comparers x 2 cases (equal, not-equal). Uses `ResultComparerFactory.GetComparer<T>(QueryKind)` with all 5 `QueryKind` values (List, Single, Scalar, Projected, Grouped). |

**Exit criteria:**
- `MigrationValidationStrategy<RichTestDbContext>` tested end-to-end
- No sampling randomness in mismatch tests
- 10 comparer facts covering all `QueryKind` variants

**Governance Skill applied:** `persistence/expression-translation-safety` -- validation re-executes from spec, not plan (per V14.4.3 design).

---

### Phase 5: Aggregations & Grouping (Pillar 5)

**Objective:** Prove correctness of all aggregation operations and the obsolete analytics path.

**Governance checks:**
- [ ] All 6 aggregation types tested: Count, Sum, Avg, Max, Min, Any
- [ ] `IAnalyticsSpecification` tests marked `[Trait("Category", "LegacyV14")]` for removal tracking
- [ ] GroupBy tests gated behind `[Trait("Category", "RequiresPostgres")]` if InMemory fails
- [ ] Empty-set edge cases documented (Count=0, Sum=0, Avg behavior)

| # | Task | File | Tests |
|---|------|------|-------|
| 5.1 | Typed aggregations | `Aggregations/TypedAggregationTests.cs` | `[Trait("Category", "Fast")]`: 6 [Fact]: `CountSpecification`, `SumSpecification<int,RichTestAggregate,int>`, `AvgSpecification`, `MaxSpecification`, `MinSpecification`, `AnySpecification` via `ExecuteScalarAsync`. Seed 5 `RichTestAggregate` with known prices/quantities. Assert exact results. |
| 5.2 | Legacy analytics | `Aggregations/LegacyAnalyticsTests.cs` | `[Trait("Category", "Fast")]` + `[Trait("Category", "LegacyV14")]`: Test `ExecuteScalarAsync` with `TestAnalyticsSpec` (Count). Also test Sum/Avg/Max/Min by constructing `TestAnalyticsSpec` with different `AggregationType` + typed `LambdaExpression` selectors. References `ExecuteScalarAsync` lines 199-224. |
| 5.3 | GroupBy correctness | `Aggregations/GroupByCorrectnessTests.cs` | `[Trait("Category", "Fast")]`: Test `ExecuteAnalyticsAsync` with `TestAnalyticsSpec.GroupBy(x => x.Category)`. Seed 3 categories, 2 items each. Assert 3 groups returned with correct counts. If InMemory fails, add `[Trait("Category", "RequiresPostgres")]`. |
| 5.4 | Edge cases | `Aggregations/AggregationEdgeCaseTests.cs` | `[Trait("Category", "Fast")]`: 4 [Fact]: (a) Empty set Count=0. (b) Empty set Sum=0. (c) Empty set Avg->verify behavior (InMemory may return 0 or throw). (d) Single element Max == Min == element value. |

**Exit criteria:**
- All 6 aggregation types verified
- `IAnalyticsSpecification` obsolete path tested before V15 removal
- GroupBy correctness verified (InMemory or Postgres)

**Governance Skill applied:** `evolution/api-currency-verifier` -- legacy analytics path tracked for V15 removal.

---

### Phase 6: Spec Fuzzing (Pillar 6)

**Objective:** Generate hundreds of deterministic specifications and prove no crashes.

**Governance checks:**
- [ ] All randomness via `SpecFuzzer(seed)`, NOT `Random.Shared` or `new Random()`
- [ ] Seeds logged in test output for replay
- [ ] Re-run with same seed produces identical results
- [ ] No test depends on specific random sequence -- asserts on absence of crashes, not specific values

| # | Task | File | Tests |
|---|------|------|-------|
| 6.1 | Mass execution | `Fuzzing/SpecFuzzerTests.cs` | `[Trait("Category", "Heavy")]`: Generate 500 specs from seed 42. Execute each through evaluator. Assert 0 unhandled exceptions. Log: `"Replay: DSR_TEST_SEED=42 dotnet test --filter SpecFuzzerTests"`. |
| 6.2 | Invalid queries | `Fuzzing/InvalidQueryGenerationTests.cs` | `[Trait("Category", "Fast")]`: 3 [Fact]: (a) `GenerateEmpty()` on populated DB -> returns empty list, no crash. (b) `GenerateExtreme()` (Skip=int.MaxValue/2) -> returns empty, no crash. (c) `GenerateInvalid()` (Single cardinality on 3 results with `EnforceSpecCardinality=true`) -> throws `InvalidOperationException`. |
| 6.3 | Expression boundaries | `Fuzzing/ExpressionBoundaryTests.cs` | `[Trait("Category", "Fast")]`: 3 [Fact]: (a) Spec with 10 Include chains -> runs without crash. (b) And/Or composed criteria via `ParameterRebinder` (5 levels deep) -> evaluates correctly. (c) OrderBy + Paging without criteria -> fallback ordering kicks in (line 80-96 of `SpecificationEvaluator.cs`, logs warning). |

**Exit criteria:**
- 500 fuzzed specs executed without crash
- Seed replay verified: same seed -> same results
- All expression boundaries tested within InMemory capabilities

**Governance Skill applied:** `persistence/expression-translation-safety` -- no `Expression.Invoke` in compositions (uses `ParameterRebinder`), no untranslatable expressions.

---

### Phase 7: Performance Benchmarks (Pillar 7)

**Objective:** Establish BenchmarkDotNet baselines.

**Governance checks:**
- [ ] `[Trait("Category", "Benchmark")]` on all benchmark classes
- [ ] Skipped in Debug mode via conditional compilation
- [ ] `ShortRunJob` for CI (< 60s total)
- [ ] JSON export for trend tracking

| # | Task | File | Tests |
|---|------|------|-------|
| 7.1 | Evaluator benchmarks | `Benchmarks/EvaluatorBenchmarks.cs` | `[ShortRunJob]` + `[MemoryDiagnoser]`: 5 benchmarks -- `ExecuteListAsync` (no criteria, with criteria, with paging), `ExecuteSingleAsync`, `ExecuteScalarAsync` (Count). Seed 1000 aggregates in `[GlobalSetup]`. |
| 7.2 | Cache benchmarks | `Benchmarks/CacheBenchmarks.cs` | `[ShortRunJob]` + `[MemoryDiagnoser]`: 3 benchmarks -- `GetOrAdd` cold miss, `GetOrAdd` warm hit, concurrent `GetOrAdd` (100 threads, 10 keys). |
| 7.3 | CI harness | `Benchmarks/BenchmarkHarness.cs` | 2 [Fact] with `#if RELEASE` guard: Runs `BenchmarkRunner.Run<EvaluatorBenchmarks>()` and `BenchmarkRunner.Run<CacheBenchmarks>()` with `ShortRun` config + `JsonExporter.Full`. Asserts no critical validation errors. |

**Exit criteria:**
- Benchmarks run in < 60s in Release mode
- JSON exported to `BenchmarkDotNet.Artifacts/`
- Skipped gracefully in Debug mode

**Governance Skill applied:** `performance/compiled-query-stability` -- baselines tracked as artifacts, not hardcoded thresholds.

---

### Phase 8: Resilience & Chaos (Pillar 8)

**Objective:** Prove circuit breaker state machine, failure injection, and graceful degradation.

**Governance checks:**
- [ ] 100% state transition coverage on `QueryCircuitBreaker`
- [ ] `InvalidOperationException`/`ArgumentException` do NOT trip the breaker (line 110-111)
- [ ] `Apply()` bypasses circuit (line 40-41 of `CircuitBreakerSpecificationEvaluator.cs`)
- [ ] All circuit breaker tests in `[Collection("CircuitBreaker")]`
- [ ] `FeatureFlagToggleTests` uses separate `ServiceProvider` per flag combination

| # | Task | File | Tests |
|---|------|------|-------|
| 8.1 | State machine | `Chaos/CircuitBreakerBehaviorTests.cs` | `[Trait("Category", "Chaos")]` `[Collection("CircuitBreaker")]`: 6 [Fact]: (a) 4 failures -> Closed (below threshold). (b) 5 DbUpdateExceptions within window -> Open. (c) 5 failures outside window -> Closed (window reset at line 116-119). (d) Open + wait `openDuration` -> HalfOpen (line 152-155). (e) HalfOpen + success -> Closed (line 93-101). (f) HalfOpen + failure -> Open (line 137-148). Use `failureThreshold=5`, `openDuration=TimeSpan.FromMilliseconds(100)`, `windowDuration=TimeSpan.FromMilliseconds(200)`. |
| 8.2 | Exception type filtering | In `CircuitBreakerBehaviorTests.cs` | 2 [Fact]: (a) `RecordFailure(new InvalidOperationException())` 10 times -> State remains Closed. (b) `RecordFailure(new ArgumentException())` 10 times -> State remains Closed. References line 110-111. |
| 8.3 | Failure injection | `Chaos/FailureInjectionTests.cs` | `[Trait("Category", "Chaos")]` `[Collection("CircuitBreaker")]`: Wrap `SpecificationEvaluator` in `ChaosSpecificationEvaluator(failEveryN: 1)` then in `CircuitBreakerSpecificationEvaluator`. Execute 10 queries. Assert circuit opens after 5 failures. Assert `CircuitOpenException` on attempt 6+. |
| 8.4 | Graceful degradation | `Chaos/GracefulDegradationTests.cs` | `[Trait("Category", "Chaos")]` `[Collection("CircuitBreaker")]`: 6 [Fact]: Circuit open, then call each of 5 terminal operations -> all throw `CircuitOpenException`. Call `Apply()` -> succeeds (returns `IQueryable`, no exception). |
| 8.5 | Feature flag toggle | `Chaos/FeatureFlagToggleTests.cs` | `[Trait("Category", "Fast")]`: 8 [Theory] with `[InlineData]` for each flag: Build `ServiceCollection`, call `AddCompiledQueriesPersistence(config)` with one flag toggled, resolve `ISpecificationEvaluator` / `ICompiledSpecificationExecutor`, assert correct implementation type. |
| 8.6 | Telemetry under chaos | In `FailureInjectionTests.cs` | 1 [Fact]: Use `TelemetryCollector("Dsr.Architecture.Persistence.EF")`. Trip circuit. Call `IsAllowed()`. Assert `persistence.circuit_breaker.rejected_count >= 1`. |

**Exit criteria:**
- All 8 state transitions tested (see matrix in Section 5.2)
- Exception filtering verified for both `InvalidOperationException` and `ArgumentException`
- `Apply()` confirmed to bypass circuit
- Telemetry assertion on `rejected_count`

**Governance Skills applied:** `governance/concurrency-safety` (sequential circuit breaker tests), `observability/observability-standards` (telemetry assertions), `distributed-systems/failure-mode-validator` (full state machine coverage).

---

### Phase 9: Governance Fitness Functions

**Objective:** Add fitness functions that enforce test platform governance rules permanently.

| # | Task | File | Tests |
|---|------|------|-------|
| 9.1 | Category trait enforcement | `FitnessFunctions/TestGovernanceFitnessTests.cs` | FF-080: Scan all `[Fact]` and `[Theory]` methods in `Correctness/`, `Concurrency/`, `CacheStress/`, `ValidationMode/`, `Aggregations/`, `Fuzzing/`, `Benchmarks/`, `Chaos/`. Assert every method has a `[Trait("Category", ...)]`. |
| 9.2 | Internal-only types | Same file | FF-081: Scan `Infrastructure/` directory. Assert zero `public class` or `public interface` declarations. |
| 9.3 | No direct evaluator construction | Same file | FF-082: Scan pillar test directories (`Correctness/` through `Chaos/`). Assert no `new SpecificationEvaluator(` -- all evaluator access must go through `EngineTestHarness`. |

**Exit criteria:**
- 3 new fitness functions
- All `[Trait("Category", "FitnessFunction")]`
- Integrated into existing fitness-functions CI job

---

### Phase 10: CI/CD Integration

**Objective:** Add pipeline jobs for new test categories.

| # | Task | File | Action |
|---|------|------|--------|
| 10.1 | Add `fast-tests` job | `.github/workflows/architecture-gates.yml` | New job: `needs: fitness-functions`, filter `Category=Fast`, env `DSR_TEST_SEED=20260414`, `--fail-on-no-tests` |
| 10.2 | Add `heavy-tests` job | Same | New job: `needs: fast-tests`, `if: github.ref == 'refs/heads/main' \|\| github.event_name == 'schedule'`, filter `Category=Heavy\|Category=Chaos` |
| 10.3 | Add `benchmarks` job | Same | New job: `needs: fast-tests`, `if: github.ref == 'refs/heads/main'`, `-c Release`, filter `Category=Benchmark`, upload `BenchmarkDotNet.Artifacts/` |

**Exit criteria:**
- `architecture-gates.yml` has 3 new jobs
- PR gate: fitness-functions -> fast-tests -> unit-tests (existing)
- Main gate: + heavy-tests + benchmarks (parallel after fast-tests)

---

## 5. Core Abstractions

### 5.1 EngineTestHarness

```csharp
// Infrastructure/EngineTestHarness.cs
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

// Governance: internal sealed — no public surface
internal sealed class EngineTestHarness : IAsyncDisposable
{
    private readonly DbContextOptions<RichTestDbContext> _options;

    public ISpecificationEvaluator NewEvaluator { get; }
    public ISpecificationEvaluator LegacyEvaluator { get; }
    public CompiledQueryCache NewCache { get; }
    public CompiledQueryCache LegacyCache { get; }
    public PersistenceFeatureFlags Flags { get; }

    public EngineTestHarness(
        PersistenceFeatureFlags? flagOverrides = null,
        int? seed = null)
    {
        // Unique InMemory DB per harness — no shared state between tests
        var dbName = $"harness_{seed ?? Environment.TickCount}_{Guid.NewGuid():N}";
        _options = new DbContextOptionsBuilder<RichTestDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;

        Flags = flagOverrides ?? new PersistenceFeatureFlags();

        // Governance: FakeComplexityAnalyzer forces dynamic path — no EF Core undefined behavior
        var analyzer = new FakeComplexityAnalyzer();

        // NEW pipeline — separate cache instance
        NewCache = new CompiledQueryCache();
        var newAnalysisCache = new SpecificationAnalysisCache();
        NewEvaluator = new SpecificationEvaluator(
            NewCache, newAnalysisCache, analyzer, Flags,
            NullLogger<SpecificationEvaluator>.Instance);

        // LEGACY pipeline — separate cache instance (governance: no cross-contamination)
        LegacyCache = new CompiledQueryCache();
        var legacyAnalysisCache = new SpecificationAnalysisCache();
        LegacyEvaluator = new SpecificationEvaluator(
            LegacyCache, legacyAnalysisCache, analyzer,
            new PersistenceFeatureFlags(), // all defaults = legacy behavior
            NullLogger<SpecificationEvaluator>.Instance);
    }

    public async Task SeedAsync(Action<RichTestDbContext> configure)
    {
        await using var ctx = CreateContext();
        configure(ctx);
        await ctx.SaveChangesAsync().ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TAggregate>> ExecuteNewAsync<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        await using var ctx = CreateContext();
        return await NewEvaluator.ExecuteListAsync(ctx, spec, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TAggregate>> ExecuteLegacyAsync<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        await using var ctx = CreateContext();
        return await LegacyEvaluator.ExecuteListAsync(ctx, spec, ct).ConfigureAwait(false);
    }

    public async Task<DualEngineResult<TAggregate>> ExecuteDualAsync<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var newResult = await ExecuteNewAsync(spec, ct).ConfigureAwait(false);
        var legacyResult = await ExecuteLegacyAsync(spec, ct).ConfigureAwait(false);

        var differences = new List<string>();
        if (newResult.Count != legacyResult.Count)
            differences.Add($"Count: new={newResult.Count}, legacy={legacyResult.Count}");

        // Field-level comparison for matching indices
        for (var i = 0; i < Math.Min(newResult.Count, legacyResult.Count); i++)
        {
            if (!Equals(newResult[i], legacyResult[i]))
                differences.Add($"Index {i}: entities differ");
        }

        return new DualEngineResult<TAggregate>(newResult, legacyResult,
            differences.Count == 0, differences);
    }

    public RichTestDbContext CreateContext() => new(_options);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed record DualEngineResult<T>(
    IReadOnlyList<T> NewResult,
    IReadOnlyList<T> LegacyResult,
    bool AreEqual,
    IReadOnlyList<string> Differences);
```

### 5.2 DeterministicSeedProvider

```csharp
// Infrastructure/DeterministicSeedProvider.cs
using System.IO.Hashing;
using System.Text;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

// Governance: XxHash32 for deterministic cross-platform/cross-process hashing.
// string.GetHashCode() is randomized per-process in .NET — Tier 0 violation if used.
internal static class DeterministicSeedProvider
{
    public static int BaseSeed { get; } = int.TryParse(
        Environment.GetEnvironmentVariable("DSR_TEST_SEED"), out var s) ? s : 20260414;

    public static int GetSeed(string discriminator)
    {
        var bytes = Encoding.UTF8.GetBytes(discriminator);
        var hash = XxHash32.HashToUInt32(bytes);
        return BaseSeed ^ unchecked((int)hash);
    }

    public static Random CreateRandom(string testClassName)
        => new(GetSeed(testClassName));

    // Log format for replay instructions
    public static string ReplayCommand(string testClassName)
        => $"DSR_TEST_SEED={BaseSeed} dotnet test --filter FullyQualifiedName~{testClassName}";
}
```

### 5.3 ParallelExecutionRunner

```csharp
// Infrastructure/ParallelExecutionRunner.cs
using System.Collections.Concurrent;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

// Governance: Barrier-based synchronized start. No Task.Delay. No fire-and-forget.
// All tasks tracked to completion or timeout.
internal static class ParallelExecutionRunner
{
    public static async Task<ParallelResult> RunAsync(
        int concurrency,
        Func<int, CancellationToken, Task> work,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        var peakConcurrency = 0;
        var currentConcurrency = 0;
        var errors = new ConcurrentBag<Exception>();
        using var barrier = new Barrier(concurrency);

        var tasks = Enumerable.Range(0, concurrency).Select(i => Task.Run(async () =>
        {
            barrier.SignalAndWait(ct);
            var current = Interlocked.Increment(ref currentConcurrency);

            // CAS peak tracking (pattern from ShadowExecutionChannelTests)
            int peak;
            do { peak = Volatile.Read(ref peakConcurrency); }
            while (current > peak &&
                   Interlocked.CompareExchange(ref peakConcurrency, current, peak) != peak);

            try { await work(i, ct).ConfigureAwait(false); }
            catch (Exception ex) { errors.Add(ex); }
            finally { Interlocked.Decrement(ref currentConcurrency); }
        }, ct)).ToArray();

        var allTasks = Task.WhenAll(tasks);
        var completed = await Task.WhenAny(
            allTasks,
            Task.Delay(timeout ?? TimeSpan.FromSeconds(30), ct)).ConfigureAwait(false);

        return new ParallelResult(
            Completed: completed == allTasks,
            TimedOut: completed != allTasks,
            PeakConcurrency: peakConcurrency,
            Errors: errors.ToList(),
            TotalTasks: concurrency,
            SuccessCount: concurrency - errors.Count);
    }
}

internal sealed record ParallelResult(
    bool Completed, bool TimedOut, int PeakConcurrency,
    IReadOnlyList<Exception> Errors, int TotalTasks, int SuccessCount);
```

### 5.4 SpecFuzzer

```csharp
// Infrastructure/SpecFuzzer.cs
using Dsr.Architecture.Domain.Specifications.Enums;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

// Governance: All randomness from constructor seed. Deterministic. Thread-unsafe by design
// (one instance per test method, never shared across threads).
internal sealed class SpecFuzzer
{
    private readonly Random _rng;
    public int Seed { get; }

    public SpecFuzzer(int seed)
    {
        Seed = seed;
        _rng = new Random(seed);
    }

    public TestSpecification GenerateValid()
    {
        var name = _rng.Next(3) == 0 ? null : $"Entity_{_rng.Next(1, 100)}";
        var skip = _rng.Next(2) == 0 ? (int?)null : _rng.Next(0, 10);
        var take = skip.HasValue ? (int?)_rng.Next(1, 20) : null;
        return new TestSpecification(name: name, skip: skip, take: take);
    }

    public TestSpecification GenerateEmpty()
        => new(name: $"__NONEXISTENT_{_rng.Next()}__");

    public TestSpecification GenerateExtreme()
        => new(skip: _rng.Next(0, int.MaxValue / 2), take: _rng.Next(1, 10000));

    public TestSpecification GenerateInvalid()
        => new(cardinality: SpecificationResultCardinality.Single);

    public IReadOnlyList<TestSpecification> GenerateBatch(int count)
        => Enumerable.Range(0, count).Select(_ => GenerateValid()).ToList();
}
```

### 5.5 TelemetryCollector

```csharp
// Infrastructure/TelemetryCollector.cs
using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

// Governance: In-process only. No external OTel SDK dependency.
// Uses System.Diagnostics.Metrics.MeterListener (same API as production code).
internal sealed class TelemetryCollector : IDisposable
{
    private readonly MeterListener _listener;
    private readonly ConcurrentDictionary<string, long> _counters = new();
    private readonly ConcurrentDictionary<string, double> _gauges = new();

    public TelemetryCollector(params string[] meterNames)
    {
        var names = new HashSet<string>(meterNames);
        _listener = new MeterListener();

        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (names.Contains(instrument.Meter.Name))
                listener.EnableMeasurementEvents(instrument);
        };

        _listener.SetMeasurementEventCallback<long>(
            (instrument, measurement, _, _) =>
                _counters.AddOrUpdate(instrument.Name, measurement, (_, v) => v + measurement));

        _listener.SetMeasurementEventCallback<int>(
            (instrument, measurement, _, _) =>
                _counters.AddOrUpdate(instrument.Name, measurement, (_, v) => v + measurement));

        _listener.SetMeasurementEventCallback<double>(
            (instrument, measurement, _, _) =>
                _gauges[instrument.Name] = measurement);

        _listener.Start();
    }

    public long GetCounter(string name) => _counters.GetValueOrDefault(name, 0);
    public double GetGauge(string name) => _gauges.GetValueOrDefault(name, 0.0);

    public void AssertCounterAtLeast(string name, long minimum)
    {
        var actual = GetCounter(name);
        if (actual < minimum)
            throw new Xunit.Sdk.XunitException(
                $"Counter '{name}' = {actual}, expected >= {minimum}");
    }

    public void Dispose() => _listener.Dispose();
}
```

### 5.6 FaultInjector + ChaosSpecificationEvaluator

```csharp
// Infrastructure/FaultInjector.cs
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

// Governance: Deterministic. Throws on every Nth call via Interlocked.Increment.
// No randomness. Thread-safe.
internal sealed class FaultInjector
{
    private int _callCount;
    private readonly int _failEveryN;
    private readonly Func<Exception> _exceptionFactory;
    private volatile bool _enabled = true;

    public FaultInjector(
        int failEveryN = 1,
        Func<Exception>? exceptionFactory = null)
    {
        _failEveryN = failEveryN;
        _exceptionFactory = exceptionFactory
            ?? (() => new Microsoft.EntityFrameworkCore.DbUpdateException(
                "Chaos fault injected", new Exception("inner")));
    }

    public void Enable() => _enabled = true;
    public void Disable() => _enabled = false;
    public int TotalCalls => Volatile.Read(ref _callCount);

    public void MaybeThrow()
    {
        if (!_enabled) return;
        var count = Interlocked.Increment(ref _callCount);
        if (count % _failEveryN == 0)
            throw _exceptionFactory();
    }
}
```

```csharp
// Infrastructure/ChaosSpecificationEvaluator.cs
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

// Governance: Decorates ISpecificationEvaluator. Apply() bypasses injector
// (mirrors CircuitBreakerSpecificationEvaluator.Apply() at line 40-41).
internal sealed class ChaosSpecificationEvaluator : ISpecificationEvaluator
{
    private readonly ISpecificationEvaluator _inner;
    private readonly FaultInjector _injector;

    public ChaosSpecificationEvaluator(ISpecificationEvaluator inner, FaultInjector injector)
    {
        _inner = inner;
        _injector = injector;
    }

    // Pure expression — no fault injection (governance: mirrors production behavior)
    public IQueryable<TAggregate> Apply<TId, TAggregate>(IQueryable<TAggregate> source,
        ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => _inner.Apply(source, spec);

    public Task<IReadOnlyList<TAggregate>> ExecuteListAsync<TId, TAggregate>(
        DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    { _injector.MaybeThrow(); return _inner.ExecuteListAsync(context, spec, ct); }

    public Task<TProjected?> ExecuteProjectedAsync<TId, TAggregate, TProjected>(
        DbContext context, ISpecification<TId, TAggregate> spec,
        Expression<Func<TAggregate, TProjected>> projection, CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    { _injector.MaybeThrow(); return _inner.ExecuteProjectedAsync(context, spec, projection, ct); }

    public Task<TAggregate?> ExecuteSingleAsync<TId, TAggregate>(
        DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    { _injector.MaybeThrow(); return _inner.ExecuteSingleAsync(context, spec, ct); }

    public Task<T> ExecuteScalarAsync<T, TId, TAggregate>(
        DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct = default)
        where T : struct
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    { _injector.MaybeThrow(); return _inner.ExecuteScalarAsync<T, TId, TAggregate>(context, spec, ct); }

    public Task<IReadOnlyList<dynamic>> ExecuteAnalyticsAsync<TId, TAggregate>(
        DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    { _injector.MaybeThrow(); return _inner.ExecuteAnalyticsAsync(context, spec, ct); }
}
```

---

## 6. Concurrency & Chaos Design

### 6.1 Deterministic Parallel Execution

All concurrency tests use `ParallelExecutionRunner.RunAsync()` which provides:
- **Barrier-synced start** -- all N tasks start at the same instant
- **CAS peak tracking** -- accurate peak concurrency without locking
- **Timeout detection** -- `Task.WhenAny(all, delay)` prevents infinite hangs
- **Error collection** -- `ConcurrentBag<Exception>` without contention

**Governance:** No `Task.Delay`, `Thread.Sleep`, or timing-dependent assertions anywhere.

### 6.2 Failure Injection Design

`FaultInjector` is deterministic: throws on every Nth call. No randomness.

**Exception type matters per `QueryCircuitBreaker.RecordFailure` (line 109-111):**

| Exception Type | Counts as Failure? | Why |
|---|---|---|
| `DbUpdateException` | YES | Transient infrastructure fault |
| `TaskCanceledException` | YES | Transient infrastructure fault |
| `InvalidOperationException` | NO | Specification bug (line 110) |
| `ArgumentException` | NO | Specification bug (line 110) |
| `CircuitOpenException` | NO | Caught by `when` clause (line 101) |

### 6.3 Circuit Breaker State Machine Coverage

| # | Transition | Trigger | Test |
|---|---|---|---|
| 1 | Closed -> Closed | 4 failures (below threshold) | 8.1a |
| 2 | Closed -> Open | 5 DbUpdateExceptions within window | 8.1b |
| 3 | Closed -> Closed | 5 failures outside window (reset) | 8.1c |
| 4 | Open -> HalfOpen | openDuration elapsed | 8.1d |
| 5 | HalfOpen -> Closed | Probe succeeds | 8.1e |
| 6 | HalfOpen -> Open | Probe fails | 8.1f |
| 7 | Any -> Same | InvalidOperationException | 8.2a |
| 8 | Any -> Same | ArgumentException | 8.2b |

**100% transition coverage.**

---

## 7. Observability Design

### 7.1 Metrics Assertion Matrix

| Pillar | Meter | Instrument | Assertion |
|---|---|---|---|
| Chaos | `Dsr.Architecture.Persistence.EF` | `persistence.circuit_breaker.rejected_count` | >= 1 after circuit opens |
| Chaos | `Dsr.Architecture.Persistence.EF` | `persistence.circuit_breaker.state` | 0/1/2 matches `breaker.State` |
| Concurrency | `Dsr.Architecture.Persistence.Shadow` | `shadow_tasks_enqueued` | == total TryEnqueue calls |
| Concurrency | `Dsr.Architecture.Persistence.Shadow` | `shadow_tasks_dropped` | > 0 when capacity exceeded |
| Concurrency | `Dsr.Architecture.Persistence.Shadow` | `shadow_tasks_executed` | > 0 |
| Cache Stress | `CompiledQueryCache.GetStats()` | `TotalHits + TotalMisses` | == totalOps (0.1% tolerance) |

### 7.2 Instrumentation Points

Tests assert on **production telemetry** -- the same metrics that alert in production. No test-only metrics.

**Governance:** `observability/observability-standards` -- tests validate that production instrumentation is correct and complete, not that test infrastructure emits metrics.

---

## 8. Performance Benchmarking

### 8.1 Configuration

- `[ShortRunJob(RuntimeMoniker.Net100)]` -- 3 iterations, fast CI feedback
- `[MemoryDiagnoser]` -- tracks allocations (Gen0/Gen1/Gen2)
- `JsonExporter.Full` -- machine-readable results for trend analysis
- `Trait("Category", "Benchmark")` -- isolated from unit tests

### 8.2 Baselines

| Benchmark | Expected Range | Alert Threshold |
|---|---|---|
| `ExecuteList_NoCriteria` (1000 entities) | < 1ms | > 5ms |
| `ExecuteList_WithCriteria` (1 match) | < 0.5ms | > 2ms |
| `GetOrAdd_WarmHit` | < 100ns | > 500ns |
| `GetOrAdd_ColdMiss` | < 10us | > 50us |

Thresholds are advisory (Tier 2), not blocking. Regressions detected by trend, not absolute value.

---

## 9. CI/CD Strategy

### 9.1 Pipeline Architecture

```
PR Trigger:
  fitness-functions (existing, ~5s)
    → fast-tests (NEW, ~30s)
      → unit-tests (existing, ~30s, coverage gate ≥85%)

Main/Nightly Trigger:
  fitness-functions
    → fast-tests
      → unit-tests
      → heavy-tests (NEW, ~120s)     ┐
      → benchmarks (NEW, ~120s)       ├── parallel
      → (heavy includes Chaos)        ┘
```

### 9.2 Test Category Assignment

| Category | Tests | Trigger | Time |
|---|---|---|---|
| `FitnessFunction` | FF-001 through FF-082 | Every PR | ~5s |
| `Fast` | Correctness, Validation, Aggregations, CacheKey, Expressions, FeatureFlags | Every PR | ~30s |
| `Heavy` | Concurrency, CacheStats, SpecFuzzer | Main + Nightly | ~120s |
| `Chaos` | CircuitBreaker, FailureInjection, GracefulDegradation | Main + Nightly | ~60s |
| `StressExtended` | ShadowChannel 5000 tasks | Nightly only | ~300s |
| `Benchmark` | BenchmarkDotNet (Release only) | Main only | ~120s |
| `LegacyV14` | IAnalyticsSpecification tests | Until V15 removal | ~5s |
| `RequiresPostgres` | GroupBy integration | Nightly + Testcontainers | ~30s |

### 9.3 Flaky Test Prevention

| Mechanism | How |
|---|---|
| Deterministic seeds | `DSR_TEST_SEED=20260414` in CI env |
| No timing assertions | Only state/counter assertions |
| Sequential circuit breaker | `[Collection("CircuitBreaker")]` |
| Generous timeouts | 30s default, 10s for circuit breaker (100x expected) |
| Replay instructions | Seed logged in test output on every run |
| Category enforcement | FF-080 fitness function |

---

## 10. AI-Safety Testing

### 10.1 Spec Fuzzing

`SpecFuzzer(seed)` generates specs from a deterministic stream:
- `GenerateValid()` -- random but valid specs (criteria, paging, ordering)
- `GenerateEmpty()` -- guaranteed no-match criteria
- `GenerateExtreme()` -- Skip/Take at near-int.MaxValue
- `GenerateInvalid()` -- Single cardinality on multi-result dataset

### 10.2 Boundary Conditions

| Boundary | Expected Behavior | Source |
|---|---|---|
| Skip=0 | Returns from start | Spec semantics |
| Skip=int.MaxValue/2 | Returns empty | InMemory handles large skip |
| Take=0 | Returns empty | EF Core semantics |
| Single on 3 results, enforce=true | `InvalidOperationException` | `GetSingleAsync` line 326-328 |
| First on 0 results, enforce=true | `InvalidOperationException` | `GetFirstAsync` line 313 (`FirstAsync`) |
| OrderBy + Paging | No fallback warning | Clean spec |
| Paging without OrderBy | Warning + fallback Id ordering | Lines 80-96 |

### 10.3 Deterministic Failure Validation

Every failure is reproducible:
```
[DSR] Seed: 20260414 | Specs: 500 | Failures: 0
[DSR] Replay: DSR_TEST_SEED=20260414 dotnet test --filter SpecFuzzerTests
```

On failure at spec index N:
```
[DSR] FAILURE at index 247 (seed: 20260414)
[DSR] Spec: { Name="Entity_42", Skip=5, Take=10, Cardinality=List }
```

---

## 11. Risk Analysis

### 11.1 EF Core Expert Risks

| Risk | Severity | Mitigation | Governance |
|---|---|---|---|
| InMemory doesn't support compiled queries | High | `FakeComplexityAnalyzer` forces dynamic path | Tier 0: No EF undefined behavior |
| InMemory GroupBy incomplete | High | `[Trait("Category", "RequiresPostgres")]` gate | Tier 0: No silent failures |
| `ExpressionFingerprintVisitor` hash collisions | Medium | CacheKeyCollisionTests with near-collision specs | `persistence/expression-translation-safety` |
| `ExecuteAnalyticsAsync` returns `dynamic` | Medium | JSON structural comparison | Tier 2: non-critical |
| `ParameterRebinder` deep nesting | Low | ExpressionBoundaryTests at 5 levels | `persistence/expression-translation-safety` |

### 11.2 SRE & Concurrency Risks

| Risk | Severity | Mitigation | Governance |
|---|---|---|---|
| `QueryCircuitBreaker._currentState` is static | Critical | `[Collection("CircuitBreaker")]` sequential | Tier 0: No non-deterministic tests |
| `ConcurrentDictionary.GetOrAdd` race | Expected | Factory count per key <= 5, not == 1 | Documented .NET behavior |
| `Barrier.SignalAndWait` + test timeout | High | Barrier timeout = test timeout + 5s | `governance/concurrency-safety` |
| ThreadPool exhaustion on 2-core CI | Medium | Assert completion, not peak concurrency == N | Tier 1: composable |
| CRIT-01 regression (semaphore leak) | Critical | Existing tests guard + new stress extends | `governance/test-contract-enforcer` |

### 11.3 Observability Risks

| Risk | Severity | Mitigation | Governance |
|---|---|---|---|
| Static Meter shared across test instances | Medium | `[Collection]` + delta assertions | Tier 0: No hidden side effects |
| `MetricTagNormalizer` 200-spec overflow | Low | Fuzzer generates 250+ unique types | `observability/observability-standards` |
| Meter name change breaks collector | Low | Fitness function FF-083: assert meter name | `api-contract/public-surface-diff` |

### 11.4 DevEx & CI/CD Risks

| Risk | Severity | Mitigation | Governance |
|---|---|---|---|
| `string.GetHashCode` randomization | Critical | `XxHash32` in `DeterministicSeedProvider` | Tier 0: No non-deterministic tests |
| Missing Category trait | Medium | FF-080 fitness function | `ai-usability/cognitive-load-budget` |
| BenchmarkDotNet in Debug | Low | `#if RELEASE` guard | Tier 2: Internal structure |
| Heavy tests add 5min to main | Medium | Parallel with benchmarks | Tier 1: composable |

---

## 12. Implementation Order for Claude Code

### Execution Sequence

```
PHASE 0 — Infrastructure (all phases depend on this)
  0.1  Edit csproj (FluentAssertions, BenchmarkDotNet)
  0.2  Infrastructure/RichTestAggregate.cs
  0.3  Infrastructure/RichTestDbContext.cs
  0.4  Infrastructure/TestDbContextFactory.cs
  0.5  Infrastructure/DeterministicSeedProvider.cs
  0.6  Infrastructure/EngineTestHarness.cs
  0.7  Infrastructure/SpecScenarioBuilder.cs
  0.8  Infrastructure/ParallelExecutionRunner.cs
  0.9  Infrastructure/ValidationComparator.cs
  0.10 Infrastructure/CacheInspectionTools.cs
  0.11 Infrastructure/SpecFuzzer.cs
  0.12 Infrastructure/TelemetryCollector.cs
  0.13 Infrastructure/FaultInjector.cs
  0.14 Infrastructure/ChaosSpecificationEvaluator.cs
  ── GATE: dotnet build ✓, existing tests ✓, grep "public class" Infrastructure/ = 0

PHASE 1 — Correctness (validates harness end-to-end)
  1.1  Correctness/DualEngineCorrectnessTests.cs
  1.2  Correctness/CardinalityCorrectnessTests.cs
  1.3  Correctness/ProjectionCorrectnessTests.cs
  ── GATE: dotnet test --filter "Category=Fast" ✓

PHASE 2 — Concurrency (validates thread safety before stress-testing)
  2.1  Concurrency/CacheThreadSafetyTests.cs
  2.2  Concurrency/EvaluatorConcurrencyTests.cs
  2.3  Concurrency/CircuitBreakerConcurrencyTests.cs
  2.4  Concurrency/ShadowChannelStressTests.cs
  ── GATE: dotnet test --filter "Category=Heavy" ✓

PHASE 3 — Cache Stress
  3.1  CacheStress/CacheEvictionCorrectnessTests.cs
  3.2  CacheStress/CacheKeyCollisionTests.cs
  3.3  CacheStress/CacheStatsAccuracyTests.cs
  ── GATE: all cache tests ✓

PHASE 4 — Validation Mode
  4.1  ValidationMode/ValidationModeIntegrationTests.cs
  4.2  ValidationMode/MismatchDetectionTests.cs
  4.3  ValidationMode/SamplingDistributionTests.cs
  4.4  ValidationMode/ComparerCorrectnessTests.cs
  ── GATE: dotnet test --filter "Category=Fast" ✓ (includes P1 + P4)

PHASE 5 — Aggregations
  5.1  Aggregations/TypedAggregationTests.cs
  5.2  Aggregations/LegacyAnalyticsTests.cs
  5.3  Aggregations/GroupByCorrectnessTests.cs
  5.4  Aggregations/AggregationEdgeCaseTests.cs
  ── GATE: all aggregation tests ✓

PHASE 6 — Fuzzing
  6.1  Fuzzing/SpecFuzzerTests.cs
  6.2  Fuzzing/InvalidQueryGenerationTests.cs
  6.3  Fuzzing/ExpressionBoundaryTests.cs
  ── GATE: dotnet test --filter "Category=Heavy" ✓ (includes P2 + P6)

PHASE 7 — Benchmarks
  7.1  Benchmarks/EvaluatorBenchmarks.cs
  7.2  Benchmarks/CacheBenchmarks.cs
  7.3  Benchmarks/BenchmarkHarness.cs
  ── GATE: dotnet test -c Release --filter "Category=Benchmark" ✓

PHASE 8 — Chaos
  8.1  Chaos/CircuitBreakerBehaviorTests.cs
  8.2  Chaos/FailureInjectionTests.cs
  8.3  Chaos/GracefulDegradationTests.cs
  8.4  Chaos/FeatureFlagToggleTests.cs
  ── GATE: dotnet test --filter "Category=Chaos|Category=Fast" ✓

PHASE 9 — Governance Fitness Functions
  9.1  FitnessFunctions/TestGovernanceFitnessTests.cs (FF-080, FF-081, FF-082)
  ── GATE: dotnet test --filter "Category=FitnessFunction" ✓

PHASE 10 — CI/CD Integration
  10.1 Edit .github/workflows/architecture-gates.yml
  ── GATE: Push to branch, pipeline runs all categories
```

### Build-First Strategy

**Start with:** `0.2 → 0.3 → 0.5 → 0.6 → 1.1`

This validates the core harness end-to-end before building remaining infrastructure. If `DualEngineCorrectnessTests` passes, the harness works. Then complete remaining `0.*` files and proceed phase by phase.

### Iterative Expectations

1. **Phase 0.6 (EngineTestHarness)** may need adjustment after Phase 1 reveals missing helpers. Expect 1-2 refinement passes.
2. **Phase 5.3 (GroupBy)** is highest-risk. InMemory may fail. Fallback: `[Trait("Category", "RequiresPostgres")]` + skip.
3. **Phase 0.12 (TelemetryCollector)** must be validated against actual meter names. Add canary test.
4. **Phase 7 (Benchmarks)** requires Release mode. CI must support `-c Release`.
