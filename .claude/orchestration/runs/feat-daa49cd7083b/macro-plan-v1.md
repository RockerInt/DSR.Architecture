# Macro Plan

## 1. Feature Decomposition
- Quarantine safety net (CLAUDE.md §R.5 made mechanical)
  - Exclusion of known-defect tests from every required test invocation across the four CI workflows that run tests. Each step either combines the exclusion with its existing filter or gains it as its only filter.
  - A static guard in the required "Governance docs check" job. It fails when any test invocation in any workflow lacks the exclusion. The only exemption is the known-defects workflow. The guard ships with its own self-test.
  - A non-required known-defects workflow. It runs only the quarantined tests plus each affected project's contract controls, then checks the outcome with an assert script:
    - Every quarantined test must still fail.
    - Every register entry marked as test evidence must have a quarantined test.
    - Every control must pass. If one does not, the environment is broken and the quarantined failures do not count as evidence.
  - Self-tests for the assert script over synthetic inputs, run in a required job.
  - The known-defects workflow is never added to the branch ruleset.
- Import of the harness evidence (harness commit 82ba444)
  - The 50 non-published known-defect repros and the 4 existing controls move into the repo's test projects. Traits stay as they are and no assertion is weakened.
  - They are spread across four destinations: the existing persistence conformance test project, a new EDA conformance test project, a new Kafka provider test project, and a conformance area inside the existing caching test project.
  - Harness workarounds (closed-generic registrations, relaxed build validation for REL-010, a harness event-context accessor, a counting cache source, a recording publisher) are confined to quarantined tests and controls. Each is labelled with its REL ID and listed in the residual-risks record, which names the FeatureSpec that will remove it.
  - The 10 published-package tests stay in the harness. They remain evidence of published 1.0.x behavior only.
- New executed repros for the ADR-REL-013 prerequisites
  - REL-036, the registration parts of REL-037, REL-038, and the registration parts of REL-041 and REL-042. All run through the real dependency-injection container, using public registration extensions with full build and scope validation.
  - Each outcome is recorded in the register, either as an executed reproduction or as "does not reproduce" with the evidence. In the second case the test is kept as a control.
- Contract controls per project
  - Each test project or area gets at least one passing contract-category control, so its required-job filter never selects zero tests.
  - Controls use the same fixtures and containers as the quarantined repros and assert only behavior that is correct today.
- Defect register evidence model
  - A new Evidence column (test | non-test) in the summary table.
  - Each non-test entry gets a one-line justification. Each test entry links its quarantined test.
- QGS debt retirement
  - The NO_TEST_PROJECT suppressions for the Kafka provider and the Dapper provider are removed through the supported command, and the strict gate passes.
  - Any of the five Dapper source units that the imports leave unmapped gets coverage through honest contract controls on the public surface only. If none is possible, implementation stops and the maintainer is asked.
- Non-regression of required test volume
  - For each required job that runs tests, the PR must execute at least as many tests as the latest green main run. The Gate 4 auditor reports the per-job comparison.

## 2. Modules Involved
All src/ projects below are consumed as systems under test only. None is modified.
- Dsr.Architecture.Infrastructure.Persistence.EntityFramework — EF repros (REL-001/002/003/004/006/009/010/011, the REL-041 registration parts) and the EF controls.
- Dsr.Architecture.Infrastructure.Persistence.Mongo — Mongo repros (REL-001/007/017/018, the REL-042 registration parts) and the Mongo criteria control.
- Dsr.Architecture.Infrastructure.Persistence.Dapper — Dapper repros (REL-001/006/007/008/009/012–016). Target of the NO_TEST_PROJECT suppression removal. Holds the internal ExpressionToSqlConverter pressure point (criterion i).
- Dsr.Architecture.Infrastructure.Caching — caching repros REL-019–024 and the REL-038 decorator-registration repro.
- Dsr.Architecture.Infrastructure.EDA — the event bus composition behind REL-036 and the outbox/inbox behavior behind REL-027–030.
- Dsr.Architecture.Infrastructure.EDA.Abstractions — the event-context accessor and outbox-handler contracts that REL-036 and REL-042 depend on.
- Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework — outbox and inbox persistence behind REL-027–029, and the EF-PostgreSQL translation repros (REL-008/009). These are isolated from the Dapper Npgsql 9.0.0 pin.
- Dsr.Architecture.Infrastructure.EDA.InMemory — retry-disposition repro REL-030.
- Dsr.Architecture.Infrastructure.EDA.Providers.NATS — host start/delivery repro REL-031.
- Dsr.Architecture.Infrastructure.EDA.Providers.Kafka — repros REL-025/026. Target of the NO_TEST_PROJECT suppression removal.
- Dsr.Architecture.Application — pipeline-behavior registration behind the REL-037 registration part.
- Dsr.Architecture.Domain — test aggregates inherit AggregateRoot<TId> as required.

## 3. Data Flow
Evidence comes from the harness at a fixed commit. It enters the repo as test code with its traits intact: each REL repro is labelled as a known defect, and each control is labelled as a contract control. New repros for the ADR-REL-013 prerequisites join it, executed through the real container against repo code.

From there, CI splits the flow two ways.

Required path:
1. Every required test step excludes known-defect tests, so only controls and ordinary tests reach the required jobs.
2. The static guard in the governance check keeps that exclusion in place in every workflow except the known-defects workflow.

Non-required path:
1. The known-defects workflow selects only known-defect tests and the controls of the same projects, and produces result files.
2. The assert script reads those result files together with the defect register's summary table, including the new Evidence column.
3. It checks three things:
   - every quarantined test still fails;
   - every test-evidenced REPRODUCES entry has a quarantined test;
   - every control passed.
4. Its verdict feeds back into the register: an unexpected pass means the register must be updated, and the fixing FeatureSpec removes the trait.

In parallel, the IEG report maps the new test projects to the Kafka and Dapper source units. QGS then no longer needs the NO_TEST_PROJECT suppressions. They are removed through the supported command, and the strict gate confirms the mapping.

At Gate 4, the auditor compares executed-test counts per required job against the latest green main run.

## 4. Risks
### 4.1 Architecture Risks
- Harness workarounds leaking. The workarounds encode the very defects being recorded (open-generic registration gaps, relaxed build validation, a stand-in event-context accessor). If any of them moves into src/ or into shared, non-quarantined test infrastructure, a defect becomes de facto supported composition, and later fixes would read as breaks. They must stay confined, labelled and registered (criterion a2).
- The internal ExpressionToSqlConverter. It is internal and the Dapper project exposes no internals to tests. The only honest coverage route goes through the public repository and statement-builder surface. If that route yields no currently-correct behavior to assert, the work must stop. The plan includes no visibility change and no InternalsVisibleTo change. I agree with the Architect's C.3 AT_RISK rating.
- Npgsql version split. If the persistence conformance project transitively picked up the EF PostgreSQL 10.x provider, the Dapper repros would run on a driver no consumer receives. Keeping the EF-PostgreSQL repros in the EDA conformance project is mandatory until package versions are centralized, which is the known "no centralized package versioning" debt.
- Drift between harness and repo. The harness commit was written against an earlier repo state, so imports may not compile, or may behave differently, against the current HEAD. A repro that passes on HEAD means the defect is already fixed or drifted. That is a register update, not something the import can paper over.
- Test projects referencing other test projects (tests/CLAUDE.md K.7). Shared fixtures across the four destinations must not create such references.

### 4.2 Testing Risks
- Docker-dependent infrastructure (SQL Server, PostgreSQL, Mongo replica set, Redis, NATS, Kafka) adds runtime and flakiness risk to the required "Integration Tests (Testcontainers)" job. Flaky controls would turn required runs red for environmental reasons.
- Contract controls in the same project as quarantined repros must assert genuinely correct behavior. A control that unknowingly sits on a defect would mask environment breakage, or fail the required job.
- Splitting the existing Caching unit step by category could lower the executed-test count in "Unit Tests" if existing caching tests already carry the conformance category. That would fail criterion h.
- The new REL-036/037/038/041/042 repros may not reproduce under full validation through public registration extensions. The register then needs "does not reproduce" evidence instead of REPRODUCES, which changes ADR-REL-013's prerequisite picture.
- The assert script's parsing of result files and of the register table is itself new logic that gates evidence. A defect in it could hide unexpected passes.
- Making the QGS strict gate pass depends on how the IEG maps test projects to source units. Whether imports alone map all five Dapper units, and both Kafka units, is unknown until measured.

### 4.3 Governance Risks
- C.3 (public surface is a wire protocol): AT_RISK, in agreement with the Architect. The declared delta is "none". The single pressure point is criterion i on the internal ExpressionToSqlConverter. Any visibility or InternalsVisibleTo change is outside this spec ("Any src/ change" is out of scope) and would trigger the stop-and-ask clause, not an in-pipeline decision.
- C.1 (dependencies flow inward): exposure limited to test projects. No src/ project gains a reference, so the dependency-direction CI job is unaffected. I agree with the Architect's PASS.
- C.2 (provider concepts stay in provider projects): no abstraction package is touched. Provider and Npgsql types appear only in test projects. I agree with the Architect's PASS.
- C.4 (cross-provider parity): the parity gaps (REL-006/007/009) are recorded, not resolved, and no abstraction method is added. I agree with the Architect's PASS.
- C.5 (deprecations are pipelines): no [Obsolete] and no removals. Removing a QGS suppression is debt retirement, not a removal of a package or capability under §R.3. I agree with the Architect's PASS.
- §R.5 conformance: verification must go through the real container and Testcontainers. Mocks and direct instantiation do not count (also §F.9, no mocking DbContext). The relaxed-build-validation workaround for REL-010 may live only inside its quarantined repro and must never be used to verify composition.
- §R.2 classification at Gate 1: this spec fixes no defect, cites no REL entry as being fixed, and changes no contract. It is test, CI and docs only, and serves as a prerequisite to an ADR (ADR-REL-013). Because it changes required CI behavior, the register schema and REL statuses that feed an ADR's prerequisites, I recommend the maintainer approve Gate 1 rather than delegated approval.
- CI ruleset integrity: no existing job may be renamed or removed, the 11 required check names must keep matching, and the known-defects workflow must never be added to the ruleset.
- The QGS baseline is never hand-edited. Suppressions change only through the supported command. ctx.py is not edited, since its Gate 5 filter is already committed.
- §A (no consumer guidance): composition fixtures and controls are framework verification, not consumer examples.

## 5. Strategic Options
- Option A, the spec as a single change with conceptual phasing: safety net first, then imports and controls, then the new repros, then register and QGS. Trade-offs: one review and one audit surface, and no required job ever sees an unquarantined REL test. The cost is a large PR spanning CI, tests and docs, which makes the Gate 4 review heavy.
- Option B, split again into "quarantine plumbing" and "imports + repros + QGS" FeatureSpecs. Trade-offs: smaller reviews. However, the plumbing would land with no quarantined tests to exercise it end to end, and the assert script's register check would have no test-evidenced entries to validate. It also needs a new FeatureSpec, which the maintainer has not asked for after the recent FS-REL-01 split.
- Option C, for Dapper criterion i, cover ExpressionToSqlConverter only through the public repository and statement-builder surface. Trade-offs: no src/ change and honest coverage. The risk is that it may not be possible without asserting defective translation behavior (REL-015), in which case it triggers the stop-and-ask clause.
- Option D, for Dapper criterion i, add InternalsVisibleTo or change visibility. Rejected: it is a src/ change, out of scope, and exposes C.3.

## 6. Recommended Path
- Primary: Option A combined with Option C. Deliver the spec as one change, conceptually phased so the exclusion filters, guard and known-defects workflow exist before any quarantined test lands. Then import the repros and controls, add the ADR-REL-013 prerequisite repros, then update the register's Evidence column and statuses and retire the Kafka and Dapper QGS suppressions. Dapper coverage gaps are closed only through honest public-surface contract controls. Confirm the per-job test-count comparison before Gate 4.
- Fallback: if any Dapper source unit (most likely ExpressionToSqlConverter) has no currently-correct behavior testable honestly through the public surface, or the strict gate cannot pass after the suppressions are removed, halt implementation and escalate to the maintainer. Possible outcomes include keeping that one suppression under its 2027-02-28 deadline through a FeatureSpec amendment. No src/ visibility or InternalsVisibleTo change is ever planned inside this spec.

## Architecture

### 1. Domain Impact
- AggregateRoot<TId> / DapperEntity<TId> (src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperEntity.cs) — No change. Imported repros and new controls only consume them as test aggregates.
- DefectRegister.md (governance artifact, not domain) — The summary table gets an Evidence column (test | non-test). The status of REL-036, 037, 038, 041 and 042 changes to REPRODUCES (EXECUTED) or "does not reproduce". No domain type changes.
- Public surface delta: CONFIRMED "none". Spec text and repo state agree. There are no src/ edits, no PublicAPI.*.txt edits, and no InternalsVisibleTo additions are needed for any listed import. One AT_RISK pressure point, under §3: AC (i) could push work toward src/ for ExpressionToSqlConverter, which is `internal static`. If that happens, the delta stops being "none" and the spec's out_of_scope ("Any src/ change") is breached.

### 2. Layer Boundaries
- Layers touched: none of Domain, Specifications, Persistence.Abstractions, Application or Infrastructure (src/ is out of scope). The change touches only the test tier (tests/*), CI (.github/workflows, .github/scripts), QGS config (.qgs/suppressions.json via `qgs suppress remove`) and docs (docs/Refactors/Reliability/DefectRegister.md, ResidualRisks.md).
- Direction of flow: Test projects reference src/ projects one way (tests -> Infrastructure providers -> ... -> Domain). No src project gains a reference, so the ci.yml `dependency-direction` grep is unaffected. New test projects must not reference other test projects (tests/CLAUDE.md K.7). The Npgsql split keeps the Dapper repros on Npgsql 9.0.0, the version src pins in the Dapper csproj, line 46. Npgsql.EntityFrameworkCore.PostgreSQL 10.0.0 is not referenced anywhere in src/, so it enters only at test-project level (Conformance.Eda.Tests). There it cannot leak into any src assembly.

### 3. Leakage Risks
- Harness workarounds (closed-generic registrations for REL-001, ValidateOnBuild=false for REL-010, a harness IEventContextAccessor for REL-036, the counting in-process cache source, a recording IEventPublisher) — risk that any of them migrates into src/ or into shared non-quarantined test infrastructure. AC a2 confines them to quarantined tests and Controls and registers them in ResidualRisks.md.
- ExpressionToSqlConverter is `internal static` (src/Dsr.Architecture.Infrastructure.Persistence.Dapper/Specifications/ExpressionToSqlConverter.cs:9), and the Dapper csproj has no InternalsVisibleTo. Testing it directly for the QGS NO_TEST_PROJECT mapping in AC (i) would need a src/ change: an InternalsVisibleTo entry, or a change in visibility. A visibility change is a public surface change (C.3). Coverage must come through the public surface: the repository, `public class SqlStatementBuilder` and `ISqlStatementBuilder`. Otherwise AC (i)'s stop-and-ask clause applies. The other four files (DapperEntity, DapperErrorTranslator, SqlStatementBuilder, TableNameResolver) are public.
- Npgsql 9 vs 10 resolution conflict — if Persistence.Conformance.Tests transitively picked up Npgsql.EntityFrameworkCore.PostgreSQL 10.0.0, the Dapper repros would run on Npgsql 10 rather than the shipped 9.0.0 pin. They would then test a configuration no consumer gets. constraints.npgsql already handles this by placing the EF-PostgreSQL repros in Conformance.Eda.Tests.
- Provider types in abstraction packages: None. No abstraction package is edited.

### 4. Cardinal Rule Review
- C.1: PASS — no src/ ProjectReference changes; only test projects add references, and those point inward at src.
- C.2: PASS — no abstraction package is modified; EF/Mongo/Dapper/Redis/Npgsql types appear only in test projects.
- C.3: AT_RISK — the declared delta "none" holds for the spec as written, but AC (i) on the internal ExpressionToSqlConverter is the one path that could pull in a src/ visibility or InternalsVisibleTo change.
- C.4: PASS — no abstraction method is added. Repros are spread across EF, Mongo and Dapper, and parity gaps are only recorded (REL-006/007/009), not resolved. The contract suites are deferred to FS-REL-01b.
- C.5: PASS — no [Obsolete] and no removals; the QGS suppressions are removed through `qgs suppress remove`, not by deprecating API.

### 5. Known-Debt Interaction
- Y — "Dapper provider at alpha quality (parity gap)": the Dapper repros (REL-006/007/008/009/012-016) and the NO_TEST_PROJECT removal for Dapper exercise this debt and record it, without extending it. "MongoDB `SaveChangesAsync` semantic mismatch (pending major bump)": the REL-017 repro (Mongo_SaveChangesAsync_InTransaction_Commits) is quarantined and does not change it. "Verified reliability defects: `docs/Refactors/Reliability/DefectRegister.md`": the register's schema (Evidence column) and the REL-036/037/038/041/042 statuses change. "Mandatory `AggregateRoot<TId>` inheritance (adoption blocker)": test aggregates inherit it as required, with no change. "Domain.Specifications -> EF Core", "Utilities -> MongoDB.Bson", "Three coexisting analytics APIs", "IReadRepository at 8 methods", "No centralized package versioning": not touched. The Npgsql 9/10 split is a symptom of the missing Directory.Packages.props, handled at test level only.
