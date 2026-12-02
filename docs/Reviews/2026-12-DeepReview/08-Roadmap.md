# 08 — Roadmap: Integration with the Existing Plan

All entries are **strategic recommendations** for the maintainer. Nothing is added to DefectRegister, the backlog or the pipeline
by this review.

## 1. Constraints honored

- **CLAUDE.md §R:** defect fixes are L1 only with a REL entry, a failing-first repro and the `KnownDefect` trait. Contract changes
  need an accepted ADR. Nothing is removed during recovery (§R.3); "remove" below always means "does not ship in the unpublished
  2.0 surface", decided by an ADR.
- **One FeatureSpec in implementation at a time** (single pipeline slot).
- **FS-ARCH-C starts (`ctx.py init`) by 2027-01-15**; its exceptions expire 2027-02-28. **WP-05** must merge before 2027-02-28,
  or FS-ARCH-C-02 needs a renewal.
- **§R.7:** no `release/*` tag while a CRITICAL entry is open in a released package. If the maintainer registers the five new
  CRITICAL candidates (CAND-101, 107, 201, 301, 303), they become 2.0 release blockers for Result, Application,
  Provider/Utilities and EF.

## 2. Mapping of every recommendation

### 2.1 Into existing FeatureSpecs (scope change proposed)

| Recommendation | Existing item | Change |
|---|---|---|
| CAND-302 (every command fails under TransactionBehavior), CAND-105 (`Use*` flags inert), CAND-109 (pipeline order) | **FS-REL-02c-APPLICATION** | Add acceptance tests: (a) `Send` a command through the real container over EF and assert the commit; (b) every `Use*=false` removes the behavior and its dependency requirement, or the flag is deleted from the ADR-REL-013 surface; (c) pin the behavior order (IMP-311). Eager enlistment is the L1 fix for CAND-302 |
| FEAT-701 seam defaults (`IDomainEventCollector`, `IEventContextAccessor`) + FEAT-704 startup checks | **FS-REL-02c / 02d** | Builders register default implementations and contribute startup checks with actionable messages |
| Missing compiled-query registration passes `ValidateOnBuild` (GAP-413), misleading EF probe message | **FS-REL-02a-EF-PROBE** | Include GAP-413: fail at startup, naming `AddCompiledQueriesPersistence` |
| CAND-209 (key collisions), CAND-215 (CancellationToken, materialize-all), CAND-208 (shared `IMemoryCache` SizeLimit) | **FS-REL-03-EF-QUERY** | Widen the REL-005 acceptance corpus; add a CancellationToken; private `MemoryCache` |
| CAND-101, 104, 114, 118 (Outcome round-trip, PagedOutcome failure path, combinators, parameterless ctor) | **FS-REL-15-FAILURE-VISIBILITY** | Add invariants: no success from `new()`/`default`/deserialization; PagedOutcome failure path. Removing the public parameterless ctor is L3 and needs an ADR (part of FS-DR-05) |
| CAND-103 (exception text to clients), CAND-108 (command exceptions bypass `IErrorPolicy`), CAND-112 | **FS-REL-05-ERROR-TRANSLATION** | Error policy applies to commands; ProblemDetails `detail` is sanitized; status and category agree |
| CAND-304 (Mongo outbox, no lease), CAND-303 (if not done earlier, see FS-DR-08) | **FS-REL-09-OUTBOX** | Lease semantics for Mongo, as for EF (ADR-REL-001) |
| CAND-102, 106, 107, 116 (idempotency) + FEAT-702 (durable store, unified with the inbox) | **FS-REL-11-INBOX** | One state machine for request idempotency and message inbox. **CAND-107 is CRITICAL**; if WP-11 is too far away, split it out as FS-DR-06 (below) |
| REL-025 root cause (`DateTimeStyles` misuse in `KafkaMessageMapper.ParseUtc`) | **FS-REL-10-KAFKA** | Add to the register entry and to the repro assertion |
| FEAT-706 write-side invalidation (GAP-411) | **FS-REL-12-CACHING** | Acceptance: write → read returns the new value across two instances |
| FEAT-703 telemetry helper + health checks (DEBT-313, IMP-308/309), CAND-110/111, GAP-416, IMP-312 TimeProvider | **FS-REL-14-OPERATIONAL** | Extend scope |
| CAND-201 (Provider mis-binds camelCase, throws bare `Exception`), CAND-213, CAND-214, CAND-204 (TryCatch ordering) | **WP-18** (draft not written yet) | Include them. CAND-201 is CRITICAL and an unreleased regression: Provider/Utilities must not be packed at 1.0.4/1.0.5 again |
| CAND-308 (Mongo dual `Version`) | **FS-REL-08-MONGO-UOW** | Include |
| README/docs corrections (DEBT-104/105/106, AIX-602/603/612) | **FS-REL-17-CLAIMS** | **Pull the factual corrections forward** into FS-DR-02. Wrong type names are not "claims"; they block every consumer today. WP-17 keeps the maturity and tier alignment |
| ApiCompat/package validation, version-derivation check (DEBT-103), orphan `Infrastructure.Persistence` 1.0.10 deprecation (DEBT-112), same-version/different-content packages (CAND-219) | **FS-REL-16-RELEASE-2-0** / ADR-REL-012 | Extend scope |
| IMP-303 (rename and reclassify EDA.Abstractions instead of moving `IIntegrationEvent`), DEBT-320 (stale draft) | **FS-ARCH-C** | Fix the draft (C-02 → WP-05, `public_surface_delta` enum) before `init`. Decision D6 chooses C-01's resolution |
| Stale baseline docs (DEBT-113), Wiki as "authoritative" (DEBT-107) | maintainer L0 | Update Baseline §5 and ContractMatrix §6–7; mark `docs/Wiki/01-11` as historical in CLAUDE.md §I |
| Register updates in [02 §3](02-Defect-Candidates.md#3-updates-to-existing-register-entries-proposals-not-applied) | DefectRegister (maintainer) | Apply if accepted |

### 2.2 Backlog items affected

| Backlog item | Effect |
|---|---|
| SIMPLIFICATION-001 (analytics) | Becomes a pre-2.0 decision: the obsolete API is the only one that works on Mongo and Dapper (CAND-305). Either implement typed aggregations on both providers (IMP-305) or remove the `[Obsolete]` from `IAnalyticsSpecification` until parity exists |
| SIMPLIFICATION-002 (CA1848) | Blocked on a benchmark harness (FS-DR-14) |
| BUILD-DEPS-001 | Superseded by FS-DR-04 (it lists 5 of 22 floating references) |
| CORRECTNESS-002 (EventSourcing outside the sln) | Merge into FS-DR-05 (contracts fix + sln + tier) |
| CORRECTNESS-003 (EF Core in Domain.Specifications) | IMP-305 removes it as a side effect, so the 2.0-vs-3.0 decision (README §4 item 7 of the Reliability program) can be "2.0 if IMP-305 is accepted" |
| UNIFICATION-001/002 | Unchanged (WP-08/WP-14) |
| New: TryCatch/Utilities/Provider post-2.0 deprecation pipeline (IMP-314) | Backlog proposal only (§R.3) |

### 2.3 New FeatureSpec candidates (FS-DR-NN)

| ID | Scope | Level | Public surface delta | Prerequisites | Acceptance criteria (executable) |
|---|---|---|---|---|---|
| **FS-DR-01** Consumer packaging | `GenerateDocumentationFile`, SourceLink, `snupkg`, `EnablePackageValidation`; a README for the 8 packages without one | L1 | none (package content only) | none | A CI script packs all `src/*` and asserts that every nupkg has `lib/**/<id>.xml`, a `README.md`, and a symbols package; package validation passes |
| **FS-DR-02** Consumer docs as executable truth | Fix the two copied READMEs; `Result` → `Outcome` everywhere; extend `ReadmeSnippetTests` to every C# block in every shipped README, compiled against the **packed** packages; fix the sample (no V2 names) | L0/L1 | none | FS-DR-01 (packing in CI) | 0 failing blocks across all packed READMEs; the extractor fails on an unmarked uncompilable block; the sample builds from packages, not project references |
| **FS-DR-03** Analyzers that protect consumers | Fix DSR0007 (match by symbol), DSR_DOM_001, the DSR_RES_001 bypasses; bundle analyzers into `Result` (`analyzers/dotnet/cs`); wire them into `src/`; new DSR_RES_003 (discarded Outcome) and DSR_RES_004 (`new Outcome<T>()`) | L2 (new diagnostics; consumer-visible errors) | additive (diagnostics) | none | Analyzer tests run against **metadata references** of the real packages; a consumer project referencing only `Result` gets the diagnostics; `src/` builds clean with them on |
| **FS-DR-04** Dependency hygiene and a real Rule-1 gate | `Directory.Packages.props` with exact versions; no floating versions in `src/`; Dsr→Dsr edges as `ProjectReference`; remove the unused TryCatch reference from EF/Mongo/Dapper; replace the grep job with a csproj graph check plus a mutation self-test (IMP-301/302/306) | L1 (nuspec dependency removal noted in release notes) | dependency metadata only | none | A fresh consumer restores each package alone with no NU1605; the CI gate fails on each of three injected forbidden edges (self-test); `dotnet nuget why` shows no Newtonsoft.Json in any provider; every provider's tests run on the dependency versions its package declares (no test-process unification above the declared version, e.g. Npgsql 10 in Persistence.Conformance vs Dapper's declared 9.0.0; FS-REL-01c Gate 4 advisory, maintainer 2026-12-02) |
| **FS-DR-05** 2.0 surface coherence (ADR bundle) | One ADR per item, implemented together: remove the duplicates (`Domain.Events.IDomainEventDispatcher`, the second `IEventSourcedRepository`); fix the EventSourcing contracts (TId, rehydration hook, snapshot version) and add the project to the sln (CORRECTNESS-002); drop or reject `PublishOptions.ScheduledAtUtc/TimeToLive` (CAND-306); remove the public parameterless `Outcome` constructors and add `[MemberNotNullWhen]` to `Outcome<T>.Value`; analytics decision (CAND-305) | L3 | breaking (unpublished 2.0 surface mostly) | ADRs accepted (decisions D2, D3) | PublicAPI files updated; ApiCompat report attached; a test per removed hazard (for example, `new Outcome<T>()` no longer compiles); for `ScheduledAtUtc`, the test fails if a scheduled message is dropped (REL-072; FS-REL-01c Gate 4 advisory, maintainer 2026-12-02) |
| **FS-DR-06** Idempotency defects (only if WP-11 is later than 2.0-critical) | CAND-107 (CRITICAL), 102, 106, 116 | L1 (CAND-107/102/106 behave wrong → right) | none | REL entries; FS-REL-02c | Through the real container: B with A's key → conflict, never A's value; a transient failure is not replayed; an in-flight duplicate → `ConcurrencyConflict`, not Critical |
| **FS-DR-07** Domain correctness | CAND-202 (spec `And`/`Or` shape and null-criteria), CAND-205 (transient equality), CAND-212 (`ValidationCollector` reset), CAND-217 | L1 for 202/212/217 (contract intent evident); **L3 for 205** (equality semantics) | none / semantic (205) | REL entries; ADR for 205 | Property-based tests for composition (tests/CLAUDE.md testing-ai-safety): `a.And(b)` keeps both shapes; `all.Or(x)` ≡ all; two transient entities are not equal |
| **FS-DR-08** EF unit-of-work correctness | CAND-303 (always the scoped context: L1); CAND-301 (atomicity semantics: eager enlistment plus a shared-connection requirement, **or** reject multi-context transactions at composition) | L1 (303) + L3 (301, ADR) | semantic (301) | REL entries; ADR "one transaction / many contexts" (decision D7); FS-REL-02c | PostgreSQL + SQL Server Testcontainers: two-context command is all-or-nothing, or composition fails with a clear message; with `AddValidationMode` enabled, the outbox row is saved with the aggregate |
| **FS-DR-09** Domain-event → outbox bridge (FEAT-701) | Collector + dispatcher → `IEventBus` default implementations; dispatch inside the transaction | L2/L3 (new default behavior; ADR if seams change) | additive | FS-REL-02c, 02d, FS-DR-05 (duplicate interface removed) | A command raising a domain event produces exactly one outbox row in the same transaction with no consumer-supplied seams; a failure rolls both back |
| **FS-DR-10** Consumer skill v1 | `docs/consumer/` (SKILL.md, selector, S1 + S3 recipes, references for implemented capabilities only), the AGENTS.md/GEMINI.md generator, CI compile of all snippets | L0/L1 (docs + tool) | none | decision D5 (CLAUDE.md §A carve-out); FS-DR-02 | The R7 harness with the skill installed: S1 green in ≥ 2/3 runs with 0 bypassed components (Claude Code; Codex/Gemini recorded) |
| **FS-DR-11** Agent evaluation harness | Port `annex/experiments/run-experiment.sh` into `tools/agent-eval/` with scoring (build, tests, compile-error sites, seams, bypasses, iterations, transcript path check) | L1 (tooling) | none | none | One command produces the scored table of [05 §2.2](05-AI-Friendliness.md#22-results) |
| **FS-DR-12** Templates (FEAT-705) | `dotnet new dsr-api`, `dsr-service` generated from the recipes | L2 (new package) | new package, no runtime API | the S1/S3 recipes green | Template instantiation builds and its tests pass in CI |
| **FS-DR-13** Benchmark harness (IMP-313) | `benchmarks/` BenchmarkDotNet project, not packed | L1 | none | none | Baseline numbers committed for spec fingerprinting, the pipeline, Outcome allocation, Dapper SQL generation |
| **ADR (no FS)**: MediatR (DEBT-306/GAP-408, IMP-310) | Keep and disclose / pin 12.x / internal dispatcher | — | decides whether `IUseCase : IRequest` stays (2.0-only window) | decision D4 | — |

## 3. Proposed sequence (single slot)

Dates are targets, assuming the observed pace (WP-01a and WP-02a each took a few days). **Bold** marks a change to the current
plan.

| # | Slot | Why here |
|---|---|---|
| 0 | Maintainer decisions D1–D8 (README §6); register new REL entries; fix the FS-ARCH-C draft | No implementation needed; unblocks Gate 1 classification |
| 1 | **FS-DR-04** dependency hygiene + real Rule-1 gate (Dec) | Small. It fixes the consumer NU1605 and gives FS-ARCH-C a gate that actually checks Rule 1 |
| 2 | FS-REL-02c-APPLICATION, **with the amended acceptance** (CAND-302/105/109) (Dec) | Otherwise it ships a pipeline that fails every command |
| 3 | FS-REL-02a-EF-PROBE (+GAP-413) (Dec–Jan) | Already queued before 2.0 |
| 4 | **FS-ARCH-C**: `init` no later than **2027-01-15** (with D6) | Hard deadline |
| 5 | FS-REL-02d-EDA (+ default `IEventContextAccessor`, startup checks); FS-REL-02b-CACHING | Already queued; can swap with step 3 as long as step 4 keeps its date |
| 6 | **FS-DR-08** EF unit-of-work correctness | CRITICAL ×2; prerequisite for any S2/S3 claim and for WP-09 |
| 7 | FS-REL-03 (+CAND-209/215/208), FS-REL-04, FS-REL-15 (+Outcome items), **FS-REL-05 by 2027-02-28** (+CAND-103/108/112) | Existing order; WP-05 deadline |
| 8 | **FS-DR-07** Domain correctness; **FS-DR-06** if WP-11 is not reachable before the 2.0 freeze | Published-impact defects in Domain/Specifications |
| 9 | **FS-DR-01 → FS-DR-02 → FS-DR-03** (packaging, docs truth, analyzers) | Highest leverage for AI consumption; each needs only a few days. FS-DR-02 can start earlier if the slot frees up, because it touches docs and tests, not src |
| 10 | **FS-DR-05** 2.0 surface coherence (ADR bundle) → **FS-DR-09** domain-event bridge | Public-surface changes must land before 2.0 (§R.7) |
| 11 | WP-06, 07, 08 (+CAND-308), 09 (+CAND-304/303 residue), 11 (+idempotency, FEAT-702), 10 (+REL-025 root cause), 13, 12 (+FEAT-706), 14 (+FEAT-703 etc.), WP-18 (+CAND-201, **pull earlier if Provider/Utilities will be packed**), WP-19 | Existing order |
| 12 | FS-DR-11 eval harness → FS-DR-10 consumer skill v1 | The skill documents fixed behavior; the eval measures it |
| 13 | WP-17 claims → WP-16 release 2.0 (+ApiCompat, package validation, DEBT-112) | Existing order |
| after 2.0 | FS-DR-12 templates, FS-DR-13 benchmarks (earlier if WP-12/14 make performance claims), FEAT-702 Redis store, deprecation pipeline for TryCatch/Utilities/Provider (backlog), the skill's S4–S6 recipes | Non-blocking |

### 3.1 What must happen before 2.0 vs after

**Before 2.0 (public surface, naming, coexisting APIs, consumer correctness):**
- FS-DR-01, 02, 03, 04, 05, 07, 08, 09.
- The MediatR ADR.
- Amended FS-REL-02c, 03, 05, 11, 15.
- WP-18 with CAND-201.
- Removal from the 2.0 surface (ADR) of: the duplicate interfaces, `ScheduledAtUtc`/`TimeToLive`, the public parameterless
  Outcome constructors, `Use*` flags that do nothing, and either the obsolete analytics API or its `[Obsolete]`.
- Consumer skill v1 covering S1 and the S3 subset that works.

**After 2.0:** templates, benchmark harness, Redis idempotency store, S4–S6 recipes, the deprecation pipeline for
TryCatch/Utilities/Provider, and any S5/S6 capability (only with consumer evidence).

## 4. Risks of this plan

- **Slot contention.** The plan inserts five FS-DR items before 2.0 into an already long single-slot queue. Mitigation: FS-DR-02
  and FS-DR-11 touch no `src/` code and could run outside the pipeline as L0/L1 changes, if the maintainer allows it (decision D8).
- **ADR load.** The plan adds ADRs for 2.0 surface coherence, unit-of-work atomicity, MediatR and entity equality, on top of
  eleven Proposed ADR-REL drafts. Bundle where possible (FS-DR-05).
- **Release date.** Registering 5 new CRITICAL candidates moves the §R.7 gate. That is the point of §R.7, not a side effect.
