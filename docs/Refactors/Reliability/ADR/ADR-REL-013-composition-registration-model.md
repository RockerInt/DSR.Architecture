# ADR-REL-013: Composition registration model (per-context builders, closed repository registration)

- **Status:** Proposed (Phase A draft). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
- **Date:** 2026-11-29. **Revised:** 2026-11-30 (see Revision 2026-11-30).
- **Recovery program:** docs/Refactors/Reliability/
- **Defects (contract-change parts, decided here):**
  - REL-001: all parts.
  - REL-038: all parts.
  - REL-041: registration parts (`IDbContextAccessor`, EF constructor ambiguity).
  - REL-036: the default `IEventContextAccessor`.
  - REL-037: registration parts (`ITransactionalUnitOfWork`; behaviors whose dependencies have no framework implementation).
  - REL-042: registration parts (captive `IndexInitializer`, `IOutboxMessageHandler`, the duplicate `OutboxDispatcherOptions`).
- **Defects fixed as L1 inside WP-02 (no public-surface change; not decided here):**
  - REL-010.
  - REL-031: DI part.
  - REL-036: the R1 error text and the Kafka validation message.
  - See "Defect classification".
- **Defect parts owned by other ADRs:**
  - REL-041: cross-context atomicity claim → ADR-REL-007.
  - REL-042: index-creation failure visibility → ADR-REL-011.
  - REL-037: error-category loss → ADR-REL-008.
- **Affected packages:**
  - Persistence.EntityFramework, Persistence.Mongo, Persistence.Dapper.
  - Infrastructure.Caching.
  - Infrastructure.EDA (the `IEventContextAccessor` default in `AddEda`).
  - Application (`AddDsrApplication` behavior registration).
  - Persistence.Abstractions (one new public type, `RepositoryRegistration<TId,TAggregate>`).
- **Change level:** §B L3 (public surface change).
- **Public-API impact:** **Breaking.**
  - New per-context builder entry points and per-aggregate registration methods.
  - The old registration methods become `[Obsolete(error: true)]`.
  - Public types change: `IndexInitializer<TContext>` constructor, Mongo `OutboxDispatcherOptions` name.
  - `AddDsrApplication` registers fewer behaviors by default.
- **ApiCompat classification:** Breaking. See Versioning.
- **Must land before 2.0:** Yes (blocks every other WP's composition tests; §R.7).

## Revision 2026-11-30
Status stays **Proposed**. Changes from the 2026-11-29 draft:
- **Defects and Affected packages** now match the classification of the defects WP-02 closes (section "Defect classification").
  - Infrastructure.EDA is **in**: REL-036's default `IEventContextAccessor` changes what `AddEda` registers. ADR-REL-012's table
    already listed EDA, so this ADR was the wrong one.
  - Application is **in** (REL-037). ADR-REL-012's table row is corrected to add it.
  - Persistence.Abstractions is **in** (one new type).
- **Decision:**
  - Option 1 only.
  - Option 3 (model scanning) is deferred to a possible additive minor after 2.0.
  - New entry points return a per-context builder.
- **Specified:**
  - Old methods are `[Obsolete(error: true)]` in 2.0 and removed in 3.0.
  - Per-mode registrations.
  - Duplicate-aggregate rule.
  - EF constructor ambiguity.
  - `IDbContextAccessor`.
  - Unregistered-repository behavior (standard container error).
  - Caching chained on the builder.
  - Composition-test rules.
- **Versioning:** the "EF/Mongo published" reasoning is removed. Published Mongo 1.0.7 is a different design that shares no API
  with this repository (DefectRegister REL-001, EXECUTED 2026-11-30), so the "practical break is small" claim is kept for EF 1.0.5 only.
- **Gate 1 and prerequisites** stated (section "Change level, Gate 1, prerequisites").

## Why an ADR is needed (RootCauses H3)
REL-001 cannot be fixed by a one-line change. `IRepository<TId,TAggregate>` cannot be mapped to
`EFRepository<TContext,TId,TAggregate>` as an open generic, because `TContext` is not inferable. Every fix changes what consumers
call or what the container contains. That is an L3 change.

## Options
1. **Closed registration per aggregate:**
   `services.AddEfPersistence<AppDbContext>(o => …).AddRepository<Guid, Order>()` (and equivalents for Mongo and Dapper).
   - Explicit, ValidateOnBuild-friendly, works with the caching decorator (REL-038).
   - Cost: one line per aggregate.
2. **2-arity adapter types per context:** a generated or closed-generic `EfRepository<TId,TAggregate>` that resolves the single
   registered context through a context-locator service (e.g. `IDbContextResolver<TAggregate>`).
   - Open-generic friendly.
   - Hides which context owns an aggregate, and multi-context setups need a model-based lookup.
3. **Model-scanning registration:** inspect `DbContext.Model` (EF), configured collections (Mongo) or table attributes (Dapper)
   at startup, and register closed types for every mapped aggregate.
   - Zero per-aggregate lines.
   - Requires building a model at registration time (EF), and is opaque.

## Decision proposed: Option 1 only

### Entry points and builders
- **Each provider gets one entry point** that registers the context and its unit of work and returns a per-context builder:
  - `services.AddEfPersistence<TContext>(Action<DbContextOptionsBuilder> options)` → `EfPersistenceBuilder<TContext>`
  - `services.AddMongoPersistence<TContext>(Action<MongoDbContextOptions> options)` → `MongoPersistenceBuilder<TContext>`
  - `services.AddDapperPersistence<TContext>(Action<DapperDbContextOptions> options)` → `DapperPersistenceBuilder<TContext>`
- **`TContext` is bound by the builder.** Every repository registered through a builder is a closed type over that builder's
  `TContext`, which removes the arity problem (REL-001).
- **Multi-context composition** is two or more builders, one per context:
  ```csharp
  services.AddEfPersistence<OrdersDb>(o => …).AddRepository<Guid, Order>();
  services.AddEfPersistence<BillingDb>(o => …).AddRepository<Guid, Invoice>();
  ```
- **Builder members are explicit methods, not flags** (§F.7):
  - Per-aggregate registration (below).
  - EF `.EnlistInMultiContextUnitOfWork()`.
  - Mongo `.WithOutbox<THandler>(Action<MongoOutboxDispatcherOptions>? configure = null)`.
  - Caching (below).

### Repository registration per mode (3d)
A **mode** is the per-aggregate method used. Each method registers **closed** scoped services only:

| Method on the builder | Registers | Implementation |
|---|---|---|
| `.AddRepository<TId,TAggregate>()` (unified) | `IRepository<TId,TAggregate>`, plus `IReadRepository<TId,TAggregate>` and `IWriteRepository<TId,TAggregate>` forwarding to the **same scoped instance** | EF `EFRepository<TContext,TId,TAggregate>`, Mongo `MongoRepository<…>`, Dapper `DapperRepository<…>` |
| `.AddReadRepository<TId,TAggregate>()` (read) | `IReadRepository<TId,TAggregate>` only | EF `ReadEFRepository<…>`, Mongo `MongoReadRepository<…>`, Dapper `DapperReadRepository<…>` |
| `.AddWriteRepository<TId,TAggregate>()` (write) | `IWriteRepository<TId,TAggregate>` only | EF `WriteEFRepository<…>`, Mongo `MongoWriteRepository<…>`, Dapper `DapperWriteRepository<…>` |

This replaces three different shapes in the current code:
- EF unified registers `IRepository` only (`EntityFramework/DependencyInjection.cs:176`).
- Mongo unified registers `IReadRepository` and `IWriteRepository` but no `IRepository` (`Mongo/DependencyInjection.cs:57-58`).
- Dapper registers all three, as unrelated instances (`Dapper/DependencyInjection.cs:43-45`).

### One owner per aggregate
- **Registering the same `(TId, TAggregate)` a second time throws `InvalidOperationException` at registration.** This applies
  whether the second registration is in another context, another provider, or another mode in the same context.
  - The message names both contexts.
  - The check is done by an internal registration index that every builder shares through the `IServiceCollection` (one
    singleton descriptor). It does not depend on call order.
- Consequence: splitting one aggregate's reads and writes across two contexts (e.g. a read replica) is not supported by 2.0. If
  it is wanted later, it is an additive change with its own ADR.

### EF constructor ambiguity and `IDbContextAccessor` (REL-041, registration parts)
- **Constructors:** `EFRepository` (`EFRepository.cs:25,35`), `ReadEFRepository` (`ReadEFRepository.cs:25,35`) and
  `WriteEFRepository` (`WriteEFRepository.cs:24,31`) each have two constructors of equal length (`IUnitOfWork<TContext>` vs
  `ITransactionalEFUnitOfWork`).
  - The builder registers every EF repository through a **factory that calls exactly one constructor**. The container never
    chooses between them.
  - By default the factory uses the `IUnitOfWork<TContext>` constructor. On a context that called
    `.EnlistInMultiContextUnitOfWork()`, it uses the `ITransactionalEFUnitOfWork` constructor.
  - The public constructors are unchanged in 2.0.
- **`IDbContextAccessor`:** `.EnlistInMultiContextUnitOfWork()` registers, with `TryAdd` and once per container:
  - scoped `IDbContextAccessor` → `ScopedDbContextAccessor` (`ScopedDbContextAccessor.cs:10`, today never registered);
  - scoped `ITransactionalEFUnitOfWork` → `MultiContextUnitOfWork`;
  - the context's tracked registration.

  This replaces `AddTrackedDbContext` (`EntityFramework/DependencyInjection.cs:234`) and `AddMultiContextUnitOfWork` (`:252`), whose
  open-generic repository registrations (`:254-256`) have the REL-001 arity defect.
- **Out of scope here:** the README claim that the multi-context unit of work is atomic across contexts (`EF/README.md:33`). That
  is a write-semantics question for ADR-REL-007 (WP-06). Until it is decided, the claim is removed from the README.

### `ITransactionalUnitOfWork` and Application behaviors (REL-037, registration part)
- **`ITransactionalUnitOfWork`:** a builder that registers a transactional unit of work also forwards
  `Dsr.Architecture.Persistence.Abstractions.ITransactionalUnitOfWork` to it.
  - EF: on `.EnlistInMultiContextUnitOfWork()`.
  - Dapper: the builder's `UnitOfWork<TContext>`, which already implements `ITransactionalDapperUnitOfWork`
    (`Dapper/UnitOfWork.cs:11`).
  - Mongo: nothing until WP-08 defines a transactional unit of work. `ITransactionalMongoUnitOfWork` has no implementation today.
  - If a second provider forwards it, registration throws (one transactional unit of work per container).
- **Application behaviors:** `AddDsrApplication` (`Application/DependencyInjection.cs:68-70`) today always registers
  `IdempotencyBehavior`, `TransactionBehavior` and `DomainEventDispatchBehavior`. Their dependencies are `IIdempotencyStore`,
  `ITransactionalUnitOfWork`, `IDomainEventCollector` and `IDomainEventDispatcher`. Some of these have no registered framework
  implementation: no provider registers `ITransactionalUnitOfWork`, and no `IDomainEventDispatcher` implementation exists in `src/`.
  - MediatR registers open behaviors as open generics, which `ValidateOnBuild` does not check, so today the failure surfaces on
    the first `Send`.
  - 2.0 decision:
    - These three behaviors become **opt-in on a returned `ApplicationBuilder`**: `.AddTransactions()`, `.AddIdempotency()`,
      `.AddDomainEventDispatch()`.
    - Each opt-in registers a closed validation descriptor for its dependency, so `ValidateOnBuild` fails with the standard
      container error when the dependency is missing.
    - The other five behaviors stay registered by default.
  - Error-category loss in `TransactionBehavior` (`TransactionBehavior.cs:86-97`) stays with ADR-REL-008.

### EDA default `IEventContextAccessor` (REL-036)
- `IEventBus` requires `Domain.Events.IEventContextAccessor` (`EDA/Configuration/EdaServiceCollectionExtensions.cs:106`). No
  implementation ships.
- `AddEda` registers an internal scoped default with `TryAdd`, so a consumer registration still wins.

### Mongo outbox composition (REL-042, registration parts)
- **Captive dependency:** `IndexInitializer<TContext>` is a public hosted service whose public constructor takes the scoped
  `TContext` (`Mongo/Indexing/IndexInitializer.cs:29,40`), and it is registered as a singleton (`Mongo/DependencyInjection.cs:161`).
  - In 2.0 it becomes `internal sealed` and takes `IServiceScopeFactory`.
  - It is registered by `MongoPersistenceBuilder` (indexes) and `.WithOutbox<THandler>()`.
- **`IOutboxMessageHandler`:** the public interface (`Mongo/Outbox/OutboxDispatcher.cs:156`) has no implementation, but the
  dispatcher requires it (`:59`).
  - `.WithOutbox<THandler>()` takes the handler type, so the requirement is part of the signature.
  - `THandler : class, IOutboxMessageHandler`; it is registered scoped.
- **Duplicate options type:** there are two public `OutboxDispatcherOptions`:
  - `Infrastructure.EDA/Dispatch/OutboxDispatcherOptions.cs:8`;
  - `Persistence.Mongo/Outbox/OutboxDispatcher.cs:137`.

  The Mongo one is renamed `MongoOutboxDispatcherOptions`. Unifying the Mongo outbox with the EDA outbox is ADR-REL-001's question.
- **Out of scope here:** index creation that fails only in the log (`IndexInitializer.cs:122-127`). Making it visible (startup
  failure or health check) is ADR-REL-011.

### Old registration methods (3c)
- In 2.0, every old method is `[Obsolete(error: true)]`. Its message carries the migration snippet, for example:
  `"Use services.AddEfPersistence<TContext>(o => …).AddRepository<TId, TAggregate>(); see the 2.0 release notes."`
- Each one is removed in 3.0, with a `DEPRECATIONS.md` entry (Cardinal Rule 5).
- **An old name is never kept with changed semantics.** The bodies are not rewritten; they stay as they are behind the error
  attribute.
- Methods covered:

  | Package | Methods |
  |---|---|
  | EF | `AddUnifiedPersistence`, `AddReadOnlyPersistence`, `AddWritePersistence`, `AddTrackedDbContext`, `AddMultiContextUnitOfWork` |
  | Mongo | `AddUnifiedMongoPersistence`, `AddReadOnlyMongoPersistence`, `AddWriteMongoPersistence`, `AddMongoPersistenceWithOutbox` |
  | Dapper | `AddUnifiedDapperPersistence`, `AddReadOnlyDapperPersistence`, `AddWriteDapperPersistence`, `AddTransactionalDapperUnitOfWork` |
  | Caching | `AddCachedReadRepository<TId,TAggregate>` |

- Of these, only the EF methods were ever published (1.0.5). For Mongo, Dapper and Caching the obsolete phase serves source
  consumers of this repository. The maintainer may instead remove those at 2.0 (§R.1: nothing is owed to unpublished surface).

### Unregistered repository (3e)
- Nothing custom.
- Requesting a repository that no builder registered produces the **standard container error**, `InvalidOperationException`
  ("No service for type …" or "Unable to resolve service for type … while attempting to activate …").
  - With `ValidateOnBuild`, this happens at build time whenever a registered service depends on it.
- A composition test asserts it. No custom mechanism is added, so nothing can interfere with `ValidateOnBuild`.

### Caching (REL-038; 3f)
- **Chained on the builder:** `.AddRepository<Guid, Order>().WithCaching()` (also after `.AddReadRepository<…>()`).
  - The per-aggregate methods return `RepositoryRegistration<TId,TAggregate>`, a sealed class in Persistence.Abstractions. It
    carries the `IServiceCollection` and the closed descriptors that call just created.
  - `WithCaching()` is an extension in Infrastructure.Caching on that type. It decorates exactly the `IReadRepository<TId,TAggregate>`
    descriptor in that registration.
  - It never searches the collection by service type, so it does not depend on registration order. This replaces the descriptor
    search at `Caching/DependencyInjection.cs:166-169`.
  - In unified mode only `IReadRepository<TId,TAggregate>` is decorated; reads through `IRepository<TId,TAggregate>` are not cached.
- **Interaction with ADR-REL-004 option B:**
  - The decorator caches only types with a serialization contract.
  - An aggregate without an `ICacheSerializer<T>` registration passes through **uncached**, with a one-time warning and a metric.
  - `WithCaching()` on such an aggregate is **not** a registration or build error.
- New public type cost (Tier 1, §D.1): +1 type (`RepositoryRegistration<TId,TAggregate>`). It is the only provider-neutral way
  for Caching to chain onto three providers' builders without referencing them.

### Composition tests (3g)
- Every provider has tests that:
  - build with `ValidateOnBuild = true` and `ValidateScopes = true`;
  - resolve every service type the builder registered, closed and in a scope;
  - start and stop every registered `IHostedService` through a real `IHost`;
  - dispose the provider.
- Every registration snippet in package READMEs (EF, Mongo, Dapper, Caching, EDA, Application) is compiled and executed verbatim
  as a test. The snippet is extracted by marker from the README, so a README change that breaks composition fails CI.
- Composition tests register services only through public framework entry points. There are no hand-written `AddScoped`/
  `AddSingleton` registrations of framework types, which today mask REL-001 (`Mongo.Tests/…/ServiceRegistrationTests.cs:11-14,104-129`).
  - Only consumer-owned types (aggregates, contexts, handlers) are registered by hand.

### Deferred: possible additive minor after 2.0
Option 3 (model scanning, e.g. EF `.AddRepositoriesFromModel()`) is not part of 2.0. If wanted, it can come later as an additive
builder method with its own ADR, because it only produces the same closed registrations as Option 1.

## Defect classification (WP-02 scope)
The test for each part: does the fix change a public signature, the registration contract, or documented behavior? Code
references are at commit `4c5ee6f`.

| Defect (part) | Fix changes public surface? | Evidence | Classification |
|---|---|---|---|
| REL-010 | No | `ValidationMode` is `internal` (`EF/Validation/ValidationMode.cs:10`). Its constructor already accepts a nullable `IValidationStrategy?` (`:19-22`), but `AddSingleton<ValidationMode>()` (`EF/DependencyInjection.cs:118`) cannot satisfy it. The fix is an internal factory registration, plus removing the registration-time `BuildServiceProvider()` (`:135`). Signatures of `AddCompiledQueriesPersistence`/`AddValidationMode` are unchanged. | **L1 defect fix in WP-02** (REPRODUCES, EXECUTED) |
| REL-031 (DI part) | No | The factories needing `ConsumerDelegate` are `internal` (`NATS/Configuration/NatsTransportBuilder.cs:240-296`; `ISubscriptionFactory` is `internal`, `Bindings/ISubscriptionFactory.cs:14`). The pipeline is per consumer (`ConsumerRegistration.PipelineFactory`, `EDA.Abstractions/Configuration/ConsumerRegistration.cs:27`), so it is passed per declaration instead of resolved from DI. `AddNats` is unchanged. | **L1 defect fix in WP-02** (REPRODUCES, EXECUTED). The other parts (connect, subscriptions, publisher registration) are WP-13. |
| REL-036: default `IEventContextAccessor` | Yes (registration contract: `AddEda` registers a new service) | `EdaServiceCollectionExtensions.cs:106` | **ADR-REL-013** |
| REL-036: R1 error text | No (wrong message → correct message) | `EdaCompositionValidator.cs:62-63` names `b.AddEfOutboxStore`, which does not exist; the real entry point is `services.AddEfOutboxStore<TContext>()` (`OutboxModelExtensions.cs:39`) before `AddEda` | **L1 defect fix in WP-02** (EXECUTED) |
| REL-036: Kafka validation message | No | `KafkaTransportBuilder.cs:42-43` discards the validator's message (`out _`); internal | **L1 defect fix in WP-02** (EXECUTED) |
| REL-036: two `OutboxDispatcherOptions` | Yes (public type rename) | `EDA/Dispatch/OutboxDispatcherOptions.cs:8`, `Mongo/Outbox/OutboxDispatcher.cs:137` | **ADR-REL-013** (rename), with unification left to ADR-REL-001 |
| REL-037 (registration) | Yes (registration contract of providers and `AddDsrApplication`) | `TransactionBehavior.cs:20-24`; `Application/DependencyInjection.cs:68-70`; `Persistence.Abstractions/ITransactionalUnitOfWork.cs:6` has no registered implementation | **ADR-REL-013** |
| REL-042: captive `IndexInitializer` | Yes (public constructor) | `Mongo/Indexing/IndexInitializer.cs:29,40` | **ADR-REL-013** |
| REL-042: missing `IOutboxMessageHandler` | Yes (registration signature) | `Mongo/Outbox/OutboxDispatcher.cs:59,156` | **ADR-REL-013** |
| REL-042: index failure log-only | Yes (documented behavior: startup outcome) | `IndexInitializer.cs:122-127` | **ADR-REL-011** |

REL-037 and REL-042 are STATIC. Their parts above are contract changes, not L1 fixes, but §R.5 still requires repros that fail
first (see prerequisites).

## Versioning (3h)
- **The 2.0 major is required because published signatures change.** That holds whether or not the old API worked.
- **EF:** `AddUnifiedPersistence` and the other methods published in 1.0.5 become compile errors. Published EF 1.0.5 is already
  unusable through that registration (REL-001, EXECUTED), so for EF the practical break is small.
- **Mongo:** 2.0.0 is required independently of this ADR. Published 1.0.7 is a different design (`MongoRepository<T>`,
  `MongoEntity`, `IPersistenceSettings`, on `Dsr.Architecture.Infrastructure.Persistence` 1.0.8) that shares no API with this
  repository (DefectRegister REL-001, EXECUTED 2026-11-30). No claim is made that the break is small for Mongo 1.0.7 consumers.
- **Dapper and Caching** are unpublished and follow ADR-REL-012's first-release rule (1.0.0 or 2.0.0, maintainer choice).
- **Infrastructure.EDA and Application** follow ADR-REL-012's version plan for their packages.

## Change level, Gate 1, prerequisites (3i)
- **Change level:** §B L3.
- **FS-REL-02-COMPOSITION** declares `constraints.public_surface_delta: "breaking"`. Gate 1 is **manual** (maintainer): it
  implements this ADR, so it is never delegated to `macro-approver` (§R.2).
- **Prerequisite (WP-01):** executed, quarantined (`KnownDefect=REL-NNN`) repros through the real container for REL-038 and
  REL-041, which are STATIC today.
  - The same is required for the STATIC parts of REL-037 and REL-042 in scope here (§R.5: regression test first).

## Consequences
- **Breaking for 1.x consumers:**
  - EF 1.0.5 consumers move to `AddEfPersistence<TContext>(…).AddRepository<…>()`.
  - Mongo 1.0.7 consumers move to a different design in any case.
  - Release notes carry the migration snippets, which match the `[Obsolete]` messages.
- One explicit line per aggregate. Composition becomes checkable by `ValidateOnBuild`, and every README snippet runs in CI.
- `AddDsrApplication` no longer registers transaction, idempotency and domain-event behaviors by default. Applications opt in,
  which is a visible migration step.
