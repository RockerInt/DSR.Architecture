# REPORT — E2 "Orders" microservice on Dsr.Architecture

## 1. Does it build?
**Yes.** `dotnet test Orders.slnx` builds the whole solution with 0 errors (logs/25-test.txt). It has one nullable warning, CS8602, in CreateShipment.cs.

## 2. Do the tests pass?
**Partly.** 3 of 4 pass, 1 fails (logs/25-test.txt). All tests use real PostgreSQL 16, Kafka (cp-kafka 7.6.1) and Redis 7 containers (Testcontainers).

| Test | Result |
|---|---|
| Placing_an_order_persists_it_and_publishes_OrderPlaced_through_the_outbox | PASS. The order row exists, the outbox row reaches `Completed`, and the record is on the Kafka topic. |
| Delivering_the_same_OrderPlaced_twice_creates_exactly_one_shipment | PASS. The exact Kafka record is produced a second time and there is still exactly 1 `shipments` row. |
| Pipeline_flags_from_appsettings_are_loaded | PASS. This is a diagnostic test (see §8). |
| Second_read_of_an_order_is_served_from_the_redis_cache | **FAIL.** The framework cache cannot serialize an `AggregateRoot` (see §8). |

## 3. Framework APIs that did not exist or had a different shape than expected
| API | Expected (source) | Reality |
|---|---|---|
| `services.AddCompiledQueriesPersistence()` | No arguments (EF README, every snippet) | `AddCompiledQueriesPersistence(IServiceCollection, IConfiguration)` |
| Repository return types `Result<T>` / `Result` | Persistence.Abstractions and EF READMEs | `Outcome<T>` / `Outcome` (Dsr.Architecture.Result) |
| `AggregateRoot<TId>` parameterless ctor | Domain README (nothing says otherwise) | Only `protected AggregateRoot(TId id)` |
| `IntegrationEvent` usable as a plain base record | No docs (EDA.Abstractions has no README) | `MessageType` is abstract and must be overridden |
| `IEdaBuilder.AddOutbox<TOutboxStore>()` with the EF store | Package description: the EF outbox store composes with EDA | `EfOutboxStore` is `internal`, so it can't be passed. The only entry point is `AddEfOutboxStore<TContext>()`. `AddOutbox<IOutboxStore>()` throws "Cannot instantiate implementation type IOutboxStore". |
| `AddMultiContextUnitOfWork()` | Listed in the API | `[Obsolete(error)]`: "use .EnlistInMultiContextUnitOfWork() ... see the 2.0 release notes" (those notes aren't shipped) |
| `EnlistInMultiContextUnitOfWork()` provides `ITransactionalUnitOfWork` | EF README Scenario 4 + Application README (TransactionBehavior needs `IUnitOfWork`) | Only `ITransactionalEFUnitOfWork` gets registered. TransactionBehavior asks for `ITransactionalUnitOfWork`, so resolution fails. |
| `IDomainEventDispatcher` | Domain README | Two interfaces share this name, `Dsr.Architecture.Domain.Events.IDomainEventDispatcher` and `Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher`, with different signatures (CS0104 ambiguity). The pipeline needs the Application one. |
| Sample types `IUseCaseV2`, `IQueryV2`, `*BehaviorV2`, `UseV2Outcome`, `IIdempotencyStoreV2` | samples/GreenfieldOutcomeService/README.md | None of them exist in the shipped packages. The sample builds against project references. |
| Infrastructure.EDA README | — | It is a verbatim copy of the Infrastructure.Provider (REST client) README. EDA.Abstractions, EDA.Outbox.EntityFramework, EDA.Providers.Kafka/NATS, EDA.InMemory, Api and Observability have no README at all. |

I recovered the API surface by building a small reflection dumper (tools/ApiDump → tools/api.txt). I read string literals out of the DLLs to understand validation rules. Installing a decompiler was blocked.

## 4. Workarounds and bypasses (and why)
1. **Outbox registration.** I call `AddEfOutboxStore<OrdersDbContext>()` plus `AddOutbox<IOutboxStore>()`, then remove the IOutboxStore→IOutboxStore descriptor. Reason: the EF store type is internal (§3).
2. **`ITransactionalUnitOfWork`.** I register it with a factory that forwards to `ITransactionalEFUnitOfWork` and first calls `Accessor.GetOrAdd<OrdersDbContext>()`. Without the forwarding, TransactionBehavior can't be resolved. Without the eager enlist, `MultiContextUnitOfWork` throws "No DbContexts registered in scope." because TransactionBehavior opens the transaction before MediatR resolves the handler and its repositories.
3. **Host-supplied implementations the framework requires but doesn't ship:**
   - `IDomainEventCollector` (scoped list)
   - `Application.Abstractions.IDomainEventDispatcher` (no-op; the behavior can't be switched off, see §8)
   - `Domain.Events.IEventContextAccessor` (needed by `AddEda`'s event bus)
   - **`IInboxStore`.** The framework only has the interface. I wrote `EfInboxStore`, which uses PostgreSQL `INSERT ... ON CONFLICT DO NOTHING` on (MessageId, ConsumerName). Known limit: the inbox insert commits separately from the handler's transaction.
4. **Kafka consumer replaced (bypass).** The framework `KafkaConsumerHost` crashes on every message (§8). I removed its `IHostedService` and added `KafkaInboundBridge`. It uses a plain Confluent.Kafka consumer, rebuilds the `EventEnvelope` from the `dsr.eda.*` headers, and runs the **framework's own consumer pipeline** from `IConsumerRegistry`. So `InboxIdempotencyMiddleware`, the retry classifier and my `IEventConsumer<OrderPlaced>` still run. Publishing is entirely the framework's (outbox, `OutboxDispatcher`, Kafka producer).
5. **Kafka bootstrap address.** I pass `host:port` instead of Testcontainers' `plaintext://host:port/`. The options validator rejected the latter but only said "Kafka options invalid".
6. **Cache (unresolved).** I tried `[JsonIgnore] public new ValidationCollector Validator` on `Order`; it did not help. I also added a guard for failed `Outcome`s that have null `Errors`.

Kafka was used, not NATS. Publishing over Kafka works. The consumer defect is in the Kafka message mapper, and I could work around it without changing transport.

## 5. Where I got stuck
- **The Redis cache through `AddCachedReadRepository<Guid, Order>()` does not work for any `AggregateRoot`.** I ran out of iterations before applying my planned fix: cache an `OrderDto` with `ICacheService.GetOrSetAsync` in the query handler instead of using the repository decorator.
- I spent a lot of iterations finding DI registrations that are required but undocumented (8 distinct runtime/DI gaps).

## 6. Iterations
**24 actual build/test runs** (numbering went to 25; slot 19 was skipped because build 18 failed and the chained test never ran). That is 01–06 builds, 07 test, 08 build, 09 test, 10 build, 11 test, 12 build, 13 test, 14 build, 15 test, 16 build, 17 test, 18 build, 19 not used, 20 build, 21 test, 22 build, 23 test, 24 test, 25 test.
- Log 07 was overwritten once: the first attempt failed because macOS has no `timeout` command, so dotnet never ran.
- 15-test ran stale binaries after a failed build.
- 24 and 25 are `dotnet test`, which includes the build.
- 01 builds the API-dump tool, not the solution.

## 7. Packages used
Dsr.Architecture.Domain 1.0.6, Application 2.0.0, Result 1.0.0 (transitive), Persistence.Abstractions 1.0.7, Infrastructure.Persistence.EntityFramework 1.0.5, Infrastructure.EDA 1.0.5, Infrastructure.EDA.Abstractions 1.0.0, Infrastructure.EDA.Outbox.EntityFramework 1.0.0, Infrastructure.EDA.Providers.Kafka 1.0.0, Infrastructure.Caching 1.0.0, Api 1.0.0.

Third-party: Npgsql.EntityFrameworkCore.PostgreSQL 10.0.0, Testcontainers.PostgreSql/Kafka/Redis 4.7.0, xunit 2.9.3, Microsoft.AspNetCore.Mvc.Testing 10.0.0 (Confluent.Kafka and MediatR come in transitively).

## 8. Framework behavior that looked wrong at runtime
1. **The Kafka consumer can't consume what the producer writes.** `System.ArgumentException : The DateTimeStyles value RoundtripKind cannot be used with the values AssumeLocal, AssumeUniversal or AdjustToUniversal. (Parameter 'styles') at System.DateTime.TryParse(...) at Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Serialization.KafkaMessageMapper.ParseUtc(String value) at KafkaMessageMapper.ParseCanonicalHeaders(Headers) at KafkaMessageMapper.FromKafkaMessage(...) at KafkaConsumerHost.ProcessEnvelopeAsync(...) at KafkaConsumerHost.PollLoop(...)`. The poll loop dies silently; the error only appears at host `StopAsync`.
2. **The cache can't serialize aggregates.** `CompositeResiliencePolicy: Cache operation failed for key 'dsr:cache:15.0:dsr:Order:<id>' after 3 attempt(s) System.Text.Json.JsonException: A possible object cycle was detected ... Path: $.Validator.Against.Against.Against...`. `AggregateRoot.Validator` (ValidationCollector) has an `Against` property that returns itself.
3. **After that cache failure, `CachedReadRepositoryDecorator.GetByIdAsync` returns a failed `Outcome<Order>` with `Errors == null`**, even though the database has the row; the fallback did not call the inner repository. Passing those errors on gives `ArgumentNullException: Value cannot be null. (Parameter 'errors') at Outcome`1.Failure(...)`.
4. **`Application:Pipeline:UseDomainEventDispatch=false` is ignored.** `DomainEventDispatchBehavior` is still activated: `Unable to resolve service for type 'Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher' while attempting to activate 'DomainEventDispatchBehavior`2[...]'`. I confirmed the value is present in IConfiguration as "False".
5. **`MultiContextUnitOfWork` + `TransactionBehavior`:** `System.InvalidOperationException: No DbContexts registered in scope. at MultiContextUnitOfWork.ExecuteInTransactionAsync`. The client sees `500 {"detail":"Failed to persist changes.","code":"dsr.critical.unknown"}`.
6. **`AddEda` event bus:** `No service for type 'Dsr.Architecture.Domain.Events.IEventContextAccessor' has been registered. at EdaServiceCollectionExtensions.<>c__DisplayClass0_0.<AddEda>b__5`.
7. **Kafka options validation reports only `OptionsValidationException: Kafka options invalid`,** without the individual rule that failed.
8. **`AddOutbox<IOutboxStore>()`:** `System.ArgumentException : Cannot instantiate implementation type '...IOutboxStore' for service type '...IOutboxStore'`. The API accepts an interface type argument that can never work.
