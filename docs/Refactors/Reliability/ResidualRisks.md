# Residual Risks, Limitations and Unverified Behavior (Phase A)

## 1. Defects not yet executed (STATIC only)

These 13 entries rest on code reading alone: REL-005, 011, 033, 034, 035, 039, 040, 044, 045, 047, 048, 049, 050
(REL-050 also has an executed reflection check outside the harness; REL-011 has a quarantined repro that cannot run past REL-002).
REL-037, 038, 041 and 042 were REPRODUCES: REL-038 at registration, and REL-037, 041 and 042 at registration level only, because REL-001
masked every container-level build (maintainer-accepted deviation, 2026-11-30). Update (FS-REL-02a-PERSISTENCE, PR #35 (abde87c)): REL-041 is FIXED (its constructor
part "FIXED by construction", test `EF_Repository_ConstructorSelection_IsDeterministic_PerMode`) and REL-038 no longer reproduces over the 02a builders
(partial close; it still reproduces over `AddMongoPersistenceWithOutbox`). REL-037 and REL-042 still REPRODUCE. The REL-042 captive `IndexInitializer` stays
STATIC until REL-001 is fixed on the outbox path (FS-REL-02d-EDA adds its executed repros in its Expected Interim Failures). Each is assigned
to a WP whose first step is an executed repro. If a repro does not reproduce, the entry is downgraded (§A4). REL-032 is CANNOT RUN
until REL-025 is fixed.

## 2. Masked behavior

| Masked behavior | Masked by | Unmasked in |
|---|---|---|
| EF captured-value correctness, ordering precedence, projections, paging (REL-004 EF, 005, 006 EF ordering, 011) | REL-002/003: every EF spec read fails | WP-03 |
| Kafka DLQ-unreachable offset handling, retry cap, rebalance (REL-032, 033) | REL-025: the loop dies on the first message | WP-10 |
| NATS connect, subscribe, deliver, reconnect | REL-031: the host cannot start | WP-13 |
| Composition of anything downstream of a repository (Application pipeline, caching decorator over a real provider) | REL-001. Update (FS-REL-02a-PERSISTENCE, PR #35 (abde87c)): the 02a builders compose, so this mask is removed for the EF/Mongo/Dapper builders. It remains only on the `AddMongoPersistenceWithOutbox` path (REL-001 open until FS-REL-02d) | WP-02 (02b/02c/02d remain) |
| Dapper write-after-insert behaviors, such as rowsAffected checks (REL-014 note) | REL-012/014: ambiguous `Id` | WP-07 |

Once a mask is removed, new defects are likely. The register must be revisited at the end of each of these WPs.

## 3. Unverified seed items (§A4 "Unverified")

| Item | State |
|---|---|
| EF outbox on SQL Server | **EXECUTED in the Phase A harness**: no duplicates with two dispatchers × 1,000 messages. The repo repro was reduced to PostgreSQL; SQL Server is "not reproduced under the tested load; not asserted (no test)". Residual: duplicates after lease expiry (30 s, sequential batch) or after a failed MarkSent are plausible (STATIC). See §5. |
| Dapper with the Npgsql version pinned by its project | **Now EXECUTED** on Npgsql 9.0.0 (REL-007/008/009/012–016 reproduce). |
| Kafka rebalance | UNVERIFIED (masked by REL-025). |
| Dapper on SQLite | **Now EXECUTED**: `!x.Flag` inverted, `AddAsync` fails. |
| Dapper on MySQL | NOT SUPPORTED: no implementation exists, though `README.md:138` and `Dapper/README.md:14,118` advertise it (ADR-REL-010). |
| Static-only findings from earlier reports | Carried as STATIC entries above, or not registered when no code evidence was found. |

## 4. Published impact limitations

- Published impact is EXECUTED only for EF 1.0.5 (REL-001, REL-002/003) and for the EF 1.0.5 + Mongo 1.0.7 combination (REL-043).
- Published **Mongo 1.0.7** sits on a different, pre-refactor dependency line (`Dsr.Architecture.Infrastructure.Persistence` 1.0.8,
  Domain ≥ 1.0.1, Newtonsoft.Json). Its defects are marked UNKNOWN until executed against that package alone.
- Packages never published (Dapper, Caching, EDA, Kafka, NATS, Result and others) have published impact "NO (unpublished)".
- The maintainer's local NuGet cache holds a locally packed EF 1.0.5 that differs from nuget.org (REL-043). Any local test of
  "published" packages without an isolated cache is unreliable. Phase A used `NUGET_PACKAGES=<scratch>` with a nuget.org-only source.

## 5. Harness limitations

### 5.1 Workarounds in the quarantine tests

Every site below carries a `WORKAROUND REL-` label in `tests/`. The list is exactly the output of `grep -rn "WORKAROUND REL-" tests`.
Behaviors behind a workaround could differ once the real composition works.

CLOSED (FS-REL-02a-PERSISTENCE, PR #35 (abde87c)): the REL-001/REL-010 workaround rows for `EfHarness.cs` (closed-generic registration and `ValidateOnBuild=false`),
`DapperHarness.cs` (`ReplaceOpenGenerics`, including the 9 REL-008/REL-015 Contract siblings), `MongoReproTests.cs`, `DapperSqliteTests.cs` and
`EfReproTests.cs` (`EF_ConnectionFailure_TranslatesToTransient`) are removed: those sites build through `AddEfPersistence`, `AddMongoPersistence` and `AddDapperPersistence`
with ValidateOnBuild + ValidateScopes. The remaining rows below stay open.

| Test path | REL | Workaround | Removed by |
|---|---|---|---|
| `tests/Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:31` (used by `Outbox/OutboxInboxReproTests.cs:28`, `Nats/NatsReproTests.cs:30`) | REL-036 | `HarnessEventContextAccessor` (the framework ships no `IEventContextAccessor`) | FS-REL-02d-EDA |
| `tests/Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:60` (used by `Outbox/OutboxInboxReproTests.cs:35`) | REL-029 | `RecordingInboxStore` (the framework ships no inbox store) | the FeatureSpec fixing REL-029 (FS-REL-11-INBOX) |
| `tests/Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:73` (used by `Outbox/OutboxInboxReproTests.cs:38`) | REL-027/REL-028 | `RecordingPublisher` replaces the broker publisher | the FeatureSpecs fixing REL-027/028 (FS-REL-09-OUTBOX) |
| `tests/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs:30` (used by `KafkaReproTests.cs:33`) | REL-036 | `HarnessEventContextAccessor` | FS-REL-02d-EDA |
| `tests/Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:62,108` | REL-019..REL-024 | `CountingSource`, an in-process closed `IReadRepository` the cache decorator wraps | the FeatureSpecs fixing those REL IDs (FS-REL-12-CACHING) |

The Kafka Contract control uses no workaround: it builds nothing with `ValidateOnBuild=false` (that site was removed) and reads the broker
through an admin client. The composition repros (REL-036/037/038/041/042/051) use no harness workaround. Each FS-REL-02 part
(02a..02d) also replaces the repros of the RELs it closes that call registration APIs removed by ADR-REL-013 (its criterion from decision b).

### 5.2 Test-infrastructure adaptations

#### Accepted testing-invariant deviations

Every row below is accepted by the maintainer in writing: "maintainer written acceptance 2026-12-01 (CLAUDE.md §I.5, tests/CLAUDE.md K.1; Gate 4 remediation 3)".
Only the FS-REL-02 parts (FS-REL-02a..02d, split from FS-REL-02-COMPOSITION on 2026-12-01) and FS-REL-01b-CONTRACTS may remove a deviation. Site lists are the output of `grep` over `tests/` at that date.

| Rule | Site(s) | Confinement | Removed by |
|---|---|---|---|
| K.2.1 `Guid.NewGuid()` test data (names, topics, keys, event ids) | Quarantined repros: `Conformance.Eda.Tests/Outbox/OutboxInboxReproTests.cs` (4 topic/consumer names), `Conformance.Eda.Tests/Nats/NatsReproTests.cs` (topic), `Kafka.Tests/KafkaReproTests.cs` (2 topics), `Caching.Tests/Conformance/CachingReproTests.cs` (`I()` item id, `Inst()` key prefix, Customer id), `Persistence.Conformance.Tests/Dapper/DapperReproTests.cs` (id), `Persistence.Conformance.Tests/EntityFramework/EfReproTests.cs` (lookup id), `Persistence.Conformance.Tests/Mongo/MongoReproTests.cs` (database name, `GuidMongoOrder` id) | Quarantined (`KnownDefect=REL-*`): the values never decide an assertion; they only keep runs from colliding on shared containers | FS-REL-01b-CONTRACTS |
| K.2.1 (same rule, isolation names on shared harness and required paths) | `Conformance.Eda.Tests/Infrastructure/EdaContainers.cs` and `Kafka.Tests/Infrastructure/KafkaContainers.cs` (`NewDatabase`), `Persistence.Conformance.Tests/Infrastructure/Containers.cs` and `DapperHarness.cs` (database names), `Dapper/DapperSqliteTests.cs` (temp file name), `Conformance.Eda.Tests/Infrastructure/EdaHarness.cs` and `Kafka.Tests/Infrastructure/KafkaHarness.cs` (event ids, `HarnessEventContextAccessor`, published `OrderPlaced` ids), and the required Contract controls `Caching.Tests/Conformance/CachingContractControlTests.cs` (key prefix) and `Kafka.Tests/KafkaContractControlTests.cs` (topic) | Names only, harmless in required jobs: each is a per-run namespace for a container database, topic or key prefix; none is an asserted value | FS-REL-01b-CONTRACTS (contract fixtures replace the harness copies) |
| K.2.3 parallelization off | `Conformance.Eda.Tests/AssemblyInfo.cs`, `Kafka.Tests/AssemblyInfo.cs` (`DisableTestParallelization = true`, justification comment present) | Whole assembly: the tests share broker topics, a database and the remaining static state (`Probe.Handled`/`FailFirst`, `RecordingInboxStore.Processed`; all `static readonly`, reached only from quarantined tests). `RecordingPublisher` state is per-test instance state and no longer a reason. Throughput is lower; isolation is by serial execution | FS-REL-01b-CONTRACTS |
| K.2.4/K.2.6 static `Probe.Handled`, `Probe.FailFirst` (Eda) | `Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:41-42 (`static readonly`)` | Step-4 reachability: reachable only from quarantined tests (`OutboxInboxReproTests` REL-029/030, `NatsReproTests` REL-031) - ACCEPTED (2026-12-01). Required `EdaContractControlTests` uses only the stateless `UseDb`/`OutboxRowsAsync`. Parallelization off in the assembly | FS-REL-01b-CONTRACTS |
| K.2.4/K.2.6 static `RecordingInboxStore.Processed` | `EdaHarness.cs:65` | Reachable only from quarantined `OutboxInboxReproTests` REL-029 - ACCEPTED (2026-12-01); `static readonly`. Parallelization off | FS-REL-01b-CONTRACTS |
| K.2.4/K.2.6 static `RecordingPublisher.Published`, `AlwaysFail`, `Attempts` | `Conformance.Eda.Tests/Infrastructure/EdaHarness.cs` (`RecordingPublisherState`), consumed by `OutboxInboxReproTests` REL-027/028 | FIXED: now per-test instance state (`RecordingPublisherState`, constructor-injected, one instance per test; FF-T07 compliant). No longer static | - |
| K.2.4/K.2.6 static `Probe.Handled`, `Probe.FailFirst` (Kafka) | `Kafka.Tests/Infrastructure/KafkaHarness.cs:41-42` | Reachable only from quarantined `KafkaReproTests` REL-025/026 - ACCEPTED (2026-12-01); `static readonly`. Required `KafkaContractControlTests` does not touch it. Parallelization off in the assembly | FS-REL-01b-CONTRACTS |
| K.2.4/K.2.6 static `CountingSource<T>.Data`, `ListCalls`, `CountCalls`, `AnyCalls`, `GetByIdCalls`, `Delay` | `Caching.Tests/Infrastructure/CachingConformanceHarness.cs` (`CountingSourceState<T>`), consumed by `CachingReproTests` REL-019..024 | FIXED: now per-test instance state (`CountingSourceState<T>`, FF-T07 compliant). No longer static. Required `CachingContractControlTests` does not reference the harness | - |
| K.2.4/K.2.6 static `EfHarness.CanaryFlags`, `CompositionReproTests.Strict` | `Persistence.Conformance.Tests/Infrastructure/EfHarness.cs:35` (read-only use in `EfAlternatePathTests`), `Persistence.Conformance.Tests/Composition/CompositionReproTests.cs:25` (immutable options) | Not mutated at run time - accepted | FS-REL-01b-CONTRACTS |
| K.2.8 `catch (InvalidOperationException) { }` | `Conformance.Eda.Tests/Infrastructure/XunitLoggerProvider.cs:19` (comment at lines 16-17), `Kafka.Tests/Infrastructure/KafkaHarness.cs:137` (comment at lines 132-134) | Logger sink only, no assertions. The comment states that `ITestOutputHelper` throws `InvalidOperationException` after its test finished; only that type is ignored and any other exception propagates | FS-REL-01b-CONTRACTS |
| FF-T01 public surface of test types | `Conformance.Eda.Tests`, `Kafka.Tests`, `Caching.Tests` and `Persistence.Conformance.Tests` `Infrastructure/` harness types | Compliant: harness types are `internal` (fixtures implementing `IAsyncLifetime` stay public, exempt). Public Theory parameters are primitive strings (`nameof(Db.X)`, `nameof(Dialect.X)`), mapped with `Enum.Parse` inside the test | - |
| K.5.4 sentinel `127.0.0.1:1` connection strings (composition repros; never connected, no server contacted) | `Persistence.Conformance.Tests/Composition/ApplicationPipelineCompositionReproTests.cs`, `CachedRepositoryCompositionReproTests.cs`, `CompositionReproTests.cs`, `EfMultiContextCompositionReproTests.cs`, `MongoOutboxCompositionReproTests.cs`; `Conformance.Eda.Tests/Composition/EdaCompositionReproTests.cs` | Quarantined composition repros (REL-036/037/038/041/042); each file carries a "K.5.4 note" comment | FS-REL-02a/02b/02c/02d (each part's repro-replacement criterion for the RELs it closes) |
| K.5.4 sentinel `127.0.0.1:1` connection strings (REL-009 connection-failure repros; the unreachable port is the test input) | `Conformance.Eda.Tests/Persistence/EfPostgreSql/EfPostgresTranslationTests.cs:39` (`Host=127.0.0.1;Port=1`), `Persistence.Conformance.Tests/Dapper/DapperReproTests.cs` (`bad` strings in `Dapper_ConnectionFailure_TranslatesToTransient`, SQL Server `127.0.0.1,1` and PostgreSQL `Port=1`) | Quarantined (`KnownDefect=REL-009`) | FS-REL-01b-CONTRACTS (contract fixtures replace these repros) |

#### Fixed, not accepted

- `EfHarness.StandardSeed()` (feeds the 3 required EF Controls) formerly used `Guid.NewGuid()`. It now uses the deterministic ids
  `00000000-0000-0000-0000-00000000000{1..4}` in the same order. No assertion changed. The 72 quarantined repros were re-run: all still fail with the
  same attribution (one differs only by a `CreateDate` timestamp inside the failure text).

#### Other adaptations

- The static helpers hold state in static fields because the hosts under test are built by the framework; the K.2.4/K.2.6 rows above record where each is reachable.
- Time uses `TimeProvider` instead of `DateTime.UtcNow`, and waits are bounded `WaitAsync` polls with diagnostics.
- The Kafka test project uses plain Npgsql ADO.NET, not Dapper.

### 5.3 Other limitations

- The caching inner source is an in-process counting repository. The decorator and Redis are real. Source-side behavior
  (e.g. EF query cost under stampede) is not measured.
- The outbox concurrency test uses a recording `IEventPublisher`. The store and dispatcher are real; broker effects are not.
- **REL-027 on SQL Server (residual risk):** the repo repro is PostgreSQL only. The Phase A harness saw no duplicates on SQL Server under
  two dispatchers × 1,000 messages, so the register records "SQL Server: not reproduced under the tested load; not asserted (no test)".
  A SQL Server double-publish under heavier load, lease expiry or a failed MarkSent is unasserted. No Contract control and no allowlist
  covers it (maintainer decision, remediation 1).
- Timing results (8.1 s to dead-letter, 30 s consume wait) come from one machine (macOS arm64, Docker Desktop, 10 CPUs). The
  harness asserts contract outcomes, not timings.
- Single runs: no repetition was used to measure flakiness. The outbox PostgreSQL duplicates (1,000 of 1,000) and every
  deterministic failure are far outside a flake margin. The SQL Server outbox "no duplicates" result is one run, not a proof.
- The Dapper Contract siblings (REL-008 SQL Server, REL-015 ×8) formerly ran through the REL-001 workaround and said nothing about composition.
  Since FS-REL-02a-PERSISTENCE, PR #35 (abde87c) they build through `AddDapperPersistence` (closed: see §5.1).

## 5.4 Persistence composition residuals (FS-REL-02a-PERSISTENCE, PR #35 (abde87c))

Registration is verified, behavior is not. These entries are tied to FS-REL-02d-EDA unless noted.

| Risk | Detail | Closed by |
|---|---|---|
| Interim `IndexInitializer` gap | The `AddMongoPersistence` builder registers no `IndexInitializer`, while `AddMongoPersistenceWithOutbox` keeps one. A consumer using only the builder gets no index creation from the framework until the outbox method is removed and the builder gains the registration. Composition tests assert the builder registers no `IHostedService` | FS-REL-02d-EDA (adds the `IndexInitializer` registration to the builder) |
| Outbox path bypasses the one-owner rule | `AddMongoPersistenceWithOutbox` (and the internalized `AddUnifiedMongoPersistence` body it uses) registers open-generic repositories outside `RepositoryRegistration`, so the one-owner rule per `(TId, TAggregate)` does not apply to it. Maintainer-accepted residual | FS-REL-02d-EDA (removes both methods) |
| Provider-wide singletons shared across builders | Several Mongo or Dapper builders in one container share provider-wide singletons: `MongoDbContextOptions` (unnamed `Configure`), `IMongoUnitOfWork` and `ISqlBuilder`. Multi-context Mongo or Dapper is therefore not verified; only EF multi-context is covered (two-context composition test) | none assigned; any multi-context Mongo/Dapper work needs its own spec |
| Mongo unified mode exposes `IRepository` | The SaveChanges mismatch (REL-017, WP-08, ADR-REL-007) is reachable through the builder; behavior is unchanged. Listed in the 2.0 release-notes Known issues | WP-08 |
| Dapper registration parity is not behavioral parity | Dapper is alpha; REL-012 to REL-016 are untouched by the builder | WP-07 |

## 6. Governance and process risks

| Risk | Detail | Mitigation |
|---|---|---|
| Required checks on `main` (refreshed 2026-12-01) | Repository ruleset 28406048 (`main protection`, active, target `~DEFAULT_BRANCH`: deletion, non_fast_forward, pull_request, required_status_checks) requires 11 checks: Build (All Projects), Unit Tests, Integration Tests (Testcontainers), Dependency Direction (Cardinal Rule 1), Provider Leakage (Cardinal Rule 2), Forbidden Patterns (Section F), Governance docs check, qgs, Sync-Over-Async Scanner (FF-004), Reflection Scanner (FF-002), Internal Dependency Drift Check. The classic branch-protection endpoint still returns 404 because the ruleset is used instead | The maintainer keeps `known-defects.yml` out of the ruleset (next row) |
| New required jobs run quarantine-project Contract controls | The FS-REL-01a test projects (Persistence.Conformance, Conformance.Eda, Kafka, Caching) add `Category=Contract` controls to required jobs; `known-defects.yml` stays non-required and fails when a quarantined repro unexpectedly passes or a Contract control is missing | `assert-known-defects.sh` (f2); the maintainer keeps `known-defects.yml` out of the ruleset |
| Gate 5 has no test filter | `ctx.py:490-491`. Quarantined repros in the `.sln` would fail every Gate 5 (conflicts with §R.5) | Made by the maintainer; under review as PR #15 (`pipeline/gate5-knowndefect-filter`), filter semantics EXECUTED-verified |
| QGS fails on every main push | The baseline refresh is refused (score 35.16 < 36.45) on every visible main run. The baseline cannot advance | Reported as a governance defect; not fixed (out of scope). It does not block Gate 5, which uses a temporary copy |
| Release dry run "green" while blocked | `ci.yml:421-431` treats preflight exit 2 as a pass | RELEASE-GATE-001 proposal |
| §R.7 not mechanically enforced | The preflight does not read the register | RELEASE-GATE-001 proposal |
| Deadline 2027-02-28 | Six dated exceptions expire about 13 weeks from Phase A | Order in WorkPackages.md §3; renewal policy in §5 |
| Open external PRs #1–#4 (`devin/*`, 2026-04) | Security and test PRs against an old base. They are likely to conflict with recovery work | Maintainer decision |
| Contract changes accumulate before 2.0 | ADR-REL-002/007/013 are breaking. Delaying them past 2.0 forces a 3.0 | ADR-REL-012 requires them before the first 2.0 tag |

## 7. Hygiene residue (not registered as defects)

- `TryCatch.cs:39-50` writes to `Console` and swallows when no handler is set (the `Console` write is now registered as REL-049). EF and Dapper reference TryCatch 1.0.0 from NuGet,
  which pulls Newtonsoft.Json into the providers transitively (§F.3). TryCatch is unused in provider code (STATIC).
  Update 2026-12-02 (deep review, XCHK-B B8): Mongo also references nuget.org TryCatch 1.0.0; no provider uses it in code.
- `Utilities.cs:97,125-140,931` contains bare `catch { }` blocks (STATIC).
- `EfErrorTranslator.cs:30-31` uses `throw exception;`, which resets the stack trace (STATIC).
- `Dapper.Contrib` 2.0.78 is referenced but unused (STATIC).
- Two public types are named `OutboxDispatcherOptions`, one in EDA and one in Mongo (STATIC).
- The Kafka options validator discards its error message (REL-036).
