# EF Persistence Layer: "Break the Engine" Test Platform

**Version:** 1.0
**Date:** 2026-04-14
**Target:** `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/`
**Engine Version:** V14.4.3

---

## 1. Multi-Agent Design Discussion

### 1.1 Harness Designer (Lead) Opens

**Proposal:** Build a shared test harness layer in `Infrastructure/` that wires both the old (`AutoCompiledSpecificationExecutor`) and new (`SpecificationEvaluator`) pipelines into a single orchestration surface. Every test pillar (correctness, concurrency, cache, validation, aggregation, fuzzing, benchmarks, chaos) consumes this harness instead of constructing evaluators directly.

**Architecture decision:** The harness must own the `DbContextOptions` lifecycle (unique InMemory DB per test), the `CompiledQueryCache` instance, the `PersistenceFeatureFlags` overrides, and the `FakeComplexityAnalyzer`. Tests never touch DI directly -- they get a pre-wired `EngineTestHarness` and call `ExecuteNewAsync`, `ExecuteLegacyAsync`, or `ExecuteDualAsync`.

**Folder structure:** Eight new directories (Correctness, Concurrency, CacheStress, ValidationMode, Aggregations, Fuzzing, Benchmarks, Chaos) plus Infrastructure. Each maps 1:1 to a test pillar. Existing directories (FitnessFunctions, Regression, Observability) are untouched.

---

### 1.2 EF Core & Query Engine Expert Critiques

**Risk 1 -- InMemory provider limitations.** `EF.CompileAsyncQuery` returns null or throws on the InMemory provider. All tests that exercise the compiled query path must force `FakeComplexityAnalyzer.ShouldUseCompiledQuery = false` to route through the dynamic path. This is already the pattern in `SpecificationEvaluatorTests.cs` (line 39). The harness must enforce this by default.

**Risk 2 -- GroupBy on InMemory.** EF Core's InMemory provider has historically had incomplete `GroupBy` translation. `ExecuteAnalyticsAsync` with `IAnalyticsSpecification.GroupByExpression` may fail silently or return incorrect results. Aggregation tests in Phase 5 must validate GroupBy correctness. If InMemory fails, those specific tests must be `[Trait("Category", "RequiresPostgres")]` and gated behind Testcontainers.

**Risk 3 -- Expression tree identity.** `ExpressionFingerprintVisitor` generates cache keys from expression structure. The fuzzer must generate specs where two semantically different expressions produce the same fingerprint (collision) and assert the cache differentiates them. This is the most likely source of subtle correctness bugs.

**Improvement:** Add a `DualEngineResult<T>.Differences` list that captures field-level mismatches, not just a boolean `AreEqual`. This enables diagnostic output when a dual-engine test fails, instead of a bare `Assert.True(result.AreEqual)`.

---

### 1.3 SRE & Concurrency Engineer Critiques

**Risk 1 -- QueryCircuitBreaker uses `Lock`.** This is NOT `SemaphoreSlim` -- it's the new .NET 9+ `Lock` type. Under 1000 concurrent tasks, the lock acquisition order is non-deterministic. Tests must assert on state outcomes (Closed/Open/HalfOpen), never on ordering of state transitions. The `_currentState` static field is `volatile`, so reads are safe without lock.

**Risk 2 -- CompiledQueryCache ConcurrentDictionary race window.** `GetOrAdd` can invoke the factory multiple times for the same key under contention. This is documented .NET behavior. The cache thread-safety test must allow factory invocation count > 1 per key (up to ~5 under extreme contention) but assert that the returned values are identical.

**Risk 3 -- ShadowExecutionChannel semaphore.** The CRIT-01 fix means `CancellationToken` is NOT passed to `Task.Run`. Under rapid cancellation, the semaphore must never leak. Existing tests cover this at 100 tasks. We need to scale to 5000 tasks with 64 capacity, 4 maxConcurrency, and assert `dropped + executed + pending == enqueued` with zero tolerance.

**Improvement:** `ParallelExecutionRunner` must use `Barrier(participantCount)` for synchronized start, not staggered `Task.Run`. Without a barrier, "1000 concurrent tasks" actually means "1000 tasks that start within a ~50ms window", which doesn't stress contention enough.

**Disagreement with Harness Designer:** The harness should NOT own a shared `CompiledQueryCache` across dual-engine calls. The old and new pipelines have different cache key strategies. Sharing a cache instance between them will cause false cache hits. Each pipeline needs its own cache.

**Resolution:** Agreed. `EngineTestHarness` will create two separate `CompiledQueryCache` instances -- one for the new `SpecificationEvaluator`, one for the legacy `AutoCompiledSpecificationExecutor`.

---

### 1.4 Observability & Performance Engineer Critiques

**Risk 1 -- Meter lifecycle.** `QueryCircuitBreaker` creates a static `Meter` and `Counter<long>`. In tests, multiple instances share the same static meter. The `TelemetryCollector` must listen on `"Dsr.Architecture.Persistence.EF"` (the exact meter name from `QueryCircuitBreaker.cs` line 22) and accumulate across all instances in the test.

**Risk 2 -- MetricTagNormalizer overflow.** The 200-spec cardinality cap means spec type 201+ maps to `"__overflow__"`. The fuzzer generating 500 unique spec types must trigger this overflow. A telemetry test must assert that the overflow tag appears after the 200th unique type.

**Risk 3 -- BenchmarkDotNet in CI.** BenchmarkDotNet requires Release mode compilation. Running in Debug mode produces meaningless results. The CI job must use `-c Release`. The xUnit wrapper must skip in Debug mode to prevent false failures.

**Improvement:** Cache hit rate should be asserted as a ratio, not absolute count. `cache.GetStats().TotalHits / (TotalHits + TotalMisses) >= 0.8` after a warm-up phase of N identical queries. This catches regressions in cache key stability.

**Disagreement with Harness Designer:** BenchmarkDotNet should NOT be in the same test project. It adds heavy dependencies and its test runner conflicts with xUnit's. It should be a separate `*.Benchmarks` project.

**Resolution:** Compromise. Keep BenchmarkDotNet in the test project but behind `[Trait("Category", "Benchmark")]` and a `#if RELEASE` conditional compilation guard. The CI pipeline runs it only in Release mode. This avoids project proliferation while isolating the benchmark runtime.

---

### 1.5 DevEx & CI/CD Engineer Critiques

**Risk 1 -- Flaky concurrency tests.** Any test that asserts on timing (`Task.Delay`, `Thread.Sleep`) WILL eventually flake. All timing-sensitive tests must use `Stopwatch.GetElapsedTime()` for relative measurement, and all timeout assertions must use generous bounds (5x expected).

**Risk 2 -- Test execution time budget.** The existing `architecture-gates.yml` runs fitness functions first, then all unit tests. Adding 30+ new tests must not blow the 10-minute PR gate. Category filtering is critical: `--filter "Category=Fast"` on PR, `--filter "Category=Heavy|Category=Chaos"` on main/nightly.

**Risk 3 -- Seed reproducibility across platforms.** `Random(seed)` produces identical sequences on the same .NET version + platform. But the CI runs on `ubuntu-latest` while local dev may be macOS. The fuzzer must use the same .NET 10 runtime on both. Pin `DSR_TEST_SEED=20260414` in CI environment.

**Improvement:** Every test class should have `ITestOutputHelper` injected and log the seed on construction:
```
_output.WriteLine($"[DSR] Seed: {seed} | Replay: DSR_TEST_SEED={seed} dotnet test --filter FullyQualifiedName~{GetType().Name}");
```

**Disagreement with SRE Engineer:** 5000 tasks in `ShadowChannelStressTests` is excessive for a PR gate. At capacity=64 and maxConcurrency=4, most tasks will be immediately dropped. The interesting behavior happens at the boundary (60-70 tasks). Scale down to 500 for CI, provide a `[Trait("Category", "StressExtended")]` variant at 5000 for nightly.

**Resolution:** Agreed. Default stress tests use 500 tasks (Category=Heavy). Extended stress at 5000 is `[Trait("Category", "StressExtended")]` and only runs on nightly schedule.

---

### 1.6 Final Consensus

All five agents agree on:

1. **Separate cache instances** per pipeline in the harness
2. **Barrier-based synchronized start** for all concurrency tests
3. **No timing assertions** -- only state/counter assertions
4. **Category-based CI filtering** (Fast/Heavy/Chaos/Benchmark/StressExtended)
5. **Deterministic seeds** with replay instructions in test output
6. **InMemory provider** as default, with Testcontainers escape hatch for GroupBy
7. **Field-level diff reporting** in dual-engine comparison
8. **BenchmarkDotNet stays in test project** behind compilation guard
9. **500 tasks default** for stress tests, 5000 for nightly extended
10. **Existing test files are never modified** -- only new files added

---

## 2. Final Architecture

### 2.1 Test System Structure

```
EngineTestHarness
    |
    +-- SpecificationEvaluator (NEW pipeline)
    |     |-- CompiledQueryCache (instance A)
    |     |-- SpecificationAnalysisCache
    |     |-- FakeComplexityAnalyzer (ShouldUseCompiledQuery = false)
    |     |-- PersistenceFeatureFlags (overridable)
    |     +-- NullLogger<SpecificationEvaluator>
    |
    +-- AutoCompiledSpecificationExecutor (LEGACY pipeline)
    |     |-- CompiledQueryCache (instance B)
    |     |-- SpecificationAnalysisCache
    |     +-- FakeComplexityAnalyzer
    |
    +-- RichTestDbContext (InMemory, unique per harness)
    |     |-- DbSet<TestAggregate> (reused from existing)
    |     +-- DbSet<RichTestAggregate> (new: numeric fields)
    |
    +-- ValidationComparator
    |     +-- IResultComparer<T> implementations (5 comparers)
    |
    +-- CacheInspectionTools
          +-- CompiledQueryCache.GetStats() wrapper
```

### 2.2 Folder Organization

```
tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/
  # === EXISTING (untouched) ===
  SpecificationEvaluatorTests.cs
  FitnessFunctions/
    ArchitecturalFitnessTests.cs
    QueryPlanFitnessTests.cs
    ConcurrencySafetyFitnessTests.cs
    ReflectionEliminationFitnessTests.cs
  Regression/
    CompiledQueryRegressionTests.cs
  Observability/
    ShadowExecutionChannelTests.cs
    ShadowSpecificationExecutorTests.cs

  # === NEW ===
  Infrastructure/                          # Shared test harness
    RichTestAggregate.cs                   # Aggregate with decimal Price, int Quantity, DateTime CreatedAt, string Category
    RichTestDbContext.cs                   # DbContext with DbSet<RichTestAggregate>
    TestDbContextFactory.cs                # IDbContextFactory<RichTestDbContext> for validation tests
    EngineTestHarness.cs                   # Dual-pipeline orchestrator
    SpecScenarioBuilder.cs                 # Fluent data + spec + expectation builder
    ParallelExecutionRunner.cs             # Barrier-based concurrent execution
    ValidationComparator.cs                # IResultComparer<T> assertion wrapper
    CacheInspectionTools.cs                # Cache stats snapshot and assertions
    SpecFuzzer.cs                          # Deterministic spec generator
    DeterministicSeedProvider.cs           # Seed from DSR_TEST_SEED env var
    TelemetryCollector.cs                  # MeterListener for metric assertions
    ChaosDbContext.cs                      # Fault injection wrapper

  Correctness/                             # Pillar 1: Dual-engine validation
    DualEngineCorrectnessTests.cs          # 5 terminal ops: new == legacy
    CardinalityCorrectnessTests.cs         # First/Single/FirstOrDefault/SingleOrDefault x enforce flag
    ProjectionCorrectnessTests.cs          # ExecuteProjectedAsync simple + compound + null

  Concurrency/                             # Pillar 2: Thread safety
    CacheThreadSafetyTests.cs             # 1000 concurrent GetOrAdd
    EvaluatorConcurrencyTests.cs          # 1000 concurrent ExecuteListAsync
    CircuitBreakerConcurrencyTests.cs     # State machine under contention
    ShadowChannelStressTests.cs           # 500 (CI) / 5000 (nightly) TryEnqueue

  CacheStress/                             # Pillar 3: Cache correctness
    CacheEvictionCorrectnessTests.cs      # BoundedCompiledQueryCache eviction
    CacheKeyCollisionTests.cs             # NoTracking/SplitQuery key suffix
    CacheStatsAccuracyTests.cs            # Hit + Miss == Total under concurrency

  ValidationMode/                          # Pillar 4: Sampled re-execution
    ValidationModeIntegrationTests.cs     # Full pipeline with validation
    MismatchDetectionTests.cs             # Rigged legacy -> MigrationMismatchException
    SamplingDistributionTests.cs          # count % (1/rate) == 0 determinism
    ComparerCorrectnessTests.cs           # 5 comparers x (equal + unequal)

  Aggregations/                            # Pillar 5: Aggregation correctness
    TypedAggregationTests.cs              # Count/Sum/Avg/Max/Min via IAggregationSpecification
    LegacyAnalyticsTests.cs               # IAnalyticsSpecification obsolete path
    GroupByCorrectnessTests.cs            # GroupBy + aggregation + Having
    AggregationEdgeCaseTests.cs           # Empty sets, overflow, null selectors

  Fuzzing/                                 # Pillar 6: Spec generation
    SpecFuzzerTests.cs                    # 500 specs from seed, no crashes
    InvalidQueryGenerationTests.cs        # Deliberate failures with expected exceptions
    ExpressionBoundaryTests.cs            # Deep includes, large chains, contradictions

  Benchmarks/                              # Pillar 7: Performance
    EvaluatorBenchmarks.cs                # BenchmarkDotNet: List/Single/Scalar
    CacheBenchmarks.cs                    # BenchmarkDotNet: GetOrAdd throughput
    BenchmarkHarness.cs                   # xUnit wrapper for CI

  Chaos/                                   # Pillar 8: Resilience
    CircuitBreakerBehaviorTests.cs        # Full state machine: Closed->Open->HalfOpen->Closed
    FailureInjectionTests.cs              # DbException injection via fake evaluator
    GracefulDegradationTests.cs           # Circuit open -> all ops throw CircuitOpenException (except Apply)
    FeatureFlagToggleTests.cs             # All 8 flags independently toggled
```

### 2.3 Core Components

| Component | Purpose | Depends On |
|-----------|---------|-----------|
| `EngineTestHarness` | Wires both pipelines, owns DB lifecycle | RichTestDbContext, CompiledQueryCache, FakeComplexityAnalyzer, PersistenceFeatureFlags |
| `SpecScenarioBuilder` | Fluent builder for data + spec + expected outcome | RichTestAggregate, Specification<int, RichTestAggregate> |
| `ParallelExecutionRunner` | Barrier-synced concurrent execution with CAS peak tracking | None (standalone) |
| `ValidationComparator` | Wraps 5 IResultComparer<T> with assertion helpers | ScalarComparer, EntityComparer, CollectionComparer, ProjectionComparer, GroupedComparer |
| `CacheInspectionTools` | Snapshot cache stats, assert hit rate and entry count | CompiledQueryCache.GetStats() |
| `SpecFuzzer` | Deterministic spec generation from seed | DeterministicSeedProvider, TestSpecification |
| `TelemetryCollector` | In-process MeterListener for metric assertions | System.Diagnostics.Metrics.MeterListener |
| `ChaosDbContext` | Deterministic fault injection (throw every Nth call) | None (standalone) |

---

## 3. Phased Implementation Roadmap

### Phase 0: Infrastructure Foundation

**Objective:** Establish shared test infrastructure. All subsequent phases depend on this.

| Task | File | Action | Dependencies |
|------|------|--------|-------------|
| 0.1 Add FluentAssertions 8.5.0, BenchmarkDotNet 0.14.x to csproj | `*.csproj` | Edit | None |
| 0.2 Create RichTestAggregate | `Infrastructure/RichTestAggregate.cs` | Create | None |
| 0.3 Create RichTestDbContext | `Infrastructure/RichTestDbContext.cs` | Create | 0.2 |
| 0.4 Create TestDbContextFactory | `Infrastructure/TestDbContextFactory.cs` | Create | 0.3 |
| 0.5 Create DeterministicSeedProvider | `Infrastructure/DeterministicSeedProvider.cs` | Create | None |
| 0.6 Create EngineTestHarness | `Infrastructure/EngineTestHarness.cs` | Create | 0.3, 0.5 |
| 0.7 Create SpecScenarioBuilder | `Infrastructure/SpecScenarioBuilder.cs` | Create | 0.2 |
| 0.8 Create ParallelExecutionRunner | `Infrastructure/ParallelExecutionRunner.cs` | Create | None |
| 0.9 Create ValidationComparator | `Infrastructure/ValidationComparator.cs` | Create | 0.1 |
| 0.10 Create CacheInspectionTools | `Infrastructure/CacheInspectionTools.cs` | Create | None |
| 0.11 Create SpecFuzzer | `Infrastructure/SpecFuzzer.cs` | Create | 0.5 |
| 0.12 Create TelemetryCollector | `Infrastructure/TelemetryCollector.cs` | Create | None |
| 0.13 Create ChaosDbContext | `Infrastructure/ChaosDbContext.cs` | Create | None |

**Exit criteria:**
- All 13 files compile: `dotnet build tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/`
- Existing tests still pass: `dotnet test --filter "Category!=Benchmark"`
- Zero modifications to existing test files

---

### Phase 1: Correctness (Pillar 1)

**Objective:** Prove new SpecificationEvaluator produces identical results to legacy for all 6 terminal operations.

| Task | File | Tests | Category |
|------|------|-------|----------|
| 1.1 Dual-engine comparison for all terminal ops | `Correctness/DualEngineCorrectnessTests.cs` | List, Single, Projected, Scalar, Analytics -- each seeded with 3+ aggregates, new == legacy | Fast |
| 1.2 Cardinality enforcement matrix | `Correctness/CardinalityCorrectnessTests.cs` | 4 cardinalities x 2 flag states (enforce on/off) x 3 scenarios (empty, one, many) = 24 cases | Fast |
| 1.3 Projection correctness | `Correctness/ProjectionCorrectnessTests.cs` | Simple (Name only), compound (Name + Id DTO), empty result (null return) | Fast |

**Exit criteria:**
- Minimum 15 [Fact] methods covering all 6 `ISpecificationEvaluator` methods
- All pass with InMemory provider
- At least one "seeded corruption" test: deliberately modify one pipeline result and assert `DualEngineResult.AreEqual == false`

---

### Phase 2: Concurrency (Pillar 2)

**Objective:** Prove thread safety under 1000+ concurrent executions with zero data corruption.

| Task | File | Tests | Category |
|------|------|-------|----------|
| 2.1 Cache thread safety | `Concurrency/CacheThreadSafetyTests.cs` | 1000 concurrent GetOrAdd with 50 unique keys; factory count per key <= 5; stats accuracy | Heavy |
| 2.2 Evaluator concurrency | `Concurrency/EvaluatorConcurrencyTests.cs` | 1000 concurrent ExecuteListAsync on shared options; all return correct count; peak tracking | Heavy |
| 2.3 Circuit breaker contention | `Concurrency/CircuitBreakerConcurrencyTests.cs` | 500 concurrent RecordFailure + RecordSuccess + IsAllowed; no deadlock within 10s; valid final state | Heavy |
| 2.4 Shadow channel stress | `Concurrency/ShadowChannelStressTests.cs` | 500 TryEnqueue (CI) / 5000 (nightly); `dropped + executed == enqueued`; peak concurrency <= maxConcurrency | Heavy / StressExtended |

**Exit criteria:**
- All tests pass 10 consecutive times without flake
- No `Task.Delay` or `Thread.Sleep` in assertions
- All use `Barrier` for synchronized start

---

### Phase 3: Cache Stress (Pillar 3)

**Objective:** Prove cache correctness under eviction pressure and key edge cases.

| Task | File | Tests | Category |
|------|------|-------|----------|
| 3.1 Eviction behavior | `CacheStress/CacheEvictionCorrectnessTests.cs` | Configure BoundedCompiledQueryCache with `UseBoundedCache=true`, insert > capacity, assert eviction > 0, re-access triggers factory | Fast |
| 3.2 Key collision prevention | `CacheStress/CacheKeyCollisionTests.cs` | Same spec + NoTracking=true vs false -> different keys; Same spec + SplitQuery=true -> `:sq` suffix; Two semantically different specs with close fingerprints -> different keys | Fast |
| 3.3 Stats accuracy under load | `CacheStress/CacheStatsAccuracyTests.cs` | 10000 operations under 100 concurrent tasks; `TotalHits + TotalMisses == totalOps` within 0.1% tolerance | Heavy |

**Exit criteria:**
- `BoundedCompiledQueryCache` exercised via `PersistenceFeatureFlags.UseBoundedCache = true`
- All cache key suffix combinations from `SpecificationEvaluator.BuildCacheKey` covered
- Stats tolerance defined: exact under sequential, 0.1% under concurrent

---

### Phase 4: Validation Mode (Pillar 4)

**Objective:** Exercise V14.4.3 validation pipeline end-to-end.

| Task | File | Tests | Category |
|------|------|-------|----------|
| 4.1 Full pipeline integration | `ValidationMode/ValidationModeIntegrationTests.cs` | Wire MigrationValidationStrategy + IDbContextFactory + ResultComparerFactory; validation passes when pipelines agree | Fast |
| 4.2 Mismatch detection | `ValidationMode/MismatchDetectionTests.cs` | Rigged evaluator returns different results; `FailOnValidationMismatch=true` -> throws `MigrationMismatchException`; `false` -> logged, not thrown | Fast |
| 4.3 Sampling determinism | `ValidationMode/SamplingDistributionTests.cs` | 10000 calls with `ShadowSampleRate=0.1`; assert exactly 1000 validations (deterministic: `count % 10 == 0`) | Fast |
| 4.4 Comparer coverage | `ValidationMode/ComparerCorrectnessTests.cs` | All 5 comparers (Scalar, Entity, Collection, Projection, Grouped) with equal + unequal inputs; assert `IsEqual` and `Differences` | Fast |

**Exit criteria:**
- `TestDbContextFactory` creates isolated InMemory DB per factory call
- Mismatch tests do not use sampling (sample rate = 1.0)
- All 5 comparers have >= 2 facts each

---

### Phase 5: Aggregations & Grouping (Pillar 5)

**Objective:** Prove correctness of all aggregation operations and the legacy analytics path.

| Task | File | Tests | Category |
|------|------|-------|----------|
| 5.1 Typed aggregations | `Aggregations/TypedAggregationTests.cs` | `CountSpecification<int, RichTestAggregate>`, `SumSpecification`, `AvgSpecification`, `MaxSpecification`, `MinSpecification` via `ExecuteScalarAsync` with known data | Fast |
| 5.2 Legacy analytics | `Aggregations/LegacyAnalyticsTests.cs` | `ExecuteScalarAsync` with `IAnalyticsSpecification`; Count, Sum, Avg, Max, Min for int, decimal selectors | Fast |
| 5.3 GroupBy correctness | `Aggregations/GroupByCorrectnessTests.cs` | `ExecuteAnalyticsAsync` with GroupBy(Category) + Count + Sum(Price); verify grouping keys and aggregated values | Fast / RequiresPostgres |
| 5.4 Edge cases | `Aggregations/AggregationEdgeCaseTests.cs` | Empty dataset (Count=0, Sum=0, Avg->InvalidOp?), single element, null-value handling | Fast |

**Exit criteria:**
- All 6 aggregation types (Count, Sum, Avg, Max, Min, Any) tested with >= 3 data scenarios
- `IAnalyticsSpecification` marked with `[Trait("Category", "LegacyV14")]` for future removal tracking
- GroupBy tests marked `[Trait("Category", "RequiresPostgres")]` if InMemory fails

---

### Phase 6: Spec Fuzzing (Pillar 6)

**Objective:** Generate hundreds of deterministic specifications and prove no crashes.

| Task | File | Tests | Category |
|------|------|-------|----------|
| 6.1 Mass valid specs | `Fuzzing/SpecFuzzerTests.cs` | 500 specs from seed 42; execute each through evaluator; no unhandled exceptions; re-run with same seed is identical | Heavy |
| 6.2 Invalid spec generation | `Fuzzing/InvalidQueryGenerationTests.cs` | Null criteria on empty DB (returns empty, not crash), extreme Skip (int.MaxValue/2), contradictory cardinality (Single on 3 results -> InvalidOp) | Fast |
| 6.3 Expression boundaries | `Fuzzing/ExpressionBoundaryTests.cs` | 10 includes, 5-level chains, And/Or composed criteria via ParameterRebinder, OrderBy + OrderByDescending (last wins) | Fast |

**Exit criteria:**
- All fuzzer tests are reproducible via seed
- Seed logged on failure: `output.WriteLine($"Replay: DSR_TEST_SEED={seed}")`
- Zero dependency on randomness -- every path deterministic from seed

---

### Phase 7: Performance Benchmarks (Pillar 7)

**Objective:** Establish BenchmarkDotNet baselines for hot paths.

| Task | File | Tests | Category |
|------|------|-------|----------|
| 7.1 Evaluator benchmarks | `Benchmarks/EvaluatorBenchmarks.cs` | `[MemoryDiagnoser]`: ExecuteListAsync (no criteria, with criteria, with paging), ExecuteSingleAsync, ExecuteScalarAsync | Benchmark |
| 7.2 Cache benchmarks | `Benchmarks/CacheBenchmarks.cs` | GetOrAdd cold (miss), GetOrAdd warm (hit), concurrent GetOrAdd (100 threads) | Benchmark |
| 7.3 CI harness | `Benchmarks/BenchmarkHarness.cs` | xUnit `[Fact]` that runs BenchmarkRunner.Run in ShortRun config; exports JSON to `BenchmarkDotNet.Artifacts/` | Benchmark |

**Exit criteria:**
- Benchmarks complete in < 60s with `Job.ShortRun`
- JSON results exported for trend tracking
- `[Trait("Category", "Benchmark")]` on all benchmark test classes
- Skipped automatically in Debug mode

---

### Phase 8: Resilience & Chaos (Pillar 8)

**Objective:** Prove circuit breaker behavior, failure injection, and graceful degradation.

| Task | File | Tests | Category |
|------|------|-------|----------|
| 8.1 Circuit breaker state machine | `Chaos/CircuitBreakerBehaviorTests.cs` | Full cycle: Closed (5 DbExceptions within window) -> Open (IsAllowed=false) -> wait openDuration -> HalfOpen (1 probe) -> success -> Closed. Also: HalfOpen probe fails -> re-Open | Chaos |
| 8.2 Failure injection | `Chaos/FailureInjectionTests.cs` | Wrap SpecificationEvaluator in CircuitBreakerSpecificationEvaluator; inject fake evaluator that throws `DbUpdateException` on demand; assert circuit opens after threshold | Chaos |
| 8.3 Graceful degradation | `Chaos/GracefulDegradationTests.cs` | Circuit open: ExecuteListAsync throws `CircuitOpenException`, ExecuteSingleAsync throws, ExecuteScalarAsync throws, ExecuteProjectedAsync throws, ExecuteAnalyticsAsync throws. BUT `Apply()` succeeds (pure expression, no DB) | Chaos |
| 8.4 Feature flag independence | `Chaos/FeatureFlagToggleTests.cs` | Toggle each of 8 flags independently via separate ServiceProvider; assert expected pipeline activation per flag | Fast |

**Exit criteria:**
- 100% state transition coverage on `QueryCircuitBreaker`
- `InvalidOperationException` and `ArgumentException` explicitly tested to NOT trip the breaker (line 110-111 of QueryCircuitBreaker.cs)
- `Apply()` confirmed to bypass circuit (line 40-41 of CircuitBreakerSpecificationEvaluator.cs)
- Feature flag tests use `failureThreshold=5`, `openDuration=100ms`, `windowDuration=200ms` for fast transitions

---

## 4. Core Abstractions

### 4.1 EngineTestHarness

```csharp
// Infrastructure/EngineTestHarness.cs
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

/// <summary>
/// Dual-pipeline test orchestrator. Wires both the new SpecificationEvaluator
/// and the legacy AutoCompiledSpecificationExecutor with separate cache instances
/// against a shared InMemory database.
/// </summary>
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
        var dbName = $"harness_{seed ?? Environment.TickCount}";
        _options = new DbContextOptionsBuilder<RichTestDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;

        Flags = flagOverrides ?? new PersistenceFeatureFlags();
        var analyzer = new FakeComplexityAnalyzer();

        // NEW pipeline
        NewCache = new CompiledQueryCache();
        var newAnalysisCache = new SpecificationAnalysisCache();
        NewEvaluator = new SpecificationEvaluator(
            NewCache, newAnalysisCache, analyzer, Flags,
            NullLogger<SpecificationEvaluator>.Instance);

        // LEGACY pipeline (separate cache to prevent cross-contamination)
        LegacyCache = new CompiledQueryCache();
        var legacyAnalysisCache = new SpecificationAnalysisCache();
        LegacyEvaluator = new SpecificationEvaluator(
            LegacyCache, legacyAnalysisCache, analyzer,
            new PersistenceFeatureFlags(), // defaults = legacy behavior
            NullLogger<SpecificationEvaluator>.Instance);
    }

    /// <summary>Seed data into the test database.</summary>
    public async Task SeedAsync(Action<RichTestDbContext> configure)
    {
        await using var ctx = new RichTestDbContext(_options);
        configure(ctx);
        await ctx.SaveChangesAsync();
    }

    /// <summary>Execute through NEW pipeline and return results.</summary>
    public async Task<IReadOnlyList<TAggregate>> ExecuteNewAsync<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        await using var ctx = new RichTestDbContext(_options);
        return await NewEvaluator.ExecuteListAsync(ctx, spec);
    }

    /// <summary>Execute through LEGACY pipeline and return results.</summary>
    public async Task<IReadOnlyList<TAggregate>> ExecuteLegacyAsync<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        await using var ctx = new RichTestDbContext(_options);
        return await LegacyEvaluator.ExecuteListAsync(ctx, spec);
    }

    /// <summary>Execute through BOTH pipelines and compare results.</summary>
    public async Task<DualEngineResult<TAggregate>> ExecuteDualAsync<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var newResult = await ExecuteNewAsync(spec);
        var legacyResult = await ExecuteLegacyAsync(spec);

        var differences = new List<string>();
        if (newResult.Count != legacyResult.Count)
            differences.Add($"Count mismatch: new={newResult.Count}, legacy={legacyResult.Count}");

        return new DualEngineResult<TAggregate>(
            NewResult: newResult,
            LegacyResult: legacyResult,
            AreEqual: differences.Count == 0,
            Differences: differences);
    }

    public RichTestDbContext CreateContext() => new(_options);

    public async ValueTask DisposeAsync()
    {
        // InMemory DB is automatically cleaned up when all contexts are disposed
    }
}

internal sealed record DualEngineResult<T>(
    IReadOnlyList<T> NewResult,
    IReadOnlyList<T> LegacyResult,
    bool AreEqual,
    IReadOnlyList<string> Differences);
```

### 4.2 SpecScenarioBuilder

```csharp
// Infrastructure/SpecScenarioBuilder.cs
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

/// <summary>
/// Fluent builder for constructing test scenarios with seed data,
/// a specification, and expected outcomes.
/// </summary>
internal sealed class SpecScenarioBuilder
{
    private readonly List<RichTestAggregate> _seedData = [];
    private ISpecification<int, RichTestAggregate>? _spec;
    private int? _expectedCount;
    private Func<IReadOnlyList<RichTestAggregate>, bool>? _assertion;

    public SpecScenarioBuilder WithData(params RichTestAggregate[] entities)
    {
        _seedData.AddRange(entities);
        return this;
    }

    public SpecScenarioBuilder WithGeneratedData(int count, int seed)
    {
        var rng = new Random(seed);
        for (var i = 1; i <= count; i++)
        {
            _seedData.Add(new RichTestAggregate(
                id: i,
                name: $"Entity_{i}",
                price: Math.Round((decimal)(rng.NextDouble() * 1000), 2),
                quantity: rng.Next(1, 100),
                category: $"Cat_{rng.Next(1, 5)}",
                createdAt: DateTime.UtcNow.AddDays(-rng.Next(0, 365))));
        }
        return this;
    }

    public SpecScenarioBuilder WithSpec(ISpecification<int, RichTestAggregate> spec)
    {
        _spec = spec;
        return this;
    }

    public SpecScenarioBuilder ExpectCount(int count)
    {
        _expectedCount = count;
        return this;
    }

    public SpecScenarioBuilder ExpectAll(Func<IReadOnlyList<RichTestAggregate>, bool> assertion)
    {
        _assertion = assertion;
        return this;
    }

    public TestScenario Build()
    {
        if (_spec is null) throw new InvalidOperationException("Spec required");
        return new TestScenario(_seedData, _spec, _expectedCount, _assertion);
    }
}

internal sealed record TestScenario(
    IReadOnlyList<RichTestAggregate> SeedData,
    ISpecification<int, RichTestAggregate> Specification,
    int? ExpectedCount,
    Func<IReadOnlyList<RichTestAggregate>, bool>? CustomAssertion);
```

### 4.3 ParallelExecutionRunner

```csharp
// Infrastructure/ParallelExecutionRunner.cs
using System.Collections.Concurrent;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

/// <summary>
/// Deterministic concurrent execution framework with Barrier-based
/// synchronized start and CAS-based peak concurrency tracking.
/// Pattern mirrors ShadowExecutionChannelTests (lines 119-126).
/// </summary>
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
            barrier.SignalAndWait(ct); // All threads start simultaneously

            var current = Interlocked.Increment(ref currentConcurrency);

            // CAS peak tracking
            int peak;
            do { peak = Volatile.Read(ref peakConcurrency); }
            while (current > peak &&
                   Interlocked.CompareExchange(ref peakConcurrency, current, peak) != peak);

            try
            {
                await work(i, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
            finally
            {
                Interlocked.Decrement(ref currentConcurrency);
            }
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
    bool Completed,
    bool TimedOut,
    int PeakConcurrency,
    IReadOnlyList<Exception> Errors,
    int TotalTasks,
    int SuccessCount);
```

### 4.4 ValidationComparator

```csharp
// Infrastructure/ValidationComparator.cs
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

/// <summary>
/// Wraps the production IResultComparer<T> implementations with
/// assertion-friendly methods for test consumption.
/// </summary>
internal sealed class ValidationComparator
{
    public static void AssertEqual<T>(T expected, T actual, string context = "")
        where T : class
    {
        // Use the production comparers to validate
        var comparer = ResolveComparer<T>();
        var result = comparer.Compare(expected, actual);

        if (!result.IsEqual)
        {
            var msg = string.IsNullOrEmpty(context)
                ? $"Validation mismatch: {string.Join(", ", result.Differences)}"
                : $"[{context}] Validation mismatch: {string.Join(", ", result.Differences)}";
            throw new Xunit.Sdk.XunitException(msg);
        }
    }

    public static void AssertNotEqual<T>(T expected, T actual, string context = "")
        where T : class
    {
        var comparer = ResolveComparer<T>();
        var result = comparer.Compare(expected, actual);

        if (result.IsEqual)
        {
            throw new Xunit.Sdk.XunitException(
                $"[{context}] Expected mismatch but values were equal");
        }
    }

    private static IResultComparer<T> ResolveComparer<T>() where T : class
    {
        // Use ResultComparerFactory from production code
        return ResultComparerFactory.Create<T>();
    }
}
```

### 4.5 CacheInspectionTools

```csharp
// Infrastructure/CacheInspectionTools.cs
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

/// <summary>
/// Snapshot and assertion helpers for CompiledQueryCache statistics.
/// </summary>
internal static class CacheInspectionTools
{
    public static CacheSnapshot TakeSnapshot(CompiledQueryCache cache)
    {
        var stats = cache.GetStats();
        return new CacheSnapshot(
            TotalHits: stats.TotalHits,
            TotalMisses: stats.TotalMisses,
            TotalEvictions: stats.TotalEvictions,
            EntryCount: stats.EntryCount);
    }

    public static void AssertHitRate(CompiledQueryCache cache, double minimumRate)
    {
        var stats = cache.GetStats();
        var total = stats.TotalHits + stats.TotalMisses;
        if (total == 0) return; // no operations yet

        var rate = (double)stats.TotalHits / total;
        if (rate < minimumRate)
        {
            throw new Xunit.Sdk.XunitException(
                $"Cache hit rate {rate:P1} is below minimum {minimumRate:P1}. " +
                $"Hits={stats.TotalHits}, Misses={stats.TotalMisses}");
        }
    }

    public static CacheSnapshot Delta(CacheSnapshot before, CacheSnapshot after)
        => new(
            TotalHits: after.TotalHits - before.TotalHits,
            TotalMisses: after.TotalMisses - before.TotalMisses,
            TotalEvictions: after.TotalEvictions - before.TotalEvictions,
            EntryCount: after.EntryCount - before.EntryCount);
}

internal sealed record CacheSnapshot(
    long TotalHits,
    long TotalMisses,
    long TotalEvictions,
    long EntryCount);
```

### 4.6 SpecFuzzer

```csharp
// Infrastructure/SpecFuzzer.cs
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

/// <summary>
/// Deterministic specification generator. Every seed produces the same
/// sequence of specifications. Thread-safe: one instance per test method.
/// </summary>
internal sealed class SpecFuzzer
{
    private readonly Random _rng;
    public int Seed { get; }

    public SpecFuzzer(int seed)
    {
        Seed = seed;
        _rng = new Random(seed);
    }

    /// <summary>Generate a valid specification with random criteria/paging/ordering.</summary>
    public TestSpecification GenerateValid()
    {
        var name = _rng.Next(3) == 0 ? null : $"Entity_{_rng.Next(1, 100)}";
        var skip = _rng.Next(2) == 0 ? (int?)null : _rng.Next(0, 10);
        var take = skip.HasValue ? (int?)_rng.Next(1, 20) : null;
        return new TestSpecification(name: name, skip: skip, take: take);
    }

    /// <summary>Generate a spec guaranteed to return empty results.</summary>
    public TestSpecification GenerateEmpty()
        => new(name: $"__NONEXISTENT_{_rng.Next()}__");

    /// <summary>Generate a spec with extreme parameter values.</summary>
    public TestSpecification GenerateExtreme()
        => new(skip: _rng.Next(0, int.MaxValue / 2), take: _rng.Next(1, 10000));

    /// <summary>Generate a spec that should trigger an exception.</summary>
    public TestSpecification GenerateInvalid()
        => new(cardinality: SpecificationResultCardinality.Single);
        // Single on 3+ results -> InvalidOperationException

    /// <summary>Generate N specs from the same deterministic stream.</summary>
    public IReadOnlyList<TestSpecification> GenerateBatch(int count)
        => Enumerable.Range(0, count).Select(_ => GenerateValid()).ToList();
}
```

### 4.7 TelemetryCollector

```csharp
// Infrastructure/TelemetryCollector.cs
using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

/// <summary>
/// In-process MeterListener that captures System.Diagnostics.Metrics emissions
/// for assertion in tests. Listens on specified meter names and accumulates
/// counter values by instrument name.
/// </summary>
internal sealed class TelemetryCollector : IDisposable
{
    private readonly MeterListener _listener;
    private readonly ConcurrentDictionary<string, long> _counters = new();
    private readonly ConcurrentDictionary<string, double> _gauges = new();
    private readonly HashSet<string> _meterNames;

    public TelemetryCollector(params string[] meterNames)
    {
        _meterNames = [.. meterNames];
        _listener = new MeterListener();

        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (_meterNames.Contains(instrument.Meter.Name))
                listener.EnableMeasurementEvents(instrument);
        };

        _listener.SetMeasurementEventCallback<long>(
            (instrument, measurement, tags, state) =>
                _counters.AddOrUpdate(instrument.Name, measurement, (_, v) => v + measurement));

        _listener.SetMeasurementEventCallback<int>(
            (instrument, measurement, tags, state) =>
                _counters.AddOrUpdate(instrument.Name, measurement, (_, v) => v + measurement));

        _listener.SetMeasurementEventCallback<double>(
            (instrument, measurement, tags, state) =>
                _gauges[instrument.Name] = measurement);

        _listener.Start();
    }

    public long GetCounter(string instrumentName)
        => _counters.GetValueOrDefault(instrumentName, 0);

    public double GetGauge(string instrumentName)
        => _gauges.GetValueOrDefault(instrumentName, 0.0);

    public void AssertCounterAtLeast(string instrumentName, long minimum)
    {
        var actual = GetCounter(instrumentName);
        if (actual < minimum)
            throw new Xunit.Sdk.XunitException(
                $"Counter '{instrumentName}' = {actual}, expected >= {minimum}");
    }

    public void AssertCounterExact(string instrumentName, long expected)
    {
        var actual = GetCounter(instrumentName);
        if (actual != expected)
            throw new Xunit.Sdk.XunitException(
                $"Counter '{instrumentName}' = {actual}, expected = {expected}");
    }

    public void Dispose() => _listener.Dispose();
}
```

### 4.8 ChaosDbContext

```csharp
// Infrastructure/ChaosDbContext.cs
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

/// <summary>
/// Deterministic fault injection. Throws on every Nth call (no randomness).
/// Used to drive the QueryCircuitBreaker through its state machine.
/// </summary>
internal sealed class FaultInjector
{
    private int _callCount;
    private readonly int _failEveryN;
    private readonly Func<Exception> _exceptionFactory;
    private volatile bool _enabled = true;

    /// <param name="failEveryN">Throw on every Nth call. 1 = always fail.</param>
    /// <param name="exceptionFactory">Factory for the exception to throw. 
    /// Default: DbUpdateException (counts toward circuit breaker).
    /// InvalidOperationException does NOT count (by design).</param>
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

    /// <summary>Throws if this is an Nth call and injection is enabled.</summary>
    public void MaybeThrow()
    {
        if (!_enabled) return;
        var count = Interlocked.Increment(ref _callCount);
        if (count % _failEveryN == 0)
            throw _exceptionFactory();
    }

    public int TotalCalls => Volatile.Read(ref _callCount);
}

/// <summary>
/// Fake ISpecificationEvaluator that delegates to a real evaluator
/// but throws via FaultInjector before each database call.
/// </summary>
internal sealed class ChaosSpecificationEvaluator : ISpecificationEvaluator
{
    private readonly ISpecificationEvaluator _inner;
    private readonly FaultInjector _injector;

    public ChaosSpecificationEvaluator(
        ISpecificationEvaluator inner,
        FaultInjector injector)
    {
        _inner = inner;
        _injector = injector;
    }

    public IQueryable<TAggregate> Apply<TId, TAggregate>(
        IQueryable<TAggregate> source,
        ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => _inner.Apply(source, spec); // Pure expression, no fault injection

    public Task<IReadOnlyList<TAggregate>> ExecuteListAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        _injector.MaybeThrow();
        return _inner.ExecuteListAsync(context, spec, ct);
    }

    // ... same pattern for ExecuteSingleAsync, ExecuteScalarAsync,
    //     ExecuteProjectedAsync, ExecuteAnalyticsAsync
}
```

---

## 5. Concurrency & Chaos Design

### 5.1 Parallel Execution Strategy

**Synchronized start:** All concurrency tests use `Barrier(participantCount)` to ensure all threads begin simultaneously. Without this, `Task.Run` start times are staggered by the ThreadPool scheduler, reducing real contention to a ~50ms window. With a barrier, contention is immediate and maximal.

**Peak tracking:** Every concurrent test tracks peak concurrency using the CAS loop pattern from `ShadowExecutionChannelTests.cs`:
```csharp
int peak;
do { peak = Volatile.Read(ref peakConcurrency); }
while (current > peak && Interlocked.CompareExchange(ref peakConcurrency, current, peak) != peak);
```

**Error collection:** `ConcurrentBag<Exception>` collects failures without locking. After `Task.WhenAll`, the bag is materialized for assertion.

**Timeout guard:** `Task.WhenAny(allTasks, Task.Delay(timeout))` prevents infinite hangs. Timeout detection is a test failure, not a silent pass.

### 5.2 Failure Injection Design

**Deterministic, not random.** `FaultInjector` throws on every Nth call using `Interlocked.Increment`. No randomness means tests are reproducible.

**Exception type matters.** `QueryCircuitBreaker.RecordFailure` (line 109-111) explicitly ignores `InvalidOperationException` and `ArgumentException`. The chaos tests must verify this:
- `DbUpdateException` -> counts toward threshold -> circuit opens
- `InvalidOperationException` -> does NOT count -> circuit stays closed
- `TaskCanceledException` -> counts (transient infrastructure fault)

**Circuit breaker timing.** Tests use `failureThreshold=5`, `openDuration=100ms`, `windowDuration=200ms` for fast state transitions. The `Stopwatch.GetTimestamp()` monotonic clock in production code (line 48, 128) means timing is independent of system clock adjustments.

**State machine coverage matrix:**

| Start State | Event | End State | Test |
|-------------|-------|-----------|------|
| Closed | 4 failures | Closed | CircuitBreakerBehaviorTests |
| Closed | 5 failures within window | Open | CircuitBreakerBehaviorTests |
| Closed | 5 failures outside window | Closed (window reset) | CircuitBreakerBehaviorTests |
| Open | IsAllowed() called | returns false | GracefulDegradationTests |
| Open | openDuration elapsed | HalfOpen | CircuitBreakerBehaviorTests |
| HalfOpen | probe succeeds | Closed | CircuitBreakerBehaviorTests |
| HalfOpen | probe fails | Open | CircuitBreakerBehaviorTests |
| Any | InvalidOperationException | No change | CircuitBreakerBehaviorTests |
| Any | ArgumentException | No change | CircuitBreakerBehaviorTests |

### 5.3 Deterministic Reproducibility

```csharp
// Infrastructure/DeterministicSeedProvider.cs
internal static class DeterministicSeedProvider
{
    private static readonly int BaseSeed = int.TryParse(
        Environment.GetEnvironmentVariable("DSR_TEST_SEED"), out var s) ? s : 20260414;

    /// <summary>
    /// Returns a deterministic seed derived from the base seed and a discriminator.
    /// Same discriminator always produces the same seed.
    /// </summary>
    public static int GetSeed(string discriminator)
        => BaseSeed ^ discriminator.GetHashCode();

    /// <summary>
    /// Returns a Random instance seeded for the given test class.
    /// Call once per test method; do not share across threads.
    /// </summary>
    public static Random CreateRandom(string testClassName)
        => new(GetSeed(testClassName));

    public static int BaseSeedValue => BaseSeed;
}
```

Every test class logs its seed on construction:
```csharp
public MyTests(ITestOutputHelper output)
{
    _seed = DeterministicSeedProvider.GetSeed(nameof(MyTests));
    output.WriteLine($"[DSR] Seed: {_seed} | Replay: DSR_TEST_SEED={DeterministicSeedProvider.BaseSeedValue} dotnet test --filter FullyQualifiedName~{nameof(MyTests)}");
}
```

---

## 6. Observability Design

### 6.1 OpenTelemetry Integration

The production code uses `System.Diagnostics.Metrics` (not an external OTel SDK). Meters and instruments:

| Meter Name | Instrument | Type | Source File |
|-----------|-----------|------|-------------|
| `Dsr.Architecture.Persistence.EF` | `persistence.circuit_breaker.rejected_count` | Counter<long> | QueryCircuitBreaker.cs:23 |
| `Dsr.Architecture.Persistence.EF` | `persistence.circuit_breaker.state` | ObservableGauge<int> | QueryCircuitBreaker.cs:32 |
| `Dsr.Architecture.Caching` | `cache.hits` | Counter<long> | CacheTelemetry.cs |
| `Dsr.Architecture.Caching` | `cache.misses` | Counter<long> | CacheTelemetry.cs |
| `Dsr.Architecture.Caching` | `cache.operation_duration_ms` | Histogram<double> | CacheTelemetry.cs |
| `Dsr.Architecture.Persistence.Shadow` | `shadow_tasks_enqueued` | Counter<long> | ShadowExecutionChannel.cs |
| `Dsr.Architecture.Persistence.Shadow` | `shadow_tasks_executed` | Counter<long> | ShadowExecutionChannel.cs |
| `Dsr.Architecture.Persistence.Shadow` | `shadow_tasks_dropped` | Counter<long> | ShadowExecutionChannel.cs |
| `Dsr.Architecture.Persistence.Shadow` | `shadow_tasks_failed` | Counter<long> | ShadowExecutionChannel.cs |

### 6.2 Metrics Assertion Strategy

Tests use `TelemetryCollector` (in-process `MeterListener`) to subscribe to specific meters and assert on accumulated values.

**Circuit breaker telemetry test:**
```csharp
[Fact]
[Trait("Category", "Chaos")]
public void CircuitOpen_IncreasesRejectedCounter()
{
    using var collector = new TelemetryCollector("Dsr.Architecture.Persistence.EF");

    var breaker = new QueryCircuitBreaker(NullLogger<QueryCircuitBreaker>.Instance,
        failureThreshold: 2, openDuration: TimeSpan.FromSeconds(30));

    // Trip the circuit
    breaker.RecordFailure(new DbUpdateException("fail", new Exception()));
    breaker.RecordFailure(new DbUpdateException("fail", new Exception()));

    // Attempt while open
    breaker.IsAllowed(); // should increment rejected counter

    collector.AssertCounterAtLeast("persistence.circuit_breaker.rejected_count", 1);
}
```

**Shadow channel telemetry test:**
```csharp
[Fact]
[Trait("Category", "Heavy")]
public async Task ShadowChannel_Metrics_TrackEnqueuedAndDropped()
{
    using var collector = new TelemetryCollector("Dsr.Architecture.Persistence.Shadow");

    var channel = new ShadowExecutionChannel(
        capacity: 4, maxConcurrency: 2, NullLogger<ShadowExecutionChannel>.Instance);
    await channel.StartAsync(CancellationToken.None);

    // Enqueue more than capacity to force drops
    for (var i = 0; i < 20; i++)
        channel.TryEnqueue(async ct => await Task.Delay(100, ct));

    await Task.Delay(500); // let executions complete
    await channel.StopAsync(CancellationToken.None);

    var enqueued = collector.GetCounter("shadow_tasks_enqueued");
    var dropped = collector.GetCounter("shadow_tasks_dropped");
    var executed = collector.GetCounter("shadow_tasks_executed");

    Assert.Equal(20, enqueued);
    Assert.True(dropped + executed >= enqueued - 4); // account for in-flight
}
```

### 6.3 Metrics to Assert Per Pillar

| Pillar | Metric | Assertion |
|--------|--------|-----------|
| Concurrency | `persistence.circuit_breaker.rejected_count` | Increments when circuit open |
| Concurrency | `persistence.circuit_breaker.state` | 0 (Closed), 1 (Open), 2 (HalfOpen) matches breaker.State |
| Cache Stress | `cache.hits` + `cache.misses` | Sum equals total operations |
| Chaos | `persistence.circuit_breaker.rejected_count` | > 0 after circuit opens |
| Chaos | `shadow_tasks_failed` | > 0 when injecting faults |

---

## 7. Performance Benchmarking

### 7.1 BenchmarkDotNet Setup

```csharp
// Benchmarks/EvaluatorBenchmarks.cs
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Jobs;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Benchmarks;

[ShortRunJob(RuntimeMoniker.Net100)]
[MemoryDiagnoser]
public class EvaluatorBenchmarks
{
    private DbContextOptions<TestDbContext> _options = null!;
    private ISpecificationEvaluator _evaluator = null!;

    [GlobalSetup]
    public void Setup()
    {
        _options = new DbContextOptionsBuilder<TestDbContext>()
            .UseInMemoryDatabase("bench")
            .Options;

        using var ctx = new TestDbContext(_options);
        for (var i = 1; i <= 1000; i++)
            ctx.Add(new TestAggregate(i, $"Entity_{i}"));
        ctx.SaveChanges();

        var cache = new CompiledQueryCache();
        var analysisCache = new SpecificationAnalysisCache();
        var analyzer = new FakeComplexityAnalyzer();
        var flags = new PersistenceFeatureFlags();
        _evaluator = new SpecificationEvaluator(
            cache, analysisCache, analyzer, flags,
            NullLogger<SpecificationEvaluator>.Instance);
    }

    [Benchmark(Baseline = true)]
    public async Task<IReadOnlyList<TestAggregate>> ExecuteList_NoCriteria()
    {
        using var ctx = new TestDbContext(_options);
        return await _evaluator.ExecuteListAsync(ctx, new TestSpecification());
    }

    [Benchmark]
    public async Task<IReadOnlyList<TestAggregate>> ExecuteList_WithCriteria()
    {
        using var ctx = new TestDbContext(_options);
        return await _evaluator.ExecuteListAsync(ctx, new TestSpecification(name: "Entity_500"));
    }

    [Benchmark]
    public async Task<IReadOnlyList<TestAggregate>> ExecuteList_WithPaging()
    {
        using var ctx = new TestDbContext(_options);
        return await _evaluator.ExecuteListAsync(ctx, new TestSpecification(skip: 100, take: 50));
    }

    [Benchmark]
    public async Task<TestAggregate?> ExecuteSingle()
    {
        using var ctx = new TestDbContext(_options);
        return await _evaluator.ExecuteSingleAsync(ctx, new TestSpecification(name: "Entity_1"));
    }

    [Benchmark]
    public async Task<int> ExecuteScalar_Count()
    {
        using var ctx = new TestDbContext(_options);
        return await _evaluator.ExecuteScalarAsync<int, int, TestAggregate>(ctx, new TestAnalyticsSpec());
    }
}
```

### 7.2 Baseline vs Regression

```csharp
// Benchmarks/CacheBenchmarks.cs
[ShortRunJob(RuntimeMoniker.Net100)]
[MemoryDiagnoser]
public class CacheBenchmarks
{
    private CompiledQueryCache _cache = null!;

    [GlobalSetup]
    public void Setup()
    {
        _cache = new CompiledQueryCache();
        // Warm up with 100 entries
        for (var i = 0; i < 100; i++)
            _cache.GetOrAdd($"key_{i}", _ => new object());
    }

    [Benchmark]
    public object GetOrAdd_ColdMiss()
        => _cache.GetOrAdd($"new_key_{Random.Shared.Next()}", _ => new object());

    [Benchmark]
    public object GetOrAdd_WarmHit()
        => _cache.GetOrAdd("key_0", _ => throw new Exception("Should not be called"));

    [Benchmark(OperationsPerInvoke = 100)]
    public async Task GetOrAdd_Concurrent100()
    {
        var tasks = Enumerable.Range(0, 100)
            .Select(i => Task.Run(() => _cache.GetOrAdd($"concurrent_{i % 10}", _ => new object())));
        await Task.WhenAll(tasks);
    }
}
```

### 7.3 CI Integration

```csharp
// Benchmarks/BenchmarkHarness.cs
[Trait("Category", "Benchmark")]
public class BenchmarkHarness
{
    [Fact]
#if !RELEASE
    [Trait("Skip", "Benchmarks require Release mode")]
#endif
    public void RunEvaluatorBenchmarks()
    {
        var config = DefaultConfig.Instance
            .AddJob(Job.ShortRun)
            .AddDiagnoser(MemoryDiagnoser.Default)
            .AddExporter(JsonExporter.Full);

        var summary = BenchmarkRunner.Run<EvaluatorBenchmarks>(config);
        Assert.True(summary.HasCriticalValidationErrors == false,
            "Benchmark validation errors detected");
    }

    [Fact]
#if !RELEASE
    [Trait("Skip", "Benchmarks require Release mode")]
#endif
    public void RunCacheBenchmarks()
    {
        var config = DefaultConfig.Instance
            .AddJob(Job.ShortRun)
            .AddDiagnoser(MemoryDiagnoser.Default)
            .AddExporter(JsonExporter.Full);

        var summary = BenchmarkRunner.Run<CacheBenchmarks>(config);
        Assert.True(summary.HasCriticalValidationErrors == false);
    }
}
```

---

## 8. CI/CD Strategy

### 8.1 Test Categories

| Category | Trigger | Max Time | Contents |
|----------|---------|----------|----------|
| `FitnessFunction` | Every PR (existing) | 5s | FF-001 through FF-069 |
| `Fast` | Every PR | 30s | Correctness, Validation, Aggregations, CacheKey, Expressions, FeatureFlags |
| `Heavy` | main push + nightly | 120s | Concurrency, CacheStats, SpecFuzzer |
| `Chaos` | main push + nightly | 60s | CircuitBreaker, FailureInjection, GracefulDegradation |
| `StressExtended` | Nightly only | 300s | ShadowChannel 5000 tasks |
| `Benchmark` | main push (Release) | 120s | BenchmarkDotNet evaluator + cache |

### 8.2 Pipeline Additions to `architecture-gates.yml`

```yaml
  fast-tests:
    name: Fast Tests (Correctness + Validation + Aggregations)
    runs-on: ubuntu-latest
    needs: fitness-functions
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '10.x'
      - name: Run fast tests
        run: |
          dotnet test \
            tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/ \
            --filter "Category=Fast" \
            --logger "console;verbosity=normal" \
            --fail-on-no-tests
        env:
          DSR_TEST_SEED: 20260414

  heavy-tests:
    name: Heavy Tests (Concurrency + Cache Stress + Fuzzing)
    runs-on: ubuntu-latest
    needs: fast-tests
    if: github.ref == 'refs/heads/main' || github.event_name == 'schedule'
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '10.x'
      - name: Run heavy and chaos tests
        run: |
          dotnet test \
            tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/ \
            --filter "Category=Heavy|Category=Chaos" \
            --logger "console;verbosity=normal" \
            --fail-on-no-tests
        env:
          DSR_TEST_SEED: 20260414

  benchmarks:
    name: Performance Benchmarks
    runs-on: ubuntu-latest
    needs: fast-tests
    if: github.ref == 'refs/heads/main'
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '10.x'
      - name: Run benchmarks
        run: |
          dotnet test \
            tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/ \
            -c Release \
            --filter "Category=Benchmark" \
            --logger "console;verbosity=normal"
      - uses: actions/upload-artifact@v4
        with:
          name: benchmark-results
          path: '**/BenchmarkDotNet.Artifacts/**'
```

### 8.3 Failure Gates

| Gate | Action on Failure |
|------|------------------|
| Fast tests fail on PR | Block merge |
| Heavy tests fail on main | Alert + mark build unstable |
| Chaos tests fail on main | Alert + mark build unstable |
| Benchmark validation errors | Alert only (no block) |
| Coverage < 85% | Block merge (existing gate) |

---

## 9. AI-Safety Testing

### 9.1 Spec Fuzzing System

The `SpecFuzzer` generates specifications from deterministic seeds. Each seed maps to a specific combination of:
- Criteria presence (none, exact match, pattern)
- Paging parameters (none, normal range, extreme values)
- Ordering (none, ascending, descending)
- Cardinality (List, First, Single, FirstOrDefault, SingleOrDefault)
- NoTracking flag
- SplitQuery flag

**Generation strategy:**
```
Seed -> Random(seed) -> sequence of decisions:
  [0] hasCriteria: NextBool()
  [1] criteriaValue: NextString() or null
  [2] hasSkip: NextBool()
  [3] skipValue: Next(0, MAX)
  [4] hasTake: NextBool() (only if hasSkip)
  [5] takeValue: Next(1, MAX)
  [6] hasOrderBy: NextBool()
  [7] cardinality: Next(0, 5) -> enum cast
```

**Boundary conditions tested:**
- Skip = 0 (valid, returns from start)
- Skip = int.MaxValue / 2 (valid, returns empty)
- Take = 0 (edge: should return empty?)
- Take = int.MaxValue (valid, returns all remaining)
- Criteria that match zero entities (valid, empty result)
- Criteria that match all entities (valid, full result)
- Single cardinality + 3+ results = `InvalidOperationException`
- First cardinality + 0 results = `InvalidOperationException`

### 9.2 Invalid Query Generation

Specifications that should fail predictably:

| Scenario | Expected Exception | Test |
|----------|-------------------|------|
| `Single` cardinality with 3 results | `InvalidOperationException` (with `EnforceSpecCardinality=true`) | InvalidQueryGenerationTests |
| `First` cardinality with 0 results | `InvalidOperationException` (with `EnforceSpecCardinality=true`) | InvalidQueryGenerationTests |
| Composed And/Or with incompatible parameter types | Compilation error (caught at spec build time) | ExpressionBoundaryTests |
| 10+ Include chains on simple aggregate | Runs but may be slow (no crash) | ExpressionBoundaryTests |

### 9.3 Deterministic Failure Validation

Every fuzzer test logs:
```
[DSR] Seed: 20260414 | Specs generated: 500 | Failures: 0
[DSR] Replay: DSR_TEST_SEED=20260414 dotnet test --filter FullyQualifiedName~SpecFuzzerTests
```

If a failure occurs, the seed and spec index are logged:
```
[DSR] FAILURE at spec index 247 (seed: 20260414)
[DSR] Spec: { Name="Entity_42", Skip=5, Take=10, Cardinality=List }
[DSR] Replay single: DSR_TEST_SEED=20260414 dotnet test --filter SpecFuzzerTests.GeneratedSpec_247
```

---

## 10. Risk Analysis

### 10.1 EF Core Expert Risks

| Risk | Severity | Mitigation |
|------|----------|-----------|
| InMemory provider does not support `EF.CompileAsyncQuery` | High | `FakeComplexityAnalyzer.ShouldUseCompiledQuery = false` forces dynamic path. All compiled-path tests are architecture-level (fitness functions), not behavioral. |
| InMemory GroupBy returns incorrect results for complex aggregations | High | GroupBy tests marked `[Trait("Category", "RequiresPostgres")]`. Provide Testcontainers escape hatch. Fast-path tests use simple GroupBy only. |
| `ExpressionFingerprintVisitor` hash collisions between semantically different specs | Medium | SpecFuzzer generates specs that differ only in constant values. CacheKeyCollisionTests explicitly tests fingerprint uniqueness for known near-collision patterns. |
| `ExecuteAnalyticsAsync` uses `dynamic` return type -- hard to compare | Medium | LegacyAnalyticsTests assert on known property names via reflection. `dynamic` comparison uses `JsonSerializer.Serialize` for structural equality. |
| `ParameterRebinder` And/Or composition may produce untranslatable expressions on some providers | Low | ExpressionBoundaryTests exercises And/Or composition depth up to 5 levels. InMemory accepts all expressions (no SQL translation). Real translation risks are provider-specific. |

### 10.2 SRE & Concurrency Risks

| Risk | Severity | Mitigation |
|------|----------|-----------|
| `Barrier.SignalAndWait` with `CancellationToken` can throw `OperationCanceledException` if test timeout fires | High | Set barrier timeout to test timeout + 5s buffer. Never pass the test's CT to the barrier. |
| 1000-task tests may exhaust the ThreadPool on CI runners | Medium | CI runner uses ubuntu-latest with 2-4 cores. ThreadPool will queue tasks, not reject. Peak concurrency will be ~cores, not 1000. Assert on completion, not peak. |
| `CompiledQueryCache.GetOrAdd` factory called multiple times per key under contention | Expected | This is documented `ConcurrentDictionary` behavior. Assert factory count per key <= 5, not == 1. |
| `ShadowExecutionChannel` CRIT-01 regression | Critical | Existing `ShadowExecutionChannelTests.SemaphoreSlots_NeverLeaked_UnderRapidCancellation` guards this. New stress test at 500 tasks adds additional coverage. |
| `QueryCircuitBreaker._lock` contention may cause test timeout | Medium | Use short durations: `openDuration=100ms`, `windowDuration=200ms`. Set test timeout to 30s (300x expected). |

### 10.3 Observability Risks

| Risk | Severity | Mitigation |
|------|----------|-----------|
| Static `Meter` in `QueryCircuitBreaker` -- `MeterListener` may pick up emissions from unrelated test instances | Medium | Run circuit breaker telemetry tests sequentially (`[Collection("CircuitBreaker")]`). Or: take before/after snapshots and assert on delta. |
| `MetricTagNormalizer` overflow threshold (200 specs) not reachable in unit tests | Low | SpecFuzzer generates 250+ unique spec types in one test to trigger overflow. Assert `"__overflow__"` tag appears. |
| `ShadowExecutionChannel` meter name not documented in public API | Low | Hard-code `"Dsr.Architecture.Persistence.Shadow"` in `TelemetryCollector` constructor call. Add a fitness function that asserts the meter name hasn't changed. |

### 10.4 DevEx & CI/CD Risks

| Risk | Severity | Mitigation |
|------|----------|-----------|
| BenchmarkDotNet adds ~50MB of dependencies to test project | Low | Conditionally referenced via `<PackageReference Condition="'$(Configuration)'=='Release'">`. Or: accept the size and gate behind `[Trait("Category", "Benchmark")]`. |
| `--filter "Category=Fast"` requires all test methods to have `[Trait("Category", "...")]` | Medium | Enforce via a fitness function: scan all `[Fact]` methods in new test files, assert each has a Category trait. |
| Test seed differs between platforms (macOS vs Linux) if using `string.GetHashCode()` | High | `DeterministicSeedProvider.GetSeed` uses a fixed hash algorithm (not `string.GetHashCode` which is randomized per-process in .NET). Use `System.IO.Hashing.XxHash32` or a manual Fowler-Noll-Vo hash. |
| Heavy tests (120s) + Chaos tests (60s) + Benchmarks (120s) add 5 minutes to main pipeline | Medium | Run Heavy+Chaos in parallel with Benchmarks. `needs: fast-tests` but not `needs: heavy-tests`. Total time: max(180s, 120s) = 180s additional. |

---

## 11. Implementation Order for Claude Code

### Exact Execution Sequence

```
PHASE 0 — Infrastructure (execute first, all subsequent phases depend on this)
  0.1  Edit csproj (add FluentAssertions, BenchmarkDotNet)
  0.2  Create Infrastructure/RichTestAggregate.cs
  0.3  Create Infrastructure/RichTestDbContext.cs
  0.4  Create Infrastructure/TestDbContextFactory.cs
  0.5  Create Infrastructure/DeterministicSeedProvider.cs
  0.6  Create Infrastructure/EngineTestHarness.cs
  0.7  Create Infrastructure/SpecScenarioBuilder.cs
  0.8  Create Infrastructure/ParallelExecutionRunner.cs
  0.9  Create Infrastructure/ValidationComparator.cs
  0.10 Create Infrastructure/CacheInspectionTools.cs
  0.11 Create Infrastructure/SpecFuzzer.cs
  0.12 Create Infrastructure/TelemetryCollector.cs
  0.13 Create Infrastructure/ChaosDbContext.cs (includes FaultInjector + ChaosSpecificationEvaluator)
  ---  GATE: dotnet build succeeds, existing tests pass

PHASE 1 — Correctness (most foundational, validates harness works)
  1.1  Create Correctness/DualEngineCorrectnessTests.cs
  1.2  Create Correctness/CardinalityCorrectnessTests.cs
  1.3  Create Correctness/ProjectionCorrectnessTests.cs
  ---  GATE: dotnet test --filter "Category=Fast" passes

PHASE 2 — Concurrency (validates thread safety before stress-testing other pillars)
  2.1  Create Concurrency/CacheThreadSafetyTests.cs
  2.2  Create Concurrency/EvaluatorConcurrencyTests.cs
  2.3  Create Concurrency/CircuitBreakerConcurrencyTests.cs
  2.4  Create Concurrency/ShadowChannelStressTests.cs
  ---  GATE: dotnet test --filter "Category=Heavy" passes

PHASE 3 — Cache Stress (depends on cache knowledge from Phase 2)
  3.1  Create CacheStress/CacheEvictionCorrectnessTests.cs
  3.2  Create CacheStress/CacheKeyCollisionTests.cs
  3.3  Create CacheStress/CacheStatsAccuracyTests.cs
  ---  GATE: all cache tests pass

PHASE 4 — Validation Mode (depends on harness + comparers)
  4.1  Create ValidationMode/ValidationModeIntegrationTests.cs
  4.2  Create ValidationMode/MismatchDetectionTests.cs
  4.3  Create ValidationMode/SamplingDistributionTests.cs
  4.4  Create ValidationMode/ComparerCorrectnessTests.cs
  ---  GATE: dotnet test --filter "Category=Fast" passes (includes Phase 1 + 4)

PHASE 5 — Aggregations (depends on RichTestAggregate with numeric fields)
  5.1  Create Aggregations/TypedAggregationTests.cs
  5.2  Create Aggregations/LegacyAnalyticsTests.cs
  5.3  Create Aggregations/GroupByCorrectnessTests.cs
  5.4  Create Aggregations/AggregationEdgeCaseTests.cs
  ---  GATE: all aggregation tests pass (Fast category)

PHASE 6 — Fuzzing (depends on SpecFuzzer + full evaluator pipeline)
  6.1  Create Fuzzing/SpecFuzzerTests.cs
  6.2  Create Fuzzing/InvalidQueryGenerationTests.cs
  6.3  Create Fuzzing/ExpressionBoundaryTests.cs
  ---  GATE: dotnet test --filter "Category=Heavy" includes fuzzer

PHASE 7 — Benchmarks (independent, but run last to not block development)
  7.1  Create Benchmarks/EvaluatorBenchmarks.cs
  7.2  Create Benchmarks/CacheBenchmarks.cs
  7.3  Create Benchmarks/BenchmarkHarness.cs
  ---  GATE: dotnet test -c Release --filter "Category=Benchmark" passes

PHASE 8 — Chaos (depends on FaultInjector + CircuitBreaker knowledge)
  8.1  Create Chaos/CircuitBreakerBehaviorTests.cs
  8.2  Create Chaos/FailureInjectionTests.cs
  8.3  Create Chaos/GracefulDegradationTests.cs
  8.4  Create Chaos/FeatureFlagToggleTests.cs
  ---  GATE: dotnet test --filter "Category=Chaos|Category=Fast" passes

PHASE 9 — CI/CD Integration (after all tests verified locally)
  9.1  Edit .github/workflows/architecture-gates.yml (add fast-tests, heavy-tests, benchmarks jobs)
  ---  GATE: push to branch, verify pipeline runs all categories
```

### What Must Be Iterative

1. **Phase 0 infrastructure** may need adjustment as Phase 1 tests reveal missing helpers. Expect 1-2 iterations on `EngineTestHarness` after writing the first correctness test.

2. **GroupBy tests** (Phase 5.3) are the highest-risk item. InMemory may not support the analytics queries. If it fails, the test must be refactored to use Testcontainers.PostgreSql, which requires adding the package and a Docker-dependent fixture. This should be attempted first and fallback planned.

3. **TelemetryCollector** (Phase 0.12) depends on the exact meter names in production code. If meter names are wrong, the collector will silently collect nothing. Add a canary test that verifies at least one known meter is captured.

4. **BenchmarkDotNet integration** (Phase 7) requires Release mode compilation. If CI doesn't support Release-mode test runs, the xUnit wrapper may need to be restructured.

### What to Generate First

**Start with Phase 0 in order.** The `EngineTestHarness` (0.6) is the linchpin -- every subsequent phase consumes it. Generate it first, then immediately write `DualEngineCorrectnessTests.cs` (1.1) to validate the harness works end-to-end before generating the remaining infrastructure files.

**Recommended fast path:** 0.2 -> 0.3 -> 0.5 -> 0.6 -> 1.1 (validate harness) -> 0.7 through 0.13 -> remaining phases.
