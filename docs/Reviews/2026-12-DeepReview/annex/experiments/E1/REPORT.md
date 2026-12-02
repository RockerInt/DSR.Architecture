# REPORT — E1 Catalog on Dsr.Architecture

## 1. Does it build?
**Yes.** `dotnet build Catalog.slnx` → 0 errors (logs/21-build.txt). The only warnings are 12× NU1903 for `SQLitePCLRaw.lib.e_sqlite3 2.1.11`,
which comes from Microsoft.EntityFrameworkCore.Sqlite 10.0.3 (third party, not the framework).

## 2. Do the tests pass?
**Yes: 13/13** (logs/22-test.txt). xUnit + `WebApplicationFactory<Program>`, with a fresh SQLite database file per test (real database, not the EF in-memory provider).
- Create → 200 + DTO, then GET by id returns it. Invalid create (empty name, price 0, price −1) → 400 `application/problem+json`.
- GET unknown id → 404 problem.
- List `?maxPrice=20` returns only active products priced strictly below 20, cheapest first. It excludes a deactivated product, a product at exactly 20 and a product at 150. `maxPrice=0` → 400.
- Update price → 200, and the change persists. Unknown id → 404. Invalid price → 400 and the stored price is unchanged.
- Deactivate → 200, and the change persists. A second deactivate, or a price change on an inactive product → the status for `ErrorCategory.BusinessRule` from `OutcomeHttpStatusMap`. Unknown id → 404.
- One probe test locks in the observed DI behaviour of `AddDsrApplication` (see §8.1).

## 3. Framework APIs that did not exist or had a different shape than documented
| Expected (source) | Reality |
|---|---|
| Repositories return `Result<T>` / `Result`, checked with `IsFailure` (Persistence.Abstractions README, EF README "Functional Result Pattern") | They return `Outcome<T>` / `Outcome` (struct) from `Dsr.Architecture.Result` |
| `Result`, `Error`, `ValidationCollector`, `Guard`, `DomainError`, `ErrorType`, `ErrorSeverity`, `PagedResult` live in Domain (Domain README) | Domain has none of them. `Outcome`, `Error(ErrorCode, ErrorCategory, msg)`, `ValidationCollector`, `PagedOutcome` are in `Dsr.Architecture.Result`. `Guard`, `DomainError`, `ErrorType`, `ErrorSeverity` don't exist |
| Result README describes the package | It is a verbatim copy of the Domain README (entities, aggregates…). `Outcome`, `ErrorCatalog`, `OutcomeExtensions.Map/Bind/Ensure` are not mentioned |
| `Specification.ApplyOrderBy` / `ApplyOrderByDescending` / `ApplyAsNoTracking()` / `ApplySplitQuery()` (Specifications README example) | `ApplyOrder` / `ApplyOrderDescending`. The no-tracking and split-query calls are `AsNoTracking()` / `AsSplitQuery()` (fluent, returning `ISpecification`). The `ApplyAs*` names don't exist |
| Spec `Or(ISpecification)` symmetric with `And` | `And(ISpecification)` but `Or(Specification)` (concrete type) |
| Application README: TransactionBehavior "commits `IUnitOfWork`", so register `IUnitOfWork` | `TransactionBehavior` requires `ITransactionalUnitOfWork` + `IDomainEventCollector` + `ICorrelationContext`. `DomainEventDispatchBehavior` requires `IDomainEventCollector` + `Application.Abstractions.IDomainEventDispatcher` |
| Sample: `IUseCaseV2`, `IQueryV2`, `ICommandV2`, `UseV2Outcome` flag, `*BehaviorV2`, `OutcomeIdempotencyStore` in `Infrastructure.EDA.Idempotency` registered as `IIdempotencyStoreV2` | None of the V2 names exist in Application 2.0.0 (types are `IQuery`/`ICommand`/`*Behavior`, there is no `UseV2Outcome` option, and the store is `IIdempotencyStore`). The sample uses project references, not packages |
| `Dsr.Architecture.Api` (used by the sample: `ToHttpResult`, `AddOutcomeProblemDetails`) | Works, but it has no README and no package-docs entry |
| `IDomainEventDispatcher` (one interface) | Two different interfaces with the same name: `Domain.Events.IDomainEventDispatcher` (IEnumerable) and `Application.Abstractions.IDomainEventDispatcher` (IReadOnlyCollection) → CS0104 ambiguity |
| `IRepository<Guid, Order>` in the README examples (no constraints mentioned) | `TId` carries undocumented constraints (`IComparable<TId>`, `IEquatable<TId>`), and `GetScalarAsync<T>` has an undocumented constraint on `T` (CS0314 / CS0425 when implementing a decorator) |
| `Outcome<T>.Value` usable after `IsSuccess` | `Value` is `T?` without `[MemberNotNullWhen]`, so every access warns CS8604 under nullable |

The `AddEfPersistence(...).AddRepository<,>()`, `AddCompiledQueriesPersistence(configuration)` and `AddDsrApplication(config, assemblies)` signatures matched the docs.

## 4. Workarounds and bypasses (and why)
1. **Direct `PackageReference` to `Microsoft.Extensions.DependencyInjection.Abstractions 10.0.15`** in Catalog.Application. Without it the build fails with NU1605, because the framework's own dependency floors are inconsistent (Application ≥10.0.3 vs EDA.Abstractions ≥10.0.15).
2. **`ScopedDomainEventCollector` and `LoggingDomainEventDispatcher`** (Infrastructure/DomainEvents.cs). The pipeline requires them unconditionally, and no framework package implements them.
3. **`ITransactionalUnitOfWork` bridge with eager enlistment** (Infrastructure/DependencyInjection.cs). The EF package only registers `ITransactionalEFUnitOfWork`, and `MultiContextUnitOfWork` throws when the transaction starts before any context is enlisted. The factory calls `Accessor.GetOrAdd<CatalogDbContext>()`. I used `.EnlistInMultiContextUnitOfWork()` with a single context only because it provides the only `ITransactionalUnitOfWork` implementation.
4. **`ProductReadRepository` decorator** (Infrastructure/ProductReadRepository.cs). It replaces the framework `IReadRepository<Guid, Product>` registration and delegates everything to the framework repository except `ListAsync`. That method is broken in the framework (§8.3), so it uses the framework's public `SpecificationQueryBuilder.BuildQuery(context, spec)` plus EF `ToListAsync`, and maps errors with `EfErrorTranslator`. The specification itself is still the framework `Specification<Guid, Product>`, and handlers still depend only on `IReadRepository`.
5. **`decimal Price` stored as `double`** (HasConversion). This is an EF Core SQLite limitation (no decimal comparison or ordering), not the framework.
6. **`Database.EnsureCreated()` at startup.** Neither the framework nor its docs say anything about schema creation or migrations.
7. **Reverse-engineered the public API** with a MetadataLoadContext dumper (tools/ApiDump → logs/api-dump.txt). The packages ship no XML docs and the READMEs don't match the binaries. Config section names (`Application:Pipeline`) came from the dll's string literals.

## 5. Where I got stuck
- **Commands failed with an opaque 500.** `{"title":"Internal error","detail":"Failed to persist changes.","code":"dsr.critical.unknown","category":"Critical"}` gives no hint of the cause, and the logged correlationId was empty. I only found the real cause (`No DbContexts registered in scope.`) after raising the `Dsr` log level (iteration 13).
- **List queries.** The documented feature flag (`UseNewSpecificationEvaluator`) switches pipelines but fails the same way. I needed a diagnostic test (iteration 18) to prove that every `ListAsync` shape fails, then built the decorator.

## 6. Iterations
**22** build/test runs (01–22; 01 was the API-dump tool build). Details are in logs/journal.md.

## 7. Packages used
Dsr.Architecture.Domain 1.0.6, Dsr.Architecture.Domain.Specifications 1.0.5, Dsr.Architecture.Application 2.0.0,
Dsr.Architecture.Infrastructure.Persistence.EntityFramework 1.0.5, Dsr.Architecture.Api 1.0.0.
Transitive: Dsr.Architecture.Result 1.0.0, Persistence.Abstractions 1.0.7, TryCatch 1.0.0, Observability 1.0.0, Infrastructure.EDA.Abstractions 1.0.0.
Third party: Microsoft.EntityFrameworkCore.Sqlite 10.0.3, Microsoft.Extensions.DependencyInjection.Abstractions 10.0.15 (pin),
Microsoft.AspNetCore.Mvc.Testing 10.0.3, xunit 2.9.3. Transitive: MediatR 14, FluentValidation 12.1.1.

## 8. Framework behaviour that looked wrong at runtime
1. **Pipeline flags don't gate registration.** With every `Application:Pipeline:Use*` set to `false`, `AddDsrApplication` still registers all 8 behaviours, and DI fails if their dependencies are missing:
   `Unable to resolve service for type 'Dsr.Architecture.Application.Abstractions.IDomainEventCollector' while attempting to activate 'Dsr.Architecture.Application.Behaviors.DomainEventDispatchBehavior`2[...]'`
   (with `UseDomainEventDispatch=false`), then
   `Unable to resolve service for type 'Dsr.Architecture.Persistence.Abstractions.ITransactionalUnitOfWork' while attempting to activate 'Dsr.Architecture.Application.Behaviors.TransactionBehavior`2[...]'`.
2. **TransactionBehavior + MultiContextUnitOfWork can't commit any command out of the box.**
   `fail: Dsr.Architecture.Application.Behaviors.TransactionBehavior  Transaction failed for UpdateProductPrice. System.InvalidOperationException: No DbContexts registered in scope. at MultiContextUnitOfWork.ExecuteInTransactionAsync`.
   This surfaced as HTTP 500 `"Failed to persist changes." dsr.critical.unknown`. It also masked a legitimate handler NotFound: update or deactivate on an unknown id returned 500 instead of 404.
3. **`ReadEFRepository.ListAsync` fails for every specification** (criteria-only, no criteria, ordered, paged, projected), on both the default auto-compiled pipeline and `UseNewSpecificationEvaluator=true`:
   `System.ArgumentException: Expression of type 'System.Collections.Generic.List`1[Catalog.Domain.Products.Product]' cannot be used for return type 'System.Threading.Tasks.Task`1[System.Collections.Generic.List`1[Catalog.Domain.Products.Product]]'`
   (at `AutoCompiledSpecificationExecutor.ExecuteAsync` or `SpecificationEvaluator.ExecuteListAsync` → EF `QueryCompiler.CreateCompiledAsyncQuery`). It was returned as `dsr.persistence.unknown / Critical`. `CountAsync` and `GetAsync`/`GetByIdAsync` work.
4. **Layering contradicts the docs.** `Dsr.Architecture.Domain.Specifications` depends on `Microsoft.EntityFrameworkCore`, so the Domain project pulls in EF Core, despite the README's "persistence-agnostic" and "Domain has zero external dependencies".
5. **Base `Entity` adds persisted columns.** It carries `Enable`, `CreateDate` and `ModifyDate` (public setters), which EF maps automatically. `Enable` overlaps with the required `IsActive`, which I kept as the explicit domain property.
6. **MediatR licence warning.** The transitive MediatR 14 logs `You do not have a valid license key for the Lucky Penny software MediatR...` on every host start (commercial licence implication not mentioned in the docs).
