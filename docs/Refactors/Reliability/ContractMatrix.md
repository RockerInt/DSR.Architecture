# Contract Matrix (Phase A §A6)

Commit `267a56b`. Status values:

- **VERIFIED**: an integration test exists, runs in CI, and passes.
- **BROKEN**: an executed repro fails, or the capability cannot be composed.
- **PARTIAL**: works for a subset of the contract.
- **UNVERIFIED**: no executed evidence either way.
- **NSC**: NOT SUPPORTED BY CONTRACT (decision proposed).
- **N/A**: not applicable.

Rule (§A6): no capability stays advertised as supported without an integration test that demonstrates it. Every
BROKEN / PARTIAL / UNVERIFIED cell maps to a work package (WP-xx, see WorkPackages.md) or to a proposed NSC decision.

**Global caveat.** No persistence provider is composable through its public registration extension (REL-001). Every
persistence cell below is therefore at best PARTIAL *through the documented composition*. The status shown is for the
operation itself, observed with the harness's closed-generic workaround.

## 1. Persistence operations

| Capability | EF · SQL Server | EF · PostgreSQL | Mongo | Dapper · SQL Server | Dapper · PostgreSQL | Dapper · SQLite | Dapper · MySQL |
|---|---|---|---|---|---|---|---|
| Composition via `Add*Persistence` | BROKEN (REL-001, 010) | BROKEN (REL-001) | BROKEN (REL-001) | BROKEN (REL-001) | BROKEN (REL-001) | BROKEN (REL-001) | NSC: no implementation exists (README claims it) |
| Add / AddRange | UNVERIFIED (add + SaveChanges worked in harness seeding via DbContext only) | UNVERIFIED | PARTIAL: ObjectId only (REL-018) | BROKEN: persists then fails (REL-012) | BROKEN (REL-012) | BROKEN (REL-012) | NSC |
| GetById | UNVERIFIED | UNVERIFIED | UNVERIFIED | UNVERIFIED | UNVERIFIED | UNVERIFIED | NSC |
| List / Get by specification | **BROKEN: every spec fails** (REL-002, 003) | BROKEN (same code path) | VERIFIED-in-harness (criteria corpus passes; not in CI) | PARTIAL (REL-015, 004) | PARTIAL: `!x.Flag` inverted (REL-015) | PARTIAL: `!x.Flag` inverted | NSC |
| Projection | BROKEN (REL-002) | BROKEN | UNVERIFIED | UNVERIFIED | UNVERIFIED | UNVERIFIED | NSC |
| Update | UNVERIFIED | UNVERIFIED | UNVERIFIED | BROKEN (REL-014) | BROKEN (REL-014) | UNVERIFIED (same code) | NSC |
| Remove(spec) / RemoveRange | PARTIAL: removes 1 of N, deferred (REL-006) | UNVERIFIED | BROKEN: null criteria empties the collection (REL-007) | BROKEN: null empties the table (REL-007) | BROKEN (REL-007) | UNVERIFIED (same code) | NSC |
| Null-criteria guard | VERIFIED-in-harness (control) | UNVERIFIED | BROKEN (REL-007) | BROKEN | BROKEN | BROKEN (same code) | NSC |
| Count / Any | VERIFIED-in-harness (control) | UNVERIFIED | UNVERIFIED | BROKEN: rejects plain specs (REL-016) | BROKEN (REL-016) | UNVERIFIED | NSC |
| Paging / sorting | BROKEN (read path); ordering precedence differs (REL-006) | BROKEN | UNVERIFIED | PARTIAL (ASC wins, REL-006) | PARTIAL | UNVERIFIED | NSC |
| Expression corpus (§6 list) | BROKEN (REL-003) | BROKEN | VERIFIED-in-harness | PARTIAL (REL-015, 004) | PARTIAL | PARTIAL | NSC |
| Async purity | BROKEN: sync query (REL-002, EXECUTED) | UNVERIFIED | UNVERIFIED (STATIC: no sync I/O found) | BROKEN (STATIC: sync Open/Commit, REL-040) | BROKEN (STATIC) | BROKEN (STATIC) | NSC |
| Non-default key types (Guid/string) | UNVERIFIED | UNVERIFIED | BROKEN (REL-018) | BROKEN: client ids dropped (REL-013) | BROKEN (REL-013) | BROKEN | NSC |

## 2. Unit of Work, transactions, cancellation

| Capability | EF | Mongo | Dapper |
|---|---|---|---|
| SaveChanges commits | UNVERIFIED through the framework (`UnitOfWork.cs:26-27` delegates to EF, STATIC) | **BROKEN: never commits** (REL-017) | UNVERIFIED (sync Commit, REL-040) |
| Rollback / disposal | UNVERIFIED | UNVERIFIED (existing tests, direct construction) | UNVERIFIED |
| Multi-context atomicity (README claim) | BROKEN: unregistrable (REL-041) | N/A | N/A |
| `ITransactionalUnitOfWork` for the Application pipeline | BROKEN: not registered (REL-037) | BROKEN (registered on a separate UoW instance only, STATIC) | BROKEN |
| Cancellation honored | PARTIAL (the compiled delegate ignores the token, REL-002 STATIC) | UNVERIFIED | UNVERIFIED |
| Connection ownership | UNVERIFIED | UNVERIFIED | UNVERIFIED (sync Open in write path) |

## 3. Error translation (§6 list), per dialect

| Error | EF · SQL Server | EF · PostgreSQL | Dapper · SQL Server | Dapper · PostgreSQL | Mongo |
|---|---|---|---|---|---|
| Unique / PK violation | VERIFIED-in-harness (control) | **BROKEN** → unknown/Critical (REL-008) | VERIFIED-in-harness | **BROKEN** (REL-008) | UNVERIFIED (STATIC: code 11000 mapped) |
| Foreign key | UNVERIFIED | UNVERIFIED | UNVERIFIED | UNVERIFIED | N/A |
| Concurrency | UNVERIFIED | UNVERIFIED | N/A (no row version) | N/A | UNVERIFIED |
| Connection failure → transient | **BROKEN** (REL-009) | **BROKEN** (REL-009) | **BROKEN** | **BROKEN** | UNVERIFIED (STATIC: classified) |
| Timeout / deadlock | UNVERIFIED | UNVERIFIED | UNVERIFIED | UNVERIFIED | UNVERIFIED |
| Cancellation rethrown | UNVERIFIED (STATIC: rethrown, stack reset at `EfErrorTranslator.cs:30-31`) | UNVERIFIED | UNVERIFIED | UNVERIFIED | UNVERIFIED |

## 4. Messaging / EDA

| Capability | Outbox · EF SQL Server | Outbox · EF PostgreSQL | Outbox · Mongo | Kafka | NATS core | NATS JetStream | InMemory |
|---|---|---|---|---|---|---|---|
| Composition (`AddEda` + transport + host start) | PARTIAL: works with a consumer-supplied `IEventContextAccessor` and ordering trap (REL-036) | PARTIAL (same) | BROKEN (STATIC: captive dependency, missing handler, REL-042) | PARTIAL (REL-036) | **BROKEN** (REL-031) | **BROKEN** (REL-031) | PARTIAL (REL-036) |
| Publish via `IEventBus` → outbox → transport | VERIFIED-in-harness | VERIFIED-in-harness | UNVERIFIED | VERIFIED-in-harness (the produce side) | BROKEN (no `IEventPublisher` registered, STATIC) | BROKEN | VERIFIED-in-harness |
| Consume framework-produced messages | N/A | N/A | N/A | **BROKEN: loop dies** (REL-025) | BROKEN (REL-031) | BROKEN | VERIFIED-in-harness |
| Concurrent dispatchers own disjoint messages | VERIFIED-in-harness (1,000/0 dup; lease expiry STATIC risk) | **BROKEN: all duplicated** (REL-027) | UNVERIFIED | N/A | N/A | N/A | N/A |
| Retry/dead-letter budget survives outage | **BROKEN: ~8 s** (REL-028, same dispatcher) | BROKEN (REL-028) | UNVERIFIED | N/A | N/A | N/A | N/A |
| Crash after claim → recovery after lease | UNVERIFIED | UNVERIFIED | UNVERIFIED | N/A | N/A | N/A | N/A |
| Ack-write failure → republish with the same MessageId | UNVERIFIED (STATIC: lease re-lease) | UNVERIFIED | UNVERIFIED | N/A | N/A | N/A | N/A |
| Failed message not committed before policy completes (DLQ down) | N/A | N/A | N/A | CANNOT RUN (REL-032, masked) | N/A | UNVERIFIED | N/A |
| Retry disposition redelivers | N/A | N/A | N/A | UNVERIFIED (STATIC: unbounded Seek, REL-033) | NSC? (core NATS has no redelivery; decision in ADR-REL-010) | UNVERIFIED | **BROKEN** (REL-030) |
| Keyless partitioning | N/A | N/A | N/A | **BROKEN: single partition** (REL-026) | N/A | N/A | N/A |
| Rebalance without loss | N/A | N/A | N/A | UNVERIFIED (not run) | N/A | N/A | N/A |
| Loop-death observability (log/metric/health) | N/A | N/A | N/A | BROKEN (no log, no health check; REL-025, 034) | BROKEN (REL-034) | BROKEN | PARTIAL (logs only) |
| Reconnect / shutdown / dispose | N/A | N/A | N/A | BROKEN (StopAsync throws, REL-025) | UNVERIFIED | UNVERIFIED | UNVERIFIED |

| Inbox capability | Status |
|---|---|
| A failed handler never results in "processed" | **BROKEN** (REL-029) |
| Concurrent duplicate deliveries run the handler once | UNVERIFIED (store semantics are consumer-supplied; no store ships) |
| Crash mid-handler → reprocessed | BROKEN (follows from REL-029: the record exists before the handler) |
| Inbox store implementation | NSC today (none ships). ADR-REL-002 decides whether one ships |

## 5. Caching

| Capability | L2 Redis | L1 memory / MultiLayer |
|---|---|---|
| Composition with a provider repository | BROKEN (REL-038, 001) | BROKEN: options ignored (REL-044) |
| Distinct queries never share keys | **BROKEN** (REL-019) | BROKEN (same key strategy) |
| Tenant isolation | NSC (H2: tenancy is not a feature) | NSC |
| Count/Any never answered without a source | **BROKEN** (REL-020) | BROKEN (coordinator has the same bug, STATIC) |
| Concurrent misses coalesced | BROKEN (REL-021) | UNVERIFIED (coordinator semaphore unreachable) |
| AggregateRoot types cacheable | **BROKEN** (REL-022) | BROKEN |
| Serialization error isolated to its entry | BROKEN (REL-022: shared breaker opens) | BROKEN |
| Redis down → fallback to source | **BROKEN** (REL-023) | N/A |
| Recovery after Redis returns | BROKEN (REL-023) | N/A |
| Single-key invalidation | UNVERIFIED (STATIC: works because there is no L1) | UNVERIFIED |
| Pattern invalidation crosses instances | **BROKEN** (REL-024) | BROKEN |

## 6. Other advertised capabilities

| Capability | Status |
|---|---|
| Event Sourcing (`Dsr.Architecture.EventSourcing`) | NSC as an implementation: the package holds 4 interfaces only and is outside the `.sln` (STATIC). Proposed tier: *preview / contracts-only* (ADR-REL-010) |
| Infrastructure.Provider (HTTP client) | UNVERIFIED (no tests; not in scope of the seed findings) |
| Observability (Outcome telemetry) | PARTIAL (unit tests in CI) |
| Api (ProblemDetails mapping) | PARTIAL (unit + edge parity tests in CI) |
| Analyzers (DSR_RES_001/002) | VERIFIED (analyzer tests in CI; build gate) |

## 7. Coverage mapping: tests that exist today

| Area | Unit | Integration (real infra) | Composition (real container) | Concurrency | Fault injection | Runs in CI |
|---|---|---|---|---|---|---|
| EF | `EF.Tests/Unit/*`, `SpecificationEvaluatorTests.cs` (InMemory) | `EF.Tests` SQL Server via `SqlServerTestFixture` (direct construction, non-compiled path forced) | none (`QueryPlanFitnessTests.cs:88` calls `AddCompiledQueriesPersistence` only) | `EF.Tests` ConcurrencySafety (2) | `EF.Tests/FailureInjection` (2) | yes (ci.yml Unit Tests; not via `.sln`/Gate 5) |
| Mongo | some | `Mongo.Tests` replica set (direct construction) | descriptor-only + hand registration (`ServiceRegistrationTests.cs`) | `Mongo.Tests/Concurrency` | `Mongo.Tests/Resilience` | yes |
| Dapper | none | none | none | none | none | no |
| Conformance | **0 tests** | none | none | none | none | no |
| Caching | `Caching.Tests` (mocked `ICacheService`, fake clocks) | none (no Redis) | fake closed repo (`CachedReadRepositoryTests.cs:301-333`) | none | breaker units (`ResilienceTests.cs`) | yes |
| EDA core | `Eda.Tests` (in-process doubles) | none | none (`AddEda` never called) | none | retry-policy units | yes |
| Outbox.EF | none | none | none | none | none | no |
| Kafka | none | none | none | none | none | no |
| NATS | `NATS.Tests` units | `NATS.Tests` real broker (direct `ConnectAsync`) | builder via reflection + hand-registered `ConsumerDelegate` | some JetStream settlement scenarios | some | yes (`--fail-on-skipped`) |
| InMemory | none | none | none | none | none | no |
| Harness (this program) | — | `../dsr-reliability-harness` (100 tests, 82 reproduce) | 9 composition tests | outbox dispatchers, 50-reader stampede | Redis pause, broker outage, connection refused | not in CI (WP-01 imports them, quarantined) |

"VERIFIED-in-harness" means that the behavior was demonstrated against real infrastructure in Phase A, but **no CI test exists yet**.
Under the §A6 rule, such a cell is not VERIFIED until WP-01 moves the test into a required job.
