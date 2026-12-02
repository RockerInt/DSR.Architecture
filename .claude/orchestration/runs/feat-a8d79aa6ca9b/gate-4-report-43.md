Gate 4 re-audit verdict: APPROVE. The one Required Action from my first audit is DONE and nothing new blocks.

I re-checked it against the working tree of `test/fs-rel-01c-quarantine-review` versus main 352cda4, using Micro Plan v4 (with v3's rows carried as applied) and Macro Plan v1. I did not read anything under `.claude/orchestration/`.

**Previous Required Action: DONE.**
- `CoreCustomer`, `CoreOrder`, `RecordedRequest`, `StubHttpMessageHandler` and `WidgetDto` are now `internal`.
- `ConsoleCaptureCollection` stays `public`, and its summary now says xUnit requires collection definitions to be public (xUnit1027).
- Your reported results cover the re-check I asked for: both builds 0 errors, Core required suite 6 tests.

**What changed since the first audit, and my findings:**
- **FF-T01 fitness function:** it now exempts a public type only when the line directly above it starts with `[CollectionDefinition`. That is as narrow as the existing `IAsyncLifetime` exemption, it is required by xUnit, and it hides no existing violation. It is not a weakening. FitnessFunction is 32/32.
- **FF-T07 halt (four `using static` lines):** fixed by qualifying the calls as `ApplicationPipelineHarness.X(...)` in four files. No `using static` remains in the three conformance projects. I compared the edited files with my first read: assertions, `[observed]` output and traits are unchanged. FF-T07 itself was left untouched, as the maintainer chose, with the false positive recorded as TESTING-GOVERNANCE-004.
- **My first-audit advisories** are now written into the fixing work's criteria, which closes them for this run:
  - REL-067: the WP-18 row and the register entry.
  - REL-072: ADR-REL-015, FS-DR-05 acceptance in `08-Roadmap.md`, and the register entry.
  - Npgsql 9 vs 10: FS-DR-04 acceptance.
  - REL-071 (verify the fix on SQL Server too): ADR-REL-018 and the register entry.
  - The duplicate `IDomainEventDispatcher`: the REL-066 entry and ADR-REL-014. FS-DR-05 already plans removing `Domain.Events.IDomainEventDispatcher`.
  - The ADRs stay Proposed, so §R.2 is not engaged.
- **Files touched outside Micro Plan v4's rows:** the four docs files edited since my first audit (`ADR-REL-015`, `ADR-REL-018`, `WorkPackages.md`, `08-Roadmap.md`). The remaining earlier changes are covered by v2's rows. All four are docs only, maintainer-requested in writing (as relayed), and do not affect any gate. I verified their content, not the authorization. They should be listed as out of plan in the PR description, alongside TESTING-CI-004.

## Skill Decisions
| skill_name | decision | rule_cited |
|------------|----------|------------|
| abstraction-designer | APPROVE | Not activated: no new abstraction in `src/`. |
| abstraction-leakage-detector | APPROVE | §C.2: no abstraction package changed. Core tests use no transitive provider types (known debt, not extended). |
| agent-experience-designer | APPROVE | Not activated: no new public API. |
| api-currency-verifier | APPROVE | Test code uses current APIs. FluentAssertions 8.5.0 in Core; Analyzers.Tests keeps its 6.12.0 pin and the 6.x API (K.2.7). |
| api-design-standards | APPROVE | Not activated: public_surface_delta none. |
| breaking-change-pipeline | APPROVE | §C.3 / §E.1: no `src/*.cs` and no PublicAPI file changed. The `.sln` change only adds the test project (criterion f). |
| cache-correctness | APPROVE | Not activated. |
| cognitive-load-budget | APPROVE | Not activated: the new test project is not packable. |
| compiled-query-stability | APPROVE | REL-069 is observed at key level only. 8 repro cases plus a separate ProjectionMember Contract control (moved, not deleted; §5.5). |
| concurrency-safety | APPROVE | §F.2 governs framework code. `.GetAwaiter().GetResult()` in `MetadataReferenceAnalyzerRunner.cs` is test code and mirrors `AnalyzerTestHarness.cs:59`. |
| dependency-direction-enforcer | APPROVE | §C.1: every new edge is test to `src/`, and no `src/` csproj changed. Utilities resolves to the repo project (`project.assets.json`: `"type": "project"`). The Provider-to-NuGet Utilities edge already existed and was not extended. |
| event-contract-stability | APPROVE | Not activated: the REL-072 events are test-local. |
| expression-translation-safety | APPROVE | Not activated: REL-065 is observed only. |
| failure-mode-validator | APPROVE | Not activated: no new framework I/O path. |
| feature-flag-lifecycle | APPROVE | Not activated: REL-062 only asserts `Use*` flags that exist on main. |
| hot-path-optimizer | APPROVE | Not activated. |
| observability-standards | APPROVE | Not activated. |
| over-engineering-guard | APPROVE | §E.2: no new `src/` abstraction. The new test project is required by criterion f. The duplicated EDA seams are justified by K.7. |
| provider-convergence | APPROVE | §C.4: no abstraction member added. REL-071 covers Mongo and Dapper, where the defect lives. Provider code stays in provider folders. |
| query-shape-validator | APPROVE | Not activated. |
| system-simplifier | APPROVE | My first-audit proposal (merge the two `IDomainEventDispatcher` types) now points to ADR-REL-014 from the REL-066 entry, and FS-DR-05 plans the removal. No new backlog item is needed. |
| test-contract-enforcer | APPROVE | Rules 2 and 7 (§F.9): PostgreSQL 16 and Mongo replica-set Testcontainers, no `DbContext` mocking. Every touched suite has a passing Contract control. |
| testing-ai-safety | APPROVE | Not activated. |
| testing-cache | APPROVE | Not activated. |
| testing-concurrency | APPROVE | K.2.1, K.2.2, K.2.3 and K.2.6 met. The single `Task.Delay` is a bounded, cancellable poll (K.2.15). FF-T07 is at 0 violations. |
| testing-eda | APPROVE | K.2.13: repeated sends with the same key. K.2.14: deterministic failure injection. K.2.15: bounded waits. |
| testing-governance | APPROVE | Rule 4 is now met: the five types are `internal`, and the remaining `public` collection definition carries its xUnit1027 justification. The trait convention for quarantined repros is unchanged from FS-REL-01a (K.4.2, Tier 2). |
| testing-harness | APPROVE | Rule 3 is now met: the infrastructure types are `internal`, and FF-T01 is at 0 violations with a narrow `[CollectionDefinition]` exemption. Advisory, still non-blocking (K.3.1): file-level `ShapeOrder` / `ShapeCustomer` in `ShapeKeyReproTests.cs`. |
| testing-observability | APPROVE | K.3.4 is not applied, with a stated reason: repros assert only the register's Expected line (FS-REL-01a convention). Span assertions belong to each fixing spec. |
| testing-persistence | APPROVE | The K.6 conflict over Dapper on SQLite for REL-071 stays resolved under criterion d (see Conflicts). My earlier proposal (also verify the fix on SQL Server) is now in ADR-REL-018 and the register entry. |

## Conflicts
- testing-persistence (tests/CLAUDE.md K.6, Dapper row: "Testcontainers with SQL Server") vs FeatureSpec criterion d plus provider-convergence (REL-071 Dapper part on SQLite in-memory) — winner: §D priority 1, correctness of the abstraction contract, applied through §J Step 1 and §R.5 (priority order: 1).
  - The defect was observed on SQLite, which is an advertised Dapper provider and a real engine, with the FS-REL-01a `DapperSqliteTests.cs` precedent.
  - The failure (a Validation error asking for `IAnalyticsSpecification`) is raised before any SQL runs, so the dialect does not mask or produce it.
  - The fallback I proposed, verifying the fix on SQL Server Testcontainers too, is now a fixing-spec criterion (ADR-REL-018 and the REL-071 entry).
- No governance-tier REJECT exists, so nothing was overridden.

## Tier Mapping
- T0:
  - **§C.1–§C.5:** PASS. No `src/` csproj, `*.cs` or PublicAPI change.
  - **K.2.1–K.2.10:** PASS. Deterministic IDs and database names, TaskCompletionSource gating, a manual TimeProvider, FluentAssertions only, no skips, typed and guarded catch, Testcontainers, no DbContext mock.
  - **§R.5:**
    - The required Core step filters with `KnownDefect!~REL-` and calls `assert-tests-ran.sh`; the filter guard passes.
    - All 21 repros still fail, REL-069 8/8.
    - Required counts: Core 6, Persistence 151, Eda 2, Analyzers 6.
    - Required job names are unchanged.
  - **Fitness functions:** EF.Tests FitnessFunction 32/32, with FF-T01 and FF-T07 at 0 violations.
  - **IEG:** every row NONE/NONE, nothing DEGRADED.
- T1:
  - The public-infrastructure finding is resolved.
  - The FF-T01 `[CollectionDefinition]` exemption is narrow and justified (xUnit1027).
  - K.3.3: `new Client(...)` is justified in a comment.
  - The test-only Npgsql EF 10.0.0 edge was accepted as a risk in the Micro Plan; its parity concern now sits in FS-DR-04.
  - Tester deviations 1 and 2 (the Xunit global using, and TPA plus built-Application metadata references) remain accepted. Criterion g is met.
  - Out-of-plan docs (TESTING-CI-004, ADR-REL-015/018, `WorkPackages.md`, `08-Roadmap.md`) are accepted on the maintainer's written request as relayed. They must be listed in the PR description.
- T2:
  - K.3.1 placement of `ShapeOrder` / `ShapeCustomer` (non-blocking).
  - TESTING-GOVERNANCE-004 (FF-T07 `using static` pattern) and TESTING-GOVERNANCE-005 (every fitness function in a required CI job; RootCauses H4) are tracked in the backlog as proposals.

## Final Decision
APPROVE

## Required Actions
- Make the unjustified public test-infrastructure types in `tests/Dsr.Architecture.Conformance.Core.Tests` `internal` (`CoreCustomer`, `CoreOrder`, `RecordedRequest`, `StubHttpMessageHandler`, `WidgetDto`), keep `ConsoleCaptureCollection` `public` with an xUnit1027 comment, and re-run the CI-form build and the Core required filter. — status: DONE (all five `internal`, comment present, builds 0 errors, Core 6 tests, FF-T01 at 0 violations)

Files referenced:
- /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Conformance.Core.Tests/Infrastructure/CoreOrder.cs
- /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Conformance.Core.Tests/Infrastructure/StubHttpMessageHandler.cs
- /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Conformance.Core.Tests/Infrastructure/ConsoleCaptureCollection.cs
- /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Conformance.Core.Tests/Provider/ProviderClientReproTests.cs
- /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FitnessFunctions/TestingGovernancePhase4Tests.cs
- /Users/jjimenez/Code/DSR.Architecture/ARCHITECTURE_BACKLOG.md
- /Users/jjimenez/Code/DSR.Architecture/docs/Refactors/Reliability/DefectRegister.md
- /Users/jjimenez/Code/DSR.Architecture/docs/Refactors/Reliability/ADR/ADR-REL-015-publishoptions-schedule-ttl-removal.md
- /Users/jjimenez/Code/DSR.Architecture/docs/Refactors/Reliability/ADR/ADR-REL-018-analytics-typed-aggregation-parity.md
- /Users/jjimenez/Code/DSR.Architecture/docs/Refactors/Reliability/WorkPackages.md
- /Users/jjimenez/Code/DSR.Architecture/docs/Reviews/2026-12-DeepReview/08-Roadmap.md
