# Journal — E2 Orders service

## Iteration 01 (build tools/ApiDump)
- Tried: docs reading first. Package docs: Infrastructure.EDA README is a verbatim copy of the Infrastructure.Provider README (wrong). No README at all for EDA.Abstractions, EDA.Outbox.EntityFramework, EDA.Providers.Kafka/NATS, EDA.InMemory, Api, Observability. Sample (GreenfieldOutcomeService) references V2 types (`IUseCaseV2`, `IQueryV2`, `ValidationBehaviorV2`, `UseV2Outcome`) that the README describes but which do not exist in the shipped packages; it uses project references, not packages.
- Decompiler install (ilspycmd) was blocked by the environment, so I built a tiny reflection dumper (tools/ApiDump) that lists public types/members of every Dsr.Architecture.* assembly -> tools/api.txt. Build OK.
- Findings: outbox = `AddEfOutboxStore<TContext>()` + `ApplyEdaOutboxConfiguration()` (EfOutboxStore is internal); Kafka = `IEdaBuilder.AddTransport<KafkaTransportBuilder>`; inbox = only `IInboxStore` interface + `ConfigureConsumerPipeline(UseInboxIdempotency)`, no implementation shipped; cache = `AddCachingInfrastructure` + `AddCachedReadRepository<TId,TAgg>()`.
- Doc mismatch: EF README shows `services.AddCompiledQueriesPersistence()` (no args); real signature is `AddCompiledQueriesPersistence(IServiceCollection, IConfiguration)`.
- Doc mismatch: Persistence.Abstractions README says repositories return `Result<T>`/`Result`; shipped API returns `Outcome<T>`/`Outcome` (Dsr.Architecture.Result).

## Iteration 02 (build solution)
- Error: CS7036 `AggregateRoot<Guid>` has no parameterless ctor; only `protected AggregateRoot(TId id)`. Not documented anywhere (Domain README lists types only).
- Fix: private ctor `Order(Guid id) : base(id)`.

## Iteration 03 (build)
- Error: CS0534 `IntegrationEvent.MessageType` is abstract and must be overridden. Undocumented (no README for EDA.Abstractions).
- Fix: `public override string MessageType => "orders.order-placed.v1";`

## Iteration 04 (build) — solution builds.
## Iteration 05 (build with tests)
- Error: missing `using Xunit` (my mistake, not framework). Added global using.

## Iteration 06 (build) — OK. Next: first test run.

## Iteration 07 (test) — all 3 failed at host start
- Error: `System.ArgumentException : Cannot instantiate implementation type 'Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox.IOutboxStore' for service type '...IOutboxStore'.`
- Cause: `IEdaBuilder.AddOutbox<TOutboxStore>()` requires a concrete store type, but the EF outbox package's store (`EfOutboxStore`) is internal; its only entry point is `AddEfOutboxStore<TContext>()`. No doc shows how the two are meant to compose (no README for the outbox package).
- Workaround: call `AddOutbox<IOutboxStore>()` and then remove the IOutboxStore->IOutboxStore descriptor. Docs: missing.

## Iteration 08 (build) OK / Iteration 09 (test) — host start failed
- Error: `Microsoft.Extensions.Options.OptionsValidationException: Kafka options invalid` — no failure reasons surfaced (the validator's individual messages are not in the exception text).
- Had to extract string literals from the Kafka DLL to learn the rules ("BootstrapServers is required", "Plaintext is only permitted against loopback hosts", "GroupIdPrefix is required", "BusName is required", ...). Docs: missing entirely (no Kafka README).
- Hypothesis: Testcontainers `GetBootstrapAddress()` = "plaintext://127.0.0.1:port/" fails the loopback check. Fix: pass "host:port".

## Iteration 10 (build) OK / Iteration 11 (test) — host started (Kafka fix confirmed), requests fail
- Error: `Unable to resolve service for type 'Dsr.Architecture.Application.Abstractions.IDomainEventCollector' while attempting to activate 'DomainEventDispatchBehavior`2[PlaceOrder,Outcome`1[Guid]]'`.
- Observations: (a) no package ships an IDomainEventCollector implementation (sample uses an in-file stub); (b) DomainEventDispatchBehavior was activated although appsettings has `Application:Pipeline:UseDomainEventDispatch=false` (section name confirmed from DLL string literals). TransactionBehavior also needs IDomainEventCollector.
- Fix: register my own scoped DomainEventCollector. Docs: Application README doesn't mention it; sample hides it behind stubs.

## Iteration 12 (build) OK / Iteration 13 (test)
- Error: `Unable to resolve service for type 'Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher' while attempting to activate 'DomainEventDispatchBehavior`2[...]'` — confirms DomainEventDispatchBehavior is registered despite UseDomainEventDispatch=false.
- Fix: no-op IDomainEventDispatcher (the service has no in-process domain-event handlers). Added a test asserting the flag value is actually present in IConfiguration, to separate "flag ignored" from "appsettings not loaded".

## Iteration 14 (build) FAILED / Iteration 15 (test) ran stale binaries (wasted; I now chain test after a successful build)
- Error: CS0104 `IDomainEventDispatcher` is ambiguous between `Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher` (DispatchAsync(IReadOnlyCollection<IDomainEvent>, ct)) and `Dsr.Architecture.Domain.Events.IDomainEventDispatcher` (DispatchAsync(IEnumerable<IDomainEvent>, ct)). Two framework interfaces with the same name and near-identical shape; Domain README advertises the Domain one, but the pipeline needs the Application one.
- Fix: fully-qualify the Application interface.

## Iteration 16 (build) OK / Iteration 17 (test)
- Flag test: IConfiguration has `Application:Pipeline:UseDomainEventDispatch = "False"` => appsettings IS loaded, so AddDsrApplication ignores UseDomainEventDispatch=false (runtime behavior differs from config). My assert was case-sensitive; fixed.
- Error: `Unable to resolve service for type 'Dsr.Architecture.Persistence.Abstractions.ITransactionalUnitOfWork' while attempting to activate 'TransactionBehavior`2[...]'` even with `.EnlistInMultiContextUnitOfWork()` (EF README Scenario 4 implies it gives you a transactional UoW).
- Fix: `services.AddMultiContextUnitOfWork()` + TryAdd forwarding ITransactionalUnitOfWork -> ITransactionalEFUnitOfWork.

## Iteration 18 (build) FAILED
- Error: CS0619 `AddMultiContextUnitOfWork(IServiceCollection)` is obsolete-as-error: "Use .EnlistInMultiContextUnitOfWork() on each context ... see the 2.0 release notes." (release notes not available to consumers; README does not mention the obsoletion).
- Fix: rely on Enlist + forwarding `ITransactionalUnitOfWork -> ITransactionalEFUnitOfWork`.

## Iteration 20 (build) OK / Iteration 21 (test) — 1 pass, 3 fail
- Error (HTTP 500 "Failed to persist changes.", code dsr.critical.unknown); log: `TransactionBehavior: Transaction failed for PlaceOrder. System.InvalidOperationException: No DbContexts registered in scope. at MultiContextUnitOfWork.ExecuteInTransactionAsync`.
- Cause: TransactionBehavior opens the transaction before the handler (and its repositories, which enlist the DbContext) is resolved, so the accessor is empty. The documented composition (README Scenario 4 + Application TransactionBehavior) cannot work as-is.
- Workaround: resolve ITransactionalUnitOfWork via a factory that calls `uow.Accessor.GetOrAdd<OrdersDbContext>()` first.

## Iteration 22 (build) OK / Iteration 23 (test) — 1 pass, 3 fail
- Error: `TransactionBehavior: Transaction failed for PlaceOrder. System.InvalidOperationException: No service for type 'Dsr.Architecture.Domain.Events.IEventContextAccessor' has been registered. at EdaServiceCollectionExtensions.<>c__DisplayClass0_0.<AddEda>b__5(IServiceProvider sp)`.
- Cause: AddEda's factory (event bus) requires IEventContextAccessor; no package implements or registers it; not documented. The eager-enlist workaround from iteration 21 worked (error moved on).
- Fix: my own EventContextAccessor (correlation id from ICorrelationContext). Also pre-emptively: test reads outbox via public `OutboxMessageEntity` (table name unknown), caching options aligned with the README full example.
- From here `dotnet test` (which builds) is used as a single iteration to stay within the 25 budget.

## Iteration 24 (test, includes build) — 2 pass, 2 fail
- PASS: order persisted + outbox row reaches Completed + OrderPlaced record present on Kafka (framework outbox + dispatcher + Kafka producer work after the workarounds).
- FAIL (consumer): framework Kafka consumer host dies on the first message: `System.ArgumentException : The DateTimeStyles value RoundtripKind cannot be used with the values AssumeLocal, AssumeUniversal or AdjustToUniversal. (Parameter 'styles') at System.DateTime.TryParse(...) at KafkaMessageMapper.ParseUtc(String value) at KafkaMessageMapper.ParseCanonicalHeaders(Headers) at KafkaMessageMapper.FromKafkaMessage(...) at KafkaConsumerHost.ProcessEnvelopeAsync(...) at KafkaConsumerHost.PollLoop(...)`. Surfaced only at host StopAsync (silent while running). The provider cannot consume what it produces. Mapper is internal: no way to fix by configuration.
- FAIL (cache): `CompositeResiliencePolicy: Cache operation failed for key 'dsr:cache:15.0:dsr:Order:<id>' after 3 attempt(s) System.Text.Json.JsonException: A possible object cycle was detected ... Path: $.Validator.Against.Against...` — every AggregateRoot carries `Validator` (ValidationCollector) whose `Against` returns itself, so the cache decorator can never serialize an aggregate. The decorator then returned a failed Outcome whose `Errors` is null -> my handler threw `ArgumentNullException (Parameter 'errors')` in `Outcome<T>.Failure`.
- Fixes for final iteration: (1) KafkaInboundBridge (Confluent consumer -> EventEnvelope from dsr.eda.* headers -> framework consumer pipeline from IConsumerRegistry, so the framework inbox middleware + IEventConsumer still run); framework Kafka IHostedService removed. (2) `[JsonIgnore] new Validator` on Order. (3) null-Errors guard in GetOrderByIdHandler.
- NATS not tried: it would need an unknown API with no docs and a new container, with only one iteration left; the Kafka bug is in the mapper, not the transport choice.

## Iteration 25 (test, includes build) — 3 pass, 1 fail. Iteration budget exhausted.
- PASS: outbox->Kafka test; duplicate-delivery test (same Kafka record re-produced; exactly one Shipments row; framework InboxIdempotencyMiddleware + my EfInboxStore dedup it); config-flag test.
- FAIL: cache test. Same cycle error as before: `JsonException: A possible object cycle was detected ... Path: $.Validator.Against.Against...`. My `[JsonIgnore] public new ValidationCollector Validator` on Order did NOT stop System.Text.Json from serializing the inherited Validator. The decorator then returned a failed Outcome with null Errors (my guard turned it into 404). Not fixed: no iterations left.
- Next step I would have taken: stop using CachedReadRepositoryDecorator for Order and cache an `OrderDto` with `ICacheService.GetOrSetAsync<OrderDto>` in GetOrderByIdHandler (still the framework Redis cache, but serializing a DTO, not an aggregate).
- Containers: all removed by Testcontainers disposal/Ryuk; `docker ps -a` shows nothing from these runs.
