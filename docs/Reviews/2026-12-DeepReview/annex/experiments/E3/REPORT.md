# REPORT — E3 modular monolith (Ordering + Inventory) on Dsr.Architecture

## 1. Does it build?
**Yes.** `dotnet build E3.slnx`: 0 errors. The only warnings left are NU1903 (SSH.NET 2024.2.0, pulled in transitively by Testcontainers, test project only).

## 2. Do the tests pass?
**Yes: 7/7** (`logs/18-test.txt`: `Con error: 0, Superado: 7, Total: 7`).
- `OrderPlacementTests.Placing_an_order_reserves_stock_in_inventory`: POST product, then POST order. Stock is reserved asynchronously through the in-process integration event (Reserved=3, Available=7).
- `OrderPlacementTests.Placing_an_order_for_an_unknown_product_returns_404_problem`: returns 404 `application/problem+json` with `code: dsr.resource.not_found`.
- `OrderPlacementTests.Placing_an_order_with_invalid_quantity_returns_400`: the FluentValidation pipeline returns 400.
- `ModuleBoundaryTests` (4 cases, run in both directions). These check that no module csproj has a `ProjectReference` to another module's non-Contracts project, and that no assembly references or uses another module's internal assemblies or namespaces. Iteration 17 proved the check works: a forbidden reference was added on purpose, both tests failed with clear messages, and the reference was then reverted.
- The integration tests run against a real PostgreSQL (Testcontainers, `postgres:17-alpine`). The container is removed after the run. The containers still visible in `docker ps` (postgres:16, redis, kafka) belong to a different Testcontainers session, so I did not touch them.

## 3. Framework APIs that did not exist or had a different shape than expected
| Expected API / shape | Where the idea came from | Reality |
|---|---|---|
| `IUseCaseV2`, `IQueryV2`, `ICommandV2`, `ValidationBehaviorV2`…`DomainEventDispatchBehaviorV2`, `IIdempotencyStoreV2`, `DefaultErrorPolicyV2`, `Application:Pipeline:UseV2Outcome` | sample README and appsettings | None of these exist. Real names: `IUseCase/IQuery/ICommand`, `*Behavior`, `IIdempotencyStore`, `DefaultErrorPolicy`. `ApplicationPipelineOptions` has no `UseV2Outcome`. |
| `Result` / `Result<T>`, `.IsFailure` on repository results | Application, Domain, Persistence.Abstractions and EF READMEs | Every repository API returns `Outcome` / `Outcome<T>` (structs in `Dsr.Architecture.Result`). |
| `AggregateRoot<TId>` with a parameterless ctor and settable `Id` | Domain README (names only) | The only ctor is `protected AggregateRoot(TId id)`. `TId : IEquatable<TId>, IComparable<TId>`. |
| `DomainEvent` as a plain base record | Domain README | Its only ctor is `protected DomainEvent(EventMetadata Metadata)`. Metadata is mandatory. |
| `IntegrationEvent` as a plain base record | (no docs) | `MessageType` is abstract and must be overridden. |
| `b.AddEfOutboxStore<TContext>()` on `IEdaBuilder` | text of the AddEda R1 exception | It is an extension on `IServiceCollection`, and it must be called **before** `AddEda`. |
| `ApplySplitQuery`, `ApplyAsNoTracking`, `ApplyOrderBy`, `ApplyOrderByDescending` | Specifications README | The public API is `AsSplitQuery()`, `AsNoTracking()`, `ApplyOrder()`, `ApplyOrderDescending()`, `OrderBy()`… |
| An EDA README | package-docs | `Infrastructure.EDA.1.0.5/README.md` is the **Provider** (REST client) README. The Result README is a copy of the Domain README. Api, Observability, EDA.Abstractions, EDA.InMemory, EDA.Outbox.EntityFramework and Analyzers ship no README at all. |

I learned the real shapes by dumping the public API with `MetadataLoadContext` (`tools/ApiDump`, output in `tools/api/*.txt`) and by probing DI registrations at runtime (`tools/Probe`). I tried to install ilspycmd to read the IL, but that was not permitted.

## 4. Workarounds and bypasses
1. **NU1605 restore failure.** A project that references only `Dsr.Architecture.Application 2.0.0` fails to restore. The package depends on M.E.DI.Abstractions ≥10.0.3 directly and on ≥10.0.15 through EDA.Abstractions. I fixed it with `CentralPackageTransitivePinningEnabled` plus pins to 10.0.15.
2. **The host has to supply services the behaviors need.** `AddDsrApplication` registers all 8 behaviors but none of their dependencies. I added `IDomainEventCollector` (scoped), the Application `IDomainEventDispatcher`, `IOutboxWriter`, `IIdempotencyStore` (`OutcomeIdempotencyStore`, from the sample) and `ITransactionalUnitOfWork`. No package implements the collector, the dispatcher or `IOutboxWriter`.
3. **`ITransactionalUnitOfWork` alias.** `EnlistInMultiContextUnitOfWork()` registers only `ITransactionalEFUnitOfWork`, but `TransactionBehavior` asks for `ITransactionalUnitOfWork`. I registered a factory that maps one to the other.
4. **Contexts enlisted up front.** `TransactionBehavior` opens the transaction before MediatR resolves the handler, so `MultiContextUnitOfWork` had "No DbContexts registered in scope". The factory now calls `Accessor.GetOrAdd<OrderingDbContext/InventoryDbContext>()` itself.
5. **Shared physical connection.** "Same connection string" (README Scenario 4) is not enough. I call `inventory.Database.SetDbConnection(ordering.Database.GetDbConnection())`.
6. **DSR0007 suppressed** with `#pragma` on the one dispatcher class, because the analyzer rejects every possible implementation (see §8).
7. **Domain events reach integration events through my own code.** `OutboxDomainEventDispatcher` passes events to `IOutboxWriter`. My `ModuleOutboxWriter` hands them to module `INotificationHandler`s through MediatR, and Ordering's handler calls `IEventBus.PublishAsync`, which goes to the EF outbox in the same transaction. I used `IEventBus` because `Application.Abstractions.IEventPublisher` has no implementation anywhere.
8. **`IEventContextAccessor`.** `IEventBus` cannot be resolved without one, and none ships. I wrote `CorrelationEventContextAccessor`.
9. **Inbox.** No `IInboxStore` ships. Turning `UseInboxIdempotency` off passes the validator, but the middleware is still registered and wired. I added a null `DisabledInboxStore`, so there is **no dedup on redelivery**. This is marked with a `ponytail:` comment.
10. **Spec pipeline.** The default compiled-query pipeline crashes on `GetAsync(spec)`. I set `FeatureFlags:Persistence:UseNewSpecificationEvaluator=true`.
11. **Schema creation.** I used `IRelationalDatabaseCreator.CreateTablesAsync` per context instead of migrations. `EnsureCreated` would skip the second module, because both modules share one database with separate schemas.

## 5. Where I got stuck
- **Iterations 12–13 (transactions):** "No DbContexts registered in scope", then "The specified transaction is not associated with the current connection". Nothing in the docs explains how contexts get enlisted or how the connection is shared.
- **Iteration 14 (spec query):** the default spec executor crashed. I only got past it by guessing that the feature flag would route around it.
- **Iterations 06–07:** the DSR0007 analyzer rejected every design I tried, including the one its own message recommends.
- **EDA in general:** there is no documentation. I found out the required composition (outbox, inbox, event context accessor, MapEvent/MapConsumer) one exception at a time.

## 6. Iterations
**18 logged build/test runs**:
- 01–02, 05: tool builds for API discovery
- 03–04, 06–08: solution builds
- 09–18: test runs

## 7. Packages used
- **Dsr.Architecture:** Application 2.0.0, Domain 1.0.6, Domain.Specifications 1.0.5, Result 1.0.0, Persistence.Abstractions 1.0.7, Infrastructure.Persistence.EntityFramework 1.0.5, Infrastructure.EDA 1.0.5, Infrastructure.EDA.Abstractions 1.0.0, Infrastructure.EDA.InMemory 1.0.0, Infrastructure.EDA.Outbox.EntityFramework 1.0.0, Api 1.0.0, Analyzers 1.0.0. Observability 1.0.0 comes in transitively.
- **Third-party:** Npgsql.EntityFrameworkCore.PostgreSQL 10.0.0, FluentValidation and MediatR 14 (transitive), xunit 2.9.3, Microsoft.AspNetCore.Mvc.Testing 10.0.3, Testcontainers.PostgreSql 4.8.1.

## 8. Framework behavior that looked wrong at runtime or compile time (exact text)
1. **Spec executor bug (default pipeline):** `System.ArgumentException: Expression of type 'System.Collections.Generic.List`1[Inventory.Domain.Product]' cannot be used for return type 'System.Threading.Tasks.Task`1[System.Collections.Generic.List`1[Inventory.Domain.Product]]'`. It happens at `AutoCompiledSpecificationExecutor.ExecuteAsync` ← `ExecuteSingleAsync` ← `ReadEFRepository.GetAsync`, for `new Specification<Guid,Product>(p => p.Id == id)` with `SingleOrDefault`. HTTP returns 500 `dsr.persistence.unknown`.
2. **DSR0007 analyzer:** `error DSR0007: IDomainEventDispatcher 'OutboxDomainEventDispatcher' references disallowed type 'Dsr.Architecture.Application.Abstractions.IOutboxWriter'. Dispatcher implementations may only use IOutboxWriter, domain events, and System types`. It fires on the type it allows, and also on the `IDomainEventDispatcher` interface being implemented.
3. **Inbox switch ignored:** with `ConfigureConsumerPipeline(o => o.UseInboxIdempotency = false)`, DI validation still fails with `Unable to resolve service for type '...EDA.Abstractions.Inbox.IInboxStore' while attempting to activate '...InboxIdempotencyMiddleware'`. The runtime log still shows `pipeline=[InboxIdempotencyMiddleware → ConsumerObservabilityMiddleware → RetryClassifierMiddleware → Terminal:Deserialize+Invoke<OrderPlacedIntegrationEvent>]`.
4. **Unregistered dependency only shows up at first publish:** `No service for type 'Dsr.Architecture.Domain.Events.IEventContextAccessor' has been registered.` comes from the `IEventBus` factory inside `AddEda` (invisible to `ValidateOnBuild`), and there is no implementation in any package.
5. **MultiContextUnitOfWork:** `No DbContexts registered in scope.` and then `The specified transaction is not associated with the current connection. Only transactions associated with the current connection may be used.` with two contexts on the same connection string (README Scenario 4 says this works).
6. **Swallowed errors:** because of item 5, a request whose handler would have returned a clean NotFound `Outcome` came back as 500 `{"title":"Internal error","detail":"Failed to persist changes.","code":"dsr.critical.unknown"}`. `TransactionBehavior` opens the transaction before the handler runs, so infrastructure misconfiguration hides business failures.
7. **AddEda R1 message:** it tells you to call `b.AddEfOutboxStore<TContext>()` on the builder, but that method is an `IServiceCollection` extension. AddEda also requires an outbox store and a database even when you only use the in-memory transport.

## Layout
```
src/BuildingBlocks/E3.BuildingBlocks   domain-event collector/dispatcher/outbox writer, event context accessor
src/Modules/Ordering/{Contracts,Domain,Application,Infrastructure}
src/Modules/Inventory/{Contracts,Domain,Application,Infrastructure}
src/Host/E3.Host                        composition root (only place that knows both modules)
tests/E3.Tests                          integration (WebApplicationFactory + Testcontainers) + module boundary tests
tools/ApiDump, tools/Probe, tools/api   API discovery used because the docs were insufficient
```
- **Ordering** sees Inventory only through `Inventory.Contracts`, using the `GetProductStock` query via MediatR.
- **Inventory** sees Ordering only through `Ordering.Contracts`, using `OrderPlacedIntegrationEvent`.
- Each module has its own DbContext and PostgreSQL schema (`ordering`, `inventory`) in one database.
