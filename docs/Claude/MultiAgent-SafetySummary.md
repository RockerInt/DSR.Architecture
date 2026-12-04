# MultiAgent Safety Summary — Stage 6 Production Readiness

**Run:** 2026-04-27

Authority order (unchanged): **Constitution (CLAUDE.md §A–D) > Skills (§J, §K) > Orchestration pipeline > Runtime layer (passive)**.

---

## 1. Constitutional Compliance (§A–D)

| Section | Status |
|---------|--------|
| §A.1 Protect public API surface | PASS — zero public delta |
| §A.2 Dependency direction | PASS |
| §A.3 Cross-provider consistency | PASS |
| §A.5 Debt prevention | **PASS — strengthened** (host-start automation closes the last operational debt) |
| §A.6 Proactive simplification | PASS — single `IHostedService` registration; no new abstraction |
| §B Decision Tiers | T1 (additive internal types + DI registration). No T2+/T3 |
| §C.1–C.5 | PASS / NEUTRAL / N/A |

---

## 2. Pipeline Gate Evidence

| Gate | Outcome |
|------|---------|
| Gate 1 | PASS — verbatim `APPROVED MACRO PLAN` + Stage 6 scope |
| Gate 2 | PASS |
| Gate 3 | PASS |
| Gate 4 | PASS (APPROVE) |
| Gate 5 | PASS (READY) |

---

## 3. Stage-6 Constraint Compliance

| Constraint | Mechanism |
|-----------|-----------|
| DO NOT modify architecture | Stage 6 adds two internal types and one registration block. No prior step artifact altered substantively. |
| DO NOT introduce new abstractions | `NatsStartupHostedService` implements existing `IHostedService` (BCL); `NatsStartupRequestSource` is a plain accumulator class — no new interface. |
| DO NOT weaken guards | All Stage-5 guards still active. New observability tests strengthen `observability/observability-standards`. |

---

## 4. TASK 1 — Host startup safety

| Concern | Mechanism |
|---------|-----------|
| Orchestrator runs at app start | `IHostedService.StartAsync` invokes `_orchestrator.RunAsync` |
| Application fails on startup failure | `try/catch` rethrows after `LogStartupFailed` at `Critical`; abort propagates per `IHostedService` contract |
| Successful start observable | `Result` property cached on the hosted service for downstream consumers |
| StopAsync correctness | No-op (lifecycle owned by underlying connection manager) |
| RequestSource accumulator | Plain mutable list-of-T per category; `Build` produces a fresh `StartupRequest` snapshot |

---

## 5. TASK 2 — End-to-end safety

| Concern | Mechanism |
|---------|-----------|
| Tests don't fail on Docker absence | `Skip.IfNot(_dockerAvailable, ...)` first line of each test; skip via `Xunit.SkippableFact` |
| Container cleanup | `IAsyncLifetime.DisposeAsync` only disposes when `_dockerAvailable` is true (avoids double-fault) |
| No silent test failures | Every assertion uses `.Should()` with diagnostic message; bounded with `WaitAsync(TimeSpan)` |
| Test isolation | Each test creates its own `NatsConnection` + subscription; container is per-class but tests subscribe to distinct subjects |

---

## 6. TASK 3 — Observability safety

| Concern | Mechanism |
|---------|-----------|
| Required attributes complete | `AssertAllPresent` helper iterates required-key arrays per surface |
| Operation values pinned | Literal-string assertions for `publish` / `receive` / `dlq` |
| Cross-provider key alignment | Literal-string assertions for `messaging.system`, `messaging.destination.name`, `messaging.operation` (Kafka-parity) |
| Determinism | Snapshot-equivalence check across two enrichment calls |
| Optional attributes correctly absent | `EnrichPublish_*Stream_Is_Null` asserts `messaging.nats.stream` is absent when not provided |

---

## 7. Architectural Invariants — final check

| Invariant | Status |
|-----------|--------|
| All five Cardinal Rules pass | PASS |
| Public surface unchanged | PASS — zero new public symbols this stage |
| `NatsConnectionContext` first-write-wins | PASS (preserved from Stage 5) |
| Bootstrap cycle resolved | PASS (preserved from Stage 5) |
| `OptionsRuntimeIsolationGuard` enforced | PASS (preserved from Stage 5) |
| JetStream `StreamName` explicit | PASS (preserved from Stage 5) |
| Three-phase orchestrator fail-fast | PASS (preserved from Step 23) |
| Mode-bound factories at registration time | PASS (preserved from Step 24) |
| Capability materialized OUT into type identity | PASS (preserved from Steps 18/19/20/21) |

---

## 8. Testing Governance (§K)

| Rule | Status |
|------|--------|
| K.2.1 Deterministic | PASS — unit tests are pure; e2e tests use bounded waits |
| K.2.2 No timing-dependent assertions | PASS — `WaitAsync(TimeSpan)` not `Task.Delay + assert` |
| K.2.3 Ordering independence | PASS |
| K.2.4 Fixture state isolation | PASS — per-class container; per-test subjects |
| K.2.7 FluentAssertions | PASS |
| K.2.8 No swallowing catches | PASS — `try/catch` in `InitializeAsync` records `_dockerAvailable = false` and tests then explicitly Skip |
| K.2.10 Integration tests use Testcontainers | PASS |
| K.5.7 No `async void` | PASS |
| K.7 No test-project cross-reference | PASS |

---

## 9. Forbidden Patterns (§F)

| Pattern | Status |
|---------|--------|
| `dynamic` | PASS |
| Sync-over-async | PASS |
| `Newtonsoft.Json` | PASS |
| `Helper` / `Util` / `Manager` / `Common` | PASS |
| Boolean parameters in new public methods | PASS — zero new public methods |

---

## 10. Skill Decision Log

- `governance/abstraction-leakage-detector` — no finding.
- `governance/dependency-direction-enforcer` — no finding.
- `governance/over-engineering-guard` — no finding (single hosted service + accumulator).
- `governance/test-contract-enforcer` — PASS — 17 new tests covering all three TASKs.
- `governance/concurrency-safety` — PASS — `ConfigureAwait(false)` in StartAsync; no fire-and-forget.
- `api-contract/public-surface-diff` — zero delta.
- `distributed-systems/failure-mode-validator` — **PASS — strengthened**.
- `distributed-systems/event-contract-stability` — PASS.
- `observability/observability-standards` — **PASS — strengthened** (per-surface attribute completeness pinned).
- `architecture/system-simplifier` — PASS.
- `testing/harness` / `governance` / `concurrency` / `eda` — PASS.

**No conflicts. No vetoes. No outstanding REQUIRE.**

---

## 11. Non-Interference Verification

| Path | Touched |
|------|---------|
| Kafka provider | **No** |
| `EDA.Abstractions` | **No** |
| `CLAUDE.md` | **No** |
| `.claude/agents/` / `skills/` / `runtime/` / `memory/` / `telemetry/` | **No** |
| Test csproj | **No** (no new package refs) |
| Step 12–24 substantive logic | **No** (only `NatsTransportBuilder.Build` registration block extended) |

Files modified this stage:
1. `src/.../Startup/NatsStartupHostedService.cs` (new)
2. `src/.../Configuration/NatsTransportBuilder.cs` (registration block + 2 lines)
3. `tests/.../Startup/NatsStartupHostedServiceTests.cs` (new)
4. `tests/.../EndToEnd/NatsProviderEndToEndTests.cs` (new)
5. `tests/.../Telemetry/ObservabilityVerificationTests.cs` (new)
6. `.claude/orchestration/context.json`
7. Four `docs/Claude/MultiAgent-*.md` governance outputs

---

## 12. Reversibility

Revert = remove three new test files + one new production file + two-line registration delta + state file. No DB, no interface, no package change.

---

## 13. Risks

- **Hosted-service auto-start** — when registered with the host, the orchestrator runs at every app start. Operationally correct but means a misconfigured options binding will fail the app at start (expected behavior). Documented in `LogStartupFailed`.
- **NATS.Net 2.5 API surface assumptions** — unchanged from prior steps.
- **Testcontainers availability in CI** — if the CI environment lacks Docker, e2e tests skip cleanly. No false FAIL.
- **Scenario 4 (JetStream ack reachability)** — bounded; full ack/nak/term cycle is unit-tested at Step 21. Driving a full JetStream stream + consumer + ack pipeline is out of Stage 6 scope.

---

## 14. Deferred (tracked, all were non-blocking)

- **W2 — DLQ writer bypasses bindings** (Stage-4 audit) — intentional Kafka-parity choice; remains.
- **W4 — file-path-tied source-text scans** (Stage-4 audit) — works in repo; brittle in NuGet-consumer scenarios; remains.
- **Full JetStream end-to-end ack/nak/term cycle in integration suite** — out of Stage 6 scope.

---

## 15. Final Verdict

**Stage 6: CLOSED, with the open items listed below.** (Corrected by FS-NATS-CLOSE; the original verdict overstated coverage.)

- System starts automatically.
- Runtime behavior validated by the NATS test suite as delivered:
  - Core publish -> consume round trip against a real broker (Scenario 1).
  - DLQ emission with byte-identical body and four dead-letter headers (Scenario 3).
  - JetStream ack, nak and term verified against broker state (pending count, redelivery, termination advisory). Settlement is driven through the host's per-message entry point, `ProcessMessageAsync`.
  - Assert-mode startup discovery against a live JetStream broker: missing stream, missing consumer and a positive control (Scenario 5).
  - Publisher error classification (Scenario 2) by the existing `Classify_NatsException_*` and `Classify_InvalidOperationException_*` unit tests in `Bus/NatsCoreEventPublisherTests.cs`; the duplicate `Scenario2_*` tests were removed.
- Observability verified across all enrichment surfaces.
- All Cardinal Rules PASS.
- Public surface unchanged (additive only).

Docker gating: locally, tests skip without Docker with a reason carrying `TESTING-ENV-001`; in CI (`CI` set) they never skip, and the NATS CI step fails on any skipped test (`--fail-on-skipped`, with a probe that proves the flag works).

Open items, not covered or not resolved:

- **`UNIFICATION-003`:** the JetStream background consume loop (the runner) is NOT covered by this suite. Settlement is verified only through `ProcessMessageAsync`. The suite makes no claim of end-to-end consume-loop coverage.
- **`CORRECTNESS-001`:** `NatsInfrastructureDiscoverer` reports any `NatsJSException` as "not found". The fix is an L3 decision and is deferred.
- **`TESTING-OBSERVABILITY-001`:** the broker-crossing NATS tests do not assert on OpenTelemetry spans (K.3.4).
- **`SIMPLIFICATION-005`:** one Testcontainers broker per test (8 end-to-end, 6 connection-manager); a per-class fixture is proposed.

Gate 4 = APPROVE. Gate 5 = READY.

The NATS provider is not declared free of blockers while `UNIFICATION-003` and `CORRECTNESS-001` are open.

---

<!-- run:exec-4b31d681-3469-4eb4-a016-f3015e0e2735 -->
## Run FS-NATS-CLOSE — Safety Summary

Run `feat-3f9c0203314f`. Macro Plan v4 (`3414c263…`), approved through delegated Gate 1 (macro-approver APPROVE, L1, iteration 2 of 3). Micro Plan v3 (`5e32b80e…`), the second remediation.

### Auditor Final Decision
APPROVE. The re-audit after the v3 remediation closed the first audit's CONDITIONAL_APPROVE: RA1–RA3 are DONE. AC6 is met in substance: the duplicate `Scenario2_*` tests were removed, and the existing `Classify_*` Unit tests carry Scenario 2.

### Tier Mapping (verbatim from the auditor report)
- T0: [C.1 dependency direction — PASS; C.2 provider concepts — PASS; C.3 public surface / src unchanged — PASS; C.4 parity — PASS; C.5 deprecation — PASS (none); K.2.1 seeded randomness and seed logging — PASS; K.2.2 no timing assertions — PASS; K.2.3/K.2.4 isolation (per-test container, per-test names) — PASS; K.2.6 no static mutable fields — PASS; K.2.7 FluentAssertions — PASS; K.2.8 catches (6 typed, now propagating the exception; 2 rethrow) — PASS; K.2.9 skip tracking id TESTING-ENV-001 — PASS; K.2.10 Testcontainers — PASS; K.2.15 bounded polling — PASS; K.5.1–K.5.7 — PASS; FF-T01 — PASS (static plus run evidence 1/1); AC10 closure scan — PASS]
- T1: [K.3.1 test infrastructure in `Infrastructure/` — PASS (moved); testing-governance HC4 public `NatsBrokerTestBase` — PASS (justified, CS0060 / xUnit1000, not package surface); K.3.3 direct construction of provider internals — PASS (justified, Option D; PR-description copy is a post-gate orchestrator obligation); K.3.4 span assertions — deferred with tracking id TESTING-OBSERVABILITY-001; FeatureSpec AC6 — MET in substance (removal bias); public API surface growth — none; new framework abstractions — none]
- T2: [Diffs.md / GeneratedFiles.md historical `Scenario2_*` references — PROPOSE a note in this run's appended sections; FF-T01 remedy wording for CS0060-forced base classes — PROPOSE; closure scan should skip doc comments — PROPOSE; one container per test — tracked as SIMPLIFICATION-005; a throwing `DisposeAsync` in the rethrow catch hides the start exception — advisory, accepted; local NuGet audit warnings break the documented strict-build command — PROPOSE backlog entry; governance-tooling changes (`.claude/`, `CLAUDE.md`) in a separate commit — PROPOSE; one overlong doc-comment line — advisory]

### Gate 5
- Verdict: **READY**. Gate 5 PASS, with the reason "WARN accepted: only environmental (suppressed) failures".
- `gate.json`:
  - `outcome` WARN, `mode` strict
  - counts: HIGH 42, MEDIUM 91, LOW 115, NONE 114, failures 60 (all NO_TEST_PROJECT)
  - regressions: newNone 0, downgrades 0, newGenuineFailures 0, newEnvironmentalFailures 12
- The IEG step inside Gate 5 reported FAIL, because its changeset is every `src/*.cs` file (422), not this run's diff. QGS strict classified those failures as environmental. This run changes no file under `src/`.
- Steps: restore, the strict build with `--no-restore`, the solution tests, and the NATS test project (395/395, `notExecuted=0`) all exited 0.

### Coverage statement
- JetStream settlement (ack, nak, term) is verified through the host's per-message entry point, `ProcessMessageAsync`, against real broker state.
- The JetStream background consume loop (the runner) is **not** covered by this suite (`UNIFICATION-003`). This record does not claim end-to-end consume-loop coverage.
- Open items: `UNIFICATION-003`, `CORRECTNESS-001`, `TESTING-OBSERVABILITY-001` and `SIMPLIFICATION-005`.
<!-- /run:exec-4b31d681-3469-4eb4-a016-f3015e0e2735 -->
<!-- run:exec-ffd5f0b8-c0d2-441d-89bc-9bfea00a21a0 -->
## Run FS-RETRY-DETERMINISM — Safety Summary

Run `feat-07fdee2fed47`. Macro Plan v2 (`6af5c0b5…`), approved through delegated Gate 1 (macro-approver APPROVE, L1, after one REVISE). Micro Plan v2 (`9aaa561a…`), the first remediation.

### Auditor Final Decision
APPROVE. The re-audit closed the first audit's CONDITIONAL_APPROVE: its single Required Action (FS criterion 8 per-test labels in RetryChainTests.cs) is DONE. Criterion 12 (the PR's "Unit & Integration Tests" check) is deferred to the PR and not attested by the audit.

### Tier Mapping (verbatim from the auditor report)
- T0: [K.2.2: wall-clock assertions removed, closure scan has no match, PASS; K.2.8: ConvergenceAwaiter swallowing catch fixed, FailureInjector.cs catch scan has no match, PASS; K.2.14: deterministic counter-based schedules plus the criterion 8 labelling on every RetryChainTests test and the three RetryAsync tests, PASS; §C.1–C.5 untouched, PASS; scope: every changed file (ARCHITECTURE_BACKLOG.md, InProcessRetryExecutor.cs, RetryChainTests.cs, FailureInjectionTests.cs, FailureInjector.cs) is in Micro Plan v1 or v2 Files and in FS criterion 14, with no src/, .github/, .sln or csproj changes]
- T1: [no public surface growth and no new abstractions, PASS; K.3.1 infrastructure placement and visibility, PASS; no performance-relevant change]
- T2: [duplicated `/// <summary>` opener at RetryChainTests.cs:167, PROPOSE an L0 cleanup; IEG tiers: RetryChainTests HIGH→HIGH, FailureInjectionTests HIGH→HIGH, NatsTestEnvironmentTests (run-only) NONE→NONE, none degraded]
- Orchestrator note on the T2 item: lines 166–169 of RetryChainTests.cs hold a single well-formed `<summary>` block; no duplicated opener was found.

### Gate 5
- Verdict: **READY**. Gate 5 PASS, with the reason "WARN accepted: only environmental (suppressed) failures".
- `gate.json`:
  - `outcome` WARN, `mode` strict
  - counts: HIGH 42, MEDIUM 91, LOW 115, NONE 114, failures 60
  - regressions: newNone 0, downgrades 0, newGenuineFailures 0, newEnvironmentalFailures 12
- The IEG step inside Gate 5 reported FAIL because its changeset is every `src/*.cs` file (422), not this run's diff. QGS strict classified those failures as environmental. This run changes no file under `src/`.
- Steps: restore, the strict build with `--no-restore`, the solution tests and the EF test project (`--test-project`) all exited 0.

### Determinism evidence
- 20 consecutive local runs: EF `ResilienceScenarioTests` 17/17 each, Eda `RetryChainTests` 11/11 each (first pass; the remediation delta is comment-only).
- Closure scan (FS criterion 10): no `Stopwatch`, `.Elapsed` or `DateTime(Offset).(Utc)Now` in the three files; no bare `catch {` in FailureInjector.cs.
- Open items: `TESTING-DETERMINISM-001`, `TESTING-GOVERNANCE-001` (High), `TESTING-GOVERNANCE-002`, `TESTING-BUILD-001`.
<!-- /run:exec-ffd5f0b8-c0d2-441d-89bc-9bfea00a21a0 -->
<!-- run:exec-3bb24864-ace2-42bf-92e3-192326109ff5 -->
## Run FS-NATS-CI-PULL — Safety Summary

Run `feat-cfcd482aea51`. Macro Plan v1 (`ec57d668…`), approved through delegated Gate 1 (macro-approver APPROVE, L1, first review). Micro Plan v1 (`bfcff461…`), no remediation.

### Auditor Final Decision
APPROVE, with no Required Actions. All nine FeatureSpec criteria were audited; criterion 7 (CI evidence on the PR) cannot be verified before the PR runs and is not attested by the audit.

### Tier Mapping (verbatim from the auditor report)
- T0: [Cardinal Rules C.1-C.5: PASS (no src/, project-reference or public-surface change, no deprecation); testing-governance and testing-harness Tier 0 constraints (no public test types, no Skip, no async void, no empty catch): PASS]
- T1: [Public API surface growth: none; new abstractions: none (one internal const holder); performance: no hot-path change; IEG tiers: NatsConnectionManagerIntegrationTests.cs MEDIUM->MEDIUM, NatsProviderEndToEndTests.cs (run only) MEDIUM->MEDIUM, NatsTestEnvironmentTests.cs (run only) NONE->NONE, no DEGRADED rows; NONE/LOW rows (ci.yml, ARCHITECTURE_BACKLOG.md, NatsTestImage.cs) carry the justification bullets Gate 3 requires]
- T2: [Advisory: the CI extraction couples to the C# source text. The format check and fail-on-empty contain this, and the doc comment in NatsTestImage.cs warns editors. Advisory: the backlog note is one bullet wrapped over two physical lines, which is within the intent of criterion 8's "one line". Advisory: SIMPLIFICATION-005 (shared broker per test class) is still the structural fix for the per-test container cost. Pending: criterion 7 (CI evidence on this change's PR: the "Integration Tests (Testcontainers)" check is green, the pre-pull log shows nats:2.9.25, and "Run NATS Tests" reports 0 failed / 0 skipped) cannot be verified before the PR exists and must be confirmed on the PR run.]

### Gate 5
- Verdict: **READY**. Gate 5 PASS, with the reason "WARN accepted: only environmental (suppressed) failures".
- `gate.json`:
  - `outcome` WARN, `mode` strict
  - counts: HIGH 42, MEDIUM 91, LOW 115, NONE 114, failures 60
  - regressions: newNone 0, downgrades 0, newGenuineFailures 0, newEnvironmentalFailures 12
- The IEG step inside Gate 5 reported FAIL because its changeset is every `src/*.cs` file, not this run's diff. QGS strict classified those failures as environmental. This run changes no file under `src/`.
- Steps: restore, the strict build with `--no-restore` and the solution tests (which include the NATS test project) all exited 0.

### Evidence
- Pinned image: `nats:2.9.25`, the same Docker Hub digest (`sha256:00e8be05…`) as the previous implicit default `nats:2.9`, so the broker under test is unchanged.
- Local: NATS test project 395/395 passed, 0 skipped (`assert-tests-ran.sh --fail-on-skipped` exit 0); the `ci.yml` extraction on the real file prints `nats:2.9.25`; `nats:2.9` appears on exactly one line in `tests/` and `.github/` (the constant); `docker pull nats:2.9.25` succeeds.
- Open items: `SIMPLIFICATION-005` (shared broker per test class).
<!-- /run:exec-3bb24864-ace2-42bf-92e3-192326109ff5 -->
<!-- run:exec-a3b711e0-4b32-47c4-9448-efac71eb616d -->
## Run FS-QGS-A — Safety Summary

Run `feat-d741cbb44f51`.

Gate 1:
- Delegated Gate 1 escalated twice. Macro Plan v1 escalated with C.3 AT_RISK and L3. Macro Plan v2 escalated with C.3 AT_RISK by nature and L3.
- The user then approved Macro Plan v2 (`5eacf1bb…`) manually with the literal phrase.
- In the same message the user confirmed the minor bumps and the release-notes convention.

Micro Plans:
- Micro Plan v1 (`c83b64b9…`) halted in Stage 3 step 2. Testcontainers 4.14.0 breaks test `.cs` files, which are out of scope.
- The user chose Option A (SSH.NET pins), and remediation produced Micro Plan v2 (`d542aa39…`).

### Consumer-visible dependency changes (accepted by the user in writing)
| package | version | dependency change | fixes |
|---------|---------|-------------------|-------|
| Dsr.Architecture.Infrastructure.Persistence.Mongo | 1.0.7 -> **1.1.0** (minor) | MongoDB.Driver 3.6.0 -> 3.9.0, MongoDB.Bson 3.6.0 -> 3.9.0 (transitively SharpCompress 0.30.1 -> 0.48.1, Snappier 1.0.0 -> 1.3.1) | GHSA-6c8g-7p36-r338, GHSA-pggp-6c3x-2xmx |
| Dsr.Architecture.Infrastructure.Persistence.Dapper | 1.0.0 -> **1.1.0** (minor) | Microsoft.Data.Sqlite 10.0.3 -> 10.0.13 (SQLitePCLRaw 2.1.11 -> 2.1.13); Microsoft.Data.SqlClient 6.0.2 -> 6.1.8 (System.Security.Cryptography.Pkcs 9.0.4 -> 9.0.21 via SqlClient's net9.0 dependency group) | GHSA-2m69-gcr7-jv3q, GHSA-846f-f764-76mx, GHSA-2fmv-rv2c-59x7 |
| Dsr.Architecture.Result | unchanged | BannedApiAnalyzers 3.11.0 -> 4.14.0 (PrivateAssets=all, development-only; same version that already resolved) | NU1603 analyzer drift |

**Action required, as carried in the packages' `PackageReleaseNotes`:**
- **Mongo, CSHARP-5629 (driver 3.9.0).** A consumer entity whose member named `Id` carries `[BsonElement]` with a name other than `_id` is no longer mapped as the document id. Switch to `[BsonId]`, or declare the id in a class map. The framework's `MongoEntity` and `IMongoEntity` use `[BsonId]` and are unaffected.
- **Dapper, Microsoft.Data.SqlClient 6.1 SqlDecimal conversion change.** Consumers that read SQL Server decimal values through this provider should review SqlDecimal conversions and re-test.

Versioning: CLAUDE.md §E.3 gives a patch bump for a zero ApiCompat diff. §B Risk Management item 3 forbids silent semantic changes, so the dependency-driven behaviour changes take a minor bump. The auditor logged this tension and resolved it in favour of §B. The user confirmed it.

Test-only changes, not visible to consumers:
- Exact direct `SSH.NET` 2026.0.0 in NATS.Tests, Mongo.Tests and EF.Tests. This is a new direct reference, not a major crossing of an existing one. It fixes GHSA-mggc-4xg6-vcxf and GHSA-q939-rpr3-3284.
- Exact `System.Security.Cryptography.Pkcs` 9.0.21 in EF.Tests.
- EF.Tests `WarningsNotAsErrors` for CS0618 and CS0162 (TESTING-BUILD-001). The warnings stay visible.

### Auditor Final Decision
APPROVE, with no Required Actions.

### Tier Mapping (verbatim from the auditor report)
- T0: [C.1 dependency direction: PASS; C.2 provider containment: PASS; C.3 wire protocol: AT_RISK but handled (C# delta zero, dependency changes versioned as minor with release notes, user-accepted); C.4 parity: PASS (no abstraction change); C.5 deprecation: PASS (none); expression-translation-safety: N/A; compiled-query-stability: N/A]
- T1: [Public API surface growth: none; New abstractions: none; Performance regressions: none claimed or measured (no hot-path code); Complexity: +3 direct test-only SSH.NET references, +1 test-only Pkcs pin, +1 WarningsNotAsErrors entry, each with a recorded removal path. Justified.]
- T2: [PROPOSE: backlog item for the empty Persistence.Conformance.Tests project (parity evidence gap, test-contract-enforcer HC3). PROPOSE (optional wording): Dapper release note "Pkcs 9.0.21 on net9.0" could read "via SqlClient's net9.0 dependency group". Health signal: Mongo provider and Utilities now publish different MongoDB.Bson floors (3.9.0 vs 3.6.0); known debt, not extended.]

### Gate 5
- Verdict: **READY**. Gate 5 PASS, with the reason "WARN accepted: only environmental (suppressed) failures" (gate-5-run-28).
- `gate.json`:
  - `outcome` WARN, `mode` strict
  - counts: HIGH 42, MEDIUM 91, LOW 115, NONE 114, failures 60
  - regressions: newNone 0, downgrades 0, newGenuineFailures 0, newEnvironmentalFailures 12 (Kafka and Dapper NO_TEST_PROJECT, FS-QGS-B)
- The steps restore, the strict build, the solution tests and the EF.Tests run all exited 0. IEG exited 2 because its changeset is every `src/*.cs` file. QGS strict classified that result as environmental.

### Evidence
- Vulnerability scan: `dotnet list package --vulnerable --include-transitive` reports no vulnerable packages for every project in `src/Dsr.Architecture.sln`, EF.Tests, Conformance.Tests and Dsr.Qgs.Tests. All seven advisories are gone.
- Restore: no NU1603 for Result, and no NU1608 for any touched package. Only the out-of-scope Test.Sdk 17.15.0 NU1603 and Analyzers.Tests NU1701 remain.
- IEG workspace: 6 diagnostics, all in out-of-scope test projects (Analyzers.Tests NU1701 ×3, Test.Sdk NU1603 ×3). There are 0 for Dapper, Mongo and Result; before this change they had 5.
- Tests, with 0 failed and 0 skipped for each:
  - NATS 395/395
  - Mongo 78/78
  - EF 108/108 (FitnessFunction 32/32)
  - Application 25/25
  - Dsr.Qgs.Tests 38/38
  - solution `dotnet test` exit 0 (Gate 5)
- The Conformance.Tests project has no tests. Build and scan are its only evidence; the auditor flagged it.
- EF.Tests strict build: restore, then `build -c Release --no-restore -p:TreatWarningsAsErrors=true` exits 0, with CS0618 and CS0162 printed as warnings. The spec's literal command without `--no-restore` would still fail on the out-of-scope Test.Sdk NU1603.
- Known flake: on the first cold run under v1, Mongo.Tests had 4 OptimisticConcurrencyTests server-selection timeouts. It has not reproduced in 6 later full runs. PR CI is the independent cold run.
- Open items:
  - TESTING-DEPS-001 (Testcontainers 4.14 migration)
  - TESTING-BUILD-001 (EF.Tests strict-build errors, now demoted)
  - empty Conformance.Tests project (auditor PROPOSE)
  - Test.Sdk NU1603 and Analyzers.Tests NU1701
<!-- /run:exec-a3b711e0-4b32-47c4-9448-efac71eb616d -->
<!-- run:exec-29817ae0-46e0-48fe-88e1-20e1f7aca268 -->
## Run FS-RELEASE-SAFETY — Safety Summary

Run `feat-ade75bd48854`.

Gate 1: delegated by the user (`DELEGATE GATE 1`, `ctx.py delegate-gate1 --max-iterations 3`). macro-approver returned APPROVE (change level L1, C.1–C.5 PASS) on Macro Plan v1 (`05ed2c0b…`) at iteration 0 of 3, and `ctx.py approve-macro --delegated` re-checked and recorded it. In the same message the user confirmed the ci.yml dry-run job semantics (pass on exit 2, fail on self-test failure or exit 1), deletion of the 13 manual publish workflows, and the tag scheme `release/YYYY.MM.DD[.N]`.

Gates 2 and 3: PASS (29 rows, all expected tier NONE with justification; every file outside the `src/*.cs` IEG inventory).

Stage 3: steps 1–4 recorded. The step-2 tester reported 3 wiring checks failing because they depend on steps 3–4 (ci.yml job, CORRECTNESS-002/003); after step 4 all 25 passed. The wiring check ran locally with a kislyuk yq stand-in; its mikefarah yq syntax is first proven by the PR's CI run.

### Scope and consumer impact
- No file under `src/` or `tests/` changes; no package version changes; public surface delta none.
- `publish.yml` now triggers only on `release/*` tags and `workflow_dispatch` (`dry_run` default true). It stays **disabled** in GitHub at merge; re-enabling is a manual maintainer step after the post-merge dry run.
- 13 unchecked manual `publish-Dsr.Architecture.*.yml` workflows are deleted. Only `publish.yml`'s push step references the NuGet secret.
- Expected verdict until the release plan bumps versions: **blocked** (7 CONFLICT, 15 NEW, 0 IDENTICAL; observed locally, exit 2).

### Auditor Final Decision
APPROVE, with no Required Actions.

Non-blocking PROPOSE items:
- ApiDump does not capture attribute-only surface (nullable annotations, `notnull`, ExtensionAttribute, RequiredMember, IsReadOnly/IsByRefLike). Such a change under an unchanged version would classify as IDENTICAL. Meets FS criterion (a) as written; recommended follow-up.
- Add a `.gitignore` negation for `.github/scripts/**/release/` so later files there are not silently ignored (outside FS scope).

### Tier Mapping (verbatim from the auditor report)
- T0: []
- T1: []
- T2: [] (all four Tester IEG mappings, steps 1-4: self_test.py and check-release-wiring.sh are expected NONE and actual NONE. Every touched file is outside the IEG inventory `git ls-files 'src/*.cs'`. No degradation.)

### Gate 5
- Verdict: **READY**. Gate 5 PASS, "WARN accepted: only environmental (suppressed) failures" (gate-5-run-17).
- `gate.json`:
  - `outcome` WARN, `mode` strict
  - counts: HIGH 42, MEDIUM 91, LOW 115, NONE 114, failures 60
  - regressions: newNone 0, downgrades 0, newGenuineFailures 0, newEnvironmentalFailures 12 (Kafka and Dapper NO_TEST_PROJECT, the same set as FS-QGS-A; FS-QGS-B)
- restore, strict build and solution tests exited 0. IEG exited 2 because its changeset is every `src/*.cs` file; QGS strict classified that as environmental.

### Evidence
- `self_test.py`: 760 checks passed, 0 failed, 23/23 cases (re-run independently by the orchestrator).
- `check-release-wiring.sh`: 25/25 PASS (stand-in yq).
- Live `release.py run --dry-run`: exit 2, 22 discovered (EventSourcing included), 7 CONFLICT (Domain 1.0.6, Domain.Specifications 1.0.5, Persistence.Abstractions 1.0.7, TryCatch 1.0.0, EntityFramework 1.0.5, Utilities 1.0.5, Provider 1.0.4), 15 NEW, 0 IDENTICAL, verdict blocked.
- Pending: the PR's "Release preflight (dry run)" job, and after merge one `workflow_dispatch` dry run of publish.yml on main.
- Open items: CORRECTNESS-002 (EventSourcing not in the solution), CORRECTNESS-003 (Domain.Specifications → EF Core vs C.2), the auditor's ApiDump attribute coverage proposal, the `.gitignore` negation.
<!-- /run:exec-29817ae0-46e0-48fe-88e1-20e1f7aca268 -->
<!-- run:exec-cb5a53ce-4af3-40ad-a381-13d54050857b -->
## Run FS-CLOSE-HYGIENE — Safety Summary

Run `feat-7f78ca065fa2`. public_surface_delta: none. No file under `src/` or `tests/` changed; no package version changed; nothing was published; `publish.yml` keeps its triggers (`release/*` tags, workflow_dispatch) and stays disabled in GitHub.

### Gates
- First pass: delegated Gate 1 REVISE (fallback allowed finishing with an action on an old major), then APPROVE L1 on Macro Plan v2 (`e2f41c07…`). Gate 2 HALT on Micro Plan v1: six governance-doc modify rows had test_file `none — …`, which contracts §3 allows only for delete rows. The user chose to amend the spec with a governance-docs check (item e).
- Re-initialized run: delegated Gate 1 REVISE (4 Required Revisions: explicit new majors in the wiring check, per-action verification record, list of fixed doc inconsistencies, micro-planner no-masking rule), then APPROVE L1 on Macro Plan v2 (`7b6f4516…`), iteration 1 of 3.
- Gates 2–3 PASS on Micro Plan v1 (24 rows, 3 steps). Stage 3 steps 1–3 recorded.
- Gate 4 HALT: auditor CONDITIONAL_APPROVE (breaking-change-pipeline REQUIRE): `Nullable<T>` consumed a nullability byte; indexer parameters ignored the accessor's NullableContext; no non-uniform fixture exercised position indexing.
- Remediation Micro Plan v2 (user-directed extra fixtures, strip pattern, four backlog items): Stage 3 HALT with TESTS: FAILED — `preflight.py` showed only 5 differing lines, so the CONFLICT reasons could not name every changed member. Remediation Micro Plan v3 (user-directed, added `preflight.py`, `report.py`, `release.py`) completed.
- Gate 4 PASS on re-audit: APPROVE, all three Required Actions DONE.
- Gate 5: PASS, READY (gate-5-run-31): WARN in strict mode, accepted because the only failures are environmental — counts HIGH 42, MEDIUM 91, LOW 115, NONE 114, failures 60; no new NONE files, no tier downgrades, no new genuine failures; 12 new environmental NO_TEST_PROJECT entries (Kafka and Dapper, the same set as FS-QGS-A and FS-RELEASE-SAFETY).

### Scope deviation accepted in writing
- `ARCHITECTURE_BACKLOG.md` gained GOVDOCS-002 (High: ci.yml `paths:` filter excludes governance docs, so the Governance docs check does not run on doc-only PRs), GOVDOCS-003, GOVDOCS-004 and RELEASE-001 (base-type and interface nullability not compared; known limitation for the release plan). The spec allowed only (e2) items; the user directed these in writing (CLAUDE.md §I.5) and the auditor accepted the deviation.

### Evidence
- Release self-test: 1267 checks passed, 0 failed, 32/32 cases. Governance-docs check: `--self-test` 18 cases pass; real tree exit 0. Release wiring check: exit 0 with mikefarah yq v4.54.3 (downloaded to the session scratchpad from the official release, SHA-256 verified).
- Independent oracle: `System.Reflection.NullabilityInfoContext` agrees with every ApiDump marker on the mixed fixtures (0 disagreements). Negative probe: with the `Nullable<T>` fix reverted in a scratch copy, the position checks fail in every variant (A, B, ONE).
- Live dry run against nuget.org: exit 2, verdict blocked, 22 discovered / 15 NEW / 0 IDENTICAL / 7 CONFLICT — identical to PR #10 and to every intermediate tool version. No package moved from IDENTICAL to CONFLICT (none was IDENTICAL). Four CONFLICT packages (Domain, Domain.Specifications, Persistence.Abstractions, Infrastructure.Persistence.EntityFramework) differ from the pre-change report only in reason text (nullability markers on lines already reported). Complete member counts (removed/added/changed): Domain 191/6/8, Domain.Specifications 0/38/2, Persistence.Abstractions 13/2/15, Infrastructure.Persistence.EntityFramework 32/292/28; TryCatch, Utilities and Infrastructure.Provider have no API difference (dependency, asset-folder or assembly-set reasons only).
- Action majors verified on 2026-11-29 from each official repository (latest release tag and action.yml runs.using): actions/checkout v7.0.1, actions/setup-dotnet v6.1.0, actions/upload-artifact v7.0.2, actions/github-script v9.0.0, all node24; no input changed meaning.

### Auditor Final Decision
APPROVE (re-audit), no open Required Actions. Advisory items are tracked as GOVDOCS-002/003/004 and RELEASE-001.

### Pending
- (d3) no 'Node.js 20 is deprecated' annotation on the PR's check runs, and the PR's CI run (including the new Governance docs check job).
<!-- /run:exec-cb5a53ce-4af3-40ad-a381-13d54050857b -->
<!-- run:exec-4fba1e3c-54c6-4a45-9b39-ed5f5fd2ade5 -->
## Run FS-PREFLIGHT-TFM — Safety Summary

Run `feat-de80d043cdcf`. public_surface_delta: none. Only `.github/scripts/release/` (preflight.py, report.py, release.py docstring, self_test.py) and `.github/scripts/fixtures/release/cases.json` changed. No file under `src/`, `tests/` or `.github/workflows/` changed; ApiDump.cs unchanged; nothing was published; `publish.yml` unchanged and disabled.

### Gates
- Gate 1, delegated: macro-approver REVISE on Macro Plan v1 (3 Required Revisions: self-test asserts the coverage invariant, CI closure condition, no file name outside `## Architecture`), then APPROVE L1 on Macro Plan v2 (`0456e9cc…`), iteration 1 of 3.
- Gates 2–3 PASS on Micro Plan v1 (5 rows, single step, all tiers NONE with justification).
- Stage 3 step 1: TESTS: PASSED.
- Gate 4 PASS: auditor APPROVE, no Required Actions. Two Tier 2 PROPOSE items: compute dropped/added TFMs per asset root (lib, ref) rather than across both; keep `tfm_order_key` from growing beyond monikers in use.
- Gate 5 PASS: READY — WARN accepted: only environmental (suppressed) failures (restore, build and solution tests exit 0; IEG FAIL caused only by the known NU1603/NU1701 restore diagnostics).

### Evidence
- Release self-test: 1598 checks passed, 0 failed, 37/37 cases (32 existing unchanged + 5 new: tfm_moved_api_changed, tfm_moved_same_api, tfm_multi_dropped, tfm_added_only, assembly_one_sided), with the criterion (4) coverage invariant asserted for every case. Release wiring check: exit 0. Governance-docs check: `--self-test` 18 cases pass; real tree exit 0.
- Live dry run (nuget.org): exit 2, blocked, 22 discovered / 15 NEW / 0 IDENTICAL / 7 CONFLICT (unchanged).
  - TryCatch (0 removed / 0 added / 1 changed), Utilities (0/1/3), Infrastructure.Provider (0/0/8; 12 signature lines per side) now list their API differences plus `target framework net9.0 dropped` and `target framework net10.0 added (informational)`; equal to the independent MetadataLoadContext / direct ApiDump check of 2026-11-29.
  - Difference from the FeatureSpec wording: Provider's "six IClient/Client methods" are 12 signature lines under 8 member keys (Post and Update are generic overloads); the set matches the independent check.
  - Domain 191/6/8, Domain.Specifications 0/38/2, Persistence.Abstractions 13/2/15, Infrastructure.Persistence.EntityFramework 32/292/28: identical to PR #11; only the API header now names both compared paths.
<!-- /run:exec-4fba1e3c-54c6-4a45-9b39-ed5f5fd2ade5 -->
<!-- run:exec-9a48ead5-573d-41ab-a7f5-6c0f72659f19 -->
## Run FS-CI-REQUIRED — Safety Summary

Run `feat-e7fd67032b90`. public_surface_delta: none. Only `.github/workflows/ci.yml`, `.github/workflows/architecture-gates.yml` (trigger block only) and the GOVDOCS-002 status line in `ARCHITECTURE_BACKLOG.md` changed. No file under `src/`, `tests/` or `tools/` changed; the four path-filtered advisory workflows and `qgs.yml` unchanged.

### Gates
- Gate 1 PASS: the maintainer's literal approval of Macro Plan v1 (`97e596b2…`), not delegated.
- Gates 2–3 PASS on Micro Plan v1 (`1a6938c7…`; 3 rows, single step, all tiers NONE with justification).
- Stage 3 step 1: BUILD: OK; TESTS: PASSED (governance-docs `--self-test` 18 cases and real tree exit 0; EF `Category=FitnessFunction` 32/32; workflows byte-identical from `concurrency:` onward).
- Gate 4 PASS: auditor APPROVE, no Required Actions. Tier mapping T0 [], T1 []; T2: system-simplifier PROPOSE (duplicated EF test runs across architecture-gates.yml and ci.yml, backlog candidate); advisory that `PR #16` is a prediction to verify when the PR opens.
- Gate 5 PASS: READY — WARN accepted: only environmental (suppressed) failures (gate-5-run-13). First Gate 5 with the `KnownDefect!~REL-` test filter. Restore, build, solution tests and EF tests exit 0; IEG exit 2 (FAIL from NONE files and known NU1603/NU1701 diagnostics). QGS strict: outcome WARN, counts HIGH 42 / MEDIUM 91 / LOW 115 / NONE 114, failures 60; newNone 0, downgrades 0, newGenuineFailures 0, newEnvironmentalFailures 12 (Kafka 6, Dapper 6, NO_TEST_PROJECT, suppressed until 2027-02-28).

### Pending (hosted CI only)
- On the PR: every ci.yml and architecture-gates.yml job reports a conclusion, none skipped, all pass.
- A throwaway docs-only PR runs `Governance docs check` and passes; linked from the PR, then closed.
- PR number in the GOVDOCS-002 line matches the real PR.
<!-- /run:exec-9a48ead5-573d-41ab-a7f5-6c0f72659f19 -->
<!-- run:exec-7d0a48f5-1bf9-46a3-897e-ba83741b1578 -->
## Run FS-REL-01a-QUARANTINE — Safety Summary

Run `feat-daa49cd7083b`. public_surface_delta: none (confirmed by architect, approver and three audits). Only `src/` change: `src/Dsr.Architecture.sln` membership (maintainer-allowed). No PublicAPI, InternalsVisibleTo or visibility change; fitness rules and ctx.py untouched; no job renamed; known-defects.yml non-required.

### Gates
- Gate 1: delegated macro-approver ESCALATE (C.3 AT_RISK on criterion i; planner recommended maintainer approval) → maintainer `APPROVED MACRO PLAN` for v1 (`adf027e3…`) with terms (no src/ change, public-API-only Dapper coverage, stop-and-ask).
- Micro Plans v1→v5 (Gates 2–3 PASS each). Remediation loops: (1) Kafka control / dialect-partial repros / named-control gap → REL-051, Dapper `_Contract` siblings, REL-027 SQL Server case removed, `--list-tests` expected controls; (2) REL-037/041/042 masked by REL-001 → descriptor-level repros (maintainer-authorized); (3) Gate 4 CONDITIONAL_APPROVE → maintainer written acceptance of K.2/K.5.4 deviations, deterministic `StandardSeed`; (4) Gate 5 NEEDS_REMEDIATION (FF-T01 40, FF-T07 3) → internal harness types, per-test state objects.
- Gate 4 PASS: auditor APPROVE (audit of Micro Plan v5), no Required Actions. T0: C.1–C.5 PASS; fitness rules untouched and passing (32/32). T1: 55 files = 55 Micro Plan rows; 90 quarantined cases fail with unchanged per-REL counts/attribution; criterion h expected Unit 383 (+0) / Integration 494 (+21) vs main 383 / 473. T2: PROPOSE harden check-test-filters.py against OR filters; consolidate Eda/Kafka harness copies and add K.3.4 span assertions in FS-REL-01b; FakeTimeProvider for non-asserted CreateDate; FLAG public mutable fields on internal state types; cosmetic nested backticks in ResidualRisks §5.2.
- Gate 5 PASS (gate-5-run-56): READY — PASS: no regressions vs baseline. Restore, build, solution tests, EF.Tests and Qgs.Tests exit 0; IEG exit 2 (baseline-absorbed NONE files). QGS strict outcome PASS; counts HIGH 42 / MEDIUM 115 / LOW 107 / NONE 147, failures 7; newNone 0, downgrades 0, newGenuineFailures 0, newEnvironmentalFailures 0. Kafka and Dapper NO_TEST_PROJECT suppressions removed; the 5 Dapper files are mapped (DapperErrorTranslator MEDIUM, SqlStatementBuilder LOW, DapperEntity/ExpressionToSqlConverter/TableNameResolver NONE), no extra Dapper Contract tests needed beyond the maintainer-decided siblings.

### Pending (hosted CI)
- PR CI: all 11 required checks pass; per-job executed totals Unit 383 / Integration 494 (criterion h); known-defects workflow verdict OK with all controls passing. PR not merged (maintainer instruction).
<!-- /run:exec-7d0a48f5-1bf9-46a3-897e-ba83741b1578 -->

<!-- run:exec-76e0c467-15b7-4da2-ad24-0a7f67364bf1 -->
## Run FS-REL-01a-CI-FIX — Safety Summary

Run `feat-4035c34fc41e` (follow-up to `feat-daa49cd7083b`; context reset authorized by the maintainer). public_surface_delta: none. Only `.github/` CI and governance scripts changed; no `src/` or `tests/` change, no job renamed, removed or added, known-defects.yml stays non-required, ctx.py and fitness rules untouched.

### Gates
- Gate 1: delegated; macro-approver APPROVE (L1) on Macro Plan v1 (`a97602ef…`), iteration 0 of 3.
- Gates 2–3 PASS on Micro Plan v1 (8 rows, all tier NONE with justification).
- Stage 3: step 1 implementer BUILD OK, tester TESTS: PASSED (container-images self-test 44, check-test-filters self-test 23, test-assert-known-defects 33/33; real-tree checks pass).
- Gate 4 PASS: auditor APPROVE, no Required Actions. T0: C.1–C.5 PASS. T1: no public API growth; extra CI pull time accepted in the Micro Plan. T2: PROPOSE remove the now-redundant 'Pre-pull NATS test image' step after CI proves the new one; consider pre-pulling the Testcontainers Ryuk image; a controls-gate failure may also print a secondary "REPRODUCES … has no quarantined test" message for the skipped project.
- Gate 5 PASS (gate-5-run-14): READY — PASS: no regressions vs baseline. QGS strict outcome PASS; counts HIGH 42 / MEDIUM 115 / LOW 107 / NONE 147, failures 7; newNone 0, downgrades 0, newGenuineFailures 0, newEnvironmentalFailures 0.

### Hosted CI (criterion e: satisfied)
- PR #29 head `9830885`, CI run 46593729319: all 20 checks pass (the 11 required included). 'Integration Tests (Testcontainers)' ran every step; executed 494 = Mongo 78 + NATS 395 + Persistence Conformance 17 + EDA Conformance 2 + Kafka 1 + Caching Conformance 1, all passed (main run 46557144602: 473). 'Unit Tests' executed 383 (main 383). 'Pre-pull Testcontainers images' pulled all 9 images on the first attempt.
- Known defects run 46593729402: verdict OK. In each of the 4 projects the log shows expected controls → controls → `Controls gate: OK` before the first repro (controls 17/17, 2/2, 1/1, 1/1); 38 REL runs, 90 quarantined cases, all failed.
- (The `feat-daa49cd7083b` section's "Pending (hosted CI)" expectation of Integration 494 was not met on run 46586955847; this run fixed it.) PR #29 merged at `ee19917`.
- Main after the merge (`ee19917`): CI, Known defects, Architecture Gates and analyzer-severity-enforcement green. QGS run 46596696015: strict gate PASS (no regressions), `.qgs/suppressions.json` has no rules (Kafka and Dapper NO_TEST_PROJECT suppressions gone), but 'Refresh baseline on green main' was REFUSED by the anti-drift rule (`proposed score 34.82 < prior 36.52`): removing the suppressions moved the formerly failing Kafka/Dapper files into the scored set (files 359 -> 411; HIGH 42 / MEDIUM 91 -> 115 / LOW 115 -> 107 / NONE 111 -> 147; failures 48 -> 7). The baseline stays at `28eaf6e` (lastScore 36.52) pending a maintainer decision.
<!-- /run:exec-76e0c467-15b7-4da2-ad24-0a7f67364bf1 -->

<!-- run:exec-13f2faa8-2f0b-489f-aac3-002e4147f20a -->
## Run FS-QGS-RATCHET — Safety Summary

Run `feat-8b46a81fa82a`. public_surface_delta: none (Dsr.Qgs is not packable). Scope: `tools/Dsr.Qgs` and `tests/Dsr.Qgs.Tests` only, under the maintainer's written pipeline exception (CLAUDE.md §I.5, FeatureSpec `constraints.pipeline_exception`). No `src/`, `tools/Dsr.Ieg`, `.qgs/`, workflow or fitness-rule change; no `--force`, no manual baseline edit.

### Gates
- Gate 1: delegated macro-approver ESCALATE on v1 (change level L2; self-grading under the exception). Delegation revoked; maintainer feedback (executed entering/leaving data, unreachable like-for-like drop kept as an invariant, empty-intersection rule, integer decision, auditor diff check) applied in v2; maintainer `APPROVED MACRO PLAN` for v2 (`4d74b064…`).
- Micro Plans v1 -> v3 (Gates 2–3 PASS each). Remediation 1: Stage 3 halt (reason strings formatted with the current culture: `38,94` under es_ES) -> invariant culture in `BaselineMeta.cs` and `Program.cs`, one es-ES-pinned test added (shown failing on the pre-fix formatting). Remediation 2: Gate 5 NEEDS_REMEDIATION (gate-5-run-23, FF-T01: `public sealed record RatchetMainCase` in test infrastructure) -> made internal.
- Gate 4 PASS: auditor APPROVE twice, no Required Actions. Verified on the diff: strict gate, `RegressionDetector`, `GateEvaluator`, `GateDecision`, `PrScoringEngine`, `Baseline.cs`, `BaselineStore.cs` unchanged; weights and `SelfScore` unchanged; integer-only decision; v1 sidecar loads; replaced global-comparison tests strengthened, not weakened. T2: PROPOSE one type per file, 9-parameter record, unreachable like-for-like branch (accepted), "(no prior meta)" text on a meta-present bootstrap.
- Gate 5 PASS (gate-5-run-32): READY — PASS: no regressions vs baseline. Counts HIGH 42 / MEDIUM 115 / LOW 107 / NONE 147, failures 7; newNone 0, downgrades 0, newGenuineFailures 0, newEnvironmentalFailures 0. Dsr.Qgs.Tests 99/99.

### Pending (hosted CI)
- Criterion e: the first QGS run on main after merge must refresh the baseline by itself (expected: like-for-like 36.52 -> 38.94 over 359, entering 52, leaving 0, global 34.82).
<!-- /run:exec-13f2faa8-2f0b-489f-aac3-002e4147f20a -->

<!-- run:exec-9efca27c-251f-4038-9a84-dd99c90c4685 -->
## Run FS-REL-02a-PERSISTENCE — Safety Summary

Run `feat-49461e3c8321`. Recovery work (CLAUDE.md §R) implementing accepted ADR-REL-013: public surface grows by `RepositoryRegistration<TId,TAggregate>` (Persistence.Abstractions), `EfPersistenceBuilder<TContext>`, `MongoPersistenceBuilder<TContext>`, `MongoRepository<TContext,TId,TAggregate>`, `DapperPersistenceBuilder<TContext>` and the three `Add*Persistence<TContext>` entry points. 2.0 breaks (listed in `docs/Releases/2.0/RELEASE-NOTES.md`): five EF methods obsolete-as-error (removal 3.0, `DEPRECATIONS.md`), Mongo read-only/write methods removed and unified made internal, four Dapper methods removed. Defects: REL-010, REL-041, REL-052 FIXED; REL-001 and REL-038 partial (outbox path until FS-REL-02d).

### Gates
- Gate 1: manual. Maintainer feedback on Macro Plan v1 applied in v2; maintainer `APPROVED MACRO PLAN` for v2 (`2724233d…`).
- Micro Plans v1 -> v3 (Gates 2–3 PASS each). Remediation: Stage 3 step 3 `TESTS: FAILED` (validation-mode-on composition, scoped options vs singleton factory) -> maintainer chose remediation within 02a as REL-052 -> v3 (singleton `DbContextOptions<TContext>`, scoped context). Maintainer-authorized in-step re-dispatches: step 4 (EF README Scenario 4 call order), step 5 (FF-T01: README sample types internal sealed), and step 5 docs after the first Gate 4 CONDITIONAL_APPROVE.
- Gate 4 PASS (gate-4-report-32): auditor APPROVE, Required Actions none (both earlier items DONE: `AddMultiContextUnitOfWork` naming; REL-010 precondition documentation). Tier Mapping: T0 none; T1 public surface growth justified by accepted ADR-REL-013 (Gate 1); T2 PROPOSE: per-test database instead of `master` for the transactional tests, `ExecuteAsync` over sync `Execute`, TESTING-OBSOLETE-001, TESTING-TRAITS-001, TryAdd vs AddScoped provider parity (not in backlog yet), FS-REL-02a-EF-PROBE (a), optional CRLF restore in the Abstractions csproj.
- Gate 5 history: run 31 NEEDS_REMEDIATION (QGS exit 2); run 33 NEEDS_REMEDIATION (test exit 1, the run hung; ctx.py then hardened with step timeouts, `--blame-hang` and step logs in `0a2708a`); run 34 PASS.
- Gate 5 PASS (gate-5-run-34): READY — PASS: no regressions vs baseline (strict). Counts HIGH 42 / MEDIUM 131 / LOW 100 / NONE 143, failures 7; newNone 0, downgrades 0, newGenuineFailures 0, newEnvironmentalFailures 0. Tests (filter `KnownDefect!~REL-`): solution all green incl. Persistence.Conformance 148/148, Mongo.Tests 78/78, NATS 395/395, Caching 110/110; EF.Tests 108/108; Dsr.Qgs.Tests 99/99.

### Open after this run
- REL-001 / REL-038 still reproduce on `AddMongoPersistenceWithOutbox` (FS-REL-02d); REL-037 open (FS-REL-02c).
- FS-REL-02a-EF-PROBE must land before 2.0 (release-notes known issue).
- "PR pending" placeholders in the reliability docs await the PR reference.
<!-- /run:exec-9efca27c-251f-4038-9a84-dd99c90c4685 -->

<!-- run:exec-1f9c62f0-fceb-46f1-9b74-88df38ccefb0 -->
## Run FS-REL-01c-QUARANTINE-REVIEW — Safety Summary

Run `feat-a8d79aa6ca9b`. Recovery work (CLAUDE.md §R), L1: tests, CI wiring and register docs only; public_surface_delta none; implements no ADR. Imports executed `KnownDefect` repros for REL-047, REL-049 (TryCatch part) and REL-053 … REL-072 except REL-068 (21 entries) from the deep-review harness snapshot (`../dsr-deep-review-harness/`, 8149ea4). Every repro fails on main 352cda4 for its defect; every touched suite has a passing Contract control. No defect is fixed.

### Gates
- Gate 1: delegated (`DELEGATE GATE 1`). macro-approver APPROVE on Macro Plan v1 (`887f579a…`), L1, iteration 0 of 3.
- Micro Plans v1 -> v4 (Gates 2–3 PASS each).
  - v1 -> v2: Stage 3 step 2 halted under the maintainer stop condition (REL-069 case ProjectionMember passed on main; the register names projection result type, not member). Maintainer: ProjectionMember becomes a Contract control; REL-069 keeps 8 failing cases.
  - v2 -> v3: Gate 4 CONDITIONAL_APPROVE (five public test-infrastructure types in Conformance.Core.Tests). Maintainer: single-step fix; xUnit-required public types allowlisted (FF-T01 `[CollectionDefinition]` exemption).
  - v3 -> v4: Stage 3 `TESTS: FAILED` (FF-T07 false positive on four `using static` directives; passes on main). Maintainer: qualified calls, FF-T07 untouched; backlog TESTING-GOVERNANCE-004/005.
- Gate 4 PASS (re-audit): auditor APPROVE; the Required Action is DONE. Tier Mapping: T0 none (§C.1–§C.5 PASS; K.2 invariants met; §R.5 met; FitnessFunction 32/32). T1: public-infrastructure finding resolved; narrow FF-T01 `[CollectionDefinition]` exemption; test-only Npgsql EF 10.0.0 edge (parity concern moved to FS-DR-04 acceptance); out-of-plan docs (TESTING-CI-004, ADR-REL-015/018, WorkPackages.md, 08-Roadmap.md) accepted on the maintainer's written request. T2: K.3.1 placement of `ShapeOrder`/`ShapeCustomer`; TESTING-GOVERNANCE-004/005. Conflict logged: tests/CLAUDE.md K.6 (Dapper on SQL Server) vs FeatureSpec criterion d (REL-071 Dapper part on SQLite) — §D priority 1 wins; SQL Server verification is now a fixing-spec criterion (ADR-REL-018).
- Gate 5 PASS (gate-5-run-44): READY — PASS: no regressions vs baseline (strict). Counts HIGH 42 / MEDIUM 143 / LOW 95 / NONE 143, failures 0; newNone 0, downgrades 0, newGenuineFailures 0, newEnvironmentalFailures 0. Tests (filter `KnownDefect!~REL-`): solution all green incl. Conformance.Core 6/6, Persistence.Conformance 151/151, Conformance.Eda 2/2, Analyzers 6/6, NATS 395/395, Caching 110/110, Mongo 78/78; EF.Tests 108/108 (FitnessFunction 32/32); Dsr.Qgs.Tests 99/99.
- Known-defects job, simulated locally after step 6: `Known-defects verdict: OK`, controls gate OK for all 6 projects.

### Environment events
- Local Testcontainers start-up failures twice (5 failures each, first run after a rebuild; the second time all `MongoReproTests.Mongo_Criteria_ReturnCorrectRows` cases with a Docker API Conflict). Did not reproduce on re-run. Not fixed in this run (maintainer); backlog TESTING-CI-004.

### Open after this run
- All 21 imported defects stay open (REPRODUCES); fixing specs per the register's Covering lines.
- Process note (maintainer, no `.claude/` change yet): step testers should run the fitness functions whenever a step adds or changes test files (TESTING-GOVERNANCE-005).
<!-- /run:exec-1f9c62f0-fceb-46f1-9b74-88df38ccefb0 -->

<!-- run:exec-0c4f6ce7-a7f2-4a4b-af0f-4281efe8d526 -->
## Run FS-TESTING-GOVERNANCE-005 — Safety Summary

Run `feat-1a4436207939`. Test-governance work, L1: CI scripts, one workflow, one test file and docs; public_surface_delta none; no `src/` change; implements no ADR. Implements ARCHITECTURE_BACKLOG.md TESTING-GOVERNANCE-004 and -005. Verified premise correction (§R.4): the EF fitness functions already ran in the required 'Unit Tests' job; this run adds the inventory, a fitness-function count floor (113) in a required job, a non-decreasing floor check, and the FF-T07 `using static` fix.

### Gates
- Gate 1: delegated (`DELEGATE GATE 1`). macro-approver APPROVE on Macro Plan v1 (`f0dc715a…`), L1, iteration 1 of 3 (the first dispatch returned an input error, re-sent with the inputs verbatim).
- Gates 2–3 PASS on Micro Plan v1 (`2693e623…`), single step, Option A (one guard step in 'Unit Tests'; the NATS fitness functions need no broker).
- Stage 3: implementer BUILD: OK; tester TESTS: PASSED. FF-T07 failing-first shown: with the matcher extracted unchanged the two `using static` cases failed ("Expected IsStaticMutableFieldLine(line) to be False, but found True"); after the anchored exclusion 6/6.
- Gate 4 PASS: auditor APPROVE, Required Actions none. Tier Mapping: T0 none (C.1–C.5 PASS; K.2.6/K.2.7 met); T1 none; T2 PROPOSE: `check-fitness-floor.py` treats an unresolvable base ref as "no floor file" (skip) instead of exiting 2 (failure-mode-validator); fitness functions run twice in 'Unit Tests' (system-simplifier); the `using static` exclusion is anchored at line start only (advisory).
- Gate 5 PASS (gate-5-run-14): READY — PASS: no regressions vs baseline (strict). Counts HIGH 42 / MEDIUM 143 / LOW 95 / NONE 143, failures 0; newNone 0, downgrades 0, newGenuineFailures 0, newEnvironmentalFailures 0. Tests (filter `KnownDefect!~REL-`): solution all green; EF.Tests 111/111 (108 + 3 FF-T07 self-test cases); Dsr.Qgs.Tests 99/99.
- Fitness functions (`Category=FitnessFunction&KnownDefect!~REL-`): EF 35, NATS 72, Application 6; `assert-tests-ran.sh --min 113` → PASS. Guard self-tests: test-assert-tests-ran.sh 25/25, check-fitness-floor.py 14/14, check-test-filters.py, check-governance-docs.py, test-assert-known-defects.sh 33/33.

### Open after this run
- The non-decreasing check is a stated skip on this PR (main has no floor file yet); it enforces from the next PR.
- Criteria b and g are confirmed from the PR's CI logs and recorded in the PR description.
- Pipeline process note (step testers run the fitness functions whenever a step adds or changes test files) stays without a `.claude/` change.
<!-- /run:exec-0c4f6ce7-a7f2-4a4b-af0f-4281efe8d526 -->

<!-- run:exec-5c3f8788-e2a4-42ee-b26f-1b44712b4c91 -->
## Run FS-REL-RELEASE-GATE — Safety Summary

Run `feat-6a0a712b4777`. Release-safety tooling, L1: Python under `.github/scripts/release/`, the fitness-floor guard, one workflow step, the Defect Register, CODEOWNERS and an empty exceptions file; public_surface_delta none; no `src/` or `tests/` change; implements no ADR. Makes CLAUDE.md §R.7 mechanical and includes TESTING-GOVERNANCE-006 (criterion h).

### Gates
- Gate 1: delegated (`DELEGATE GATE 1`). macro-approver APPROVE on Macro Plan v1 (`e99dab12…`), L1, iteration 0 of 3. The approval covers criteria a–f, h and §5.5; criterion g (CLAUDE.md §R.7) is maintainer-owned.
- Gates 2–3 PASS on Micro Plan v1 (`95c2e823…`), 14 rows, six steps, all IEG tiers NONE (no `.cs` file).
- Stage 3: fail-first shown. Fitness-floor fixtures 15/17 on the unchanged script, 17/17 after step 2. Release self-tests: 29 failures on step-5 dependencies after step 4, then 2123 passed / 0 failed (`--group register` 526/0). test-assert-known-defects.sh 35/35, test-assert-tests-ran.sh 25/25, check-governance-docs.py and check-test-filters.py pass. `check-fitness-floor.py --base-ref origin/main`: floor 113 -> 113, enforced.
- Gate 4: first audit CONDITIONAL_APPROVE with two maintainer-owned Required Actions (recorded HALT): the CLAUDE.md §R.7 commit, and code-owner review on `main`. Ruleset 28406048 has `require_code_owner_review: false`; the maintainer accepted CODEOWNERS as advisory in writing (DECISIONS.md §5) and approved the exact §R.7 text and diff (commit 857cd5c, run-log event `maintainer-approval`). Re-audit APPROVE, both actions DONE. T2: RELEASE-GATE-002 (fail closed on unknown Severity/Status, before any release tag) and RELEASE-GATE-003 (one register parser) added to the backlog; optional CODEOWNERS comment pointing to DECISIONS.md §5.
- Gate 5: run 21 HALT (solution `dotnet test` exited 1 while all 13 assemblies reported 0 failures; manual re-run exit 0; evidence in `.claude/orchestration/runs/feat-6a0a712b4777/gate-5-run-21-evidence/`, backlog PIPELINE-QGS-002). Maintainer-authorized re-run 23 PASS: READY — no regressions vs baseline (strict). Counts HIGH 42 / MEDIUM 143 / LOW 95 / NONE 143, failures 0; regressions none. EF.Tests 111/111, Dsr.Qgs.Tests 99/99, solution all green.

### Open after this run
- RELEASE-GATE-002 must land before any `release/*` tag; until then §R.7 keeps the interim manual register check.
- With every package treated as NEW, the gate blocks 15 packages (27 blocks), including Utilities through REL-055's Component line.
- `check-release-wiring.sh` was not run locally (no yq); it runs in CI.
<!-- /run:exec-5c3f8788-e2a4-42ee-b26f-1b44712b4c91 -->

<!-- run:exec-c7b8a545-db5c-4f7c-9e5e-fb7ac0bc3685 -->
## Run FS-DR-04 — Safety Summary

Run `feat-773c58f6a946`. Dependency hygiene and a real Cardinal Rule 1 gate: central exact package versions for `src/`, ProjectReference-only internal edges, unused TryCatch (and Newtonsoft.Json) removed from EF/Mongo/Dapper, Dapper on Npgsql 10, csproj graph checks for Rules 1 and 2, a pack-and-restore consumer check. public_surface_delta none; no `src/**/*.cs` change.

### Gates
- Gate 1: delegated (`DELEGATE GATE 1`); macro-approver ESCALATE on Macro Plan v1 (`458258d8…`): L3 under §R.2 (REL-073 non-test evidence; consumer-visible nuspec changes) and C.1/C.3/C.4 AT_RISK. The maintainer kept the plan unrevised, gave rulings R-DEP-1..4 (DECISIONS.md §6) and approved it with the literal phrase.
- Gates 2–3 PASS on Micro Plan v1 (36 rows). Stage 3 step 2 HALT: CI-form restore NU1605 in two test csproj files outside the plan. Maintainer instruction: step-2 src edits undone, step 1 re-run on unchanged code, re-plan (remove test pins that arrive transitively, raise otherwise; DOTNET_CLI_UI_LANGUAGE=en; backlog TESTING-DEPS-003). Gates 2–3 PASS on Micro Plan v2 (`6289fc90…`, 43 rows, four steps, all IEG tiers NONE).
- Stage 3 (v2): step 1 on unchanged `src/` (HEAD 84ef5e2): 22 packages, exactly 1 FAIL — Dsr.Architecture.Application NU1605 (M.E.DependencyInjection.Abstractions 10.0.15 vs 10.0.3); the declared Expected Interim Failure. Step 2: 22/22 PASS; `dotnet nuget why Newtonsoft.Json` empty for EF, Mongo, Dapper, Provider; release dry-run classification unchanged (Provider and Utilities CONFLICT, not NEW); 11 test pins removed, 1 raised (NATS.Tests Roslyn 4.12.0 -> 4.14.0); suites green; fitness guard 113 = floor. Step 3: graph self-test 22 cases OK, rule1/rule2/cpm/newtonsoft PASS, legacy comparison fresh, job names byte-identical, `dotnet test` lines 19 -> 19. Step 4: release self-test 2123/0 (register 526/0), known-defects self-test 35/35, governance docs OK, ObsoleteMessageReleaseNotesTests 5/5.
- Gate 4: APPROVE, no Required Actions. Conflict breaking-change-pipeline vs §R.2 resolved by R-DEP-1. T2 notes: name the orchestrator-owned docs in the PR; the Persistence API-delta table in the 2.0 release notes still shows 10.0.3 for two dependencies now at 10.0.15; fill REL-073's commit at merge; FS-REL-16 to confirm R-DEP-1's major/first-release condition per package; Rule 1/2 gates are static (transitive reach covered by the Newtonsoft guard only).
- Gate 5 (run 28): PASS — READY, no regressions vs baseline (strict). Counts HIGH 42 / MEDIUM 143 / LOW 95 / NONE 143, failures 0.

### Open after this run
- CLAUDE.md lines made stale (Commands bullet on the Rule 1 grep; §J "No centralized package versioning"): replacement text proposed in the PR, maintainer to apply.
- TESTING-DEPS-003 (CPM for `tests/`).
<!-- /run:exec-c7b8a545-db5c-4f7c-9e5e-fb7ac0bc3685 -->

<!-- run:exec-0886abfd-b89b-4c65-beea-accd2fe7ce59 -->
## Run FS-DR-04-FIX — Safety Summary

Run `feat-33b543af86ea`. Consumer restore check covers packable `src/` projects outside the solution through dated exceptions. CI tooling only; public_surface_delta none.

### Gates
- Gate 1: delegated (`DELEGATE GATE 1`); macro-approver APPROVE on Macro Plan v1 (`4e1a36c4…`), L1, iteration 0 of 3.
- Gates 2–3 PASS on Micro Plan v1 (`baffa7a2…`, 3 rows, one step, all IEG tiers NONE with justification).
- Stage 3 step 1: implementer BUILD OK (Python only); tester TESTS: PASSED — self-test OK with 19 new cases (mutation of the expired case turns it red); clean-tree run: EventSourcing bin/obj deleted, DLL absent before and after the CI-form solution build, `consumer-restore.py --no-build` printed `build (exception CORRECTNESS-002) …EventSourcing.csproj`, `22 package(s), 0 FAIL`, exit 0.
- Gate 4: APPROVE, no Required Actions. Ruling on the flagged point: reconciliation runs in both modes (maintainer instruction is mode-independent; §D priority 3); fallback a one-line move if the maintainer reads criterion c strictly. T2: two dated-exception expiry implementations could be unified; module import placement; `..` accepted in register paths (fails as stale); production ordering proven by the clean-tree run; 22 extra `msbuild -getProperty` calls.
- Gate 5 (run 14): PASS — READY, no regressions vs baseline (strict). Counts HIGH 42 / MEDIUM 143 / LOW 95 / NONE 143, failures 0.

### Open after this run
- Criterion g (PR #42 'Consumer restore (every package)' green) is confirmed only after push.
- CORRECTNESS-002 exception expires 2027-02-28.
<!-- /run:exec-0886abfd-b89b-4c65-beea-accd2fe7ce59 -->

<!-- run:exec-1c96059f-62f5-445e-87a5-93e2c2ea7e6c -->
## Run FS-DR-04-FIX2 — Safety Summary

Run `feat-ef02aa5ba2dc`. SDK pinned to 10.0.103 for local and CI; every dotnet CI job checks it. CI configuration only; public_surface_delta none.

### Gates
- Step 0 (maintainer-requested diagnostic, before init): on SDK 10.0.103, package pruning is on by default for net10.0; Persistence.Conformance.Tests deps.json is identical with pruning default/on/off (83 packages, M.E.Hosting.Abstractions and M.E.DependencyInjection.Abstractions at 10.0.15, above the 10.0.0 pruning data of Microsoft.AspNetCore.App.Ref 10.0.3). The pruning hypothesis is not confirmed on 10.0.103; SDK 11 not tested (maintainer decision). Recorded in TESTING-DEPS-004.
- Gate 1: delegated; macro-approver APPROVE on Macro Plan v1 (`c3368b43…`), L1.
- Gates 2–3 PASS on Micro Plan v1 (`4c6b9326…`, 13 rows, two steps, all tiers NONE). Criterion a deviation: `rollForward` `patch` instead of `latestPatch`, because setup-dotnet v6.1.0 rewrites `latestPatch` to `10.0.1xx` and installs the newest patch (10.0.115).
- Stage 3: step 1 self-test 27/27 (mutation turns it red), real-tree check OK, CI-form build OK; step 2 YAML verified (16 setup steps, checkout first, check next, job names/triggers/other steps identical to HEAD, `dotnet test` counts unchanged); check-release-wiring.sh emulated with PyYAML (yq not installed locally).
- Gate 4: APPROVE, no Required Actions. PROPOSE (system-simplifier): dotnet calls in temp dirs outside the repo (consumer-restore.py, release tooling) are not governed by global.json; follow-up, not claimed fixed. Advisory: the Micro Plan's `disable` fallback would need a script and fixture change.
- Gate 5 (run 15): PASS — READY, no regressions vs baseline (strict).

### Open after this run
- TESTING-DEPS-004 (fidelity test under package pruning).
- Temp-dir dotnet invocations not pinned (Gate 4 PROPOSE).
<!-- /run:exec-1c96059f-62f5-445e-87a5-93e2c2ea7e6c -->

<!-- run:exec-3253b70d-dd6a-40f0-91d4-c4fd1ff25d06 -->
## Run FS-DR-04-FIX3 — Safety Summary

Run `feat-f788285592da`. Exact SDK pin 10.0.404, release preflight reads ApiDump's dump from a file, framework-aware provider dependency fidelity test. public_surface_delta none.

### Gates
- Step 0 (maintainer diagnostic, before init): SDK 11.0.100 and 10.0.404 give the same Conformance deps.json (74 packages; nine Microsoft.Extensions.* 10.0.15 omitted), 10.0.103 gives 83. Not package pruning (`RestoreEnablePackagePruning=false` keeps them in project.assets.json, deps.json still omits them): build-time conflict resolution against `Microsoft.AspNetCore.App` 10.0.15. The fidelity test failed on 10.0.404 locally.
- Gate 1: Macro Plan v1 halted (no delegation phrase); maintainer feedback (exact pin, rollForward disable) -> v2 (`3f63ebc1…`); maintainer wrote APPROVED MACRO PLAN.
- Gates 2–3 PASS on Micro Plan v1 (`ca7c0cf4…`, 15 rows, three steps; one Expected Interim Failure: the Conformance fidelity theory, step 1 -> 2).
- Stage 3: step 1 precondition on a fresh path: ILCompiler 10.0.15, no NU190x; version-check self-test 29/29 (mutation caught); interim failure observed as declared. Step 2: EF 130, Mongo 97, Conformance 172 pass on 10.0.404; fidelity tests pass on 10.0.404 and 10.0.103 (throwaway override); rule mutations caught; copies differ only in namespace (Conformance rule tests also detect AspNetCore.App). Observed deviation: on 10.0.103 the Conformance host also loads the Microsoft.Extensions.* assemblies from AspNetCore.App 10.0.15. Step 3: dump byte-identical before/after; release self-test 2132 checks (from 2123); local release dry run reaches its verdict (blocked, exit 2, accepted by CI) with no ApiDump error; consumer restore 22/0.
- Gate 4: APPROVE, no Required Actions. Rulings: the 10.0.103 observation does not weaken REL-073 (the live package-resolved branch still runs for the Mongo/EF hosts and all non-framework packages; DI.Abstractions covered by the rule tests); losing stderr from the non-zero-exit message is acceptable (output in the log); criterion a satisfied against the maintainer ruling. T2: name the dump path in the non-zero-exit message.
- Gate 5: run 19 HALT (5 Mongo repro tests: Testcontainers Mongo container stopped during replica-set init, `container ... is not running`; environmental); run 20 PASS — READY, no regressions vs baseline (strict).

### Open after this run
- BUILD-DEPS-002, PLATFORM-NET11, TESTING-HARNESS-003 (backlog).
- Temp-dir dotnet invocations not pinned (FS-DR-04-FIX2 gap).
<!-- /run:exec-3253b70d-dd6a-40f0-91d4-c4fd1ff25d06 -->

<!-- run:exec-e54942cb-0b78-4c1b-bacd-ce9c768c5517 -->
## Run FS-DR-MEDIATR — Safety Summary

Run `feat-bb9203a99b1d`. Replaces MediatR 14.0.0 with an internal use-case dispatcher (ADR-REL-020 option c). Change level L3, public_surface_delta breaking (covered by §R.1: accepted ADR-REL-020 plus the 2.0 release-notes section).

### Gates
- Gate 1 (manual, maintainer): Macro Plan v1 → maintainer feedback (R1: AddDsrApplication rewired, current order pinned, Func continuation, UseCaseConsumerDispatcher, DSR0005 dual match, no MediatR in tree or CI, package validation scope) → approved; Micro Planner found samples/GreenfieldOutcomeService outside Modules Involved (Gate 2 HALT) → maintainer feedback (R2: Greenfield sample, handler timing, hand-registered handler failure, FeatureSpec housekeeping) → maintainer OK to reset on the amended spec → APPROVED MACRO PLAN bound to `88310adf…`.
- Gates 2–3 PASS on Micro Plan v1 (`888106ff…`, 72 rows, six steps, Expected Interim Failures for the cross-project compile break resolved by steps 2 and 4).
- Stage 3: pre-change known-defects baseline captured (verdict OK, 126 quarantined tests failing). Each step's listed interim failures resolved on schedule. After step 4 the known-defects run matched the baseline test by test (same 126, all Failed, normalized failure messages unchanged; one race-count difference in an untouched outbox repro).
- Gate 4 (first audit): CONDITIONAL_APPROVE. Required: idempotent registration (repeated AddDsrApplication duplicated the 8 behaviors; MediatR used TryAddEnumerable), a red-first regression test, XML docs on the behaviors' HandleAsync. Remediation Micro Plan v2 (`3322f807…`, Gates 2–3 PASS): regression facts shown RED (16 descriptors; pipeline nested twice), then fixed; MediatR 14 parity confirmed by execution on ed0db43 (8 descriptors after 1 and 2 calls). Re-verification green; known-defects verdict OK, unchanged.
- Gate 4 (re-audit): APPROVE, all Required Actions DONE.
  - T0: no Cardinal Rule violation; §R.5 satisfied (real MS.DI container, failing-first regression facts, no weakened assertions, no skips, quarantined repros unchanged).
  - T1: surface growth limited to the 3 interfaces approved at Gate 1 (net surface shrinks: 6 MediatR types gone); no performance regression; repeated-registration and XML-doc items resolved.
  - T2 (advisory, open): split internal UseCaseInvokerRegistry into its own file; LoggerMessage for CA1848 in UseCaseConsumerDispatcher; observe ExceptionHandling directly in a composition test; state the Decision 13 discrimination argument and the K.3.3 justification in the PR; move the stale CLAUDE.md §J "Directory.Packages.props missing" entry to the backlog; correct FeatureSpec criterion 9 ("published Analyzers": Analyzers was never published); optionally re-run the benchmark baseline with SDK 10.0.404.
- Gate 5: run 27 PASS — READY, no regressions vs baseline (strict). gate.json: outcome PASS; counts high 42, medium 153, low 94, none 140, failures 0; no newNone, downgrades or new failures. The IEG step itself exited 2 ("Some mappings scored below LOW threshold"), as against the stored baseline; QGS judged no regression.

### Evidence
- Benchmark (BenchmarkDotNet 0.15.8, MemoryDiagnoser, same machine, runtime 10.0.15): command 1,990.1 ns / 6,056 B vs MediatR 14 2,088.1 ns / 6,232 B (95.3%); query 848.2 ns / 3,712 B vs 929.3 ns / 3,888 B (91.3%). PASS. Baseline project built with SDK 11.0.100 (preinstalled; outside global.json), disclosed.
- Package validation: Application vs published 1.0.5 nupkg, 89 breaking errors, attributed (MediatR part plus earlier 2.0 work). Analyzers and Infrastructure.EDA were never published on nuget.org; recorded, deltas described in ADR-REL-020.
- After merge no project or package references MediatR and no CI job restores it.
<!-- /run:exec-e54942cb-0b78-4c1b-bacd-ce9c768c5517 -->

<!-- run:exec-00aacd08-5b4c-4f6b-922d-5264c846039e -->
## Run FS-DR-MEDIATR-FIX — Safety Summary

Run `feat-3cc2dbe28c55`. Closes the PR #44 review MEDIUM findings (C-1/INFRA-01, DX-01, DX-02, DX-03, PERF-01, QA-01, QA-02). Change level L3 (behavioral; no public type or member change), accepted by the maintainer as an ADR-REL-020 amendment.

### Gates
- Gate 1: DELEGATE GATE 1 granted; macro-approver iteration 1 ESCALATE (L3, C.3 AT_RISK, no REL entry). Maintainer feedback: L3 amendment accepted, duplicates at the introducing call, missing handlers at host start (v2 hosted service, then v3 Options `ValidateOnStart` — no new package; orchestrator probe on Hosting 10.0.15 showed startup validators run before every hosted service, including ones inserted first and lifecycle StartingAsync). APPROVED MACRO PLAN bound to v3 `bcf7b7bd…`.
- Gates 2–3 PASS on Micro Plan v1 (`67a4c58a…`, 20 rows, 4 steps). Escalation E-1 (existing PR-introduced test asserting the old throw site) resolved by maintainer ruling: Act moved, assertion identical, plus NotThrow on registration.
- Stage 3: step 1 five cross-call regressions failed on the unfixed code for the expected reasons; resolved at step 2. Application.Tests 74/74; Eda.Tests 59; Persistence.Conformance 172 (89/89 quarantined still failing); Conformance.Eda 2 (13/13 quarantined still failing); Greenfield 3; Api 19.
- Gate 4: APPROVE, no Required Actions. Advisory: single-call dual-response handler pair not reported and first invoker kept (pre-existing, backlog ARCH-02/DX-05); stale PR44-C-2 wording; README ordering test observes "after Validation" only; duplicated compile helper.
- Gate 5: run 22 PASS — READY, no regressions vs baseline (strict). IEG step exit 2 against the stored baseline (HIGH 42, MEDIUM 154, LOW 94, NONE 143); QGS judged no regression.
<!-- /run:exec-00aacd08-5b4c-4f6b-922d-5264c846039e -->
