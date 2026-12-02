## Re-audit check of previous Required Actions

1. Method column listed `AddMultiContextUnitOfWork<TContext>`. **DONE.** In `DEPRECATIONS.md` (line 75, Symbol line 62) and `docs/Releases/2.0/RELEASE-NOTES.md` (line 38, API-delta line 23), the method now reads `AddMultiContextUnitOfWork`. This matches the non-generic source signature at `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/DependencyInjection.cs:316`.
2. Document the REL-010 precondition narrowing. **DONE.**
   - **Release notes:** the §Notes bullet "`AddValidationMode` requires `PersistenceFeatureFlags` as an instance (REL-010)" includes a before/after snippet and does not quote the exception message, as the maintainer asked.
   - **Snippet APIs:** the snippet uses `AddCompiledQueriesPersistence()` (its `IConfiguration?` parameter is optional) and `AddValidationMode<TContext>()`. Both match the source signatures.
   - **Defect register:** the REL-010 text in `docs/Refactors/Reliability/DefectRegister.md` is the maintainer's wording. The "(...)" is filled with the verification fact that the method did not exist in EF 1.0.5 (checked against nuget.org on 2026-12-01).

## Verification of this re-dispatch

- **Scope:** I compared `stage3-02a.diff` with `stage4-02a.diff` and with a fresh `git diff HEAD`, and the stage-4 diff matches the working tree. Only 4 docs files differ: ARCHITECTURE_BACKLOG.md, DEPRECATIONS.md, DefectRegister.md and RELEASE-NOTES.md. Nothing changed under `src/` or `tests/` since the previous audit, so the earlier skill evaluations of code and tests still stand.
- **Obsolete messages:** no `[Obsolete]` message text changed. The 5 `*Migration` constants in the EF `DependencyInjection.cs` are untouched, and the DEPRECATIONS and release-notes tables still match them word for word. The orchestrator also reports `ObsoleteMessageReleaseNotesTests` passing 5/5.
- **Maintainer decisions:**
  - The `AddValidationMode` exception message is kept, with no src change.
  - The release notes say a missing `AddCompiledQueriesPersistence()` fails at resolution time, not at `ValidateOnBuild` (factory registration, REL-041).
  - FS-REL-02a-EF-PROBE is in the backlog as Medium and must land before 2.0. Part (a) is the per-repository probe plus tightening the test to build time. Part (b) is the exact new message plus 3 tests. It is also listed under release-notes "Known issues (§R.7)".
  - TESTING-OBSOLETE-001 and TESTING-TRAITS-001 are recorded as Low.
- **Micro Plan:** all 44 touched files appear in MicroPlan v3 `## Files`, including the 4 re-dispatched docs. The docs-only change adds no public surface.
- **§R.2 third condition** (behavior changes only from wrong to correct): met for REL-010. The narrowing only affects `AddValidationMode`, which was never published, so no published contract changes. It is documented as a design constraint with a tracked known gap.

## Skill Decisions
| skill_name | decision | rule_cited |
|------------|----------|------------|
| abstraction-designer | APPROVE | §E.2: builders and `RepositoryRegistration` are justified by ADR-REL-013 (Remove/Merge/Reuse evaluated in the Macro Plan) |
| abstraction-leakage-detector | APPROVE | Cardinal Rule 2: `RepositoryRegistration.cs` has no EF/Mongo/Dapper types |
| api-currency-verifier | APPROVE | No outdated APIs introduced |
| api-design-standards | PROPOSE | §F.7 satisfied. T2: append "Removed in 3.0." to the 5 EF obsolete messages (backlog TESTING-OBSOLETE-001) |
| breaking-change-pipeline | APPROVE | Cardinal Rules 3 and 5 under §R.1: accepted ADR-REL-013 plus a release-notes entry. `[Obsolete(error: true)]` has removal 3.0, a DEPRECATIONS.md entry and a phase plan. Method names now match the source (RA-1) |
| cache-correctness | APPROVE | No cache semantics changed (REL-038 partial close documented) |
| cognitive-load-budget | APPROVE | One builder entry point per provider replaces several registration methods |
| compiled-query-stability | APPROVE | Compiled-query path is not changed; `AddCompiledQueriesPersistence` stays a separate call |
| concurrency-safety | APPROVE | No sync-over-async. `BuildServiceProvider()` at registration removed (REL-010) |
| dependency-direction-enforcer | APPROVE | Cardinal Rule 1: no new inward-violating `ProjectReference` |
| event-contract-stability | APPROVE | Mongo outbox path unchanged until FS-REL-02d |
| failure-mode-validator | PROPOSE | Missing executor fails at resolution, not at build. Documented and tracked by FS-REL-02a-EF-PROBE before 2.0 |
| feature-flag-lifecycle | APPROVE | No new flags; `PersistenceFeatureFlags` precondition documented (RA-2) |
| hot-path-optimizer | APPROVE | Registration-time only; no hot-path change |
| observability-standards | APPROVE | Not affected |
| over-engineering-guard | APPROVE | New public types are justified by the ADR; one non-public owner index |
| provider-convergence | PROPOSE | Cardinal Rule 4: builders exist for EF, Mongo and Dapper in the same PR. T2: TryAdd vs AddScoped parity (Dapper first-wins `IUnitOfWork` forward) |
| query-shape-validator | APPROVE | No query shapes changed |
| system-simplifier | APPROVE | Net reduction of coexisting registration APIs (§R.3: the methods are obsoleted, not removed) |
| test-contract-enforcer | APPROVE | §R.5: repro tests are failing-first, KnownDefect traits removed on fixes, Testcontainers and the real DI container used. T2: Category traits (backlog TESTING-TRAITS-001) |

## Conflicts
- **api-design-standards (PROPOSE "Removed in 3.0." in messages) vs breaking-change-pipeline (APPROVE).** Winner: Cardinal Rule 5 with §R.1. The removal version is recorded in DEPRECATIONS.md and the release notes, which satisfies the pipeline. Priority order 2 (compatibility) is satisfied; order 5 (AI usability) is deferred to the Low backlog item.
- **failure-mode-validator (PROPOSE build-time detection) vs breaking-change-pipeline / test-contract-enforcer (APPROVE).** Winner: §R.2 with the maintainer's written decision. Behavior only changes from wrong to correct: before, the container could not be built; now the failure occurs at resolution time. Priority order 1 (correctness) is not violated, and the remaining gap is tracked as a pre-2.0 Medium item (FS-REL-02a-EF-PROBE) under §R.7 Known issues.

## Tier Mapping
- T0: [] (no Cardinal Rule violations: dependency direction, leakage, wire protocol under §R.1, parity and the deprecation pipeline all pass)
- T1: [Public API surface growth: `EfPersistenceBuilder<TContext>`, `MongoPersistenceBuilder`, `DapperPersistenceBuilder`, `MongoRepository`, `RepositoryRegistration<TId,TAggregate>`. Justified by accepted ADR-REL-013, with the trade-off analysis in Macro Plan v2. The ADR escalated Gate 1 to the maintainer, who approved it]
- T2:
  - "Removed in 3.0." in the obsolete messages (backlog Low)
  - Category traits on the new composition test classes (backlog Low)
  - TryAdd vs AddScoped parity across providers (Dapper first-wins `IUnitOfWork` forward); not yet in the backlog
  - Tighten the EF missing-executor test to build time (covered by FS-REL-02a-EF-PROBE (a))
  - Optional: restore CRLF line endings in `src/Dsr.Architecture.Persistence.Abstractions/Dsr.Architecture.Persistence.Abstractions.csproj` to shrink the diff

## Final Decision
APPROVE

## Required Actions
- Correct the `AddMultiContextUnitOfWork` method name (non-generic) in DEPRECATIONS.md and RELEASE-NOTES.md — status: DONE
- Document the REL-010 precondition (`PersistenceFeatureFlags` must be registered as an instance before `AddValidationMode`) in DefectRegister.md and the release notes — status: DONE
- None open.

Non-blocking T2 proposals for the maintainer:
- **TryAdd/AddScoped parity:** add a backlog item for this (Dapper first-wins `IUnitOfWork` forward); it is the only previous T2 not yet recorded.
- **Optional CRLF restore:** restore CRLF line endings in the Abstractions csproj.
