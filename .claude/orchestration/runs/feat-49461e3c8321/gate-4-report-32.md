## Re-audit check of previous Required Actions

My previous report (audit02a-r2) had no open Required Actions. Both of its items were already DONE and are still DONE:
- The `AddMultiContextUnitOfWork` name in DEPRECATIONS.md and RELEASE-NOTES.md — status: DONE.
- The REL-010 precondition documentation — status: DONE.

## Verification of this re-dispatch (deviation authorized by the maintainer)

**The change is test-only and additive.**
- `git diff HEAD` (excluding `.claude/`) matches `stage4b-02a.diff` exactly.
- Comparing `stage4-02a.diff` (the diff I approved) with `stage4b-02a.diff` shows one changed hunk, in `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/DapperPersistenceCompositionTests.cs`. It adds `using Microsoft.Data.SqlClient;`, 4 private helpers and 3 `[Fact]` tests.
- Nothing changed under `src/`.
- No existing line or assertion was modified or removed.
- No `KnownDefect` trait, skip or quarantine was added.
- The file was already in MicroPlan v3 `## Files`, so no unplanned file was touched.

**The tests meet the maintainer's spec.**
- **Type assertion:** `Dapper_UnitOfWork_ResolvesAsTransactionalDapperUnitOfWork` resolves `IUnitOfWork<HarnessSqlServerDapperContext>` from the strict container and asserts it is assignable to `ITransactionalDapperUnitOfWork`. This is true in the source: `UnitOfWork<TContext>` implements that interface.
- **Commit case:** `..._ShouldPersistRow_WhenOperationCompletes` inserts inside `ExecuteInTransactionAsync` on the context connection using `uow.CurrentTransaction`. It asserts the transaction is non-null inside and null afterwards (`DapperDbContext.Commit` clears it), then counts rows from a separate `SqlConnection` and expects 1.
- **Rollback case:** `..._ShouldRollBackAndRethrow_WhenOperationThrows` asserts the same `InvalidOperationException` ("forced rollback") propagates, the transaction is cleared, and the separate connection sees 0 rows. The lambda throws synchronously, and `UnitOfWork.ExecuteInTransactionAsync` catches that inside its `try`, rolls back and rethrows.
- **No repository write methods:** neither test uses them, so REL-012/013/014 are not involved.

**The tests follow tests/CLAUDE.md, §R.5 and the testing-* skills.**
- **Real infrastructure:** composition goes through the real MS.DI container (`BuildStrictProvider` = `AddDapperPersistence(...).AddRepository<Guid, Order>()` plus `CompositionAssertions.Strict`, i.e. ValidateOnBuild and ValidateScopes) against the SQL Server Testcontainer (`SqlServerFixture`). There are no mocks and no direct instantiation.
- **Public entry points only:** framework services are registered only through `AddDapperPersistence`, with no hand-written `AddScoped`/`AddSingleton` of framework types. This meets the FeatureSpec registration rule.
- **Isolation and unique data:** each test creates its own table, `dbo.uow_tx_{Guid:N}`, with DDL on a separate connection.
- **Cleanup:** `DROP TABLE IF EXISTS` runs in `finally`.
- **No timing dependence:** there are no delays or polling, and the assertions are deterministic.
- **No forbidden patterns:** no `.Result`, `.Wait()` or `Task.Run` (§F.2). The interpolated SQL uses only GUID-generated identifiers.

**§R.2 third condition:** no behavior change, since the change is tests only.

**QGS regression:** the tests reference `ITransactionalDapperUnitOfWork` directly and exercise its implementation, which should restore its test path. Whether its IEG tier is actually restored is for Gate 5 to confirm.

## Skill Decisions
| skill_name | decision | rule_cited |
|------------|----------|------------|
| abstraction-designer | APPROVE | §E.2: no new abstractions in the delta; earlier evaluation stands (ADR-REL-013) |
| abstraction-leakage-detector | APPROVE | Cardinal Rule 2: no src change; the `SqlClient` use is in the test project only |
| api-currency-verifier | APPROVE | No outdated APIs introduced |
| api-design-standards | PROPOSE | §F.7 satisfied. T2 carried over: "Removed in 3.0." in the EF obsolete messages (TESTING-OBSOLETE-001) |
| breaking-change-pipeline | APPROVE | Cardinal Rules 3 and 5 under §R.1: the delta changes no surface; earlier evaluation stands |
| cache-correctness | APPROVE | Not affected |
| cognitive-load-budget | APPROVE | Not affected |
| compiled-query-stability | APPROVE | Not affected |
| concurrency-safety | APPROVE | §F.2: no sync-over-async in the new tests. The sync `Connection.Execute` inside the operation lambda is a blocking call, not sync-over-async (T2) |
| dependency-direction-enforcer | APPROVE | Cardinal Rule 1: no `ProjectReference` change |
| event-contract-stability | APPROVE | Not affected |
| failure-mode-validator | PROPOSE | The rollback-and-rethrow failure path is now covered. Carried over: FS-REL-02a-EF-PROBE (build-time missing-executor detection) is to land before 2.0 |
| feature-flag-lifecycle | APPROVE | No flags |
| hot-path-optimizer | APPROVE | Not affected |
| observability-standards | APPROVE | Not affected |
| over-engineering-guard | APPROVE | 4 small private helpers, used by the new tests only |
| provider-convergence | PROPOSE | Cardinal Rule 4 unaffected. T2 carried over: TryAdd vs AddScoped parity (Dapper first-wins `IUnitOfWork` forward) |
| query-shape-validator | APPROVE | Not affected |
| system-simplifier | APPROVE | Not affected |
| test-contract-enforcer | APPROVE | §R.5: real MS.DI container, Testcontainers and public entry points only, with no weakened assertions, skips or quarantine. K.3 isolation, unique data and cleanup are met. T2 carried over: Category traits (TESTING-TRAITS-001) |

## Conflicts
- None new.
- Carried over from audit02a-r2, still resolved the same way:
  - api-design-standards vs breaking-change-pipeline. Winner: Cardinal Rule 5 with §R.1 (priority order: 2).
  - failure-mode-validator vs breaking-change-pipeline / test-contract-enforcer. Winner: §R.2 plus the maintainer's written decision, tracked as FS-REL-02a-EF-PROBE (priority order: 1, not violated).

## Tier Mapping
- T0: []
- T1: [Public API surface growth (`EfPersistenceBuilder<TContext>`, `MongoPersistenceBuilder`, `DapperPersistenceBuilder`, `MongoRepository`, `RepositoryRegistration<TId,TAggregate>`). Unchanged by this delta and justified by accepted ADR-REL-013, which the maintainer approved at Gate 1]
- T2:
  - (new) The transactional tests create their tables in `master`, because `ServerConnectionString` points at master. This is isolated by GUID table names and dropped in `finally`, but a per-test database via `SqlServerFixture.NewDatabase()` would give stronger isolation.
  - (new) Prefer `ExecuteAsync` over the sync `Connection.Execute` inside the async operation lambda.
  - (carried over) "Removed in 3.0." in the obsolete messages (TESTING-OBSOLETE-001).
  - (carried over) Category traits on the composition test classes (TESTING-TRAITS-001).
  - (carried over) TryAdd vs AddScoped parity across providers; not yet in the backlog.
  - (carried over) Tighten the EF missing-executor test to build time (FS-REL-02a-EF-PROBE (a)).
  - (carried over) Optional CRLF restore in `src/Dsr.Architecture.Persistence.Abstractions/Dsr.Architecture.Persistence.Abstractions.csproj`.

## Final Decision
APPROVE

## Required Actions
None. Both earlier items remain DONE (`AddMultiContextUnitOfWork` naming; REL-010 precondition documentation).
