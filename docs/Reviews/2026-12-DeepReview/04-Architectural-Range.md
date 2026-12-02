# 04 — Fitness for the Full Architectural Range (R4)

Commit `7ae88d4`. Full area report: [annex/area-reports/R4-range.md](annex/area-reports/R4-range.md).
Evidence for each scenario combines:
- R4 code reading and probes (`verify/R4-range/`);
- the R7 agent experiments (E1 = S1, E2 = S3, E3 = S2; see [05](05-AI-Friendliness.md));
- the defect register, plus the cross-checks in [02](02-Defect-Candidates.md).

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


**R7 corroboration (EXECUTED):**

| Experiment | Outcome | How it got there |
|---|---|---|
| S1 (E1) | 13/13 green | Bypassed the EF list path and hand-built 3 seams |
| S2 (E3) | 7/7 green | Shared the physical connection manually, enlisted contexts eagerly, disabled inbox dedup, suppressed DSR0007 |
| S3 (E2) | 3/4 | Replaced the Kafka consumer host; caching an aggregate failed |

The matrix's "NOT SUPPORTED today" means "not through the framework as shipped". A capable agent can still assemble a working system around it.

## 2. Gap findings

Defect-class gaps carry a CAND id in [02](02-Defect-Candidates.md), where the cross-check result is recorded. The full
blocks are in the annex.

| ID | Sev | Label | Gap | Owner in plan today | Proposed owner |
|---|---|---|---|---|---|
| GAP-401 → CAND-301 | CRITICAL | EXECUTED + XCHK | Multi-context UoW commits a subset and reports success, or always fails | **none** (ADR-REL-007 does not cover it) | new ADR + FS-DR-08 |
| GAP-402 → CAND-302 | HIGH | EXECUTED ×5 | Every command fails under `TransactionBehavior` over EF | WP-02c (would ship it broken) | WP-02c acceptance |
| GAP-403 → CAND-303 | CRITICAL | EXECUTED + XCHK | Outbox row lost when an `IDbContextFactory` is registered | none | WP-09 prerequisite (L1) |
| GAP-404 | HIGH | STATIC + EXECUTED | Domain events have no path to the outbox; seams have no implementation; DSR0007 rejects the sanctioned path | partly WP-02c/02d (registration only) | FEAT-701 |
| GAP-405 | HIGH | STATIC | Two disjoint outbox models; Mongo cannot back the EDA bus | none | decision: NSC in 2.0 (07 §2) |
| GAP-406 → CAND-306 | HIGH | EXECUTED + XCHK | `ScheduledAtUtc`/`TimeToLive` have no effect | none | FS-DR-05 (remove) |
| GAP-407 → CAND-307 | HIGH | EXECUTED | Application-only restore fails (NU1605) | BUILD-DEPS-001 (partial) | FS-DR-04 |
| GAP-408 (= DEBT-306) | HIGH | STATIC | MediatR 14 license | none | ADR (decision D4) |
| GAP-409 | MEDIUM | STATIC | EDA → Application only for unregistered code | FS-ARCH-C (adjacent) | IMP-314 / FS-ARCH-C |
| GAP-410 | MEDIUM | STATIC | Idempotency and inbox not multi-instance capable | WP-11 (EF inbox only) | FEAT-702 |
| GAP-411 | MEDIUM | STATIC | Cache never invalidated by writes | none (FS-REL-12 omits it) | FEAT-706 in WP-12 |
| GAP-412 | MEDIUM | STATIC | Event-sourcing contracts duplicated and inconsistent | CORRECTNESS-002 (packaging only) | FS-DR-05 (contracts fix) |
| GAP-413 | LOW | EXECUTED | Compiled-query pipeline mandatory; omission passes `ValidateOnBuild` | FS-REL-02a-EF-PROBE (adjacent) | FS-REL-02a-EF-PROBE |
| GAP-414 | MEDIUM | STATIC | No modular-monolith primitives beyond the one-owner rule | none | ADR "one transaction = one context" + S2 recipe |
| GAP-415 | MEDIUM | STATIC | S6 primitives absent (sagas, scheduler, locks); tenancy NSC | none | WP-17: declare NSC |
| GAP-416 | LOW | STATIC | Mongo registers an unkeyed Polly `IAsyncPolicy` with `TryAddSingleton` | none | WP-14 |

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

## 5. Strategic reading (OPINION)

- **The framework is closest to its purpose at S1/S2**, once WP-03 (EF reads), CAND-301/302 (unit of work) and FEAT-701
  (domain-event bridge) land. These are the scenarios most consumers start with and most agents will be asked to build.
- **S3 is designed but not working.** The envelope, propagation and composition validation are good. Everything that moves a
  message (outbox claim, Kafka loop, NATS host, inbox) is broken today, and the recovery program already owns most of it. The
  gaps outside the program are CAND-303, GAP-404/405 and FEAT-702.
- **S4–S6 are advertised beyond what exists.** The honest 2.0 position:
  - S4: PARTIAL, after WP-12 + FEAT-706.
  - S5: Contracts-only.
  - S6: Not supported, apart from the multi-instance safety of the outbox and cache.

  The README must say so (WP-17). The alternative is a multi-year build-out (event store, sagas, scheduling) that would compete
  with recovery for the single implementation slot and is not justified by any consumer evidence in this review.
- **"From a simple monolith to a distributed system" is achievable as a direction, not as a 2.0 claim.** The composable-package
  structure supports the range. What breaks the promise today is that the simplest path (S1) does not work out of the box and
  drags MediatR, FluentValidation, EDA.Abstractions and EF Core into every Application consumer (DEBT-311).
