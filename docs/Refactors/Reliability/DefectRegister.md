# Defect Register: Reliability Recovery

Commit for every entry: `267a56b`. Harness root: `../dsr-reliability-harness/` (abbreviated `H/`; local git repository, no remote; snapshot commits `b7cd399` (2026-11-30, `Harness.PublishedMongo`) and `82ba444` (2026-11-30, `Harness.PublishedApplication`)).

**Status:**
- **REPRODUCES**: an executed repro fails on the current commit.
- **FIXED**: a seed finding that no longer reproduces.
- **CANNOT RUN**: with a reason.
- **STATIC**: code reading only, no executed repro yet. Re-verify in the owning WP or downgrade.

**Severity:**
- **CRITICAL**: data loss or corruption, a cross-identity data leak, silently wrong results, success reported
  without persistence or failure after persistence, or an advertised capability that cannot work through its
  documented composition.
- **HIGH**: wrong classification or outcome, unbounded or unobservable failure, or a significant availability loss.
- **MEDIUM**: parity gap, limited capability, or degraded diagnosability on a primary path.
- **LOW**: hygiene or diagnosability.

**Evidence** (summary column):
- **test**: at least one test in the repo carries the entry's `KnownDefect` trait. The entry links its test paths.
- **non-test**: no such test exists. The entry gives a one-line justification. `assert-known-defects.sh` requires a quarantined result for every
  `REPRODUCES` row with Evidence=test.

**Published impact** (does the defect exist in the latest nuget.org version of the package?):
- **YES / NO / UNKNOWN**.
- "NO (unpublished)" means the package was never published.

**Cross-check rule (Phase A protocol §2.3).** Every CRITICAL entry marked REPRODUCES has two independent lines of
evidence: a static investigation (subagent, file:line) and an execution run by the main thread against real
infrastructure. Entries resting on one line only are marked STATIC.

**§R.5 quarantine.** Every repro carries `[Trait("KnownDefect","REL-NNN")]`. Controls that pass carry
`[Trait("Control", …)]` instead. Controls and non-reproducing cases that run in the required jobs carry `Category=Contract`
(for example the Dapper `*_Contract` siblings of REL-008 and REL-015, and the per-project health controls); `known-defects.yml`
requires every `Category=Contract` test listed by `--list-tests` to pass, otherwise "quarantined failures are not evidence".

## Summary

| ID | Component | Severity | Status | Evidence | Published impact |
|---|---|---|---|---|---|
| REL-001 | Composition: open-generic arity (EF/Mongo/Dapper) | CRITICAL | PARTIAL: FIXED for the EF/Mongo/Dapper builders (FS-REL-02a-PERSISTENCE, PR #35 (abde87c)); still REPRODUCES on `AddMongoPersistenceWithOutbox` until FS-REL-02d | test | YES (EF 1.0.5 EXECUTED); Mongo 1.0.7 NO (EXECUTED 2026-11-30: API absent, see entry); Dapper NO (unpublished) |
| REL-002 | EF default read path: sync query, result discarded, failure | CRITICAL | REPRODUCES | test | YES (EF 1.0.5: failure with 0 errors) |
| REL-003 | EF non-string literals fail at any complexity | CRITICAL | REPRODUCES | test | YES (masked: 1.0.5 fails every spec) |
| REL-004 | Captured variables (EF value baking; Dapper closures) | HIGH | REPRODUCES (Dapper) / CANNOT RUN (EF) | test | EF UNKNOWN; Dapper NO (unpublished) |
| REL-005 | EF compiled-query/plan key collisions | HIGH | STATIC | non-test | UNKNOWN |
| REL-006 | EF vs Dapper vs Mongo semantic divergence (ordering, RemoveAsync(spec)) | HIGH | REPRODUCES | test | EF UNKNOWN; Dapper NO |
| REL-007 | Null criteria → unrestricted delete (Dapper, Mongo) | CRITICAL | REPRODUCES | test | Dapper NO (unpublished); Mongo 1.0.7 NO (EXECUTED 2026-11-30, see entry) |
| REL-008 | Unique violation on PostgreSQL → unknown/Critical (EF, Dapper) | HIGH | REPRODUCES | test | EF UNKNOWN; Dapper NO |
| REL-009 | Connection failures never transient (EF, Dapper; SQL Server, PostgreSQL) | HIGH | REPRODUCES | test | EF UNKNOWN; Dapper NO |
| REL-010 | `AddCompiledQueriesPersistence` fails ValidateOnBuild | HIGH | FIXED (FS-REL-02a-PERSISTENCE, PR #35 (abde87c)) | test | UNKNOWN |
| REL-011 | EF canary projected list returns ≤ 1 element | MEDIUM | STATIC (CANNOT RUN, masked by REL-002) | test | UNKNOWN |
| REL-012 | Dapper `AddAsync` persists then returns failure | CRITICAL | REPRODUCES | test | NO (unpublished) |
| REL-013 | Dapper discards client-assigned ids; identity read-back broken | HIGH | REPRODUCES | test | NO |
| REL-014 | Dapper `UpdateAsync` never succeeds | CRITICAL | REPRODUCES | test | NO |
| REL-015 | Dapper criteria translation (`!x.Flag`, bare bool, `!= null`) | CRITICAL | REPRODUCES | test | NO |
| REL-016 | Dapper `CountAsync` rejects ordinary specs | MEDIUM | REPRODUCES | test | NO |
| REL-017 | Mongo `SaveChangesAsync` does not commit (UNIFICATION-001) | CRITICAL | REPRODUCES | test | UNKNOWN |
| REL-018 | Mongo supports only ObjectId keys; exception escapes the repository | HIGH | REPRODUCES | test | UNKNOWN |
| REL-019 | Cache key ignores criteria values: cross-query data leak | CRITICAL | REPRODUCES | test | NO (unpublished) |
| REL-020 | Cached Count/Any/Scalar answered without a source | CRITICAL | REPRODUCES | test | NO |
| REL-021 | No miss coalescing (stampede) | MEDIUM | REPRODUCES | test | NO |
| REL-022 | AggregateRoot not cacheable; shared breaker disables all caching | CRITICAL | REPRODUCES | test | NO |
| REL-023 | Redis down: fail-closed, no source fallback, slow recovery | HIGH | REPRODUCES | test | NO |
| REL-024 | Pattern invalidation does not cross instances; version divergence | HIGH | REPRODUCES | test | NO |
| REL-025 | Kafka: every framework message kills the consume loop silently | CRITICAL | REPRODUCES | test | NO (unpublished) |
| REL-026 | Kafka: keyless messages pinned to one partition | MEDIUM | REPRODUCES | test | NO |
| REL-027 | EF Outbox: concurrent dispatchers double-publish (PostgreSQL) | HIGH | REPRODUCES (PG); SQL Server not reproduced under the tested load, not asserted (no test) | test | NO (unpublished) |
| REL-028 | Outbox dead-letters after ~8 s of broker outage | HIGH | REPRODUCES | test | NO |
| REL-029 | Inbox records "processed" before the handler succeeds | CRITICAL | REPRODUCES | test | NO |
| REL-030 | InMemory transport drops Retry/DeadLetter dispositions | MEDIUM | REPRODUCES | test | NO |
| REL-031 | NATS host cannot start (unresolvable `ConsumerDelegate`) | CRITICAL | REPRODUCES | test | NO (unpublished) |
| REL-032 | Kafka: offset advances past a failed message when the DLQ is unreachable | HIGH | CANNOT RUN (masked by REL-025); STATIC | non-test | NO |
| REL-033 | Kafka: unbounded Retry/Seek; pre-disposition failures skip messages | HIGH | STATIC | non-test | NO |
| REL-034 | NATS/Kafka hosted loops: unobserved tasks, null loggers, no health signal | HIGH | STATIC | non-test | NO |
| REL-035 | OutboxDispatcher: swallow-and-loop, discarded mark outcomes, poisoned rows re-leased forever | MEDIUM | STATIC | non-test | NO |
| REL-036 | EDA composition traps (`IEventContextAccessor` missing, outbox order, opaque Kafka validation, bus name) | MEDIUM | REPRODUCES (EXECUTED) | test | NO |
| REL-037 | Application pipeline unresolvable through framework registrations | HIGH | REPRODUCES (EXECUTED, registration-level; evidence now through the 02a builders, still failing: no builder forwards `ITransactionalUnitOfWork`) | test | UNKNOWN (Application 1.0.5 EXECUTED 2026-11-30: different contract, `TransactionBehavior` runs and commits with a consumer `IUnitOfWork`; whether a published provider registers it was not checked; see entry) |
| REL-038 | `AddCachedReadRepository` incompatible with provider registrations | HIGH | REPRODUCES over `AddMongoPersistenceWithOutbox` (quarantined) until FS-REL-02d; no longer reproduces over the 02a builders (partial close, not FIXED) | test | NO |
| REL-039 | Cache decorator caches inner failures as successes | HIGH | STATIC | non-test | NO |
| REL-040 | Synchronous I/O in async paths (Dapper, EF analytics, validation) | MEDIUM | STATIC (EF read: see REL-002, EXECUTED) | non-test | UNKNOWN |
| REL-041 | EF `IDbContextAccessor` never registered; ambiguous repository ctors | HIGH | FIXED (FS-REL-02a-PERSISTENCE, PR #35 (abde87c)): registration parts fixed, constructor part FIXED by construction; the atomicity claim moves to ADR-REL-007 | test | UNKNOWN |
| REL-042 | Mongo outbox composition: captive `IndexInitializer`, missing `IOutboxMessageHandler`, silent index failure | HIGH | REPRODUCES (EXECUTED, registration-level; container level masked by REL-001) | test | UNKNOWN |
| REL-043 | Packaging: same-version/different-content packages; Domain 1.0.6 binary break | HIGH | REPRODUCES | non-test | YES |
| REL-044 | Caching provider options ignored (Memory/MultiLayer always Redis; L1 unwired) | HIGH | STATIC | non-test | NO |
| REL-045 | EF circuit breaker inert on default path; provider resilience divergence (UNIFICATION-002) | MEDIUM | STATIC | non-test | UNKNOWN |
| REL-046 | `default(Outcome<T>)` is a failure with `Errors == null` | HIGH | REPRODUCES (via REL-022/023) | non-test | NO (Result unpublished) |
| REL-047 | Utilities `ConectAsync(…, HttpClient client, …)` writes per-call headers into the caller's shared client (header leakage, security) | HIGH | STATIC | non-test | LIKELY YES (Utilities 1.0.5, metadata only) |
| REL-048 | Utilities `ConectAsync(…, baseAddress, …)` creates and disposes an `HttpClient` per call | MEDIUM | STATIC | non-test | LIKELY YES (Utilities 1.0.5, metadata only) |
| REL-049 | Exceptions written to `Console` (TryCatch) or swallowed via `Debug.WriteLine` (Utilities `CloneParseId`) | MEDIUM | STATIC | non-test | TryCatch 1.0.0 LIKELY YES; Utilities UNKNOWN |
| REL-050 | EF grouped analytics picks the `Enumerable` Sum/Average/Max/Min overload by parameter count | HIGH | STATIC (+ EXECUTED reflection check, outside the harness) | non-test | UNKNOWN (EF 1.0.5 has a different implementation) |
| REL-051 | EDA composition: `InboxIdempotencyMiddleware` requires `IInboxStore` even with `UseInboxIdempotency=false` | HIGH | REPRODUCES (EXECUTED) | test | NO (unpublished) |
| REL-052 | `AddValidationMode` with the flag on cannot compose with `AddDbContext`-based registration (scoped options vs singleton factory); pre-existing in 1.0.5 | HIGH | FIXED by construction in `AddEfPersistence` (FS-REL-02a-PERSISTENCE, PR #35 (abde87c)) | test | LIKELY YES (EF 1.0.5, not executed against the package; that registration path is now obsolete-as-error) |

Totals: 52 defects (REL-001 to REL-052) plus one FIXED seed (REL-F01). REL-047 … REL-050 were added after Phase A from the
open external PRs #1, #3 and #4 (findings not yet on `main`; see their entries). REL-051 was found in FS-REL-01a-QUARANTINE (Stage 3, 2026-11-30). REL-052 was found in FS-REL-02a-PERSISTENCE (Stage 3 step 3, EXECUTED 2026-12-01).

- By severity: 14 CRITICAL, 27 HIGH, 11 MEDIUM, 0 LOW.
- REPRODUCES (fully or partly): 35 (37 before FS-REL-02a-PERSISTENCE: REL-010 and REL-041 are now FIXED; REL-001 and REL-038 are partial closes and still count, on the Mongo outbox path).
- FIXED: 3 (REL-010, REL-041, REL-052), plus the seed REL-F01.
- STATIC only: 13 (REL-050 also has an executed reflection check, not a harness repro). REL-041 and REL-042 also have STATIC parts, counted under REPRODUCES.
- CANNOT RUN: 1 (REL-032).
- By evidence: 37 test (36 before REL-052; REL-010, REL-041 and REL-052 now have required, non-quarantined tests), 15 non-test.

Final consolidated harness run, `../dsr-reliability-harness/results/final/*.trx` (EXECUTED):

| Project | Tests | Failed | Passed |
|---|---|---|---|
| Harness.Persistence | 81 | 64 | 17 |
| Harness.Caching | 6 | 6 | 0 |
| Harness.Eda | 11 | 10 | 1 |
| Harness.Published | 2 | 2 | 0 |
| Total | 100 | 82 | 18 |

The 18 passing tests are controls and per-dialect cases where the defect does not occur. Examples: SQL Server unique
violation, Mongo criteria, the SQL Server outbox.

Seed findings verified FIXED (EXECUTED):

- **REL-F01, the EF.Tests compile failure (`Ignore<DomainError>`)**: EF.Tests builds and 108 tests pass. Fixed by the PR #5 follow-up.
- The 3 failing fitness functions now pass (32/32), by fixes plus the FS-ARCH-C dated exceptions.
- The NATS test project compiles (395 pass). FS-NATS-CLOSE (PR #6). This does not cover provider startup: see REL-031.

---

## Entries

### REL-001: Provider registration extensions build an invalid container
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/CompositionReproTests.cs`
- **Component:** Persistence.EntityFramework, Persistence.Mongo, Persistence.Dapper (composition)
- **Severity:** CRITICAL. **Status:** PARTIAL (maintainer-accepted split, FS-REL-02a-PERSISTENCE, PR #35 (abde87c)). FIXED for the EF, Mongo and Dapper builders. Still REPRODUCES on the `AddMongoPersistenceWithOutbox` path until FS-REL-02d; not fully FIXED.
- **FS-REL-02a-PERSISTENCE (FS-REL-02a-PERSISTENCE, PR #35 (abde87c)):**
  - `AddEfPersistence<TContext>`, `AddMongoPersistence<TContext>` and `AddDapperPersistence<TContext>` register closed scoped descriptors per aggregate (`RepositoryRegistration<TId,TAggregate>`). Composition tests build the real container (ValidateOnBuild + ValidateScopes) and start/stop a real host.
  - The EF 1.0.5 registration methods are `[Obsolete(error: true)]` (see `DEPRECATIONS.md`); the never-published Mongo/Dapper methods are removed; `AddUnifiedMongoPersistence` is internalized (its body is the outbox path's).
  - Remaining repro (quarantined, `KnownDefect=REL-001`): `Mongo_AddMongoPersistenceWithOutbox_BuildsAndResolvesRepository` in `CompositionReproTests.cs` (same internal body as the old `AddUnifiedMongoPersistence`). FS-REL-02d removes `AddMongoPersistenceWithOutbox` and its trait.
  - Old to new test mapping (the deleted repros relied on the known-defects REL-001 TRX on `main` at `daeea2c` as failing-first evidence):
    - `EF_AddUnifiedPersistence_*`, `EF_AddReadOnlyPersistence_*` (deleted) -> `EfPersistenceCompositionTests.cs` (unified/read/write modes, plus the REL-010 combination tests)
    - `Dapper_AddUnifiedDapperPersistence_*` (deleted) -> `DapperPersistenceCompositionTests.cs`
    - `Mongo_AddUnifiedMongoPersistence_*` (re-pointed, renamed) -> `Mongo_AddMongoPersistenceWithOutbox_BuildsAndResolvesRepository` (quarantined); the builder path is covered by `MongoPersistenceCompositionTests.cs`
- **Code (1.0.5 and `daeea2c`, before the fix):**
  - EF: `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/DependencyInjection.cs:176,198,220,254-256`
  - Mongo: `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/DependencyInjection.cs:57-58,93,127`
  - Dapper: `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DependencyInjection.cs:43-45,73,99`
- **Repro:** `H/Harness.Persistence/Composition/CompositionReproTests.cs` (`EF_AddUnifiedPersistence_*`, `EF_AddReadOnlyPersistence_*`,
  `Dapper_AddUnifiedDapperPersistence_*`, `Mongo_AddUnifiedMongoPersistence_*`, each with `strict: true/false`).
  Published: `H/Harness.Published/PublishedEfTests.cs::Published_EF_AddUnifiedPersistence_Builds`.
  Published Mongo 1.0.7 (EXECUTED 2026-11-30, `H/Harness.PublishedMongo/PublishedMongoTests.cs`, nuget.org-only cache):
  1.0.7 has no `AddUnifiedMongoPersistence`, `MongoDbContext` or open-generic repository registration. Its only
  `IServiceCollection` extension is `Dsr.Architecture.Infrastructure.Persistence` 1.0.8 `AddPersistenceServices(IConfiguration)`,
  which registers one singleton (`IPersistenceSettings`, factory). `BuildServiceProvider()` succeeds with and without
  `ValidateOnBuild`/`ValidateScopes`. REL-001 does not apply to published Mongo 1.0.7.
- **Expected:** `services.AddUnified*Persistence<TCtx>(…)` followed by `BuildServiceProvider()` resolves `IRepository<TId,T>`.
- **Observed:** `BuildServiceProvider()` throws `ArgumentException: Arity of open generic service type 'IRepository`2[TId,TAggregate]' does
  not equal arity of open generic implementation type 'EFRepository`3[TContext,TId,TAggregate]'`. Identical for
  `ReadEFRepository`3`, `DapperRepository`3` and `MongoReadRepository`3`, with or without ValidateOnBuild. Identical on published EF 1.0.5.
- **Root cause:** a 2-arity service is mapped to a 3-arity implementation. `TContext` cannot be inferred, so the fix needs a different
  registration model (H3, ADR-REL-013).
- **Masking:**
  - `Mongo.Tests/DependencyInjection/ServiceRegistrationTests.cs:11-14,104-129` documents the arity rejection and registers by hand.
  - The EF tests construct repositories directly (`RepositoryFactory.cs:82-89`).
- **Covering FeatureSpec:** none. New: FS-REL-02a-PERSISTENCE.

### REL-002: EF default read path runs a synchronous query, discards it and returns failure
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/EntityFramework/EfAlternatePathTests.cs`, `tests/Dsr.Architecture.Persistence.Conformance.Tests/EntityFramework/EfReproTests.cs`
- **Component:** Persistence.EntityFramework. **Severity:** CRITICAL. **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:**
  - `CompiledQueries/Extensions/CompiledQueryFactory.cs:24` (`EF.CompileAsyncQuery((DbContext ctx) => ctx.BuildQuery(spec).ToList())`), `:31` for projections.
  - Reached via `ReadEFRepository.cs:52` → `LoggingSpecificationExecutor` → `AutoCompiledSpecificationExecutor.cs:49-61`.
- **Repro:** `H/Harness.Persistence/EntityFramework/EfReproTests.cs::EF_DefaultReadPath_*`,
  `EfAlternatePathTests.cs::EF_DefaultPath_ListAsync_ExecutesNoSynchronousCommand`, `EF_CanaryPath_*`.
  Published: `PublishedEfTests.cs::Published_EF_DefaultReadPath_ListAsync_Works`.
- **Expected:** `ListAsync(x => x.CustomerId == "A")` returns 2 rows asynchronously.
- **Observed:**
  - `Failure dsr.persistence.unknown/Critical: "Expression of type List<Order> cannot be used for return type Task<List<Order>>"`.
  - A `DbCommandInterceptor` records **one synchronous** `SELECT … FROM [Orders] WHERE [CustomerId] = N'A'` before the failure.
  - Null criteria fail the same way. The canary flag (`UseNewSpecificationEvaluator=true`) fails the same way.
  - **No spec-based EF read works.**
  - Published 1.0.5: failure with **0 errors** for string and int literals.
- **Root cause:** `Enumerable.ToList` inside `CompileAsyncQuery` selects the scalar overload. EF funcletizes the body (sync execution), then
  cannot build the async shaper.
- **Masking:** the EF tests force the non-compiled path (`RepositoryFactory.cs:84-87`, `FakeComplexityAnalyzer`, `TestEntities.cs:216-224`).
- **Covering FeatureSpec:** none. New: FS-REL-03-EF-QUERY.

### REL-003: EF rejects non-string literals in any criterion
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/EntityFramework/EfAlternatePathTests.cs`, `tests/Dsr.Architecture.Persistence.Conformance.Tests/EntityFramework/EfReproTests.cs`
- **Component:** Persistence.EntityFramework. **Severity:** CRITICAL. **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:**
  - `CompiledQueries/ExpressionFingerprintVisitor.cs:56-58` replaces every non-closure constant with a `string` constant.
  - The rebuild via `ExpressionVisitor.Update` then throws.
  - Called before the complexity check at `AutoCompiledSpecificationExecutor.cs:49`. Also called at `SpecificationEvaluator.cs:117` and `QueryPlan/QueryShapeExtractor.cs:71`.
- **Repro:** `EfReproTests.cs::EF_NonStringLiteral_ReturnsCorrectRows(*)` and `EfAlternatePathTests.cs::EF_CanaryPath_Literals_*`.
- **Expected:** `x.Qty > 15` and `x.Flag == true` return the matching rows.
- **Observed:** `Failure Critical: "The binary operator GreaterThan is not defined for the types 'System.Int32' and 'System.String'"`.
  Also `Equal` for Boolean/String and `LessThan`. Same on the canary path.
- **Root cause:** H1 (EF component): the fingerprint visitor mutates the tree it hashes. **Masking:** test specs use only captured values.
- **Covering FeatureSpec:** none. New: FS-REL-03-EF-QUERY.

### REL-004: Captured variables
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/EntityFramework/EfAlternatePathTests.cs`, `tests/Dsr.Architecture.Persistence.Conformance.Tests/EntityFramework/EfReproTests.cs`
- **Component:** EF, Dapper. **Severity:** HIGH. **Status:** REPRODUCES for Dapper (EXECUTED). CANNOT RUN for EF (every EF read fails, REL-002).
- **Code:**
  - Dapper: `Specifications/SqlExpressionVisitor.cs:54-62,75-82`. The closure object is bound as `@p0`.
  - EF (STATIC hypothesis): `CompiledQueryFactory.cs:24` closes over the first spec instance, and the key ignores closure values.
- **Repro:** `DapperReproTests.cs::Dapper_Criteria_ReturnCorrectRows(*, "captured")`,
  `EfReproTests.cs::EF_CapturedVariable_*`, `EfAlternatePathTests.cs::EF_CanaryPath_CapturedVariable_*`.
- **Observed (Dapper, SQL Server and PostgreSQL):** `NotSupportedException: The member p0 of type …DisplayClass… cannot be used as a parameter value`.
- **Expected:** `x => x.CustomerId == captured` returns that customer's rows; two specs of the same shape with different values return different rows.
- **Root cause:** H1 (Dapper visitor; EF key derivation). **Covering:** FS-REL-03-EF-QUERY, FS-REL-04-DAPPER-TRANSLATION.

### REL-005: EF compiled-query and plan keys collide
- **Evidence:** non-test. STATIC: code reading only; no executed repro exists in the repo (first step of the owning WP).
- **Severity:** HIGH. **Status:** STATIC
- **Code:**
  - `ExpressionFingerprintVisitor.cs:57-58`: all string literals hash to one placeholder.
  - `ExpressionStructuralHasher`: no `VisitUnary`, so `x => !x.Flag` ≡ `x => x.Flag`. `VisitMethodCall:78-86` ignores `node.Object`.
  - `SpecificationFingerprintShapeKeyGenerator.cs:48,51` compares method groups to null (always true), so every key carries `|OB|OBD`.
  - `QueryShapeExtractor.cs:63-73` uses `ToString().GetHashCode()`.
- **Expected:** distinct queries never share a compiled delegate.
- **Impact once REL-002/003 are fixed:** wrong-data reuse of the first spec's delegate. **Covering:** FS-REL-03-EF-QUERY.

### REL-006: Provider semantic divergence
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/EntityFramework/EfAlternatePathTests.cs`, `tests/Dsr.Architecture.Persistence.Conformance.Tests/EntityFramework/EfReproTests.cs`, `tests/Dsr.Architecture.Persistence.Conformance.Tests/Dapper/DapperReproTests.cs`
- **Component:** EF, Dapper, Mongo. **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED), EF ordering STATIC
- **Code:**
  - Ordering: EF `SpecificationQueryBuilder.cs:71,74` (DESC applied last wins) vs Dapper `SqlBuilder.cs:52-58` (ASC wins).
  - RemoveAsync(spec): EF `WriteEFRepository.cs:136-138` removes `FirstOrDefault`, one row, deferred. Dapper `DapperWriteRepository.cs:152-158` removes all, immediately. Mongo `MongoWriteRepository.cs:203` removes one, immediately.
  - RemoveByIdAsync on a missing id: EF Success (`:162-166`), Dapper NotFound (`:188`).
- **Repro:** `EfReproTests.cs::EF_RemoveAsync_SpecMatchingTwo_DeletesBothAfterSave`, `DapperReproTests.cs::Dapper_RemoveAsync_SpecMatchingTwo_*`, `Dapper_BothOrderings_ParityWithEf`.
- **Observed:**
  - EF removes **1 of 2** matching rows (4 before → 3 after SaveChanges).
  - Dapper removes **2** immediately (no SaveChanges).
  - Dapper orders ASC (5,10,20,30).
- **Expected:** one cross-provider meaning (Cardinal Rule 4). **Covering:** FS-REL-06-DESTRUCTIVE-PARITY. ADR-REL-007.

### REL-007: Null or empty criteria become unrestricted destructive operations
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Mongo/MongoReproTests.cs`, `tests/Dsr.Architecture.Persistence.Conformance.Tests/Dapper/DapperReproTests.cs`
- **Component:** Dapper, Mongo (EF rejects correctly). **Severity:** CRITICAL. **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:**
  - Dapper: `SqlBuilder.BuildWhereClause:34-35` → `DapperWriteRepository.RemoveAsync:152-158`, `RemoveRangeAsync:208-213`.
  - Mongo: `MongoWriteRepository.BuildFilter:303-304` (`Filter.Empty`), `:203`, `:253`.
  - EF: `WriteEFRepository.cs:126,178` (Validation failure).
- **Repro:** `DapperReproTests.cs::Dapper_RemoveAsync_NullCriteria_*`, `Dapper_RemoveRangeAsync_NullCriteria_*` (SQL Server, PostgreSQL),
  `MongoReproTests.cs::Mongo_RemoveRangeAsync_NullCriteria_*`, `Mongo_RemoveAsync_NullCriteria_*`.
  Control: `EfReproTests.cs::EF_RemoveAsync_NullCriteria_DoesNotDeleteEverything` (passes).
  Published Mongo 1.0.7 (EXECUTED 2026-11-30, `H/Harness.PublishedMongo/PublishedMongoDeleteTests.cs`, nuget.org-only cache,
  mongo:7.0.14 replica set via the harness container setup): the delete-by-criteria path exists
  (`MongoRepository<T>.Remove/RemoveRange/RemoveAsync/RemoveRangeAsync(Expression<Func<T,bool>>)`).
  `RemoveRangeAsync(null)` and `RemoveAsync(null)` throw `ArgumentNullException (Parameter 'filter')`, documents 4 → 4.
  Control `RemoveRangeAsync(x => x.CustomerId == "C1")` → 4 → 3. REL-007 does not apply to published Mongo 1.0.7.
  Deviation: with default driver conventions no 1.0.7 repository over `MongoEntity` can be constructed (`BsonSerializationException`,
  `Entity`/`Entity<ObjectId>`/`MongoEntity` all declare `Id`/`Enable`); the harness maps the two base classes with no members.
  The sync `Remove`/`RemoveRange` overloads were not executed.
- **Observed:**
  - Dapper `RemoveAsync(null)` and `RemoveRangeAsync(null)` → **Success, table emptied (4 → 0)** on both dialects.
  - Mongo `RemoveRangeAsync(null)` → Success, collection emptied (4 → 0).
  - Mongo `RemoveAsync(null)` → Success, one arbitrary document deleted.
- **Expected:** the null criteria is rejected (as EF does). **Covering:** none. New: FS-REL-06-DESTRUCTIVE-PARITY, ADR-REL-007.

### REL-008: Unique violations on PostgreSQL are untranslated
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Dapper/DapperReproTests.cs`, `tests/Dsr.Architecture.Conformance.Eda.Tests/Persistence/EfPostgreSql/EfPostgresTranslationTests.cs`; Contract sibling for the passing SQL Server case: `tests/Dsr.Architecture.Persistence.Conformance.Tests/Dapper/DapperReproTests.cs` (`Dapper_UniqueViolation_TranslatesToUniqueViolation_Contract`)
- **Component:** EF, Dapper (error translation). **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:** `EntityFramework/Errors/EfErrorTranslator.cs:55,77-87` (int `Number` only); `Dapper/Errors/DapperErrorTranslator.cs:19-20,34-41,68`.
- **Repro:** `H/Harness.Eda/EfPostgresTranslationTests.cs::EF_PostgreSql_UniqueViolation_*`, `DapperReproTests.cs::Dapper_UniqueViolation_*`.
  Controls: SQL Server EF and Dapper map correctly (`EF_SqlServer_DuplicateKey_*` passes; the Dapper SqlServer case passes and now runs as the required Contract sibling `Dapper_UniqueViolation_TranslatesToUniqueViolation_Contract`, no `KnownDefect` trait, identical body and assertions; the quarantined REL-008 case is PostgreSQL only).
- **Observed:** EF `DbUpdateException(PostgresException)` → `dsr.persistence.unknown/Critical`. Dapper `PostgresException` → `unknown/Critical`.
- **Expected:** `dsr.persistence.unique_violation/Conflict` on every dialect. **Root cause:** H7. **Covering:** FS-CONF-D (parity, partially). New: FS-REL-05-ERROR-TRANSLATION.

### REL-009: Connection failures are never classified as transient
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/EntityFramework/EfReproTests.cs`, `tests/Dsr.Architecture.Persistence.Conformance.Tests/Dapper/DapperReproTests.cs`, `tests/Dsr.Architecture.Conformance.Eda.Tests/Persistence/EfPostgreSql/EfPostgresTranslationTests.cs`
- **Component:** EF, Dapper. **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:** `EfErrorTranslator.cs:21` (`TransientSqlNumbers` omits 53/10054/10060/233/-1; `IsTransient` not consulted); `DapperErrorTranslator.cs`.
- **Repro:** `EfReproTests.cs::EF_ConnectionFailure_TranslatesToTransient`, `DapperReproTests.cs::Dapper_ConnectionFailure_*`, `EfPostgresTranslationTests.cs::EF_PostgreSql_ConnectionFailure_*`.
- **Observed:** SQL Server (EF and Dapper), PostgreSQL (`NpgsqlException`; EF `InvalidOperationException`) → `unknown/Critical`.
- **Expected:** `dsr.persistence.transient/Unavailable`. Mongo already does this (`MongoErrorTranslator.cs:61-75`). **Covering:** FS-REL-05-ERROR-TRANSLATION.

### REL-010: EF query infrastructure fails ValidateOnBuild with default flags
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/CompositionReproTests.cs`
- **Severity:** HIGH. **Status:** FIXED (FS-REL-02a-PERSISTENCE, PR #35 (abde87c)), L1 fix. Design constraint on unpublished API (`AddValidationMode` did not exist in EF 1.0.5, verified 2026-12-01 against the nuget.org package): `PersistenceFeatureFlags` must be registered as an instance before `AddValidationMode`, because the registration-time decision cannot be made without building a provider (the REL-010 defect itself). Known gap: the exception message is misleading for factory/type registrations; fixed by FS-REL-02a-EF-PROBE before 2.0. The `KnownDefect=REL-010` trait is removed; the same test now runs in the required job and passes (`EF_AddCompiledQueriesPersistence_DefaultFlags_PassesValidateOnBuild`). `ValidationMode` is registered by an internal factory that passes the optional `IValidationStrategy?`, and `AddValidationMode` reads `PersistenceFeatureFlags` from the existing instance descriptor instead of calling `BuildServiceProvider()`. Both public signatures are unchanged. Combination tests: `EfPersistenceCompositionTests.cs`.
- **Code (before the fix):** `EntityFramework/DependencyInjection.cs:118` registers singleton `ValidationMode`. Its constructor needs `IValidationStrategy` (`Validation/ValidationMode.cs:19-22`), which is registered only by `AddValidationMode` with its flag on (`:130-158`). `:135` calls `BuildServiceProvider()` during registration.
- **Repro:** `CompositionReproTests.cs::EF_AddCompiledQueriesPersistence_DefaultFlags_PassesValidateOnBuild`.
- **Observed:** `AggregateException … Unable to resolve service for type 'IValidationStrategy' while attempting to activate 'ValidationMode'`.
- **Covering:** FS-REL-02a-PERSISTENCE.

### REL-011: EF canary path returns a projected list of at most one element
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/EntityFramework/EfAlternatePathTests.cs`
- **Severity:** MEDIUM. **Status:** STATIC (CANNOT RUN: masked by REL-002 on the projection path)
- **Code:** `Observability/CanarySpecificationExecutor.cs:51-52` (`return result != null ? [result] : [];`).
- **Repro:** `EfAlternatePathTests.cs::EF_CanaryPath_ProjectedList_ReturnsAllRows`. **Covering:** FS-REL-03-EF-QUERY.

### REL-012: Dapper `AddAsync` inserts the row, then reports failure
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Dapper/DapperReproTests.cs`, `tests/Dsr.Architecture.Persistence.Conformance.Tests/Dapper/DapperSqliteTests.cs`
- **Severity:** CRITICAL. **Status:** REPRODUCES (EXECUTED: SQL Server, PostgreSQL/Npgsql 9.0.0, SQLite; + STATIC)
- **Code:** `Dapper/DapperWriteRepository.cs:51-73`. The INSERT runs at `:57`, then `typeof(TAggregate).GetProperty("Id")` at `:60` throws
  `AmbiguousMatchException` (`Entity.Id` object vs `Entity<TId>.Id` new TId, `Domain/Entities/Entity.cs:25,82`).
- **Repro:** `DapperReproTests.cs::Dapper_AddAsync_IntIdentity_*`, `DapperSqliteTests.cs::Dapper_Sqlite_AddAsync_*`.
- **Observed:** `rowsInTable=1` and `Failure dsr.persistence.unknown/Critical: Ambiguous match found for 'Entity`1[Int32] Int32 Id'`.
- **Expected:** success with the generated id. **Root cause:** reflection over the hidden `Id` property (R8 in RootCauses.md). **Covering:** FS-QGS-B (tests only). New: FS-REL-07-DAPPER-WRITES.

### REL-013: Dapper discards client-assigned identifiers
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Dapper/DapperReproTests.cs`
- **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:**
  - `Specifications/SqlStatementBuilder.cs:131` excludes `Id` from every INSERT ("assume auto-increment").
  - `DapperWriteRepository.cs:57` reads back with `SELECT SCOPE_IDENTITY()` (SQL Server only; numeric → TId).
  - PostgreSQL and SQLite have no `RETURNING`.
- **Repro:** `Dapper_AddAsync_GuidKey_PersistsClientIdAndSucceeds(*)`.
- **Observed:** the stored id is the DB default (`NEWID()`/`gen_random_uuid()`), not the aggregate's id, and the call returns failure (REL-012). **Covering:** FS-REL-07-DAPPER-WRITES.

### REL-014: Dapper `UpdateAsync` never succeeds
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Dapper/DapperReproTests.cs`
- **Severity:** CRITICAL. **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:** `SqlStatementBuilder.BuildUpdateParameters:105` (the same ambiguous `GetProperty("Id")`). Once fixed, `:132-136` would report success for 0 affected rows.
- **Repro:** `Dapper_UpdateAsync_ChangesRow(*)`. **Observed:** failure; the row is unchanged (qty 10). **Covering:** FS-REL-07-DAPPER-WRITES.

### REL-015: Dapper criteria translation returns wrong rows or errors
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Dapper/DapperReproTests.cs`, `tests/Dsr.Architecture.Persistence.Conformance.Tests/Dapper/DapperSqliteTests.cs`; Contract siblings for the 8 passing cases: `tests/Dsr.Architecture.Persistence.Conformance.Tests/Dapper/DapperReproTests.cs` (`Dapper_Criteria_ReturnCorrectRows_Contract`)
- **Severity:** CRITICAL (silently wrong results). **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:** `Specifications/SqlExpressionVisitor.cs`. There is no `VisitUnary` override, so the NOT is dropped. A bare `x.Flag` emits `[Flag]`. `x.Discount != null` emits `<> @p0` with NULL.
- **Repro:** `Dapper_Criteria_ReturnCorrectRows(*)`, `DapperSqliteTests.cs::Dapper_Sqlite_NotFlag_*`.
- **Contract siblings:** the 8 cases that pass today (PostgreSql `Cust==A`, `Qty<6||Flag`, `Qty>15`, `Flag==true`, `Flag`; SqlServer `Cust==A`, `Qty>15`, `Flag==true`) run as `Dapper_Criteria_ReturnCorrectRows_Contract` (`Category=Contract`, no `KnownDefect`, identical bodies and assertions). The quarantined `Dapper_Criteria_ReturnCorrectRows` keeps the 8 reproducing cases. Maintainer-authorized deviation from "traits unchanged" (remediation 1, decision 2); the siblings verify criteria translation only, not composition.
- **Observed:**
  - `!x.Flag` returns the **true** rows (inverted, Success) on PostgreSQL and SQLite.
  - SQL Server rejects `!x.Flag`, `x.Flag` and `x.Qty < 6 || x.Flag` (`non-boolean type in a context where a condition is expected`).
  - `x.Discount != null` returns **0 rows, Success** on every dialect.
  - Passing: string literals, `x.Qty > 15`, `x.Flag == true`. On PostgreSQL also bare `x.Flag` and `x.Qty < 6 || x.Flag`.
- **Covering:** FS-QGS-B (ExpressionToSqlConverter tests only). New: FS-REL-04-DAPPER-TRANSLATION, ADR-REL-006.

### REL-016: Dapper `CountAsync` rejects ordinary specifications
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Dapper/DapperReproTests.cs`
- **Severity:** MEDIUM. **Status:** REPRODUCES (EXECUTED). **Code:** `DapperReadRepository.cs:222-227`.
- **Observed:** `Validation: Specification must be IAnalyticsSpecification for CountAsync`. EF counts any spec. **Covering:** FS-REL-04-DAPPER-TRANSLATION.

### REL-017: Mongo `SaveChangesAsync` reports success but never commits
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Mongo/MongoReproTests.cs`
- **Severity:** CRITICAL (lost writes). **Status:** REPRODUCES (EXECUTED + STATIC; = UNIFICATION-001)
- **Code:** `Mongo/UnitOfWork/UnitOfWork.cs:103` (`Task.FromResult(HasActiveSession ? 1 : 0)`).
- **Repro:** `MongoReproTests.cs::Mongo_SaveChangesAsync_InTransaction_Commits`.
- **Observed:** `BeginTransactionAsync` → `AddAsync` Success → `SaveChangesAsync` returns **1** → scope disposed → **0 documents**.
- **Masking:** `Mongo.Tests/Transactions/TransactionTests.cs:97-126` asserts this behavior as intended ("ISSUE-B6").
- **Covering:** UNIFICATION-001 (backlog). New: FS-REL-08-MONGO-UOW. A contract change (L3) if `IUnitOfWork` semantics are redefined; see ADR-REL-007/012.

### REL-018: Mongo supports only ObjectId-keyed aggregates
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Mongo/MongoReproTests.cs`
- **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:** `Mongo/Core/MongoDbConfigurator.cs:72-103` registers base class maps only for `Entity<ObjectId>`/`AggregateRoot<ObjectId>`. The aggregate must also implement provider-specific `IMongoEntity<TId>` (`Abstractions/IMongoEntity.cs`).
- **Repro:** `Mongo_GuidKeyedAggregate_AddAsync_Persists`.
- **Observed:** `BsonSerializationException` (`_id` already used) **escapes** `AddAsync` instead of returning an Outcome.
- **Covering:** FS-REL-08-MONGO-UOW.

### REL-019: Cache keys ignore criteria values (cross-query data leak)
- **Evidence:** test. `tests/Dsr.Architecture.Infrastructure.Caching.Tests/Conformance/CachingReproTests.cs`
- **Component:** Infrastructure.Caching. **Severity:** CRITICAL. **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:** `Caching/Core/CacheKeyStrategy.cs:148-165`. The hash input is `"{Aggregate}:{SpecType.FullName}"` (`:155`): criteria, closure values, paging and order are ignored. `CacheKeyPrefix` is not in the key (`:343`).
- **Repro:** `H/Harness.Caching/CachingReproTests.cs::Cache_DistinctCustomers_DoNotShareEntries`.
- **Observed:** `ItemsByCustomer("B")` returns customer **A's** rows, with one source call.
- **Root cause:** H1 symptom (no visitor at all). H2 rejected: tenancy is not a supported feature. Consumer multi-tenancy that relies on criteria inherits this leak.
- **Covering:** New: FS-REL-12-CACHING, ADR-REL-004.

### REL-020: Cached Count/Any/Scalar answered without consulting the source
- **Evidence:** test. `tests/Dsr.Architecture.Infrastructure.Caching.Tests/Conformance/CachingReproTests.cs`
- **Severity:** CRITICAL. **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:** `Services/RedisCacheService.cs:46-73`. `if (cachedValue != null)` on value-type `default` treats a miss as a hit (`:56,81-84`). Decorator `:200-260`.
- **Repro:** `Cache_CountAndAny_QuerySourceOnMiss`. **Observed:** `Count = Success 0`, `Any = Success false`, 0 source calls (3 rows exist). **Covering:** FS-REL-12-CACHING.

### REL-021: No miss coalescing
- **Evidence:** test. `tests/Dsr.Architecture.Infrastructure.Caching.Tests/Conformance/CachingReproTests.cs`
- **Severity:** MEDIUM. **Status:** REPRODUCES (EXECUTED). **Code:** `RedisCacheService.cs:55-72`; the coordinator's semaphore (`MultiLayerCacheCoordinator.cs:122-154`) is unreachable (REL-044).
- **Repro:** `Cache_50ConcurrentMisses_HitSourceOnce`. **Observed:** 50 concurrent reads → 50 source calls. **Covering:** FS-REL-12-CACHING. Policy: ADR-REL-005.

### REL-022: AggregateRoot types cannot be cached; one serialization error disables every cached read
- **Evidence:** test. `tests/Dsr.Architecture.Infrastructure.Caching.Tests/Conformance/CachingReproTests.cs`
- **Severity:** CRITICAL. **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:**
  - `Domain/Aggregates/AggregateRoot.cs` exposes the public `Validator`.
  - `ValidationCollector.Against => this` (`Result/Validation/ValidationCollector.cs:17`) is a cycle.
  - `RedisCacheService.cs:37-42,116` uses no ReferenceHandler.
  - `CompositeResiliencePolicy.cs:141-144` counts every exception. There is one breaker for everything (`DependencyInjection.cs:120`).
- **Repro:** `Cache_AggregateRootType_ReadSucceeds_AndDoesNotDisableOtherCaches`.
- **Observed:**
  - The first read → `Failure(Errors=null)` after **3** source calls.
  - After 7 reads the breaker is **Open**.
  - An unrelated `Item` read → `Failure(Errors=null)` with **0** source calls while Redis is healthy.
- **Covering:** FS-REL-12-CACHING; ADR-REL-004 (serialization boundary; §R.6 rule under review), ADR-REL-005.

### REL-023: Redis unavailable: reads fail closed and stay failed after recovery
- **Evidence:** test. `tests/Dsr.Architecture.Infrastructure.Caching.Tests/Conformance/CachingReproTests.cs`
- **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:**
  - `RedisCacheService.cs:79` (no try).
  - `CompositeResiliencePolicy.cs:45-165`: the fallback re-invokes the same Redis closure.
  - `FallbackPolicy.cs:58-62` returns `default`.
  - The decorator never calls `_inner` (`CachedReadRepositoryDecorator.cs:299-337`).
  - The breaker is time-based (`CircuitBreakerPolicy.cs:31-34,87-90`).
  - `OperationTimeout` is never enforced.
- **Repro:** `Cache_RedisDown_FallsBackToSource_AndRecovers` (container paused).
- **Observed:** 6/6 reads `Failure(Errors=null)`, no source fallback, breaker Open. Immediately after unpause: still failure, 0 source calls.
- **Covering:** FS-REL-12-CACHING, ADR-REL-005.

### REL-024: Pattern invalidation does not reach other instances
- **Evidence:** test. `tests/Dsr.Architecture.Infrastructure.Caching.Tests/Conformance/CachingReproTests.cs`
- **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:**
  - `RedisCacheService.cs:161-180` (local version bump only).
  - `CacheVersionProvider.cs:98-121,185-209` (`InitializeFromDistributedAsync` has no callers).
  - `Distributed/RedisInvalidationBus.cs:65-72` is not pub/sub.
  - `InvalidationCoordinator.cs:48-54` skips its own instance name; Pattern/All handling is a no-op.
- **Repro:** `Cache_PatternInvalidation_ReachesOtherInstance` (two providers, `EnableDistributedInvalidation` and `UseDistributedVersion` on).
- **Observed:** B keeps serving stale data (0 source calls). Version A = 1.1, B = 1.0. The README claims "Redis Pub/Sub … all instances stay in sync" (`Caching/README.md:11`, `README.md:145`).
- **Covering:** FS-REL-12-CACHING.

### REL-025: Kafka consume loop dies on every framework-produced message, silently
- **Evidence:** test. `tests/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/KafkaReproTests.cs`
- **Component:** EDA.Providers.Kafka. **Severity:** CRITICAL. **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:**
  - `Serialization/KafkaMessageMapper.cs:260-268`: `DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal` throws `ArgumentException`.
  - `Consumers/KafkaConsumerHost.cs:238` catches only `InvalidOperationException`.
  - The loop is `Task.Run` (`:106`), never observed.
  - `StopAsync` rethrows (`:138-142`).
- **Repro:** `H/Harness.Eda/KafkaReproTests.cs::Kafka_FrameworkProducedMessage_IsConsumed_AndHostStopsCleanly`. The path is `IEventBus` → EF outbox (PostgreSQL) → dispatcher → `KafkaEventPublisher` → `KafkaConsumerHost`.
- **Observed:**
  - The outbox row is Completed (published), but the consumer handled **0** in 30 s.
  - No Warning or Error log.
  - `host.StopAsync()` throws `ArgumentException: The DateTimeStyles value RoundtripKind cannot be used with the values AssumeLocal, AssumeUniversal or AdjustToUniversal`.
- **Covering:** FS-QGS-B (unit tests only). New: FS-REL-10-KAFKA, ADR-REL-003.

### REL-026: Kafka pins keyless messages to one partition
- **Evidence:** test. `tests/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/KafkaReproTests.cs`
- **Severity:** MEDIUM. **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:** `KafkaMessageMapper.cs:33` (`?? Array.Empty<byte>()` turns a null key into an empty key); `KafkaPartitionStrategy.cs:23-34`.
- **Repro:** `Kafka_KeylessEvents_SpreadAcrossPartitions`. **Observed:** 1,000 events over 6 partitions → `[0,0,0,1000,0,0]`. **Covering:** FS-REL-10-KAFKA.

### REL-027: EF outbox has no claiming; concurrent dispatchers double-publish on PostgreSQL
- **Evidence:** test. `tests/Dsr.Architecture.Conformance.Eda.Tests/Outbox/OutboxInboxReproTests.cs`
- **Component:** EDA.Outbox.EntityFramework. **Severity:** HIGH. **Status:** REPRODUCES on PostgreSQL (EXECUTED + STATIC). SQL Server: not reproduced under the tested load; not asserted (no test).
- **Code:**
  - `EfOutboxStore.cs:92-159`: plain SELECT (`:108-119`), no `FOR UPDATE SKIP LOCKED`, no owner column, per-row SaveChanges (`:131`).
  - The `RowVersion` `byte[]` with `IsRowVersion` (`OutboxMessageConfiguration.cs:32`) is not generated by Npgsql.
  - `DbUpdateConcurrencyException` is silently ignored (`:133-137`).
- **Repro:** `H/Harness.Eda/OutboxInboxReproTests.cs::Outbox_TwoDispatchers_NoMessageOwnedByBoth(*)`.
- **Observed:** PostgreSQL: 1,000 distinct messages, **all 1,000 published twice** (2,000 publish calls). SQL Server: 1,000/0 duplicates.
- **Residual (STATIC):** SQL Server can still duplicate after lease expiry (30 s, sequential batch) or after a failed MarkSent (`OutboxDispatcher.cs:136-141`).
- **SQL Server:** not reproduced under the tested load; not asserted (no test). The quarantined repro keeps the PostgreSQL case only (maintainer decision, remediation 1). See ResidualRisks.md.
- **Covering:** New: FS-REL-09-OUTBOX, ADR-REL-001.

### REL-028: Outbox retry budget is sized for consumers, not outages
- **Evidence:** test. `tests/Dsr.Architecture.Conformance.Eda.Tests/Outbox/OutboxInboxReproTests.cs`
- **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:**
  - `Dispatch/OutboxDispatcher.cs:63,147` uses `IConsumerRetryPolicy`.
  - `DefaultConsumerRetryPolicy.cs:16-19,52-57`: 5 attempts, 200 ms base.
  - `EfOutboxStore.cs:126`.
- **Repro:** `Outbox_BrokerOutage_DoesNotDeadLetterWithinSeconds`. **Observed:** DeadLetter after 5 attempts within **8.1 s** (default PollInterval 2 s). **Covering:** FS-REL-09-OUTBOX, ADR-REL-001.

### REL-029: Inbox records a message as processed before the handler succeeds
- **Evidence:** test. `tests/Dsr.Architecture.Conformance.Eda.Tests/Outbox/OutboxInboxReproTests.cs`
- **Component:** Infrastructure.EDA (pipeline). **Severity:** CRITICAL (message loss on retry). **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:** `Pipeline/Middleware/InboxIdempotencyMiddleware.cs:32-34`: `TryRecordProcessedAsync` runs before `next` (`:54`), with no compensation. `IInboxStore` (`EDA.Abstractions/Inbox/IInboxStore.cs:10-20`) has no release member.
- **Repro:** `Inbox_FailedHandler_IsNotRecordedAsProcessed` (InMemory transport, consumer-supplied store, handler fails with `Unavailable`).
- **Observed:** the inbox recorded the message as processed (`True`) with 1 handler invocation. A redelivery would be deduplicated as Success (`:46-52`).
- **Covering:** New: FS-REL-11-INBOX, ADR-REL-002 (contract change).

### REL-030: InMemory transport does not honor Retry/DeadLetter dispositions
- **Evidence:** test. `tests/Dsr.Architecture.Conformance.Eda.Tests/Outbox/OutboxInboxReproTests.cs`
- **Severity:** MEDIUM. **Status:** REPRODUCES (EXECUTED + STATIC). **Code:** `EDA.InMemory/InMemoryConsumerHost.cs:149-161,169-172`.
- **Repro:** `InMemory_RetryDisposition_Redelivers`. **Observed:** a Warning log, 1 invocation in 15 s, then the message is dropped. **Covering:** FS-REL-11-INBOX.

### REL-031: NATS transport host cannot start
- **Evidence:** test. `tests/Dsr.Architecture.Conformance.Eda.Tests/Nats/NatsReproTests.cs`
- **Component:** EDA.Providers.NATS. **Severity:** CRITICAL. **Status:** REPRODUCES (EXECUTED + STATIC)
- **Code:**
  - `Configuration/NatsTransportBuilder.cs:90-97,244-254,282-296`: the factories require `ConsumerDelegate`, which is never registered.
  - STATIC follow-ons: no caller of `NatsConnectionManager.ConnectAsync` (`Connection/NatsConnectionManager.cs:61`); no subscription declarations; NATS registers no `IEventPublisher`.
- **Repro:** `H/Harness.Eda/NatsReproTests.cs::Nats_Host_Starts_And_Delivers(core|jetstream)`.
- **Observed:** `host.StartAsync()` throws `InvalidOperationException: Unable to resolve service for type 'ConsumerDelegate' while attempting to activate 'NatsCoreSubscriptionFactoryImpl'` (JetStream: `JetStreamSubscriptionFactoryImpl`).
- **Masking:**
  - `NatsTransportBuilderIntegrationTests.cs:265-266` registers `ConsumerDelegate` by hand.
  - The broker tests call `ConnectAsync` directly.
  - `NatsStartupHostedServiceTests.cs:49-70` asserts the Phase 3 throw.
- **Covering:** FS-NATS-CLOSE (fixtures only; does not cover). New: FS-REL-13-NATS.

### REL-032: Kafka commits past a failed message when the DLQ is unreachable
- **Evidence:** non-test. CANNOT RUN: REL-025 kills the consume loop first; the repro is planned in FS-REL-10-KAFKA, so no repo test exists yet.
- **Severity:** HIGH. **Status:** CANNOT RUN (REL-025 kills the loop before any disposition); STATIC
- **Code:**
  - `KafkaConsumerHost.cs:364-380`: no `Seek` after a DLQ failure; later offsets are stored and committed (`:386-403`, periodic `:215`).
  - The same happens at `:246-255`, `:321-326` (comment "next poll redelivers" is false) and `:351-354`.
- **Planned repro:** `KafkaReproTests` (to add in FS-REL-10-KAFKA once REL-025 is fixed). The DLQ topic is absent and `message.timeout.ms=5000`; assert committed offset ≤ the failed offset.
- **Covering:** FS-REL-10-KAFKA, ADR-REL-003.

### REL-033: Kafka retry is unbounded; pre-disposition failures skip messages
- **Evidence:** non-test. STATIC: code reading only; no executed repro exists in the repo.
- **Severity:** HIGH. **Status:** STATIC
- **Code:**
  - `KafkaConsumerHost.cs:301-306,344-362`: Critical → Retry → Seek with no attempt cap.
  - `:184-188`: retriable `ConsumeException` continues unbounded.
  - `KafkaProducerFactory.cs:51`: only bus "default" works.
- **Covering:** FS-REL-10-KAFKA.

### REL-034: Hosted EDA loops fail unobservably
- **Evidence:** non-test. STATIC: code reading only; no executed repro exists in the repo.
- **Severity:** HIGH. **Status:** STATIC
- **Code:**
  - NATS init-only `NullLogger` properties never set (`NatsStartupHostedService.cs:69-70`, `NatsStartupOrchestrator.cs:44-45`, `NatsInfrastructureDiscoverer.cs:42-43`, `NatsConnectionManager.cs:45`, `JetStreamSubscriptionHost.cs:79`, `NatsCoreSubscriptionHost.cs:72`).
  - Unobserved runner tasks (`JetStreamSubscriptionHost.cs:101,121-128,149-153`; `NatsCoreSubscriptionHost.cs:102,169-173`).
  - No `IHealthCheck` in any EDA package; no loop-alive metric (`EDA/Telemetry/EdaMeters.cs:22-59`).
- **Covering:** FS-REL-13-NATS, FS-REL-14-OPERATIONAL.

### REL-035: Outbox dispatcher swallows and loops; poisoned rows re-leased forever
- **Evidence:** non-test. STATIC: code reading only; no executed repro exists in the repo.
- **Severity:** MEDIUM. **Status:** STATIC
- **Code:**
  - `Dispatch/OutboxDispatcher.cs:39-42` (catch-all, no backoff, no health), `:69-74`, `:136-141`, and `:152-154,164-166` (discarded outcomes).
  - `EfOutboxStore.cs:143-147` (a poisoned header stays InProgress, `DeliveryAttempt` unbounded).
  - Mongo `Outbox/OutboxDispatcher.cs:44-47,63,85,112,118`.
- **Covering:** FS-REL-09-OUTBOX.

### REL-036: EDA composition traps
- **Evidence:** test. `tests/Dsr.Architecture.Conformance.Eda.Tests/Composition/EdaCompositionReproTests.cs`
- **Severity:** MEDIUM. **Status:** REPRODUCES (EXECUTED)
- **Findings:**
  - No `IEventContextAccessor` implementation ships (EXECUTED: the harness must supply one). `IEventBus` requires it (`EdaServiceCollectionExtensions.cs:106`).
  - R1 runs inside `AddEda`, so `AddEfOutboxStore<T>()` must precede it. The error text names a nonexistent `b.AddEfOutboxStore` (EXECUTED; `EdaCompositionValidator.cs:55-60`). `EfOutboxStore` is internal.
  - The Kafka options validator discards its message (`KafkaTransportBuilder.cs:33`, `out _`), so the only text is "Kafka options invalid" (EXECUTED).
  - Two `OutboxDispatcherOptions` types (EDA and Mongo, STATIC).
- **Repo repro scope:** `Eda_AddEda_WithoutConsumerContextAccessor_ResolvesEventBus` (real container, ValidateOnBuild and ValidateScopes, no consumer mapped) fails with the missing `IEventContextAccessor` named. The other findings above were EXECUTED in the Phase A harness or are STATIC; the repo has no test for them.
- **Covering:** FS-REL-02d-EDA.

### REL-037: Application pipeline cannot be composed from framework registrations
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/ApplicationPipelineCompositionReproTests.cs`
- **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED, registration-level; container level masked by REL-001)
- **Code:**
  - `TransactionBehavior.cs:20-24` needs `ITransactionalUnitOfWork`, which no provider registers.
  - `DomainEventDispatchBehavior.cs:15-19` and `IdempotencyBehavior.cs:22-26` need services with no implementation in `src/`.
  - `TransactionBehavior.cs:86-97` maps every non-conflict persistence error to `CriticalUnknown`, losing the translated category.
- **Repo repro (registration-level):** `Application_AddDsrApplication_WithProvider_RegistersTransactionalUnitOfWork` (EF, Mongo, Dapper) inspects the `IServiceCollection` produced by the public extensions without building it, and fails with `ITransactionalUnitOfWork` missing. Since FS-REL-02a-PERSISTENCE, PR #35 (abde87c) the repro builds each provider through its 02a builder (`AddEfPersistence`, `AddMongoPersistence`, `AddDapperPersistence`) instead of the removed/obsolete methods; assertion, name and trait unchanged, and it still fails because no 02a builder forwards `ITransactionalUnitOfWork` (FS-REL-02c). The container-level repro is still an FS-REL-02c item. Maintainer-accepted deviation (2026-11-30). The `DomainEventDispatchBehavior`/`IdempotencyBehavior` and `CriticalUnknown` findings above remain STATIC.
- **Published Application 1.0.5 (EXECUTED 2026-11-30, `H/Harness.PublishedApplication/PublishedApplicationTests.cs`, nuget.org-only cache):**
  - Entry point is `AddApplicationServices(IServiceCollection[, Action<ApplicationPipelineOptions>])`, not `AddDsrApplication`.
    `ApplicationPipelineOptions.UseTransaction`/`UseIdempotency` (and the other `Use*` flags) default to `true`.
  - It registers 7 open `IPipelineBehavior<,>`: Validation, Authorization, Logging, Metrics, ExceptionHandling, Idempotency,
    Transaction. Dependencies: `TransactionBehavior(Domain.Abstractions.Repositories.IUnitOfWork, ILogger)`;
    `IdempotencyBehavior(IEnumerable<IIdempotencyStore>, ILogger)` (optional by construction); the others take `IEnumerable<…>`
    or `ILogger`/`IErrorPolicy` (registered). `ITransactionalUnitOfWork` does not exist in 1.0.5.
  - With a consumer `IUnitOfWork` registered: `ValidateOnBuild`+`ValidateScopes` build succeeds; `Send(command)` succeeds, the
    handler runs once and `CompleteAsync` is called **once**, so `TransactionBehavior` ran and committed by default.
  - Without it: the build succeeds (open behaviors are not validated), and `Send` throws `InvalidOperationException: Unable to
    resolve service for type 'Dsr.Architecture.Domain.Abstractions.Repositories.IUnitOfWork' while attempting to activate
    'TransactionBehavior`2[…]'`; the handler does not run.
- **Covering:** FS-REL-02c-APPLICATION (registration); FS-REL-05-ERROR-TRANSLATION (category loss).

### REL-038: `AddCachedReadRepository` cannot decorate any provider registration
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/CachedRepositoryCompositionReproTests.cs`
- **Severity:** HIGH. **Status:** PARTIAL close, not FIXED (maintainer decision 2026-12-01, same pattern as REL-001). **Code:** `Caching/DependencyInjection.cs:174` looks for a **closed** descriptor, while the 1.0.5-style registrations (and `AddMongoPersistenceWithOutbox`) use open generics, so it throws at registration.
- **FS-REL-02a-PERSISTENCE, PR #35 (abde87c):** no longer reproduces over the 02a builders (it was a REL-001 symptom: closed descriptors now exist); still REPRODUCES over `AddMongoPersistenceWithOutbox` (quarantined fact) until 02d; the contract change (replace the service-type descriptor search, which depends on registration order, with `.WithCaching()` chained on `RepositoryRegistration`) remains FS-REL-02b's.
- **Repro (old):** `Caching_AddCachedReadRepository_OverProviderRegistration_Registers` (EF, Mongo, Dapper) failed at registration with "No IReadRepository<Guid, Order> is registered". `WithCaching` does not exist in `src/`, so only `AddCachedReadRepository` is exercised.
- **Old to new mapping:**
  - Required theory `Caching_AddCachedReadRepository_OverBuilderRegistration_PinsPre20Behavior` (EF read, Mongo unified, Dapper unified builders; no `KnownDefect`): pins the pre-2.0 `AddCachedReadRepository` behavior over builder registrations. FS-REL-02b replaces it when `.WithCaching()` replaces `AddCachedReadRepository`.
  - Quarantined fact `Caching_AddCachedReadRepository_OverMongoOutboxRegistration_Registers` (`KnownDefect=REL-038`, over `AddMongoPersistenceWithOutbox`): still fails (open generics). FS-REL-02b's failing-first evidence is this fact plus the order-dependence rationale in ADR-REL-013.
- **Covering:** FS-REL-02b-CACHING (registration/decoration), FS-REL-12-CACHING (serialization policy, ADR-REL-004).

### REL-039: Cache decorator caches inner failures as successful values
- **Evidence:** non-test. STATIC: code reading only; no executed repro exists in the repo.
- **Severity:** HIGH. **Status:** STATIC. **Code:** `CachedReadRepositoryDecorator.cs:205,230,255` (`innerResult.IsSuccess ? Value : 0/default/false`, then cached as Success). **Covering:** FS-REL-12-CACHING.

### REL-040: Synchronous I/O in async paths
- **Evidence:** non-test. STATIC: code reading only; the EF read case is executed under REL-002.
- **Severity:** MEDIUM. **Status:** STATIC (the EF read case is EXECUTED as REL-002)
- **Code:**
  - Dapper `DapperWriteRepository.cs:55` (`Connection.Open()`), `DapperDbContext.cs:44,55` (sync Open/BeginTransaction/Commit/Rollback), `UnitOfWork.cs:41-44,70-76`.
  - EF `CompiledQueryFactory.cs:44` (`EF.CompileQuery`), `AnalyticsQueryBuilder.cs:165-195,283-284`.
  - `MigrationValidationStrategy` `Task.Result` (FS-ARCH-C-03).
- **Covering:** FS-REL-14-OPERATIONAL, ADR-REL-011.

### REL-041: EF multi-context composition is unusable
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/EfMultiContextCompositionReproTests.cs`; executed part is registration-level only
- **Severity:** HIGH. **Status:** FIXED (FS-REL-02a-PERSISTENCE, PR #35 (abde87c)): the registration parts are FIXED; the constructor part is "FIXED by construction". The cross-context atomicity claim is not fixed here: the README claim is removed and the semantics move to ADR-REL-007.
- **FS-REL-02a-PERSISTENCE, PR #35 (abde87c):**
  - `.EnlistInMultiContextUnitOfWork()` on `EfPersistenceBuilder<TContext>` registers `IDbContextAccessor` and `ITransactionalEFUnitOfWork`; the removed 1.0.5 path (`AddTrackedDbContext`, `AddMultiContextUnitOfWork`) is obsolete-as-error.
  - Old to new test mapping: `EF_AddTrackedDbContext_AddMultiContextUnitOfWork_RegistersDbContextAccessor` (registration-level, `KnownDefect=REL-041`) -> `EF_EnlistInMultiContextUnitOfWork_TwoContexts_BuildsAndResolves` (container-level, no trait). The file path `EfMultiContextCompositionReproTests.cs` is kept.
  - Constructor part, "FIXED by construction": `EF_Repository_ConstructorSelection_IsDeterministic_PerMode` registers a default context and an enlisted context with both unit-of-work kinds and asserts per mode (unified/read/write, both Enlist call orders) that the enlisted repository tracks its context in `IDbContextAccessor.DbContexts` and the default one does not. Each builder descriptor calls exactly one constructor.
  - Note: the unchanged obsolete `AddTrackedDbContext` body re-registers `TContext` through `IDbContextAccessor.GetOrAdd<TContext>()`, which resolves `TContext` itself (likely recursion). It is unreachable (CS0619) and was not copied into the builder.
- **Code (before the fix):**
  - `IDbContextAccessor` is never registered (`ScopedDbContextAccessor.cs:10` exists).
  - `AddTrackedDbContext` (`:234`) and `MultiContextUnitOfWork` (`MultiContextUnitOfWork.cs:13`) depend on it.
  - EF repositories have two equal-length constructors (`EFRepository.cs:20,30`; `ReadEFRepository.cs:25,35`; `WriteEFRepository.cs:21,28`), which is ambiguous when both UoW kinds are registered.
- **Repro:** `EF_AddTrackedDbContext_AddMultiContextUnitOfWork_RegistersDbContextAccessor` is registration-level (descriptors only; container level masked by REL-001) and fails with `IDbContextAccessor` missing. Maintainer-accepted deviation (2026-11-30).
- **STATIC (not written):** the ambiguous EF repository constructors. No repro is written: FS-REL-02a-PERSISTENCE closes this part as
  "FIXED by construction" with a positive test that registers a context with both unit-of-work kinds and asserts the repository
  is built deterministically through the intended constructor in each mode (default and `.EnlistInMultiContextUnitOfWork()`).
  This register records it that way when that spec merges.
- README claimed atomicity across contexts (`EF/README.md:33`); the claim and the "Orchestrate transactions" bullet are removed until ADR-REL-007. **Covering:** FS-REL-02a-PERSISTENCE.

### REL-042: Mongo outbox composition is broken
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/MongoOutboxCompositionReproTests.cs`
- **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED, registration-level; container level masked by REL-001)
- **Code:**
  - `AddMongoPersistenceWithOutbox` (`Mongo/DependencyInjection.cs:141`) registers the singleton hosted `IndexInitializer<TContext>`, which takes the scoped `TContext` (`Indexing/IndexInitializer.cs:40`).
  - `IOutboxMessageHandler` has no implementation (`Outbox/OutboxDispatcher.cs:59,156`).
  - Index creation failure is log-only (`IndexInitializer.cs:122-127`).
- **Repro:** `Mongo_AddMongoPersistenceWithOutbox_RegistersOutboxMessageHandler` is registration-level (descriptors only; container level masked by REL-001) and fails with `IOutboxMessageHandler` missing. Maintainer-accepted deviation (2026-11-30).
- **STATIC (not written):** the captive `IndexInitializer` under ValidateScopes and the log-only index failure. FS-REL-02d-EDA adds executed repros in its Expected Interim Failures once REL-001 is fixed.
- **Covering:** FS-REL-02d-EDA (registration parts, ADR-REL-013); ADR-REL-011 (index-creation failure visibility). Was FS-REL-08-MONGO-UOW; reassigned 2026-11-30 to match WorkPackages.md WP-02.

### REL-043: Packaging integrity
- **Evidence:** non-test. Packaging defect executed in the external Phase A harness against nuget.org packages; it cannot run as a repo test, so no `KnownDefect` test exists.
- **Component:** release. **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED)
- **Observed:**
  - (a) `~/.nuget/packages` holds a locally packed `Persistence.EntityFramework 1.0.5` that depends on `Dsr.Architecture.Result 1.0.0`, which is absent from nuget.org. The nuget.org 1.0.5 does not depend on it. This is the preflight CONFLICT class (7 packages).
  - (b) Referencing nuget.org EF 1.0.5 and Mongo 1.0.7 together resolves Domain 1.0.6. Mongo's chain then fails with `TypeLoadException: Could not load type 'Dsr.Architecture.Domain.Interfaces.IEntity`1'`, a binary break inside a patch release of Domain.
- **Published impact:** YES. **Covering:** FS-RELEASE-SAFETY (preflight detects CONFLICT). New: FS-REL-16-RELEASE-2-0, ADR-REL-012.

### REL-044: Caching provider selection and L1 are not wired
- **Evidence:** non-test. STATIC: code reading only; no executed repro exists in the repo.
- **Severity:** HIGH (advertised capability inert). **Status:** STATIC
- **Code:**
  - `Caching/DependencyInjection.cs:61` always registers Redis.
  - `ICacheService` is `RedisCacheService` for every `CacheProvider` (`:215,252,259-274`).
  - `IMultiLayerCache` (`:248`) is never resolved.
- README claims multi-layer L1+L2 (`Caching/README.md:9`, `README.md:115,144`). **Covering:** FS-REL-12-CACHING.

### REL-045: Resilience is inert or divergent across providers
- **Evidence:** non-test. STATIC: code reading only; no executed repro exists in the repo.
- **Severity:** MEDIUM. **Status:** STATIC (= UNIFICATION-002)
- **Code:**
  - `AddQueryResiliency` decorates `ISpecificationEvaluator` (`EF DependencyInjection.cs:275-290`), which the default `AutoCompiledSpecificationExecutor` never calls.
  - Mongo wraps every call in Polly (`MongoResiliencePolicy.cs:27-62`). Dapper has none.
- **Covering:** FS-REL-14-OPERATIONAL.

### REL-046: `default(Outcome<T>)` is a failure without errors
- **Evidence:** non-test. Observed only as `Failure(Errors=null)` inside the REL-022/023 repros; there is no dedicated `KnownDefect=REL-046` test.
- **Component:** Result (+ every caller that returns `default`). **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED as the observable `Failure(Errors=null)` in REL-022/023) + STATIC
- **Code:**
  - `Result/Outcome.cs:13-29`: a `readonly record struct`; `default` has `Errors == null`.
  - Produced by `CompositeResiliencePolicy.cs:66,78-82,102-115`, `FallbackPolicy.cs:58-62`, `CachedReadRepositoryDecorator.cs:325`.
- **Expected:** invariant I1 (IsSuccess xor IsFailure, with errors on failure). Code iterating `Errors` throws `NullReferenceException`.
- **Covering:** FS-CONF-D (OutcomeV2InvariantsTests I1, never written; that part is re-homed). New: FS-REL-15-FAILURE-VISIBILITY (WorkPackages.md).

### REL-047: Shared `HttpClient` overloads leak per-call headers into later calls
- **Evidence:** non-test. STATIC: code and metadata reading only; the planned repro is not written.
- **Component:** Utilities (`WebUtilities`). **Severity:** HIGH (security: cross-call credential/header leakage). **Status:** STATIC
- **Source:** finding of open PR #4 (`devin/*`, 2026-04-20), not fixed on `main`.
- **Code:** `Utilities/WebUtilities.cs:96` and `:132` (`ConectAsync<T>` / `ConectAsync` taking `HttpClient client`) call
  `client.DefaultRequestHeaders.Add(entry.Key, entry.Value)` for every per-call header (`:104`, `:138`); without headers they call
  `client.DefaultRequestHeaders.Accept.Clear()` (`:109`, `:143`). The obsolete sync wrappers `Conect(…, HttpClient client, …)`
  (`:195`, `:208`) delegate to them.
- **Effect:** the caller's (typically shared or `IHttpClientFactory`-owned) client keeps the headers. A later call made for another user or
  tenant sends the previous call's `Authorization`/API-key headers; repeating a call with the same header key throws or sends duplicate
  values; a call without headers silently strips the caller's configured `Accept`. `DefaultRequestHeaders` is also not safe to mutate
  while other requests are in flight on the same client.
- **Expected:** per-call headers go on that call's `HttpRequestMessage` only; the caller's client is never mutated.
- **Published impact:** LIKELY YES. The nuget.org `Dsr.Architecture.Utilities` 1.0.5 assembly contains four `ConectAsync` state machines
  and references `get_DefaultRequestHeaders` (metadata scan only, no execution).
- **Repro path:** a `KnownDefect=REL-047` test that sends two calls through one client to a local `HttpListener`/stub handler, the first
  with an `Authorization` header and the second without, and asserts the second request carries no `Authorization`.
- **Classification:** defect fix (§R.2), behavior only changes from wrong to correct; no signature change.
- **Covering:** none today. Proposed: **WP-18 FS-REL-18-UTILITIES-HTTP** (WorkPackages.md §2).

### REL-048: Base-address `ConectAsync` overloads create an `HttpClient` per call
- **Evidence:** non-test. STATIC: code and metadata reading only; the planned repro is not written.
- **Component:** Utilities (`WebUtilities`). **Severity:** MEDIUM (availability under load). **Status:** STATIC
- **Source:** finding of open PR #1 (2026-04-16), not on `main` (PR #1 marked the overloads `[Obsolete]`; `main` has no attribute on them).
- **Code:** `Utilities/WebUtilities.cs:22` and `:59` do `using var client = new HttpClient { BaseAddress = … }` per call (`:25`, `:61`);
  the obsolete sync `Conect(…, string baseAddress, …)` overloads (`:168`, `:181`) delegate to them.
- **Effect:** every call opens a new connection pool; sockets linger in `TIME_WAIT` after dispose, which exhausts ephemeral ports under
  sustained load, and DNS changes are only picked up because nothing is reused.
- **Expected:** a reused handler (for example one static `SocketsHttpHandler` with `PooledConnectionLifetime`), or a documented
  deprecation toward the `HttpClient` overloads.
- **Classification:** an internal shared handler is a defect fix (§R.2). Marking the overloads `[Obsolete]` or removing them is a
  contract change and needs an ADR plus a `DEPRECATIONS.md` entry (Cardinal Rule 5; §R.1 for 1.x → 2.0).
- **Published impact:** LIKELY YES (same 1.0.5 metadata scan as REL-047).
- **Covering:** proposed WP-18.

### REL-049: Exceptions written to `Console` or swallowed through `Debug.WriteLine`
- **Evidence:** non-test. STATIC: code and metadata reading only; no repro is written.
- **Component:** TryCatch, Utilities. **Severity:** MEDIUM (diagnosability, possible sensitive-data exposure, silent partial results).
  **Status:** STATIC
- **Source:** finding of open PR #1, not fixed on `main`. ResidualRisks.md §7 listed the TryCatch part as hygiene residue; it is now
  registered.
- **Code:**
  - `TryCatch/TryCatch.cs:42` (`Apply`) and `:102` (`Apply<T>`) call `Console.WriteLine(ex.ToString())` on every caught exception, before
    the handler runs. Full exception text (messages can contain connection strings, SQL or payload fragments) goes to stdout, bypassing
    `ILogger` and the redaction used elsewhere (`LoggingBehavior` → `sanitizer.Redact`).
  - `Utilities/Utilities.cs:284` (`CloneParseId<TIn,TOut>`, `:206`) and `:372` (`CloneParseId(Type, Type, object?)`, `:299`) catch every
    exception per property and only call `Debug.WriteLine(ex.Message)`, which is compiled out of Release builds. A failed property
    conversion is silently dropped and the caller gets a partially populated clone.
- **Expected:** no console output from library code; failures either surface (exception or `Outcome` failure) or go to an injected logger.
- **Published impact:** TryCatch 1.0.0: LIKELY YES (its assembly references `WriteLine`; metadata only). Utilities 1.0.5: UNKNOWN (its
  assembly references no `WriteLine`, so the swallow may differ).
- **Classification:** removing the console write is a defect fix. Making `CloneParseId` fail instead of returning a partial clone changes
  observable behavior beyond wrong → correct for callers that rely on best-effort cloning: treat it as a contract change (§R.2 "when
  unsure") unless the ADR for WP-18 decides otherwise.
- **Covering:** proposed WP-18 (TryCatch and Utilities parts). Note: EF and Dapper reference TryCatch 1.0.0 from NuGet (ResidualRisks.md §7).

### REL-050: EF grouped analytics binds the wrong `Enumerable` aggregation overloads
- **Evidence:** non-test. STATIC plus an executed reflection check in a scratch app outside the repo; no repo test exists.
- **Component:** EF provider, analytics (`IAnalyticsSpecification`, obsolete, removal V15). **Severity:** HIGH (grouped Max/Min cannot
  work; grouped Sum/Avg only work for `int` selectors; fails loudly, not silently). **Status:** STATIC, plus an EXECUTED reflection
  check outside the harness.
- **Source:** finding of open PR #3 (2026-04-20), not fixed on `main`.
- **Code:** `EntityFramework/CompiledQueries/Analytics/AnalyticsQueryBuilder.cs:34-35` (`GetEnumerableMethod`) takes
  `typeof(Enumerable).GetMethods().First(m => m.Name == name && m.GetParameters().Length == 2)`, cached at `:38-41`.
  `BuildAggregationWithSelector` (`:155-156`) calls `MakeGenericMethod(elementType)` and `Expression.Call(groupingParam, selector)`.
  Reached through `BuildGroupByQueryTyped` (`:63-75`, via `MethodInfo.Invoke`) and `BuildAggregationExpression` (`:128-131`).
  Scalar (non-grouped) aggregations use other code (`AutoCompiledSpecificationExecutor.cs:215-216`, `SpecificationEvaluator.cs:220-221`).
- **Executed check (scratch console app, .NET SDK 10.0.103, deleted afterwards):** the same selection and call shape, element type
  `Row(decimal Amount, int Qty)`:
  - `Sum` → `Int32 Sum[TSource](IEnumerable<TSource>, Func<TSource,Int32>)`: `Qty` OK; `Amount` → `ArgumentException`
    (`Func<Row,Decimal>` cannot be used for `Func<Row,Int32>`). `Average` behaves the same.
  - `Max` → `TSource Max[TSource](IEnumerable<TSource>, IComparer<TSource>)`: both selectors → `ArgumentException`
    (cannot be used for `IComparer<Row>`). `Min` behaves the same.
  - This proves the overload selection on the current runtime, not the end-to-end EF behavior (not run through a provider; the exception
    arrives wrapped in `TargetInvocationException` from `:75`). End-to-end reachability is masked by REL-001/REL-002.
- **Expected:** overloads bound by selector result type (and `Max/Min<TSource,TResult>(IEnumerable<TSource>, Func<TSource,TResult>)`).
- **Published impact:** UNKNOWN. EF 1.0.5 contains `AnalyticsQueryBuilder.BuildAggregationWithSelector` but with compiler-generated
  lambdas, so it is a different implementation.
- **Existing tests:** none for this builder; PR #2/#3 tests are not on `main`.
- **Covering:** none today. FS-REL-03-EF-QUERY lists analytics specifications as out of scope, so this is not WP-03. Proposed:
  **WP-19 FS-REL-19-EF-ANALYTICS** (WorkPackages.md §2), after WP-02 so the repro runs through real composition.

### REL-051: `MapConsumer` requires `IInboxStore` even when `UseInboxIdempotency` is false
- **Component:** Infrastructure.EDA (composition). **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED)
- **Evidence:** test. `tests/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Composition/EdaInboxCompositionReproTests.cs`
- **Severity reason:** a documented switch (`UseInboxIdempotency=false`) is ignored and a validated build of an ordinary bus with a mapped consumer
  fails (a wrong outcome on a primary composition path, not data loss; a consumer-supplied `IInboxStore` is a workaround). It does not reach CRITICAL
  because the validated build fails loudly and no data is lost.
- **Source:** found while writing the Kafka Contract control in FS-REL-01a-QUARANTINE (remediation 1, 2026-11-30).
- **Code:** `EdaBuilder.cs:139` always registers `InboxIdempotencyMiddleware` (scoped) for every mapped consumer. Its constructor requires `IInboxStore`,
  and the framework ships none.
- **Repro:** `Eda_MapConsumer_WithInboxIdempotencyDisabled_BuildsUnderValidation` (`KnownDefect=REL-051`): `AddEfOutboxStore`, `AddEda` with
  `MapConsumer` and `UseInboxIdempotency=false`, Kafka transport, public extensions only, `ValidateOnBuild=true` and `ValidateScopes=true`.
- **Expected:** the container builds; with `UseInboxIdempotency=false` no inbox store is required.
- **Observed:** `BuildServiceProvider` throws "Unable to resolve service for type '…IInboxStore' while attempting to activate
  '…InboxIdempotencyMiddleware'" although `UseInboxIdempotency=false`.
- **Covering:** WP-02d (FS-REL-02d-EDA; split from WP-02 on 2026-12-01), L1 defect fix under CLAUDE.md §R.2 (classified 2026-12-01). Code evidence: the
  middleware is `internal sealed class InboxIdempotencyMiddleware(IInboxStore)` (`Pipeline/Middleware/InboxIdempotencyMiddleware.cs:17`),
  registered by `Services.TryAddScoped<InboxIdempotencyMiddleware>()` (`EdaBuilder.cs:139`) and resolved only when
  `UseInboxIdempotency` is on (`ConsumerPipelineFactory.cs:88-91`, shape at `:118`). The documented contract already says the store
  is required only when the option is on: `EdaCompositionValidator` R3 (`EdaCompositionValidator.cs:35`, check at `:85`) and its error
  text tells consumers to "disable the middleware via b.ConfigureConsumerPipeline(o => o.UseInboxIdempotency = false)" (`:91`).
  The fix (make the internal registration not require `IInboxStore` when the option is off, e.g. a factory registration or
  registration after the options are final, since `ConfigureConsumerPipeline` may run after `MapConsumer`) changes no public
  signature, no public registration extension and no documented behavior: the only observable change is wrong (validated build
  fails with the option off) to correct (it builds). With the option on and no store, the build still fails. Not WP-11: ADR-REL-002
  changes the `IInboxStore` contract (state machine, reference store), which this defect does not need; waiting for WP-11 (after
  WP-09) would leave every validated consumer build blocked. Not ADR-covered: no contract change. Not in a published package.

### REL-052: `AddValidationMode` with the flag on cannot compose with `AddDbContext`-based registration
- **Component:** Persistence.EntityFramework (composition). **Severity:** HIGH. **Status:** FIXED by construction in `AddEfPersistence` (FS-REL-02a-PERSISTENCE, PR #35 (abde87c)). The 1.0.5 path is obsolete-as-error.
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/EfPersistenceCompositionTests.cs` (required, no `KnownDefect`).
- **Title:** `AddValidationMode` with the flag on cannot compose with `AddDbContext`-based registration (scoped options vs singleton factory); pre-existing in 1.0.5.
- **Source:** found in FS-REL-02a-PERSISTENCE (Stage 3 step 3). Maintainer decision 2026-12-01 (fix in 02a, `AddValidationMode` unchanged).
- **Code:** `AddValidationMode` -> `AddDbContextFactory<TContext>()` (singleton factory) versus the scoped `DbContextOptions<TContext>` that `AddDbContext` registers by default.
- **Evidence (EXECUTED 2026-12-01):** in this run, `EF_AuxiliaryExtension_WithAddEfPersistence_HostStartsStopsAndDisposes(validation-mode-on, auxiliaryFirst: True/False)` failed with "Cannot resolve scoped service IEnumerable<IDbContextOptionsConfiguration<...>> from root provider", and `EF_AuxiliaryExtension_WithAddEfPersistence_PassesValidateOnBuildAndValidateScopes(validation-mode-on, auxiliaryFirst: False)` failed with "Cannot consume scoped service DbContextOptions<...> from singleton IDbContextFactory<...>".
- **Fix:** `AddEfPersistence` registers the context with `AddDbContext<TContext>(options, contextLifetime: Scoped, optionsLifetime: Singleton)`, so `DbContextOptions<TContext>` is singleton whichever of `AddEfPersistence` / `AddValidationMode` (flag on) registers first. `AddValidationMode` is unchanged (a scoped `IDbContextFactory` would be a contract change for consumers that inject the factory into singletons). The options action runs once and must not depend on scoped services (EF README and release notes).
- **Tests:** the three validation-mode-on tests above (both orders where applicable, ValidateOnBuild + ValidateScopes, real host start/stop; no assertion change), and `EF_AddEfPersistence_RegistersSingletonOptionsAndScopedContext` (singleton options descriptor, scoped context).
- **Published impact:** LIKELY YES for EF 1.0.5 (`AddValidationMode` with the flag on plus `AddDbContext`); not executed against the published package.
- **Covering:** FS-REL-02a-PERSISTENCE.

### REL-F01: EF.Tests did not compile (`Ignore<DomainError>` vs `Ignore<Error>`)
- **Status:** FIXED (EXECUTED: the project builds; 108/108 pass). Fixed in the PR #5 follow-up (dead line removed).
