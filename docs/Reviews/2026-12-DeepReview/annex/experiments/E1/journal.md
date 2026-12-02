# Journal — E1 Catalog (Dsr.Architecture)

## Pre-work (no build)
- Read REPOSITORY-README, package READMEs (Application, Domain, Result, Specifications, Persistence.Abstractions, EF) and the sample GreenfieldOutcomeService.
- Packages ship **no XML docs**, and the sample uses *project references* plus names that don't exist in the packages
  (`IUseCaseV2`, `IQueryV2`, `UseV2Outcome`, `OutcomeIdempotencyStore`, `Dsr.Architecture.Infrastructure.EDA.Idempotency`).
  So I wrote a reflection dumper (tools/ApiDump, MetadataLoadContext) → logs/api-dump.txt, and coded against the real API.
- Doc vs binary differences found up front (see REPORT §3): repositories return `Outcome<T>` (docs: `Result<T>`),
  `ApplyOrderBy`→`ApplyOrder`, `ApplyAsNoTracking`/`ApplySplitQuery` don't exist, Result/Validation types live in
  `Dsr.Architecture.Result` (Domain README lists them under Domain), `Dsr.Architecture.Api` package is undocumented (no README).
- `TransactionBehavior` ctor requires `ITransactionalUnitOfWork`; the only implementation is `MultiContextUnitOfWork`
  (plain `UnitOfWork<TContext>` is not transactional) → decided to use `.EnlistInMultiContextUnitOfWork()` even with a single context.
- SQLite chosen (no container needed; README lists SQLite). Decimal Price mapped to double because EF SQLite can't compare/order decimals.

## 01 build — tools/ApiDump
- OK. Only used to dump public API.

## 02 build — solution
- Error NU1605 (warning-as-error, package downgrade): `Dsr.Architecture.Application 2.0.0` depends on
  `Microsoft.Extensions.DependencyInjection.Abstractions >= 10.0.3` while its own dependency
  `Dsr.Architecture.Infrastructure.EDA.Abstractions 1.0.0` needs `>= 10.0.15`. Nearest-wins picks 10.0.3 → downgrade error.
- Conclusion: framework packaging bug (inconsistent dependency floors). Docs: nothing. Workaround: direct PackageReference to 10.0.15 in Catalog.Application.
- Also warning NU1903 (SQLitePCLRaw 2.1.11 high-severity advisory) from Microsoft.EntityFrameworkCore.Sqlite 10.0.3 — not framework.

## 03 build — solution
- 0 errors. Warnings CS8604: `Outcome<T>.Value` is `T?` with no `[MemberNotNullWhen(true, nameof(IsSuccess))]`, so every
  `outcome.Value` after an `IsSuccess` check warns. Switched handlers to framework `OutcomeExtensions.Map/Ensure` (Dsr.Architecture.Result.Functional),
  kept `!` where a raw value is needed. Docs: Result README doesn't mention Outcome/Map at all (it's a copy of the Domain README).
- Wrote integration tests (xUnit + WebApplicationFactory, per-test SQLite file).

## 04 build
- CS1503 in my test code: xUnit `Assert.Equal` has no message overload. My mistake, not framework. Added AssertStatusAsync helper.

## 05 build — OK.

## 06 test — 2 passed / 10 failed
- Every request: `InvalidOperationException: Unable to resolve service for type 'Dsr.Architecture.Application.Abstractions.IDomainEventCollector'
  while attempting to activate 'Dsr.Architecture.Application.Behaviors.DomainEventDispatchBehavior`2[...]'` → 500.
- I had `Application:Pipeline:UseDomainEventDispatch=false` (section name verified from the dll's string literals: `Application:Pipeline`).
  So the flag does NOT prevent the behavior from being registered (or isn't read). Looks wrong vs the option's name.
- No framework package contains an implementation of `IDomainEventCollector` nor of `Application.Abstractions.IDomainEventDispatcher`
  (only the sample's in-file stubs). Docs: Application README doesn't list required host services; it only mentions `IUnitOfWork`
  (which is also wrong: the behavior needs `ITransactionalUnitOfWork`). Missing docs.
- Fix: ScopedDomainEventCollector + LoggingDomainEventDispatcher in Infrastructure. Added a probe test dumping AddDsrApplication registrations.

## 07 build — 1 error / 08 test (stale binaries, same 10 failures; wasted iteration — I now only test after a green build)
- CS0104: `IDomainEventDispatcher` ambiguous between `Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher`
  (DispatchAsync(IReadOnlyCollection<IDomainEvent>)) and `Dsr.Architecture.Domain.Events.IDomainEventDispatcher`
  (DispatchAsync(IEnumerable<IDomainEvent>)). Two framework interfaces with the same name and different shapes; the sample
  uses a `using` alias for exactly this reason. Fix: alias.
- 08-test also showed: EF maps `Entity` base props `Enable`, `CreateDate`, `ModifyDate` as columns (framework base class
  carries an `Enable` flag that overlaps with my `IsActive`).

## 09 build — OK. 10 test — 3 passed / 10 failed
- Probe output: with ALL `Application:Pipeline:Use*` = false, AddDsrApplication still registers all 8 behaviors
  (Validation, Authorization, Logging, Metrics, ExceptionHandling, Idempotency, Transaction, DomainEventDispatch).
  It registers defaults for IErrorPolicy, IRequestSanitizer (NoOp), ICorrelationContext, telemetry; NOT for IDomainEventCollector,
  Application IDomainEventDispatcher, ITransactionalUnitOfWork. Flags are at best runtime pass-through; DI deps are still mandatory.
- New error: `Unable to resolve service for type 'Dsr.Architecture.Persistence.Abstractions.ITransactionalUnitOfWork' while attempting
  to activate 'Dsr.Architecture.Application.Behaviors.TransactionBehavior`2[...]'`. Expected: `.EnlistInMultiContextUnitOfWork()`
  registers `ITransactionalEFUnitOfWork` only. EF README Scenario 4 shows injecting `ITransactionalEFUnitOfWork`; nothing says the
  Application pipeline needs the base interface. Missing glue between two framework packages.
- Queries already work: GET unknown id → 404 problem; list maxPrice=0 → 400 via ValidationBehavior.
- Fix: `AddScoped<ITransactionalUnitOfWork>(sp => sp.GetRequiredService<ITransactionalEFUnitOfWork>())`.

## 11 build — OK. 12 test — 6 passed / 7 failed
- Commands → 500 problem `{"title":"Internal error","detail":"Failed to persist changes.","code":"dsr.critical.unknown","category":"Critical"}`.
  Problem details hide the real cause (and correlationId is empty).
- Update-price on an unknown id also → 500 instead of 404: the transaction failure overrides the handler's NotFound outcome.

## 13 test — rerun 2 tests with detailed logs (raised "Dsr" log level in appsettings; WebApplicationFactory reads it from the content root)
- Real cause: `fail: Dsr.Architecture.Application.Behaviors.TransactionBehavior  Transaction failed for UpdateProductPrice.
  System.InvalidOperationException: No DbContexts registered in scope. at MultiContextUnitOfWork.ExecuteInTransactionAsync`.
- Conclusion: framework bug in the composition of TransactionBehavior + MultiContextUnitOfWork: the behavior starts the transaction
  before the handler runs; the ScopedDbContextAccessor only enlists a context when a repository first asks for it, so at that moment
  there are none. Docs: EF README Scenario 4 shows ExecuteInTransactionAsync but not that a context must already be enlisted.
- Workaround: the ITransactionalUnitOfWork factory calls `Accessor.GetOrAdd<CatalogDbContext>()` before returning the UoW.

## 14 build — OK. 15 test — 12 passed / 1 failed
- Eager enlistment fixed all commands (create/update/deactivate + 404/400/BusinessRule paths).
- List endpoint → 500. Log: `fail: ...Observability.LoggingSpecificationExecutor  Specification FAILED: Product/ActiveProductsCheaperThanSpecification
  System.ArgumentException: Expression of type 'System.Collections.Generic.List`1[Catalog.Domain.Products.Product]' cannot be used for return type
  'System.Threading.Tasks.Task`1[System.Collections.Generic.List`1[Catalog.Domain.Products.Product]]'
  at ...QueryCompiler.CreateCompiledAsyncQuery ... at AutoCompiledSpecificationExecutor.ExecuteAsync`.
  A plain (non-compiled) SELECT with the right WHERE/ORDER BY ran successfully just before; then the compiled path blew up.
- Conclusion: framework bug in the default (auto-compiled) query engine: it passes a `ToList()`-shaped body to EF.CompileAsyncQuery.
  The default pipeline cannot execute a trivial criteria+order spec with ListAsync. README advertises this engine as the main feature.
- Workaround (config only, no code): `FeatureFlags:Persistence:UseNewSpecificationEvaluator=true` (README "Pipeline Migration Strategy") —
  routes through the new SpecificationEvaluator via CanarySpecificationExecutor.

## 16 test (config-only change) — 12 passed / 1 failed
- Flag took effect: stack is now `SpecificationEvaluator.ExecuteListAsync ← CanarySpecificationExecutor.ExecuteAsync ← ReadEFRepository.ListAsync`,
  but SAME ArgumentException ("Expression of type List<Product> cannot be used for return type Task<List<Product>>").
  So both the old and the new list pipeline share the defect. The feature-flag workaround does not help.
- Next: one diagnostic test that tries several spec shapes directly against IReadRepository to find a shape that works.

## 17 build — OK. 18 test — diagnostic only (SpecShapeDiagnostics, directly against IReadRepository<Guid,Product>)
- ListAsync criteria only / no criteria / criteria+order / +paging / explicit List cardinality / projection overload: ALL FAIL
  `dsr.persistence.unknown/Critical: Expression of type 'System.Collections.Generic.List`1[...]' cannot be used for return type 'System.Threading.Tasks.Task`1[System.Collections.Generic.List`1[...]]' (ArgumentException)`.
- CountAsync: OK. GetAsync: runs (NotFound on empty DB).
- Conclusion: the framework EF read repository cannot return any list with EF Core 10.0.3 (its declared dependency) on SQLite.
  The error is raised in EF's query compiler, so it is very likely provider-independent. README says "10 tests covering list queries".
- Workaround: Infrastructure decorator ListAsyncWorkaroundReadRepository registered as IReadRepository<Guid,Product>; it delegates to the
  framework IRepository except ListAsync, which uses the framework's public `SpecificationQueryBuilder.BuildQuery(context, spec)` + EF ToListAsync,
  and translates exceptions with the framework's `EfErrorTranslator`. Handlers/specification unchanged. Reverted the feature flag (it didn't help).
  Deleted the diagnostic test.

## 19 build — 19 errors (CS0314)
- Framework generic constraint on TId (`IComparable<TId>, IEquatable<TId>`) not documented anywhere (READMEs show `IRepository<Guid, Order>` only);
  my reflection dump didn't print constraints. Made the decorator concrete (ProductReadRepository : IReadRepository<Guid, Product>) — YAGNI anyway.

## 20 build — 1 error (CS0425)
- `IReadRepository.GetScalarAsync<T>` has a constraint on T that isn't documented. Used explicit interface implementation (inherits constraints).

## 21 build — OK (only NU1903 third-party warnings). 22 test — 13/13 passed.
- All endpoints green against a real SQLite file per test. Stopped iterating (22 of 25 used).
