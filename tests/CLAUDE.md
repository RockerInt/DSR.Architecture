# tests/CLAUDE.md — Testing Subsystem

Moved from the root CLAUDE.md Section K. Loads when working under `tests/`.
Sections A–J of the root CLAUDE.md, and §R while Recovery Mode is active, remain authoritative.

## K. Testing Subsystem

Testing governance ensures the test estate is architecturally sound.
A flaky, non-deterministic, or implementation-coupled test suite is worse
than no tests — it creates false confidence.

This section EXTENDS the Tier 0 / Tier 1 / Tier 2 model from Section D.1.
Full enforcement is delegated to `testing/*` skills. Module-specific rules
and cross-cutting patterns are defined in
`docs/Claude/Testing-Governance-Plan.md`.

**Scope:** "Test code" means files in projects under `tests/` matching
`*.Tests`. Includes test infrastructure in `Infrastructure/` subdirectories.

### K.1 Adoption Mode

| Scope          | Policy                                                                           |
|----------------|----------------------------------------------------------------------------------|
| New tests      | Full compliance with K.2–K.6. Violations produce REJECT.                         |
| Existing tests | Grandfathered. Violations tracked in `ARCHITECTURE_BACKLOG.md` but NOT blocking. |

**Compliance trigger:** an existing test becomes subject to K.2–K.6 when
any diff modifies its test logic (assertions, setup, teardown, or test
method body). Formatting-only and comment-only changes do not trigger.

### K.2 Tier 0 — Testing Invariants (EXTENDS D.1 Tier 0)

Inviolable. A test that violates any of these is rejected.

**Deterministic execution.**

- K.2.1 — All test randomness from a seeded source. `Random()`,
  `Guid.NewGuid()`, `DateTime.Now` FORBIDDEN. Seed logged to
  `ITestOutputHelper` at test start. → `testing-concurrency`
- K.2.2 — No timing-dependent assertions. Use `TaskCompletionSource` or
  `FakeTimeProvider`, never `Task.Delay` + threshold.
  → `testing-concurrency`
- K.2.3 — Test ordering independence. Every test passes alone, in any
  order, in parallel. `[Collection]` requires a justification comment
  citing the shared resource. → `testing-concurrency`

**Isolation of shared state.**

- K.2.4 — No shared mutable state between test methods. Fixtures provide
  read-only infrastructure only (connection strings, container refs).
  → `testing-harness`
- K.2.5 — Unique database per test method for persistence tests. Mechanism:
  `Guid.NewGuid()` suffix (EF), `CreateUniqueDatabase()` (Mongo), unique
  schema (Dapper). → `testing-persistence`
- K.2.6 — No `static` mutable fields in test classes. Permitted: `readonly`,
  `const`, fixture references. → `testing-concurrency`

**No silent failures.**

- K.2.7 — FluentAssertions for all assertions. Raw `Assert.True(condition)`
  FORBIDDEN — non-diagnostic failure output. → `testing-governance`
- K.2.8 — No catch blocks that swallow exceptions. Every catch in test code
  must rethrow or assert on the exception type explicitly.
  → `testing-governance`
- K.2.9 — No `[Fact(Skip)]` or `[Theory(Skip)]` without a tracking issue
  ID matching pattern `[A-Z]+-\d+` in the skip reason.
  → `testing-governance`

**Persistence correctness boundaries.**

- K.2.10 — Integration tests use Testcontainers exclusively. EF
  `InMemoryDatabase` permitted only for specification evaluator unit tests.
  EXTENDS `test-contract-enforcer` rule 2. → `testing-persistence`
- K.2.11 — Conformance suites cover all three providers per abstraction
  method. EXTENDS Section C Rule 4. → `testing-persistence`
- K.2.12 — Transaction tests assert on commit, rollback, AND concurrent
  modification paths. → `testing-persistence`

**Distributed system correctness.**

- K.2.13 — Idempotency tests deliver the same event at least twice, assert
  identical state after both deliveries. Single-delivery tests do not prove
  idempotency. → `testing-eda`
- K.2.14 — Retry tests exercise the full retry chain with deterministic
  failure injection (`if (callCount < N) throw`). No random failures.
  → `testing-eda`
- K.2.15 — Eventual consistency tests use bounded polling (interval +
  timeout + diagnostic message on failure). `Task.Delay(N)` + single check
  FORBIDDEN. → `testing-eda`

### K.3 Tier 1 — Testing Guidelines (EXTENDS D.1 Tier 1)

REJECT unless justified with explicit trade-off analysis in PR description.

- K.3.1 — Test infrastructure lives in `Infrastructure/` within each test
  project. → `testing-harness`
- K.3.2 — Test factories produce complete, valid aggregates.
  → `testing-harness`
- K.3.3 — No production service construction via `new`. Use DI, factories,
  or builders. → `testing-governance`
- K.3.4 — I/O-crossing tests assert on emitted OpenTelemetry spans.
  → `testing-observability`
- K.3.5 — Performance changes require BenchmarkDotNet baselines. Delegates
  to `hot-path-optimizer` per `test-contract-enforcer` rule 4.
- K.3.6 — Domain aggregates with ≥4 validation rules SHOULD have
  property-based tests. → `testing-ai-safety`
- K.3.7 — Specification fuzz tests execute against real providers via
  Testcontainers, not in-memory. → `testing-ai-safety`

### K.4 Tier 2 — Flexible Practices (EXTENDS D.1 Tier 2)

Non-blocking. PROPOSE only.

- K.4.1 — Test naming: `{Method}_Should{Behavior}_When{Condition}` or
  equivalent. Consistency within a class required.
- K.4.2 — Test categories via `[Trait("Category", "...")]`: `Unit`,
  `Integration`, `FitnessFunction`, `Conformance`, `Performance`,
  `Regression`.
- K.4.3 — Related tests group under nested classes when file exceeds
  200 lines.

### K.5 Testing Forbidden Patterns (EXTENDS Section F)

Apply to test code (files in `tests/*.Tests/`). Each pattern maps to its
enforcing skill.

1. No `Thread.Sleep`. Use `Task.Delay` with `CancellationToken` or
   `FakeTimeProvider.Advance()`. → `testing-concurrency`
2. No `DateTime.Now` / `DateTimeOffset.UtcNow`. Use `TimeProvider`.
   → `testing-concurrency`
3. No `Environment.SetEnvironmentVariable`. Leaks across parallel tests.
   → `testing-concurrency`
4. No hardcoded connection strings. Fixtures or environment only.
   → `testing-harness`
5. No `Task.Run` wrapping synchronous test setup.
   → `testing-concurrency`
6. No `new Random()` without explicit seed parameter.
   → `testing-concurrency`
7. No `async void` test methods. Use `async Task`.
   → `testing-governance`

### K.6 Module Rules (Summary)

Full enforcement delegated to `testing/*` skills. These are stubs.
Tier annotated: `[T0]` = invariant (REJECT), `[T1]` = guideline (REJECT
unless justified).

| Module         | Key Rules                                                                  | Skill(s)                                    |
|----------------|----------------------------------------------------------------------------|---------------------------------------------|
| Domain         | [T0] Pure, zero I/O. `ValidationCollector` required. [T1] Property-based.  | `testing-governance`, `testing-ai-safety`   |
| Application    | [T0] Mock persistence, not domain. Commands via pipeline.                  | `testing-governance`                        |
| Specifications | [T0] Round-trip translation, all providers. [T1] Composition fuzz.         | `testing-persistence`, `testing-ai-safety`  |
| Cache          | [T0] `FakeTimeProvider` for TTL. Invalidation idempotency. Read-side only. | `testing-cache`                             |
| EF Core        | [T0] Testcontainers for integration. InMemory for evaluator units only.    | `testing-persistence`                       |
| MongoDB        | [T0] Replica-set Testcontainers. Unique DB per test. TOCTOU shared DB.     | `testing-persistence`                       |
| Dapper         | [T0] Testcontainers with SQL Server. `SqlExpressionVisitor` coverage.      | `testing-persistence`                       |
| EDA            | [T0] Events ≥2x for idempotency. Deterministic failure. Bounded polling.   | `testing-eda`                               |

### K.7 Testing Skills (EXTENDS Section J)

New concern area `testing` with 8 skills. Total: 32 skill files in 11 folders (including `orchestration/`).

| Area        | Skills                                                                              |
|-------------|-------------------------------------------------------------------------------------|
| testing (8) | testing-harness, testing-concurrency, testing-cache, testing-persistence, testing-eda, testing-ai-safety, testing-observability, testing-governance |

**Execution order:** Third execution group, alongside `persistence/*`,
`performance/*`, `distributed-systems/*`, `observability/*`, `ai-usability/*`.

**Veto power:** Conditional veto on test code only. Cannot veto production
code. Governance skills override testing skills on the same code
(Section J Step 1).

**Boundary with `test-contract-enforcer`:** Test existence and coverage →
`test-contract-enforcer`. Test quality and invariant compliance →
`testing/*`. A change triggers both: `test-contract-enforcer` verifies
tests were added; `testing/*` verifies those tests are structurally correct.

**Structural rule:** Test projects MUST NOT reference other test projects.
Each test project is self-contained with its own infrastructure.
