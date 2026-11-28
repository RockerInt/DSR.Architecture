# Testing Governance Subsystem — Design Plan

**Date:** 2026-04-14
**Author:** Claude (Principal Architect on duty)
**Status:** Proposed
**Scope:** Extension to CLAUDE.md Sections A-J, new testing concern area in
skill system, cross-module enforcement

---

## Table of Contents

1. [Governance Integration Plan](#1-governance-integration-plan)
2. [CLAUDE.md Section K — Testing Subsystem](#2-claudemd-section-k--testing-subsystem)
3. [Module-Specific Extensions](#3-module-specific-extensions)
4. [Testing Skills](#4-testing-skills)
5. [Cross-Cutting Testing Patterns](#5-cross-cutting-testing-patterns)
6. [Governance Enforcement Extension](#6-governance-enforcement-extension)
7. [Risk & Conflict Analysis](#7-risk--conflict-analysis)
8. [Evolution Strategy](#8-evolution-strategy)

---

## 1. Governance Integration Plan

### 1.1 Placement in CLAUDE.md

The Testing Subsystem is added as **Section K** — the natural successor to
Section J (Skill System & Conflict Resolution). It does NOT redefine Sections
A-J. It extends them.

**Rationale:** Testing governance is a cross-cutting concern that spans all
existing sections. It needs its own section because:

- Testing invariants are enforceable rules, not just guidelines.
- Testing spans all modules (Domain, Application, all three providers, Cache,
  EDA) and requires module-specific adaptations.
- The existing `test-contract-enforcer` skill covers only "do tests exist?"
  Testing governance covers "are tests correct, isolated, deterministic, and
  structurally sound?"

### 1.2 Cross-References to Existing Sections

Section K references but does NOT duplicate:

| Existing Section | How K References It |
|------------------|---------------------|
| **C. Cardinal Rules** | K enforces all 5 cardinal rules through test design constraints. E.g., Rule 4 (cross-provider parity) → conformance test suites must run against all providers. |
| **D. Priority Order** | Test governance decisions follow the same priority: correctness > compatibility > consistency > performance > AI usability > ergonomics. |
| **D.1 Enforcement Model** | K extends the Tier 0 / Tier 1 / Tier 2 model with testing-specific invariants. It does NOT redefine the tiers. |
| **E.4 DDD Boundaries** | Domain test rules enforce aggregate purity and validation infrastructure usage. |
| **E.5 CQRS Separation** | Test rules ensure commands and queries are tested in isolation with correct boundaries. |
| **E.6 Specification Pattern** | Specification test rules require expression translation coverage. |
| **F. Forbidden Patterns** | Testing extends F with test-specific forbidden patterns (see K.4). |
| **J. Skill System** | New `testing` concern area (8 skills) added to skill inventory. Execution order defined. |

### 1.3 Interaction with Enforcement Model (Section D.1)

Testing invariants map to the existing enforcement model:

- **Tier 0 (Absolute):** Deterministic execution, test isolation, no silent
  failures, persistence correctness boundaries, distributed correctness.
  Violations produce REJECT.
- **Tier 1 (Strong):** Test harness architecture, observability validation,
  performance awareness, boundary testing. Violations produce REJECT unless
  justified.
- **Tier 2 (Advisory):** Naming, organization, grouping. Violations produce
  PROPOSE. Non-blocking.

### 1.4 Interaction with Skills System (Section J)

New `testing` concern area adds 8 skills to the existing 23 (total: 31).

**Execution order:** Testing skills run in the **third tier** alongside
`persistence/*`, `performance/*`, `distributed-systems/*`, `observability/*`,
and `ai-usability/*`. They validate test quality after governance and
architecture skills have evaluated the production change.

**Veto power:** Conditional veto (Tier 0/1). Testing skills can REJECT
test code that violates invariants but do NOT veto production code directly.
Production code vetoes remain with `governance/*` and `api-contract/*`.

**Relationship to `test-contract-enforcer`:** `test-contract-enforcer`
remains in `governance/` unchanged. It answers: "Do tests exist for this
change?" The new `testing/*` skills answer: "Are those tests correct,
isolated, deterministic, and structurally sound?" These are complementary,
not overlapping.

### 1.5 Potential Conflicts — Identified and Resolved

| Conflict | Resolution |
|----------|------------|
| `testing/concurrency` vs `governance/concurrency-safety` | **Scope separation.** `concurrency-safety` validates production async discipline. `testing/concurrency` validates test execution isolation. Different targets, no overlap. |
| `testing/cache` vs `performance/cache-correctness` | **Scope separation.** `cache-correctness` validates production cache behavior (L1/L2 sync, versioning). `testing/cache` validates cache test infrastructure (fake clocks, controlled eviction). Different targets. |
| `testing/observability` vs `observability/observability-standards` | **Complementary.** `observability-standards` validates production spans/metrics exist. `testing/observability` validates that tests assert on those spans/metrics. One produces the requirement, the other verifies enforcement. |
| `testing/eda` vs `distributed-systems/event-contract-stability` + `failure-mode-validator` | **Complementary.** Existing skills validate production event code. `testing/eda` validates that tests cover idempotency, retry semantics, and ordering assumptions. |
| `testing/persistence` vs `governance/test-contract-enforcer` | **Complementary.** `test-contract-enforcer` requires tests to exist and use Testcontainers. `testing/persistence` governs how those tests are structured: unique databases, transaction isolation, provider-specific assertions. |
| `testing/governance` vs `governance/over-engineering-guard` | **Scope separation.** `over-engineering-guard` prevents abstraction bloat in production code. `testing/governance` prevents test infrastructure bloat: no public test helpers, no over-abstracted base classes in test projects. Same philosophy, different targets. |

**No unresolvable conflicts were found.**

---

## 2. CLAUDE.md Section K — Testing Subsystem

> This section contains ONLY the new content to be added to CLAUDE.md.
> It extends existing tiers; it does not redefine them.

---

### K. Testing Subsystem

Testing governance ensures that the test estate is as architecturally sound
as the production code. A test suite that is flaky, non-deterministic, or
structurally coupled to implementation details is worse than no tests — it
creates false confidence.

Testing invariants extend the Tier 0 / Tier 1 / Tier 2 model from Section
D.1. They do not redefine those tiers.

---

#### K.1 Tier 0 — Testing Invariants (EXTENDS D.1 Tier 0)

These are inviolable. A test that violates any of them is rejected.

##### K.1.1 Deterministic Execution

1. **All test randomness originates from a seeded source.** `Random()`,
   `Guid.NewGuid()`, `DateTime.Now`, `DateTimeOffset.UtcNow` are FORBIDDEN
   in test logic. Use `TimeProvider`, seeded `Random`, or deterministic
   factories. The seed MUST be logged on failure.

2. **No timing-dependent assertions.** `Task.Delay` + threshold comparison
   is not a valid assertion. Use `TaskCompletionSource`, manual signals, or
   `FakeTimeProvider`. A test that passes at 99% and fails at 1% is a broken
   test.

3. **Test ordering independence.** Every test must pass when run alone, in
   any order, and in parallel. xUnit `[Collection]` serialization is
   permitted only for tests sharing a single Testcontainers instance, with
   explicit justification.

##### K.1.2 Isolation of Shared State

4. **No shared mutable state between test methods.** Each test owns its
   state exclusively. Shared fixtures (`IClassFixture`, `ICollectionFixture`)
   provide read-only infrastructure (connection strings, container references),
   never mutable domain state.

5. **Unique database per test method** for persistence tests. The Mongo test
   infrastructure pattern (`CreateUniqueDatabase()`) is the canonical
   approach. EF tests use unique `InMemoryDatabase` names (for unit tests
   only — integration tests use Testcontainers per K.1.5). Dapper tests use
   unique schema or database per test.

6. **No static mutable fields in test classes.** Static fields in test
   classes are limited to immutable constants and shared fixture references.

##### K.1.3 No Silent Failures

7. **All test assertions use FluentAssertions.** Raw `Assert.True(condition)`
   without a message is FORBIDDEN. FluentAssertions produces diagnostic
   failure messages; raw assertions produce `Expected: True, Actual: False`.

8. **No empty catch blocks in tests.** Swallowing exceptions in tests is a
   correctness bug. If an exception is the expected outcome, assert on it
   explicitly: `act.Should().ThrowAsync<SpecificException>()`.

9. **No `[Fact(Skip = "...")]` without a tracking issue.** Skipped tests
   accumulate silently. Every skip requires a linked issue ID.

##### K.1.4 Persistence Correctness Boundaries

10. **Integration tests for persistence use Testcontainers exclusively.**
    EF `InMemoryDatabase` is permitted ONLY for unit-testing non-persistence
    logic (e.g., specification evaluator unit tests). Any test asserting on
    persistence behavior (transactions, concurrency, query translation) MUST
    use Testcontainers against the real provider.

11. **Conformance test suites cover all three providers.** A conformance
    test that exists for EF but not Mongo or Dapper is a parity gap (per
    Cardinal Rule 4). The test itself may use `[Theory]` with provider
    factories or separate test classes per provider.

12. **Transaction tests assert on commit AND rollback paths.** A transaction
    test that only tests the happy path is incomplete. Rollback on failure,
    partial failure, and concurrent modification must be covered.

##### K.1.5 Distributed System Correctness

13. **Idempotency tests deliver the same event at least twice** and assert
    that state is identical after both deliveries. Single-delivery tests do
    not prove idempotency.

14. **Retry tests exercise the full retry chain**, including backoff
    behavior, with deterministic failure injection. Tests that skip the
    retry mechanism by mocking the call site do not validate retry safety.

15. **Eventual consistency tests use explicit convergence assertions** with
    bounded timeout and polling interval, never `Task.Delay(N)` + single
    check. Pattern: poll with predicate until true or timeout, fail with
    diagnostic message on timeout.

---

#### K.2 Tier 1 — Testing Guidelines (EXTENDS D.1 Tier 1)

Violations are rejected by default but may be accepted with explicit
justification.

##### K.2.1 Test Harness Architecture

16. **Test infrastructure lives in `Infrastructure/` within each test
    project.** Fixtures, factories, builders, and shared helpers are
    co-located, not scattered across test files.

17. **Test factories produce complete, valid aggregates.** Factory methods
    like `TestOrder.Create(...)` return aggregates in a valid domain state.
    Tests that need invalid state must explicitly mutate after creation,
    documenting why.

18. **No production service construction via `new`.** Tests use DI
    containers, factory methods, or builder patterns to construct production
    types. Direct `new ProductionService(dep1, dep2, dep3)` is fragile and
    breaks when constructors evolve.

##### K.2.2 Observability Validation

19. **Tests for I/O-crossing code assert on emitted spans.** Use an
    in-memory `ActivityListener` to capture spans and assert on: span name
    (follows `dsr.{component}.{operation}`), required tags, error recording
    on failure paths.

20. **Tests for metrics-emitting code assert on metric values.** Use
    `InMemoryExporter` or equivalent to capture and assert on metric names,
    tag sets, and value ranges.

##### K.2.3 Performance Awareness

21. **Performance-sensitive tests include BenchmarkDotNet baselines** in
    the PR description. Claude requires evidence, not promises.
    (Delegates to `hot-path-optimizer` per existing `test-contract-enforcer`
    rule 4.)

22. **No unbounded data generation in tests.** Test data factories MUST have
    explicit size limits. A test that generates 10,000 items to test a filter
    is a resource hog, not a thorough test.

##### K.2.4 AI-Safety Testing

23. **Property-based tests for domain invariants.** Domain aggregates with
    complex validation rules SHOULD have property-based tests (e.g.,
    FsCheck, Hedgehog, or manual shrinking) that generate random valid and
    invalid inputs and verify invariants hold.

24. **Specification fuzz tests for expression translation.** Specs composed
    with `And`/`Or` over generated predicates SHOULD be round-trip tested
    against all providers to catch translation edge cases.

25. **Boundary value tests for all numeric and string constraints.**
    Min, max, empty, null, whitespace, Unicode, and max-length inputs SHOULD
    be covered for public API entry points.

---

#### K.3 Tier 2 — Flexible Practices (EXTENDS D.1 Tier 2)

Non-blocking. PROPOSE improvements. Never REJECT.

##### K.3.1 Naming

26. **Test method naming convention:**
    `{Method}_Should{ExpectedBehavior}_When{Condition}` or
    `{Method}_{Scenario}_{ExpectedResult}`. Both are acceptable. Consistency
    within a test class is required; consistency across the project is
    advised but not enforced.

##### K.3.2 Organization

27. **Test files mirror production structure** where practical. Tests for
    `Transactions/MongoUnitOfWork.cs` live in `Transactions/TransactionTests.cs`.
    Deviation is acceptable for cross-cutting tests (fitness functions,
    conformance suites).

28. **Test categories use `[Trait("Category", "...")]`** for filtering.
    Recommended categories: `Unit`, `Integration`, `FitnessFunction`,
    `Conformance`, `Performance`, `Regression`.

##### K.3.3 Grouping

29. **Related tests group under nested classes or regions** within a test
    file when the file exceeds 200 lines. This is advisory — not enforced.

---

#### K.4 Testing-Specific Forbidden Patterns (EXTENDS Section F)

These extend Section F. They apply to test code only.

1. **No `Thread.Sleep` in tests.** Use `Task.Delay` with `CancellationToken`
   or `FakeTimeProvider.Advance()`.
2. **No `DateTime.Now` or `DateTimeOffset.UtcNow` in tests.** Use
   `TimeProvider` abstraction.
3. **No `Environment.SetEnvironmentVariable` in tests.** Side-effects leak
   across parallel tests.
4. **No `File.Write`/`File.Read` to temp paths without cleanup.** Use
   `IDisposable` wrappers or `TempDirectory` patterns.
5. **No hardcoded connection strings in test code.** Connection strings come
   from fixtures or environment.
6. **No `Task.Run` wrapping synchronous test setup.** If setup is sync,
   keep it sync.

---

#### K.5 Testing Skill Area (EXTENDS Section J)

New concern area `testing` with 8 skills. See Section 4 of this plan for
full skill definitions.

**Updated Skill Inventory (extends J table):**

| Area | Count | Skills |
|------|-------|--------|
| testing | 8 | harness, concurrency, cache, persistence, eda, ai-safety, observability, governance |

**Updated Total:** 31 skills across 10 concern areas.

**Execution Order (extends J):** Testing skills run in tier 3 (validation),
alongside `persistence/*`, `performance/*`, etc.

**Veto Hierarchy (extends J Step 3):**

| Layer | Power |
|-------|-------|
| testing/* | Conditional veto (on test code) |

Testing skills can REJECT test code. They do NOT veto production code.
Production vetoes remain with `governance/*` and `api-contract/*`.

---

#### K.6 Tier 0 Enforcement Mapping (EXTENDS D.1 Mapping)

| Invariant | Enforcing Skill |
|-----------|----------------|
| Deterministic execution | `testing/concurrency` |
| Test isolation | `testing/concurrency` |
| No silent failures | `testing/governance` |
| Persistence correctness | `testing/persistence` |
| Distributed correctness | `testing/eda` |
| Testcontainers mandate | `governance/test-contract-enforcer` (existing) |
| Conformance parity | `governance/test-contract-enforcer` (existing) |
| Test harness integrity | `testing/harness` |
| Cache test correctness | `testing/cache` |
| Observability assertions | `testing/observability` |
| AI-safety coverage | `testing/ai-safety` |

---

## 3. Module-Specific Extensions

Each module has testing rules that adapt the general invariants from Section
K to module-specific concerns. These are enforced by the corresponding
testing skill(s).

---

### 3.1 Domain

**Enforced by:** `testing/ai-safety`, `testing/governance`

**Principles:** Pure, deterministic, side-effect free.

| Rule | Tier | Rationale |
|------|------|-----------|
| Domain tests have ZERO I/O dependencies. No database, no HTTP, no filesystem, no timers. | T0 | Domain layer is pure by definition (Section E.4). I/O in domain tests means the test is testing the wrong layer. |
| Domain tests use the real `ValidationCollector`. No mocking of domain validation infrastructure. | T0 | Existing rule from `test-contract-enforcer`, reinforced here. Mocking validation hides domain bugs. |
| Aggregate factory methods are tested with valid AND invalid inputs. | T1 | Factory methods are the domain's public API. Missing invalid-input coverage is a validation gap. |
| Property-based testing is ENCOURAGED for aggregates with >3 validation rules. | T1 | Complex validation logic has combinatorial edge cases that example-based tests miss. |
| Domain event emission is asserted via `aggregate.DomainEvents` collection. | T1 | Events are behavioral contracts. Tests that don't assert on events miss half the aggregate's purpose. |
| Value objects are tested for equality, hash code, and serialization round-trip. | T2 | Value object semantics are subtle. Equality bugs are silent and propagate. |

**Anti-Patterns:**
- Mocking `Validator.Against` in domain tests.
- Testing domain logic through the application layer (over-integration).
- Asserting on internal state instead of behavioral outcomes.

---

### 3.2 Application

**Enforced by:** `testing/governance`, `testing/harness`

**Principles:** Orchestration correctness, boundary mocking rules.

| Rule | Tier | Rationale |
|------|------|-----------|
| Application tests mock persistence boundaries (`IReadRepository`, `IWriteRepository`) but NOT domain logic. | T0 | Application layer tests validate orchestration. Mocking domain logic hides domain bugs. Mocking persistence is correct — it's an I/O boundary. |
| Command handler tests verify `TransactionBehavior` integration, not direct `SaveChangesAsync`. | T0 | Per Section E.5, commands go through `TransactionBehavior`. Tests that call `SaveChangesAsync` directly test the wrong contract. |
| Query handler tests assert they NEVER trigger writes. | T0 | Per `concurrency-safety` rule 9. A query that writes is a correctness bug. Tests must assert on this constraint. |
| Pipeline behavior tests verify behavior chain ordering. | T1 | Behavior ordering is a runtime correctness concern. Validation before Transaction before Logging is not accidental. |
| MediatR handler registration tests exist for every command/query. | T2 | Catches DI registration gaps before runtime. Advisory because the framework doesn't mandate this pattern. |

**Boundary Mocking Rules:**

```
MOCK:
  - IReadRepository<TId, TAggregate>
  - IWriteRepository<TId, TAggregate>
  - IUnitOfWork
  - External service interfaces (IEmailSender, etc.)

DO NOT MOCK:
  - Domain aggregates
  - Value objects
  - Specifications
  - ValidationCollector
  - Result<T>
```

**Anti-Patterns:**
- Mocking `Result<T>` — use real `Result.Ok()` / `Result.Error()`.
- Testing command handlers without the pipeline (bypasses behaviors).
- Asserting on mock call counts instead of domain outcomes.

---

### 3.3 Specifications

**Enforced by:** `testing/persistence`, `testing/ai-safety`

**Principles:** Expression validity, translation safety.

| Rule | Tier | Rationale |
|------|------|-----------|
| Every specification has a round-trip translation test against all providers. | T0 | Per `expression-translation-safety` rule 4. A spec that works in-memory but fails in SQL is a silent bug. |
| Composed specifications (`And`/`Or`) have translation tests for every composition depth used in production. | T0 | `ParameterRebinder` composition is the highest-risk code in the spec system. Untested composition depths are silent failures waiting to happen. |
| Specifications with `Skip`/`Take` are tested with empty results, single results, and boundary values. | T1 | Pagination edge cases (empty page, last page, page beyond data) are common bugs. |
| Specification predicate closures capture only immutable values. | T0 | Closures over mutable state produce non-deterministic queries. This is enforced statically by `expression-translation-safety` and validated by tests. |

**Required Test Patterns:**

```
Spec round-trip:
1. Create spec with known criteria
2. Seed database with matching and non-matching data
3. Execute via IReadRepository against each provider
4. Assert identical result sets across all providers
```

```
Spec composition:
1. Create Spec A (filters by field X)
2. Create Spec B (filters by field Y)
3. Compose: A.And(B), A.Or(B)
4. Execute against each provider
5. Assert results match manual predicate evaluation
```

**Anti-Patterns:**
- Testing specs against in-memory collections only (hides translation bugs).
- Testing only the predicate lambda, not the full `ISpecification` contract.
- Hardcoding expected result counts instead of asserting on data properties.

---

### 3.4 Cache

**Enforced by:** `testing/cache`

**Principles:** Concurrency correctness, eviction and memory safety.

| Rule | Tier | Rationale |
|------|------|-----------|
| Cache tests use `FakeTimeProvider` for TTL assertions. | T0 | Real clocks are non-deterministic. A test that sleeps to test TTL is flaky by design. |
| L1/L2 sync tests assert on atomicity from the consumer perspective. | T0 | Per `cache-correctness` rule 1. A consumer must never observe a partial cache state. |
| Cache invalidation tests deliver duplicate messages and assert idempotency. | T0 | Per `cache-correctness` rule 3. Distributed invalidation may duplicate. |
| No cache writes in command-side test paths. | T0 | Per `cache-correctness` rule 4. Cache is read-side only. |
| Eviction tests verify that evicted entries trigger refresh on next access. | T1 | Eviction correctness is a common cache bug. |
| Stampede tests simulate concurrent cache misses and assert factory executes at most N times. | T1 | Known gap in current cache (per `cache-correctness` Known Gaps). Tests should document expected behavior even if stampede protection is not yet implemented. |

**Required Test Infrastructure:**

- `FakeTimeProvider` — deterministic time control for TTL.
- `FakeCacheService` — controlled cache backend for unit tests.
- `InMemory L2 backend` — for testing multi-layer behavior without Redis.

**Anti-Patterns:**
- Using `Thread.Sleep` to test TTL expiration.
- Testing cache behavior without testing invalidation.
- Testing L1 and L2 independently without testing their interaction.

---

### 3.5 EF Core

**Enforced by:** `testing/persistence`

**Principles:** Query translation constraints, real provider testing.

| Rule | Tier | Rationale |
|------|------|-----------|
| Integration tests use Testcontainers with SQL Server (or PostgreSQL). `InMemoryDatabase` is forbidden for integration tests. | T0 | Existing mandate from `test-contract-enforcer`. EF InMemory hides query translation bugs, transaction semantics, and concurrency behavior. |
| Each test gets a unique database name or schema. | T0 | Prevents cross-test pollution. Pattern: `Guid.NewGuid()` as database name suffix. |
| Compiled query regression tests assert on cache stability (fingerprint version, thread safety). | T0 | Per existing fitness functions FF-063. Compiled query cache instability causes performance regressions. |
| Query plan fitness functions enforce structural budgets (code size, reflection elimination). | T1 | Per existing fitness functions FF-001, FF-020, FF-021. |
| Shadow execution tests verify canary/shadow mode parity. | T1 | Shadow mode is a migration safety mechanism. Tests must verify that shadow and primary paths produce equivalent results. |
| Change tracker tests assert on EntityState transitions for create/update/delete. | T2 | Change tracker semantics are subtle and provider-specific. |

**EF InMemory Permitted Scope (exhaustive):**

EF `InMemoryDatabase` is permitted ONLY for:
- Specification evaluator unit tests (testing evaluator logic, not provider
  translation).
- Fitness function structural tests (testing code shape, not runtime
  behavior).

EF `InMemoryDatabase` is FORBIDDEN for:
- Transaction tests.
- Concurrency tests.
- Query translation tests.
- Any test asserting on persistence behavior.

**Anti-Patterns:**
- Using `InMemoryDatabase` for integration tests.
- Mocking `DbContext` (per `test-contract-enforcer` rule 7).
- Asserting on SQL string output instead of query results.
- Testing with `AsNoTracking` when production uses tracking (or vice versa).

---

### 3.6 MongoDB

**Enforced by:** `testing/persistence`

**Principles:** Aggregation pipeline correctness, document shape validation.

| Rule | Tier | Rationale |
|------|------|-----------|
| Integration tests use Testcontainers with MongoDB 7+ in replica-set mode. | T0 | Transaction support requires replica set. The existing `MongoTestFixture` pattern (`--replSet rs0`) is canonical. |
| Each test gets a unique database via `CreateUniqueDatabase()`. | T0 | Existing pattern in `MongoTestFixture`. Prevents cross-test state leakage. |
| Transaction tests assert on commit AND rollback. | T0 | Per K.1.4 rule 12. MongoDB transactions have different semantics than EF (per UNIFICATION-001). Tests must cover both paths. |
| TOCTOU race condition tests use shared databases with concurrent scopes. | T0 | Existing pattern: `RepositoryFactory.CreateWithSharedDb()`. Concurrency bugs require concurrent access to shared state. |
| Aggregation pipeline tests verify output document shape. | T1 | Aggregation pipelines can silently produce wrong shapes. Tests must assert on field presence and types, not just result count. |
| BSON serialization round-trip tests for all persisted types. | T1 | BSON serialization edge cases (null fields, nested arrays, discriminator handling) cause silent data corruption. |

**Required Test Infrastructure (existing, codified):**

- `MongoTestFixture` — `IAsyncLifetime`, Testcontainers, replica-set init,
  unique database factory.
- `RepositoryFactory` — static factories for `Create<T>()`,
  `CreateWithSharedDb<T>()`, outbox variants.
- `TestOrder` — canonical test aggregate with multiple field types, nullable
  fields, and factory method.

**Anti-Patterns:**
- Testing against MongoDB without replica set (hides transaction bugs).
- Using `MongoClient` directly instead of repository abstractions.
- Asserting on `_id` values instead of domain properties.
- Sharing database between test methods without explicit concurrency intent.

---

### 3.7 Dapper

**Enforced by:** `testing/persistence`

**Principles:** SQL correctness, parameter safety.

| Rule | Tier | Rationale |
|------|------|-----------|
| Integration tests use Testcontainers with SQL Server. | T0 | Consistent with EF mandate. Dapper SQL must be validated against a real engine. |
| SQL queries are tested with parameterized inputs. No string concatenation in test SQL. | T0 | SQL injection prevention extends to test code. Tests that use string concatenation normalize the anti-pattern. |
| `SqlExpressionVisitor` coverage tests exist for every supported expression type. | T0 | Per `expression-translation-safety` rule 2. Missing visitor coverage is a silent-failure bug. |
| Parameter type mapping tests cover all .NET types mapped to SQL types. | T1 | Type mapping mismatches cause runtime exceptions or silent truncation. |
| Null parameter handling tests cover nullable and non-nullable paths. | T1 | Null handling in SQL is a common source of bugs. |

**Required Test Infrastructure (to be created):**

- `DapperTestFixture` — `IAsyncLifetime`, Testcontainers with SQL Server,
  schema creation, unique database per test.
- `DapperRepositoryFactory` — static factories mirroring MongoDB pattern.
- Test entities with schema DDL for setup.

**Current State:** No Dapper test project exists. This is a known gap
(per Wiki Chapter 10: "No test coverage for 9 of 12 packages"). The Dapper
provider is at alpha quality (per CLAUDE.md Known Architectural Debt).
Test infrastructure must be created before Dapper can graduate to beta.

**Anti-Patterns:**
- Testing Dapper SQL against in-memory databases.
- Hardcoding SQL strings in tests instead of using the visitor.
- Testing with `dynamic` return types (per Section F rule 1).

---

### 3.8 EDA (Kafka / RabbitMQ)

**Enforced by:** `testing/eda`

**Principles:** Idempotency guarantees, retry semantics, event ordering,
eventual consistency.

| Rule | Tier | Rationale |
|------|------|-----------|
| Idempotency tests deliver identical events at least 2x and assert state equivalence. | T0 | Per K.1.5 rule 13. Single-delivery tests do not prove idempotency. |
| Retry tests use deterministic failure injection (not random). | T0 | Per K.1.5 rule 14. Random failures produce flaky tests. Deterministic injection proves retry correctness. |
| Event ordering tests explicitly document ordering assumptions. | T0 | Kafka guarantees partition-level ordering. RabbitMQ does not guarantee cross-queue ordering. Tests must declare which assumption they rely on. |
| Eventual consistency tests use bounded polling with diagnostic timeout messages. | T0 | Per K.1.5 rule 15. `Task.Delay` + single check is not eventual consistency testing. |
| Outbox pattern tests verify atomicity of aggregate save + event publish. | T0 | Existing pattern in Mongo tests (`OutboxAtomicityTests`). The outbox is a correctness mechanism; testing it partially defeats its purpose. |
| Dead letter queue (DLQ) tests verify that permanently failed events land in the DLQ with diagnostic metadata. | T1 | DLQ is the safety net. If events silently disappear, the system has a data integrity gap. |
| Consumer group rebalance tests (Kafka-specific) verify no message loss during rebalance. | T1 | Rebalance is a common failure mode in Kafka consumers. Future-ready for when Kafka is added. |

**Idempotency Test Pattern (canonical):**

```
1. Create aggregate in known state
2. Publish event E with EventId=X
3. Process event E (state changes to S1)
4. Publish event E with same EventId=X (duplicate)
5. Process event E again
6. Assert state is still S1 (not S2 or error)
7. Assert no side-effects (no duplicate domain events, no duplicate outbox entries)
```

**Eventual Consistency Test Pattern (canonical):**

```
1. Publish event / trigger async operation
2. Poll with predicate:
   - Interval: 100ms
   - Timeout: 10s (configurable)
   - Predicate: () => readModel.State == Expected
3. On timeout: fail with diagnostic message including:
   - Current state
   - Expected state
   - Events processed count
   - Last event timestamp
```

**Anti-Patterns:**
- Testing idempotency by delivering different events (proves nothing about duplicate handling).
- Using `Task.Delay(5000)` as a substitute for convergence polling.
- Testing event handlers without the retry/DLQ infrastructure.
- Assuming global ordering when only partition ordering is guaranteed.

---

## 4. Testing Skills

Eight new skills in the `testing` concern area. Each follows the canonical
skill format: YAML frontmatter, Activation, Claude CAN/CANNOT, Detection
Method (5-step), Hard Constraints, Veto Behavior.

---

### 4.1 testing/harness

```yaml
---
name: harness
description: >-
  Validate test infrastructure quality: fixtures, factories, builders, shared
  state management. Prevent test infrastructure from becoming a maintenance
  burden. Activated on test infrastructure files and base class changes.
---
```

**Activation:**
- New or changed files under `tests/*/Infrastructure/`
- New test base classes or shared fixtures
- New `IClassFixture<T>` or `ICollectionFixture<T>` implementations
- New test factory methods

**Claude CAN:**
- Verify fixture lifecycle (`IAsyncLifetime` implementation)
- Check factory completeness (produces valid aggregates)
- Detect public types in test infrastructure
- Verify unique database creation per test

**Claude CANNOT:**
- Run test infrastructure
- Validate fixture cleanup at runtime

**Detection Method:**
1. **Trigger:** Diff modifies test infrastructure, fixtures, or factories
2. **Analysis:** Check lifecycle interfaces, factory output validity, type visibility, database uniqueness
3. **Judgment:** Missing lifecycle → reject; public test infrastructure types → reject; shared mutable state in fixtures → reject
4. **Action:** REJECT violations, PROPOSE infrastructure improvements
5. **Delegation:** Route persistence fixture concerns to `testing/persistence`

**Hard Constraints:**
1. **Test fixtures implement `IAsyncLifetime`** for async setup/teardown. Constructor-based setup is insufficient for I/O-bound initialization (Testcontainers, database creation).
2. **Test factories produce complete, valid aggregates.** A factory that returns an aggregate in an invalid domain state is a bug factory.
3. **Test infrastructure types are `internal` or `private`.** Public test helpers leak outside the test project and become accidental contracts.
4. **Shared fixtures provide immutable infrastructure only.** Connection strings, container references, configuration. Never mutable domain state.
5. **No God-fixture.** A single fixture serving >5 test classes is a maintenance liability. Split by concern.

**Veto Behavior:**
- REJECT test fixtures without `IAsyncLifetime` when I/O is involved
- REJECT public types in test infrastructure
- REJECT shared mutable state in fixtures
- FLAG factories producing invalid aggregates
- FLAG God-fixtures serving many test classes

---

### 4.2 testing/concurrency

```yaml
---
name: concurrency
description: >-
  Validate test execution isolation: no shared mutable state, deterministic
  execution, no timing dependencies. Activated on test classes with parallel
  execution, shared state, or timing-based assertions.
---
```

**Activation:**
- Test classes without `[Collection]` attribute (parallel by default)
- Test code using `static` mutable fields
- Test code using `DateTime.Now`, `DateTimeOffset.UtcNow`, `Random()`
- Test code using `Task.Delay`, `Thread.Sleep`, `SpinWait`
- Test code using `Environment.SetEnvironmentVariable`

**Claude CAN:**
- Detect `static` mutable fields in test classes
- Identify non-deterministic sources (`DateTime.Now`, `Random()`, `Guid.NewGuid()`)
- Find timing-based assertions (`Task.Delay` + comparison)
- Detect `Environment.SetEnvironmentVariable` (leaks across parallel tests)
- Verify `[Collection]` usage justification

**Claude CANNOT:**
- Run parallel test execution to detect races
- Validate thread-safety at runtime

**Detection Method:**
1. **Trigger:** Diff adds or modifies test classes with shared state, timing, or non-deterministic sources
2. **Analysis:** Scan for static mutable state, non-deterministic sources, timing assertions, environment mutations
3. **Judgment:** Static mutable state → reject; `DateTime.Now` → reject; timing assertion → reject; unjustified `[Collection]` → flag
4. **Action:** REJECT violations, FLAG unjustified serialization
5. **Delegation:** None — self-contained

**Hard Constraints:**
1. **No `static` mutable fields in test classes.** Static fields must be `readonly`, `const`, or fixture references.
2. **No `DateTime.Now` / `DateTimeOffset.UtcNow` / `Random()` / `Guid.NewGuid()` in test logic.** Use `TimeProvider`, seeded `Random`, deterministic ID generation.
3. **No `Thread.Sleep` in tests.** Use `Task.Delay` with cancellation or `FakeTimeProvider.Advance()`.
4. **No `Environment.SetEnvironmentVariable` in tests.** Use configuration providers or test-scoped settings.
5. **No timing-based assertions.** `elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1))` is flaky. Assert on completion or cancellation, not timing.
6. **`[Collection]` requires justification.** Serialized execution is a performance cost. Justify: shared Testcontainers instance, shared database, or documented ordering dependency.

**Veto Behavior:**
- REJECT static mutable state in test classes
- REJECT non-deterministic sources in test logic
- REJECT `Thread.Sleep` in tests
- REJECT timing-based assertions
- REJECT `Environment.SetEnvironmentVariable` in tests
- FLAG `[Collection]` without justification comment

---

### 4.3 testing/cache

```yaml
---
name: cache
description: >-
  Validate testing patterns for cache components: fake clocks, controlled
  eviction, L1/L2 interaction testing, invalidation idempotency. Activated
  on cache test files and cache infrastructure test changes.
---
```

**Activation:**
- New or changed files under `tests/Dsr.Architecture.Infrastructure.Caching.Tests/`
- Test code referencing `MultiLayerCacheCoordinator`, `MemoryCacheService`,
  `RedisCacheService`, `CacheVersionProvider`, `InvalidationCoordinator`
- Test code with TTL assertions or cache expiration logic

**Claude CAN:**
- Detect real clock usage in TTL tests
- Verify invalidation idempotency assertions (duplicate message handling)
- Check L1/L2 sync assertions for atomicity
- Detect cache writes in command-side test paths

**Claude CANNOT:**
- Run cache tests
- Validate distributed cache behavior at runtime

**Detection Method:**
1. **Trigger:** Diff modifies cache tests or adds new cache test assertions
2. **Analysis:** Check for real clock usage, invalidation idempotency, L1/L2 atomicity, command-side cache writes
3. **Judgment:** Real clock in TTL test → reject; missing invalidation idempotency → reject; cache write in command path → reject
4. **Action:** REJECT violations, PROPOSE test improvements
5. **Delegation:** Route production cache correctness to `performance/cache-correctness`

**Hard Constraints:**
1. **TTL tests use `FakeTimeProvider`.** No `Thread.Sleep`, no `Task.Delay`, no real clock.
2. **Invalidation tests deliver duplicate messages** and assert state is identical after both. Per `cache-correctness` rule 3.
3. **L1/L2 sync tests assert consumer-visible atomicity.** A test that checks L1 and L2 independently without checking the consumer view is incomplete.
4. **No cache writes in command-side test paths.** Cache is read-side only. Per `cache-correctness` rule 4.
5. **Cache profile tests use pre-defined profiles only.** No ad-hoc profile creation in tests. Per `cache-correctness` rule 5.

**Veto Behavior:**
- REJECT real clock usage in TTL tests
- REJECT invalidation tests without duplicate delivery
- REJECT L1/L2 sync tests without consumer-visible atomicity assertion
- REJECT cache writes in command-side test paths
- FLAG missing stampede testing (known gap, advisory)

---

### 4.4 testing/persistence

```yaml
---
name: persistence
description: >-
  Validate persistence test infrastructure: Testcontainers usage, provider
  parity, transaction coverage, unique databases, conformance suites.
  Activated on persistence test files across all three providers.
---
```

**Activation:**
- New or changed files under `tests/*Persistence*Tests/`
- Test code referencing `IReadRepository`, `IWriteRepository`, `IUnitOfWork`
- Test code referencing Testcontainers, `DbContext`, `MongoClient`, `IDbConnection`
- New conformance test classes

**Claude CAN:**
- Verify Testcontainers usage (not EF InMemory for integration tests)
- Check unique database per test method
- Detect missing transaction rollback tests
- Verify conformance test parity across providers
- Check `SqlExpressionVisitor` coverage

**Claude CANNOT:**
- Run persistence tests
- Validate query results at runtime
- Execute Testcontainers

**Detection Method:**
1. **Trigger:** Diff modifies persistence tests or conformance suites
2. **Analysis:** Check Testcontainers vs InMemory, database uniqueness, transaction coverage, conformance parity
3. **Judgment:** InMemory for integration → reject (delegates to `test-contract-enforcer`); shared database without justification → reject; missing rollback test → require
4. **Action:** REJECT violations, REQUIRE transaction coverage
5. **Delegation:** Route Testcontainers mandate to `governance/test-contract-enforcer`; route expression concerns to `persistence/expression-translation-safety`

**Hard Constraints:**
1. **Integration tests use Testcontainers.** Delegates to `test-contract-enforcer` for enforcement. This skill verifies the test is structurally correct beyond just using Testcontainers.
2. **Each test method gets a unique database.** MongoDB: `CreateUniqueDatabase()`. EF: unique `InMemoryDatabase` name (unit) or unique Testcontainers DB (integration). Dapper: unique schema/database.
3. **Transaction tests cover commit AND rollback.** A test that only asserts on happy-path commit is incomplete.
4. **Conformance tests exist for all providers for every abstraction method.** A method tested against EF but not Mongo is a parity violation. Per Cardinal Rule 4.
5. **Repository tests use the `RepositoryFactory` pattern.** Direct construction of repository + UoW + context is fragile. Factories encapsulate wiring.

**Veto Behavior:**
- REJECT shared databases without concurrency justification
- REJECT transaction tests without rollback coverage
- REJECT new conformance tests missing any provider
- REQUIRE `RepositoryFactory` pattern for new persistence tests
- FLAG direct repository construction without factory

---

### 4.5 testing/eda

```yaml
---
name: eda
description: >-
  Validate event-driven architecture testing: idempotency, retry semantics,
  ordering assumptions, eventual consistency, outbox atomicity. Activated on
  event handler tests, outbox tests, and message consumer tests.
---
```

**Activation:**
- Test code referencing `DomainEvent`, integration events, or event handlers
- Test code under `*Outbox*` paths
- Test code referencing `IIdempotencyStore`, `IdempotencyBehavior`
- Test code with eventual consistency patterns (polling, timeout)
- Test code referencing message brokers (Kafka, RabbitMQ — future-ready)

**Claude CAN:**
- Verify idempotency tests deliver duplicate events
- Check retry tests use deterministic failure injection
- Detect `Task.Delay` used as eventual consistency mechanism
- Verify outbox atomicity tests cover save + publish
- Check ordering assumption documentation

**Claude CANNOT:**
- Run event handlers or message brokers
- Validate distributed system behavior at runtime

**Detection Method:**
1. **Trigger:** Diff modifies event tests, outbox tests, or idempotency tests
2. **Analysis:** Check duplicate delivery, deterministic injection, convergence polling, outbox atomicity, ordering docs
3. **Judgment:** Single-delivery idempotency test → reject; `Task.Delay`-only consistency → reject; missing outbox atomicity → reject
4. **Action:** REJECT violations, REQUIRE coverage
5. **Delegation:** Route event contract concerns to `distributed-systems/event-contract-stability`; route failure handling to `distributed-systems/failure-mode-validator`

**Hard Constraints:**
1. **Idempotency tests deliver identical events at least twice.** Single-delivery does not prove idempotency.
2. **Retry tests use deterministic failure injection.** `if (callCount < 3) throw;` — not random failure.
3. **Eventual consistency tests use bounded polling.** Poll interval + timeout + diagnostic message. No `Task.Delay(5000)`.
4. **Outbox tests verify atomic save + publish.** Aggregate state and outbox entry must be in the same transaction.
5. **Ordering tests document their assumption** in a comment: `// Assumes: partition-level ordering (Kafka)` or `// Assumes: no ordering guarantee (RabbitMQ)`.

**Veto Behavior:**
- REJECT idempotency tests with single delivery
- REJECT retry tests with random/non-deterministic failure injection
- REJECT `Task.Delay`-only eventual consistency tests
- REJECT outbox tests without atomicity assertion
- FLAG ordering tests without documented assumption

---

### 4.6 testing/ai-safety

```yaml
---
name: ai-safety
description: >-
  Validate AI-safety testing coverage: property-based tests for domain
  invariants, specification fuzz tests, boundary value tests, malformed input
  handling. Activated on domain and specification test files.
---
```

**Activation:**
- Test files for domain aggregates with >3 validation rules
- Test files for specifications with `And`/`Or` composition
- Test files for public API entry points with numeric or string parameters
- Test code using FsCheck, Hedgehog, or custom generators

**Claude CAN:**
- Count validation rules in domain aggregates and flag missing property-based tests
- Detect specification tests missing composition coverage
- Identify public APIs without boundary value tests
- Verify fuzz test seed logging

**Claude CANNOT:**
- Run fuzz tests or property-based tests
- Generate test inputs

**Detection Method:**
1. **Trigger:** Diff modifies domain aggregate tests, specification tests, or public API tests
2. **Analysis:** Count validation rules; check composition coverage; check boundary coverage; verify seed logging
3. **Judgment:** >3 rules without property-based tests → flag; composition without fuzz → flag; no boundary tests → flag
4. **Action:** FLAG missing coverage (advisory for T1 rules), REJECT if fuzz test lacks seed logging (T0)
5. **Delegation:** Route specification translation concerns to `persistence/expression-translation-safety`

**Hard Constraints:**
1. **Fuzz test randomness uses seeded source with seed logged on failure.** A failing fuzz test without a reproducible seed is useless.
2. **Specification fuzz tests execute against real providers** (Testcontainers), not in-memory. Translation bugs are the target.

**Guidelines (T1, REJECT unless justified):**
3. **Domain aggregates with >3 validation rules SHOULD have property-based tests.** Complex validation has combinatorial edge cases.
4. **Specification composition tests SHOULD include randomly generated predicates.** Hand-crafted examples miss unexpected translation failures.
5. **Public API entry points SHOULD have boundary value tests:** min, max, zero, negative, empty, null, whitespace, max-length, Unicode.

**Veto Behavior:**
- REJECT fuzz tests without seed logging
- REJECT specification fuzz tests against in-memory only
- FLAG domain aggregates with >3 rules missing property-based tests
- FLAG public APIs missing boundary value tests
- FLAG specification tests missing composition depth coverage

---

### 4.7 testing/observability

```yaml
---
name: observability
description: >-
  Validate that tests assert on observability outputs: span emission, metric
  values, log structure. Activated on tests for I/O-crossing code and
  observability infrastructure tests.
---
```

**Activation:**
- Test files for code that crosses I/O boundaries (repository implementations,
  cache coordinators, pipeline behaviors)
- Test files under `*Observability*` paths
- Test code referencing `Activity`, `ActivitySource`, `Meter`, `Counter`,
  `Histogram`

**Claude CAN:**
- Verify tests use `ActivityListener` for span capture
- Check span name assertions follow `dsr.{component}.{operation}` convention
- Verify error recording assertions (`RecordException`)
- Detect tests for I/O code without observability assertions

**Claude CANNOT:**
- Run OpenTelemetry collectors
- Validate metric export at runtime

**Detection Method:**
1. **Trigger:** Diff modifies tests for I/O-crossing code or observability tests
2. **Analysis:** Check for `ActivityListener` usage, span name assertions, error recording, metric assertions
3. **Judgment:** I/O test without span assertions → flag; wrong span naming → reject; missing error recording → reject
4. **Action:** REJECT naming violations, FLAG missing coverage
5. **Delegation:** Route production observability to `observability/observability-standards`

**Hard Constraints:**
1. **Span name assertions follow `dsr.{component}.{operation}` convention.** Per `observability-standards` rule 2. Tests asserting on wrong names encode wrong contracts.
2. **Error path tests assert on `Activity.RecordException`.** Per `observability-standards` rule 4. A test that verifies failure behavior but not error recording is incomplete.
3. **Metric assertions use bounded tag sets.** Per `observability-standards` rule 5-6. Tests that assert on unbounded tags encode cardinality bombs.

**Guidelines (T1):**
4. **I/O-crossing code SHOULD have observability assertions.** Tests verify behavior. Observability is behavior. Missing span assertions mean missing behavioral verification.
5. **Log template tests SHOULD verify templates, not interpolated output.** Per `observability-standards` rule 14.

**Veto Behavior:**
- REJECT span name assertions not following naming convention
- REJECT error path tests without `RecordException` assertion
- REJECT metric tests asserting on unbounded tag values
- FLAG I/O tests without observability assertions
- FLAG log tests checking interpolated output instead of templates

---

### 4.8 testing/governance

```yaml
---
name: governance
description: >-
  Validate testing governance: test categorization, naming, infrastructure
  isolation, no production service construction, no silent test skipping.
  Activated on all test file changes.
---
```

**Activation:**
- Any new or changed test file
- New test projects or test project configuration
- `[Fact(Skip)]` or `[Theory(Skip)]` usage
- Empty catch blocks in test code
- Raw `Assert.*` usage without FluentAssertions

**Claude CAN:**
- Detect missing `[Trait("Category", "...")]` on test methods
- Find `[Fact(Skip)]` without tracking issue
- Detect empty catch blocks in tests
- Detect raw `Assert.True/False` without FluentAssertions
- Verify test project dependency direction (test → production, never reverse)
- Check for `new ProductionService(...)` direct construction

**Claude CANNOT:**
- Run tests
- Validate test categorization correctness (only presence)

**Detection Method:**
1. **Trigger:** Diff adds or modifies test files
2. **Analysis:** Check categorization, skip justification, catch blocks, assertion style, dependency direction, service construction
3. **Judgment:** Skip without issue → reject; empty catch → reject; raw Assert → flag; missing category → flag
4. **Action:** REJECT violations, FLAG advisory concerns
5. **Delegation:** Route test existence requirements to `governance/test-contract-enforcer`

**Hard Constraints:**
1. **`[Fact(Skip)]` and `[Theory(Skip)]` require a tracking issue ID** in the skip reason. Pattern: `[Fact(Skip = "ISSUE-123: reason")]`. Skipped tests without tracking accumulate silently.
2. **No empty catch blocks in tests.** Swallowed exceptions are silent failures. Assert on exceptions explicitly.
3. **Test projects depend on production projects, never reverse.** A production project with a `<ProjectReference>` to a test project is a build-order and deployment bug.
4. **No `public` types in test projects** unless explicitly justified (shared test contracts across test projects).

**Guidelines (T1):**
5. **FluentAssertions preferred over raw `Assert.*`.** FluentAssertions produces diagnostic failure messages. `Assert.True(condition)` produces `Expected: True, Actual: False`.
6. **No direct `new` construction of production services in tests.** Use DI, factories, or builders. Direct construction breaks when constructors change.

**Advisory (T2):**
7. **`[Trait("Category", "...")]` on every test method.** Enables filtering by category in CI. Recommended categories: `Unit`, `Integration`, `FitnessFunction`, `Conformance`, `Performance`, `Regression`.
8. **Test methods follow naming convention:** `{Method}_Should{Behavior}_When{Condition}` or `{Method}_{Scenario}_{Result}`.

**Veto Behavior:**
- REJECT `[Skip]` without tracking issue
- REJECT empty catch blocks in tests
- REJECT test→production dependency inversion
- REJECT public types in test projects without justification
- FLAG raw `Assert.*` usage (prefer FluentAssertions)
- FLAG missing `[Trait("Category")]`
- FLAG direct `new` construction of production services
- PROPOSE naming convention alignment

---

### 4.9 Skill Delegation Network

The 8 testing skills form a delegation network with each other and with
existing skills:

```
testing/harness
  └──→ testing/persistence (fixture concerns)

testing/concurrency
  (self-contained)

testing/cache
  └──→ performance/cache-correctness (production rules)

testing/persistence
  ├──→ governance/test-contract-enforcer (Testcontainers mandate)
  └──→ persistence/expression-translation-safety (expression concerns)

testing/eda
  ├──→ distributed-systems/event-contract-stability (event contracts)
  └──→ distributed-systems/failure-mode-validator (failure handling)

testing/ai-safety
  └──→ persistence/expression-translation-safety (spec translation)

testing/observability
  └──→ observability/observability-standards (production rules)

testing/governance
  └──→ governance/test-contract-enforcer (test existence)
```

**Inbound delegations from existing skills:**

```
governance/test-contract-enforcer
  └──→ testing/persistence (structural validation beyond existence)

performance/cache-correctness
  └──→ testing/cache (test harness validation)

persistence/expression-translation-safety
  └──→ testing/ai-safety (fuzz test requirements)
```

---

## 5. Cross-Cutting Testing Patterns

Reusable infrastructure patterns that span multiple modules. Each pattern
defines where it applies, its constraints, and governance implications.

---

### 5.1 Test Harness

**Purpose:** Centralized test execution infrastructure providing fixtures,
factories, builders, and lifecycle management.

**Where it applies:** All test projects.

**Architecture:**

```
tests/{ProjectName}.Tests/
├── Infrastructure/
│   ├── {Provider}TestFixture.cs     — IAsyncLifetime, Testcontainers
│   ├── RepositoryFactory.cs         — Static factories for repo + UoW tuples
│   ├── TestEntities.cs              — Domain-valid test aggregates
│   └── TestSpecifications.cs        — Specs for test aggregates
├── {Category}/
│   └── {Feature}Tests.cs
├── GlobalUsings.cs
└── {ProjectName}.Tests.csproj
```

**Constraints:**
1. All types in `Infrastructure/` are `internal`.
2. Fixtures implement `IAsyncLifetime`.
3. Factories return fully-wired tuples (UoW, WriteRepo, ReadRepo).
4. Test entities have factory methods producing valid domain state.
5. No cross-project sharing of test infrastructure without justification.

**Governance Implications:**
- `testing/harness` enforces structural integrity.
- `testing/governance` enforces visibility and dependency direction.
- New test projects MUST follow this structure. Deviation requires T2 justification.

---

### 5.2 Deterministic Seed System

**Purpose:** All test randomness originates from a seeded source.
Failing tests log the seed for reproduction.

**Where it applies:** Property-based tests, fuzz tests, data generation in
any module.

**Design:**

```csharp
internal sealed class DeterministicRandom
{
    private readonly Random _random;
    public int Seed { get; }

    public DeterministicRandom(int? seed = null)
    {
        Seed = seed ?? System.Environment.TickCount;
        _random = new Random(Seed);
    }

    public int Next(int min, int max) => _random.Next(min, max);
    public string NextString(int length) => /* seeded generation */;
}
```

**Usage in tests:**

```csharp
[Fact]
public async Task Spec_ShouldTranslate_WhenComposed()
{
    var rng = new DeterministicRandom();
    _output.WriteLine($"Seed: {rng.Seed}");  // ITestOutputHelper

    // Generate inputs from rng
    // On failure, re-run with: new DeterministicRandom(seed: <logged_seed>)
}
```

**Constraints:**
1. Seed is logged to `ITestOutputHelper` at test start.
2. `DeterministicRandom` is the only randomness source in tests.
3. `Random()`, `Guid.NewGuid()`, `DateTime.Now` are forbidden (enforced by
   `testing/concurrency`).

**Governance Implications:**
- `testing/concurrency` enforces no non-deterministic sources.
- `testing/ai-safety` enforces seed logging in fuzz tests.

---

### 5.3 Parallel Execution Model

**Purpose:** Maximize test execution speed through parallel execution
with strict isolation guarantees.

**Where it applies:** All test projects. xUnit runs test classes in
parallel by default.

**Design Principles:**

1. **Default: parallel.** All test classes run in parallel unless
   explicitly serialized.
2. **Isolation: unique resources.** Each test method owns its database,
   cache instance, and state. No sharing.
3. **Serialization: justified exception.** `[Collection("name")]` is used
   only when tests MUST share a Testcontainers instance (cost: ~30s startup
   per container).

**Constraints:**
1. No `static` mutable state in test classes.
2. No `Environment.SetEnvironmentVariable`.
3. `[Collection]` requires justification comment.
4. Shared fixtures provide immutable infrastructure only.

**Governance Implications:**
- `testing/concurrency` enforces isolation invariants.
- `testing/harness` enforces fixture immutability.

---

### 5.4 Spec Fuzzer

**Purpose:** Automated specification testing with generated predicates
to catch expression translation edge cases.

**Where it applies:** Specification tests across all three providers.

**Design:**

```
1. Generate N random specifications using DeterministicRandom
   - Random predicates (comparison, containment, null-check)
   - Random composition (And/Or at varying depths)
   - Random ordering (ascending, descending)
   - Random pagination (skip, take)

2. For each generated spec:
   a. Execute against seeded test database on each provider
   b. Compare result sets
   c. On mismatch: log seed, spec definition, provider results

3. Assertions:
   - All providers return identical result sets (ordering matters if spec orders)
   - All providers return identical counts
   - No provider throws while another succeeds
```

**Constraints:**
1. Uses Deterministic Seed System (Section 5.2).
2. Executes against Testcontainers, not in-memory.
3. Covers all composition operators: `And`, `Or`, nested.
4. Covers all pagination: `Skip`, `Take`, `Skip+Take`.
5. Provider-specific limitations documented (Dapper `SqlExpressionVisitor`
   supports basic binary operators only).

**Governance Implications:**
- `testing/ai-safety` enforces fuzz test requirements.
- `testing/persistence` enforces Testcontainers usage.
- `persistence/expression-translation-safety` validates production translator.

---

### 5.5 Telemetry Collector

**Purpose:** In-memory OpenTelemetry collection for test assertions on
spans, metrics, and logs.

**Where it applies:** All tests that validate observability behavior.

**Design:**

```csharp
internal sealed class TestTelemetryCollector : IDisposable
{
    private readonly ActivityListener _listener;
    private readonly ConcurrentBag<Activity> _activities = new();

    public TestTelemetryCollector(string activitySourceName)
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == activitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => _activities.Add(activity)
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public IReadOnlyList<Activity> Activities => _activities.ToList();

    public Activity? FindByName(string operationName) =>
        _activities.FirstOrDefault(a => a.OperationName == operationName);

    public void Dispose() => _listener.Dispose();
}
```

**Assertions Pattern:**

```csharp
using var collector = new TestTelemetryCollector("Dsr.Architecture.Persistence");

// Execute operation
await repository.GetByIdAsync(id, cancellationToken);

// Assert span
var span = collector.FindByName("dsr.repository.get_by_id");
span.Should().NotBeNull();
span!.GetTagItem("dsr.aggregate.type").Should().Be("TestOrder");
span.GetTagItem("dsr.provider").Should().Be("EntityFramework");
span.Status.Should().Be(ActivityStatusCode.Ok);
```

**Constraints:**
1. No real exporters (OTLP, Jaeger, etc.) in tests.
2. Assertions on span names follow `dsr.{component}.{operation}`.
3. Assertions on error spans include `RecordException` check.
4. Collector is scoped to the test method (`IDisposable`).

**Governance Implications:**
- `testing/observability` enforces assertion patterns.
- `observability/observability-standards` enforces production naming.

---

### 5.6 Failure Injection System

**Purpose:** Controlled, deterministic failure injection for resilience
and distributed system tests.

**Where it applies:** Persistence tests (timeout, connection failure),
cache tests (backend unavailable), EDA tests (message delivery failure).

**Design:**

```csharp
internal sealed class FailureInjector<TException> where TException : Exception, new()
{
    private int _callCount;
    private readonly int _failUntilCall;

    public FailureInjector(int failUntilCall) => _failUntilCall = failUntilCall;

    public async Task<T> WrapAsync<T>(Func<Task<T>> operation)
    {
        if (Interlocked.Increment(ref _callCount) <= _failUntilCall)
            throw new TException();
        return await operation().ConfigureAwait(false);
    }

    public int CallCount => _callCount;
}
```

**Usage Patterns:**

```csharp
// Fail first 2 calls, succeed on 3rd (tests retry with backoff)
var injector = new FailureInjector<MongoConnectionException>(failUntilCall: 2);

// Always fail (tests circuit breaker)
var injector = new FailureInjector<TimeoutException>(failUntilCall: int.MaxValue);

// Fail intermittently (tests with deterministic pattern)
var injector = new PatternFailureInjector<IOException>(pattern: [true, false, true, false]);
```

**Constraints:**
1. Failures are deterministic. No `Random()` in failure injection.
2. Failure type is explicit (specific exception, not `Exception`).
3. Call count is tracked and assertable.
4. Injector is scoped to the test method.

**Governance Implications:**
- `testing/eda` enforces deterministic failure injection for retry tests.
- `testing/persistence` enforces failure coverage for I/O paths.
- `distributed-systems/failure-mode-validator` enforces production resilience.

---

## 6. Governance Enforcement Extension

New fitness functions, static analysis rules, and structural constraints
that extend the existing enforcement model.

---

### 6.1 Fitness Functions

Fitness functions are automated structural tests that enforce architectural
invariants. They run as part of the test suite with
`[Trait("Category", "FitnessFunction")]`.

| ID | Name | Invariant | Tier |
|----|------|-----------|------|
| FF-T01 | No public types in test infrastructure | All types in `tests/*/Infrastructure/` are `internal` or `private`. | T0 |
| FF-T02 | Mandatory test categorization | All `[Fact]` and `[Theory]` methods have `[Trait("Category", "...")]`. | T2 |
| FF-T03 | No direct production service construction | No `new {ProductionType}(` in test code where `{ProductionType}` is in a `src/` project. Exemptions: value objects, entities, test doubles. | T1 |
| FF-T04 | Test project dependency direction | No `<ProjectReference>` from `src/` projects to `tests/` projects. | T0 |
| FF-T05 | No EF InMemory in integration tests | Files under `tests/*Persistence*Tests/` with `[Trait("Category", "Integration")]` do not reference `UseInMemoryDatabase`. | T0 |
| FF-T06 | Unique database per test | Persistence test methods that create a database use unique names (Guid suffix or `CreateUniqueDatabase()`). | T0 |
| FF-T07 | No static mutable state in tests | Test classes have no `static` fields that are not `readonly` or `const`. | T0 |
| FF-T08 | Skip requires tracking issue | All `[Fact(Skip = "...")]` and `[Theory(Skip = "...")]` contain a pattern matching `[A-Z]+-\d+` (issue ID). | T0 |
| FF-T09 | No Thread.Sleep in tests | No `Thread.Sleep` calls in test code. | T0 |
| FF-T10 | No DateTime.Now in tests | No `DateTime.Now`, `DateTime.UtcNow`, `DateTimeOffset.Now`, `DateTimeOffset.UtcNow` in test code. | T0 |

**Implementation Notes:**
- Fitness functions are implemented as xUnit test classes using reflection
  to scan assemblies.
- They follow the existing pattern from EF tests (`ArchitecturalFitnessTests`).
- FF-T01 through FF-T10 are new. They do not conflict with existing FF-001
  through FF-063.

---

### 6.2 Static Analysis Rules

Rules that can be checked by code scanning (Claude's detection method)
without runtime execution.

| Rule | Detection | Skill |
|------|-----------|-------|
| `Thread.Sleep` in test files | Grep for `Thread.Sleep` in `tests/` | `testing/concurrency` |
| `DateTime.Now` in test files | Grep for `DateTime\.(Now\|UtcNow)` in `tests/` | `testing/concurrency` |
| `Random()` without seed in test files | Grep for `new Random()` without `seed:` parameter in `tests/` | `testing/concurrency` |
| `Guid.NewGuid()` in test logic | Grep for `Guid.NewGuid()` in test methods (not factories) | `testing/concurrency` |
| Empty `catch` blocks | Grep for `catch.*\{[\s]*\}` in `tests/` | `testing/governance` |
| `Assert.True` without message | Grep for `Assert\.True\(` without FluentAssertions | `testing/governance` |
| `public class` in `Infrastructure/` | Grep for `public (class\|record\|struct)` in `tests/*/Infrastructure/` | `testing/harness` |
| `UseInMemoryDatabase` in integration tests | Grep for `UseInMemoryDatabase` in `[Trait("Category", "Integration")]` files | `testing/persistence` |
| `Environment.SetEnvironmentVariable` | Grep in `tests/` | `testing/concurrency` |
| `Task.Delay` without cancellation | Grep for `Task\.Delay\(\d+\)` (no CancellationToken) in `tests/` | `testing/concurrency` |

---

### 6.3 Structural Constraints

Higher-level constraints enforced by test project structure and CI
configuration.

| Constraint | Enforcement | Impact |
|------------|-------------|--------|
| Every `src/` project has a corresponding `tests/` project | CI pipeline check + `testing/governance` | Prevents untested packages from shipping |
| Test projects target the same TFM as production projects | `.csproj` validation | Prevents framework mismatch |
| Testcontainers are the only external dependency in test fixtures | `testing/harness` + dependency scan | Prevents test infrastructure sprawl |
| CI runs tests with `--parallel` flag | CI pipeline configuration | Validates parallel safety |
| CI fails on any `[Fact(Skip)]` without issue ID | FF-T08 fitness function | Prevents skip accumulation |

---

## 7. Risk & Conflict Analysis

### 7.1 Conflicts with Existing Governance

| Risk | Analysis | Resolution |
|------|----------|------------|
| **testing/persistence overlaps test-contract-enforcer** | Both govern persistence tests. | **Scope split:** `test-contract-enforcer` = "do tests exist?" `testing/persistence` = "are tests structurally correct?" Documented delegation in both skills. |
| **testing/concurrency overlaps concurrency-safety** | Both mention `Thread.Sleep` and `Task.Run`. | **Target split:** `concurrency-safety` targets production code. `testing/concurrency` targets test code. Activation patterns are mutually exclusive (different file paths). |
| **testing/governance mentions FluentAssertions** | `over-engineering-guard` might flag mandatory FluentAssertions as over-engineering. | **No conflict.** `over-engineering-guard` prevents abstraction accumulation, not library usage. FluentAssertions is a test dependency, not an abstraction. |
| **K.1.4 rule 10 vs existing EF InMemory usage** | EF tests currently use `InMemoryDatabase` for SpecificationEvaluatorTests. | **Explicitly resolved.** K.1.4 permits InMemory for unit-testing evaluator logic. Section 3.5 documents the exhaustive permitted scope. No existing tests are invalidated. |

### 7.2 Cross-Module Inconsistencies

| Inconsistency | Impact | Resolution |
|---------------|--------|------------|
| **MongoDB has mature test infrastructure; EF and Caching are partial; Dapper has none** | Testing governance is unevenly enforceable. | **Progressive enforcement.** Tier 0 invariants apply immediately to all new tests. Existing tests are grandfathered. Dapper test infrastructure is a prerequisite for Dapper graduating from alpha. |
| **MongoDB tests use `RepositoryFactory`; EF tests use inline construction** | Inconsistent patterns across providers. | **Convergence target.** `testing/persistence` enforces `RepositoryFactory` for new tests. Existing EF inline construction is grandfathered. Migration tracked in ARCHITECTURE_BACKLOG. |
| **Fitness functions exist for EF but not Mongo or Caching** | Structural invariants are unevenly validated. | **Extension plan.** FF-T01 through FF-T10 apply universally. Module-specific fitness functions (FF-001+) are extended per module as tests are added. |

### 7.3 Distributed System Testing Pitfalls

| Pitfall | Risk Level | Mitigation |
|---------|------------|------------|
| **Flaky eventual consistency tests** | High | Bounded polling pattern (Section 3.8) with configurable timeout. Diagnostic failure messages. |
| **Testcontainers startup time** | Medium | `[Collection]` serialization for shared containers. Container reuse across test class. NOT across test methods (isolation). |
| **Kafka/RabbitMQ not yet in the framework** | Low (future-ready) | EDA testing patterns defined against outbox (in-process). When brokers are added, patterns extend naturally. |
| **Idempotency tests giving false confidence** | High | Canonical pattern requires >=2 deliveries (Section 3.8). Single delivery is rejected. |

### 7.4 Persistence-Specific Edge Cases

| Edge Case | Provider(s) | Testing Implication |
|-----------|------------|---------------------|
| **MongoDB SaveChangesAsync semantic mismatch** | Mongo | Tests must assert on actual commit behavior, not method return value. Per UNIFICATION-001. |
| **EF InMemory vs real provider divergence** | EF | Integration tests must use Testcontainers. InMemory permitted only for evaluator unit tests. |
| **Dapper SqlExpressionVisitor limited operators** | Dapper | Spec fuzz tests must document which expressions Dapper can translate. Untranslatable expressions must throw, not silently produce wrong results. |
| **Mongo aggregation pipeline vs LINQ** | Mongo | Aggregation tests must assert on document shape, not just result count. Pipeline produces different field names than LINQ. |
| **EF compiled query cache invalidation** | EF | Regression tests (FF-063) must assert on fingerprint stability across spec changes. |

---

## 8. Evolution Strategy

### 8.1 How Testing Governance Evolves

Testing governance follows the same evolution model as the framework itself:

1. **Tier 0 invariants are stable.** They change only when a fundamental
   testing principle is revised. This should be rare (once a year or less).

2. **Tier 1 guidelines evolve with the framework.** As new modules are
   added (e.g., Kafka provider), Tier 1 rules are extended with
   module-specific guidance.

3. **Tier 2 practices are living documents.** Naming conventions, organization
   patterns, and grouping strategies evolve based on team feedback.

4. **Testing skills evolve independently.** Each skill is a self-contained
   file. Adding a hard constraint to `testing/eda` does not require changes
   to `testing/cache`.

### 8.2 How New Modules Plug In

When a new module is added (e.g., `Dsr.Architecture.Infrastructure.Messaging.Kafka`):

1. **Create test project** following the Test Harness pattern (Section 5.1).
2. **Create module fixture** implementing `IAsyncLifetime` with
   Testcontainers (if applicable).
3. **Create RepositoryFactory** (or equivalent factory for the module's
   primary abstraction).
4. **Add module-specific rules** to the appropriate testing skill:
   - Persistence module → `testing/persistence`
   - Messaging module → `testing/eda`
   - Caching module → `testing/cache`
5. **Add conformance tests** that run against the new module alongside
   existing providers (per Cardinal Rule 4).
6. **Add fitness functions** (FF-T series) for module-specific structural
   invariants.
7. **Update Section 3** of this plan with module-specific testing rules.

**The testing governance system does NOT require new skills for new modules.**
New modules extend existing skills. A new skill is justified only when a
module introduces a fundamentally new testing concern not covered by the
existing 8 skills.

### 8.3 How to Avoid Governance Bloat

| Mechanism | How It Prevents Bloat |
|-----------|----------------------|
| **Skill composability** | 8 skills cover all testing concerns. New modules extend existing skills, not create new ones. |
| **Tier separation** | T0 invariants are few and stable. T1 guidelines are module-specific. T2 is advisory. Growth happens at T1/T2, not T0. |
| **Over-engineering guard applies to test governance too** | A proposed testing rule that has no concrete violation to prevent is rejected. |
| **Annual governance review** | Testing governance is reviewed annually alongside the main CLAUDE.md review. Unused rules are pruned. |
| **Fitness function ROI** | Each fitness function must justify its existence by catching at least one violation per year. Fitness functions with zero catches are candidates for removal. |

### 8.4 Implementation Roadmap

| Phase | Scope | Prerequisite |
|-------|-------|-------------|
| **Phase 1: Foundation** | Implement `testing/governance`, `testing/harness`, `testing/concurrency`. Add FF-T01 through FF-T10. Apply to all existing test projects. | None |
| **Phase 2: Persistence** | Implement `testing/persistence`. Create Dapper test project and `DapperTestFixture`. Converge EF tests to `RepositoryFactory` pattern. | Phase 1 |
| **Phase 3: Specialized** | Implement `testing/cache`, `testing/observability`. Add Telemetry Collector pattern. Extend cache tests with `FakeTimeProvider`. | Phase 1 |
| **Phase 4: Advanced** | Implement `testing/eda`, `testing/ai-safety`. Add Spec Fuzzer and Failure Injection System. Add Deterministic Seed System. | Phase 2, Phase 3 |
| **Phase 5: Conformance** | Full cross-provider conformance suite. Dapper at beta quality. All 12 packages have test projects. | Phase 4 |

---

## Appendix A: Updated CLAUDE.md Skill Inventory

After this plan is implemented, the skill inventory in Section J becomes:

| Area | Count | Skills |
|------|-------|--------|
| governance | 5 | abstraction-leakage-detector, dependency-direction-enforcer, over-engineering-guard, test-contract-enforcer, concurrency-safety |
| api-contract | 2 | public-surface-diff, breaking-change-pipeline |
| persistence | 3 | provider-convergence, expression-translation-safety, query-shape-validator |
| performance | 2 | compiled-query-stability, cache-correctness |
| distributed-systems | 2 | event-contract-stability, failure-mode-validator |
| observability | 1 | observability-standards |
| ai-usability | 2 | api-design-standards, cognitive-load-budget |
| architecture | 4 | system-simplifier, abstraction-designer, agent-experience-designer, hot-path-optimizer |
| evolution | 2 | feature-flag-lifecycle, api-currency-verifier |
| **testing** | **8** | **harness, concurrency, cache, persistence, eda, ai-safety, observability, governance** |

**Total: 31 skills across 10 concern areas.**

---

## Appendix B: Updated Execution Order

```
1. governance/*          — runs first, veto-capable
2. architecture/*        — runs second, counter-proposals
3. api-contract/*        ]
   persistence/*         ]
   performance/*         ] — runs third, validates the change
   distributed-systems/* ]
   observability/*       ]
   ai-usability/*        ]
   testing/*             ]  ← NEW: validates test quality
4. evolution/*           — runs last, plans rollout
```

---

## Appendix C: Conflict Resolution Update

Updated veto hierarchy (extends Section J Step 3):

| Layer | Power |
|-------|-------|
| governance/* | Absolute veto |
| api-contract/* | Conditional veto |
| persistence/* | Conditional veto |
| **testing/*** | **Conditional veto (test code only)** |
| architecture/* | Counter-proposal |
| evolution/* | Advisory |

Testing skills have conditional veto power over test code. They cannot
veto production code. If a testing skill and a governance skill conflict
on the same test code, the governance skill wins (per Section J Step 1:
Constitution wins).

---

## Appendix D: Self-Audit Checklist

This plan was verified against the hard constraints in the prompt:

| Constraint | Status | Evidence |
|------------|--------|----------|
| Does NOT redefine existing sections A-J | PASS | Section 2 is labeled K. All references use "EXTENDS" language. |
| Does NOT duplicate Tier definitions | PASS | K.1/K.2/K.3 explicitly state "EXTENDS D.1 Tier X". |
| Does NOT introduce conflicting rules | PASS | Section 7.1 analyzes all potential conflicts and resolves them. |
| Everything is enforceable or testable | PASS | Every T0/T1 rule maps to a skill with detection method. T2 rules are advisory. |
| Aligns with DDD boundaries | PASS | Section 3.1 (Domain) enforces pure, side-effect-free tests. Section 3.2 (Application) enforces boundary mocking rules. |
| Aligns with CQRS separation | PASS | Section 3.2 enforces query-no-write and command-through-pipeline. |
| Aligns with persistence abstraction | PASS | Section 3.3-3.7 respects provider boundaries. |
| Aligns with progressive evolution | PASS | Section 8.4 defines phased rollout. Section 8.2 defines plugin model. |
| No governance bloat | PASS | Section 8.3 defines 5 mechanisms to prevent bloat. |
| No ambiguity | PASS | Every rule has a Tier, an enforcing skill, and a detection method. |
