# R4-range: fitness of Dsr.Architecture for the full architectural range (S1–S6)

Reviewer area `R4-range`. Commit 7ae88d4 (branch `review/deep-2026-12`). Repository read-only; executable checks ran only in
`../dsr-deep-review-scratch/verify/R4-range/` against the 22 packages packed from this commit (local feed).
No Docker containers were started by this area.

## 1. S1–S6 matrix

| Scenario | Today | After queued recovery (WP-02b..WP-17) | Main remaining gaps (outside the recovery program) | Effort to close the rest |
|---|---|---|---|---|
| S1 simple CRUD (EF + specs + Outcome + minimal API) | **NOT SUPPORTED**: every EF spec read fails (REL-002/003); commands through `AddDsrApplication` cannot resolve (REL-037); Mongo never commits (REL-017); Dapper writes broken (REL-012/014) | **PARTIAL**: repositories + `IUnitOfWork<TContext>` + Api work if WP-03 lands; the Application pipeline with `.AddTransactions()` on EF fails every command (GAP-402) | GAP-402, GAP-404 (domain events go nowhere), GAP-407 (restore fails), GAP-408 (MediatR licence), GAP-413 | M (S for GAP-402/407/413, M for GAP-404) |
| S2 modular monolith | **NOT SUPPORTED** | **PARTIAL**: one shared DbContext works; per-module DbContexts with one transaction lose writes or fail (GAP-401); in-process integration events need consumer-written bridges (GAP-404) | GAP-401, GAP-404, GAP-414 | L |
| S3 microservice with reliable messaging | **NOT SUPPORTED**: Kafka consume loop dies (REL-025), NATS host cannot start (REL-031), inbox records success before the handler (REL-029), PG outbox double-publishes (REL-027) | **PARTIAL** for EF + Kafka/NATS if WP-09/10/11/13/14 deliver; **NOT SUPPORTED** for Mongo + any transport (GAP-405) | GAP-403 (outbox rows lost silently), GAP-404, GAP-405, GAP-406 (scheduled/TTL options ignored), GAP-409, GAP-410 | L |
| S4 high-throughput read-heavy | **NOT SUPPORTED**: compiled-query path broken (REL-002/003/005), cache key leak and Count/Any bugs (REL-019/020/022/023), no stampede protection (REL-021) | **PARTIAL**: aggregate caching only with a per-aggregate serializer (ADR-REL-004 option B), no invalidation on write, no read-model support, Dapper still alpha | GAP-411, read models/projections absent | M (invalidation) to L (read-model support) |
| S5 event-sourced domain | **NOT SUPPORTED**: 4 interfaces, no implementation (ContractMatrix §6 NSC) | **NOT SUPPORTED**: no WP implements anything; ADR-REL-010 proposes a contracts-only tier | GAP-412 | XL for a real event store; S to fix the contracts |
| S6 highly available distributed | **NOT SUPPORTED** | **NOT SUPPORTED** overall (multi-instance basics PARTIAL: outbox claiming WP-09, cross-instance cache invalidation WP-12) | GAP-410, GAP-415 (no sagas, scheduler, distributed lock; tenancy NSC), GAP-406, GAP-416 | XL (or declare NSC: S) |

Verdict definitions: SUPPORTED = a consumer can compose it through public registrations and the advertised behavior holds;
PARTIAL = holds for a subset or needs consumer-written infrastructure; NOT SUPPORTED = broken, missing, or CRITICAL defects open.

## 2. Findings

### GAP-401: The EF multi-context unit of work drops writes silently or always fails. The recovery plan assigns the fix to an ADR that does not address it.
- **Severity:** CRITICAL. **Evidence:** EXECUTED (experiment E) + STATIC.
- **Location:** `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/MultiContextUnitOfWork.cs:34,55-66`;
  `EfPersistenceBuilder.cs:157-159` (a context is enlisted only when one of its repositories is resolved);
  `DependencyInjection.cs:203-206` (`optionsLifetime: Singleton`).
- **Observed:** two contexts (`AppDb`, `BillingDb`), both `.EnlistInMultiContextUnitOfWork()`, `ITransactionalUnitOfWork`
  forwarded to `ITransactionalEFUnitOfWork`, which is what WP-02c will do. A command handler writes one row to each context.
  - Only `AppDb` was enlisted before `Send`: `ok=True productRows=1 invoiceRows=0`. The command reports success and the
    `BillingDb` write is never saved. `ExecuteInTransactionAsync` snapshots `DbContexts.ToList()` at line 34, so a context
    enlisted during the operation is neither joined to the transaction nor saved.
  - Both contexts enlisted before `Send`: `ok=False … The specified transaction is not associated with the current
    connection`. Each context owns its own `DbConnection`, so `UseTransactionAsync` (line 57) cannot work.
  - `AddEfPersistence` forces singleton `DbContextOptions` (REL-052 fix), so a consumer cannot supply a per-scope shared
    `DbConnection` through the builder. Cross-context atomicity therefore cannot work through the framework's own
    registration.
- **Expected:** every enlisted context joins one transaction, or the composition is rejected. A command never reports
  success after a write was discarded.
- **Why it matters:** S2 (per-module DbContext). It is silent data loss with success reported.
- **How to verify:** `dotnet run` in `verify/R4-range/s1s3` (lines prefixed `E`).
- **Recommended correction:** decide the contract explicitly.
  - (a) Enlist every context that called `.EnlistInMultiContextUnitOfWork()` at transaction start, require one shared
    connection per scope, and fail fast at composition if the contexts cannot share one.
  - (b) Or declare cross-context atomicity NSC and allow one transactional context per command.
  - In both cases, never save a subset.
- **Dependencies / related:** REL-041. Its atomicity part is assigned to ADR-REL-007 (ADR-REL-013 "Out of scope"), but
  ADR-REL-007 (Proposed) covers only REL-006/007/017 and never mentions multi-context. So the gap has no owner in the recovery
  plan. The register should widen REL-041 or add a new entry. WP-06.

### GAP-402: `TransactionBehavior` over the EF transactional unit of work fails every command unless a repository was resolved before `Send`
- **Severity:** HIGH. **Evidence:** EXECUTED (experiment C).
- **Location:** `MultiContextUnitOfWork.cs:36-37`; `EfPersistenceBuilder.cs:157-159`; `Application/Behaviors/TransactionBehavior.cs:40,77-90`.
- **Observed:** MediatR resolves the handler (and therefore its repositories) inside the innermost delegate, after
  `TransactionBehavior` has called `ExecuteInTransactionAsync`. No context is enlisted yet, so the call throws and the behavior
  maps the exception to `CriticalUnknown`. Result: `ok=False rowsInDb=0 Failed to persist changes. | inner=No DbContexts
  registered in scope.` Resolving `IRepository<,>` in the scope before `Send` makes it succeed (`ok=True rowsInDb=1`).
- **Expected:** `.AddTransactions()` with EF works for the ordinary endpoint shape (`ISender` injected, handler injects
  repositories).
- **Why it matters:** this is S1/S2's main command path after WP-02c. EF's only `ITransactionalUnitOfWork` is
  `MultiContextUnitOfWork` (ADR-REL-013 forwards it on `.EnlistInMultiContextUnitOfWork()`). As planned, WP-02c ships a pipeline
  that fails 100% of commands.
- **How to verify:** experiment C. A WP-02c composition test must `Send` a command, not only build the container.
- **Recommended correction:** the same eager enlistment as GAP-401(a). Add an acceptance criterion to FS-REL-02c ("a command
  whose handler injects an EF repository commits through `.AddTransactions()`").
- **Related:** REL-037, ADR-REL-013 (ITransactionalUnitOfWork forwarding), FS-REL-02c.

### GAP-403: Outbox rows are silently lost when an `IDbContextFactory<TContext>` is registered
- **Severity:** CRITICAL. **Evidence:** EXECUTED (experiment D) + STATIC.
- **Location:** `EntityFramework/UnitOfWork.cs:29-37` (uses the factory when one is registered);
  `EDA.Outbox.EntityFramework/OutboxModelExtensions.cs:45-48` (the outbox binds the scoped `TContext`);
  `EfOutboxStore.cs:80` (enqueue only adds to the change tracker); `EntityFramework/DependencyInjection.cs:166-170`
  (`AddValidationMode` itself registers `AddDbContextFactory<TContext>()` when the flag is on).
- **Observed:**
  - Without a factory: `uowContextIsScopedContext=True … productRows=1 outboxRows=1`.
  - With `services.AddDbContextFactory<AppDb>(…)` (a common consumer pattern, or the framework's own validation mode):
    `uowContextIsScopedContext=False enqueue=True savedEntries=1 => productRows=1 outboxRows=0`. The aggregate commits, the
    event disappears, and every call reports success.
- **Expected:** the repository unit of work and the outbox store share one context, as the `AddEfOutboxStore` XML doc promises.
- **Why it matters:** S3. Silent loss of integration events, which is what the outbox exists to prevent.
- **How to verify:** experiment D.
- **Recommended correction:** `UnitOfWork<TContext>` always uses the scoped `TContext`. A factory-created context is never a
  unit of work. This is an L1 defect fix (§R.2). Register it in DefectRegister.md with a repro.
- **Related:** REL-052 (same factory registration), WP-09. Not registered.

### GAP-404: Domain events have no path to the outbox, and the framework's own analyzer rejects the sanctioned path
- **Severity:** HIGH. **Evidence:** STATIC + EXECUTED (analyzer build).
- **Location:**
  - `Domain/Aggregates/AggregateRoot.cs:25,46`: nothing in `src/` reads `DomainEvents` or calls `ClearDomainEvents`.
  - `Application/Abstractions/IDomainEventCollector.cs`, `IDomainEventDispatcher.cs` and `IOutboxWriter.cs`: no implementation
    in `src/`.
  - `Analyzers/DSR0007_DomainEventDispatcherBoundaryAnalyzer.cs:29-39,152-157`.
  - `Domain/Events/IDomainEventDispatcher.cs:10`.
- **Observed:**
  - (1) `IDomainEventCollector` documents "Repositories push raised events here", but no repository does, and no interceptor or
    behavior collects `AggregateRoot.DomainEvents`.
  - (2) No implementation ships for the collector, the dispatcher or `IOutboxWriter`.
  - (3) A consumer dispatcher of the exact shape DSR0007's own message and its `Allows_…OutboxWriter` test call correct fails
    the build with 5 × `error DSR0007`. The allow-list prefix `Dsr.Architecture.Application.Abstractions` never matches the
    real assembly name `Dsr.Architecture.Application`. Even the implemented interface is flagged. The unit test passes only
    because its harness references no Dsr assemblies.
  - (4) `using Dsr.Architecture.Application.Abstractions; using Dsr.Architecture.Domain.Events;`, as written in the analyzer
    test, gives `CS0104` ambiguous `IDomainEventDispatcher`. Two interfaces with the same name and different signatures exist.
- **Expected:** raising a domain event in an aggregate leads, through framework components, to an outbox row in the same
  transaction, or the docs state that this is consumer-built.
- **Why it matters:** S2/S3 (the DDD → EDA story the README sells). It also hurts AI usability: an agent following the analyzer
  message cannot compile.
- **How to verify:** `dotnet build` in `verify/R4-range/dsr0007`.
- **Recommended correction:**
  - Fix the DSR0007 allow-list (assembly `Dsr.Architecture.Application`, plus the EDA.Abstractions outbox contract).
  - Remove or rename `Domain.Events.IDomainEventDispatcher` (2.0 contract change, ADR).
  - Ship one default collector: the EF repositories `Add`/`Update` collect events. Ship one dispatcher that maps through a
    consumer-supplied `IDomainEvent → IIntegrationEvent` mapping into `IEventBus`, as an optional bridge package.
- **Related:** REL-037 (registration part only). WP-02c makes dispatch opt-in but ships no implementation. Not covered by any WP.

### GAP-405: Two disjoint outbox models. Mongo cannot back the EDA bus
- **Severity:** HIGH. **Evidence:** STATIC.
- **Location:** `EDA/Configuration/EdaServiceCollectionExtensions.cs:100-109` (`IEventBus` requires `IOutboxStore`);
  `EDA.Outbox.EntityFramework/EfOutboxStore.cs:17` (the only `IOutboxStore`);
  `Persistence.Mongo/Outbox/*` (separate `IOutboxRepository`, `OutboxDispatcher`, `IOutboxMessageHandler`, own options and
  message schema; `DependencyInjection.cs:111-133`).
- **Observed:** Mongo + Kafka/NATS/InMemory through `AddEda` needs a consumer-written `IOutboxStore`. The Mongo outbox
  publishes through a consumer-written `IOutboxMessageHandler`, outside the EDA envelope, serializer, topic routing and
  telemetry. FS-REL-09 keeps "Mongo outbox: the same state machine" in the Mongo package (ADR-REL-001:45). It is still a
  second dispatcher.
- **Expected (Cardinal Rule 4 in spirit):** the EDA bus works over every persistence provider that claims outbox support.
- **Why it matters:** S3 with Mongo.
- **Recommended correction:** a Mongo `IOutboxStore` (session-bound) in an optional package, with the Mongo-specific outbox
  folded into it. Or declare Mongo + EDA NSC in ContractMatrix. Effort L.
- **Related:** REL-042, WP-02d, WP-09, ADR-REL-001.

### GAP-406: `PublishOptions.ScheduledAtUtc` and `TimeToLive` are documented but have no effect
- **Severity:** HIGH. **Evidence:** STATIC.
- **Location:** `EDA.Abstractions/Bus/PublishOptions.cs:9-17`; `EDA/Bus/EnvelopeFactory.cs:44-68`.
  - `ScheduledAtUtc` is read nowhere in `src/` (grep).
  - `ExpiresAtUtc` is only copied into broker headers (`KafkaMessageMapper.cs:131`, `NatsMessageMapper.cs:78`); no dispatcher
    or consumer checks it.
- **Observed:** a "delayed delivery" publish is sent immediately, and an expired message is still delivered and handled.
- **Why it matters:** S6 scheduling (for example, a timeout message fires at once). The result is silently wrong timing.
  `tests/` has no reference to either option.
- **Recommended correction:** remove both from the 2.0 surface (S). Or implement them: `NextAttemptAtUtc` already exists in
  the EF outbox, so delayed release can reuse it, and TTL becomes a consumer-pipeline drop with a metric (M).
- **Related:** none.

### GAP-407: A consumer that references only `Dsr.Architecture.Application` 2.0.0 fails restore (NU1605)
- **Severity:** MEDIUM. **Evidence:** EXECUTED.
- **Location:** `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/*.csproj` (`Version="10.0.*"`, packed as `>= 10.0.15`)
  versus `Application.csproj` (`10.0.3`). There are 19 floating `10.0.*` references across `src/**/*.csproj`.
- **Observed:** `error NU1605: Degradación del paquete detectada: Microsoft.Extensions.DependencyInjection.Abstractions de
  10.0.15 a 10.0.3`. A direct reference to 10.0.15 works around it.
- **Why it matters:** S1 first contact, and AI agents adding the package. Dependency floors also change with pack time.
- **Recommended correction:** fixed versions plus `Directory.Packages.props` (Known Debt "no centralized package
  versioning"). Effort S.
- **Related:** REL-043, WP-16.

### GAP-408: The core Application layer hard-depends on MediatR 14.0.0, which is licensed RPL-1.5 or commercial
- **Severity:** HIGH (adoption and legal; maintainer decision). **Evidence:** STATIC.
- **Location:** `Application.csproj` (`MediatR 14.0.0`); `EDA.csproj` (the same); the cached package's `LICENSE.md` reads
  "Reciprocal Public License 1.5 … If you do not wish to release the source … License Agreement";
  `nuspec requireLicenseAcceptance=true`.
- **Observed:**
  - Every Application consumer inherits this licence obligation, and so does every Kafka/NATS service (EDA → Application).
  - The README and the Application README say only "MIT".
  - `docs/Refactors/Application/ReviewReport.md:444-447` claims "v14 is the last fully-free version". The package itself
    contradicts that: a stale claim.
- **Why it matters:** S1 ("simple app") and the general-purpose claim.
- **Recommended correction:** state the licence in the package READMEs now (S). Decide by ADR whether to replace MediatR with
  an internal dispatcher (L) before 2.0 freezes `IUseCase : IRequest`. Confirm the licence reading with counsel.
- **Related:** none in the register.

### GAP-409: `Infrastructure.EDA → Application` exists only for code that is never registered
- **Severity:** MEDIUM. **Evidence:** STATIC.
- **Location:** `EDA.csproj` ProjectReference to Application. The users are `Consumers/MediatorConsumerDispatcher.cs:17` and
  `Idempotency/OutcomeIdempotencyStore.cs:15`; neither is registered anywhere in `src/` (grep). `Bus/EventBus.cs:193` uses
  FluentValidation directly.
- **Observed:** a Kafka-only worker over Mongo transitively receives MediatR, FluentValidation, Persistence.Abstractions and EF
  Core (the last through Domain.Specifications, known debt).
- **Why it matters:** S3 footprint. It also forces GAP-408 onto every transport.
- **Recommended correction:** move the two types to an optional `EDA.Application` bridge package, or delete them (dead code
  inside a FeatureSpec scope, §R.3). Effort S.
- **Related:** FS-ARCH-C-01 (the reverse edge, Application → EDA.Abstractions).

### GAP-410: Idempotency and inbox are not multi-instance capable
- **Severity:** MEDIUM. **Evidence:** STATIC.
- **Location:** `EDA/Idempotency/OutcomeIdempotencyStore.cs:10-17` (the only `IIdempotencyStore`: an in-process
  `ConcurrentDictionary`, unregistered); `IEdaBuilder.AddInbox<TInboxStore>` (`IEdaBuilder.cs:83`), for which no store ships.
- **Observed:** `IdempotencyBehavior` deduplicates only within one process. FS-REL-11 ships an EF inbox store only (no Mongo
  store).
- **Why it matters:** S3/S6 with more than one replica.
- **Recommended correction:** EF and Redis `IIdempotencyStore` implementations in optional packages (M). Mark the in-memory
  store "single-instance/testing" in its type name or docs.
- **Related:** WP-11 (inbox only).

### GAP-411: The cache is never invalidated by writes
- **Severity:** MEDIUM. **Evidence:** STATIC.
- **Location:** `Infrastructure.Caching/DependencyInjection.cs:168-200` decorates `IReadRepository` only; no type in
  Caching references `IWriteRepository` (grep). ADR-REL-013:408: in unified mode, reads through `IRepository` are not cached.
- **Observed:** a write through `IRepository/IWriteRepository` leaves cached reads stale until TTL, and FS-REL-12's acceptance
  criteria do not cover write-side invalidation. A handler that injects `IRepository<,>` (the unified registration) bypasses the
  cache entirely.
- **Why it matters:** S4 correctness.
- **Recommended correction:** a write-side decorator (or `WithCaching()` on the unified registration) that bumps the aggregate's
  version key (the version provider already exists). Effort M.
- **Related:** WP-12, ADR-REL-004.

### GAP-412: The event-sourcing contracts are duplicated and internally inconsistent
- **Severity:** MEDIUM. **Evidence:** STATIC.
- **Location:**
  - `EventSourcing/IEventStore.cs`: keyed by `Guid`, no stream position, no event-type metadata.
  - `EventSourcing/Abstractions/Repositories/IEventSourcedRepository.cs` (namespace `Dsr.Architecture.Domain.Abstractions.Repositories`)
    and `Persistence.Abstractions/IEventSourcedRepository.cs`: an identical interface in two packages, generic `TId`. Neither
    has an implementation.
  - `ISnapshotStore.cs`: no version, no `CancellationToken`.
  - `IEventUpcaster.cs`: object-to-object, no type or version routing.
  - `AggregateRoot` has no apply/rehydrate mechanism.
- **Why it matters:** S5. The package description advertises "loading and persisting aggregates as event streams with
  optimistic concurrency". A consumer can implement the interfaces, but the `Guid` versus `TId` mismatch forces casts.
- **Recommended correction:** keep the contracts-only tier (ADR-REL-010). Delete one of the two `IEventSourcedRepository`s,
  align the key type and add a version/position to the snapshot and load APIs before 2.0 (S). A persistent store is XL.
  Compared with Marten/EventStoreDB, building one is not justified without a consumer need (OPINION).
- **Related:** ContractMatrix §6 (NSC), CORRECTNESS-002.

### GAP-413: The compiled-query pipeline is mandatory, and omitting it passes `ValidateOnBuild`
- **Severity:** LOW. **Evidence:** EXECUTED (experiment F).
- **Location:** `EfPersistenceBuilder.cs:111,129` (factory lambdas resolve `ICompiledSpecificationExecutor`).
- **Observed:** `AddEfPersistence(...).AddRepository<,>()` without `AddCompiledQueriesPersistence()`: `build=ok`, then
  `InvalidOperationException: No service for type ICompiledSpecificationExecutor` on first resolve. S1 cannot opt out of the
  compiled/shadow/canary machinery, which is the broken REL-002 path today.
- **Recommended correction:** the builder registers the default executor (TryAdd), or a closed probe registration makes
  `ValidateOnBuild` fail (the ADR-REL-013 probe pattern). Effort S.

### GAP-414: No modular-monolith primitives beyond the one-owner rule
- **Severity:** MEDIUM. **Evidence:** STATIC.
- **Location:** `Persistence.Abstractions/RepositoryRegistration.cs:38` (an aggregate is owned by one context: good).
  ADR-REL-013 says "one transactional unit of work per container". The Analyzers ship no module-boundary rule (DSR0005,
  DSR0007, DOM_001, RES_001/002 only).
- **Observed:** modules cannot have their own transactional unit of work (registration throws on a second one), cross-module
  transactions are broken (GAP-401), and module isolation is not enforceable by the framework.
- **Recommended correction:** decide by ADR. Either "one transaction = one context" (simplest, matches common practice,
  OPINION) with per-module keyed UoW, or fix GAP-401. Effort M.

### GAP-415: S6 coordination primitives are absent
- **Severity:** MEDIUM (claim versus capability). **Evidence:** STATIC (grep: no Saga, ProcessManager, distributed lock, leader
  election or rate limiter in `src/`; tenancy NSC confirmed, `RootCauses.md:53-65`).
- **Observed:** the README's "highly distributed, highly available" range has no sagas, timeouts or scheduling (GAP-406), no
  leader election for singleton hosted services, and no bulkhead or rate limiting. Resilience is Polly in Mongo only
  (`MongoResiliencePolicy.cs`) plus an EF circuit breaker that is inert by default (REL-045).
- **Recommended correction:** WP-17 should state these as NSC (S). Do not build them speculatively (§D.1 removal bias).

### GAP-416: Mongo registers an unkeyed Polly `IAsyncPolicy` singleton
- **Severity:** LOW. **Evidence:** STATIC.
- **Location:** `Persistence.Mongo/DependencyInjection.cs:60` (`TryAddSingleton<IAsyncPolicy>`).
- **Observed:** if a consumer registers any `IAsyncPolicy` first, the Mongo repositories silently use it; if Mongo registers
  first, the consumer's code receives Mongo's policy.
- **Recommended correction:** a keyed service or a Mongo-specific wrapper type. Effort S.

## 3. Per-scenario detail (exact consumer steps)

### S1: simple CRUD monolith
**Minimum packages:**
- Without the Application pipeline: `Dsr.Architecture.Infrastructure.Persistence.EntityFramework` (pulls Persistence.Abstractions,
  Domain.Specifications, Domain, Result, TryCatch, EF Core Relational) plus `Dsr.Architecture.Api` and the EF provider package.
- With the pipeline, add `Dsr.Architecture.Application`. That brings MediatR 14 (GAP-408), FluentValidation, EDA.Abstractions,
  Observability, and (via Domain.Specifications) EF Core even for a Mongo app. EXECUTED: the transitive closure of an
  Application-only project contains `Microsoft.EntityFrameworkCore/10.0.3`, `MediatR/14.0.0` and
  `Dsr.Architecture.Infrastructure.EDA.Abstractions/1.0.0`.

**Registration (today):**
1. `services.AddEfPersistence<AppDb>(o => o.UseSqlServer(cs))` (`EF/DependencyInjection.cs:193`), then `.AddRepository<Guid, Order>()`
   (`EfPersistenceBuilder.cs:41`) per aggregate.
2. `services.AddCompiledQueriesPersistence(configuration)` (`:48`). It is mandatory (GAP-413). Feature flags come from
   `FeatureFlags:Persistence`.
3. Optional pipeline: `services.AddDsrApplication(configuration, assemblies)` (`Application/DependencyInjection.cs:21`). It binds
   `Application:Pipeline` and `Application:LoggingRedaction`, and registers 8 behaviors. Every `ICommand<T>` then needs
   `ITransactionalUnitOfWork`, `IDomainEventCollector` and `IDomainEventDispatcher`, which have no framework implementation.
   EXECUTED (B): `Send` throws `Unable to resolve … IDomainEventCollector` (REL-037).
4. `services.AddOutcomeProblemDetails()` (`Api/DependencyInjection/AddOutcomeProblemDetails.cs:22`), and
   `outcome.ToHttpResult()` in minimal-API endpoints (`OutcomeHttpResultExtensions.cs:22-39`).

**Base types and hosted services:**
- Aggregates inherit `AggregateRoot<TId>` and implement `IAggregateRoot<TId>` (builder constraint). EF mapping must `Ignore`
  `Validator` and `DomainEvents`; this was required in the experiment.
- Hosted services: none by default. Shadow-mode, verification and warm-up hosted services are opt-in.

**Does the framework force distributed complexity?**
- On registrations: no. EDA, outbox, caching and Observability hosted services are opt-in, and a CRUD app can skip Application.
- On dependencies: yes, once Application is used. MediatR and EDA.Abstractions are compile-time dependencies, and
  `AddDsrApplication` calls `AddDsrObservability()` unconditionally (harmless: one singleton).

**Status:**
- EXECUTED (A): add + `SaveChangesAsync` + `GetByIdAsync` succeed on SQLite, and `ListAsync(spec)` fails (REL-002).
- After WP-02c/03, repository CRUD should work. With `.AddTransactions()`, GAP-402 breaks every command unless fixed.
  Verdict after recovery: PARTIAL.

### S2: modular monolith
**Steps:**
- One `AddEfPersistence<ModuleXDb>(…)` per module, each with `.EnlistInMultiContextUnitOfWork()` to take part in
  `TransactionBehavior`.
- The one-owner rule prevents two modules registering the same aggregate (good).
- In-process integration events: `services.AddEda("bus", b => b.AddOutbox<…>().MapEvent<…>().MapConsumer<…>())` plus
  `services.AddInMemoryEda(o => …)` (`InMemoryEdaExtensions.cs:27`).
  - `IEventBus.PublishAsync` always goes through `IOutboxStore` (`EventBus.cs`, `EnqueueWithInstrumentationAsync`), so even
    in-process delivery needs a DB outbox, the `OutboxDispatcher` hosted service (polling) and `AddEfOutboxStore<TContext>()` +
    `modelBuilder.ApplyEdaOutboxConfiguration()`.
  - `IEventContextAccessor` must be consumer-registered until WP-02d (REL-036).

**Status:**
- Multi-context transactions: CRITICAL loss or failure (GAP-401).
- Domain → integration event bridge: consumer-built and analyzer-blocked (GAP-404).
- InMemory dispositions are dropped (REL-030).

**Verdict:** NOT SUPPORTED today; PARTIAL after recovery (single shared context only).

### S3: microservice with reliable messaging
**Steps (EF + Kafka):**
- `AddEfPersistence<AppDb>` and `AddEfOutboxStore<AppDb>()` (`OutboxModelExtensions.cs:39`), with `ApplyEdaOutboxConfiguration()`
  in `OnModelCreating`.
- `services.AddEda("orders", b => { b.AddOutbox<…>(); b.AddTransport<KafkaTransportBuilder>(k => …); b.MapEvent<OrderPlaced>(…); b.MapConsumer<OrderPlaced, Handler>(); })`.
  `AddEda` is at `EdaServiceCollectionExtensions.cs:37`, `IEdaBuilder` at `IEdaBuilder.cs:52-89`, and Kafka has no
  `AddKafka` (it uses `AddTransport<KafkaTransportBuilder>`). NATS uses `AddNats(b => …)` (`NatsTransportBuilder.cs:137`).
- Hosted services that run: `EdaStartupValidator` (inserted first), `OutboxDispatcher`, and `KafkaConsumerHost` or
  `NatsStartupHostedService`.

**Present and working:**
- Envelope, serializer and topic routing; W3C trace headers propagated (`KafkaMessageMapper.cs:83,196`); `EdaActivitySource`
  and meters; composition-time validation.

**Broken:**
- Kafka consume (REL-025), NATS start (REL-031), inbox ordering (REL-029), PG double-publish (REL-027), dead-letter after
  about 8 s of outage (REL-028), unbounded retry/seek (REL-033), no health checks for loops (REL-034).
- Silent outbox loss with a factory (GAP-403).
- Mongo is not usable with the bus (GAP-405).

**Missing:**
- Inbox store (WP-11: EF only), distributed idempotency (GAP-410), broker health checks (WP-14).
- The only `IHealthCheck` in `src/` is `CacheHealthCheck`, and it is not registered by any extension (grep).

**Verdict:** NOT SUPPORTED today; PARTIAL after recovery (EF only, minus GAP-403/404/406).

### S4: high-throughput read-heavy
**Steps:**
- `AddCompiledQueriesPersistence` (default executor `AutoCompiledSpecificationExecutor`, optional bounded cache via
  `FeatureFlags:Persistence:UseBoundedCache`), plus `AddCachingInfrastructure(configuration)` (needs
  `ConnectionStrings:RedisConnection`, `Caching/DependencyInjection.cs:37`) and `AddCachedReadRepository<TId,TAggregate>()`
  (`:168`; becomes `.WithCaching()` in WP-02b).
- Dapper: `AddDapperPersistence<TContext>(o => o.ConnectionString = …)` (`Dapper/DependencyInjection.cs:22`).
- Hosted services: `InvalidationCoordinator` when distributed invalidation is on, and `ScheduledWarmer` when configured.

**Status:**
- All core paths are BROKEN today (REL-002/003/005, 019–024, 039, 044; Dapper 012–016).
- After WP-12, keys, fail-open and single-flight should be correct. Remaining:
  - invalidation on write (GAP-411);
  - per-aggregate serializer requirement (ADR-REL-004 B);
  - read models are not supported: every repository is constrained to `AggregateRoot<TId>` (`DapperPersistenceBuilder.cs:33`,
    `EfPersistenceBuilder.cs:43`), so a denormalized read table cannot use specs, caching or Dapper repositories without
    pretending to be an aggregate. There is no projection/denormalizer infrastructure (grep "ReadModel": none).

**Verdict:** NOT SUPPORTED today, PARTIAL after recovery.

### S5: event-sourced domain
**Present:**
- `IEventStore`, `ISnapshotStore<T>`, `IEventUpcaster` and `IEventSourcedRepository<T,TId>` (two copies).
- An `InMemoryEventStore` exists only in `tests/Dsr.Architecture.Eda.Tests/Infrastructure/InMemoryEventStore.cs`.

**Absent:** persistent stores, projections, subscriptions or catch-up, global ordering, an upcaster pipeline, aggregate
rehydration, and registration extensions.

**Concurrency:** `expectedVersion` in the signature only. The package is outside the `.sln`.

**Verdict:** NOT SUPPORTED, now and after recovery. No WP implements it; GAP-412.

### S6: highly available distributed system
**Multi-instance:**
- Outbox claiming is broken on PostgreSQL (REL-027) and fixed by WP-09.
- Cross-instance cache invalidation is broken (REL-024) and fixed by WP-12.
- Idempotency is in-process only (GAP-410).

**Resilience:** Polly (v7-style `IAsyncPolicy`) only in Mongo (`MongoResiliencePolicy.cs`, `DependencyInjection.cs:60`,
GAP-416). The EF circuit breaker is inert by default (REL-045). The caching breaker is shared (REL-022).

**Absent:** sagas/process managers, scheduling (GAP-406), leader election, and rate limiting.

**Multi-tenancy:** confirmed not a feature. `tenant` appears only as a pass-through envelope header (`EnvelopeHeaders.cs:36`,
`KafkaHeaderKeys`, `NatsHeaderKeys`); no tenant accessor or query filter; ContractMatrix §5 NSC.

**Verdict:** NOT SUPPORTED, now and after recovery.

## 4. Comparison with established practice (all OPINION)
- **Ahead:**
  - Outcome/ErrorCatalog with analyzers (DSR_RES_001/002) is stricter than eShop or the Ardalis template.
  - The envelope design (schema version, causation, traceparent, idempotency key) and composition-time EDA validation match
    MassTransit/Wolverine's better practices.
  - The one-owner repository rule is a cheap module guard that ABP lacks.
- **Behind:**
  - Wolverine and MassTransit ship a transactional outbox/inbox that works with the EF/Marten unit of work out of the box,
    including the domain-event → outbox bridge (GAP-404). NServiceBus ships sagas, delayed delivery and timeouts.
  - Marten gives event store, projections and upcasting; S5 here is a placeholder.
  - ABP ships multi-tenancy, distributed locks and background job scheduling.
- **Unnecessary complexity for the range it delivers:**
  - Shadow/canary/validation-mode executors inside the mandatory EF read path (GAP-413).
  - Two outbox models (GAP-405).
  - Two `IDomainEventDispatcher`s and two `IEventSourcedRepository`s.
  - An EDA → Application edge for dead code (GAP-409).
  - A multi-context unit of work that cannot work with the framework's own registration (GAP-401).
  - The Ardalis/eShop practice of one DbContext per bounded context and one transaction per context avoids the whole class
    of GAP-401/402.

## 5. Facts, opinions, recommendations
**FACTS (evidence above):**
- GAP-401, 402, 403, 407, 413 and the DSR0007/CS0104 parts of GAP-404 are EXECUTED on this commit's packages. The rest is STATIC
  with file:line.
- The recovery program closes the registered REL defects for S1/S3/S4, but none of GAP-401…416 has a WP, and the multi-context
  atomicity question points to an ADR (ADR-REL-007) that does not cover it.

**ARCHITECTURAL OPINIONS:**
- The framework is today a strong S1–S2 kernel (Outcome, specs, aggregates, EF) with S3 infrastructure that is mostly
  designed but not yet working.
- S4–S6 claims exceed what exists.
- The domain-event → outbox bridge is the missing keystone that would make S2/S3 coherent.

**STRATEGIC RECOMMENDATIONS (priority order):**
1. Register GAP-401, 402 and 403 as REL entries with the experiments as repros. Add the GAP-402 acceptance criterion to
   FS-REL-02c, and an owner for multi-context semantics (extend ADR-REL-007 or a new ADR).
2. Decide GAP-408 (MediatR licence) by ADR before the 2.0 surface freezes.
3. Fix DSR0007 and ship a default domain-event collector/dispatcher bridge (GAP-404). Without it, the outbox is unreachable
   from the domain model.
4. WP-17 declares S5 contracts-only and S6 primitives, Mongo + EDA and tenancy NSC, and removes `ScheduledAtUtc`/`TimeToLive`
   unless implemented (GAP-405/406/415).
5. Cut EDA → Application (GAP-409) and pin versions (GAP-407): both S, both reduce S1/S3 footprint.

## 6. Executed
All commands ran from `../dsr-deep-review-scratch/verify/R4-range/`; packages came from the local feed and
cache (`nuget.config` adapted).
1. `s1s3`: `dotnet restore`. OK.
2. `s1s3`: `dotnet build -v q`. OK after one fix (`Error.Cause`).
3. `s1s3`: `dotnet run --no-build`. Output:
   - `A add=True saved=1 list.IsSuccess=False errors=1 byId=True`
   - `B threw InvalidOperationException: Unable to resolve service for type '…IDomainEventCollector' while attempting to activate '…DomainEventDispatchBehavior…'`
   - `C resolveRepoFirst=False ok=False rowsInDb=0 Failed to persist changes. | inner=No DbContexts registered in scope.`
   - `C resolveRepoFirst=True ok=True rowsInDb=1`
   - `D withFactory=False uowContextIsScopedContext=True enqueue=True savedEntries=2 => productRows=1 outboxRows=1`
   - `D withFactory=True uowContextIsScopedContext=False enqueue=True savedEntries=1 => productRows=1 outboxRows=0`
   - `E resolveBoth=False ok=True productRows=1 invoiceRows=0`
   - `E resolveBoth=True ok=False productRows=0 invoiceRows=0 Failed to persist changes. | The specified transaction is not associated with the current connection…`
   - `F build=ok threw InvalidOperationException: No service for type '…ICompiledSpecificationExecutor' has been registered.`
4. Asset inspection: the `s1s3` closure resolves `Microsoft.Extensions.DependencyInjection.Abstractions/10.0.15`, and the
   Application-only closure includes EF Core 10.0.3, MediatR 14.0.0 and EDA.Abstractions 1.0.0.
5. `dsr0007`: `dotnet build` with Application 2.0.0 + Analyzers 1.0.0. Results, in order:
   - `NU1605` (GAP-407);
   - after adding a direct reference, `CS0104` ambiguous `IDomainEventDispatcher`;
   - after qualifying the name, 5 × `error DSR0007` on the sanctioned `IOutboxWriter` dispatcher.
6. `cat nuget-cache/mediatr/14.0.0/LICENSE.md`: RPL-1.5 or commercial licence text.
7. SQLite temp files removed (`rm -f $TMPDIR/r4-*.db`).

**Not run:** Docker/Testcontainers (no broker or Redis experiments; S3/S4 broker and cache behavior rely on the register's
EXECUTED evidence).

`docker ps` at the end:
```
c8fee1369378 testcontainers/ryuk:0.14.0 testcontainers-ryuk-1d907ffe-2f34-41ad-b916-5e22472f967c
```
This container was not started by R4. It belongs to the in-progress test run.
