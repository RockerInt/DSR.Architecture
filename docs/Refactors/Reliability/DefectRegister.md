# Defect Register: Reliability Recovery

Commit for every entry: `267a56b`. Harness root: `../dsr-reliability-harness/` (abbreviated `H/`; local git repository, no remote; snapshot commits `b7cd399` (2026-11-30, `Harness.PublishedMongo`) and `82ba444` (2026-11-30, `Harness.PublishedApplication`)).

Exception: REL-053 … REL-073 (deep review 2026-12, registered by maintainer decision D1 on 2026-12-02, see
`docs/Reviews/2026-12-DeepReview/DECISIONS.md`) were executed at commit `7ae88d4` against packages packed from that commit,
in `../dsr-deep-review-scratch/` (abbreviated `S/`; a plain folder outside the repo, not a git repository). Every CRITICAL and HIGH one was
confirmed by an independent adversarial verifier (`docs/Reviews/2026-12-DeepReview/annex/area-reports/XCHK-A.md`, `XCHK-B.md`).

FS-REL-01c-QUARANTINE-REVIEW imported those repros (and the REPRODUCES parts of REL-047 and REL-049) as quarantined tests with `KnownDefect` traits.
Evidence anchor: the harness snapshot is the local git repository `../dsr-deep-review-harness/` at commit `8149ea4`, a 1:1 snapshot of the scratch
verify tree plus the feed packed from `7ae88d4`. The ported tests were run against `main` at `352cda4`, where every quarantined test fails and every
control passes. Workarounds in the tests cite existing entries only (REL-001, REL-036, REL-037, REL-042, REL-051); nothing new was registered.
Not ported: REL-068 (STATIC, nothing to run) and REL-073 (packaging; see its entry; fixed later by FS-DR-04).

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

**Machine-read headers.** The summary table is read by header name, not by position, by
`.github/scripts/assert-known-defects.sh` (ID, Status, Evidence) and by `.github/scripts/release/release.py`
(ID, Severity, Status, Affected packages). Do not rename or remove those headers, and keep every row at the header's column count. Package ids in the
Affected packages cells are plain text (no backticks).

**Affected packages** (summary column):
- Comma-separated exact NuGet `<PackageId>` values of the `src/` packages that carry or are exposed to the defect, or `none` for a repo-only or
  process entry. An unknown id or an empty cell is a tool error.
- Attribution is conservative: it lists every package named in the entry's `**Component:**` line or body. Over-blocking a package on a mixed
  entry is the safe direction. For example, REL-001 lists all three persistence providers although only the Mongo outbox path still reproduces.
- The `**Component:**` line of an entry uses short names (`EF`, `Persistence.Mongo`, `Infrastructure.EDA`) and must name the same set of
  packages as this column.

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

| ID | Component | Severity | Status | Evidence | Published impact | Affected packages |
|---|---|---|---|---|---|---|
| REL-001 | Composition: open-generic arity (EF/Mongo/Dapper) | CRITICAL | PARTIAL: FIXED for the EF/Mongo/Dapper builders (FS-REL-02a-PERSISTENCE, PR #35 (abde87c)); still REPRODUCES on `AddMongoPersistenceWithOutbox` until FS-REL-02d | test | YES (EF 1.0.5 EXECUTED); Mongo 1.0.7 NO (EXECUTED 2026-11-30: API absent, see entry); Dapper NO (unpublished) | Dsr.Architecture.Infrastructure.Persistence.Dapper, Dsr.Architecture.Infrastructure.Persistence.EntityFramework, Dsr.Architecture.Infrastructure.Persistence.Mongo |
| REL-002 | EF default read path: sync query, result discarded, failure | CRITICAL | REPRODUCES | test | YES (EF 1.0.5: failure with 0 errors) | Dsr.Architecture.Infrastructure.Persistence.EntityFramework |
| REL-003 | EF non-string literals fail at any complexity | CRITICAL | REPRODUCES | test | YES (masked: 1.0.5 fails every spec) | Dsr.Architecture.Infrastructure.Persistence.EntityFramework |
| REL-004 | Captured variables (EF value baking; Dapper closures) | HIGH | REPRODUCES (Dapper) / CANNOT RUN (EF) | test | EF UNKNOWN; Dapper NO (unpublished) | Dsr.Architecture.Infrastructure.Persistence.Dapper, Dsr.Architecture.Infrastructure.Persistence.EntityFramework |
| REL-005 | EF compiled-query/plan key collisions | HIGH | STATIC | non-test | UNKNOWN | Dsr.Architecture.Infrastructure.Persistence.EntityFramework |
| REL-006 | EF vs Dapper vs Mongo semantic divergence (ordering, RemoveAsync(spec)) | HIGH | REPRODUCES | test | EF UNKNOWN; Dapper NO | Dsr.Architecture.Infrastructure.Persistence.Dapper, Dsr.Architecture.Infrastructure.Persistence.EntityFramework, Dsr.Architecture.Infrastructure.Persistence.Mongo |
| REL-007 | Null criteria → unrestricted delete (Dapper, Mongo) | CRITICAL | REPRODUCES | test | Dapper NO (unpublished); Mongo 1.0.7 NO (EXECUTED 2026-11-30, see entry) | Dsr.Architecture.Infrastructure.Persistence.Dapper, Dsr.Architecture.Infrastructure.Persistence.Mongo |
| REL-008 | Unique violation on PostgreSQL → unknown/Critical (EF, Dapper) | HIGH | REPRODUCES | test | EF UNKNOWN; Dapper NO | Dsr.Architecture.Infrastructure.Persistence.Dapper, Dsr.Architecture.Infrastructure.Persistence.EntityFramework |
| REL-009 | Connection failures never transient (EF, Dapper; SQL Server, PostgreSQL) | HIGH | REPRODUCES | test | EF UNKNOWN; Dapper NO | Dsr.Architecture.Infrastructure.Persistence.Dapper, Dsr.Architecture.Infrastructure.Persistence.EntityFramework |
| REL-010 | `AddCompiledQueriesPersistence` fails ValidateOnBuild | HIGH | FIXED (FS-REL-02a-PERSISTENCE, PR #35 (abde87c)) | test | UNKNOWN | Dsr.Architecture.Infrastructure.Persistence.EntityFramework |
| REL-011 | EF canary projected list returns ≤ 1 element | MEDIUM | STATIC (CANNOT RUN, masked by REL-002) | test | UNKNOWN | Dsr.Architecture.Infrastructure.Persistence.EntityFramework |
| REL-012 | Dapper `AddAsync` persists then returns failure | CRITICAL | REPRODUCES | test | NO (unpublished) | Dsr.Architecture.Infrastructure.Persistence.Dapper |
| REL-013 | Dapper discards client-assigned ids; identity read-back broken | HIGH | REPRODUCES | test | NO | Dsr.Architecture.Infrastructure.Persistence.Dapper |
| REL-014 | Dapper `UpdateAsync` never succeeds | CRITICAL | REPRODUCES | test | NO | Dsr.Architecture.Infrastructure.Persistence.Dapper |
| REL-015 | Dapper criteria translation (`!x.Flag`, bare bool, `!= null`) | CRITICAL | REPRODUCES | test | NO | Dsr.Architecture.Infrastructure.Persistence.Dapper |
| REL-016 | Dapper `CountAsync` rejects ordinary specs | MEDIUM | REPRODUCES | test | NO | Dsr.Architecture.Infrastructure.Persistence.Dapper |
| REL-017 | Mongo `SaveChangesAsync` does not commit (UNIFICATION-001) | CRITICAL | REPRODUCES | test | UNKNOWN | Dsr.Architecture.Infrastructure.Persistence.Mongo |
| REL-018 | Mongo supports only ObjectId keys; exception escapes the repository | HIGH | REPRODUCES | test | UNKNOWN | Dsr.Architecture.Infrastructure.Persistence.Mongo |
| REL-019 | Cache key ignores criteria values: cross-query data leak | CRITICAL | REPRODUCES | test | NO (unpublished) | Dsr.Architecture.Infrastructure.Caching |
| REL-020 | Cached Count/Any/Scalar answered without a source | CRITICAL | REPRODUCES | test | NO | Dsr.Architecture.Infrastructure.Caching |
| REL-021 | No miss coalescing (stampede) | MEDIUM | REPRODUCES | test | NO | Dsr.Architecture.Infrastructure.Caching |
| REL-022 | AggregateRoot not cacheable; shared breaker disables all caching | CRITICAL | REPRODUCES | test | NO | Dsr.Architecture.Domain, Dsr.Architecture.Infrastructure.Caching, Dsr.Architecture.Result |
| REL-023 | Redis down: fail-closed, no source fallback, slow recovery | HIGH | REPRODUCES | test | NO | Dsr.Architecture.Infrastructure.Caching |
| REL-024 | Pattern invalidation does not cross instances; version divergence | HIGH | REPRODUCES | test | NO | Dsr.Architecture.Infrastructure.Caching |
| REL-025 | Kafka: every framework message kills the consume loop silently | CRITICAL | REPRODUCES | test | NO (unpublished) | Dsr.Architecture.Infrastructure.EDA.Providers.Kafka |
| REL-026 | Kafka: keyless messages pinned to one partition | MEDIUM | REPRODUCES | test | NO | Dsr.Architecture.Infrastructure.EDA.Providers.Kafka |
| REL-027 | EF Outbox: concurrent dispatchers double-publish (PostgreSQL) | HIGH | REPRODUCES (PG); SQL Server not reproduced under the tested load, not asserted (no test) | test | NO (unpublished) | Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework |
| REL-028 | Outbox dead-letters after ~8 s of broker outage | HIGH | REPRODUCES | test | NO | Dsr.Architecture.Infrastructure.EDA, Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework |
| REL-029 | Inbox records "processed" before the handler succeeds | CRITICAL | REPRODUCES | test | NO | Dsr.Architecture.Infrastructure.EDA, Dsr.Architecture.Infrastructure.EDA.Abstractions |
| REL-030 | InMemory transport drops Retry/DeadLetter dispositions | MEDIUM | REPRODUCES | test | NO | Dsr.Architecture.Infrastructure.EDA.InMemory |
| REL-031 | NATS host cannot start (unresolvable `ConsumerDelegate`) | CRITICAL | REPRODUCES | test | NO (unpublished) | Dsr.Architecture.Infrastructure.EDA.Providers.NATS |
| REL-032 | Kafka: offset advances past a failed message when the DLQ is unreachable | HIGH | CANNOT RUN (masked by REL-025); STATIC | non-test | NO | Dsr.Architecture.Infrastructure.EDA.Providers.Kafka |
| REL-033 | Kafka: unbounded Retry/Seek; pre-disposition failures skip messages | HIGH | STATIC | non-test | NO | Dsr.Architecture.Infrastructure.EDA.Providers.Kafka |
| REL-034 | NATS/Kafka hosted loops: unobserved tasks, null loggers, no health signal | HIGH | STATIC | non-test | NO | Dsr.Architecture.Infrastructure.EDA, Dsr.Architecture.Infrastructure.EDA.Providers.Kafka, Dsr.Architecture.Infrastructure.EDA.Providers.NATS |
| REL-035 | OutboxDispatcher: swallow-and-loop, discarded mark outcomes, poisoned rows re-leased forever | MEDIUM | STATIC | non-test | NO | Dsr.Architecture.Infrastructure.EDA, Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework, Dsr.Architecture.Infrastructure.Persistence.Mongo |
| REL-036 | EDA composition traps (`IEventContextAccessor` missing, outbox order, opaque Kafka validation, bus name) | MEDIUM | REPRODUCES (EXECUTED) | test | NO | Dsr.Architecture.Infrastructure.EDA, Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework, Dsr.Architecture.Infrastructure.EDA.Providers.Kafka, Dsr.Architecture.Infrastructure.Persistence.Mongo |
| REL-037 | Application pipeline unresolvable through framework registrations | HIGH | REPRODUCES (EXECUTED, registration-level; evidence now through the 02a builders, still failing: no builder forwards `ITransactionalUnitOfWork`) | test | UNKNOWN (Application 1.0.5 EXECUTED 2026-11-30: different contract, `TransactionBehavior` runs and commits with a consumer `IUnitOfWork`; whether a published provider registers it was not checked; see entry) | Dsr.Architecture.Application, Dsr.Architecture.Infrastructure.EDA, Dsr.Architecture.Infrastructure.Persistence.Dapper, Dsr.Architecture.Infrastructure.Persistence.EntityFramework, Dsr.Architecture.Infrastructure.Persistence.Mongo |
| REL-038 | `AddCachedReadRepository` incompatible with provider registrations | HIGH | REPRODUCES over `AddMongoPersistenceWithOutbox` (quarantined) until FS-REL-02d; no longer reproduces over the 02a builders (partial close, not FIXED) | test | NO | Dsr.Architecture.Infrastructure.Caching, Dsr.Architecture.Infrastructure.Persistence.Dapper, Dsr.Architecture.Infrastructure.Persistence.EntityFramework, Dsr.Architecture.Infrastructure.Persistence.Mongo |
| REL-039 | Cache decorator caches inner failures as successes | HIGH | STATIC | non-test | NO | Dsr.Architecture.Infrastructure.Caching |
| REL-040 | Synchronous I/O in async paths (Dapper, EF analytics, validation) | MEDIUM | STATIC (EF read: see REL-002, EXECUTED) | non-test | UNKNOWN | Dsr.Architecture.Infrastructure.Persistence.Dapper, Dsr.Architecture.Infrastructure.Persistence.EntityFramework |
| REL-041 | EF `IDbContextAccessor` never registered; ambiguous repository ctors | HIGH | FIXED (FS-REL-02a-PERSISTENCE, PR #35 (abde87c)): registration parts fixed, constructor part FIXED by construction; the atomicity claim moves to ADR-REL-007 | test | UNKNOWN | Dsr.Architecture.Infrastructure.Persistence.EntityFramework |
| REL-042 | Mongo outbox composition: captive `IndexInitializer`, missing `IOutboxMessageHandler`, silent index failure | HIGH | REPRODUCES (EXECUTED, registration-level; container level masked by REL-001) | test | UNKNOWN | Dsr.Architecture.Infrastructure.Persistence.Mongo |
| REL-043 | Packaging: same-version/different-content packages; Domain 1.0.6 binary break | HIGH | REPRODUCES | non-test | YES | Dsr.Architecture.Domain, Dsr.Architecture.Infrastructure.Persistence.EntityFramework, Dsr.Architecture.Infrastructure.Persistence.Mongo, Dsr.Architecture.Infrastructure.Provider, Dsr.Architecture.Result, Dsr.Architecture.TryCatch, Dsr.Architecture.Utilities |
| REL-044 | Caching provider options ignored (Memory/MultiLayer always Redis; L1 unwired) | HIGH | STATIC | non-test | NO | Dsr.Architecture.Infrastructure.Caching |
| REL-045 | EF circuit breaker inert on default path; provider resilience divergence (UNIFICATION-002) | MEDIUM | STATIC | non-test | UNKNOWN | Dsr.Architecture.Infrastructure.Persistence.Dapper, Dsr.Architecture.Infrastructure.Persistence.EntityFramework, Dsr.Architecture.Infrastructure.Persistence.Mongo |
| REL-046 | `default(Outcome<T>)` is a failure with `Errors == null` | HIGH | REPRODUCES (via REL-022/023) | non-test | NO (Result unpublished) | Dsr.Architecture.Infrastructure.Caching, Dsr.Architecture.Result |
| REL-047 | Utilities `ConectAsync(…, HttpClient client, …)` writes per-call headers into the caller's shared client (header leakage, security) | HIGH | REPRODUCES (EXECUTED, `S/`, 2026-12-02) | test | LIKELY YES (Utilities 1.0.5, metadata only) | Dsr.Architecture.Utilities |
| REL-048 | Utilities `ConectAsync(…, baseAddress, …)` creates and disposes an `HttpClient` per call | MEDIUM | STATIC | non-test | LIKELY YES (Utilities 1.0.5, metadata only) | Dsr.Architecture.Utilities |
| REL-049 | Exceptions written to `Console` (TryCatch) or swallowed via `Debug.WriteLine` (Utilities `CloneParseId`) | MEDIUM | REPRODUCES (TryCatch part, EXECUTED, `S/`) / STATIC (Utilities) | test | TryCatch 1.0.0 LIKELY YES; Utilities UNKNOWN | Dsr.Architecture.TryCatch, Dsr.Architecture.Utilities |
| REL-050 | EF grouped analytics picks the `Enumerable` Sum/Average/Max/Min overload by parameter count | HIGH | STATIC (+ EXECUTED reflection check, outside the harness) | non-test | UNKNOWN (EF 1.0.5 has a different implementation) | Dsr.Architecture.Infrastructure.Persistence.EntityFramework |
| REL-051 | EDA composition: `InboxIdempotencyMiddleware` requires `IInboxStore` even with `UseInboxIdempotency=false` | HIGH | REPRODUCES (EXECUTED) | test | NO (unpublished) | Dsr.Architecture.Infrastructure.EDA |
| REL-052 | `AddValidationMode` with the flag on cannot compose with `AddDbContext`-based registration (scoped options vs singleton factory); pre-existing in 1.0.5 | HIGH | FIXED by construction in `AddEfPersistence` (FS-REL-02a-PERSISTENCE, PR #35 (abde87c)) | test | LIKELY YES (EF 1.0.5, not executed against the package; that registration path is now obsolete-as-error) | Dsr.Architecture.Infrastructure.Persistence.EntityFramework |
| REL-053 | Result: failed `Outcome` deserializes as success | CRITICAL | REPRODUCES (EXECUTED, `S/`) | test | NO (Result unpublished) | Dsr.Architecture.Result |
| REL-054 | Application: idempotency keys not scoped by request type | CRITICAL | REPRODUCES (EXECUTED, `S/`) | test | UNKNOWN | Dsr.Architecture.Application |
| REL-055 | Provider `Client`: Success with empty DTO for camelCase JSON; bare `Exception` with body | CRITICAL | REPRODUCES (EXECUTED, `S/`) | test | NO (nuget.org 1.0.4 binds; repo re-packs 1.0.4 with the regression) | Dsr.Architecture.Infrastructure.Provider, Dsr.Architecture.Utilities |
| REL-056 | EF multi-context UoW commits a subset and reports success, or always fails | CRITICAL | REPRODUCES (EXECUTED, `S/`) | test | UNKNOWN | Dsr.Architecture.Infrastructure.Persistence.EntityFramework |
| REL-057 | EF UoW with `IDbContextFactory` registered: outbox row lost | CRITICAL | REPRODUCES (EXECUTED, `S/`) | test | UNKNOWN | Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework, Dsr.Architecture.Infrastructure.Persistence.EntityFramework |
| REL-058 | Every command under `TransactionBehavior` over EF fails | HIGH | REPRODUCES (EXECUTED, `S/`) | test | NO | Dsr.Architecture.Application, Dsr.Architecture.Infrastructure.Persistence.EntityFramework |
| REL-059 | Idempotency stores and replays failures | HIGH | REPRODUCES (EXECUTED, `S/`) | test | UNKNOWN | Dsr.Architecture.Application |
| REL-060 | Exception text reaches `ProblemDetails.detail` (security) | HIGH | REPRODUCES (EXECUTED, `S/`) | test | UNKNOWN | Dsr.Architecture.Api, Dsr.Architecture.Application |
| REL-061 | Failing `PagedOutcome<T>` query throws out of `Send` | HIGH | REPRODUCES (EXECUTED, `S/`) | test | UNKNOWN | Dsr.Architecture.Application, Dsr.Architecture.Result |
| REL-062 | `ApplicationPipelineOptions.Use*` flags inert | HIGH | REPRODUCES (EXECUTED, `S/`) | test | UNKNOWN | Dsr.Architecture.Application |
| REL-063 | In-flight idempotency duplicate → Critical | HIGH | REPRODUCES (EXECUTED, `S/`) | test | UNKNOWN | Dsr.Architecture.Application, Dsr.Architecture.Infrastructure.EDA |
| REL-064 | `TransactionBehavior` maps every handler exception to Critical | HIGH | REPRODUCES (EXECUTED, `S/`) | test | UNKNOWN | Dsr.Architecture.Application |
| REL-065 | `Specification.And`/`Or` lose shape; `Or` with "all" narrows | HIGH | REPRODUCES (EXECUTED, `S/`) | test | YES (1.0.5, EXECUTED) | Dsr.Architecture.Domain.Specifications |
| REL-066 | DSR0007 rejects valid consumer dispatchers | HIGH | REPRODUCES (EXECUTED, `S/`) | test | UNKNOWN | Dsr.Architecture.Analyzers |
| REL-067 | TryCatch `Catch(Task)`/`Finally(Task)` run on success / concurrently | HIGH | REPRODUCES (EXECUTED, `S/`) | test | LIKELY YES (1.0.0, metadata) | Dsr.Architecture.TryCatch |
| REL-068 | EventSourcing contracts unimplementable against `AggregateRoot<TId>` | HIGH | STATIC | non-test | UNKNOWN | Dsr.Architecture.Domain, Dsr.Architecture.EventSourcing |
| REL-069 | EF compiled-query shape keys collide (include, paging, order, projection, cardinality) | HIGH | REPRODUCES (EXECUTED at key level, `S/`) | test | UNKNOWN | Dsr.Architecture.Infrastructure.Persistence.EntityFramework |
| REL-070 | Mongo outbox claim without lease: crash strands messages | HIGH | REPRODUCES (EXECUTED, `S/`) | test | UNKNOWN | Dsr.Architecture.Infrastructure.Persistence.Mongo |
| REL-071 | `[Obsolete]` analytics replacements fail on Mongo and Dapper | HIGH | REPRODUCES (EXECUTED, `S/`) | test | UNKNOWN | Dsr.Architecture.Infrastructure.Persistence.Dapper, Dsr.Architecture.Infrastructure.Persistence.Mongo |
| REL-072 | `PublishOptions.ScheduledAtUtc` ignored, `TimeToLive` unenforced | HIGH | REPRODUCES (EXECUTED, `S/`) | test | NO (unpublished) | Dsr.Architecture.Infrastructure.EDA, Dsr.Architecture.Infrastructure.EDA.Abstractions |
| REL-073 | Application 2.0.0 alone fails restore (NU1605) | HIGH | FIXED (EXECUTED; FS-DR-04, PR #42, commit 6344556) | non-test | UNKNOWN | Dsr.Architecture.Application |

Totals: 73 defects (REL-001 to REL-073) plus one FIXED seed (REL-F01). REL-047 … REL-050 were added after Phase A from the
open external PRs #1, #3 and #4 (findings not yet on `main`; see their entries). REL-051 was found in FS-REL-01a-QUARANTINE (Stage 3, 2026-11-30). REL-052 was found in FS-REL-02a-PERSISTENCE (Stage 3 step 3, EXECUTED 2026-12-01). REL-053 … REL-073 come from the deep review 2026-12 (CRITICAL and HIGH candidates, decision D1, 2026-12-02).

- By severity: 19 CRITICAL, 43 HIGH, 11 MEDIUM, 0 LOW.
- REPRODUCES (fully or partly): 56 (35 before D1: +20 new entries, +REL-047 now EXECUTED, +REL-049 TryCatch part EXECUTED; REL-001 and REL-038 are partial closes and still count, on the Mongo outbox path).
- FIXED: 4 (REL-010, REL-041, REL-052, REL-073), plus the seed REL-F01.
- STATIC only: 12 (REL-068 added; REL-047 and REL-049 left). REL-050 also has an executed reflection check, not a harness repro. REL-041 and REL-042 also have STATIC parts, counted under REPRODUCES.
- CANNOT RUN: 1 (REL-032).
- By evidence: 58 test (REL-010, REL-041 and REL-052 have required, non-quarantined tests; 21 of them, REL-047, REL-049, REL-053 … REL-067 and REL-069 … REL-072, were imported by FS-REL-01c), 15 non-test (REL-068 and REL-073 among them, not ported; REL-073 is FIXED by FS-DR-04 with a non-test check, `.github/scripts/consumer-restore.py`; the others are STATIC or packaging entries older than FS-REL-01c).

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
- **Update 2026-12-02 (deep review, decision D1):** scope widened. `SpecificationFingerprintShapeKeyGenerator.cs:42-95` also collides on Include targets, Paging values, OrderBy member/direction, projection result type and Cardinality, EXECUTED at key level (XCHK-B B7). Registered separately as REL-069; FS-REL-03 covers both.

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
- **Update 2026-12-02 (deep review, decision D1):** root cause confirmed in a consumer setting: `KafkaMessageMapper.ParseUtc` (`KafkaMessageMapper.cs:260-263`, called at `:217,220,223` for `OccurredAtUtc`/`EnqueuedAtUtc`/`ExpiresAtUtc`) passes `RoundtripKind | AssumeUniversal`, which throws `ArgumentException` on every framework-produced message (R7 experiment E2 transcript, EXECUTED).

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
- **Component:** Infrastructure.EDA, Infrastructure.EDA.Abstractions (pipeline). **Severity:** CRITICAL (message loss on retry). **Status:** REPRODUCES (EXECUTED + STATIC)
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
- **Update 2026-12-02 (deep review, decision D1):**
  - Correction: an `IIdempotencyStore` implementation does exist, `OutcomeIdempotencyStore` in Infrastructure.EDA (`Idempotency/OutcomeIdempotencyStore.cs:15`), but nothing registers it for the Application pipeline (XCHK-A).
  - Line citation: the catch-all is at `TransactionBehavior.cs:77-93` (not `:86-97`).
  - Bullet 3 is widened by REL-064: every handler exception, not only persistence errors, becomes Critical.
  - The container-level failure of `.AddTransactions()` over EF is REL-058.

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
- **Update 2026-12-02 (deep review, decision D1):** the atomicity part had no owner: ADR-REL-007 never mentions multi-context (STATIC). REL-056 and REL-058 are its executed repros (XCHK-A A10). Decision D7 moves it from ADR-REL-007 to ADR-REL-022 (Proposed): multi-context transactions are rejected at composition for 2.0.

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
- **Component:** release (Persistence.EntityFramework, Persistence.Mongo, Domain, Result, Infrastructure.Provider, Utilities, TryCatch). **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED)
- **Observed:**
  - (a) `~/.nuget/packages` holds a locally packed `Persistence.EntityFramework 1.0.5` that depends on `Dsr.Architecture.Result 1.0.0`, which is absent from nuget.org. The nuget.org 1.0.5 does not depend on it. This is the preflight CONFLICT class (7 packages).
  - (b) Referencing nuget.org EF 1.0.5 and Mongo 1.0.7 together resolves Domain 1.0.6. Mongo's chain then fails with `TypeLoadException: Could not load type 'Dsr.Architecture.Domain.Interfaces.IEntity`1'`, a binary break inside a patch release of Domain.
- **Published impact:** YES. **Covering:** FS-RELEASE-SAFETY (preflight detects CONFLICT). New: FS-REL-16-RELEASE-2-0, ADR-REL-012.
- **Update 2026-12-02 (deep review, decision D1):** three more same-version/different-content pairs against nuget.org: Provider 1.0.4, Utilities 1.0.5 and TryCatch 1.0.0 (CAND-219, XCHK-B B1/B8, EXECUTED). The repo's Provider 1.0.4 carries the REL-055 regression.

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
- **Component:** Result, Infrastructure.Caching (+ every caller that returns `default`). **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED as the observable `Failure(Errors=null)` in REL-022/023) + STATIC
- **Code:**
  - `Result/Outcome.cs:13-29`: a `readonly record struct`; `default` has `Errors == null`.
  - Produced by `CompositeResiliencePolicy.cs:66,78-82,102-115`, `FallbackPolicy.cs:58-62`, `CachedReadRepositoryDecorator.cs:325`.
- **Expected:** invariant I1 (IsSuccess xor IsFailure, with errors on failure). Code iterating `Errors` throws `NullReferenceException`.
- **Covering:** FS-CONF-D (OutcomeV2InvariantsTests I1, never written; that part is re-homed). New: FS-REL-15-FAILURE-VISIBILITY (WorkPackages.md).
- **Update 2026-12-02 (deep review, decision D1):** two more cases, EXECUTED outside the repo (XCHK-A A2): `new Outcome<T>()`, `new Outcome()` and `new PagedOutcome<T>()` are successes (CAND-118; also the root cause of REL-053); `Map`/`Combine`/`GetValueOrThrow` crash on `default(Outcome<T>)` (CAND-114). ADR-REL-016 (D2, Proposed) removes the public parameterless constructors.

### REL-047: Shared `HttpClient` overloads leak per-call headers into later calls
- **Evidence:** test. `tests/Dsr.Architecture.Conformance.Core.Tests/Utilities/WebUtilitiesHeaderReproTests.cs` (3 quarantined tests). Asserts the Expected line: after two `ConectAsync` calls through one shared `HttpClient`, the second request carries no `Authorization` and the caller's `DefaultRequestHeaders` are unchanged. Original execution (non-repo, now a provenance note): STATIC: code and metadata reading only; the planned repro is not written.
- **Component:** Utilities (`WebUtilities`). **Severity:** HIGH (security: cross-call credential/header leakage). **Status:** REPRODUCES (EXECUTED outside the repo, 2026-12-02 update below); was STATIC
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
- **Update 2026-12-02 (deep review, decision D1):** EXECUTED at commit `7ae88d4` (`S/verify/R2-infra/core`): a second call on a shared client fails with `FormatException` on `Authorization`. Evidence is now test: FS-REL-01c imported the repro.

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
- **Evidence:** test. `tests/Dsr.Architecture.Conformance.Core.Tests/TryCatch/TryCatchReproTests.cs` (2 quarantined tests, TryCatch part only: `Apply` writes nothing to `Console.Out`). The Utilities part (`CloneParseId`) stays STATIC and is not ported. Original execution (non-repo, now a provenance note): STATIC: code and metadata reading only; no repro is written.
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
- **Update 2026-12-02 (deep review, decision D1):** the TryCatch Console part is EXECUTED at commit `7ae88d4` (`S/verify/R2-infra/core`: 329 bytes written to stdout). The Utilities part stays STATIC. Status: REPRODUCES (TryCatch part) / STATIC (Utilities part).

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

### REL-053: A failed `Outcome` deserializes as success
- **Evidence:** test. `tests/Dsr.Architecture.Conformance.Core.Tests/Result/OutcomeSerializationReproTests.cs` (1 quarantined test). Asserts a lossless System.Text.Json round-trip of a failed `Outcome<T>` or a loud failure, and rejects only a silent success. Original execution (non-repo, now a provenance note): Executed outside the repo at commit `7ae88d4`: `S/verify/XCHK-A/Xchk` (`dotnet run -- a1`), originally `S/verify/R2-app/AppRepro`. Import into the quarantine: FS-REL-01c.
- **Component:** Result. **Severity:** CRITICAL. **Status:** REPRODUCES (EXECUTED; cross-check XCHK-A A1 CONFIRMED)
- **Source:** deep review 2026-12, CAND-101 (`docs/Reviews/2026-12-DeepReview/02-Defect-Candidates.md`). Registered by maintainer decision D1 (2026-12-02).
- **Code:** `Result/Outcome.cs:19-47`, `Outcome.NonGeneric.cs`, `PagedOutcome.cs`: a public parameterless constructor (success) plus `[JsonInclude]` get-only properties. `OutcomeJsonSerializerContext.cs` (source-generated).
- **Observed:** a failed `Outcome<T>` serialized with System.Text.Json and read back is `IsSuccess=True`, `Errors=[]`. The shipped `OutcomeJsonSerializerContext` throws on every Outcome deserialization ("…annotated with JsonIncludeAttribute but is not visible to the source generator").
- **Expected:** a lossless round-trip, or a loud failure.
- **Published impact:** NO (Result unpublished).
- **Covering:** none today. Proposed: FS-REL-15-FAILURE-VISIBILITY (WP-15), with ADR-REL-016 (D2). Related: REL-046.

### REL-054: Idempotency keys are not scoped by request type
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Application/IdempotencyReproTests.cs` (2 quarantined tests). Through `AddDsrApplication` and `OutcomeIdempotencyStore`: commands of different types sharing a key each run their own handler, and a type mismatch is a conflict, not Critical. Original execution (non-repo, now a provenance note): Executed outside the repo at commit `7ae88d4`: `S/verify/XCHK-A/Xchk` (`dotnet run -- a4`), originally `S/verify/R2-app/AppRepro`. Import: FS-REL-01c.
- **Component:** Application (`IdempotencyBehavior`). **Severity:** CRITICAL (raised from HIGH by the cross-check). **Status:** REPRODUCES (EXECUTED; XCHK-A A4 CONFIRMED)
- **Source:** CAND-107. Registered by D1.
- **Code:** `Application/Behaviors/IdempotencyBehavior.cs`: the caller's key is used as is.
- **Observed:** command B sent with command A's idempotency key returns A's cached value as a success, and B's handler never runs. With different response types the replay becomes Critical "Failure requires at least one Error".
- **Expected:** keys scoped by request type (and ideally by a payload hash), with a conflict reported on mismatch.
- **Published impact:** UNKNOWN (Application 1.0.5 has a different idempotency contract; not executed).
- **Covering:** proposed FS-REL-11-INBOX (WP-11) or FEAT-702.

### REL-055: Provider `Client` returns Success with an empty object for camelCase JSON
- **Evidence:** test. `tests/Dsr.Architecture.Conformance.Core.Tests/Provider/ProviderClientReproTests.cs` (2 quarantined tests). Asserts `Client.Get<T>` populates the DTO from camelCase JSON, and a non-2xx response is an `Outcome` failure that neither throws nor carries the body. Original execution (non-repo, now a provenance note): Executed outside the repo at commit `7ae88d4`: `S/verify/XCHK-B/core` (real `HttpListener`) and `S/verify/XCHK-B/b1-nugetorg` (nuget.org comparison), originally `S/verify/R3-arch/provider-client`. Import: FS-REL-01c.
- **Component:** Infrastructure.Provider, Utilities. **Severity:** CRITICAL. **Status:** REPRODUCES (EXECUTED; XCHK-B B1 CONFIRMED)
- **Source:** CAND-201 (CAND-206 and R3 DEBT-305 merged into it). Registered by D1.
- **Code:** `Utilities/Utilities.cs:899-900` (`ToEntitySimple` uses default STJ options); `Utilities/WebUtilities.cs:250-253,271-272`; `Infrastructure.Provider/Client.cs:34-112`.
- **Observed:** `Client.Get<T>` against `{"id":7,"name":"widget"}` (ASP.NET Core default casing) returns `IsSuccess=True Id=0 Name=null`. Non-2xx responses throw a bare `System.Exception` carrying the response body (a server-side secret appeared verbatim).
- **Expected:** Web defaults (case-insensitive, camelCase); failures as `Outcome.Failure`.
- **Published impact:** NO for the defect (nuget.org Provider 1.0.4 binds correctly through Newtonsoft). The repo packs a **different** Provider 1.0.4: an unreleased regression under a published version number (see REL-043).
- **Covering:** none today. Proposed: WP-18 (FS-REL-18-UTILITIES-HTTP). Packing note: D1 rejected a separate freeze; §R.7 applies.

### REL-056: Multi-context unit of work commits a subset and reports success, or always fails
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/EntityFramework/EfPostgresUnitOfWorkReproTests.cs` (2 quarantined tests, cases b and c, PostgreSQL 16). Asserts all-or-nothing or fail-fast at composition; rejects a partial commit reported as success and an always-failing path. Original execution (non-repo, now a provenance note): Executed outside the repo at commit `7ae88d4` (PostgreSQL 16): `S/verify/XCHK-A/Xchk` (`dotnet run -- a10`, cases b and c), originally `S/verify/R4-range/s1s3`. Import: FS-REL-01c.
- **Component:** Persistence.EntityFramework. **Severity:** CRITICAL. **Status:** REPRODUCES (EXECUTED; XCHK-A A10(b,c) CONFIRMED)
- **Source:** CAND-301 (= GAP-401). Registered by D1.
- **Code:** `MultiContextUnitOfWork.cs:34,55-66` (context list snapshotted at transaction start); `EfPersistenceBuilder.cs:157-159` (a context is enlisted only when its repository is resolved); `DependencyInjection.cs:203-206` (singleton `DbContextOptions`).
- **Observed:** two enlisted contexts, only one resolved before `Send`: the command reports success and the second context's write is lost. Both resolved: it fails with "The specified transaction is not associated with the current connection", even with an identical connection string.
- **Expected:** all-or-nothing, or a fail-fast at composition when atomicity cannot hold.
- **Published impact:** UNKNOWN (EF 1.0.5's multi-context path did not compose, REL-041).
- **Covering:** ADR-REL-022 (D7: multi-context transactions rejected at composition; Proposed). Supersedes the atomicity routing of REL-041 to ADR-REL-007.

### REL-057: Outbox row silently lost when an `IDbContextFactory` is registered
- **Evidence:** test. `tests/Dsr.Architecture.Conformance.Eda.Tests/Outbox/EfOutboxFactoryReproTests.cs` (1 quarantined test, PostgreSQL 16). With an `IDbContextFactory` registered via `AddValidationMode`, the aggregate row and the outbox row both commit. Original execution (non-repo, now a provenance note): Executed outside the repo at commit `7ae88d4`: `S/verify/XCHK-A/Xchk` (`dotnet run -- a11`), originally `S/verify/R4-range/s1s3`. Import: FS-REL-01c.
- **Component:** Persistence.EntityFramework, Infrastructure.EDA.Outbox.EntityFramework. **Severity:** CRITICAL. **Status:** REPRODUCES (EXECUTED; XCHK-A A11 CONFIRMED)
- **Source:** CAND-303 (= GAP-403). Registered by D1.
- **Code:** `EntityFramework/UnitOfWork.cs:29-37` saves a factory-created context whenever `IDbContextFactory<TContext>` is registered; `EDA.Outbox.EntityFramework/OutboxModelExtensions.cs:45-48` and `EfOutboxStore.cs:80` enqueue on the scoped context. `AddValidationMode` registers such a factory (`DependencyInjection.cs:166-170`).
- **Observed:** the aggregate commits and the outbox row is lost: `productRows=1 outboxRows=0`, with success everywhere.
- **Expected:** the unit of work saves the scoped context.
- **Classification:** L1 defect fix (always save the scoped `TContext`).
- **Published impact:** UNKNOWN (not executed against nuget.org packages).
- **Covering:** none today. Proposed: FS-REL-09-OUTBOX prerequisite, or FS-REL-02c/02d if earlier.

### REL-058: Every command under `TransactionBehavior` over EF fails
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/EntityFramework/EfPostgresUnitOfWorkReproTests.cs` (1 quarantined test, PostgreSQL 16). A command commits under `TransactionBehavior` without a repository resolved before `Send`. Original execution (non-repo, now a provenance note): Executed outside the repo at commit `7ae88d4`: `S/verify/XCHK-A/Xchk` (`dotnet run -- a10`, case a), `S/verify/R4-range/s1s3`, and all three R7 agent experiments (`docs/Reviews/2026-12-DeepReview/annex/experiments/`). Import: FS-REL-01c.
- **Component:** Persistence.EntityFramework, Application. **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED)
- **Source:** CAND-302 (= GAP-402). Registered by D1.
- **Code:** `MultiContextUnitOfWork.cs:36-37`, `EfPersistenceBuilder.cs:157-159`, `Application/Behaviors/TransactionBehavior.cs:40,77-93`. MediatR resolves the handler (and so the repository) after the transaction opens.
- **Observed:** "No DbContexts registered in scope" (HTTP 500 `dsr.critical.unknown`) unless a repository was resolved before `Send`.
- **Expected:** commands commit.
- **Classification:** L1 defect fix: eager enlistment of the registered context at transaction start.
- **Published impact:** NO (the 2.0 path is unpublished).
- **Covering:** FS-REL-02c-APPLICATION (acceptance criterion added 2026-12-02).

### REL-059: Idempotency stores and replays failures
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Application/IdempotencyReproTests.cs` (1 quarantined test). A transient `Unavailable` failure is not stored and replayed; the retry runs the handler. Original execution (non-repo, now a provenance note): `S/verify/XCHK-A/Xchk` (`dotnet run -- a3`), commit `7ae88d4`. Import: FS-REL-01c.
- **Component:** Application. **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED; XCHK-A A3 CONFIRMED)
- **Source:** CAND-102. Registered by D1.
- **Code:** `Application/Behaviors/IdempotencyBehavior.cs:71-73`.
- **Observed:** failures, including transient `Unavailable`, are stored and replayed for the TTL. On the EDA path the key is the MessageId (7-day TTL), so every redelivery replays the failure until dead-letter.
- **Expected:** store successes and deterministic failures only.
- **Covering:** proposed FS-REL-11-INBOX (WP-11).

### REL-060: Exception text reaches `ProblemDetails.detail`
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Application/ProblemDetailsLeakReproTests.cs` (1 quarantined test). A handler exception message (a constant password literal) does not reach `ProblemDetails.Detail` through the real pipeline, `OutcomeProblemDetailsMapper` and `ToHttpResult`. Original execution (non-repo, now a provenance note): `S/verify/XCHK-A/Xchk` (`dotnet run -- a6`), commit `7ae88d4`. Import: FS-REL-01c.
- **Component:** Application (`DefaultErrorPolicy`), Api (`OutcomeProblemDetailsMapper`). **Severity:** HIGH (security). **Status:** REPRODUCES (EXECUTED; XCHK-A A6 CONFIRMED)
- **Source:** CAND-103. Registered by D1.
- **Observed:** `exception.Message` reaches `ProblemDetails.detail`; a database password in an exception message was returned over HTTP 500. The same text goes to span status descriptions.
- **Expected:** generic client text; detail in logs only.
- **Covering:** proposed FS-REL-05-ERROR-TRANSLATION (WP-05).

### REL-061: A failing `PagedOutcome<T>` query throws out of `Send`
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Application/PipelineBehaviorReproTests.cs` (1 quarantined test). A failing `PagedOutcome<T>` query returns a Validation failure from `Send` and does not throw. Original execution (non-repo, now a provenance note): `S/verify/XCHK-A/Xchk` (`dotnet run -- a7`), commit `7ae88d4`. Import: FS-REL-01c.
- **Component:** Application, Result. **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED; XCHK-A A7 CONFIRMED)
- **Source:** CAND-104. Registered by D1.
- **Observed:** a `PagedOutcome<T>` query that fails (for example validation) throws `InvalidOperationException`. `OutcomeResponseFactory` needs `Failure(IReadOnlyList<Error>, string)`, which `PagedOutcome<T>` lacks.
- **Covering:** proposed FS-REL-15-FAILURE-VISIBILITY (WP-15).

### REL-062: `ApplicationPipelineOptions.Use*` flags are inert
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Application/PipelineBehaviorReproTests.cs` (4 quarantined tests). With the `Use*` flags false, the corresponding behaviors do not run and their dependencies are not required (a8, a8b); only flags that exist on main are asserted. Original execution (non-repo, now a provenance note): `S/verify/XCHK-A/Xchk` (`dotnet run -- a8`, `a8b`), commit `7ae88d4`; also R7 experiments E1 and E2. Import: FS-REL-01c.
- **Component:** Application. **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED; XCHK-A A8 CONFIRMED)
- **Source:** CAND-105. Registered by D1.
- **Code:** `ApplicationPipelineOptions` (all `Use*` flags) and `LoggingRedactionOptions.PayloadLogging` are bound and never read.
- **Observed:** behaviors run, and their dependencies are required, with every flag `false`. ADR-REL-013 keeps five of these flags in 2.0.
- **Covering:** FS-REL-02c-APPLICATION (acceptance criterion added 2026-12-02). Same pattern as REL-051.

### REL-063: An in-flight idempotency duplicate becomes a Critical failure
- **Evidence:** test. `tests/Dsr.Architecture.Conformance.Eda.Tests/Idempotency/InFlightIdempotencyReproTests.cs` (1 quarantined test). While a command is in flight, a duplicate with the same key through the Application pipeline gets a concurrency conflict, not Critical "Value cannot be null". Original execution (non-repo, now a provenance note): `S/verify/XCHK-A/Xchk` (`dotnet run -- a5`), commit `7ae88d4`. Import: FS-REL-01c.
- **Component:** Infrastructure.EDA (`OutcomeIdempotencyStore`), Application. **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED; XCHK-A A5 CONFIRMED)
- **Source:** CAND-106. Registered by D1.
- **Observed:** for an in-flight key, `OutcomeIdempotencyStore` returns a non-owner reservation with `Existing=null`, although its interface says it must throw `ConcurrencyConflictException`. The behavior dereferences `Existing!`, and the duplicate gets Critical "Value cannot be null".
- **Covering:** proposed FS-REL-11-INBOX (WP-11).

### REL-064: `TransactionBehavior` maps every handler exception to Critical
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Application/PipelineBehaviorReproTests.cs` (2 quarantined tests). A handler `TimeoutException` maps through `IErrorPolicy` equally for a command and a query. Original execution (non-repo, now a provenance note): `S/verify/XCHK-A/Xchk` (`dotnet run -- a9`), commit `7ae88d4`; also R7 experiments E1 and E3. Import: FS-REL-01c.
- **Component:** Application. **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED; XCHK-A A9 CONFIRMED)
- **Source:** CAND-108. Registered by D1.
- **Code:** `Application/Behaviors/TransactionBehavior.cs:77-93`, inside `ExceptionHandlingBehavior`.
- **Observed:** every command handler exception becomes Critical "Failed to persist changes.", bypassing `IErrorPolicy`. The same `TimeoutException` maps to Unavailable (503) on a query and Critical (500) on a command.
- **Covering:** proposed FS-REL-05-ERROR-TRANSLATION (WP-05). Widens REL-037 bullet 3.

### REL-065: `Specification.And`/`Or` lose shape; `Or` with an unrestricted spec narrows
- **Evidence:** test. `tests/Dsr.Architecture.Conformance.Core.Tests/Specifications/SpecificationCompositionReproTests.cs` (4 quarantined tests). `And`/`Or` keep the left operand's Includes, OrderBy, Paging and Cardinality, and `all.Or(x)` and `x.Or(all)` are satisfied by an entity that `all` satisfies. Original execution (non-repo, now a provenance note): `S/verify/XCHK-B/core`, commit `7ae88d4`, and `S/verify/R2-infra/published-spec` (nuget.org 1.0.5). Import: FS-REL-01c.
- **Component:** Domain.Specifications. **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED; XCHK-B B2 CONFIRMED, wider)
- **Source:** CAND-202. Registered by D1.
- **Code:** `Domain.Specifications/Specification.cs:248-323`.
- **Observed:** `And`/`Or` keep only the right operand's Includes/OrderBy/Paging/Cardinality, so a paged spec composed with `And` becomes unbounded. A null criterion means "all", yet `all.Or(x)` and `x.Or(all)` both narrow to `x`.
- **Published impact:** YES (Domain.Specifications 1.0.5, EXECUTED).
- **Covering:** none today. Proposed: FS-DR-07 (Domain-level WP).

### REL-066: DSR0007 rejects valid consumer dispatchers
- **Evidence:** test. `tests/Dsr.Architecture.Analyzers.Tests/DSR0007MetadataReferenceReproTests.cs` (1 quarantined test). A consumer dispatcher that only calls `IOutboxWriter`, compiled against metadata references of the built assemblies with no stubs, gets zero DSR0007 diagnostics. Against the built assemblies the repro observes 7 DSR0007 diagnostics (2 on the `IDomainEventDispatcher` reference, 5 on `IOutboxWriter`), not the 6 of the Observed line; the defect and its cause are the same. The repro fully qualifies `IDomainEventDispatcher` because two types share the name; that duplicate is pair 1 of ADR-REL-014 (D2, Proposed), so no new backlog item. Original execution (non-repo, now a provenance note): `S/verify/XCHK-B/b3` and `S/verify/R4-range/dsr0007`, commit `7ae88d4`. Import: FS-REL-01c (analyzer test with metadata references).
- **Component:** Analyzers. **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED; XCHK-B B3 CONFIRMED)
- **Source:** CAND-203. Registered by D1.
- **Code:** `Analyzers/DSR0007_DomainEventDispatcherBoundaryAnalyzer.cs:30-41,133-159`: the allow-list names the assembly `Dsr.Architecture.Application.Abstractions`, which does not exist. Repo tests compile stubs into the same assembly (`AnalyzerTestHarness.cs:46-48`), which masks it.
- **Observed:** a consumer dispatcher that only calls `IOutboxWriter` gets 6× `error DSR0007`.
- **Covering:** proposed FS-DR-03.

### REL-067: TryCatch `Catch(Task)` runs on success and `Finally(Task)` runs concurrently with `Try`
- **Evidence:** test. `tests/Dsr.Architecture.Conformance.Core.Tests/TryCatch/TryCatchReproTests.cs` (2 quarantined tests). `Catch(Task)` does not run when Try succeeds, and `Finally(Task)` does not start before Try completes (gated with a `TaskCompletionSource`, no timing). Original execution (non-repo, now a provenance note): `S/verify/XCHK-B/core` and `S/verify/R2-infra/core`, commit `7ae88d4`. Import: FS-REL-01c.
- **Component:** TryCatch. **Severity:** HIGH (consumers; no framework code uses it). **Status:** REPRODUCES (EXECUTED; XCHK-B B4 CONFIRMED, narrowed)
- **Source:** CAND-204. Registered by D1.
- **Code:** `TryCatch/TryCatchExtensions.cs:94-161`. The `Func<Exception,Task>` Catch overload is correct.
- **Published impact:** LIKELY YES (TryCatch 1.0.0; metadata only).
- **Classification:** contract change (new `Func<Task>` overloads, `[Obsolete]` on the Task overloads): needs an ADR.
- **Covering:** proposed WP-18. REL-049 covers only the Console write. Acceptance (FS-REL-01c Gate 4 advisory, maintainer 2026-12-02): the repros pass `Catch`/`Finally` a hot `Task`, so they fail under any implementation of the `Task` overloads; the fixing spec ports them to the new `Func<Task>` overloads instead of only removing the `KnownDefect` trait.

### REL-068: EventSourcing contracts cannot be implemented against the framework's aggregate
- **Evidence:** non-test. STATIC only: no implementation exists to run, so FS-REL-01c did not port it (criterion h). Two review areas (R2-infra, R4) reached it independently.
- **Component:** EventSourcing, Domain. **Severity:** HIGH. **Status:** STATIC (D1 asked for REPRODUCES; there is no executed repro, so the register keeps STATIC, §R.4)
- **Source:** CAND-207. Registered by D1.
- **Code:** `EventSourcing/IEventStore.cs:22-43` (Guid keys) vs `IEventSourcedRepository.cs:11-40` (generic over TId); `Domain/Aggregates/AggregateRoot.cs:22,43-49` (protected Version setter, no rehydration hook).
- **Covering:** ADR-REL-017 (D2; Proposed). Tier stays Contracts-only (ADR-REL-010, D9).

### REL-069: Compiled-query shape keys collide across include, paging, ordering, projection and cardinality
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/EntityFramework/ShapeKeyReproTests.cs` (8 quarantined theory cases: IncludeTarget, PagingValues, OrderByMember, OrderByVersusNone, OrderByDirection, ProjectionResultType, ProjectionObjectCast, Cardinality). Key level only. Maintainer decision 2026-12-02: projection member does not collide on main; it is covered by the Contract control `GenerateKey_ProjectionsOfSameTypeToDifferentMembers_ProduceDistinctKeys` in the same file, not by the repro. Original execution (non-repo, now a provenance note): `S/verify/XCHK-B/core`, commit `7ae88d4` (key level). Import: FS-REL-01c.
- **Component:** Persistence.EntityFramework. **Severity:** HIGH (masked today by REL-002/003). **Status:** REPRODUCES (EXECUTED at key level; XCHK-B B7 CONFIRMED, wider)
- **Source:** CAND-209. Registered by D1.
- **Code:** `EntityFramework/CompiledQueries/Extensions/SpecificationFingerprintShapeKeyGenerator.cs:42-95`.
- **Observed:** keys collide for different Include targets, Paging values (Skip/Take baked as constants), OrderBy member/direction, projection result type and Cardinality. Once REL-002/003 are fixed: wrong-page data or `InvalidCastException`.
- **Covering:** FS-REL-03-EF-QUERY (with REL-005).

### REL-070: Mongo outbox claims without a lease; a crash strands messages
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Mongo/MongoOutboxLeaseReproTests.cs` (1 quarantined test, MongoDB replica set). Messages left `InProgress` by an abandoned claim become claimable by a second dispatcher (the inverse of the Observed line; the register has no explicit Expected line). Original execution (non-repo, now a provenance note): `S/verify/XCHK-B/mongo` (mongo:7.0), commit `7ae88d4`. Import: FS-REL-01c.
- **Component:** Persistence.Mongo (outbox). **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED; XCHK-B B10 CONFIRMED)
- **Source:** CAND-304 (= DEBT-314). Registered by D1.
- **Code:** `Persistence.Mongo/Outbox/MongoOutboxRepository.cs:53-80`: `Pending → InProgress` with no lease and no reclaim.
- **Observed:** after a crash mid-batch, a second dispatcher claims 0 messages and the messages stay `InProgress` forever.
- **Covering:** proposed FS-REL-09-OUTBOX (WP-09). Extends REL-035. ContractMatrix §4 updated (BROKEN).

### REL-071: The `[Obsolete]` analytics replacements fail on Mongo and Dapper
- **Evidence:** test. `tests/Dsr.Architecture.Persistence.Conformance.Tests/Mongo/MongoAnalyticsReproTests.cs` (2 quarantined tests) and `tests/Dsr.Architecture.Persistence.Conformance.Tests/Dapper/DapperAnalyticsReproTests.cs` (2 quarantined tests). `CountSpecification` and `SumSpecification` return the correct aggregate, not a Validation error asking for `IAnalyticsSpecification`. Original execution (non-repo, now a provenance note): `S/verify/XCHK-B/dapper` (SQLite) and `S/verify/XCHK-B/mongo`, commit `7ae88d4`. Import: FS-REL-01c.
- **Component:** Persistence.Mongo, Persistence.Dapper. **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED; XCHK-B B11 CONFIRMED)
- **Source:** CAND-305 (= DEBT-303, AIX-607). Registered by D1.
- **Code:** `Mongo/Repositories/MongoReadRepository.cs:201-207`, `Dapper/DapperReadRepository.cs:172-178` reject anything that is not `IAnalyticsSpecification`; EF accepts `IAggregationSpecification`.
- **Observed:** `CountSpecification`/`SumSpecification` fail at runtime with a Validation error asking for the obsolete interface.
- **Covering:** ADR-REL-018 (D2, typed-aggregation parity; Proposed). Cardinal Rules 4 and 5. Fixing-spec criterion (FS-REL-01c Gate 4 advisory, maintainer 2026-12-02): the Dapper part is reproduced on SQLite in-memory (FS-REL-01c criterion d); the fix is verified on SQL Server (Testcontainers) as well as SQLite.

### REL-072: `PublishOptions.ScheduledAtUtc` is ignored and `TimeToLive` is not enforced
- **Evidence:** test. `tests/Dsr.Architecture.Conformance.Eda.Tests/Bus/PublishOptionsReproTests.cs` (2 quarantined tests, InMemory transport and a recording outbox). A message with `ScheduledAtUtc` one hour ahead is not published immediately, and an expired `TimeToLive` message is not delivered. Original execution (non-repo, now a provenance note): `S/verify/XCHK-B/b12`, commit `7ae88d4`. Import: FS-REL-01c.
- **Component:** Infrastructure.EDA.Abstractions, Infrastructure.EDA. **Severity:** HIGH. **Status:** REPRODUCES (EXECUTED; XCHK-B B12 CONFIRMED)
- **Source:** CAND-306 (= GAP-406). Registered by D1.
- **Code:** `EDA.Abstractions/Bus/PublishOptions.cs:9-16`, `EDA/Bus/EnvelopeFactory.cs:44-68`.
- **Observed:** a "deliver in 1 h" message is published immediately with Success; `TimeToLive` only becomes a header that nothing enforces.
- **Covering:** ADR-REL-015 (D2: removed from 2.0; Proposed). Fixing-spec criterion (FS-REL-01c Gate 4 advisory, maintainer 2026-12-02): the imported schedule assertion also accepts "success with nothing handed to the outbox", so a fix that silently drops scheduled messages would pass it; the fixing spec's test must fail if a scheduled message is dropped.

### REL-073: A consumer referencing only Application 2.0.0 fails restore (NU1605)
- **Evidence:** non-test. Packaging defect: `S/verify/XCHK-B/b14` and 4 other independent runs, commit `7ae88d4`. Like REL-043, it cannot run as a repo unit test; FS-REL-01c did not port it (criterion h). Recommendation, nothing built: cover it with a release-preflight check (`.github/scripts/release/`, FS-RELEASE-SAFETY) or a future pack-and-restore check.
- **Component:** release (Application). **Severity:** HIGH. **Status:** FIXED (EXECUTED; FS-DR-04, PR #42, commit 6344556)
- **Source:** CAND-307 (= GAP-407, DEBT-109). Registered by D1.
- **Observed:** NU1605 (M.E.DependencyInjection.Abstractions 10.0.15 vs 10.0.3). The review guessed that Infrastructure.EDA 1.0.5 has the same trap; the FS-DR-04 step-1 evidence on the unchanged parent (HEAD 84ef5e2) superseded that guess: Infrastructure.EDA PASSES, and the only failing package is `Dsr.Architecture.Application`. Cause: floating `10.0.*` versions resolved at pack time.
- **Published impact:** UNKNOWN (the review observed the trap with the locally packed packages; nuget.org not checked).
- **Covering:** FS-DR-04 (central package management, exact floors; FIXED); FS-REL-16-RELEASE-2-0. Related: BUILD-DEPS-001, REL-043.
- **Fix (FS-DR-04):** `src/Directory.Packages.props` pins exact versions (no floating or range versions); the Application floor for `Microsoft.Extensions.DependencyInjection.Abstractions` is 10.0.15, so it no longer downgrades against `Dsr.Architecture.Infrastructure.EDA.Abstractions` 1.0.0.
- **Check:** `.github/scripts/consumer-restore.py` packs the 22 `src/` packages and restores each one alone in a clean consumer project. It runs in the required CI job `Build (All Projects)`.
- **Step 1 (unchanged `src/`, HEAD 84ef5e2): 22 packages, 1 FAIL.**

  | Package | Version | Result | NU codes |
  |---|---|---|---|
  | Dsr.Architecture.Analyzers | 1.0.0 | PASS | none |
  | Dsr.Architecture.Api | 1.0.0 | PASS | none |
  | Dsr.Architecture.Application | 2.0.0 | FAIL | NU1605 |
  | Dsr.Architecture.Domain | 1.0.6 | PASS | none |
  | Dsr.Architecture.Domain.Specifications | 1.0.5 | PASS | none |
  | Dsr.Architecture.EventSourcing | 1.0.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.Caching | 1.0.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.EDA | 1.0.5 | PASS | none |
  | Dsr.Architecture.Infrastructure.EDA.Abstractions | 1.0.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.EDA.InMemory | 1.0.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework | 1.0.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.EDA.Providers.Kafka | 1.0.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.EDA.Providers.NATS | 1.0.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.Persistence.Dapper | 1.1.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.Persistence.EntityFramework | 1.0.5 | PASS | none |
  | Dsr.Architecture.Infrastructure.Persistence.Mongo | 1.1.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.Provider | 1.0.4 | PASS | none |
  | Dsr.Architecture.Observability | 1.0.0 | PASS | none |
  | Dsr.Architecture.Persistence.Abstractions | 1.0.7 | PASS | none |
  | Dsr.Architecture.Result | 1.0.0 | PASS | none |
  | Dsr.Architecture.TryCatch | 1.0.0 | PASS | none |
  | Dsr.Architecture.Utilities | 1.0.5 | PASS | none |

- **Step 2 (fixed): 22 packages, 0 FAIL.** Application restores alone with no NU1605; every other package still passes.

  | Package | Version | Result | NU codes |
  |---|---|---|---|
  | Dsr.Architecture.Analyzers | 1.0.0 | PASS | none |
  | Dsr.Architecture.Api | 1.0.0 | PASS | none |
  | Dsr.Architecture.Application | 2.0.0 | PASS | none |
  | Dsr.Architecture.Domain | 1.0.6 | PASS | none |
  | Dsr.Architecture.Domain.Specifications | 1.0.5 | PASS | none |
  | Dsr.Architecture.EventSourcing | 1.0.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.Caching | 1.0.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.EDA | 1.0.5 | PASS | none |
  | Dsr.Architecture.Infrastructure.EDA.Abstractions | 1.0.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.EDA.InMemory | 1.0.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework | 1.0.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.EDA.Providers.Kafka | 1.0.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.EDA.Providers.NATS | 1.0.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.Persistence.Dapper | 1.1.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.Persistence.EntityFramework | 1.0.5 | PASS | none |
  | Dsr.Architecture.Infrastructure.Persistence.Mongo | 1.1.0 | PASS | none |
  | Dsr.Architecture.Infrastructure.Provider | 1.0.4 | PASS | none |
  | Dsr.Architecture.Observability | 1.0.0 | PASS | none |
  | Dsr.Architecture.Persistence.Abstractions | 1.0.7 | PASS | none |
  | Dsr.Architecture.Result | 1.0.0 | PASS | none |
  | Dsr.Architecture.TryCatch | 1.0.0 | PASS | none |
  | Dsr.Architecture.Utilities | 1.0.5 | PASS | none |

### REL-F01: EF.Tests did not compile (`Ignore<DomainError>` vs `Ignore<Error>`)
- **Status:** FIXED (EXECUTED: the project builds; 108/108 pass). Fixed in the PR #5 follow-up (dead line removed).
