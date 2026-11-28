# §2 — Compatibility Layer

> Companion to `BlueprintPlan2.md`. All adapters here are REAL, compilable
> code. Live during Phase 1–2. Removed in Phase 3 (v2.0.0).

---

## 2.1 Legacy `IUseCase<TResponse>` and abstract bases

File: `src/Dsr.Architecture.Application/Compatibility/LegacyUseCase.cs` — **CREATE**.

```csharp
// Legacy surface retained for binary compatibility with 1.0.x consumers.
// Marked [Obsolete] — removed in 2.0.0.
//
// Consumers are expected to migrate to `sealed record` types implementing the
// marker interfaces ICommand<TResponse> / IQuery<TResponse>.

using Dsr.Architecture.Result;
using MediatR;

namespace Dsr.Architecture.Application.UseCases;

#pragma warning disable CS0618 // suppress the obsolete warnings inside the compat shim

/// <summary>
/// Legacy two-parameter marker. Preserved so 1.0.x consumer handlers resolve.
/// </summary>
[Obsolete("Use IUseCase<TResponse>. Removed in 2.0.0.", error: false)]
public interface IUseCase<TRequest, TResponse> : IUseCase<TResponse>
    where TResponse : IResult
{
    TRequest? Request { get; set; }
}

/// <summary>Legacy abstract base. Removed in 2.0.0.</summary>
[Obsolete("Convert to a sealed record implementing ICommand<TResponse>/IQuery<TResponse>. Removed in 2.0.0.", error: false)]
public abstract class UseCase<TResponse> : IUseCase<TResponse>
    where TResponse : IResult
{
    protected UseCase() { }
    protected UseCase(object? request) { LegacyRequest = request; }

    // Non-dynamic replacement — legacy callers that set `Request = ...` bind here
    // through the two-parameter subclass below. The property is typed as object?
    // (not dynamic) to satisfy DSR0001.
    protected object? LegacyRequest { get; set; }
}

[Obsolete("Convert to a sealed record implementing ICommand<TResponse>/IQuery<TResponse>. Removed in 2.0.0.", error: false)]
public abstract class UseCase<TRequest, TResponse>
    : UseCase<TResponse>, IUseCase<TRequest, TResponse>
    where TResponse : IResult
{
    protected UseCase(TRequest? request) : base(request) { Request = request; }

    public TRequest? Request
    {
        get => (TRequest?)LegacyRequest;
        set => LegacyRequest = value;
    }
}

[Obsolete("Convert to a sealed record implementing ICommand<TResponse>. Removed in 2.0.0.", error: false)]
public abstract class Command<TResponse> : UseCase<TResponse>, ICommand<TResponse>
    where TResponse : IResult
{
    protected Command() { }
    protected Command(object? request) : base(request) { }
}

[Obsolete("Convert to a sealed record implementing ICommand<TResponse>. Removed in 2.0.0.", error: false)]
public abstract class Command<TRequest, TResponse>
    : UseCase<TRequest, TResponse>, ICommand<TResponse>, IUseCase<TRequest, TResponse>
    where TResponse : IResult
{
    protected Command(TRequest? request) : base(request) { }
}

[Obsolete("Convert to a sealed record implementing IQuery<TResponse>. Removed in 2.0.0.", error: false)]
public abstract class Query<TResponse> : UseCase<TResponse>, IQuery<TResponse>
    where TResponse : IResult
{
    protected Query() { }
    protected Query(object? request) : base(request) { }
}

[Obsolete("Convert to a sealed record implementing IQuery<TResponse>. Removed in 2.0.0.", error: false)]
public abstract class Query<TRequest, TResponse>
    : UseCase<TRequest, TResponse>, IQuery<TResponse>, IUseCase<TRequest, TResponse>
    where TResponse : IResult
{
    protected Query(TRequest? request) : base(request) { }
}

#pragma warning restore CS0618
```

**Key properties of the shim:**

- `dynamic` is replaced with `object?` in the legacy `LegacyRequest` property.
  Analyzer `DSR0001` no longer fires. Legacy consumers compiled against 1.0.x
  still bind because the publicly visible member `Request` remains of type
  `TRequest?`.
- The shim classes live in the `UseCases` namespace to preserve source-level
  compatibility for consumers importing
  `using Dsr.Architecture.Application.UseCases;`.
- Deleted in Phase 3.

### Migration helper — `LegacyUseCaseMigrationAnalyzer` (optional, Phase 2)

Shipped in `Dsr.Architecture.Analyzers`:

```csharp
// Roslyn diagnostic: DSR0010 — suggests converting legacy Command<>/Query<> to records.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class LegacyUseCaseMigrationAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        id: "DSR0010",
        title: "Convert legacy abstract UseCase to sealed record",
        messageFormat: "Type '{0}' inherits the obsolete {1}. Convert to 'sealed record {0} : ICommand<...>' before 2.0.0.",
        category: "Migration",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics
        => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext ctx)
    {
        ctx.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        ctx.EnableConcurrentExecution();
        ctx.RegisterSymbolAction(AnalyzeNamedType, SymbolKind.NamedType);
    }

    private static void AnalyzeNamedType(SymbolAnalysisContext ctx)
    {
        if (ctx.Symbol is not INamedTypeSymbol t || t.BaseType is null) return;

        var b = t.BaseType.ConstructedFrom.ToDisplayString();
        if (b is "Dsr.Architecture.Application.UseCases.Command<TResponse>"
              or "Dsr.Architecture.Application.UseCases.Command<TRequest, TResponse>"
              or "Dsr.Architecture.Application.UseCases.Query<TResponse>"
              or "Dsr.Architecture.Application.UseCases.Query<TRequest, TResponse>"
              or "Dsr.Architecture.Application.UseCases.UseCase<TResponse>"
              or "Dsr.Architecture.Application.UseCases.UseCase<TRequest, TResponse>")
        {
            ctx.ReportDiagnostic(Diagnostic.Create(Rule, t.Locations[0], t.Name, b));
        }
    }
}
```

---

## 2.2 Legacy `IIdempotencyStore` adapter

Most consumers already registered an `IIdempotencyStore` with the old
`GetAsync`/`SaveAsync` pair. Phase 1 ships a dual-mode adapter that exposes
the new `TryBeginAsync` contract against the legacy surface.

File: `src/Dsr.Architecture.Application/Compatibility/LegacyIdempotencyStoreAdapter.cs` — **CREATE**.

```csharp
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Result;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Application.Compatibility;

/// <summary>
/// Adapter that allows a legacy store implementing only Get/Save to participate
/// in the new TryBeginAsync contract. TOCTOU unavoidable at this layer — adapter
/// emits a warning to encourage migration.
/// </summary>
internal sealed class LegacyIdempotencyStoreAdapter(
    ILegacyIdempotencyStore legacy,
    ILogger<LegacyIdempotencyStoreAdapter> logger)
    : IIdempotencyStore
{
    private readonly ILegacyIdempotencyStore _legacy = legacy;
    private readonly ILogger<LegacyIdempotencyStoreAdapter> _logger = logger;

    public async Task<IIdempotencyReservation> TryBeginAsync(
        string key,
        TimeSpan? ttl,
        CancellationToken cancellationToken = default)
    {
        _logger.LogWarning(
            "Using legacy IIdempotencyStore adapter for key {Key}. TOCTOU semantics active. " +
            "Migrate to TryBeginAsync for at-least-once safety.",
            key);

        var existing = await _legacy.GetAsync(key, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
            return new LegacyReservation(key, owner: false, existing, _legacy);

        return new LegacyReservation(key, owner: true, existing: null, _legacy);
    }

    private sealed class LegacyReservation(
        string key,
        bool owner,
        IResult? existing,
        ILegacyIdempotencyStore store) : IIdempotencyReservation
    {
        public string Key => key;
        public bool IsOwner => owner;
        public IResult? Existing => existing;

        public Task CompleteAsync(IResult result, CancellationToken ct = default)
            => owner ? store.SaveAsync(key, result, ct) : Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>
/// Legacy contract kept only for the adapter. Consumers register this interface
/// through <c>AddLegacyIdempotencyStore&lt;T&gt;()</c>.
/// </summary>
public interface ILegacyIdempotencyStore
{
    Task<IResult?> GetAsync(string key, CancellationToken ct);
    Task SaveAsync(string key, IResult result, CancellationToken ct);
}
```

**Wiring (automatic when `UseLegacyIdempotency = true`):**

```csharp
// Registered by DependencyInjection.AddApplicationServices when
// ApplicationPipelineOptions.UseLegacyIdempotency == true AND the consumer
// has registered an ILegacyIdempotencyStore implementation.

if (opts.UseLegacyIdempotency)
{
    services.TryAddScoped<IIdempotencyStore>(sp =>
    {
        var legacy = sp.GetService<ILegacyIdempotencyStore>();
        if (legacy is null)
            return new NoOpIdempotencyStore();
        return ActivatorUtilities.CreateInstance<LegacyIdempotencyStoreAdapter>(sp, legacy);
    });
}
```

Removed in Phase 3. After removal, any consumer still registering
`ILegacyIdempotencyStore` will get a build break (by design).

---

## 2.3 Legacy `IUnitOfWork` → `ITransactionalUnitOfWork` adapter

Some consumers registered only the non-transactional `IUnitOfWork` from 1.0.x.
Phase 2 TransactionBehavior requires `ITransactionalUnitOfWork`. Adapter
fakes a transaction via a single `SaveChangesAsync` call.

File: `src/Dsr.Architecture.Application/Compatibility/LegacyUnitOfWorkAdapter.cs` — **CREATE**.

```csharp
using Dsr.Architecture.Persistence.Abstractions;

namespace Dsr.Architecture.Application.Compatibility;

/// <summary>
/// Wraps a legacy <see cref="IUnitOfWork"/> so <see cref="ITransactionalUnitOfWork"/>
/// consumers see the same contract. TRUE transactional atomicity is NOT
/// guaranteed — SaveChangesAsync-level atomicity is all we can offer.
/// Emits a warning at first use.
/// </summary>
internal sealed class LegacyUnitOfWorkAdapter(
    IUnitOfWork legacy,
    Microsoft.Extensions.Logging.ILogger<LegacyUnitOfWorkAdapter> logger)
    : ITransactionalUnitOfWork
{
    private readonly IUnitOfWork _legacy = legacy;
    private readonly Microsoft.Extensions.Logging.ILogger<LegacyUnitOfWorkAdapter> _logger = logger;
    private int _warned;

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        => _legacy.SaveChangesAsync(cancellationToken);

    public async Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _warned, 1) == 0)
        {
            _logger.LogWarning(
                "LegacyUnitOfWorkAdapter in use — rollback semantics are best-effort. " +
                "Register ITransactionalUnitOfWork explicitly before 2.0.0.");
        }

        try
        {
            await operation(cancellationToken).ConfigureAwait(false);
            await _legacy.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Legacy IUnitOfWork has no rollback primitive; the underlying
            // provider's implicit transaction discards uncommitted changes
            // when the DbContext / session is disposed at scope end.
            throw;
        }
    }

    public void Dispose() => _legacy.Dispose();
}
```

**Wiring (automatic when `UseLegacyTransaction = true`):**

```csharp
if (opts.UseLegacyTransaction)
{
    services.TryAddScoped<ITransactionalUnitOfWork>(sp =>
    {
        var txn = sp.GetService<ITransactionalUnitOfWork>();
        if (txn is not null) return txn;

        var legacy = sp.GetRequiredService<IUnitOfWork>();
        return ActivatorUtilities.CreateInstance<LegacyUnitOfWorkAdapter>(sp, legacy);
    });
}
```

Removed in Phase 3.

---

## 2.4 Default domain-event collector (null-object)

Phase 1 ships a no-op collector so consumers not yet raising events compile
and run without registering anything extra.

File: `src/Dsr.Architecture.Application/Compatibility/NullDomainEventCollector.cs` — **CREATE**.

```csharp
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Domain.Events;

namespace Dsr.Architecture.Application.Compatibility;

internal sealed class NullDomainEventCollector : IDomainEventCollector
{
    private static readonly IReadOnlyCollection<IDomainEvent> Empty = Array.Empty<IDomainEvent>();

    public void Collect(IDomainEvent domainEvent) { /* discarded */ }
    public IReadOnlyCollection<IDomainEvent> Pending => Empty;
    public void Clear() { }
}

internal sealed class NullDomainEventDispatcher : IDomainEventDispatcher
{
    public Task DispatchAsync(
        IReadOnlyCollection<IDomainEvent> events,
        CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}

internal sealed class NoOpIdempotencyStore : IIdempotencyStore
{
    public Task<IIdempotencyReservation> TryBeginAsync(
        string key, TimeSpan? ttl, CancellationToken ct = default)
        => Task.FromResult<IIdempotencyReservation>(new NoOpReservation(key));

    private sealed class NoOpReservation(string key) : IIdempotencyReservation
    {
        public string Key => key;
        public bool IsOwner => true;
        public Dsr.Architecture.Result.IResult? Existing => null;
        public Task CompleteAsync(Dsr.Architecture.Result.IResult r, CancellationToken ct = default)
            => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

internal sealed class NullRequestSanitizer : IRequestSanitizer
{
    public object? Redact(object? payload) => payload?.GetType().Name;
}
```

---

## 2.5 Removal timeline

| Phase | Action                                                                                   |
|-------|------------------------------------------------------------------------------------------|
| 1.1.0 | Ship adapters above. No breaks. Warnings emitted on first use.                           |
| 1.2.0 | Emit `DSR0010` analyzer warnings on legacy base inheritance. Analyzer `DSR0004` warns on `GetAsync`/`SaveAsync` calls. |
| 2.0.0 | Delete every file in `Compatibility/`. Delete `UseCase.cs`/`Command.cs`/`Query.cs`. Delete `ILegacyIdempotencyStore`. Delete legacy members on `IIdempotencyStore`. |

---

*End of §2 — Compatibility Layer.*
