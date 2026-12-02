# Work Packages, Conformance Architecture and FeatureSpec Reconciliation (Phase A §A8, §A9)

Every WP maps to one FeatureSpec draft in `docs/Claude/featurespecs/FS-REL-*.json`. These drafts are new; no existing draft
was modified. Execution follows §4 of the program prompt: one FeatureSpec in implementation at a time, one PR each, through the
governed pipeline.

## 1. Conformance test architecture (§A8, design only)

### 1.1 Decision: extend `tests/Dsr.Architecture.Persistence.Conformance.Tests`; add `tests/Dsr.Architecture.Conformance.Eda.Tests`

The existing project has a csproj but no source, and it is outside the `.sln` (EXECUTED: 0 tests). Extending it keeps FS-CONF-D's
location and its CI job slot. It does not need to be replaced. A separate EDA conformance project keeps broker dependencies out of
the persistence suite.

| Project | Content | Infrastructure |
|---|---|---|
| `Persistence.Conformance.Tests` (existing, filled) | Provider-agnostic contract suites (`RepositoryContract<TFixture>`, `UnitOfWorkContract`, `ErrorTranslationContract`, `ExpressionCorpusContract`, `DestructiveOperationContract`) run per provider × dialect through fixtures. Composition suite. Imported REL repros | SQL Server, PostgreSQL, Mongo RS, SQLite |
| `Conformance.Eda.Tests` (new) | `OutboxContract` (per store × dialect), `InboxContract`, `TransportContract` (Kafka, NATS core, NATS JetStream, InMemory), host lifecycle, fault injection | PostgreSQL, SQL Server, Kafka, NATS |
| `Infrastructure.Caching.Tests` (existing) | Gains a `Conformance/` folder with a Redis fixture: keys, Count/Any, stampede, fail-open, recovery, invalidation | Redis |
| `Infrastructure.EDA.Providers.Kafka.Tests` (new) | Kafka unit tests (absorbs the Kafka part of FS-QGS-B), the REL-025/026 repros, rebalance | Kafka |

Abstract contract classes live in the test project (`Contracts/`). A provider runs a suite by subclassing it with its fixture, so
there are concrete subclasses and no zero-discovery. Each fixture builds the container through the **public registration extension
only**, using `ValidateOnBuild=true` and `ValidateScopes=true`, starts and stops hosted services, and disposes. No direct
construction is allowed. A fitness test (FF-REL-01) fails if a conformance test calls `new` on a provider type.

### 1.2 Categories (`[Trait("Category", …)]`)

| Category | Meaning |
|---|---|
| `Contract` | public behavior of one abstraction, any provider |
| `Conformance` | the same contract run against every provider × dialect |
| `Composition` | real container build, resolve, hosted start/stop, dispose; missing configuration fails at startup with a clear message |
| `Integration` | a single provider against real infrastructure |
| `Concurrency` | multi-dispatcher, multi-instance, concurrent misses, duplicate deliveries |
| `FaultInjection` | database, broker, Redis or DLQ down (container pause/stop); mid-operation failure; rebalance |
| `Recovery` | behavior after infrastructure returns |
| `PublicApi` | ApiCompat / PublicAPI files (existing `result-surface-freeze`, preflight) |
| `FitnessFunction` | existing architecture rules plus FF-REL-01 |

These are added to the testing tiers (Tier 0/1/2, K.2–K.4) in `tests/CLAUDE.md`, not instead of them (§R.5). The `Category` traits map onto tests/CLAUDE.md
K.6 naming. IEG continues to score mapping confidence; conformance results are the contract evidence (§R.4).

### 1.3 Known-defect quarantine (CLAUDE.md §R.5)

- **Trait:** every repro of an unfixed defect carries `[Trait("KnownDefect", "REL-NNN")]`. Controls never carry it.
- **Required jobs and Gate 5 exclude quarantined tests** with `--filter "KnownDefect!~REL-"`, combined with existing filters by `&`
  (for example `Category=FitnessFunction&KnownDefect!~REL-`).
  - Semantics verified by execution in Phase A on VSTest/xUnit 2.9.3: tests *without* the trait are selected; tests with
    `KnownDefect=REL-*` are excluded.
- **Non-required job `known-defects`** (new workflow `known-defects.yml`, triggered on PR and on main):
  1. `dotnet test <each conformance/test project> --filter "KnownDefect~REL-" --logger trx`
  2. `.github/scripts/assert-known-defects.sh` parses the TRX files. It **fails if any quarantined test passed**: "REL-NNN
     unexpectedly passes; update DefectRegister.md and remove the trait in the fixing FeatureSpec". It also fails if the register
     lists REPRODUCES for an ID that has no quarantined test.
  3. The job is never added to branch protection.
- **Projects whose tests are all quarantined** match nothing under the exclusion filter (EXECUTED). `assert-tests-ran.sh` would
  then fail the required job. The rule: every conformance project ships at least one passing control (`Category=Contract`) from
  its first PR. FS-REL-01a adds them.
- **Fixing FeatureSpec:** its Micro Plan lists the repro in `## Expected Interim Failures` (contracts.md §3). The fix removes the
  trait, and the test then runs in the required job and must pass before Gate 5.

**`ctx.py` Gate 5 filter: committed.** The change is on `main` in commit `a350a29` (2026-11-29, "pipeline: Gate 5 excludes
KnownDefect repro tests"): `.claude/orchestration/scripts/ctx.py:492-494` defines `GATE5_TEST_FILTER = "KnownDefect!~REL-"` and
applies it to `GATE5_TEST` and `GATE5_EXTRA_TEST`. Its filter semantics were EXECUTED-verified in a scratch xUnit project:
`KnownDefect!~REL-` ran exactly the 2 tests without a quarantine trait. The former Gate 1 prerequisite of FS-REL-01 (maintainer
authorization of this governance edit) is **satisfied**; FS-REL-01a needs no `ctx.py` change.

**CI job change (FS-REL-01a scope; CI edits are allowed in Phase B):** every `dotnet test` step in `ci.yml`,
`architecture-gates.yml` and `outcome-*.yml` gains the exclusion filter, and a guard in the required "Governance docs check" job
enforces it (`known-defects.yml` excepted). `qgs.yml` and the IEG guard are unaffected (no test execution).

### 1.4 Seeding from the Phase A harness

`../dsr-reliability-harness` (100 tests) is ported into the projects above. Each repro keeps its `REL-NNN` trait. Each
closed-generic workaround (REL-001), `ValidateOnBuild=false` (REL-010) and harness `IEventContextAccessor` (REL-036) is replaced
by the real registration as the corresponding defect is fixed. Until then, the tests asserting composition stay quarantined.

## 2. Work packages

Legend:
- **API?**: does the WP change public API (input to the 2.0 version plan)?
- **ADR**: prerequisite accepted ADR(s). A WP that implements an ADR escalates Gate 1 to the maintainer (§R.2).

| WP | FeatureSpec | Scope (owned components) | Root causes | Defects closed | Prerequisites | API? |
|---|---|---|---|---|---|---|
| WP-01a | FS-REL-01a-QUARANTINE | Quarantine mechanism, known-defects job and assert script, CI filters and guard, import of the 50 non-published harness repros and 4 controls, new repros for REL-036/037/038/041/042 (ADR-REL-013 prerequisites), register Evidence column, test projects (Persistence.Conformance, Conformance.Eda, Kafka, Caching/Conformance), Dapper test traceability | H4 | none (quarantines all); resolves the QGS `NO_TEST_PROJECT` suppressions (2027-02-28) | none (ctx.py filter committed, `a350a29`) | no |
| WP-01b | FS-REL-01b-CONTRACTS | Abstract contract suites and fixtures per provider × dialect (§1.1), FF-REL-01, restored provider-parity job (from FS-CONF-D) | H4 | none | WP-01a | no |
| WP-02a | FS-REL-02a-PERSISTENCE | `RepositoryRegistration` (one-owner rule); EF/Mongo/Dapper per-context builders; EF factory registration and `.EnlistInMultiContextUnitOfWork()` (`IDbContextAccessor`); `ValidationMode`/compiled-queries registration; old EF methods `[Obsolete(error: true)]`, old Mongo/Dapper removed (`AddUnifiedMongoPersistence` internalized); README-snippet extraction mechanism. **Outbox exception:** `AddMongoPersistenceWithOutbox` is kept unchanged until 02d, so REL-001 is a partial close (FIXED for the builders, still REPRODUCES on the outbox path; maintainer-accepted) | H3 | REL-001 (partial: builders; the outbox path stays open until 02d), 010, 041 (registration + constructor), 052 (new, found in 02a); REL-038 partial close (builders) | WP-01a (merged at `ee19917`); **ADR-REL-013** (accepted 2026-11-30: satisfied) | **yes (breaking)** |
| WP-02b | FS-REL-02b-CACHING | `.WithCaching()` registration/decoration only (serialization behavior unchanged; the ADR-REL-004 policy is WP-12); old Caching registration removed | H3 | REL-038 | WP-02a; **ADR-REL-013** | **yes (breaking)** |
| WP-02c | FS-REL-02c-APPLICATION | `AddApplicationPipeline` builder, opt-ins and probes, strict `Application:Pipeline` binding, `AddApplicationServices` `[Obsolete(error: true)]` stubs, `ITransactionalUnitOfWork` forwarding | H3 | REL-037 (registration) | WP-02a; **ADR-REL-013** | **yes (breaking)** |
| WP-02d | FS-REL-02d-EDA | EDA composition (default `IEventContextAccessor`, R1 text, Kafka validation message), NATS DI, Mongo outbox composition (`MongoOutboxDispatcherOptions`, `IndexInitializer`, `IOutboxMessageHandler`), inbox middleware registration; **removes `AddMongoPersistenceWithOutbox` and the internalized `AddUnifiedMongoPersistence`** and adds the `IndexInitializer` registration to the Mongo builder (closing the REL-001 outbox-path remainder, the REL-038 outbox fact and the ResidualRisks §5.4 entries) | H3 | REL-031 (DI part), 036, 042 (registration), 051; REL-001 and REL-038 remainders (outbox path) | WP-02a; **ADR-REL-013** | **yes (breaking)** |
| WP-03 | FS-REL-03-EF-QUERY | EF compiled-query factory, fingerprint visitor, key generator, canary executor | H1 (EF), async purity | REL-002, 003, 004 (EF), 005, 011 | WP-01a, WP-01b, WP-02a | no (defect fix) |
| WP-04 | FS-REL-04-DAPPER-TRANSLATION | `SqlExpressionVisitor`, `SqlBuilder`, Dapper Count/Any | H1 (Dapper) | REL-004 (Dapper), 015, 016 | WP-01a, WP-01b, WP-02a; **ADR-REL-006** | behavior only |
| WP-15 | FS-REL-15-FAILURE-VISIBILITY | `Outcome` default-instance invariant; policies never return `default`; Outcome invariant tests I1/I2/I9 (from FS-CONF-D) | H6 | REL-046 | WP-01a, WP-01b | behavior only |
| WP-05 | FS-REL-05-ERROR-TRANSLATION | Per-dialect classifiers for EF and Dapper; transient set; `TransactionBehavior` category; removes the EfErrorTranslator reflection (FS-ARCH-C-02) | H7 | REL-008, 009, 037 (category loss) | WP-01a, WP-01b; **ADR-REL-008** | no |
| WP-06 | FS-REL-06-DESTRUCTIVE-PARITY | Destructive-operation semantics and write parity across EF/Mongo/Dapper; ordering ambiguity | — | REL-006, 007 | WP-02a; **ADR-REL-007** | **yes (semantic, major)** |
| WP-07 | FS-REL-07-DAPPER-WRITES | Dapper Add/AddRange/Update/Remove, identity, UoW enlistment, sync I/O in Dapper | R8 | REL-012, 013, 014, 040 (Dapper part) | WP-02a, WP-02c, WP-06 | no |
| WP-08 | FS-REL-08-MONGO-UOW | Mongo SaveChanges commit, TId class maps, exception containment | R8, R9 | REL-017, 018 | WP-02a, WP-02c; **ADR-REL-007** (SaveChanges semantics) | **yes (semantic)** |
| WP-09 | FS-REL-09-OUTBOX | EF outbox claiming per dialect, lease token, retry budget, dispatcher backoff, Mongo outbox | R9, H6 | REL-027, 028, 035 | WP-02d, WP-05; **ADR-REL-001** | additive + schema |
| WP-11 | FS-REL-11-INBOX | Inbox state machine, reference EF inbox store, InMemory dispositions | R9 | REL-029, 030 | WP-09; **ADR-REL-002** | **yes (breaking, unpublished)** |
| WP-10 | FS-REL-10-KAFKA | Mapper, consume loop supervision, commit policy, retry cap, partitioning, rebalance, bus name | H6, R9 | REL-025, 026, 032, 033, 034 (Kafka part) | WP-09; **ADR-REL-003** | additive |
| WP-13 | FS-REL-13-NATS | NATS startup composition, connect, subscribe, publish registration, loggers, health | H3, H6 | REL-031, 034 (NATS part) | WP-02d, WP-09 | additive (likely) |
| WP-12 | FS-REL-12-CACHING | Key derivation, serialization boundary, fail-open, breaker scope, single-flight, invalidation, provider wiring | H1 (cache), H6 | REL-019, 020, 021, 022, 023, 024, 039, 044 | WP-02b, WP-15; **ADR-REL-004, ADR-REL-005** | additive + behavior |
| WP-14 | FS-REL-14-OPERATIONAL | Cancellation, async purity guard, health checks, bounded retries, resilience parity, FF-004 extension | H6 | REL-040 (rest), 045, 034 (shared parts) | WP-03 … WP-13; **ADR-REL-011** | additive |
| WP-18 | FS-REL-18-UTILITIES-HTTP *(proposed after Phase A, no draft yet)* | `WebUtilities` per-request headers and a shared handler; no console output in TryCatch; `CloneParseId` failure reporting. Acceptance (FS-REL-01c Gate 4 advisory, maintainer 2026-12-02): the REL-067 repros are ported to the new `Func<Task>` overloads, not just un-quarantined | H6 (REL-049) | REL-047, 048, 049 | WP-01a (quarantine); an ADR only if the `[Obsolete]`/removal route or the `CloneParseId` behavior change is chosen | defect fix; deprecation = contract change |
| WP-19 | FS-REL-19-EF-ANALYTICS *(proposed after Phase A, no draft yet)* | `AnalyticsQueryBuilder` overload binding for grouped Sum/Avg/Max/Min (obsolete API, kept under §R.3) | — | REL-050 | WP-01a, WP-01b, WP-02a | no (defect fix) |
| WP-17 | FS-REL-17-CLAIMS | README and package descriptions aligned with ContractMatrix.md; tiers; stale V1 docs | — | (claims) | all functional WPs; **ADR-REL-010** | no |
| WP-16 | FS-REL-16-RELEASE-2-0 | 2.0 version plan, preflight CONFLICT bumps, deprecation messages, release notes; no publishing | — | REL-043 | all; **ADR-REL-012**; §R.7 satisfied | n/a |

**WP-02 split (2026-12-01):** WP-02 (FS-REL-02-COMPOSITION, now deleted) is split into **WP-02a** (persistence, first), **WP-02b**
(caching), **WP-02c** (application) and **WP-02d** (EDA); 02b, 02c and 02d depend on 02a only. Each part declares
`public_surface_delta: "breaking"` (manual Gate 1), updates its own packages' READMEs and release-notes section, and reuses the
README-snippet mechanism that WP-02a delivers. Later WPs that listed WP-02 now name the part they need (WP-03/04/06/19: WP-02a;
WP-07 and WP-08: WP-02a and WP-02c; WP-09/13: WP-02d; WP-12: WP-02b). WP-07 needs WP-02c because its REL-040 Dapper part rewrites
`UnitOfWork<TContext>.SaveChangesAsync` and `ExecuteInTransactionAsync` (`Dapper/UnitOfWork.cs:41-44, 70-76`), the
`ITransactionalUnitOfWork` members that WP-02c forwards to `TransactionBehavior` (ADR-REL-013, Dapper forwarding), and its
UoW-enlistment behavior is verified through the public registration path (§5.2), which exists only after WP-02c (added 2026-12-01).

**WP-02 classification (2026-11-30, ADR-REL-013 revision):** L1 defect fixes inside WP-02 (no public-surface change):
REL-010, REL-031 (DI part), REL-036 (R1 error text, Kafka validation message), REL-051 (`InboxIdempotencyMiddleware`
registration with `UseInboxIdempotency=false`; added 2026-12-01, evidence in DefectRegister.md). Contract changes decided by ADR-REL-013:
REL-001, 038, 041 (registration), 036 (default `IEventContextAccessor`, Mongo `OutboxDispatcherOptions` rename), 037
(registration), 042 (captive `IndexInitializer`, `IOutboxMessageHandler`). Outside WP-02's ADR: REL-041 atomicity claim
(ADR-REL-007), REL-042 index-failure visibility (ADR-REL-011), REL-037 category loss (ADR-REL-008).

**WP-02 prerequisites (2026-11-30):** ADR-REL-013 was accepted by the maintainer (as merged at `6ec853c`), so the ADR
prerequisite is satisfied. WP-01a, the remaining prerequisite, is delivered (merged at `ee19917`;
registration-level repros for REL-037/041/042). The four FS-REL-02 parts are drafts.

ADR-REL-013 (3i) prerequisite satisfied with a maintainer-accepted deviation (2026-11-30): REL-037, 041 and 042 reproduce at registration level because REL-001 masks container-level builds; the remaining parts are FS-REL-02 Expected Interim Failures.

**WP-01 split (2026-11-30):** WP-01 (FS-REL-01-HARNESS, now deleted) is split into **WP-01a** (FS-REL-01a-QUARANTINE) and
**WP-01b** (FS-REL-01b-CONTRACTS). WP-02 depends on WP-01a only. WP-01b is required before WP-03. The other WPs that listed WP-01
(WP-04, WP-05, WP-15, WP-19) keep the old meaning and list both; WP-18 needs only the quarantine (WP-01a).

## 3. Order

Default order (§A9), with deviations justified:

> **Maintainer decision D8 (2026-12-02, `docs/Reviews/2026-12-DeepReview/DECISIONS.md`):** docs/tooling-only work (no `src/`
> changes) may run outside the single pipeline slot. The order below governs work that changes `src/`. FS-REL-01c-QUARANTINE-REVIEW
> (test-only quarantine import, drafted 2026-12-02) is not docs/tooling-only: it adds tests and so takes the slot, like WP-01a.

> **Near-term order (maintainer, 2026-12-02, `docs/Reviews/2026-12-DeepReview/DECISIONS.md` §4).** This replaces the order of the
> pending items below wherever they conflict:
> 1. FS-REL-01c-QUARANTINE-REVIEW (quarantine import of REL-047, 049, 053 … 073)
> 2. FS-REL-RELEASE-GATE (register "Affected packages" column; preflight blocks CRITICAL REPRODUCES). Until it merges: no version
>    bump of Provider or Utilities.
> 3. FS-DR-04 (dependency hygiene, central package management; `docs/Reviews/2026-12-DeepReview/08-Roadmap.md`)
> 4. FS-DR-MEDIATR (ADR-REL-020 internal dispatcher; L3, manual Gate 1; needs ADR-REL-020 accepted)
> 5. FS-REL-02c-APPLICATION (depends on FS-REL-01c and FS-DR-MEDIATR)
> 6. FS-REL-02a-EF-PROBE (backlog item, with GAP-413)
>
> Unchanged deadline: **FS-ARCH-C `init` by 2027-01-15** (needs ADR-REL-021 accepted). Items not listed keep their relative order
> below. Every ADR stays Proposed.

1. **WP-01a** Quarantine (imported repros, controls, CI filters, known-defects job). This also resolves the two QGS suppressions that
   expire 2027-02-28, because WP-01a creates the Kafka test project and maps the Dapper sources.
2. **WP-02a** Composition root, persistence (first), then **WP-02b** caching, **WP-02c** application and **WP-02d** EDA, which depend only on WP-02a
   and can run in any order or in parallel. **WP-01b** (contract suites) can run in parallel and must merge before WP-03.
3. **FS-ARCH-C (remainder: C-01, C-03, C-04)**. *Deviation:* this is pulled forward, because its exceptions expire on **2027-02-28**
   (about 13 weeks from 2026-11-29). C-02 is absorbed by WP-05. **FS-ARCH-C must start (pipeline `init`) by 2027-01-15** to meet the
   2027-02-28 expiry; it does not wait for WP-02b..d.
4. **WP-03** EF query (H1), then **WP-04** Dapper translation (H1), **WP-15** failure visibility (H6) and **WP-05** error translation (H7,
   which removes the FS-ARCH-C-02 reflection). WP-05 must merge before 2027-02-28, or FS-ARCH-C-02 needs the renewal decision in §5.
5. **WP-06** Destructive semantics and parity, then **WP-07** Dapper writes and **WP-08** Mongo UoW.
6. **WP-09** Outbox, then **WP-11** Inbox, **WP-10** Kafka and **WP-13** NATS. *Deviation:* Inbox before Kafka. The inbox contract
   (ADR-REL-002) changes the consumer pipeline that Kafka's commit policy depends on.
7. **WP-12** Caching and resilience.
8. **WP-14** Operational semantics. **WP-18** (Utilities HTTP, REL-047 is a security HIGH) and **WP-19** (EF grouped analytics) are
   independent of the provider chain and can run any time after WP-01a (WP-19 also after WP-01b and WP-02a); WP-18 should not wait for step 8.
9. **WP-17** Align advertised claims.
10. **WP-16** Release 2.0 version plan and release, once §R.7 allows it (no open CRITICAL in released packages).

**TESTING-GOVERNANCE-001 (FF-T09/FF-T10):** enforced inside WP-01a and WP-01b for the new conformance projects from day one (new tests comply,
K.1). Flipping `ReportOnly = false` repo-wide is scheduled with WP-14, after the existing violations are fixed or baselined.

## 4. Reconciliation with the pending queue

| Item | Decision | Reason |
|---|---|---|
| **FS-CONF-D** | **SPLIT** | (a) The provider parity suite (`OutcomeParityTests`, project back in the `.sln`, provider-parity job with `assert-tests-ran.sh`) is **ABSORBED into WP-01b** (project and job) and **WP-05** (translator parity rows, which are the error-translation contract). (b) `OutcomeV2InvariantsTests` I1/I2/I9 and the outcome-round-trip I9 job are **ABSORBED into WP-15**. I1 is exactly the invariant broken by REL-046. (c) "Correct the shipped claims" is ABSORBED into WP-17. The draft is not edited; it is marked superseded by this table |
| **FS-QGS-B** | **SPLIT / SUPERSEDE** | Kafka test project → **WP-01a** (skeleton with REL-025/026 repros, which resolves `NO_TEST_PROJECT` before 2027-02-28) + **WP-10** (unit coverage). Dapper tests for the 5 files → **WP-01a** (conformance mapping) + **WP-04/WP-07** (behavioral tests). EfErrorTranslator IEG coverage → **WP-05**. Utilities enums coverage → **KEEP** as a residual micro-spec (not recovery work; can run any time). Suppression removal: in the WP that makes `qgs gate --mode strict` pass for each pattern, at the latest WP-01a |
| **FS-ARCH-C** | **SPLIT** | C-02 (EfErrorTranslator reflection) is **ABSORBED into WP-05**, whose per-dialect translator uses typed `SqlException`. C-01 (Application→EDA.Abstractions), C-03 (MigrationValidationStrategy delegate) and C-04 (ShadowExecutionChannel token) are **KEPT** as FS-ARCH-C and scheduled third. Note: the draft's `constraints.public_surface_delta` is free text, which violates contracts.md §1 (README §Conflicts) and must be fixed before `ctx.py init` |
| TESTING-GOVERNANCE-001 / FF-T09–T10 | **KEEP** (scheduled) | See §3 |
| TESTING-COVERAGE-001 | **KEEP** | Coverage-percentage policy is not contract evidence (§R.4). Conformance results replace it as the recovery acceptance signal. The policy decision stays with the maintainer |
| TESTING-DEPS-001 (SSH.NET pin / Testcontainers 4.14) | **KEEP** | The new projects use the same pin (Testcontainers 4.4.0 + SSH.NET 2026.0.0, as in the Phase A harness) to avoid widening the migration. Revisit after WP-01a |
| SIMPLIFICATION-005 (NATS per-class broker fixture) | **KEEP** | The WP-01b fixture design (one container per class fixture) is the pattern. Apply it to NATS.Tests in WP-13 |
| UNIFICATION-001 (Mongo SaveChanges) | **ABSORB → WP-08** | = REL-017 (EXECUTED) |
| UNIFICATION-002 (resilience divergence) | **ABSORB → WP-14** | = REL-045 |
| CORRECTNESS-002 (EventSourcing outside the `.sln`) | **ABSORB → WP-16/WP-17** | Release question; ADR-REL-012 recommends adding it to the `.sln` with the *Contracts-only* tier |
| CORRECTNESS-003 (EF Core in Domain.Specifications) | **KEEP** (Known Debt) | ADR-REL-012 asks the maintainer to choose 2.0 or 3.0 |

## 5. Hard deadline: 2027-02-28

| Exception | Resolved by | If late |
|---|---|---|
| QGS `NO_TEST_PROJECT` Kafka / Dapper | WP-01a (Kafka test project + Dapper conformance mapping) | Proposed renewal: one 90-day renewal citing FS-REL-01a, only if WP-01a is in implementation on 2027-02-14 |
| FS-ARCH-C-01 Application → EDA.Abstractions | FS-ARCH-C (order position 3) | No renewal proposed. This is a Cardinal Rule 1 exception; if late, the maintainer decides |
| FS-ARCH-C-02 EfErrorTranslator reflection | WP-05 | Proposed renewal tied to WP-05, if WP-05 has passed Gate 1 by 2027-02-14 |
| FS-ARCH-C-03 MigrationValidationStrategy | FS-ARCH-C | No renewal proposed |
| FS-ARCH-C-04 ShadowExecutionChannel CA2016 | FS-ARCH-C | No renewal proposed |

## 6. Backlog proposal (record only, not implemented)

**RELEASE-GATE-001: release preflight reads a machine-readable defect register.** Add `docs/Refactors/Reliability/DefectRegister.json`:
`[{id, component_packages[], severity, status}]`, generated from or checked against DefectRegister.md by a CI script. Teach
`.github/scripts/release/preflight.py` to block (exit 2, verdict `blocked`, reason `open-critical-defect REL-NNN`) any package listed
under an open CRITICAL entry, unless a signed waiver file names it. This enforces CLAUDE.md §R.7 mechanically. Also fix
`ci.yml:421-431`, which treats preflight exit 2 as a pass, so that the dry-run job reports `blocked` visibly. It may stay
non-required. To be added to ARCHITECTURE_BACKLOG.md by the maintainer or in WP-16.
