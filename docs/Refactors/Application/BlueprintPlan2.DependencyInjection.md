# §3 — Dependency Injection (Full Wiring)

> Companion to `BlueprintPlan2.md`. Full replacement for
> `src/Dsr.Architecture.Application/DependencyInjection.cs`.

---

## 3.1 Final `DependencyInjection.cs`

```csharp
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Behaviors;
using Dsr.Architecture.Application.Compatibility;
using Dsr.Architecture.Application.Policies;
using Dsr.Architecture.Application.Settings;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Persistence.Abstractions;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Dsr.Architecture.Application;

public static class DependencyInjection
{
    /// <summary>
    /// Registers Application services with default pipeline options. All
    /// behaviors enabled; no legacy flags.
    /// </summary>
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
        => services.AddApplicationServices(_ => { });

    /// <summary>
    /// Registers Application services with custom pipeline options.
    ///
    /// Behavior ORDER (outermost → innermost):
    ///   Validation → Authorization → Logging → Metrics → ExceptionHandling
    ///              → Idempotency → Transaction → DomainEventDispatch → Handler
    ///
    /// MediatR executes behaviors in registration order. `AddOpenBehavior` appends,
    /// so the ORDER OF REGISTRATION BELOW IS THE EXECUTION ORDER.
    /// </summary>
    public static IServiceCollection AddApplicationServices(
        this IServiceCollection services,
        Action<ApplicationPipelineOptions> configurePipeline)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configurePipeline);

        var opts = new ApplicationPipelineOptions();
        configurePipeline(opts);
        services.AddSingleton(opts);
        services.AddOptions<LoggingRedactionOptions>();

        // ---- Core singletons -----------------------------------------------
        services.TryAddSingleton<ApplicationTelemetry>();
        services.TryAddSingleton<IErrorPolicy, DefaultErrorPolicy>();
        services.TryAddSingleton<IRequestSanitizer, NullRequestSanitizer>();

        // ---- Null-object fallbacks (Phase 1 ergonomics) -------------------
        services.TryAddScoped<IDomainEventCollector, NullDomainEventCollector>();
        services.TryAddSingleton<IDomainEventDispatcher, NullDomainEventDispatcher>();
        services.TryAddSingleton<IIdempotencyStore, NoOpIdempotencyStore>();

        // ---- Compatibility wiring -----------------------------------------
        if (opts.UseLegacyIdempotency)
        {
            services.Replace(ServiceDescriptor.Scoped<IIdempotencyStore>(sp =>
            {
                var legacy = sp.GetService<ILegacyIdempotencyStore>();
                return legacy is null
                    ? new NoOpIdempotencyStore()
                    : ActivatorUtilities.CreateInstance<LegacyIdempotencyStoreAdapter>(sp, legacy);
            }));
        }

        if (opts.UseLegacyTransaction)
        {
            services.TryAddScoped<ITransactionalUnitOfWork>(sp =>
            {
                var existing = sp.GetServices<ITransactionalUnitOfWork>()
                                 .FirstOrDefault(x => x is not LegacyUnitOfWorkAdapter);
                if (existing is not null) return existing;

                var legacy = sp.GetRequiredService<IUnitOfWork>();
                return ActivatorUtilities.CreateInstance<LegacyUnitOfWorkAdapter>(sp, legacy);
            });
        }

        // ---- MediatR pipeline ----------------------------------------------
        services.AddMediatR(config =>
        {
            config.RegisterServicesFromAssembly(typeof(ValidationBehavior<,>).Assembly);

            if (opts.UseValidation)
                config.AddOpenBehavior(typeof(ValidationBehavior<,>));

            if (opts.UseAuthorization)
                config.AddOpenBehavior(typeof(AuthorizationBehavior<,>));

            if (opts.UseLogging)
                config.AddOpenBehavior(typeof(LoggingBehavior<,>));

            if (opts.UseMetrics)
                config.AddOpenBehavior(typeof(MetricsBehavior<,>));

            // ExceptionHandling is ALWAYS registered. Never optional.
            config.AddOpenBehavior(typeof(ExceptionHandlingBehavior<,>));

            if (opts.UseIdempotency)
                config.AddOpenBehavior(typeof(IdempotencyBehavior<,>));

            if (opts.UseTransaction)
                config.AddOpenBehavior(typeof(TransactionBehavior<,>));

            if (opts.UseDomainEventDispatch)
                config.AddOpenBehavior(typeof(DomainEventDispatchBehavior<,>));
        });

        return services;
    }

    /// <summary>
    /// Consumers register FluentValidation validators defined in their own
    /// assemblies by calling this. Kept as a thin wrapper for explicitness.
    /// </summary>
    public static IServiceCollection AddApplicationValidators(
        this IServiceCollection services,
        params System.Reflection.Assembly[] assemblies)
    {
        services.AddValidatorsFromAssemblies(assemblies, includeInternalTypes: false);
        return services;
    }

    /// <summary>
    /// Registers handlers for MediatR from consumer assemblies.
    /// </summary>
    public static IServiceCollection AddApplicationHandlersFrom(
        this IServiceCollection services,
        params System.Reflection.Assembly[] assemblies)
    {
        services.AddMediatR(cfg =>
        {
            foreach (var asm in assemblies)
                cfg.RegisterServicesFromAssembly(asm);
        });
        return services;
    }

    /// <summary>
    /// Register a legacy idempotency store implementation (1.0.x semantics).
    /// Ignored when <c>UseLegacyIdempotency = false</c>.
    /// </summary>
    public static IServiceCollection AddLegacyIdempotencyStore<TStore>(
        this IServiceCollection services)
        where TStore : class, ILegacyIdempotencyStore
    {
        services.TryAddScoped<ILegacyIdempotencyStore, TStore>();
        return services;
    }
}
```

---

## 3.2 Execution order (explicit)

MediatR 14 executes `IPipelineBehavior<,>` in registration order, outermost
first. The order above resolves to:

```
request in
 │
 ├─ ValidationBehavior
 │   └─ AuthorizationBehavior
 │       └─ LoggingBehavior                (Activity + log enter/exit)
 │           └─ MetricsBehavior            (histogram + counter)
 │               └─ ExceptionHandlingBehavior
 │                   └─ IdempotencyBehavior    (commands only)
 │                       └─ TransactionBehavior  (commands only)
 │                           └─ DomainEventDispatchBehavior (commands only)
 │                               └─ Handler
 │
 └─ response out (in reverse order)
```

The conditional generic constraints on `IdempotencyBehavior`,
`TransactionBehavior`, and `DomainEventDispatchBehavior` cause MediatR to skip
them automatically for requests that do not satisfy the constraint (queries,
commands without `IIdempotentCommand`, etc.).

---

## 3.3 Feature-flag reference

| Flag                                      | Default | Purpose                                             | Removed in |
|-------------------------------------------|---------|-----------------------------------------------------|------------|
| `UseValidation`                           | true    | FluentValidation behavior                           | —          |
| `UseAuthorization`                        | true    | `IUseCaseAuthorizer<T>` behavior                    | —          |
| `UseLogging`                              | true    | Structured logging + Activity                        | —          |
| `UseMetrics`                              | true    | OpenTelemetry counters/histograms                   | —          |
| `UseIdempotency`                          | true    | `IIdempotencyStore.TryBeginAsync` based reservation | —          |
| `UseTransaction`                          | true    | `ITransactionalUnitOfWork`-scoped commit            | —          |
| `UseDomainEventDispatch`                  | true    | `IDomainEventDispatcher` flush                      | —          |
| `UseLegacyTransaction`                    | false   | Adapt `IUnitOfWork` → `ITransactionalUnitOfWork`    | 2.0.0      |
| `UseLegacyIdempotency`                    | false   | Adapt `ILegacyIdempotencyStore` → new contract      | 2.0.0      |
| `UseLegacyUseCase`                        | true    | Keep abstract base classes visible                  | 2.0.0      |
| `LoggingRedactionOptions.PayloadLogging`  | false   | Emit full request/response payloads                 | default stays false post-2.0 |

---

## 3.4 Consumer usage patterns

### 3.4.1 Minimal (new consumer, Phase 1)

```csharp
var services = new ServiceCollection();
services.AddApplicationServices();
services.AddApplicationHandlersFrom(typeof(CreateOrderHandler).Assembly);
services.AddApplicationValidators(typeof(CreateOrderValidator).Assembly);

services.AddScoped<ITransactionalUnitOfWork, EfTransactionalUnitOfWork>();
services.AddScoped<IDomainEventCollector, EfDomainEventCollector>();
services.AddSingleton<IDomainEventDispatcher, OutboxDomainEventDispatcher>();
services.AddScoped<IIdempotencyStore, EfIdempotencyStore>();
```

### 3.4.2 Legacy consumer migrating from 1.0.x

```csharp
services.AddApplicationServices(o =>
{
    o.UseLegacyTransaction  = true;   // adapt existing IUnitOfWork
    o.UseLegacyIdempotency  = true;   // adapt existing legacy store
    o.UseLegacyUseCase      = true;   // abstract bases retained
});

services.AddScoped<IUnitOfWork, EfUnitOfWork>();             // legacy
services.AddLegacyIdempotencyStore<MyLegacyStore>();         // legacy
```

### 3.4.3 Pure Kafka consumer host (no HTTP)

```csharp
services.AddApplicationServices(o =>
{
    o.UseAuthorization = false;       // system principal assumed
    o.UseValidation    = true;
    o.UseLogging       = true;
    o.UseMetrics       = true;
    o.UseIdempotency   = true;        // inbox handles de-dup, this is extra safety
    o.UseTransaction   = true;
    o.UseDomainEventDispatch = true;
});
services.AddScoped<ITransactionalUnitOfWork, EfTransactionalUnitOfWork>();
services.AddScoped<IIdempotencyStore, EfIdempotencyStore>();
services.AddScoped<IDomainEventCollector, EfDomainEventCollector>();
services.AddSingleton<IDomainEventDispatcher, OutboxDomainEventDispatcher>();

// Message handler registration — one per consumed event type
services.AddScoped<IMessageHandler<OrderPlaced>, OnOrderPlaced>();
services.AddHostedService<KafkaConsumerHost>();
```

---

*End of §3 — Dependency Injection.*
