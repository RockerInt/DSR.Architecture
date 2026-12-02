# Journal — E3 modular monolith on Dsr.Architecture

## Pre-work: reading the docs
- Read REPOSITORY-README, package READMEs, sample GreenfieldOutcomeService.
- Docs defects spotted before coding:
  - `package-docs/Dsr.Architecture.Infrastructure.EDA.1.0.5/README.md` is the **Infrastructure.Provider README** (title "DSR.Architecture.Infrastructure.Provider", REST client) — EDA has no real docs.
  - `package-docs/Dsr.Architecture.Result.1.0.0/README.md` is a copy of the Domain README (talks about entities/aggregates, which are not in that package).
  - Application README mentions `Result`/`Result<T>` and links `docs/Application-Layer-Patterns.md` (not shipped). The sample uses `Outcome`, `IUseCaseV2`, `IQueryV2`, `ValidationBehaviorV2`, `UseV2Outcome`, `IIdempotencyStoreV2`, `DefaultErrorPolicyV2` (README) — none of the *V2 names exist in the shipped packages.
  - Packages `Dsr.Architecture.Api`, `Observability`, `EDA.Abstractions`, `EDA.InMemory`, `EDA.Outbox.EntityFramework`, `Analyzers` exist in the feed but have no README at all.
  - Persistence.Abstractions README example uses `Result`, `addResult.IsFailure` – actual return types are `Outcome<T>`.

## 01 (build) tools/ApiDump
- Tried: a MetadataLoadContext tool that dumps the public API of every Dsr.Architecture.* dll (docs are not enough).
- Result: builds; produced tools/api/*.txt. Used it as the API reference from here on.

## 02 (build) tools/Probe
- Tried: runtime probe that calls AddDsrApplication / AddEda / AddInMemoryEda / AddEfPersistence on an empty ServiceCollection and lists registrations.
- Findings:
  - `AddEda(b => {})` throws: "R1: AddEda requires an outbox store. Call b.AddOutbox<TStore>() inside the configurator (e.g. b.AddEfOutboxStore<TContext>() from the EDA.Outbox.EntityFramework package)". But `AddEfOutboxStore<TContext>` is an extension on IServiceCollection, not on IEdaBuilder (message misleading). Nothing in the docs says in-process messaging requires an outbox + DB.
  - AddDsrApplication registers all 8 behaviors but none of their dependencies: ITransactionalUnitOfWork, IDomainEventCollector, Application IDomainEventDispatcher, IIdempotencyStore must be supplied by the host (only learnt from the sample's stubs).
  - No package implements `Dsr.Architecture.Application.Abstractions.IEventPublisher`, `IOutboxWriter`, `IDomainEventCollector` or the Application `IDomainEventDispatcher`.
  - `EnlistInMultiContextUnitOfWork()` registers `ITransactionalEFUnitOfWork` (MultiContextUnitOfWork) but NOT `ITransactionalUnitOfWork`, which is what TransactionBehavior asks for.
- Tried to install ilspycmd to read IL of behaviors -> not permitted; proceeding empirically.

## 03 (build) first full solution build
- Error 1 (mine): NU1010 missing PackageVersion for Dsr.Architecture.Persistence.Abstractions.
- Error 2 (framework packaging): NU1605 "Degradación del paquete detectada: Microsoft.Extensions.DependencyInjection.Abstractions de 10.0.15 a 10.0.3" for ANY project referencing only `Dsr.Architecture.Application 2.0.0`: it depends on M.E.DI.Abstractions >= 10.0.3 directly and, through Dsr.Architecture.Infrastructure.EDA.Abstractions 1.0.0, on >= 10.0.15. Consuming the package exactly as the README says (`dotnet add package`) fails to restore with warnings-as-errors semantics of NU1605.
- Fix: CentralPackageTransitivePinningEnabled + pin M.E.DI.Abstractions/Logging.Abstractions/Options 10.0.15. Docs: nothing about this.

## 04 (build)
- After pinning: C# errors. `AggregateRoot<TId>` has only `protected ctor(TId id)`; `DomainEvent` only `protected ctor(EventMetadata Metadata)`; `IntegrationEvent.MessageType` is abstract; `AggregateRoot<TId>` constrains `TId : IEquatable<TId>, IComparable<TId>`. None of this is in any README (Domain README lists type names only).
## 05 (build) tools/ApiDump re-run including protected ctors to learn the shapes above.
## 06 (build)
- Fixed ctors (EF uses a private `: base(Guid.Empty)` ctor). DomainEvent requires EventMetadata -> built from ICorrelationContext in the handler.
- New error from the framework analyzer: `DSR0007: IDomainEventDispatcher 'MediatorDomainEventDispatcher' references disallowed type 'Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher'. Dispatcher implementations may only use IOutboxWriter, domain events, and System types`. The analyzer flags the very interface the class implements (looks like an analyzer bug: the interface is necessarily referenced). Its intent (dispatcher -> IOutboxWriter only) is documented nowhere except this diagnostic; link points to docs/analyzers/DSR0007.md which is not shipped.
- Conclusion: follow the intent: dispatcher -> IOutboxWriter; supply my own IOutboxWriter (no package implements it) that routes domain events to module handlers which publish integration events via IEventBus (EF outbox).

## 07 (build)
- Dispatcher now only uses IOutboxWriter + IDomainEvent. DSR0007 STILL fires, now also on `IOutboxWriter` ("references disallowed type 'Dsr.Architecture.Application.Abstractions.IOutboxWriter'. Dispatcher implementations may only use IOutboxWriter ..."). The rule rejects the type its own message allows, and the interface being implemented => no implementation of Application.Abstractions.IDomainEventDispatcher can compile with the analyzers package referenced. Analyzer bug.
- Workaround: `#pragma warning disable DSR0007` around that one class, with justification.
## 08 (build): 0 errors. Fixed remaining nullable warnings (Outcome<T>.Value is nullable-annotated).

## 09 (test)
- Architecture tests (4) pass. Host fails to start: AddEda R1 (outbox) satisfied by calling `services.AddEfOutboxStore<OrderingDbContext>()` BEFORE AddEda (order-dependent; not documented). New violation:
  "R3: EdaConsumerPipelineOptions.UseInboxIdempotency is enabled (default) but no IInboxStore is registered. Either call b.AddInbox<TStore>() inside the configurator or disable the middleware via b.ConfigureConsumerPipeline(o => o.UseInboxIdempotency = false)."
- No package ships an IInboxStore implementation. Decision: disable inbox middleware (documented trade-off: redelivery may double-reserve).

## 10 (test)
- With `ConfigureConsumerPipeline(o => o.UseInboxIdempotency = false)` the composition validator passes, but the host fails DI validation (Development => ValidateOnBuild):
  "Error while validating the service descriptor 'ServiceType: ...EDA.Pipeline.Middleware.InboxIdempotencyMiddleware Lifetime: Scoped ...': Unable to resolve service for type '...EDA.Abstractions.Inbox.IInboxStore'".
  AddEda registers the inbox middleware unconditionally => the documented-by-error-message switch does not work. Framework bug.
- Workaround: register a null-object IInboxStore (always "new") in the host.

## 11 (test)
- Host starts. Validation path (400) works. Both other tests get 500. No server logs in default test output.
## 12 (test, detailed logger)
- Server log: `fail: Dsr.Architecture.Application.Behaviors.TransactionBehavior[0] System.InvalidOperationException: No DbContexts registered in scope. at MultiContextUnitOfWork.ExecuteInTransactionAsync` -> response 500 `{"title":"Internal error","detail":"Failed to persist changes.","code":"dsr.critical.unknown"}`.
- Notable: the unknown-product request (handler would return NotFound) also gets 500, because TransactionBehavior opens the transaction BEFORE invoking the handler, and MultiContextUnitOfWork only knows contexts added through `IDbContextAccessor.GetOrAdd<T>()`; MediatR resolves the handler (and its repositories/DbContexts) lazily inside the pipeline, so at that point nothing is enlisted. README Scenario 4 shows the registration only; never says how contexts get enlisted.
- Fix: in the ITransactionalUnitOfWork factory, call Accessor.GetOrAdd<OrderingDbContext>() and <InventoryDbContext>() up-front.

## 13 (test)
- Now: `TransactionBehavior: System.InvalidOperationException: The specified transaction is not associated with the current connection.` at MultiContextUnitOfWork.ExecuteInTransactionAsync.
- README Scenario 4 says it works "when all involved DbContext instances use the exact same ConnectionString" — false for Npgsql: each context opens its own physical connection; MultiContextUnitOfWork does not share it. (README's own sentence "only supported when they share the same physical connection" contradicts the same-connection-string claim.)
- Fix: in the UoW factory `inventory.Database.SetDbConnection(ordering.Database.GetDbConnection())`.

## 14 (test)
- Transactions now work (POST /inventory/products returns 200 with id).
- Framework runtime bug: `IReadRepository.GetAsync(spec)` with a plain criteria spec (`p => p.Id == id`, cardinality SingleOrDefault) fails in the DEFAULT pipeline:
  `System.ArgumentException: Expression of type 'System.Collections.Generic.List`1[Inventory.Domain.Product]' cannot be used for return type 'System.Threading.Tasks.Task`1[System.Collections.Generic.List`1[Inventory.Domain.Product]]' at AutoCompiledSpecificationExecutor.ExecuteAsync -> ExecuteSingleAsync -> LoggingSpecificationExecutor -> ReadEFRepository.GetAsync`, surfaced as 500 `dsr.persistence.unknown` (category Critical).
- Try: README feature flag `FeatureFlags:Persistence:UseNewSpecificationEvaluator=true`.

## 15 (test)
- Flag fixed the spec query: unknown product -> 404 problem+json with `dsr.resource.not_found` now PASSES. So the default (non-flagged) EF spec pipeline is broken for a trivial GetAsync(spec).
- Next failure: `No service for type 'Dsr.Architecture.Domain.Events.IEventContextAccessor' has been registered. at EdaServiceCollectionExtensions.<AddEda>b__5(IServiceProvider sp)` (IEventBus factory). Not caught by ValidateOnBuild because it is a factory registration; no package implements IEventContextAccessor; undocumented.
- Fix: CorrelationEventContextAccessor in BuildingBlocks (also reused for domain-event metadata).

## 16 (test) — ALL 7 PASS
- place order -> OrderPlaced domain event -> collector -> DomainEventDispatchBehavior -> IOutboxWriter -> MediatR handler -> IEventBus -> EF outbox (same transaction) -> OutboxDispatcher -> InMemory broker -> IEventConsumer -> ReserveStock command -> stock reserved (~270 ms).
- Observed at runtime: log line `consumer resolved: inventory.reserve-stock @ ordering.order-placed pipeline=[InboxIdempotencyMiddleware → ConsumerObservabilityMiddleware → RetryClassifierMiddleware → Terminal...]` although `UseInboxIdempotency = false` -> the option is ignored when building the pipeline (only the validator honors it). Bug.
## 17 (test, negative check)
- Temporarily added Inventory.Application -> Ordering.Domain ProjectReference + a type usage: both boundary tests fail with clear messages ("Inventory.Application.csproj -> Ordering.Domain", "Inventory.Application -> Ordering.Domain"). Reverted.

## 18 (test) final: 7/7 pass. Testcontainers postgres removed (only other sessions' containers remain). Wrote logs/REPORT.md.
