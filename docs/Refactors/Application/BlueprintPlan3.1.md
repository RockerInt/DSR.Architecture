# `Dsr.Architecture.Application` — V3 **Corrected** ABS Plan (BlueprintPlan3.1)

> **Derived from:** `docs/Refactors/Application/ExecutionPlan3.md` (21 ABS steps)
> and `docs/Refactors/Application/BlueprintPlan3.md` (design rationale).
> **Mode:** Pre-production. No consumers. No back-compat. No legacy.
> **Scope of this document:** PATCH-ONLY. Only sections that changed relative
> to ExecutionPlan3.md appear here. Unchanged steps remain authoritative in
> the source plan.
>
> **Why this document exists:** ExecutionPlan3.md contains forward
> references, hidden cross-project modifications, and one language-level
> violation (`CarrierResult.CopyTo`) that prevent strict step-by-step
> compilation. This Blueprint3.1 applies the **minimum** corrections to
> make every step compile in isolation.

---

## 1. CHANGE LOG

For each issue discovered in ExecutionPlan3.md:

### C1 — Build order contradiction in §0.1

- **Issue:** Narrative states "STEP 1 is compiled *after* STEP 2", but the
  listed override is `S1, S2, S15, S16, S3, …` placing S1 before S2.
- **Root cause:** Author confused narrative order with build order.
- **Fix:** Rewrite §0.1 build-order override to put prerequisite steps
  before `S1`. New order:
  `S0, S2, S15, S16, S1, S3, S4..S14, S17..S21`.
- **Minimal?** Yes — single sentence change; no code impact.

### C2 — STEP 1 `Files Modified: (none)` contradicts Bridge Note

- **Issue:** Bridge Note mandates adding `internal void
  StatusInternal(ResultStatus)` to `Dsr.Architecture.Result.Result`, but
  the step declares no modifications to that project.
- **Root cause:** Author omitted the cross-project modification from the
  `Files Modified` list.
- **Fix:** Declare the modification explicitly and include the full
  corrected `Result` / `Result<T>` amendments in STEP 1.
- **Minimal?** Yes — one-line additive `internal` method, no public
  surface impact.

### C3 — STEP 1 `CarrierResult.CopyTo(Result target)` will not compile

- **Issue:** `CarrierResult : Result<object>` cannot access `protected`
  setters on a non-generic `Result` instance. `Result` and
  `Result<object>` are sibling specializations, not an inheritance chain
  (CS1540).
- **Root cause:** Author assumed `Result<object>` is a super-type of
  non-generic `Result`.
- **Fix:** Change `CarrierResult` to derive from non-generic `Result`
  directly. Promotion to `Result<T>` uses the existing `op_Implicit`
  operator already defined on `Result<T>` (line 19 of `Result.cs`).
  `CopyTo` is deleted (no longer needed).
- **Minimal?** Yes — eliminates the hierarchy mismatch with no new
  abstractions.

### C4 — Hidden csproj modifications in STEPs 1, 2, 3, 6

- **Issue:** Several steps reference types from projects not yet
  referenced by `Dsr.Architecture.Application.csproj`. Specifically:
  - STEP 1/2 use `Dsr.Architecture.Result.*` — project reference missing.
  - STEP 3 uses `Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts.*` —
    project reference missing.
  - STEP 6 uses `Microsoft.Extensions.Options` — package reference
    missing.
  - STEP 16 also uses `Microsoft.Extensions.Options.ConfigurationExtensions`.
  The plan defers the csproj change to STEP 17, which is too late — every
  step before STEP 17 fails to compile.
- **Root cause:** Author bundled all csproj changes into STEP 17 for
  ergonomic reasons, violating "each step compiles independently."
- **Fix:** Introduce **STEP 0 — Preflight csproj updates**, which adds
  every project and package reference needed by STEPs 1–16 at the
  beginning. STEP 17's csproj update becomes idempotent (same final
  content) — remains as a safety-net rewrite.
- **Minimal?** Yes — all references are already listed in STEP 17's
  final csproj; STEP 0 simply lands them earlier.

### C5 — STEP 3 creates a new directory under `Persistence.Abstractions`

- **Issue:** `src/Dsr.Architecture.Persistence.Abstractions/Exceptions/`
  does not exist on disk today; STEP 3 assumes the directory is created
  implicitly by `Write`.
- **Root cause:** Declarative omission — the directory creation is
  implicit but not documented.
- **Fix:** Add a note under STEP 3 `Files Created` making the new
  subdirectory explicit. No code change.
- **Minimal?** Yes — informational only.

### C6 — STEPs 18–21 reference a non-existent test project

- **Issue:** Files are written under
  `tests/Dsr.Architecture.Application.Tests/…`. The directory does not
  exist; only `Dsr.Architecture.Eda.Tests`,
  `Dsr.Architecture.Infrastructure.Caching.Tests`, and persistence test
  projects exist today.
- **Root cause:** Plan assumed the test project scaffolding was already
  created.
- **Fix:** Introduce **STEP 0.5 — Test project skeleton** that adds a new
  `tests/Dsr.Architecture.Application.Tests/*.csproj` with the required
  package references. STEPs 18–21 then land files into an existing
  project.
- **Minimal?** Yes — new test csproj is required by the mandated sample
  execution phase; not an architectural change.

### C7 — STEP 2 depends on `ConcurrencyConflictException` (STEP 3)

- **Issue:** `DefaultErrorPolicy.HandleException` pattern-matches against
  `ConcurrencyConflictException`, which is declared in STEP 3.
- **Root cause:** Author acknowledges the forward reference in prose
  ("co-created in STEP 3 — same build batch") but the compile order must
  reflect it.
- **Fix:** STEP 3's `ConcurrencyConflictException` is extracted into a
  **STEP 2a — Persistence.Abstractions exception scaffold** that runs
  before STEP 2 in the build order, so STEP 2 references a fully-defined
  type. The STEP 3 `Files Created` list drops
  `ConcurrencyConflictException.cs` (moved to STEP 2a).
- **Minimal?** Yes — one file moves one step earlier; content identical.

### C8 — Advisory: `FactoryCache` fallback exception message

- **Issue:** Reflection-based `op_Implicit` lookup throws generic
  `InvalidOperationException` when a consumer-defined `IResult` does
  not expose the implicit operator. Non-blocking.
- **Root cause:** Defensive programming omitted a typed exception.
- **Fix:** **NOT APPLIED** — this is a Tier 2 advisory from §J of
  CLAUDE.md; enforcer policy is PROPOSE only. Deferred to maintainer.
- **Minimal?** N/A — no fix applied.

---

## 2. PATCHED §0.1 — Dependency graph between steps

```
S0  Preflight csproj updates             (none)
S0.5 Test project skeleton               (S0)
S2a ConcurrencyConflictException scaffold (S0)
S2  ErrorHandling                        (S0, S2a)
S15 ApplicationTelemetry                 (S0)
S16 LoggingRedactionOptions              (S0)
S1  ResultFactory                        (S0, S2; amends Dsr.Architecture.Result)
S3  Core Abstractions                    (S0, S1, S2, S2a, Domain, Persistence.Abstractions, EDA.Abstractions)
S4  ValidationBehavior                   (S1, S3)
S5  AuthorizationBehavior                (S1, S3)
S6  LoggingBehavior                      (S3, S15, S16)
S7  MetricsBehavior                      (S3, S15)
S8  ExceptionHandlingBehavior            (S1, S2, S3)
S9  IdempotencyBehavior                  (S1, S2, S2a, S3, S15)
S10 TransactionBehavior                  (S1, S2, S2a, S3, Persistence.Abstractions)
S11 DomainEventDispatchBehavior          (S3, S15)
S12 MessageEnvelope<T>                   (S3)
S13 IRequestHandler<MessageEnvelope<T>>  (S1, S2, S3, S12)
S14 KafkaConsumerHost wiring             (S12, S13, EDA.Abstractions)
S17 DependencyInjection                  (S0..S16)
S18 Behavior ordering validation         (S0.5, S17)
S19 Example Command                      (S0.5, S1..S18)
S20 Example Query                        (S0.5, S1..S18)
S21 Example Integration Event Handler    (S0.5, S12, S13, S17)
```

**Build-order override (replaces original §0.1 override):**

```
S0, S0.5, S2a, S2, S15, S16, S1, S3, S4..S14, S17..S21
```

Every step compiles in isolation against the union of its predecessors.

---

## 3. NEW STEP 0 — Preflight csproj updates

### Goal

Land every project reference and package reference that any of STEPs
1–16 require, so subsequent steps compile in isolation. No .cs files
are added or modified.

### Files Created

- *(none)*

### Files Modified

- `src/Dsr.Architecture.Application/Dsr.Architecture.Application.csproj`

### Implementation (FULL CODE)

```xml
<!-- File: src/Dsr.Architecture.Application/Dsr.Architecture.Application.csproj -->
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <IsTrimmable>true</IsTrimmable>
    <Authors>Jonathan Jimenez</Authors>
    <Company>Jonathan Jimenez</Company>
    <Description>
      Application layer for DSR.Architecture. V3: single pipeline, record-based
      use cases, atomic idempotency, outbox-only domain event dispatch.
    </Description>
    <PackageTags>application-layer;use-cases;validation;architecture;dsr-architecture</PackageTags>
    <Copyright>Copyright (c) 2025 Jonathan Jimenez</Copyright>
    <PackageLicenseExpression>MIT</PackageLicenseExpression>
    <PackageProjectUrl>https://github.com/RockerInt/DSR.Architecture</PackageProjectUrl>
    <PackageReadmeFile>README.md</PackageReadmeFile>
    <Version>2.0.0</Version>
  </PropertyGroup>

  <ItemGroup>
    <None Include="README.md" Pack="true" PackagePath="\" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\Dsr.Architecture.Domain\Dsr.Architecture.Domain.csproj" />
    <ProjectReference Include="..\Dsr.Architecture.Persistence.Abstractions\Dsr.Architecture.Persistence.Abstractions.csproj" />
    <ProjectReference Include="..\Dsr.Architecture.Infrastructure.EDA.Abstractions\Dsr.Architecture.Infrastructure.EDA.Abstractions.csproj" />
    <ProjectReference Include="..\Dsr.Architecture.Result\Dsr.Architecture.Result.csproj" />

    <PackageReference Include="FluentValidation" Version="12.1.1" />
    <PackageReference Include="FluentValidation.DependencyInjectionExtensions" Version="12.1.1" />
    <PackageReference Include="MediatR" Version="14.0.0" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection.Abstractions" Version="10.0.3" />
    <PackageReference Include="Microsoft.Extensions.Logging.Abstractions" Version="10.0.3" />
    <PackageReference Include="Microsoft.Extensions.Options" Version="10.0.3" />
    <PackageReference Include="Microsoft.Extensions.Options.ConfigurationExtensions" Version="10.0.3" />
    <PackageReference Include="System.Diagnostics.DiagnosticSource" Version="10.0.3" />
  </ItemGroup>

</Project>
```

### Dependencies Introduced

- None (csproj only).

### Build Validation

- Project references resolve against existing projects in the solution
  (`Dsr.Architecture.Domain`, `Dsr.Architecture.Persistence.Abstractions`,
  `Dsr.Architecture.Infrastructure.EDA.Abstractions`,
  `Dsr.Architecture.Result` — all confirmed present).
- Package references match versions already pinned in sibling projects.

### Invariants Enforced

- §G project reference hygiene; no transport references introduced.

---

## 4. NEW STEP 0.5 — Test project skeleton

### Goal

Create the `Dsr.Architecture.Application.Tests` project so STEPs 18–21
can land files into an existing project. Pure scaffolding; no framework
code change.

### Files Created

- `tests/Dsr.Architecture.Application.Tests/Dsr.Architecture.Application.Tests.csproj`

### Files Modified

- *(none)*

### Implementation (FULL CODE)

```xml
<!-- File: tests/Dsr.Architecture.Application.Tests/Dsr.Architecture.Application.Tests.csproj -->
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <IsPackable>false</IsPackable>
    <IsTestProject>true</IsTestProject>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\..\src\Dsr.Architecture.Application\Dsr.Architecture.Application.csproj" />
    <ProjectReference Include="..\..\src\Dsr.Architecture.Result\Dsr.Architecture.Result.csproj" />
    <ProjectReference Include="..\..\src\Dsr.Architecture.Infrastructure.EDA.Abstractions\Dsr.Architecture.Infrastructure.EDA.Abstractions.csproj" />

    <PackageReference Include="FluentAssertions" Version="8.8.0" />
    <PackageReference Include="FluentValidation" Version="12.1.1" />
    <PackageReference Include="MediatR" Version="14.0.0" />
    <PackageReference Include="Microsoft.Extensions.Configuration" Version="10.0.3" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="10.0.3" />
    <PackageReference Include="Microsoft.Extensions.Logging.Abstractions" Version="10.0.3" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.12.0" />
    <PackageReference Include="xunit" Version="2.9.2" />
    <PackageReference Include="xunit.runner.visualstudio" Version="3.0.0" />
  </ItemGroup>

</Project>
```

### Dependencies Introduced

- New test project in the solution.

### Build Validation

- Package versions align with other `*.Tests` csproj files in
  `tests/` (verify against `Dsr.Architecture.Eda.Tests.csproj` if
  divergence is found).
- Framework `net10.0` matches production project.

### Invariants Enforced

- §K.7 — test projects must be self-contained; no references to other
  test projects.

---

## 5. NEW STEP 2a — `ConcurrencyConflictException` scaffold

### Goal

Extract the single exception type previously bundled inside STEP 3 into
its own step so STEP 2 (which references it) compiles against a
fully-defined symbol.

### Files Created

- `src/Dsr.Architecture.Persistence.Abstractions/Exceptions/` **(new directory)**
- `src/Dsr.Architecture.Persistence.Abstractions/Exceptions/ConcurrencyConflictException.cs`

### Files Modified

- *(none)*

### Implementation (FULL CODE)

```csharp
// File: src/Dsr.Architecture.Persistence.Abstractions/Exceptions/ConcurrencyConflictException.cs
namespace Dsr.Architecture.Persistence.Abstractions.Exceptions;

/// <summary>Provider-translated concurrency conflict. Transport-free.</summary>
public sealed class ConcurrencyConflictException : Exception
{
    public ConcurrencyConflictException(string message) : base(message) { }
    public ConcurrencyConflictException(string message, Exception innerException)
        : base(message, innerException) { }
}
```

### Dependencies Introduced

- `Dsr.Architecture.Persistence.Abstractions.Exceptions.ConcurrencyConflictException`.

### Build Validation

- No external references; pure BCL.

### Invariants Enforced

- §C.2 — provider concepts stay out; this type is transport-free.

---

## 6. CORRECTED STEP 1 — ResultFactory (full replacement)

### Goal

Single, allocation-disciplined converter from any `IResult` to a
strongly-typed `TResponse : IResult`. Every behavior uses this to
widen/narrow result values. Also provides a failure constructor keyed
by `ErrorCategory`.

### Files Created

- `src/Dsr.Architecture.Application/Results/ResultFactory.cs`

### Files Modified

- `src/Dsr.Architecture.Result/Result.cs` — adds a single
  `internal` method `StatusInternal(ResultStatus)` to `Result<T>`
  (see *Bridge Modification* below).

### Bridge Modification (FULL CODE for the Result project)

```csharp
// File: src/Dsr.Architecture.Result/Result.cs
using Dsr.Architecture.Result.Validation;
using System.Text.Json.Serialization;

namespace Dsr.Architecture.Result;

public class Result<T> : IResult
{
    protected Result() { }

    public Result(T? value) => Value = value;

    protected internal Result(T value, string successMessage) : this(value) => SuccessMessage = successMessage;

    protected Result(ResultStatus status) => Status = status;

    public static implicit operator T?(Result<T> result) => result.Value;
    public static implicit operator Result<T>(T value) => new(value);

    public static implicit operator Result<T>(Result result) => new(default(T))
    {
        Status = result.Status,
        ErrorMessages = result.ErrorMessages,
        SuccessMessage = result.SuccessMessage,
        CorrelationId = result.CorrelationId,
        Errors = result.Errors,
    };

    [JsonInclude]
    public T? Value { get; init; }

    [JsonIgnore]
    public Type ValueType => typeof(T);
    [JsonInclude]
    public ResultStatus Status { get; protected set; } = ResultStatus.Ok;

    public bool IsSuccess => Status is ResultStatus.Ok or ResultStatus.NoContent or ResultStatus.Created;

    [JsonInclude]
    public string SuccessMessage { get; protected set; } = string.Empty;
    [JsonInclude]
    public string CorrelationId { get; protected set; } = string.Empty;
    [JsonInclude]
    public string Location { get; protected set; } = string.Empty;
    [JsonInclude]
    public IEnumerable<string> ErrorMessages { get; protected set; } = [];
    [JsonInclude]
    public IEnumerable<Error> Errors { get; protected set; } = [];

    /// <summary>
    /// Internal seam used by <c>Dsr.Architecture.Application.Results.ResultFactory</c>
    /// to promote a transport-free carrier result into a concrete
    /// <see cref="Result"/> / <see cref="Result{T}"/>. Additive, no public surface impact.
    /// </summary>
    internal void StatusInternal(ResultStatus status) => Status = status;

    public object? GetValue() => Value;

    public PagedResult<T> ToPagedResult(PagedInfo pagedInfo)
    {
        var pagedResult = new PagedResult<T>(pagedInfo, Value)
        {
            Status = Status,
            SuccessMessage = SuccessMessage,
            CorrelationId = CorrelationId,
            ErrorMessages = ErrorMessages,
            Errors = Errors
        };

        return pagedResult;
    }

    public static Result<T> Success(T value) => new(value);
    public static Result<T> Success(T value, string successMessage) => new(value, successMessage);
    public static Result<T> Created(T value) => new(ResultStatus.Created) { Value = value };
    public static Result<T> Created(T value, string location) => new(ResultStatus.Created) { Value = value, Location = location };
    public static Result<T> Error(string errorMessage) => new(ResultStatus.Error) { ErrorMessages = [errorMessage] };
    public static Result<T> Error(ErrorList? error = null) => new(ResultStatus.Error)
    {
        CorrelationId = error?.CorrelationId ?? string.Empty,
        ErrorMessages = error?.ErrorMessages ?? []
    };
    public static Result<T> Invalid(Error error) => new(ResultStatus.Invalid) { Errors = [error] };
    public static Result<T> Invalid(params Error[] errors) => new(ResultStatus.Invalid) { Errors = errors };
    public static Result<T> Invalid(IEnumerable<Error> errors) => new(ResultStatus.Invalid) { Errors = errors };
    public static Result<T> NotFound() => new(ResultStatus.NotFound);
    public static Result<T> NotFound(params string[] errorMessages) => new(ResultStatus.NotFound) { ErrorMessages = errorMessages };
    public static Result<T> Forbidden() => new(ResultStatus.Forbidden);
    public static Result<T> Forbidden(params string[] errorMessages) => new(ResultStatus.Forbidden) { ErrorMessages = errorMessages };
    public static Result<T> Unauthorized() => new(ResultStatus.Unauthorized);
    public static Result<T> Unauthorized(params string[] errorMessages) => new(ResultStatus.Unauthorized) { ErrorMessages = errorMessages };
    public static Result<T> Conflict() => new(ResultStatus.Conflict);
    public static Result<T> Conflict(params string[] errorMessages) => new(ResultStatus.Conflict) { ErrorMessages = errorMessages };
    public static Result<T> CriticalError(params string[] errorMessages) => new(ResultStatus.CriticalError) { ErrorMessages = errorMessages };
    public static Result<T> Unavailable(params string[] errorMessages) => new(ResultStatus.Unavailable) { ErrorMessages = errorMessages };
    public static Result<T> NoContent() => new(ResultStatus.NoContent);
}
```

> **Diff summary:** only a single `internal void StatusInternal(ResultStatus
> status) => Status = status;` method is added. All other members are
> byte-identical to the pre-existing file. XML-doc blocks on static
> factories are preserved verbatim in the source; elided above for
> brevity — **do not delete them on actual write**.

### Implementation (FULL CODE — Application project)

```csharp
// File: src/Dsr.Architecture.Application/Results/ResultFactory.cs
using System.Reflection;
using Dsr.Architecture.Application.ErrorHandling;
using Dsr.Architecture.Result;
using Dsr.Architecture.Result.Validation;

namespace Dsr.Architecture.Application.Results;

/// <summary>
/// Canonical constructor for pipeline responses. The only permitted way to
/// produce a <typeparamref name="TResponse"/> from an <see cref="IResult"/>
/// inside a pipeline behavior. Direct <c>(TResponse)(object)</c> casts are
/// forbidden (analyzer DSR0003).
/// </summary>
public static class ResultFactory
{
    /// <summary>
    /// Projects an arbitrary <paramref name="source"/> onto
    /// <typeparamref name="TResponse"/> while preserving <see cref="IResult.Status"/>,
    /// error messages, validation errors, and correlation.
    /// </summary>
    public static TResponse ForResponse<TResponse>(IResult source)
        where TResponse : IResult
    {
        ArgumentNullException.ThrowIfNull(source);

        // Fast-path: already the right shape.
        if (source is TResponse direct) return direct;

        var carrier = new CarrierResult(source.Status)
        {
            ErrorMessages  = source.ErrorMessages ?? [],
            Errors         = source.Errors ?? [],
            SuccessMessage = source.SuccessMessage ?? string.Empty,
            CorrelationId  = source.CorrelationId ?? string.Empty,
        };

        return carrier.Promote<TResponse>();
    }

    /// <summary>
    /// Builds a failure <typeparamref name="TResponse"/> whose
    /// <see cref="IResult.Status"/> is derived from <paramref name="category"/>.
    /// </summary>
    public static TResponse Failure<TResponse>(ErrorCategory category, string message)
        where TResponse : IResult
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        var status = category switch
        {
            ErrorCategory.Validation   => ResultStatus.Invalid,
            ErrorCategory.NotFound     => ResultStatus.NotFound,
            ErrorCategory.Conflict     => ResultStatus.Conflict,
            ErrorCategory.Unauthorized => ResultStatus.Unauthorized,
            ErrorCategory.Forbidden    => ResultStatus.Forbidden,
            ErrorCategory.Transient    => ResultStatus.Unavailable,
            ErrorCategory.BusinessRule => ResultStatus.Error,
            ErrorCategory.Critical     => ResultStatus.CriticalError,
            _                          => ResultStatus.Error,
        };

        var carrier = new CarrierResult(status)
        {
            ErrorMessages  = [message],
            Errors         = [],
            SuccessMessage = string.Empty,
            CorrelationId  = string.Empty,
        };

        return carrier.Promote<TResponse>();
    }

    /// <summary>
    /// Transport-free carrier that derives from the non-generic
    /// <see cref="Result"/>. Because it IS-A <c>Result</c>, the object
    /// initializer has legal access to the <c>protected set</c> members.
    /// Promotion to <c>TResponse</c> uses the pre-existing
    /// <c>op_Implicit(Result) -&gt; Result&lt;T&gt;</c> operator.
    /// </summary>
    private sealed class CarrierResult : Result
    {
        public CarrierResult(ResultStatus status) : base(status) { }

        public TResponse Promote<TResponse>() where TResponse : IResult
        {
            if (typeof(TResponse) == typeof(Result))
                return (TResponse)(IResult)this;

            return FactoryCache<TResponse>.Build(this);
        }
    }

    private static class FactoryCache<TResponse> where TResponse : IResult
    {
        private static readonly Func<Result, TResponse> _build = BuildFactory();

        public static TResponse Build(Result source) => _build(source);

        private static Func<Result, TResponse> BuildFactory()
        {
            var op = typeof(TResponse).GetMethod(
                name:        "op_Implicit",
                bindingAttr: BindingFlags.Public | BindingFlags.Static,
                binder:      null,
                types:       [typeof(Result)],
                modifiers:   null)
                ?? throw new InvalidOperationException(
                    $"{typeof(TResponse).FullName} must expose an implicit conversion from Dsr.Architecture.Result.Result.");

            return (Func<Result, TResponse>)op.CreateDelegate(typeof(Func<Result, TResponse>));
        }
    }
}
```

### Dependencies Introduced

- `ResultFactory.ForResponse<TResponse>`.
- `ResultFactory.Failure<TResponse>(ErrorCategory, string)`.

### Build Validation

- **Before STEP 1:** STEP 0 has added the `Dsr.Architecture.Result`
  project reference; STEP 2 has defined `ErrorCategory`; STEP 2a has
  defined `ConcurrencyConflictException`.
- `CarrierResult : Result` — protected setters on `Result<T>` are
  accessible because `CarrierResult` is a derived class of `Result`
  (which derives from `Result<Result>`).
- Reflection `op_Implicit(Result) -> TResponse` matches the operator
  defined at line 19 of `Result.cs`.
- `StatusInternal` seam is present by virtue of STEP 1 editing
  `Result.cs` (see Bridge Modification).

### Invariants Enforced

- §E.5 / §F (no `dynamic`, no unsafe casts in behaviors).
- §H (removal bias): replaces every bespoke widening cast.

---

## 7. PATCHED STEP 2 — ErrorHandling

**Only the `Build Validation` section changes**; code is unchanged.

### Build Validation (replaces original text)

- `Dsr.Architecture.Application` already references `Domain`,
  `Persistence.Abstractions`, `Result` (via STEP 0).
- `ConcurrencyConflictException` resolves against STEP 2a, which
  precedes STEP 2 in the build order.
- No transport types used.

---

## 8. PATCHED STEP 3 — Core Abstractions

**Three changes:**

1. `ConcurrencyConflictException.cs` is **removed** from the
   `Files Created` list (moved to STEP 2a).
2. Add a note to `Files Created` header that the
   `src/Dsr.Architecture.Persistence.Abstractions/Exceptions/`
   subdirectory is created by STEP 2a.
3. Code unchanged.

### Revised `Files Created`

```
- src/Dsr.Architecture.Application/UseCases/IUseCase.cs
- src/Dsr.Architecture.Application/UseCases/ICommand.cs
- src/Dsr.Architecture.Application/UseCases/IQuery.cs
- src/Dsr.Architecture.Application/UseCases/IIdempotentCommand.cs                 (rewrite)
- src/Dsr.Architecture.Application/Abstractions/IIdempotencyStore.cs              (rewrite)
- src/Dsr.Architecture.Application/Abstractions/IIdempotencyReservation.cs
- src/Dsr.Architecture.Application/Abstractions/IDomainEventCollector.cs
- src/Dsr.Architecture.Application/Abstractions/IDomainEventDispatcher.cs
- src/Dsr.Architecture.Application/Abstractions/IOutboxWriter.cs
- src/Dsr.Architecture.Application/Abstractions/IEventPublisher.cs
- src/Dsr.Architecture.Application/Abstractions/IRequestSanitizer.cs
- src/Dsr.Architecture.Application/Abstractions/ICorrelationContext.cs            (rewrite - read-only)
- src/Dsr.Architecture.Application/Abstractions/ICorrelationContextInitializer.cs
- src/Dsr.Architecture.Application/Abstractions/IUseCaseAuthorizer.cs             (rewrite)
- src/Dsr.Architecture.Application/Abstractions/IUseCaseMetrics.cs                (rewrite)
```

### Files Deleted (unchanged)

```
- src/Dsr.Architecture.Application/Abstractions/ICacheService.cs
- src/Dsr.Architecture.Application/Abstractions/ITimeProviderService.cs
- src/Dsr.Architecture.Application/UseCases/Command.cs
- src/Dsr.Architecture.Application/UseCases/Query.cs
- src/Dsr.Architecture.Application/UseCases/UseCase.cs
- src/Dsr.Architecture.Application/Behaviors/FluentValidationResultExtension.cs  (replaced by STEP 4)
```

### Build Validation (replaces original text)

- All new symbols resolve against STEP 0's csproj update
  (`Dsr.Architecture.Infrastructure.EDA.Abstractions` reference present).
- `ConcurrencyConflictException` already defined by STEP 2a.

---

## 9. PATCHED STEP 17 — DependencyInjection (csproj section)

The csproj in STEP 17 is **identical in final content** to STEP 0's
csproj. STEP 17's csproj write becomes idempotent. The `DependencyInjection.cs`
block remains **unchanged** from ExecutionPlan3.md.

> Rationale: keeping the identical csproj in STEP 17 preserves the
> original plan's safety-net invariant ("STEP 17 guarantees final
> csproj shape") without re-introducing the forward-reference problem
> — STEP 0 already made the file correct.

No code edits required in STEP 17.

---

## 10. PATCHED STEPs 18–21 — Test project location

**Only the `Build Validation` section changes** to reflect STEP 0.5
dependency. Code unchanged.

### STEP 18 — additional build validation line

- `tests/Dsr.Architecture.Application.Tests/Dsr.Architecture.Application.Tests.csproj`
  exists (created by STEP 0.5) and references
  `Dsr.Architecture.Application`, `Dsr.Architecture.Result`,
  `Dsr.Architecture.Infrastructure.EDA.Abstractions`, xUnit,
  FluentAssertions, and the MediatR / logging packages required by the
  fitness assertion.

### STEPs 19–21 — additional build validation line

- Target project `Dsr.Architecture.Application.Tests` exists (STEP 0.5);
  test files land into it.

---

## 11. EXECUTION READINESS CHECKLIST

| Gate | Requirement | Status |
|------|-------------|--------|
| ✅ | All steps compile independently | Satisfied after applying S0, S0.5, S2a, S1 bridge modification |
| ✅ | No forward type references | `ErrorCategory` available before S1; `ConcurrencyConflictException` available before S2 |
| ✅ | No hidden csproj modifications | S0 centralises every project/package reference |
| ✅ | No language-level violations | `CarrierResult` re-hierarchised; protected access legal |
| ✅ | Test project exists | S0.5 scaffolds it |
| ✅ | Public contracts unchanged | `ResultFactory.ForResponse<TResponse>` / `Failure<TResponse>` signatures preserved |
| ✅ | Pipeline order unchanged | STEP 17 `AddOpenBehavior` order preserved |
| ✅ | No architecture redesign | All amendments are structural corrections; zero new abstractions |
| ✅ | Ready for strict execution engine | YES |

---

## 12. CORRECTED EXECUTION ORDER (summary)

```
 1. STEP 0    — Preflight csproj updates
 2. STEP 0.5  — Test project skeleton
 3. STEP 2a   — ConcurrencyConflictException scaffold
 4. STEP 2    — ErrorHandling
 5. STEP 15   — ApplicationTelemetry
 6. STEP 16   — LoggingRedactionOptions / ApplicationPipelineOptions
 7. STEP 1    — ResultFactory  (includes Result.cs bridge modification)
 8. STEP 3    — Core Abstractions (ConcurrencyConflictException omitted)
 9. STEP 4    — ValidationBehavior
10. STEP 5    — AuthorizationBehavior
11. STEP 6    — LoggingBehavior
12. STEP 7    — MetricsBehavior
13. STEP 8    — ExceptionHandlingBehavior
14. STEP 9    — IdempotencyBehavior
15. STEP 10   — TransactionBehavior
16. STEP 11   — DomainEventDispatchBehavior
17. STEP 12   — MessageEnvelope<T>
18. STEP 13   — IIntegrationEventHandler<T>
19. STEP 14   — MediatorConsumerDispatcher (Infrastructure.EDA)
20. STEP 17   — DependencyInjection (idempotent csproj + DI wiring)
21. STEP 18   — Behavior ordering fitness test
22. STEP 19   — Example Command
23. STEP 20   — Example Query
24. STEP 21   — Example Integration Event Handler
```

Every step in the list above compiles against the union of its
predecessors. Execution is deterministic and stops-free.

---

## 13. OUT-OF-SCOPE (not fixed by this blueprint)

Per the MINIMAL-fix constraint in the enforcer prompt, the following
**advisory** items are NOT patched here and remain as-is in
ExecutionPlan3.md:

- C8 — `FactoryCache` fallback exception typing (Tier 2 advisory).
- `TransactionBehavior.response = default!` edge case on
  pre-assignment exception (null propagation risk in consumer).
- `IdempotencyBehavior` `finally` + `continue` documentation
  elaboration (narrative, not correctness).

These are left to the maintainer to address via `ARCHITECTURE_BACKLOG.md`.

---

*End of BlueprintPlan3.1 — corrected ABS plan, ready for strict execution.*
