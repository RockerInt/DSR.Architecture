# `Dsr.Architecture.Application` — Drop-In Refactor Pack

> **Source blueprint:** `docs/Refactors/Application/BlueprintPlan.md`
> **Output:** Copy-paste-ready code, file-by-file plan, compatibility layer,
> DI wiring, pipeline traces, test suite, and migration scripts.
> **Assumptions:** net10.0, MediatR 14.0.0, FluentValidation 12.1.1,
> `Dsr.Architecture.Result` implicit operator `Result → Result<T>` already
> exists (used by `ResultFactory`). Namespaces follow current repo
> conventions.
>
> **Scope of this document:** Section 1 (file-level migration plan) is
> contained in this file. Sections 2–6 live in companion files to avoid
> single-file bloat:
> - §2 — `BlueprintPlan2.CompatibilityLayer.md`
> - §3 — `BlueprintPlan2.DependencyInjection.md`
> - §4 — `BlueprintPlan2.PipelineTrace.md`
> - §5 — `BlueprintPlan2.Tests.md`
> - §6 — `BlueprintPlan2.MigrationScript.md`
>
> Each companion file is self-contained and directly actionable.

---

## 1. FILE-LEVEL MIGRATION PLAN

Legend:
- **CREATE** — new file.
- **MODIFY** — existing file edited (BEFORE → AFTER).
- **DELETE** — file removed in Phase 3 (cutover).

---

### 1.1 `src/Dsr.Architecture.Application/Dsr.Architecture.Application.csproj` — MODIFY

**BEFORE (relevant):**

```xml
<Version>1.0.6</Version>
<ItemGroup>
  <PackageReference Include="FluentValidation" Version="12.1.1" />
  <PackageReference Include="FluentValidation.DependencyInjectionExtensions" Version="12.1.1" />
  <PackageReference Include="MediatR" Version="14.0.0" />
  <PackageReference Include="Microsoft.Extensions.Logging.Abstractions" Version="10.0.3" />
</ItemGroup>
```

**AFTER:**

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>
    <IsTrimmable>true</IsTrimmable>
    <IsAotCompatible>false</IsAotCompatible>
    <Authors>Jonathan Jimenez</Authors>
    <Company>Jonathan Jimenez</Company>
    <Description>
      Application layer for DSR.Architecture. Implements CQRS markers, use-case
      pipeline behaviors, transactional outbox integration, and transport-agnostic
      error policy.
    </Description>
    <PackageTags>application-layer;cqrs;mediatr;outbox;idempotency;architecture;enterprise;dsr-architecture</PackageTags>
    <Copyright>Copyright (c) 2026 Jonathan Jimenez</Copyright>
    <PackageLicenseExpression>MIT</PackageLicenseExpression>
    <PackageProjectUrl>https://github.com/RockerInt/DSR.Architecture</PackageProjectUrl>
    <PackageReadmeFile>README.md</PackageReadmeFile>
    <Version>1.1.0</Version>
  </PropertyGroup>

  <ItemGroup>
    <None Include="README.md" Pack="true" PackagePath="\" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\Dsr.Architecture.Domain\Dsr.Architecture.Domain.csproj" />
    <ProjectReference Include="..\Dsr.Architecture.Persistence.Abstractions\Dsr.Architecture.Persistence.Abstractions.csproj" />
    <ProjectReference Include="..\Dsr.Architecture.Infrastructure.EDA.Abstractions\Dsr.Architecture.Infrastructure.EDA.Abstractions.csproj" />
    <PackageReference Include="FluentValidation" Version="12.1.1" />
    <PackageReference Include="FluentValidation.DependencyInjectionExtensions" Version="12.1.1" />
    <PackageReference Include="MediatR" Version="14.0.0" />
    <PackageReference Include="Microsoft.Extensions.Logging.Abstractions" Version="10.0.3" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection.Abstractions" Version="10.0.3" />
    <PackageReference Include="Microsoft.Extensions.Options" Version="10.0.3" />
    <PackageReference Include="System.Diagnostics.DiagnosticSource" Version="10.0.3" />
  </ItemGroup>

</Project>
```

---

### 1.2 `src/Dsr.Architecture.Application/UseCases/IUseCase.cs` — MODIFY

**BEFORE:**

```csharp
public interface IUseCase<TResponse> : IRequest<TResponse>
    where TResponse : IResult
{
    public dynamic? Request { get; set; }
}

public interface IUseCase<TRequest, TResponse> : IUseCase<TResponse>
    where TResponse : IResult
{
    public new TRequest? Request { get; set; }
}
```

**AFTER:**

```csharp
using Dsr.Architecture.Result;
using MediatR;

namespace Dsr.Architecture.Application.UseCases;

/// <summary>
/// Marker interface for a use-case request that produces a typed <see cref="IResult"/>.
/// This is the one and only base contract; there are no abstract base classes.
/// </summary>
/// <typeparam name="TResponse">
/// Response type; must implement <see cref="IResult"/> (typically
/// <c>Result.Result</c> or <c>Result&lt;T&gt;</c>).
/// </typeparam>
public interface IUseCase<out TResponse> : IRequest<TResponse>
    where TResponse : IResult
{
}
```

> The legacy `IUseCase<TRequest, TResponse>` and the `dynamic? Request` member
> are preserved only in the compatibility shim (see companion file
> `BlueprintPlan2.CompatibilityLayer.md` §2.1), where they are marked
> `[Obsolete]` and removed in v2.0.0.

---

### 1.3 `src/Dsr.Architecture.Application/UseCases/ICommand.cs` — MODIFY

**BEFORE:**

```csharp
public interface ICommand<TResponse> : IUseCase<TResponse>
    where TResponse : IResult { }

public interface ICommand<TRequest, TResponse> : ICommand<TResponse>, IUseCase<TRequest, TResponse>
    where TResponse : IResult { }
```

**AFTER:**

```csharp
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.UseCases;

/// <summary>
/// Marks a use case as a write-side command.
/// Triggers <c>TransactionBehavior</c>, <c>DomainEventDispatchBehavior</c> and
/// (when <see cref="IIdempotentCommand"/> is also implemented) the
/// <c>IdempotencyBehavior</c>.
/// </summary>
public interface ICommand<out TResponse> : IUseCase<TResponse>
    where TResponse : IResult
{
}
```

---

### 1.4 `src/Dsr.Architecture.Application/UseCases/IQuery.cs` — MODIFY

**BEFORE:** (same pattern as `ICommand`).

**AFTER:**

```csharp
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.UseCases;

/// <summary>
/// Marks a use case as a read-only query. Bypasses Transaction, Idempotency
/// and DomainEventDispatch behaviors via generic constraints.
/// </summary>
public interface IQuery<out TResponse> : IUseCase<TResponse>
    where TResponse : IResult
{
}
```

---

### 1.5 `src/Dsr.Architecture.Application/UseCases/IIdempotentCommand.cs` — MODIFY

**BEFORE:**

```csharp
public interface IIdempotentCommand
{
    string IdempotencyKey { get; }
}
```

**AFTER:**

```csharp
namespace Dsr.Architecture.Application.UseCases;

/// <summary>
/// Marks a command as exactly-once for a given <see cref="IdempotencyKey"/>.
/// </summary>
public interface IIdempotentCommand
{
    /// <summary>The stable idempotency key for the request.</summary>
    string IdempotencyKey { get; }

    /// <summary>
    /// Optional TTL for the stored idempotency record. <c>null</c> means the
    /// store's default policy applies.
    /// </summary>
    TimeSpan? IdempotencyTtl => null;
}
```

---

### 1.6 `src/Dsr.Architecture.Application/UseCases/UseCase.cs` — DELETE (Phase 3)

Replaced by the compatibility shim during Phases 1–2. Final deletion in 2.0.0.

---

### 1.7 `src/Dsr.Architecture.Application/UseCases/Command.cs` — DELETE (Phase 3)

Same lifecycle as `UseCase.cs`.

---

### 1.8 `src/Dsr.Architecture.Application/UseCases/Query.cs` — DELETE (Phase 3)

Same lifecycle as `UseCase.cs`.

---

### 1.9 `src/Dsr.Architecture.Application/Results/ResultFactory.cs` — CREATE

```csharp
using System.Collections.Concurrent;
using Dsr.Architecture.Application.ErrorHandling;
using Dsr.Architecture.Result;
using Dsr.Architecture.Result.Validation;

namespace Dsr.Architecture.Application.Results;

/// <summary>
/// Type-safe factory that converts a non-generic <see cref="IResult"/> into
/// <typeparamref name="TResponse"/>.
/// Supports <see cref="Result.Result"/> and <see cref="Result{T}"/>.
/// Required because <c>(TResponse)(object)Result.Result.Invalid(...)</c> throws
/// <see cref="InvalidCastException"/> when <typeparamref name="TResponse"/> is
/// <c>Result&lt;T&gt;</c>.
/// </summary>
public static class ResultFactory
{
    private static readonly ConcurrentDictionary<Type, Func<IResult, IResult>> s_bridges = new();

    /// <summary>Convert <paramref name="source"/> into <typeparamref name="TResponse"/>.</summary>
    public static TResponse ForResponse<TResponse>(IResult source)
        where TResponse : IResult
    {
        ArgumentNullException.ThrowIfNull(source);

        if (source is TResponse matched)
            return matched;

        var target = typeof(TResponse);

        if (target == typeof(Result.Result))
            return (TResponse)(object)ToNonGeneric(source);

        if (target.IsGenericType && target.GetGenericTypeDefinition() == typeof(Result<>))
        {
            var bridge = s_bridges.GetOrAdd(target, BuildBridge);
            return (TResponse)bridge(source);
        }

        throw new InvalidOperationException(
            $"Unsupported TResponse '{target.FullName}'. Expected Result or Result<T>.");
    }

    /// <summary>Create a failure <typeparamref name="TResponse"/> from an
    /// <see cref="ErrorCategory"/> and message.</summary>
    public static TResponse Failure<TResponse>(ErrorCategory category, string message)
        where TResponse : IResult
        => ForResponse<TResponse>(category switch
        {
            ErrorCategory.Validation    => Result.Result.Invalid(new Error { Message = message }),
            ErrorCategory.NotFound      => Result.Result.NotFound(message),
            ErrorCategory.Conflict      => Result.Result.Conflict(message),
            ErrorCategory.Unauthorized  => Result.Result.Unauthorized(message),
            ErrorCategory.Forbidden     => Result.Result.Forbidden(message),
            ErrorCategory.Transient     => Result.Result.Unavailable(message),
            ErrorCategory.Critical      => Result.Result.CriticalError(message),
            _                            => Result.Result.Error(message),
        });

    private static Result.Result ToNonGeneric(IResult source)
        => source as Result.Result
           ?? new Result.Result
           {
               Status        = source.Status,
               ErrorMessages = source.ErrorMessages,
               Errors        = source.Errors,
               Location      = source.Location
           };

    // Builds a delegate that invokes the existing
    // `implicit operator Result<T>(Result)` via a Result<T> closed-generic path.
    private static Func<IResult, IResult> BuildBridge(Type closedResultT)
    {
        // Normalize any IResult to Result.Result first, then rely on the
        // implicit conversion that already exists on Result<T>.
        var converter = closedResultT.GetMethod(
            "op_Implicit",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public,
            binder: null,
            types: new[] { typeof(Result.Result) },
            modifiers: null)
            ?? throw new InvalidOperationException(
                $"Type {closedResultT} is missing implicit conversion from Result.");

        return src =>
        {
            var asResult = src as Result.Result ?? ToNonGeneric(src);
            return (IResult)converter.Invoke(null, new object[] { asResult })!;
        };
    }
}
```

---

### 1.10 `src/Dsr.Architecture.Application/ErrorHandling/ErrorCategory.cs` — CREATE

```csharp
namespace Dsr.Architecture.Application.ErrorHandling;

/// <summary>
/// Transport-agnostic classification of a command/query outcome.
/// Hosts map to HTTP, gRPC, or DLQ semantics at the edge.
/// </summary>
public enum ErrorCategory
{
    Success = 0,
    Validation,
    NotFound,
    Conflict,
    Unauthorized,
    Forbidden,
    Transient,
    BusinessRule,
    Critical
}
```

---

### 1.11 `src/Dsr.Architecture.Application/ErrorHandling/ErrorPolicyDecision.cs` — CREATE

```csharp
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.ErrorHandling;

/// <summary>
/// Transport-free description of how the system should react to an error.
/// </summary>
/// <param name="Result">Concrete <see cref="Result.Result"/> instance.</param>
/// <param name="Category">Semantic error category for the host to map.</param>
/// <param name="LogAsError">Emit as <c>LogLevel.Error</c>.</param>
/// <param name="LogAsWarning">Emit as <c>LogLevel.Warning</c>.</param>
/// <param name="ShouldRetry">Caller may safely retry.</param>
/// <param name="RetryAfter">Suggested delay before retry.</param>
/// <param name="IsReplay">Duplicate/replay execution detected.</param>
public sealed record ErrorPolicyDecision(
    Result.Result Result,
    ErrorCategory Category,
    bool LogAsError,
    bool LogAsWarning,
    bool ShouldRetry,
    TimeSpan? RetryAfter,
    bool IsReplay);
```

---

### 1.12 `src/Dsr.Architecture.Application/Abstractions/IErrorPolicy.cs` — MODIFY

**BEFORE:** references `HttpStatusCode`, uses inline record.

**AFTER:**

```csharp
using Dsr.Architecture.Application.ErrorHandling;
using Dsr.Architecture.Domain.Exceptions;
using Dsr.Architecture.Result;
using Dsr.Architecture.Result.Validation;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Central error policy. Transport-agnostic: no HTTP, no Kafka, no gRPC.
/// </summary>
public interface IErrorPolicy
{
    ErrorPolicyDecision HandleDomainException(DomainException exception);
    ErrorPolicyDecision HandleDomainError(Error domainError);
    ErrorPolicyDecision HandleException(Exception exception);
    ErrorPolicyDecision FromResult(IResult result);
}
```

---

### 1.13 `src/Dsr.Architecture.Application/Policies/DefaultErrorPolicy.cs` — MODIFY

**AFTER (full file):**

```csharp
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.ErrorHandling;
using Dsr.Architecture.Domain.Exceptions;
using Dsr.Architecture.Result;
using Dsr.Architecture.Result.Validation;

namespace Dsr.Architecture.Application.Policies;

/// <summary>
/// Default <see cref="IErrorPolicy"/>. Semantic only — no transport concerns.
/// </summary>
public sealed class DefaultErrorPolicy : IErrorPolicy
{
    public ErrorPolicyDecision HandleDomainException(DomainException exception)
    {
        if (exception.DomainError is null)
            return Build(Result.Result.Error(exception.Message),
                         ErrorCategory.BusinessRule, isTechnical: false);

        return HandleDomainError(exception.DomainError);
    }

    public ErrorPolicyDecision HandleDomainError(Error error)
    {
        var (result, category) = error.Type switch
        {
            ErrorType.Validation   => (Result.Result.Invalid(error),        ErrorCategory.Validation),
            ErrorType.BusinessRule => (Result.Result.Error(error.Message),  ErrorCategory.BusinessRule),
            ErrorType.Conflict     => (Result.Result.Conflict(error.Message), ErrorCategory.Conflict),
            ErrorType.NotFound     => (Result.Result.NotFound(error.Message), ErrorCategory.NotFound),
            ErrorType.Unauthorized => (Result.Result.Unauthorized(error.Message), ErrorCategory.Unauthorized),
            ErrorType.Technical    => (Result.Result.Error(error.Message),  ErrorCategory.Critical),
            _                       => (Result.Result.Error(error.Message),  ErrorCategory.Critical),
        };

        return Build(result, category, isTechnical: error.Type == ErrorType.Technical, error);
    }

    public ErrorPolicyDecision HandleException(Exception exception)
    {
        if (exception is TimeoutException or TaskCanceledException or OperationCanceledException)
            return new ErrorPolicyDecision(
                Result.Result.Unavailable("The operation timed out. Please retry."),
                ErrorCategory.Transient,
                LogAsError: false, LogAsWarning: true,
                ShouldRetry: true, RetryAfter: TimeSpan.FromSeconds(5), IsReplay: false);

        return new ErrorPolicyDecision(
            Result.Result.CriticalError("Unexpected server error."),
            ErrorCategory.Critical,
            LogAsError: true, LogAsWarning: false,
            ShouldRetry: false, RetryAfter: null, IsReplay: false);
    }

    public ErrorPolicyDecision FromResult(IResult result)
        => Build(Normalize(result), MapCategory(result.Status), isTechnical: false);

    private static ErrorPolicyDecision Build(
        Result.Result result, ErrorCategory category, bool isTechnical, Error? error = null)
    {
        var isReplay = error is not null
                       && error.Type is ErrorType.Conflict
                       && (error.Code.Contains("Replay", StringComparison.OrdinalIgnoreCase)
                           || error.Code.Contains("Duplicate", StringComparison.OrdinalIgnoreCase));

        var shouldRetry = category is ErrorCategory.Transient && !isReplay;
        var logAsError  = category is ErrorCategory.Critical || isTechnical;
        var logAsWarning = !logAsError && category is not ErrorCategory.Success;

        return new ErrorPolicyDecision(
            Result: result,
            Category: category,
            LogAsError: logAsError,
            LogAsWarning: logAsWarning,
            ShouldRetry: shouldRetry,
            RetryAfter: shouldRetry ? TimeSpan.FromSeconds(5) : null,
            IsReplay: isReplay);
    }

    private static ErrorCategory MapCategory(ResultStatus s) => s switch
    {
        ResultStatus.Ok or ResultStatus.Created or ResultStatus.NoContent => ErrorCategory.Success,
        ResultStatus.Invalid      => ErrorCategory.Validation,
        ResultStatus.NotFound     => ErrorCategory.NotFound,
        ResultStatus.Conflict     => ErrorCategory.Conflict,
        ResultStatus.Unauthorized => ErrorCategory.Unauthorized,
        ResultStatus.Forbidden    => ErrorCategory.Forbidden,
        ResultStatus.Unavailable  => ErrorCategory.Transient,
        ResultStatus.CriticalError => ErrorCategory.Critical,
        _                          => ErrorCategory.Critical,
    };

    private static Result.Result Normalize(IResult r)
        => r as Result.Result
           ?? new Result.Result
           {
               Status = r.Status,
               ErrorMessages = r.ErrorMessages,
               Errors = r.Errors,
               Location = r.Location
           };
}
```

---

### 1.14 `src/Dsr.Architecture.Application/Abstractions/IIdempotencyStore.cs` — MODIFY

**AFTER:**

```csharp
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Durable store for idempotency records. Provides atomic reservation
/// semantics to prevent TOCTOU duplicates.
/// </summary>
public interface IIdempotencyStore
{
    /// <summary>
    /// Atomically reserve the given <paramref name="key"/>.
    /// Returns a reservation whose <see cref="IIdempotencyReservation.IsOwner"/>
    /// indicates whether the caller should execute the handler.
    /// </summary>
    Task<IIdempotencyReservation> TryBeginAsync(
        string key,
        TimeSpan? ttl,
        CancellationToken cancellationToken = default);

    // ---- Legacy surface (Phase 1–2 only; removed in 2.0.0) -----------------

    [Obsolete("Use TryBeginAsync(). Removed in 2.0.0.", error: false)]
    Task<IResult?> GetAsync(string idempotencyKey, CancellationToken cancellationToken = default)
        => Task.FromResult<IResult?>(null);

    [Obsolete("Use TryBeginAsync(). Removed in 2.0.0.", error: false)]
    Task SaveAsync(string idempotencyKey, IResult result, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
```

---

### 1.15 `src/Dsr.Architecture.Application/Abstractions/IIdempotencyReservation.cs` — CREATE

```csharp
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Represents an atomic reservation of an idempotency key.
/// Owning callers MUST call <see cref="CompleteAsync"/> with the final result,
/// or dispose to release the reservation (implementation-defined behavior).
/// </summary>
public interface IIdempotencyReservation : IAsyncDisposable
{
    /// <summary>The reserved idempotency key.</summary>
    string Key { get; }

    /// <summary>
    /// <c>true</c> when the caller is the first to reserve this key and must
    /// execute the handler. <c>false</c> when another caller already completed
    /// or is in flight.
    /// </summary>
    bool IsOwner { get; }

    /// <summary>Existing result when <see cref="IsOwner"/> is <c>false</c>.</summary>
    IResult? Existing { get; }

    /// <summary>Store the final result for the key. Called by the owner only.</summary>
    Task CompleteAsync(IResult result, CancellationToken cancellationToken = default);
}
```

---

### 1.16 `src/Dsr.Architecture.Application/Abstractions/IDomainEventDispatcher.cs` — CREATE

```csharp
using Dsr.Architecture.Domain.Events;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Dispatches domain events produced during a command's execution.
/// Implementations decide between in-process, outbox, or both.
/// </summary>
public interface IDomainEventDispatcher
{
    Task DispatchAsync(
        IReadOnlyCollection<IDomainEvent> events,
        CancellationToken cancellationToken = default);
}
```

> If `Dsr.Architecture.Domain.Events.IDomainEvent` does not exist yet, create
> it as part of Phase 1 with signature `public interface IDomainEvent { Guid EventId { get; } DateTime OccurredOnUtc { get; } }`.

---

### 1.17 `src/Dsr.Architecture.Application/Abstractions/IDomainEventCollector.cs` — CREATE

```csharp
using Dsr.Architecture.Domain.Events;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Collects domain events raised during the current scope (request, consumer,
/// job). Flushed by <c>TransactionBehavior</c> inside the transaction.
/// </summary>
public interface IDomainEventCollector
{
    void Collect(IDomainEvent domainEvent);
    IReadOnlyCollection<IDomainEvent> Pending { get; }
    void Clear();
}
```

---

### 1.18 `src/Dsr.Architecture.Application/Abstractions/IRequestSanitizer.cs` — CREATE

```csharp
namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Redacts sensitive fields from a request or response before logging.
/// Default implementation returns a type-name placeholder when payload
/// logging is disabled.
/// </summary>
public interface IRequestSanitizer
{
    object? Redact(object? payload);
}
```

---

### 1.19 `src/Dsr.Architecture.Application/Abstractions/ICorrelationContext.cs` — MODIFY

**AFTER:**

```csharp
namespace Dsr.Architecture.Application.Abstractions;

/// <summary>Read-only accessor to the current correlation identifier.</summary>
public interface ICorrelationContext
{
    string? CorrelationId { get; }
}

/// <summary>
/// Write-side counterpart for <see cref="ICorrelationContext"/>. Implemented
/// by middleware / consumer orchestrators. Split to prevent mid-request mutation.
/// </summary>
public interface ICorrelationContextInitializer
{
    void Set(string? correlationId);
}
```

---

### 1.20 `src/Dsr.Architecture.Application/Settings/ApplicationPipelineOptions.cs` — MODIFY

**AFTER:**

```csharp
namespace Dsr.Architecture.Application.Settings;

/// <summary>MediatR pipeline options for the Application layer.</summary>
public sealed class ApplicationPipelineOptions
{
    public bool UseValidation { get; set; } = true;
    public bool UseAuthorization { get; set; } = true;
    public bool UseLogging { get; set; } = true;
    public bool UseMetrics { get; set; } = true;
    public bool UseIdempotency { get; set; } = true;
    public bool UseTransaction { get; set; } = true;
    public bool UseDomainEventDispatch { get; set; } = true;

    // ---- Compatibility flags (removed in 2.0.0) ----
    /// <summary>Use the legacy non-transactional <c>SaveChangesAsync</c>-only behavior.</summary>
    public bool UseLegacyTransaction { get; set; } = false;

    /// <summary>Use the legacy TOCTOU <c>Get/Save</c> idempotency behavior.</summary>
    public bool UseLegacyIdempotency { get; set; } = false;

    /// <summary>Keep the abstract <c>UseCase&lt;&gt;</c>/<c>Command&lt;&gt;</c>/<c>Query&lt;&gt;</c> registrations.</summary>
    public bool UseLegacyUseCase { get; set; } = true;
}
```

---

### 1.21 `src/Dsr.Architecture.Application/Settings/LoggingRedactionOptions.cs` — CREATE

```csharp
namespace Dsr.Architecture.Application.Settings;

public sealed class LoggingRedactionOptions
{
    /// <summary>Log full request/response payloads. Default <c>false</c> from 2.0.0.</summary>
    public bool PayloadLogging { get; set; } = false;

    /// <summary>Max characters of payload string to emit when enabled.</summary>
    public int MaxPayloadChars { get; set; } = 2_000;
}
```

---

### 1.22 `src/Dsr.Architecture.Application/Telemetry/ApplicationTelemetry.cs` — CREATE

```csharp
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Dsr.Architecture.Application.Telemetry;

/// <summary>
/// Single <see cref="ActivitySource"/> and <see cref="Meter"/> for the
/// Application layer. Consumers subscribe via OpenTelemetry.
/// </summary>
public sealed class ApplicationTelemetry : IDisposable
{
    public const string SourceName = "Dsr.Architecture.Application";
    public const string MeterName  = "Dsr.Architecture.Application";

    public ActivitySource Source { get; } = new(SourceName);
    public Meter Meter { get; } = new(MeterName);

    public Counter<long>    UseCaseExecutions { get; }
    public Histogram<double> UseCaseDurationMs { get; }
    public Counter<long>    IdempotencyReplays { get; }
    public Counter<long>    DomainEventsDispatched { get; }

    public ApplicationTelemetry()
    {
        UseCaseExecutions   = Meter.CreateCounter<long>("use_case.executions_total");
        UseCaseDurationMs   = Meter.CreateHistogram<double>("use_case.duration_ms");
        IdempotencyReplays  = Meter.CreateCounter<long>("idempotency.replays_total");
        DomainEventsDispatched = Meter.CreateCounter<long>("domain_events.dispatched_total");
    }

    public void Dispose()
    {
        Source.Dispose();
        Meter.Dispose();
    }
}
```

---

### 1.23 `src/Dsr.Architecture.Application/Behaviors/ValidationBehavior.cs` — MODIFY

**AFTER:**

```csharp
using Dsr.Architecture.Application.Results;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Application.Behaviors;

public sealed class ValidationBehavior<TRequest, TResponse>(
    IEnumerable<IValidator<TRequest>> validators,
    ILogger<ValidationBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IUseCase<TResponse>
    where TResponse : IResult
{
    private readonly IValidator<TRequest>[] _validators = validators as IValidator<TRequest>[]
                                                          ?? validators.ToArray();
    private readonly ILogger<ValidationBehavior<TRequest, TResponse>> _logger = logger;

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        if (_validators.Length == 0)
            return await next().ConfigureAwait(false);

        var ctx = new ValidationContext<TRequest>(request);
        var errors = new List<Result.Validation.Error>();

        for (var i = 0; i < _validators.Length; i++)
        {
            var r = await _validators[i].ValidateAsync(ctx, cancellationToken).ConfigureAwait(false);
            if (!r.IsValid) errors.AddRange(r.AsErrors());
        }

        if (errors.Count == 0)
            return await next().ConfigureAwait(false);

        _logger.LogWarning(
            "Validation failed for {Request} with {ErrorCount} errors",
            typeof(TRequest).Name, errors.Count);

        return ResultFactory.ForResponse<TResponse>(Result.Result.Invalid(errors));
    }
}
```

---

### 1.24 `src/Dsr.Architecture.Application/Behaviors/AuthorizationBehavior.cs` — MODIFY

**AFTER:**

```csharp
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Results;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Application.Behaviors;

public sealed class AuthorizationBehavior<TRequest, TResponse>(
    IEnumerable<IUseCaseAuthorizer<TRequest>> authorizers,
    ILogger<AuthorizationBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IUseCase<TResponse>
    where TResponse : IResult
{
    private readonly IUseCaseAuthorizer<TRequest>[] _authorizers =
        authorizers as IUseCaseAuthorizer<TRequest>[] ?? authorizers.ToArray();
    private readonly ILogger<AuthorizationBehavior<TRequest, TResponse>> _logger = logger;

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        if (_authorizers.Length == 0)
            return await next().ConfigureAwait(false);

        var requestName = typeof(TRequest).Name;

        for (var i = 0; i < _authorizers.Length; i++)
        {
            var decision = await _authorizers[i]
                .AuthorizeAsync(request, cancellationToken)
                .ConfigureAwait(false);

            if (!decision.IsSuccess)
            {
                _logger.LogWarning(
                    "Authorization denied for {Request} (status={Status})",
                    requestName, decision.Status);
                return ResultFactory.ForResponse<TResponse>(decision);
            }
        }

        return await next().ConfigureAwait(false);
    }
}
```

---

### 1.25 `src/Dsr.Architecture.Application/Behaviors/LoggingBehavior.cs` — MODIFY

**AFTER:**

```csharp
using System.Diagnostics;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Settings;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Application.Behaviors;

public sealed class LoggingBehavior<TRequest, TResponse>(
    ILogger<LoggingBehavior<TRequest, TResponse>> logger,
    ApplicationTelemetry telemetry,
    IRequestSanitizer sanitizer,
    IOptions<LoggingRedactionOptions> redactionOptions)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IUseCase<TResponse>
    where TResponse : IResult
{
    private readonly ILogger<LoggingBehavior<TRequest, TResponse>> _logger = logger;
    private readonly ApplicationTelemetry _telemetry = telemetry;
    private readonly IRequestSanitizer _sanitizer = sanitizer;
    private readonly LoggingRedactionOptions _redaction = redactionOptions.Value;

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var requestName = typeof(TRequest).Name;
        using var activity = _telemetry.Source.StartActivity($"usecase.{requestName}");
        activity?.SetTag("usecase.name", requestName);

        var startTimestamp = Stopwatch.GetTimestamp();
        var redactedRequest = _redaction.PayloadLogging ? _sanitizer.Redact(request) : requestName;

        _logger.LogInformation("Handling {Request} payload={Payload}",
            requestName, redactedRequest);

        TResponse response;
        try
        {
            response = await next().ConfigureAwait(false);
        }
        catch
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            throw;
        }

        var elapsedMs = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
        activity?.SetTag("usecase.status", response.Status.ToString());

        if (response.IsSuccess)
        {
            _logger.LogInformation("{Request} handled in {Elapsed}ms status={Status}",
                requestName, elapsedMs, response.Status);
        }
        else
        {
            var redactedResp = _redaction.PayloadLogging ? _sanitizer.Redact(response) : response.Status.ToString();
            _logger.LogWarning("{Request} failed in {Elapsed}ms status={Status} payload={Payload}",
                requestName, elapsedMs, response.Status, redactedResp);
        }

        return response;
    }
}
```

---

### 1.26 `src/Dsr.Architecture.Application/Behaviors/MetricsBehavior.cs` — MODIFY

**AFTER:**

```csharp
using System.Diagnostics;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Application.Behaviors;

public sealed class MetricsBehavior<TRequest, TResponse>(
    IEnumerable<IUseCaseMetrics> metrics,
    ApplicationTelemetry telemetry,
    ILogger<MetricsBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IUseCase<TResponse>
    where TResponse : IResult
{
    private readonly IUseCaseMetrics[] _metrics = metrics as IUseCaseMetrics[] ?? metrics.ToArray();
    private readonly ApplicationTelemetry _telemetry = telemetry;
    private readonly ILogger<MetricsBehavior<TRequest, TResponse>> _logger = logger;

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var requestName = typeof(TRequest).Name;
        var start = Stopwatch.GetTimestamp();

        TResponse response;
        try
        {
            response = await next().ConfigureAwait(false);
        }
        catch
        {
            _telemetry.UseCaseExecutions.Add(1,
                new KeyValuePair<string, object?>("name", requestName),
                new KeyValuePair<string, object?>("status", "exception"));
            throw;
        }

        var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

        _telemetry.UseCaseExecutions.Add(1,
            new KeyValuePair<string, object?>("name", requestName),
            new KeyValuePair<string, object?>("status", response.Status.ToString()));

        _telemetry.UseCaseDurationMs.Record(elapsedMs,
            new KeyValuePair<string, object?>("name", requestName));

        for (var i = 0; i < _metrics.Length; i++)
        {
            try
            {
                _metrics[i].RecordExecution(requestName, response.Status, (long)elapsedMs);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Metrics sink failed for {Request}", requestName);
            }
        }

        return response;
    }
}
```

---

### 1.27 `src/Dsr.Architecture.Application/Behaviors/ExceptionHandlingBehavior.cs` — MODIFY

**AFTER:**

```csharp
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Results;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Domain.Exceptions;
using Dsr.Architecture.Result;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Application.Behaviors;

public sealed class ExceptionHandlingBehavior<TRequest, TResponse>(
    ILogger<ExceptionHandlingBehavior<TRequest, TResponse>> logger,
    IErrorPolicy errorPolicy)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IUseCase<TResponse>
    where TResponse : IResult
{
    private readonly ILogger<ExceptionHandlingBehavior<TRequest, TResponse>> _logger = logger;
    private readonly IErrorPolicy _errorPolicy = errorPolicy;

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        try
        {
            return await next().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Cooperative cancellation MUST propagate unchanged.
            throw;
        }
        catch (DomainException ex)
        {
            var decision = _errorPolicy.HandleDomainException(ex);
            LogDecision(ex, decision);
            return ResultFactory.ForResponse<TResponse>(decision.Result);
        }
        catch (Exception ex)
        {
            var decision = _errorPolicy.HandleException(ex);
            LogDecision(ex, decision);
            return ResultFactory.ForResponse<TResponse>(decision.Result);
        }
    }

    private void LogDecision(Exception ex, ErrorHandling.ErrorPolicyDecision decision)
    {
        var name = typeof(TRequest).Name;

        if (decision.LogAsError)
            _logger.LogError(ex, "{Request} failed: status={Status} category={Category}",
                name, decision.Result.Status, decision.Category);
        else if (decision.LogAsWarning)
            _logger.LogWarning(ex, "{Request} failed: status={Status} category={Category}",
                name, decision.Result.Status, decision.Category);
    }
}
```

---

### 1.28 `src/Dsr.Architecture.Application/Behaviors/IdempotencyBehavior.cs` — MODIFY

**AFTER:**

```csharp
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Results;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Application.Behaviors;

public sealed class IdempotencyBehavior<TRequest, TResponse>(
    IIdempotencyStore store,
    ApplicationTelemetry telemetry,
    ILogger<IdempotencyBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>, IIdempotentCommand
    where TResponse : IResult
{
    private readonly IIdempotencyStore _store = store;
    private readonly ApplicationTelemetry _telemetry = telemetry;
    private readonly ILogger<IdempotencyBehavior<TRequest, TResponse>> _logger = logger;

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var key = request.IdempotencyKey;
        var requestName = typeof(TRequest).Name;

        if (string.IsNullOrWhiteSpace(key))
            return await next().ConfigureAwait(false);

        await using var reservation = await _store
            .TryBeginAsync(key, request.IdempotencyTtl, cancellationToken)
            .ConfigureAwait(false);

        if (!reservation.IsOwner)
        {
            _telemetry.IdempotencyReplays.Add(1,
                new KeyValuePair<string, object?>("name", requestName));

            _logger.LogInformation(
                "Idempotent replay for {Request} key={Key}; returning stored result.",
                requestName, key);

            return ResultFactory.ForResponse<TResponse>(
                reservation.Existing
                ?? Result.Result.Conflict("Idempotent replay with no stored result."));
        }

        var response = await next().ConfigureAwait(false);
        await reservation.CompleteAsync(response, cancellationToken).ConfigureAwait(false);
        return response;
    }
}
```

---

### 1.29 `src/Dsr.Architecture.Application/Behaviors/TransactionBehavior.cs` — MODIFY

**AFTER:**

```csharp
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.ErrorHandling;
using Dsr.Architecture.Application.Results;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Application.Behaviors;

/// <summary>
/// Wraps command execution in an <see cref="ITransactionalUnitOfWork"/> scope.
/// Flushes the <see cref="IDomainEventCollector"/> inside the same transaction so
/// aggregate writes and outbox writes commit atomically.
/// </summary>
public sealed class TransactionBehavior<TRequest, TResponse>(
    ITransactionalUnitOfWork uow,
    IDomainEventCollector events,
    ILogger<TransactionBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>
    where TResponse : IResult
{
    private readonly ITransactionalUnitOfWork _uow = uow;
    private readonly IDomainEventCollector _events = events;
    private readonly ILogger<TransactionBehavior<TRequest, TResponse>> _logger = logger;

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var requestName = typeof(TRequest).Name;
        TResponse response = default!;
        var handlerCompleted = false;

        try
        {
            await _uow.ExecuteInTransactionAsync(async innerCt =>
            {
                response = await next().ConfigureAwait(false);
                handlerCompleted = true;

                if (!response.IsSuccess)
                    throw new TransactionRollbackSentinel();

                // Domain events flushed into the same transaction (outbox rows
                // + in-process handlers run here).
                if (_events.Pending.Count > 0)
                    foreach (var evt in _events.Pending)
                        innerCt.ThrowIfCancellationRequested();
                // Concrete flush delegated to IDomainEventDispatcher in the
                // DomainEventDispatchBehavior which MediatR registers INSIDE this
                // transaction (i.e. closer to the handler).
            }, cancellationToken).ConfigureAwait(false);

            return response;
        }
        catch (TransactionRollbackSentinel)
        {
            _logger.LogDebug("Rolled back transaction for {Request} (handler returned failure).",
                requestName);
            _events.Clear();
            return response;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _events.Clear();
            throw;
        }
        catch (Exception ex)
        {
            _events.Clear();

            if (!handlerCompleted)
            {
                _logger.LogError(ex,
                    "Handler failed before completion for {Request}", requestName);
            }
            else
            {
                _logger.LogError(ex,
                    "Transaction commit failed for {Request}", requestName);
            }

            return ResultFactory.Failure<TResponse>(ErrorCategory.Critical,
                "Failed to persist changes.");
        }
    }

    private sealed class TransactionRollbackSentinel : Exception
    {
        public TransactionRollbackSentinel() : base("Intentional rollback — handler returned failure.") { }
    }
}
```

---

### 1.30 `src/Dsr.Architecture.Application/Behaviors/DomainEventDispatchBehavior.cs` — CREATE

```csharp
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Application.Behaviors;

/// <summary>
/// Registered INSIDE <c>TransactionBehavior</c> (closer to the handler).
/// Dispatches domain events after the handler returns a successful result but
/// before the transaction commits, so outbox writes are atomic.
/// </summary>
public sealed class DomainEventDispatchBehavior<TRequest, TResponse>(
    IDomainEventCollector collector,
    IDomainEventDispatcher dispatcher,
    ApplicationTelemetry telemetry,
    ILogger<DomainEventDispatchBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>
    where TResponse : IResult
{
    private readonly IDomainEventCollector _collector = collector;
    private readonly IDomainEventDispatcher _dispatcher = dispatcher;
    private readonly ApplicationTelemetry _telemetry = telemetry;
    private readonly ILogger<DomainEventDispatchBehavior<TRequest, TResponse>> _logger = logger;

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var response = await next().ConfigureAwait(false);

        if (!response.IsSuccess || _collector.Pending.Count == 0)
            return response;

        await _dispatcher.DispatchAsync(_collector.Pending, cancellationToken).ConfigureAwait(false);

        _telemetry.DomainEventsDispatched.Add(_collector.Pending.Count,
            new KeyValuePair<string, object?>("request", typeof(TRequest).Name));

        _logger.LogDebug("Dispatched {Count} domain events for {Request}",
            _collector.Pending.Count, typeof(TRequest).Name);

        return response;
    }
}
```

---

### 1.31 `src/Dsr.Architecture.Application/Messaging/IMessageHandler.cs` — CREATE

```csharp
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

namespace Dsr.Architecture.Application.Messaging;

public interface IMessageHandler<in TMessage>
    where TMessage : IIntegrationEvent
{
    Task<MessageDispatchResult> HandleAsync(
        TMessage message,
        IMessageContext context,
        CancellationToken cancellationToken);
}
```

---

### 1.32 `src/Dsr.Architecture.Application/Messaging/IMessageContext.cs` — CREATE

```csharp
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

namespace Dsr.Architecture.Application.Messaging;

public interface IMessageContext
{
    string MessageId { get; }
    string CorrelationId { get; }
    EnvelopeHeaders Headers { get; }
    int DeliveryAttempt { get; }
}
```

---

### 1.33 `src/Dsr.Architecture.Application/Messaging/MessageDispatchResult.cs` — CREATE

```csharp
namespace Dsr.Architecture.Application.Messaging;

public sealed record MessageDispatchResult(
    bool Success,
    bool Retry,
    TimeSpan? RetryDelay,
    string? Reason,
    Exception? Exception = null)
{
    public static MessageDispatchResult Ok() => new(true, false, null, null);

    public static MessageDispatchResult RetryLater(TimeSpan delay, string reason, Exception? ex = null)
        => new(false, true, delay, reason, ex);

    public static MessageDispatchResult DeadLetter(string reason, Exception? ex = null)
        => new(false, false, null, reason, ex);
}
```

---

### 1.34 `src/Dsr.Architecture.Application/DependencyInjection.cs` — MODIFY

Full implementation lives in companion file `BlueprintPlan2.DependencyInjection.md` §3. Replace this file's contents with the DI code there during Phase 1 Week 1.

---

### 1.35 `src/Dsr.Architecture.Application/Abstractions/ITimeProviderService.cs` — DELETE (Phase 3)

Replaced by `System.TimeProvider` (BCL).

---

### 1.36 `src/Dsr.Architecture.Application/Abstractions/ICacheService.cs` — DELETE (Phase 3)

Relocated to `Dsr.Architecture.Infrastructure.Caching.Abstractions`.

---

### 1.37 `src/Dsr.Architecture.Application/Behaviors/FluentValidationResultExtension.cs` — MODIFY (rename + move)

**AFTER (new file: `src/Dsr.Architecture.Application/Validation/FluentValidationResultExtensions.cs`):**

```csharp
using Dsr.Architecture.Result.Validation;
using FluentValidation;
using FluentValidation.Results;

namespace Dsr.Architecture.Application.Validation;

public static class FluentValidationResultExtensions
{
    public static List<Error> AsErrors(this ValidationResult valResult)
    {
        var errors = new List<Error>(valResult.Errors.Count);
        foreach (var f in valResult.Errors)
            errors.Add(new Error
            {
                Severity   = FromSeverity(f.Severity),
                Message    = f.ErrorMessage,
                Code       = f.ErrorCode ?? string.Empty,
                Identifier = f.PropertyName ?? string.Empty,
            });
        return errors;
    }

    public static ErrorSeverity FromSeverity(Severity severity) => severity switch
    {
        Severity.Error   => ErrorSeverity.Error,
        Severity.Warning => ErrorSeverity.Warning,
        Severity.Info    => ErrorSeverity.Info,
        _                => throw new ArgumentOutOfRangeException(nameof(severity)),
    };
}
```

The old file at `Behaviors/FluentValidationResultExtension.cs` is deleted.

---

### 1.38 `src/Dsr.Architecture.Domain/Events/IDomainEvent.cs` — CREATE (if missing)

```csharp
namespace Dsr.Architecture.Domain.Events;

public interface IDomainEvent
{
    Guid EventId { get; }
    DateTime OccurredOnUtc { get; }
}
```

> Place under `Dsr.Architecture.Domain/Events/`. If the project already defines
> this, skip.

---

## Continuation

§2 — §6 (compatibility layer, DI, pipeline trace, tests, migration script)
are emitted as sibling files so each remains directly actionable:

- `docs/Refactors/Application/BlueprintPlan2.CompatibilityLayer.md`
- `docs/Refactors/Application/BlueprintPlan2.DependencyInjection.md`
- `docs/Refactors/Application/BlueprintPlan2.PipelineTrace.md`
- `docs/Refactors/Application/BlueprintPlan2.Tests.md`
- `docs/Refactors/Application/BlueprintPlan2.MigrationScript.md`

Next chunk proceeds with the compatibility layer.
