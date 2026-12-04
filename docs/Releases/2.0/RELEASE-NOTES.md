# Dsr.Architecture 2.0 release notes

**Status:** draft, not released. The recovery work packages fill in their own sections; WP-16 (FS-REL-16-RELEASE-2-0)
finalizes this file before any `release/*` tag (CLAUDE.md §R.1, §R.7; ADR-REL-012).

Every breaking change from 1.x needs an accepted recovery ADR and an entry here (CLAUDE.md §R.1).
The migration snippets must match the `[Obsolete]` messages word for word.

## Persistence: EF, Mongo, Dapper (WP-02a, FS-REL-02a-PERSISTENCE)

Persistence registration moves to one builder per provider. Each registers the context and its infrastructure, then one
repository per aggregate: `AddEfPersistence<TContext>(...)`, `AddMongoPersistence<TContext>(...)` and `AddDapperPersistence<TContext>(...)`,
followed by `.AddRepository<TId, TAggregate>()` (unified), `.AddReadRepository<TId, TAggregate>()` or `.AddWriteRepository<TId, TAggregate>()`.
Repositories are registered as closed scoped services through `RepositoryRegistration<TId, TAggregate>`, which enforces one owner context per
`(TId, TAggregate)`: a second claim from another context throws `InvalidOperationException` naming both contexts. Accepted ADR: ADR-REL-013.
Fixes REL-001 (builders), REL-010, REL-041 and REL-052; REL-038 is a partial close (see Known issues).

### API delta

| Package | Added | Obsolete (error: true) | Removed | Internalized | Kept |
|---|---|---|---|---|---|
| `Dsr.Architecture.Persistence.Abstractions` | `RepositoryRegistration<TId, TAggregate>` (new dependency: `Microsoft.Extensions.DependencyInjection.Abstractions` 10.0.3) | none | none | none | none |
| `Dsr.Architecture.Infrastructure.Persistence.EntityFramework` | `AddEfPersistence<TContext>`, `EfPersistenceBuilder<TContext>` (with `.EnlistInMultiContextUnitOfWork()`) | `AddUnifiedPersistence`, `AddReadOnlyPersistence`, `AddWritePersistence`, `AddTrackedDbContext`, `AddMultiContextUnitOfWork` | none | none | `AddCompiledQueriesPersistence` (a separate required call), `AddValidationMode` (signature unchanged) |
| `Dsr.Architecture.Infrastructure.Persistence.Mongo` | `AddMongoPersistence<TContext>`, `MongoPersistenceBuilder<TContext>`, `MongoRepository<TContext, TId, TAggregate>` | none | `AddReadOnlyMongoPersistence`, `AddWriteMongoPersistence` (never published) | `AddUnifiedMongoPersistence` (public to internal; never published) | `AddMongoPersistenceWithOutbox`, `AddMongoSpecificationEvaluator` |
| `Dsr.Architecture.Infrastructure.Persistence.Dapper` | `AddDapperPersistence<TContext>`, `DapperPersistenceBuilder<TContext>` (new dependency: `Microsoft.Extensions.Options` 10.0.3, already transitive) | none | `AddUnifiedDapperPersistence`, `AddReadOnlyDapperPersistence`, `AddWriteDapperPersistence`, `AddTransactionalDapperUnitOfWork` (never published) | none | `TransactionalDapperUnitOfWork` (type kept; only its registration method is removed) |

### Migration: EF methods published in 1.0.5

The five EF methods are `[Obsolete(error: true)]` (compile error CS0619); their bodies are unchanged and they are removed in 3.0 (see `DEPRECATIONS.md`).
The migration snippets below match the `[Obsolete]` messages word for word.

| Method | Migration |
|---|---|
| `AddUnifiedPersistence<TContext>` | `Use services.AddEfPersistence<TContext>(o => …).AddRepository<TId, TAggregate>(); see the 2.0 release notes.` |
| `AddReadOnlyPersistence<TContext>` | `Use services.AddEfPersistence<TContext>(o => …).AddReadRepository<TId, TAggregate>(); see the 2.0 release notes.` |
| `AddWritePersistence<TContext>` | `Use services.AddEfPersistence<TContext>(o => …).AddWriteRepository<TId, TAggregate>(); see the 2.0 release notes.` |
| `AddTrackedDbContext<TContext>` | `Use services.AddEfPersistence<TContext>(o => …).EnlistInMultiContextUnitOfWork(); see the 2.0 release notes.` |
| `AddMultiContextUnitOfWork` | `Use .EnlistInMultiContextUnitOfWork() on each context: services.AddEfPersistence<TContext>(o => …).EnlistInMultiContextUnitOfWork(); see the 2.0 release notes.` |

Examples:

```csharp
// before (1.0.5)
services.AddUnifiedPersistence<AppDbContext>(o => o.UseSqlServer(connectionString));

// after (2.0)
services.AddCompiledQueriesPersistence();
services.AddEfPersistence<AppDbContext>(o => o.UseSqlServer(connectionString))
        .AddRepository<Guid, Order>();
```

Multi-context: call `.EnlistInMultiContextUnitOfWork()` on each context's builder (independent of call order relative to the `Add*Repository` calls).

### Notes

- **Singleton options (REL-052).** `AddEfPersistence` registers `DbContextOptions<TContext>` as a singleton (the context stays scoped). The options action runs
  once and must not depend on scoped services. This makes `AddValidationMode` with the flag on compose with `AddEfPersistence` in either registration order.
- **Compiled queries.** `AddCompiledQueriesPersistence()` stays a separate required call for EF read and unified repositories. Without it the missing
  `ICompiledSpecificationExecutor` fails when the repository is resolved, not at `ValidateOnBuild`: EF repositories are registered through a factory (REL-041)
  and `ValidateOnBuild` does not inspect factory dependencies. FS-REL-02a-EF-PROBE moves this to build time before 2.0.
- **`AddValidationMode` requires `PersistenceFeatureFlags` as an instance (REL-010).** `AddValidationMode<TContext>()` reads the flags from an instance registration,
  because deciding at registration time without building a provider is the REL-010 defect itself. `AddCompiledQueriesPersistence()` registers the flags that way, so call it first.
  `AddValidationMode` did not exist in published EF 1.0.5 (verified 2026-12-01 against the nuget.org package), so this constrains only unpublished API.

  ```csharp
  // before: flags missing, or registered after AddValidationMode, or through a factory or type
  services.AddValidationMode<AppDbContext>();

  // after
  services.AddCompiledQueriesPersistence();
  services.AddValidationMode<AppDbContext>();
  ```
- **EF atomicity claim removed.** The EF README no longer claims atomicity across different database contexts. The registration works (`.EnlistInMultiContextUnitOfWork()`),
  but cross-context atomicity semantics are decided by ADR-REL-007 and are not promised in 2.0.
- **Mongo and Dapper.** Mongo and Dapper registration methods that were never published are removed (table above); there is no migration path from 1.x. The Mongo builder registers
  no `IndexInitializer`: index creation stays with `AddMongoPersistenceWithOutbox` until FS-REL-02d. Dapper is alpha: registration parity is not behavioral parity (REL-012 to REL-016 are untouched).
- **Repository modes.** Unified mode registers `IRepository`, `IReadRepository` and `IWriteRepository` on the same scoped instance per scope.
- **Hosts.** A missing connection string (and database name for Mongo) fails at host start and names the option.

## Caching (WP-02b, FS-REL-02b-CACHING)
_Pending._

## Application (WP-02c, FS-REL-02c-APPLICATION)
_Pending._

### IRequest → IUseCase (FS-DR-MEDIATR, ADR-REL-020)

`Dsr.Architecture.Application` 1.0.5 (the latest published 1.x version) depended on **MediatR 14.0.0**: `IUseCase<TResponse>` derived
from MediatR's `IRequest<TResponse>`, handlers implemented `IRequestHandler<,>`, behaviors implemented `IPipelineBehavior<,>`, and
`AddDsrApplication` called `AddMediatR`. In 2.0 the framework dispatches use cases itself and no `src/` package depends on MediatR
(ADR-REL-020, option c). This is a breaking change for Application (accepted under CLAUDE.md §R.1). `Dsr.Architecture.Infrastructure.EDA`
was never published on nuget.org, so it has no 1.x migration. Consumers who still want MediatR keep it in their own application.

Use cases that derive from `ICommand<T>`, `IQuery<T>` or `IIdempotentCommand` keep their declaration; only use cases that derive
straight from `IRequest<T>` change. The "before" blocks below show 1.0.5 code and are illustrative: they are not compiled, so the
repository never restores MediatR. The "after" blocks are compiled verbatim by the Application test suite.

**IRequest → IUseCase.** Use `IUseCase<TResponse>` (or `ICommand<TResponse>` / `IQuery<TResponse>`). `MessageEnvelope<T>` is an `IUseCase<Outcome<MessageDispatchResult>>`.

<!-- dsr:illustrative -->
```csharp
// before (1.0.5, MediatR 14.0.0)
using MediatR;

public sealed record GetOrder(Guid OrderId) : IRequest<Outcome<OrderDto>>;
```

<!-- dsr:release-notes-snippet -->
```csharp
// after (2.0)
using System;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Contoso.Orders;

public sealed record OrderDto(Guid Id, string Sku);

public sealed record GetOrder(Guid OrderId) : IQuery<Outcome<OrderDto>>;
```

**IRequestHandler → IUseCaseHandler (`Handle` → `HandleAsync`).** The method is named `HandleAsync` and takes the use case and a `CancellationToken`.
`IIntegrationEventHandler<T>` now derives from `IUseCaseHandler<MessageEnvelope<T>, Outcome<MessageDispatchResult>>`, so its
implementations rename `Handle` to `HandleAsync` too.

<!-- dsr:illustrative -->
```csharp
// before (1.0.5, MediatR 14.0.0)
using MediatR;

public sealed class GetOrderHandler : IRequestHandler<GetOrder, Outcome<OrderDto>>
{
    public Task<Outcome<OrderDto>> Handle(GetOrder request, CancellationToken cancellationToken) =>
        Task.FromResult(Outcome<OrderDto>.Success(new OrderDto(request.OrderId, "sku-1")));
}
```

<!-- dsr:release-notes-snippet -->
```csharp
// after (2.0)
using System.Threading;
using System.Threading.Tasks;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Contoso.Orders;

public sealed class GetOrderHandler : IUseCaseHandler<GetOrder, Outcome<OrderDto>>
{
    public Task<Outcome<OrderDto>> HandleAsync(GetOrder useCase, CancellationToken cancellationToken) =>
        Task.FromResult(Outcome<OrderDto>.Success(new OrderDto(useCase.OrderId, "sku-1")));
}
```

Exactly one handler per use case type is required, counted across every scanned assembly of every `AddDsrApplication` call on the same container. Where a violation surfaces, and with which exception type:
- **Duplicate handlers:** `InvalidOperationException` at the `AddDsrApplication` call that introduces the second handler. The message names the use case, both handler types and the scanned assemblies of both calls.
- **Missing handler, in a generic host:** `OptionsValidationException` at host start, before any hosted service starts and before any request.
- **Missing handler, without a host:** `InvalidOperationException` at the first resolution of `IUseCaseDispatcher`.

The exception type depends on which check point fires first; the message text is the same. `ValidateOnBuild` alone does not run the missing-handler check.

**IPipelineBehavior → IUseCaseBehavior (`RequestHandlerDelegate<TResponse>` → `Func<CancellationToken, Task<TResponse>>`).** The continuation
is a plain `Func` that takes the cancellation token: pass your token to `next`. Behaviors run outermost-first in registration order. A behavior
registered after `AddDsrApplication` runs innermost, after the eight default behaviors; one registered before it runs outermost.

**Warning: a 1.x `IPipelineBehavior<,>` still compiles but is no longer executed.** If your application references MediatR directly, a custom `IPipelineBehavior<,>` keeps compiling,
but the framework dispatcher never runs it, and nothing fails at startup. Convert each one to `IUseCaseBehavior<,>` with the before/after pair below. Migration checklist: search your code for
`IPipelineBehavior`, `IRequestHandler` and `IMediator`, and convert or remove every hit.

<!-- dsr:illustrative -->
```csharp
// before (1.0.5, MediatR 14.0.0)
using MediatR;

public sealed class TimingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(
        TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        try { return await next(); }
        finally { Console.WriteLine(Stopwatch.GetElapsedTime(started)); }
    }
}
```

<!-- dsr:release-notes-snippet -->
```csharp
// after (2.0)
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Contoso.Orders;

public sealed class TimingBehavior<TUseCase, TResponse> : IUseCaseBehavior<TUseCase, TResponse>
    where TUseCase : IUseCase<TResponse>
    where TResponse : IResult
{
    public async Task<TResponse> HandleAsync(
        TUseCase useCase, Func<CancellationToken, Task<TResponse>> next, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            return await next(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Console.WriteLine(Stopwatch.GetElapsedTime(started));
        }
    }
}
```

**IMediator.Send → IUseCaseDispatcher.SendAsync.** Inject `IUseCaseDispatcher` (public, one method). `SendAsync<TResponse>` carries
`where TResponse : IResult`, because `IUseCase<out TResponse>` has that constraint. `IMediator` and `ISender` are no longer registered in the container.

<!-- dsr:illustrative -->
```csharp
// before (1.0.5, MediatR 14.0.0)
using MediatR;

public sealed class OrderService(IMediator mediator)
{
    public Task<Outcome<OrderDto>> GetAsync(Guid id, CancellationToken ct) =>
        mediator.Send(new GetOrder(id), ct);
}
```

<!-- dsr:release-notes-snippet -->
```csharp
// after (2.0)
using System;
using System.Threading;
using System.Threading.Tasks;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Contoso.Orders;

public sealed class OrderService(IUseCaseDispatcher dispatcher)
{
    public Task<Outcome<OrderDto>> GetAsync(Guid id, CancellationToken ct) =>
        dispatcher.SendAsync(new GetOrder(id), ct);
}
```

**Registration.** The `AddDsrApplication(configuration, assemblies)` call is unchanged, but it no longer calls `AddMediatR`. It scans the
assemblies you pass (default: the Application assembly) for use cases and `IUseCaseHandler<,>` implementations, registers the handlers
as transient, builds the dispatch registry at registration, registers `IUseCaseDispatcher`, and registers the eight default behaviors in
the same order as before (Validation, Authorization, Logging, Metrics, ExceptionHandling, Idempotency, Transaction, DomainEventDispatch).
The method carries `RequiresUnreferencedCode` and `RequiresDynamicCode` because the scan uses reflection. Remove your own `AddMediatR` call.
Add custom behaviors with `services.AddTransient(typeof(IUseCaseBehavior<,>), typeof(TimingBehavior<,>))`.

<!-- dsr:illustrative -->
```csharp
// before (1.0.5, MediatR 14.0.0)
services.AddDsrApplication(configuration, typeof(Program).Assembly);
services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(typeof(Program).Assembly)); // consumers who registered their own handlers
```

<!-- dsr:release-notes-snippet -->
```csharp
// after (2.0)
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Dsr.Architecture.Application;
using Dsr.Architecture.Application.UseCases;

namespace Contoso.Orders;

public static class OrdersRegistration
{
    public static IServiceCollection AddOrders(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDsrApplication(configuration, typeof(OrdersRegistration).Assembly);
        services.AddTransient(typeof(IUseCaseBehavior<,>), typeof(TimingBehavior<,>));
        return services;
    }
}
```

**A handler registered by hand is not dispatched.** The dispatcher finds handlers only through the assembly scan of `AddDsrApplication`.
A handler that you add with `services.AddTransient<IUseCaseHandler<TUseCase, TResponse>, THandler>()`, or whose assembly was not passed to the scan,
is not dispatched: `SendAsync` throws `InvalidOperationException`, and the message names the use case type and says to register it through
`AddDsrApplication(configuration, assemblies)`, passing the assembly that contains the use case and its handler.

**Other changes in this section.** `Dsr.Architecture.Infrastructure.EDA`'s `MediatorConsumerDispatcher` is now `UseCaseConsumerDispatcher` and dispatches
through `IUseCaseDispatcher` (the package was never published). Analyzer `DSR0005` (event publisher in a pipeline behavior) now matches
`IUseCaseBehavior<,>` and still matches `MediatR.IPipelineBehavior<,>` for consumers who keep MediatR; its title and message no longer name MediatR
(ID, category and severity are unchanged). The `MediatR` package reference is removed from `src/Directory.Packages.props`.

## EDA (WP-02d, FS-REL-02d-EDA)
_Pending._

## Dependencies (FS-DR-04)

Package versions for `src/` are now central (`src/Directory.Packages.props`) and exact. Floating versions (`10.0.*`, `2.5.*`, `12.*`) no longer resolve at pack time, so a package no longer ships a dependency floor that depends on the day it was packed. This fixes REL-073: a consumer that referenced only `Dsr.Architecture.Application` 2.0.0 failed restore with NU1605.

- **TryCatch removed from the providers.** `Dsr.Architecture.TryCatch` is no longer a dependency of `Dsr.Architecture.Infrastructure.Persistence.EntityFramework`, `.Mongo` and `.Dapper`, so `Newtonsoft.Json` no longer flows to their consumers.
- **Provider -> Utilities.** `Dsr.Architecture.Infrastructure.Provider` now references `Dsr.Architecture.Utilities` as a project built from the same commit. The dependency version does not change (it was 1.0.5).
- **Raised floors.**
  - `Microsoft.Extensions.*` 10.0.3 -> 10.0.15: `DependencyInjection.Abstractions`, `Logging.Abstractions` and `Options` in Application; `DependencyInjection.Abstractions` in Persistence.Abstractions; `DependencyInjection`, `Hosting.Abstractions`, `Options` and `Logging.Abstractions` in Infrastructure.Caching; `Logging.Abstractions`, `DependencyInjection.Abstractions` and `Options` in Dapper; `Hosting.Abstractions`, `Logging.Abstractions` and `Options` in Mongo.
  - `Microsoft.Extensions.Hosting.Abstractions` 10.0.0 -> 10.0.15 in Persistence.EntityFramework.
  - `FluentValidation` 12.1.1 -> 12.2.0 in Application.
  - Floating to exact: the `Microsoft.Extensions.*` packages (10.0.*) become 10.0.15 in Observability, Infrastructure.EDA, EDA.Abstractions, EDA.InMemory, EDA.Outbox.EntityFramework and the Kafka and NATS providers; `Confluent.Kafka` 2.5.* becomes 2.5.3; `NATS.Net` 2.5.* becomes 2.5.16; `FluentValidation` 12.* becomes 12.2.0 in Infrastructure.EDA.
- **Dapper: Npgsql 9.0.0 -> 10.0.0** (R-DEP-3).

## Known issues (CLAUDE.md §R.7)

- **Mongo unified mode exposes `IRepository` (FS-REL-02a-PERSISTENCE).** `AddMongoPersistence<TContext>(...).AddRepository<TId, TAggregate>()` registers `IRepository`, so the
  `SaveChangesAsync` semantic mismatch (REL-017, WP-08, ADR-REL-007: Mongo `SaveChangesAsync` does not commit) is reachable through the builder. Behavior is unchanged.
- **Mongo stays Preview.**
- **REL-001 is open on the Mongo outbox path until FS-REL-02d.** `AddMongoPersistenceWithOutbox` is kept unchanged and still fails to build a valid container (REL-001, REL-042);
  FS-REL-02d removes it. REL-038 (`AddCachedReadRepository`) is a partial close: it no longer reproduces over the builders but still does over `AddMongoPersistenceWithOutbox` until 02b/02d.
- **Dapper is alpha (REL-012 to REL-016).** The builder fixes registration only.
- **FS-REL-02a-EF-PROBE must land before 2.0 (ARCHITECTURE_BACKLOG.md).** A missing compiled-query registration (`AddCompiledQueriesPersistence()`) is detected at resolution time,
  not at `ValidateOnBuild`, and the `AddValidationMode` exception message is misleading for factory and type registrations of `PersistenceFeatureFlags`.
