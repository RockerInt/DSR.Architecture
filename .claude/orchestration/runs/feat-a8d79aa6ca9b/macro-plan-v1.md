# Macro Plan

## 1. Feature Decomposition
- Quarantine import of the deep review 2026-12 repros (FS-REL-01c-QUARANTINE-REVIEW). Change level L1: tests, CI wiring and register docs only. public_surface_delta is none and the spec implements no ADR.
  - A. Evidence anchoring (criterion a)
    - The harness snapshot already exists outside the repo: a local git repository at commit 8149ea4, holding a 1:1 snapshot of the scratch verify tree plus the feed packed from 7ae88d4.
    - The defect register records that commit, and every ported repro cites it. This turns the deep review's non-test evidence into stable, citable evidence.
  - B. Provider-neutral core suite (criterion f)
    - Create a new Docker-free core conformance test project. It consumes Result, Domain.Specifications, TryCatch, Utilities and Infrastructure.Provider.
    - Wire it into the required unit-test CI job with the quarantine exclusion filter and the "tests actually ran" assertion.
    - Add it to the known-defects job project list and to the test-filter guard.
    - Solution membership follows the existing convention for conformance projects.
  - C. Repro ports grouped by the suite that receives them (criterion b)
    - Core suite, no infrastructure: REL-053 (Outcome deserialization), REL-055 and REL-047 (Provider client behavior over a local or stub HTTP endpoint), REL-065 (specification And/Or shape loss), REL-067, REL-049 (the TryCatch console-output part).
    - Persistence conformance suite, in-process: REL-054, REL-059, REL-061, REL-062, REL-064, REL-069 (key-level compiled-query shape collisions).
    - Persistence conformance suite, real infrastructure: REL-056 and REL-058 on PostgreSQL 16; REL-070 on a MongoDB replica set; REL-071 on a MongoDB replica set plus SQLite in-memory for Dapper.
    - EDA conformance suite: REL-057 on PostgreSQL 16, REL-063 in-process, REL-072 over the InMemory transport with a recording outbox.
    - API suite: REL-060. It moves to the persistence conformance suite only if it needs the full pipeline.
    - Analyzer suite: REL-066. The consumer dispatcher is compiled against metadata of the built Application assembly, not against stubs in the same compilation (criterion g).
  - D. Composition and environment discipline (criteria c, d, e)
    - Every repro that involves registration composes through public registration extensions in the real DI container, with build-time and scope validation turned on.
    - Every workaround for another open defect stays local to its test and is annotated with that defect's REL ID.
    - Every suite that gains quarantined repros also gains at least one passing contract control. The control proves the environment works.
  - E. Register reconciliation (criteria h, i)
    - Ported entries move from Evidence=non-test to Evidence=test and link their tests. The summary totals are updated.
    - REL-068 (static finding, nothing to run) and REL-073 (packaging) are stated as not ported. For REL-073 the register records which mechanism should cover it: the release-safety preflight or a future pack-and-restore check. That check is not built in this run.
  - F. CI integrity (criterion j, §5.5)
    - Required jobs stay green and their names do not change.
    - On the PR, the number of tests each required job executes is at least the count from the latest green main run.
    - The known-defects job confirms that every quarantined repro fails and every control passes.
- Conceptual phasing: anchor the evidence, then build the core suite and its CI wiring, then port the in-process repros, then the infrastructure-backed repros, then the analyzer repro, and finally reconcile the register.

## 2. Modules Involved
All of these are consumed read-only from test code. No project under `src/` is modified.
- Dsr.Architecture.Result: Outcome, Outcome<T> and PagedOutcome<T> are observed by REL-053 and REL-061, and by the Outcome round-trip control.
- Dsr.Architecture.Domain.Specifications: specification composition and shape keys are observed by REL-065 and REL-069. It carries EF Core transitively (known debt).
- Dsr.Architecture.TryCatch: its console-output behavior is observed by REL-049.
- Dsr.Architecture.Utilities: observed by REL-047 and REL-049. It carries MongoDB.Bson transitively (known debt).
- Dsr.Architecture.Infrastructure.Provider: Provider client behavior is observed by REL-055 and REL-047, and by the PascalCase JSON control.
- Dsr.Architecture.Application: the command/query pipeline is observed through the real container (REL-054, 059, 061, 062, 064). It is also the built assembly that the REL-066 analyzer repro takes as a metadata reference.
- Dsr.Architecture.Persistence.Abstractions: the repository and unit-of-work contracts that the persistence repros run against.
- Dsr.Architecture.Infrastructure.Persistence.EntityFramework: REL-056, REL-058 and REL-069, plus the EF single-context command control.
- Dsr.Architecture.Infrastructure.Persistence.Mongo: REL-070 and REL-071 (the Mongo analytics replacements).
- Dsr.Architecture.Infrastructure.Persistence.Dapper: REL-071 (the Dapper analytics parity gap over SQLite).
- Dsr.Architecture.Infrastructure.EDA, its InMemory transport and the Outbox: REL-057, REL-063 and REL-072.
- Dsr.Architecture.Api: REL-060.
- Dsr.Architecture.Analyzers: REL-066, the analyzer whose diagnostic is masked when stubs are compiled in the same assembly.

## 3. Data Flow
1. Each recorded observation in the snapshotted harness (commit 8149ea4, against packages from 7ae88d4) is mapped to its register entry's Expected line. That line is the assertion of correct behavior.
2. Each repro is restated in the target test suite against repo code through project references. Where registration is involved, it composes through the public registration extensions in the real DI container, with validation on. Where a database or broker is needed, it runs against Testcontainers infrastructure.
3. Executed on main (352cda4), each repro must fail, because the defect is present. Each control must pass.
4. Required CI jobs exclude the quarantined repros by trait and stay green with an unchanged or higher executed-test count. The non-required known-defects job runs them and asserts that every repro fails and every control passes.
5. The defect register is updated to Evidence=test with links to the tests, the harness commit and refreshed totals. That update is the prerequisite FS-REL-02c-APPLICATION and later defect-fix FeatureSpecs need before they can be classified as §R.2 L1 defect fixes.
6. Stop branch: if any ported repro passes on main (no reproduction), the run halts under the maintainer's stop condition. The register is not edited for that entry within this run.

## 4. Risks
### 4.1 Architecture Risks
- The core suite is described as provider-neutral, but it carries EF Core (through Domain.Specifications) and MongoDB.Bson (through Utilities) transitively. If tests use those types directly, the known leaks become entrenched in a suite meant to be neutral.
- Provider-specific repros (EF, Mongo, Dapper) could seep into the shared provider-neutral conformance infrastructure of the persistence suite instead of staying in provider-specific fixtures.
- The analyzer suite's new dependency on the built Application assembly must stay a test-only edge. The Analyzers source project must not gain any reference to Application.
- Workarounds for other open defects (for example a consumer event-context accessor for REL-036) could be mistaken for, or later promoted into, source abstractions. They must stay local to their tests and carry the REL annotation.
### 4.2 Testing Risks
- Drift between the packed-package snapshot (7ae88d4) and main (352cda4) may make some observations not reproduce. That triggers the maintainer's stop condition and halts the whole run. The risk is highest for observations that depend on composition or serialization, where intervening commits may have changed behavior.
- The masking cause recorded for REL-066 (stubs in the same compilation) can recur if the metadata-reference requirement is only partly met, which would produce a false pass.
- A repro written against a weaker assertion than the register's Expected line would fail for the wrong reason, or would not detect the eventual fix. That breaks §R.5 and §5.5.
- The executed-test count in the required unit-test job must not drop. Adding a new project with only quarantined tests plus controls must still increase or hold the count, and the "tests ran" assertion must recognize the new project.
- Repros that depend on Testcontainers (PostgreSQL 16, Mongo replica set) can be flaky or slow. A flaky control in a required job would block unrelated work.
- REL-060 and REL-054 have conditional targets or infrastructure in the inventory ("or Persistence.Conformance", "or PostgreSQL"). An unresolved choice could yield two divergent repros, or none.
### 4.3 Governance Risks
- C.1: no exposure in `src/`. All new edges point from tests to `src/`, and the CI dependency-direction check inspects `src/` only. This agrees with the Pipeline Architect's PASS.
- C.2: low exposure. Provider types appear only in provider-targeted test fixtures. The core suite's transitive provider dependencies are pre-existing known debt, observed but not extended. This agrees with the Pipeline Architect.
- C.3: no exposure, as long as nothing under `src/` and no PublicAPI declaration file is touched. Any accidental `src/` edit would invalidate the L1 / surface-none classification on which delegated Gate 1 depends. This agrees with the Pipeline Architect.
- C.4: no exposure. No abstraction member is added, and the repros are defect-specific per provider by design. This agrees with the Pipeline Architect.
- C.5: no exposure. REL-071 exercises the existing obsolete analytics replacements without changing their deprecation state. This agrees with the Pipeline Architect.
- §R.2 classification: this run is not itself a defect fix. It is L1 because it changes tests, CI wiring and docs only, and it implements no ADR. On that basis delegated Gate 1 (macro-approver, L0–L1, surface none) is within its authority.
- §R.5: quarantined repros must never run in a required job or in the QGS gate. A misconfigured filter on the new project would violate this.
- CI workflow edits (adding the new project to the required unit-test job, the known-defects list and the filter guard) must not rename or remove any job, must keep all 11 required check names matching, and must never add known-defects to the ruleset. A stealth change here would be a governance break even though no `src/` code changes.
- §F.9: EF repros must use real PostgreSQL. No DbContext mocking.

## 5. Strategic Options
- Option A: a single run that ports all 21 entries across the five suites, as specified. Trade-offs: one register reconciliation and one CI wiring change, and the run unblocks FS-REL-02c and the later defect fixes at once. But the stop condition is all-or-nothing, so one non-reproducing repro halts the whole import, and the review surface is large.
- Option B: a single run with internal conceptual phasing (evidence anchoring, then core suite and CI wiring, then in-process repros, then infrastructure-backed repros, then the analyzer repro, then register reconciliation), with each repro checked for reproduction on main as soon as it is ported. Trade-offs: same scope and outcome as A, and the non-reproduction risk surfaces early, before the Testcontainers-heavy work. It adds no extra governance overhead, but it requires discipline to keep the phases conceptual rather than separate deliverables.
- Option C: split into several FeatureSpecs (core suite, persistence, EDA/API/analyzer). Trade-offs: a smaller blast radius per stop condition. But it means new specs not authored by the maintainer, several consumptions of the single pipeline slot, several register edits, and a delayed prerequisite for FS-REL-02c. The FeatureSpec does not ask for this.

## 6. Recommended Path
- Primary: Option B. Execute the FeatureSpec as written in one run, phased conceptually so that each repro's reproduction on main is confirmed early. Order the in-process and core-suite repros before the Testcontainers-backed ones, and do the register reconciliation last. Resolve the conditional targets (REL-054 infrastructure, REL-060 suite) toward the simplest suite that reproduces the observation through the real container. Keep provider-specific code in provider fixtures, keep the analyzer's Application reference test-only, and keep the required CI check names unchanged.
- Fallback: if any repro passes on main, halt the run under the maintainer's stop condition and report the non-reproducing entries with their harness-versus-main evidence. The maintainer can then re-scope (for example, mark those entries in the register through a separate docs change and re-run this spec without them, along the lines of Option C).

## Architecture

### 1. Domain Impact
- AggregateRoot<TId> (Domain): no change. The REL-068 incompatibility with the EventSourcing contracts is recorded in the register only and is not ported (criterion h).
- Outcome / Outcome<T> / PagedOutcome<T> (Result): no change. Tests observe them only (REL-053 deserialization, REL-061 failing paged query).
- Specification<TId, TAggregate> (Domain.Specifications): no change. Tests observe it only (REL-065 And/Or losing shape, REL-069 compiled-query shape-key collisions).

### 2. Layer Boundaries
- Layers touched: none in src/ (out_of_scope: "Any src/ change"). Only test projects change, and they consume these layers in dependency order: Domain (Result leaf, TryCatch, Utilities), Specifications (Domain.Specifications), Persistence.Abstractions, Application, Infrastructure (Persistence.EntityFramework / Mongo / Dapper, EDA / EDA.InMemory / Outbox, Provider, Api, Analyzers).
- Direction of flow: one way, from test projects to src/ projects. Nothing in src/ gains a ProjectReference, so the inward src graph checked by the ci.yml `dependency-direction` job (which inspects src/ csproj files only) does not change. New test-side edges: the new tests/Dsr.Architecture.Conformance.Core.Tests references Result, Domain.Specifications, TryCatch, Utilities and Infrastructure.Provider. tests/Dsr.Architecture.Analyzers.Tests, which today references only src/Dsr.Architecture.Analyzers, needs the built Application assembly as a metadata reference for the REL-066 repro (criterion g). No test project may reference another test project (tests/CLAUDE.md K.7).

### 3. Leakage Risks
- Analyzers.Tests gains a dependency on the built Application assembly for REL-066. This stays a test-only edge; the Analyzers src project must not gain a reference to Application.
- Conformance.Core.Tests is described as "no Docker / core", but Domain.Specifications brings in EF Core and Utilities brings in MongoDB.Bson transitively (known debt). The tests must not use those provider types directly, or the known leak gets entrenched in a provider-neutral suite.
- Persistence.Conformance.Tests gains provider-specific repros (EF for REL-056/058/069, Mongo for REL-070/071, Dapper/SQLite for REL-071). Provider-specific types have to stay in provider-specific fixtures, not in the shared provider-neutral conformance infrastructure.
- Workarounds for other open defects (for example a consumer IEventContextAccessor for REL-036, criterion c) must stay test-local and carry the REL ID in a comment. They must never be promoted into src/ abstractions.

### 4. Cardinal Rule Review
- C.1: PASS — no src/ ProjectReference changes; the new edges go only from tests/ to src/, and the CI dependency-direction check covers src/ only.
- C.2: PASS — no abstraction package is modified; provider types appear only in test code that targets provider projects.
- C.3: PASS — public_surface_delta is none, nothing in src/ changes, and the Result PublicAPI files are untouched.
- C.4: PASS — no abstraction member is added. Repros are defect-specific per provider (EF-only for REL-056/057/058/069, Mongo+Dapper for REL-071), and these entries do not need full provider parity.
- C.5: PASS — nothing gets [Obsolete] added or removed. REL-071 exercises the existing [Obsolete] analytics replacements but does not change their deprecation state.

### 5. Known-Debt Interaction
- Y — "Dapper provider at alpha quality (parity gap)": REL-071 adds a quarantined Dapper (SQLite) repro of the analytics parity gap. It observes the debt without extending it.
- Y — "Domain.Specifications -> EF Core": the new Conformance.Core.Tests consumes Domain.Specifications and so carries EF Core transitively. Test-only, not extended.
- Y — "Three coexisting analytics APIs": REL-071 repros target the [Obsolete] analytics replacements on Mongo and Dapper. Observed, not extended.
- Y — "Utilities -> MongoDB.Bson": the new Conformance.Core.Tests references Utilities (REL-047, REL-049) and so carries MongoDB.Bson transitively. Test-only, not extended.
- Y — "Verified reliability defects: docs/Refactors/Reliability/DefectRegister.md": this run moves REL-047, REL-049 and REL-053 … REL-073 (except REL-068 and REL-073) from Evidence=non-test to test, with KnownDefect quarantine.
