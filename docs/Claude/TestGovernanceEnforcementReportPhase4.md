# Testing Governance — Phase 4 Hard Enforcement Report

**Date:** 2026-04-14  
**Author:** Claude (Principal Architect on duty)  
**Status:** Enforcement Active  
**Phase:** 4 — Hard Enforcement (Controlled)  
**Scope:** All test projects under `tests/`  
**Reference:** `docs/Claude/Testing-Governance-Plan.md` §8.4

---

## Executive Summary

Phase 4 activates hard enforcement for three fitness functions (FF-T01, FF-T06, FF-T07)
and provides a full static analysis of the test estate against all rules in CLAUDE.md §K.

**CI status after Phase 4 activation:**

| Fitness Function | Status | Violations |
|------------------|--------|-----------|
| FF-T01 — No public types in Infrastructure | **FAILING** | 34 |
| FF-T06 — Unique database per test | PASSING | 0 |
| FF-T07 — No static mutable fields | PASSING | 0 |
| FF-T08 — Skip requires issue ID | PASSING | 0 |
| FF-T09 — No Thread.Sleep | PASSING | 0 |
| FF-T10 — No DateTime.Now | PASSING | 0 |

**Total violations across all rules (static analysis):**

| Tier | Category | Violations | CI impact |
|------|----------|-----------|-----------|
| T0 | FF-T01 public types in Infrastructure | 34 | **Failing now** |
| T0 | K.2.8 empty catch blocks in test logic | 2 | Report-only |
| T1 | K.3.3 direct `new` service construction | 6 | Report-only |
| T1 | K.2.2 timing-dependent assertions (Task.Delay) | 5 | Report-only |
| T2 | K.4.2 missing `[Trait("Category")]` | ~162 methods | Advisory |
| T2 | K.2.7 raw Assert.* instead of FluentAssertions | 46 | Advisory |
| T2 | K.3.4 missing observability assertions in I/O tests | ~15 test classes | Advisory |
| — | Conformance gap (no Dapper test project) | known debt | Tracked |

---

## Test Suite Inventory

| Project | Tests | `[Trait]` usages | Categorized classes |
|---------|-------|-----------------|---------------------|
| Caching.Tests | 84 | 0 | 0 / 7 |
| Persistence.EntityFramework.Tests | 26 | 9 | 7 / 11 |
| Persistence.Mongo.Tests | 78 | 0 | 0 / 11 |
| **Total** | **188** | **9** | **7 / 29** |

---

## Part I — Tier 0 Violations (REJECT)

### V-01: Public Types in Test Infrastructure (FF-T01)
**Rule:** CLAUDE.md §K.2.3 | **Enforcing skill:** testing/harness  
**CI Status: FAILING — 34 violations**  
**Fix tier:** T0 · Mechanical · No judgment required

All types in `tests/*/Infrastructure/` must be `internal`. Public visibility creates
accidental contracts and enables cross-project imports that violate the structural rule
in §K.7 ("Test projects MUST NOT reference other test projects").

**EntityFramework.Tests/Infrastructure/ — 17 violations:**

| File | Line | Declaration |
|------|------|-------------|
| SqlServerTestFixture.cs | 15 | `public sealed class SqlServerTestFixture` |
| RepositoryFactory.cs | 11 | `public static class RepositoryFactory` |
| TestUnitOfWork.cs | 8 | `public sealed class TestUnitOfWork<TContext>` |
| TestDbContext.cs | 13 | `public class TestDbContext(...)` |
| DeterministicRandomTests.cs | 20 | `public sealed class DeterministicRandomTests` |
| TestEntities.cs | 10 | `public class TestAggregate` |
| TestEntities.cs | 23 | `public class TestProduct` |
| TestEntities.cs | 54 | `public sealed class TestProductBuilder` |
| TestEntities.cs | 105 | `public class TestSpecification` |
| TestEntities.cs | 133 | `public class TestAnalyticsSpec` |
| TestEntities.cs | 175 | `public class ProductByCategorySpec` |
| TestEntities.cs | 181 | `public class ProductByPriceRangeSpec` |
| TestEntities.cs | 187 | `public class ProductByPrioritySpec` |
| TestEntities.cs | 193 | `public class SingleProductByIdSpec` |
| TestEntities.cs | 202 | `public class PagedProductSpec` |
| TestEntities.cs | 211 | `public class AllProductsSpec` |
| TestEntities.cs | 219 | `public class FakeComplexityAnalyzer` |

**Mongo.Tests/Infrastructure/ — 17 violations:**

| File | Line | Declaration |
|------|------|-------------|
| MongoTestFixture.cs | 20 | `public sealed class MongoTestFixture` |
| RepositoryFactory.cs | 8 | `public static class RepositoryFactory` |
| TestMongoDbContext.cs | 7 | `public sealed class TestMongoDbContext` |
| TestEntities.cs | 13 | `public class TestOrder` |
| TestEntities.cs | 35 | `public class OrderByCustomerSpec` |
| TestEntities.cs | 41 | `public class OrderByStatusSpec` |
| TestEntities.cs | 50 | `public class OrderByPrioritySpec` |
| TestEntities.cs | 56 | `public class SingleOrderByIdSpec` |
| TestEntities.cs | 65 | `public class FirstOrderByStatusSpec` |
| TestEntities.cs | 75 | `public class MultipleMatchSingleSpec` |
| TestEntities.cs | 84 | `public class PagedOrderSpec` |
| TestEntities.cs | 93 | `public class AllOrdersSpec` |
| TestEntities.cs | 98 | `public class OrderCountSpec` |
| TestEntities.cs | 110 | `public class OrderSumByStatusSpec` |
| TestEntities.cs | 123 | `public class HavingWithoutGroupSpec` |
| TestEntities.cs | 137 | `public class AnalyticsSkipWithoutOrderSpec` |
| TestEntities.cs | 151 | `public class OrderTotalSumSpec` |

> **Note on DeterministicRandomTests.cs:** This is a test class (`[Fact]` methods) placed
> inside the `Infrastructure/` directory. It should be moved to a dedicated test folder
> (e.g., `Infrastructure/DeterministicRandomTests.cs` → `Unit/DeterministicRandomTests.cs`).
> The `public` violation must still be fixed regardless of location.

---

### V-02: Empty Catch Blocks in Test Logic (K.2.8)
**Rule:** CLAUDE.md §K.2.8 | **Enforcing skill:** testing/governance  
**CI Status:** Report-only (no fitness function yet)  
**Fix tier:** T0 · Requires assertion pattern change

K.2.8: *"No catch blocks that swallow exceptions. Every catch in test code must rethrow
or assert on the exception type explicitly."*

**2 violations in test methods** (the catch blocks hide expected outcomes rather than
asserting on them; they pass silently if the exception is NOT thrown):

```
ShadowExecutionChannelTests.cs:80
  catch (OperationCanceledException) { /* expected during shutdown */ }
  → Fix: Remove the try/catch. Let cancellation propagate, or restructure to
    use Task.WhenAny with a known cancellationToken to assert completion.

OptimisticConcurrencyTests.cs:50
  catch (ConcurrencyConflictException) { /* expected */ }
  → Fix: Replace with FluentAssertions:
    await act.Should().ThrowAsync<ConcurrencyConflictException>();
```

**1 fixture cleanup catch — EXEMPT:**

```
MongoTestFixture.cs:104
  catch { /* ignore cleanup errors */ }
  → Classification: EXEMPT. Best-effort cleanup in DisposeAsync is a legitimate
    pattern. Failing a test during teardown because a cleanup network call failed
    would produce misleading test outcomes. This catch is not in test logic.
```

---

## Part II — Tier 1 Violations (REJECT unless justified)

### V-03: Direct Production Service Construction (K.3.3)
**Rule:** CLAUDE.md §K.3.3 | **Enforcing skill:** testing/harness  
**CI Status:** Report-only  
**Fix tier:** T1 · Requires RepositoryFactory extension

K.3.3: *"No production service construction via `new`. Use DI, factories, or builders."*

**6 violations** — all in `Outbox*Tests.cs` and one in `CachedReadRepositoryTests.cs`:

```
Mongo.Tests/Outbox/OutboxAtomicityTests.cs:23
  var writeRepo = new MongoWriteRepository<TestMongoDbContext, ObjectId, TestOrder>(

Mongo.Tests/Outbox/OutboxAtomicityTests.cs:28
  var outboxRepo = new MongoOutboxRepository<TestMongoDbContext>(

Mongo.Tests/Outbox/OutboxAtomicityTests.cs:73  (duplicate pattern)
  var writeRepo = new MongoWriteRepository<TestMongoDbContext, ObjectId, TestOrder>(

Mongo.Tests/Outbox/OutboxAtomicityTests.cs:78  (duplicate pattern)
  var outboxRepo = new MongoOutboxRepository<TestMongoDbContext>(

Mongo.Tests/Outbox/OutboxLifecycleTests.cs:39
  var repo = new MongoOutboxRepository<TestMongoDbContext>(

Caching.Tests/Integration/CachedReadRepositoryTests.cs:169
  _decorator = new CachedReadRepositoryDecorator<Guid, TestAggregate>(
```

**Justification analysis:** The existing `RepositoryFactory` in Mongo.Tests does not
have an outbox-aware factory method. The outbox tests are creating repositories directly
because no factory variant exists yet.

**Fix:** Add `RepositoryFactory.CreateWithOutbox<TAggregate>()` to the Mongo
`RepositoryFactory` returning a tuple `(UoW, WriteRepo, OutboxRepo)`.

---

### V-04: Timing-Dependent Assertions (K.2.2)
**Rule:** CLAUDE.md §K.2.2 | **Enforcing skill:** testing/concurrency  
**CI Status:** Report-only  
**Fix tier:** T1 · Requires assertion pattern change

K.2.2: *"No timing-dependent assertions. Use TaskCompletionSource or FakeTimeProvider,
never Task.Delay + threshold."*

**5 bare Task.Delay(N) calls in test methods** (without CancellationToken, acting as
timing gates rather than structured waits):

```
ShadowExecutionChannelTests.cs:45   await Task.Delay(300);
ShadowExecutionChannelTests.cs:85   await Task.Delay(300);
ShadowExecutionChannelTests.cs:134  await Task.Delay(3000);
ShadowExecutionChannelTests.cs:162  await Task.Delay(500);
```

Plus 4 `Task.WhenAny(stopTask, Task.Delay(5000))` patterns used as timeout mechanisms
at lines 49, 89, 137, 165. These are better than raw sleeps but still use wall-clock
time as a correctness boundary.

> **Note:** `Task.Delay(1, ct)` and `Task.Delay(10, ct)` (with CancellationToken) are
> compliant and are not flagged.

**Fix:** Replace bare delays with structured waiting:

```csharp
// Before (timing-dependent):
await Task.Delay(300);
var completed = await Task.WhenAny(stopTask, Task.Delay(5000));

// After (structured):
var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
await stopTask.WaitAsync(cts.Token);
// Or: use TaskCompletionSource signaled by the system under test
```

---

## Part III — Tier 2 Violations (Advisory)

### V-05: Missing `[Trait("Category")]` on Test Classes (K.4.2)
**Rule:** CLAUDE.md §K.4.2 | **Enforcing skill:** testing/governance  
**CI Status:** Advisory — FF-T02 not yet implemented  
**Fix tier:** T2 · Mechanical · ~5 minutes per file

~162 test methods across 17 test files have no `[Trait("Category", "...")]` at the
class level. This blocks CI filtering by category and makes it impossible to run
only Integration tests, only Unit tests, etc.

**Files requiring `[Trait]` (by recommended category):**

| File | Recommended Category | Test Count |
|------|---------------------|-----------|
| Caching.Tests/Core/CoreTests.cs | `Unit` | 34 |
| Caching.Tests/Resilience/ResilienceTests.cs | `Unit` | 19 |
| Caching.Tests/Providers/MemoryCacheTests.cs | `Unit` | 12 |
| Caching.Tests/Integration/CachedReadRepositoryTests.cs | `Integration` | 12 |
| Caching.Tests/Distributed/DistributedIntegrationTests.cs | `Integration` | 7 |
| EF.Tests/SpecificationEvaluatorTests.cs | `Unit` | 10 |
| EF.Tests/Regression/CompiledQueryRegressionTests.cs | `Regression` | 6 |
| EF.Tests/Infrastructure/DeterministicRandomTests.cs | `Unit` | 10 |
| Mongo.Tests/DependencyInjection/ServiceRegistrationTests.cs | `Unit` | 9 |
| Mongo.Tests/Resilience/ResiliencePolicyTests.cs | `Unit` | 8 |
| Mongo.Tests/Queries/FilterTranslationTests.cs | `Integration` | 8 |
| Mongo.Tests/Queries/ScalarQueryTests.cs | `Integration` | 9 |
| Mongo.Tests/Queries/PipelineValidationTests.cs | `Integration` | 5 |
| Mongo.Tests/Transactions/TransactionTests.cs | `Integration` | 9 |
| Mongo.Tests/Integration/DataConsistencyTests.cs | `Integration` | 7 |
| Mongo.Tests/Concurrency/OptimisticConcurrencyTests.cs | `Integration` | 4 |
| Mongo.Tests/Outbox/OutboxAtomicityTests.cs | `Integration` | 3 |
| Mongo.Tests/Outbox/OutboxLifecycleTests.cs | `Integration` | 6 |
| Mongo.Tests/EdgeCases/EdgeCaseTests.cs | `Integration` | 10 |

> **Fix:** Add a single `[Trait("Category", "Unit")]` or `[Trait("Category", "Integration")]`
> attribute to each test class. This propagates to all `[Fact]`/`[Theory]` methods in the class.

---

### V-06: Raw Assert.* Instead of FluentAssertions (K.2.7)
**Rule:** CLAUDE.md §K.2.7 | **Enforcing skill:** testing/governance  
**CI Status:** Advisory  
**Fix tier:** T2 · Non-trivial for complex assertions

**46 raw `Assert.*` usages** outside of fitness functions. Fitness functions are exempt
because they use assertions as their enforcement mechanism (not domain validation).

**Files with raw Assert.* in test logic:**

| File | Count | Examples |
|------|-------|---------|
| Observability/ShadowExecutionChannelTests.cs | 8 | `Assert.True(completed == stopTask, ...)` |
| Observability/ShadowSpecificationExecutorTests.cs | 6 | `Assert.True(actualRate > 0.35, ...)` |
| SpecificationEvaluatorTests.cs | 10 | `Assert.Equal(3, result.Count)` |
| Regression/CompiledQueryRegressionTests.cs | 14 | `Assert.True(invoked)` |
| (Mongo tests — via `Assert.Equal`, etc.) | 8 | Various |

> Raw `Assert.True(condition)` produces `Expected: True, Actual: False` on failure —
> no context. FluentAssertions produces diagnostic messages like
> `Expected result to have 3 items, but found 1`.

**FluentAssertions equivalents:**

```csharp
// Before:
Assert.Equal(3, result.Count);
Assert.True(actualRate > 0.35, "Rate collapsed");
Assert.NotNull(executor);

// After:
result.Should().HaveCount(3);
actualRate.Should().BeGreaterThan(0.35, "sampling rate must not collapse");
executor.Should().NotBeNull();
```

---

### V-07: Missing Observability Assertions in I/O Tests (K.3.4)
**Rule:** CLAUDE.md §K.3.4 | **Enforcing skill:** testing/observability  
**CI Status:** Advisory — no fitness function yet  
**Fix tier:** T2 · Requires TestTelemetryCollector infrastructure

K.3.4: *"Tests for I/O-crossing code assert on emitted OpenTelemetry spans."*

**15 test classes** cover I/O-crossing repository operations (FilterTranslation,
ScalarQuery, Transactions, CachedReadRepository, etc.) without any span or metric
assertions. The Telemetry Collector pattern from Testing-Governance-Plan.md §5.5 is
not yet implemented in any test project.

> This is tracked as a T2 advisory. Adding the `TestTelemetryCollector` infrastructure
> is a prerequisite. Recommend addressing after V-01 is resolved.

---

### V-08: Conformance Gap — No Dapper Provider (K.2.11)
**Rule:** CLAUDE.md §K.2.11 | **Enforcing skill:** testing/persistence  
**CI Status:** Known debt  
**Fix tier:** T2 (prerequisite: Dapper at beta quality)

K.2.11: *"Conformance test suites cover all three providers."*

No `Dsr.Architecture.Infrastructure.Persistence.Dapper.Tests` project exists.
This is acknowledged in CLAUDE.md Known Architectural Debt:
*"Dapper provider at alpha quality (parity gap)."*

> Cross-provider conformance for EF↔Mongo exists in spirit but not as a
> formal conformance suite. A shared `IConformanceSuite<TProvider>` abstract
> class would enable systematic parity enforcement. Tracked in ARCHITECTURE_BACKLOG.

---

## Part IV — Clean Areas (No Violations)

These rules are fully compliant in the current test estate:

| Rule | Status | Evidence |
|------|--------|---------|
| FF-T06 Unique DB per test | ✓ Clean | All `UseInMemoryDatabase` calls use `$"test_{Guid.NewGuid():N}"` variable |
| FF-T07 No static mutable fields | ✓ Clean | All `static` fields in test code are `readonly` or methods |
| FF-T08 Skip requires issue ID | ✓ Clean | No `[Fact(Skip)]` or `[Theory(Skip)]` in the codebase |
| FF-T09 No Thread.Sleep | ✓ Clean | Zero `Thread.Sleep` calls in any test file |
| FF-T10 No DateTime.Now | ✓ Clean | Zero `DateTime.Now/UtcNow` in any test file |
| FF-T04 Project dependency direction | ✓ Clean | No `src/` → `tests/` references; no cross-test-project references |
| IAsyncLifetime on I/O fixtures | ✓ Clean | Both `SqlServerTestFixture` and `MongoTestFixture` implement correctly |
| Unique DB in Mongo (CreateUniqueDatabase) | ✓ Clean | All Mongo tests use `_fixture.CreateUniqueDatabase()` |
| K.5.3 No Environment.SetEnvironmentVariable | ✓ Clean | Zero occurrences |
| Task.Delay with CancellationToken | ✓ Clean | Fixture wait-loops use `Task.Delay(N, ct)` correctly |

---

## Part V — Prioritized Fix Plan

### Increment 1 — Unblock CI (Est: 2–3 hours)

**Goal:** Restore green CI. FF-T01 is failing now.

**Action:** Change `public` → `internal` on all 34 type declarations across
`Infrastructure/` directories in both EF and Mongo test projects.

All 34 changes are mechanical — no logic changes, no API surface changes.
xUnit resolves fixtures, factories, and test entities within the same assembly
via `InternalsVisibleTo` if needed, though in practice it is not needed since
these types are only used within their own test assembly.

```
Files: SqlServerTestFixture.cs, MongoTestFixture.cs, RepositoryFactory.cs (×2),
       TestDbContext.cs, TestUnitOfWork.cs, TestMongoDbContext.cs,
       TestEntities.cs (×2), DeterministicRandomTests.cs (also move out of Infrastructure/)
```

**Acceptance:** FF-T01 passes. CI is green.

---

### Increment 2 — Fix Tier 0 Logic Violations (Est: 1 hour)

**Goal:** Eliminate silent test failures (K.2.8).

**Action 1 — `ShadowExecutionChannelTests.cs:80`:**
Restructure the shutdown test to not swallow `OperationCanceledException`.
Either let cancellation propagate (if the test asserts on task completion),
or restructure using `Task.WhenAny` to explicitly observe the cancellation outcome.

**Action 2 — `OptimisticConcurrencyTests.cs:50`:**
Replace `catch (ConcurrencyConflictException) { }` with:
```csharp
await act.Should().ThrowAsync<ConcurrencyConflictException>();
```

**Acceptance:** No empty catch blocks in test logic.

---

### Increment 3 — Extend RepositoryFactory for Outbox (Est: 2 hours)

**Goal:** Eliminate direct `new` construction in Outbox tests (K.3.3 / V-03).

**Action:** Add to `Mongo.Tests/Infrastructure/RepositoryFactory.cs`:
```csharp
internal static (
    TestUnitOfWork UoW,
    MongoWriteRepository<...> WriteRepo,
    MongoOutboxRepository<...> OutboxRepo
) CreateWithOutbox<TAggregate>(MongoTestFixture fixture)
```

Then refactor `OutboxAtomicityTests` and `OutboxLifecycleTests` to use the factory.

**Acceptance:** Zero direct `new MongoWriteRepository<>` / `new MongoOutboxRepository<>` in test methods.

---

### Increment 4 — Fix Timing-Dependent Assertions (Est: 3–4 hours)

**Goal:** Eliminate flakiness risk in `ShadowExecutionChannelTests`.

**Action:** Replace bare `Task.Delay(N)` timing gates with structured awaiting.
The shadow channel tests need to await actual signals from the channel (e.g., 
completion of enqueued work) rather than sleeping for a fixed duration.

Recommended pattern for the 5 violations:
- Use `channel.WaitForCompletionAsync(CancellationToken)` if available, or
- Use `TaskCompletionSource` wired to channel completion callbacks
- Replace `Task.WhenAny(stopTask, Task.Delay(5000))` with
  `stopTask.WaitAsync(TimeSpan.FromSeconds(5))` — same semantics, structured timeout

**Acceptance:** No `Task.Delay(N)` without CancellationToken in ShadowExecutionChannelTests.

---

### Increment 5 — Add `[Trait("Category")]` to All Test Classes (Est: 2 hours)

**Goal:** Enable CI filtering; satisfy FF-T02 when it is promoted to enforcement.

**Action:** Add one `[Trait("Category", "...")]` attribute per class to the 17 files
listed in V-05. The category assignment table is in Part III.

This is purely additive — zero behavior change, zero risk.

**Acceptance:** Every `[Fact]` and `[Theory]` method is reachable by `--filter Category=Unit`
or `--filter Category=Integration`.

---

### Increment 6 — Migrate Raw Assert to FluentAssertions (Est: 4–6 hours)

**Goal:** Eliminate diagnostic blindspot from raw `Assert.*` (K.2.7).

**Scope:** 46 raw assertions in non-fitness-function test files.
Fitness functions retain `Assert.Fail` as an enforcement mechanism (exempt).

**Action:** Migrate file-by-file. Priority order:
1. `SpecificationEvaluatorTests.cs` — 10 violations, simple `Assert.Equal` patterns
2. `Regression/CompiledQueryRegressionTests.cs` — 14 violations, some require careful translation
3. `Observability/ShadowExecutionChannelTests.cs` — 8 violations, timing-sensitive assertions
4. `Observability/ShadowSpecificationExecutorTests.cs` — 6 violations

**Acceptance:** Zero `Assert.Equal/Assert.True/Assert.False` outside FitnessFunction classes.

---

### Increment 7 — Observability Assertions (Deferred)

**Goal:** Satisfy K.3.4 — I/O tests assert on spans.

**Prerequisites:** `TestTelemetryCollector` infrastructure added to both EF and Mongo
`Infrastructure/` directories (Testing-Governance-Plan §5.5).

**Scope:** ~15 test classes covering repository I/O operations.

This increment is deferred until Increments 1–5 are complete. The `TestTelemetryCollector`
pattern must be established first and is a non-trivial addition.

---

## Part VI — Effort Summary

| Increment | Description | Hours | Tier | Risk |
|-----------|-------------|-------|------|------|
| 1 | `public` → `internal` on 34 types | 2–3 | T0 | Low (mechanical) |
| 2 | Fix 2 empty catch blocks | 1 | T0 | Low |
| 3 | RepositoryFactory outbox variant | 2 | T1 | Low |
| 4 | Task.Delay → structured waits | 3–4 | T1 | Medium |
| 5 | Add `[Trait]` to 17 files | 2 | T2 | Zero |
| 6 | Assert → FluentAssertions (46) | 4–6 | T2 | Low |
| 7 | TestTelemetryCollector + span assertions | 8–12 | T2 | Medium |
| **Total** | | **22–30 h** | | |

---

## Part VII — Migration Principles

These principles govern how violations are addressed to avoid a big-bang refactor:

1. **Increments are independent.** Each increment can be merged separately.
   No increment depends on another being merged first (except Increment 7 → Increment 5).

2. **Fitness functions gate progress.** FF-T01 is the only hard gate today.
   As increments complete, additional fitness functions will be promoted from
   report-only to enforcement (FF-T02 after Increment 5; catch-block FF after Increment 2).

3. **Existing tests are grandfathered for new fitness functions** (per §K.1 Adoption Mode).
   Newly written or modified tests are subject to full enforcement immediately.

4. **Caching.Tests has zero `[Trait]` and no `Infrastructure/` directory.** The lack
   of an `Infrastructure/` directory means FF-T01 does not scan it, but V-05 (Trait)
   and V-03 (direct construction) apply. The missing directory is not a violation
   itself — Caching tests may use inline setup legitimately for unit-level tests.

5. **No new `public` types in `Infrastructure/`.** Any new Infrastructure type added
   while Increment 1 is in progress must be `internal`. FF-T01 will catch regressions
   immediately.

---

## Appendix — Fitness Function Activation Schedule

| Fitness Function | Current State | Activate After |
|------------------|---------------|---------------|
| FF-T01 | **Hard enforcement** | Already active |
| FF-T06 | Hard enforcement | Already active |
| FF-T07 | Hard enforcement | Already active |
| FF-T08 | Hard enforcement | Already active |
| FF-T09 | Hard enforcement | Already active |
| FF-T10 | Hard enforcement | Already active |
| FF-T02 (Trait categories) | Not implemented | Increment 5 |
| FF-T03 (No direct new construction) | Not implemented | Increment 3 |
| FF-T04 (Project dependency direction) | Not implemented | No violations; implement proactively |
| FF-T05 (No EF InMemory in integration) | Not implemented | No violations; implement proactively |
| Catch-block scanner | Not implemented | Increment 2 |

---

*Report generated by static analysis of `tests/` at commit HEAD on 2026-04-14.*  
*Fitness function results reflect build output of `dotnet test --filter Category=FitnessFunction`.*
