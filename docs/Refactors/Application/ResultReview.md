# Dsr.Architecture.Result — Principal-Level Technical Review

**Scope:** `src/Dsr.Architecture.Result/` (Result, Result\<T\>, IResult, ResultStatus, Error, ErrorList, ValidationCollector, Guard, PagedResult, PagedInfo, and validation extensions).

**Reviewer hat:** Principal Architect / Framework Guardian. Verdict is blunt by design.

---

## 1. Executive Summary

`Dsr.Architecture.Result` is a *procedural* Result-carrier with a *functional aspiration*. As shipped, it is **neither a good Result pattern nor a good error model**:

- It is **class-based**, **mutable-through-inheritance**, allocates on every return, and forces heap allocation even for unit success.
- It exposes **two parallel error shapes** (`ErrorMessages: IEnumerable<string>` vs `Errors: IEnumerable<Error>`) with inconsistent factory semantics (`Error(...)` fills one, `Invalid(...)` fills the other).
- It offers **no functional composition** whatsoever (`Map`, `Bind`, `Match`, `Ensure`, `Tap`, `Try`, `Combine`, `Recover`, async variants) — the headline benefit of the pattern.
- It **couples transport semantics to control flow**: `ResultStatus` is essentially an HTTP status enum (`Forbidden`, `Unauthorized`, `NoContent`, `Created`, `Conflict`, `Unavailable`). These are wire concerns that bleed into Domain and Application layers.
- It contains a **pathological self-reference**: `public class Result : Result<Result>`. `Result` is-a `Result<Result>`. `Value` of a `Result` is a `Result`. This is a latent landmine.
- It exposes **implicit conversions** `T ↔ Result<T>` that silently discard failure status on one side and box `null` into "success with null value" on the other. Both are correctness bugs waiting to happen.
- It provides **no Exception channel** — technical failures must be flattened to strings, losing stack traces, inner exceptions, and typed exception categories. `IExceptionFilter`, OTel `RecordException`, retry classification, and PII redaction policies all become impossible to implement correctly.
- Error codes are **unstructured free strings** (`"null_value"`, `"empty_guid"`, `"min_length"`). No namespacing, no catalog, no i18n hook, no localization key, no stability contract.
- Error metadata is a **mutable `Dictionary<string, object?>`** on a supposedly immutable `Error`. Not thread-safe, not round-trip-safe through System.Text.Json source-generation, and not AOT-friendly.
- Polymorphic deserialization is **broken by construction**: `protected set` on `Status`, `ErrorMessages`, `Errors`, `CorrelationId`, `Location`, combined with `[JsonInclude]`, means STJ cannot materialize these without `PopulateObject`-style reflection hacks. The write path works; the read path silently drops fields.
- Integration with the rest of the framework (MediatR pipeline behaviors, FluentValidation, specification failures, EF/Mongo transaction boundaries, OTel span status, ProblemDetails mapping) is **entirely absent** — every consumer will reinvent the bridge, leading to cross-provider divergence (Cardinal Rule 4 violation).

**Against the CLAUDE.md tier model:** the existing design should be quarantined, not extended. A cohesive replacement is required; see §9 Roadmap.

**Headline recommendations:**

1. Collapse `Result` and `Result<T>` into a single `readonly struct Result<T>` (with a `Unit` specialization for void). Remove the self-referential `Result : Result<Result>` hierarchy.
2. Unify on **one** error type: `Error` (record). Kill `ErrorMessages: IEnumerable<string>` and `ErrorList`.
3. Decouple `ResultStatus` from HTTP. Introduce `ErrorCategory` (Validation, Conflict, NotFound, Unauthorized, Forbidden, Unavailable, Critical, Concurrency, Integration). Map to HTTP at the API boundary, not inside the domain.
4. Add the functional surface: `Map`, `Bind`, `Match`, `Ensure`, `Tap`, `Recover`, `Try`, `Combine`, plus async overloads.
5. Remove implicit conversions `T → Result<T>` and `Result<T> → T?`. Replace with explicit `Result.Of(value)` and `result.GetValueOrThrow()`.
6. Expose an `Exception?` channel on failure results for technical errors (with redaction policy).
7. Structure errors with a catalog (`ErrorCode` record) and a stable contract.
8. Define and ship first-class integrations: MediatR pipeline, FluentValidation adapter, specification-failure reasons, EF/Mongo transaction mapping, OTel span status, ProblemDetails endpoint filter.

---

## 2. Strengths

Credit where it's due — the module has real virtues that should be preserved in any refactor:

- **Intent is sound.** The goal — replace exceptions in control flow with an explicit outcome — is correct for a framework of this ambition.
- **`IResult` exists.** A non-generic root allows pipeline behaviors to reason uniformly over all results. Worth keeping (with redesign).
- **`ValidationCollector` + fluent `Guard` extensions** are ergonomic. The `AddIf` pattern is clean. Preserve this as the domain-side accumulation API; it already aligns with `Validator.Against` mentioned in `CLAUDE.md §E.4`.
- **`PagedResult<T>` separation** from `Result<T>` is correct direction — paging is metadata, not a status.
- **`CorrelationId` is plumbed** on the result itself. That's the right instinct for distributed tracing.
- **Error `Type` + `Severity`** shows awareness of error *categorization*. The axes are right; the taxonomy and usage are wrong (see §3).
- **No third-party dependencies.** The module is self-contained. Any refactor should preserve this property.

---

## 3. Critical Issues (ordered by blast radius)

### 3.1 Self-referential type hierarchy — `Result : Result<Result>` ⛔ CARDINAL

```csharp
public class Result : Result<Result>
```

`Result` inherits from `Result<Result>`. Consequences:

- `new Result().Value` is of type `Result`. Dereferencing it is infinite regress in principle.
- `Result.Success()` creates a `Result` whose `Value` is `null` (default for ref type). Every caller must ignore `Value` — a footgun.
- `implicit operator Result<T>(Result result)` relies on this and leaks the fact that a non-generic result *is* a generic one of itself.
- Prevents converting to `struct` cleanly (infinite generic instantiation).

**Fix:** separate non-generic `Result` and generic `Result<T>`. Use `Unit` struct for "void result".

### 3.2 Two parallel error representations ⛔ CARDINAL

The type carries both:

```csharp
public IEnumerable<string> ErrorMessages { get; protected set; } = [];
public IEnumerable<Error>  Errors        { get; protected set; } = [];
```

And factories split inconsistently:

- `Result.Error(string)`, `Result.NotFound(params string[])`, `Result.Unavailable(...)`, `Result.CriticalError(...)`, `Result.Conflict(...)` → populate `ErrorMessages`, leave `Errors` empty.
- `Result.Invalid(Error)`, `Result.Invalid(params Error[])` → populate `Errors`, leave `ErrorMessages` empty.

Pipeline behaviors, ProblemDetails mappers, and telemetry enrichers must handle both, always. `ErrorList` adds a *third* shape (`record(IEnumerable<string>, string?)`). There is no single source of truth for "what went wrong".

**Fix:** single field `IReadOnlyList<Error> Errors`. `Error.Message` covers the string case. `ErrorList` and `ErrorMessages` are deleted.

### 3.3 `ResultStatus` is an HTTP enum in disguise ⛔

```csharp
public enum ResultStatus { Ok, Created, Error, Forbidden, Unauthorized,
                           Invalid, NotFound, NoContent, Conflict,
                           CriticalError, Unavailable }
```

- `Created`, `NoContent`, `Forbidden`, `Unauthorized`, `Conflict`, `Unavailable` are REST wire concerns.
- A domain aggregate has no business knowing that its failure maps to 409 vs 422. That decision belongs at the API edge.
- This couples Domain → HTTP semantics, violating Cardinal Rule 2 in spirit (transport leaking inward).
- It makes transport-agnostic consumers (message handlers, background jobs) inherit a REST-shaped vocabulary for no reason.

**Fix:** Domain errors carry `ErrorCategory { Validation, BusinessRule, Conflict, NotFound, Unauthorized, Forbidden, Concurrency, Unavailable, Integration, Critical }`. HTTP mapping is a single API-layer translator.

### 3.4 Implicit conversions are correctness traps ⚠️

```csharp
public static implicit operator T?(Result<T> result) => result.Value;
public static implicit operator Result<T>(T value) => new(value);
```

Consequences:

- `T? x = failureResult;` silently produces `null` or `default(T)` and **loses the entire failure**. No compiler warning, no analyzer, no runtime signal.
- `Result<T> r = someTValue;` constructs a success result even if the caller meant to forward a failure — but since the source is `T`, not `Result<T>`, the pattern always succeeds in compiling, even when the caller forgot to check a prior result.
- Combined with `Value: T?`, a "success result with null value" is indistinguishable from "failure coerced to null".

**Fix:** remove both implicit conversions. Replace with explicit `Result.Of(value)` and `result.GetValueOr(fallback)` / `result.Unwrap()` / `result.Match(...)`.

### 3.5 Missing functional composition ⚠️

There is no `Map`, no `Bind`, no `Match`, no `Ensure`, no `Tap`, no `Try`, no `Combine`, no `TraverseAsync`. The module calls itself a Result pattern but offers only *status carrying*. Every consumer writes:

```csharp
var r1 = await _repo.GetAsync(id);
if (!r1.IsSuccess) return Result.Error(r1.ErrorMessages.First());
var r2 = DoThing(r1.Value!);
if (!r2.IsSuccess) return Result.Error(r2.ErrorMessages.First());
```

— which is worse than exceptions because it manually propagates failures while also losing type info.

**Fix:** ship the minimal functional surface in §5.3.

### 3.6 No exception channel ⚠️

`ResultStatus.CriticalError` takes `params string[] errorMessages` — that's all you get. You cannot:

- Preserve `Exception.StackTrace` or `InnerException` chain.
- Hand the exception to OTel `Activity.RecordException`.
- Let the API layer decide whether to include the exception in dev builds vs redact in prod (policy should live at the edge).
- Retry-classify (transient/permanent) based on exception type.

**Fix:** `Error` gets an optional `Exception? Cause` (non-serialized by default, redaction-aware).

### 3.7 Mutable internals leak out ⚠️

- `protected set` on `Status`, `ErrorMessages`, `Errors`, `CorrelationId`, `Location`, `SuccessMessage`.
- `PagedInfo.SetPageNumber(...)` etc. mutate a value that is semantically metadata about an immutable page.
- `Error.Metadata` is `Dictionary<string, object?>?` (mutable, reference-shared).
- `IEnumerable<Error>` backing: a caller can pass a `List<Error>` they continue to mutate.

A `Result` that can be mutated after construction defeats the entire pattern — cached failures become non-thread-safe; logs interleave mutations.

**Fix:** `readonly struct` with `init`-only members; `Error` is a record; metadata is `ImmutableDictionary<string,object?>` or explicitly frozen.

### 3.8 JSON round-trip is broken ⚠️

`Value` has `init`, which STJ handles. But `Status`, `ErrorMessages`, `Errors`, `CorrelationId`, `Location` have `protected set` — STJ cannot write those through default constructors; the deserialized instance will have empty collections and `Status = Ok` regardless of the payload.

Additionally, `Result<T>` without `[JsonPolymorphic]` / type discriminator will not round-trip `PagedResult<T>` through a `Result<T>` declared type.

**Fix:** explicit converter or records with positional construction; polymorphic contracts declared with `[JsonDerivedType]`.

### 3.9 `IEnumerable<T>` properties are an anti-pattern on a DTO ⚠️

`IEnumerable<Error> Errors` allows lazy enumerations, multiple iteration, and exception-throwing enumerators. For a Result carrier — meant to be snapshotted at the moment of failure — this is wrong. `IReadOnlyList<Error>` (or `ImmutableArray<Error>`) is the correct contract.

### 3.10 `PagedInfo` is lying about immutability ⚠️

```csharp
[JsonInclude] public long PageNumber { get; private set; } = pageNumber;
public PagedInfo SetPageNumber(long pageNumber) { PageNumber = pageNumber; return this; }
```

`private set` plus public `SetX` mutators is a mutable object pretending to be immutable. Either record with `with`-expressions, or fully mutable builder + frozen snapshot.

### 3.11 `ValueType` on `IResult` ⚠️

```csharp
Type ValueType { get; }
object? GetValue();
```

- `GetValue()` returns `object?` and boxes value types on every call.
- `ValueType` is reflective metadata; the same information is trivially recovered by `typeof(T)` at the generic callsite.
- Pipeline code using `IResult` + `GetValue()` pays a boxing cost on every middleware hop.

**Fix:** keep `IResult` as *pure status* (no value accessor). Generic `IResult<T>` for typed inspection.

### 3.12 Error codes as unstructured strings ⚠️

`"null_value"`, `"empty_guid"`, `"min_length"`, `"max_length"`, `"exact_length"`, `"invalid_format"`, `"invalid_email_format"` — snake_case free-text. No namespacing (`dsr.validation.min_length`), no stability guarantees, no catalog, no i18n key. Localization is impossible without touching the framework source. Two validators with code `"conflict"` from different aggregates collide silently.

**Fix:** `ErrorCode` record with `Namespace`, `Key`, and a catalog contract. `ValidationCollector.Null(...)` calls a catalog constant, not a literal.

### 3.13 No retry-classification axis ⚠️

In a framework that advertises EDA, idempotency, and shadow/canary, every technical failure **must** be classifiable as transient vs permanent. Currently:

- `Unavailable` hints at transient but is message-only.
- `CriticalError` hints at permanent but conflates exceptions with domain critical errors.
- No property says "this is safe to retry".

**Fix:** `Error.IsTransient` or `ErrorCategory` classifies retry semantics deterministically. Consumer `IErrorPolicy` reads this instead of regex-matching messages.

### 3.14 `Guard.For()` naming collision ⚠️

`Guard` is the name used by CommunityToolkit.Diagnostics, Ardalis.GuardClauses, and FluentValidation's guard helpers. Any consumer referencing multiple libraries will hit `using` conflicts. Rename or fully-qualify.

### 3.15 `ValidationCollector.ToResult()` allocates twice ⚠️

Internal `_errors: List<Error>` is already a list; `ToResult()` maps each `Error → new Error(...)` and `.ToList()`. Double allocation for no benefit (the items are already immutable by intent).

---

## 4. Integration Gaps (the framework-level sins)

The `Result` module pretends to be infrastructure-neutral but ships no bridges. Each of the following is currently a consumer responsibility, which guarantees divergence.

### 4.1 MediatR pipeline (see `src/Dsr.Architecture.Application/Behaviors/`)

The existing `ValidationBehavior`, `ExceptionHandlingBehavior`, `AuthorizationBehavior`, `TransactionBehavior`, `IdempotencyBehavior`, `LoggingBehavior`, `MetricsBehavior` all conceptually produce/consume `Result`. Missing:

- A canonical `IRequestHandlerResult` contract: handlers return `Result<T>`, behaviors must be constrained to `where TResponse : IResult`.
- An `ExceptionToResult` policy that converts a thrown exception at the handler boundary into a `Result.Critical(Error.FromException(ex))` — with redaction for prod.
- A `ValidationBehavior` that *produces* `Result.Invalid(errors)` instead of throwing `ValidationException`.
- A `TransactionBehavior` that rolls back when `result.IsFailure` (today it presumably rolls back on exception, missing the Result path entirely).

### 4.2 FluentValidation adapter

`FluentValidationResultExtension.cs` was recently deleted (see `git status`). Whatever replaces it must map `FluentValidation.Results.ValidationResult` → `IReadOnlyList<Error>` with:

- `PropertyName → Error.Identifier`
- `ErrorMessage → Error.Message`
- `ErrorCode → Error.Code` (normalized to catalog namespace)
- `Severity → ErrorSeverity`
- `FormattedMessagePlaceholderValues → Error.Metadata`

This adapter must be in `Dsr.Architecture.Application` (not Result — Result stays transport-neutral; FluentValidation is an Application choice).

### 4.3 Specification pattern

Specifications can fail at translation time (see `persistence/expression-translation-safety` skill). Currently, a specification failure throws. It should:

```csharp
public ValueTask<Result<IReadOnlyList<T>>> QueryAsync(ISpecification<TId, T> spec, CancellationToken ct);
```

— returning `Result.Invalid(Error.SpecTranslation(spec.Name, reason))` instead of throwing `InvalidOperationException`.

### 4.4 EF Core / MongoDB

- **Concurrency:** `DbUpdateConcurrencyException` / Mongo optimistic-concurrency → `Error` with `Category = Concurrency`, `IsTransient = false`.
- **Transient connectivity:** `SqlException` with transient error numbers / Mongo `MongoConnectionException` → `Category = Unavailable`, `IsTransient = true`.
- **Unique constraint:** → `Category = Conflict`, with captured constraint name in metadata.
- **Transaction outcome:** `TransactionBehavior` must roll back on `result.IsFailure` and commit only on success. Today it likely only rolls back on exception. That is a semantic mismatch against "exceptions are no longer the failure channel".

### 4.5 Distributed systems (EDA)

`docs/Refactors/EDA/AuditReport.md` and the consumer pipeline (`d167516`) already care about retry classification and idempotency. The Result module must feed that:

- `Error.IsTransient` → retry classifier's input.
- `Error.Code` → idempotency cache key discriminator (so the same command retried doesn't serve a stale failure envelope).

### 4.6 Observability

Missing:

- `Activity.SetStatus(ActivityStatusCode.Error, error.Message)` on failure.
- `Activity.AddEvent("result.failure", tags: { "error.code", "error.category", "error.severity", "correlation.id" })`.
- Metric: `dsr.result.outcome{status,category}` counter.
- `ILogger` scope that automatically enriches log lines with `error.code` when a failed Result crosses a behavior boundary.

### 4.7 API layer / ProblemDetails

No mapping from `IResult` → RFC 7807 `ProblemDetails`. Consumers write this per-app, so no two services behave the same. Cardinal Rule 4 (cross-consumer parity) is violated outside the framework if we do not ship this.

---

## 5. API Design Improvements

### 5.1 Types

| Today                      | Proposed                                        | Rationale                                   |
| -------------------------- | ----------------------------------------------- | ------------------------------------------- |
| `class Result<T>`          | `readonly struct Result<T>`                     | Zero-alloc success path; thread-safe.       |
| `class Result : Result<Result>` | `readonly struct Result` (non-generic, `Unit`) | Kills self-reference.                       |
| `class Error`              | `sealed record Error`                           | Structural equality, immutability.          |
| `record ErrorList`         | DELETED                                         | Redundant with `IReadOnlyList<Error>`.      |
| `enum ResultStatus`        | `enum ResultState { Success, Failure }` + `ErrorCategory` | Separate control flow from classification.  |
| `IEnumerable<string> ErrorMessages` | DELETED                                | Single error shape.                         |
| `Dictionary<string,object?> Metadata` | `ImmutableDictionary<string,object?>`  | Thread-safe, round-trip-safe.              |
| `PagedInfo` mutable builder | `sealed record PagedInfo(...)`                  | Truly immutable.                            |

### 5.2 Factories

Single entry point, no implicit conversions:

```csharp
Result.Success();                        // Unit success
Result<T>.Success(T value);              // typed success
Result<T>.Failure(Error error);          // single error
Result<T>.Failure(params Error[]);       // multiple
Result<T>.Failure(IEnumerable<Error>);
Result<T>.FromException(Exception ex, ErrorCategory cat = Critical);
Result<T>.NotFound(string? resource = null);
Result<T>.Invalid(IEnumerable<Error>);
Result<T>.Conflict(string? reason = null);
Result<T>.Unauthorized();
Result<T>.Forbidden();
```

HTTP-named constructors (`Created`, `NoContent`) are moved to the API-edge mapper — the result itself does not know about HTTP.

### 5.3 Functional surface (minimum viable)

```csharp
public readonly struct Result<T>
{
    public Result<TNext> Map<TNext>(Func<T, TNext> f);
    public Result<TNext> Bind<TNext>(Func<T, Result<TNext>> f);
    public Result<T> Ensure(Func<T, bool> predicate, Error onFailure);
    public Result<T> Tap(Action<T> onSuccess);
    public Result<T> TapError(Action<IReadOnlyList<Error>> onFailure);
    public Result<T> Recover(Func<IReadOnlyList<Error>, Result<T>> f);
    public TReturn Match<TReturn>(Func<T, TReturn> onSuccess,
                                  Func<IReadOnlyList<Error>, TReturn> onFailure);

    // Async
    public ValueTask<Result<TNext>> MapAsync<TNext>(Func<T, ValueTask<TNext>> f);
    public ValueTask<Result<TNext>> BindAsync<TNext>(Func<T, ValueTask<Result<TNext>>> f);
    public ValueTask<Result<T>> EnsureAsync(Func<T, ValueTask<bool>> p, Error onFailure);
}

public static class Result
{
    public static Result<T> Try<T>(Func<T> f, Func<Exception, Error> mapEx);
    public static ValueTask<Result<T>> TryAsync<T>(Func<ValueTask<T>> f, Func<Exception, Error> mapEx);
    public static Result<(T1,T2)> Combine<T1,T2>(Result<T1> a, Result<T2> b);
    public static Result<IReadOnlyList<T>> Traverse<T>(IEnumerable<Result<T>> xs);
}
```

Async extensions on `Task<Result<T>>` / `ValueTask<Result<T>>` are the second half of this surface and must ship in the same PR to avoid `await result.BindAsync(...)` ergonomics traps.

### 5.4 `Error` catalog

```csharp
public sealed record Error(
    ErrorCode Code,                    // structured, catalog-backed
    string Message,
    ErrorCategory Category = ErrorCategory.Validation,
    ErrorSeverity Severity = ErrorSeverity.Error,
    string? Identifier = null,
    ImmutableDictionary<string, object?>? Metadata = null,
    Exception? Cause = null);         // [JsonIgnore] by default

public readonly record struct ErrorCode(string Namespace, string Key)
{
    public override string ToString() => $"{Namespace}.{Key}";
}
```

Validation codes live in `Errors.Validation.*`:

```csharp
public static class ValidationErrors
{
    public static readonly ErrorCode Null        = new("dsr.validation", "null_value");
    public static readonly ErrorCode EmptyGuid   = new("dsr.validation", "empty_guid");
    public static readonly ErrorCode MinLength   = new("dsr.validation", "min_length");
    // ...
}
```

### 5.5 `ValidationCollector` → preserve, refactor inward

Keep the fluent API. Change the output type:

```csharp
public Result<T> ToResult<T>(Func<T> factory) =>
    HasErrors ? Result<T>.Invalid(_errors) : Result<T>.Success(factory());

public Result ToResult() =>
    HasErrors ? Result.Invalid(_errors) : Result.Success();
```

Stop copying `_errors` through `Select`. Use `_errors.ToImmutableArray()` once at the boundary.

### 5.6 Anti-patterns to forbid

1. **Do not** reintroduce `implicit operator T?(Result<T>)`. Explicit is correct.
2. **Do not** let `Result` carry HTTP status. Map at the API edge.
3. **Do not** reintroduce a `string[] ErrorMessages` parallel to `Error[]`.
4. **Do not** surface `object?` accessors on the non-generic result.
5. **Do not** serialize `Error.Cause` by default. Redaction policy lives at the API boundary.
6. **Do not** throw inside handlers once the Result channel exists. `ExceptionHandlingBehavior` is the single boundary converting uncaught throws to `Result.FromException(...)`.

---

## 6. Performance Considerations

Measurable or likely hot-path wins after refactor:

- **Success path zero-alloc.** Today: `Result.Success()` allocates a heap object and two empty arrays (`ErrorMessages = []`, `Errors = []`). After: `Result<T>` as `readonly struct` with single-field payload; failure path allocates `Error[]` only on failure.
- **No boxing on `IResult.GetValue()`.** Removed entirely.
- **`params Error[]` factories** are allocation-neutral on empty calls in .NET 9+ (`CollectionsMarshal`), but verify with `dotnet run -c Release --benchmark` before/after.
- **`IEnumerable<Error> Errors` → `ReadOnlySpan<Error>` / `ImmutableArray<Error>`** avoids iterator allocation in the common "enumerate once" case and enables vectorized checks (`errors.Any(e => e.IsTransient)` is a span loop, not an iterator).
- **Regex-based validators** (`Email`, `Matches`) — today build a new `Regex` each call. Use `[GeneratedRegex]` partial methods — AOT-friendly and ~10x faster.
- **`ValidationCollector` internal `List<Error>`** is fine until `ToResult()` allocates a second copy. Skip the copy.
- **JSON** — a source-generated converter (`JsonSerializerContext`) eliminates reflection costs in hot API responses.

### Micro-budget

The framework should publish benchmarks (see `performance/hot-path-optimizer` skill) for:

- `Result<int>.Success(42)` — target: 0 bytes, ~1 ns.
- `Result<int>.Failure(error)` — target: 1 array of 1, ~20 ns.
- `Result<int>.Map(x => x + 1).Bind(x => Result<int>.Success(x * 2))` — target: 0 extra allocs on success.
- `await MapAsync(async x => x)` — target: `ValueTask` fast-path, 0 allocs when sync-completed.

Any regression against these baselines is a `hot-path-optimizer` REJECT.

---

## 7. Integration Blueprint

The Result module is only useful if every layer speaks the same vocabulary. Below is the concrete wiring.

### 7.1 Application pipeline — MediatR behaviors

```csharp
public sealed class ValidationBehavior<TRequest, TResponse>
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : IResult, new()
{
    private readonly IEnumerable<IValidator<TRequest>> _validators;
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        if (!_validators.Any()) return await next();

        var ctx = new ValidationContext<TRequest>(request);
        var results = await Task.WhenAll(_validators.Select(v => v.ValidateAsync(ctx, ct)));
        var failures = results.SelectMany(r => r.Errors).Where(f => f is not null).ToArray();
        if (failures.Length == 0) return await next();

        var errors = failures.Select(f => f.ToDsrError()).ToImmutableArray();
        return (TResponse)(object)Result.Invalid(errors);   // constrained via generic factory in real code
    }
}
```

```csharp
public sealed class ExceptionHandlingBehavior<TRequest, TResponse>
    : IPipelineBehavior<TRequest, TResponse>
    where TResponse : IResult
{
    private readonly IErrorPolicy _policy;
    public async Task<TResponse> Handle(TRequest r, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        try { return await next(); }
        catch (OperationCanceledException) { throw; }       // cancellation is NOT a Result
        catch (Exception ex)
        {
            var error = _policy.Classify(ex);               // → Error(Category=Critical|Unavailable|Conflict|…)
            Activity.Current?.RecordException(ex);
            Activity.Current?.SetStatus(ActivityStatusCode.Error, error.Message);
            return ResultFactory.FailureOf<TResponse>(error);
        }
    }
}
```

```csharp
public sealed class TransactionBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>
    where TResponse : IResult
{
    private readonly IUnitOfWork _uow;
    public async Task<TResponse> Handle(TRequest r, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        await using var tx = await _uow.BeginAsync(ct);
        var response = await next();
        if (response.IsSuccess) await tx.CommitAsync(ct);
        else                    await tx.RollbackAsync(ct);
        return response;
    }
}
```

Note: `TransactionBehavior` must roll back on `IsFailure` — a non-exception failure still invalidates the write.

### 7.2 FluentValidation adapter

```csharp
// Dsr.Architecture.Application/Validation/FluentValidationAdapter.cs
internal static class FluentValidationAdapter
{
    public static Error ToDsrError(this FluentValidation.Results.ValidationFailure f) =>
        new(
            Code: NormalizeCode(f.ErrorCode),
            Message: f.ErrorMessage,
            Category: ErrorCategory.Validation,
            Severity: f.Severity switch
            {
                FluentValidation.Severity.Info    => ErrorSeverity.Info,
                FluentValidation.Severity.Warning => ErrorSeverity.Warning,
                _                                 => ErrorSeverity.Error
            },
            Identifier: f.PropertyName,
            Metadata: f.FormattedMessagePlaceholderValues?.ToImmutableDictionary());

    private static ErrorCode NormalizeCode(string? fluentCode) =>
        string.IsNullOrWhiteSpace(fluentCode)
            ? ValidationErrors.Unknown
            : new ErrorCode("dsr.validation", fluentCode.ToLowerInvariant());
}
```

### 7.3 Specification-failure mapping

```csharp
public static class SpecErrors
{
    public static readonly ErrorCode TranslationFailed  = new("dsr.spec", "translation_failed");
    public static readonly ErrorCode UnsupportedOperator = new("dsr.spec", "unsupported_operator");
}

// Inside the EF/Mongo/Dapper provider:
try { /* translate */ }
catch (InvalidOperationException ex) when (IsTranslationFailure(ex))
{
    return Result<IReadOnlyList<T>>.Failure(new Error(
        Code: SpecErrors.TranslationFailed,
        Message: $"Specification '{spec.GetType().Name}' cannot be translated.",
        Category: ErrorCategory.Integration,
        Cause: ex));
}
```

### 7.4 EF / Mongo error mapping

```csharp
public interface IErrorPolicy
{
    Error Classify(Exception ex);
    bool IsTransient(Error error);
}

public sealed class DefaultErrorPolicy : IErrorPolicy
{
    public Error Classify(Exception ex) => ex switch
    {
        DbUpdateConcurrencyException c =>
            new Error(PersistenceErrors.Concurrency, c.Message, ErrorCategory.Concurrency, Cause: c),
        DbUpdateException d when IsUniqueViolation(d) =>
            new Error(PersistenceErrors.UniqueViolation, "Unique constraint.", ErrorCategory.Conflict, Cause: d),
        SqlException s when IsTransient(s.Number) =>
            new Error(PersistenceErrors.Transient, s.Message, ErrorCategory.Unavailable, Cause: s),
        MongoConnectionException m =>
            new Error(PersistenceErrors.Transient, m.Message, ErrorCategory.Unavailable, Cause: m),
        _ =>
            new Error(PersistenceErrors.Unknown, ex.Message, ErrorCategory.Critical, Cause: ex)
    };

    public bool IsTransient(Error e) =>
        e.Category is ErrorCategory.Unavailable or ErrorCategory.Concurrency;
}
```

### 7.5 EDA / retry classifier

```csharp
public sealed class RetryClassifier
{
    private readonly IErrorPolicy _policy;
    public RetryDecision Classify(IResult result) =>
        result.Errors.Any(e => _policy.IsTransient(e))
            ? RetryDecision.RetryWithBackoff
            : RetryDecision.Deadletter;
}
```

### 7.6 Observability enrichment

```csharp
public static class ResultActivityExtensions
{
    public static void AnnotateActivity(this IResult result, Activity? activity = null)
    {
        activity ??= Activity.Current;
        if (activity is null) return;

        if (result.IsSuccess) activity.SetStatus(ActivityStatusCode.Ok);
        else
        {
            var first = result.Errors.FirstOrDefault();
            activity.SetStatus(ActivityStatusCode.Error, first?.Message);
            activity.SetTag("dsr.result.error_count", result.Errors.Count);
            if (first is not null)
            {
                activity.SetTag("dsr.error.code",     first.Code.ToString());
                activity.SetTag("dsr.error.category", first.Category.ToString());
                activity.SetTag("dsr.error.severity", first.Severity.ToString());
            }
        }
    }
}
```

A `ResultTelemetryBehavior` calls this exactly once per handler, regardless of how many Results traverse the pipeline.

### 7.7 API layer — ProblemDetails mapper

```csharp
public static class ProblemDetailsMapper
{
    public static IResult ToHttpResult(this IResult r, HttpContext ctx)
    {
        if (r.IsSuccess) return Results.Ok(r is IResult<object> g ? g.Value : null);

        var (status, title) = r.Errors.FirstOrDefault()?.Category switch
        {
            ErrorCategory.Validation     => (400, "Validation failed"),
            ErrorCategory.Unauthorized   => (401, "Unauthorized"),
            ErrorCategory.Forbidden      => (403, "Forbidden"),
            ErrorCategory.NotFound       => (404, "Not found"),
            ErrorCategory.Conflict       => (409, "Conflict"),
            ErrorCategory.Concurrency    => (412, "Concurrency conflict"),
            ErrorCategory.Unavailable    => (503, "Service unavailable"),
            _                            => (500, "Internal error"),
        };

        return Results.Problem(
            title: title,
            statusCode: status,
            extensions: new Dictionary<string, object?>
            {
                ["traceId"]    = ctx.TraceIdentifier,
                ["errors"]     = r.Errors.Select(e => new { e.Code, e.Message, e.Identifier, e.Metadata }),
            });
    }
}
```

HTTP is now the *only* layer that knows about status codes.

---

## 8. Comparative Analysis

### FluentResults

- **Has:** `Result.Ok()`, `Result.Fail()`, `Result<T>`, `IReason` hierarchy (`Success`, `Error`, derived), chainable `.WithError`, `.WithSuccess`, functional `Bind`, `Map`, `OnSuccess`, `OnFailure`.
- **Better than today's Dsr.Result:** reason hierarchy, composition, metadata on reasons, immutability, single error model.
- **Copy:** The `IReason`/`IError`/`ISuccess` interface family. The fluent chaining. The `WithMetadata` API.
- **Don't copy:** `Result` as a class; the mutable `Reasons` list via `WithError` returning the same instance. Use records/immutable arrays instead.

### OneOf

- **Has:** Discriminated unions via `OneOf<T1, T2, ...>` with `Match`, `Switch`, `TryPickT1`, source-generator variants (`[GenerateOneOf]`).
- **Better:** true sum-type ergonomics; exhaustive `Match` on up to 9 cases.
- **Copy:** the `Match(...)` exhaustiveness pattern as the primary consumption API.
- **Don't copy:** `OneOf<Success, NotFound, Validation<Error>, ...>` as the primary public contract — an open set of failure types is a versioning nightmare for a wire contract (Cardinal Rule 3). Keep the public surface closed: `Result<T>` is either success or failure-with-errors; *within* failure, categorize by `ErrorCategory`.

### LanguageExt (`Result`, `Either`, `Fin`, `Validation`)

- **Has:** a complete functional kit — `Either<L,R>`, `Fin<T>` (error-biased with `Error` type), `Validation<Fail,Succ>` (applicative, accumulates errors), Transducers, `Aff`, `Eff`.
- **Better:** monadic discipline, applicative validation, kleisli composition.
- **Copy:** `Fin<T>`'s `Error` shape (single structured type with `Code`, `Message`, `Inner`, `Data`). Copy the **applicative validation** semantics for `ValidationCollector` — accumulate errors across independent checks rather than short-circuiting on first.
- **Don't copy:** the full functional zoo. `Aff`/`Eff`/Transducers have real cognitive cost and fight .NET idioms. Ship `Map`/`Bind`/`Match`/`Ensure`/`Tap`/`Recover` and stop. A framework's Result type should be boring.

### What the Dsr refactor should uniquely preserve

- `IResult` as the non-generic pipeline seam.
- `CorrelationId` on the result.
- `ValidationCollector` fluent API (better DX than FluentResults `WithError` chain for imperative validation).
- `PagedResult<T>` specialization (FluentResults has no paging).

---

## 9. Roadmap (Phased)

All phases assume the Tier model in `CLAUDE.md §D.1`. The new surface is T3 (public). Changes coexist with the old surface for two minor versions max (`CLAUDE.md §H`).

### Phase 1 — Quick Wins (T0–T1, non-breaking)

1. Add XML doc comments marking `[Obsolete(..., error: false)]` on:
   - `implicit operator T?(Result<T>)` — "Implicit conversion to T? silently discards failure; use .GetValueOr(fallback) or .Match(...)."
   - `implicit operator Result<T>(T)` — "Implicit conversion from T is ambiguous; use Result<T>.Success(value)."
   - `IEnumerable<string> ErrorMessages` — "Use `Errors` (of type Error) instead."
   - `ErrorList` — "Replaced by IReadOnlyList<Error>."
2. Add `[GeneratedRegex]` to validation extensions (`Email`, `Matches`).
3. Replace `protected set` with `init` on `Result<T>` members (no behavioral change; compiles cleanly for inheritors that use object-initializer syntax).
4. Change `IEnumerable<Error>` → `IReadOnlyList<Error>` on `IResult` and concrete types. Additive-compatible for consumers; caught by ApiCompat only if an assembly had declared an `IEnumerable<Error>`-typed field.
5. Add `IReadOnlyList<Error>` snapshot guarantee in factories (`errors.ToImmutableArray()`).
6. Ship non-breaking extensions: `result.Match(...)`, `result.Map(...)`, `result.Bind(...)`, `result.Tap(...)`, `result.Ensure(...)` as extension methods on current `Result<T>`.
7. Ship `ResultActivityExtensions.AnnotateActivity(...)` and a `ResultTelemetryBehavior`.

### Phase 2 — Structural Improvements (T3, coordinated break at next major)

1. Introduce `Error` v2 as a sealed `record` with `ErrorCode`, `ErrorCategory`, `Exception? Cause`, `ImmutableDictionary Metadata`.
2. Introduce `ErrorCategory`. Provide a conversion from old `ErrorType` + `ResultStatus` for one minor version.
3. Ship `IErrorPolicy` + `DefaultErrorPolicy` in `Dsr.Architecture.Application` with EF, Mongo, Dapper mappings in each provider package.
4. Rewrite `ValidationBehavior`, `ExceptionHandlingBehavior`, `TransactionBehavior` to produce/consume `IResult` (not throw).
5. Ship `FluentValidationAdapter` and restore behavior lost in the deleted `FluentValidationResultExtension.cs`.
6. Publish `ProblemDetailsMapper` in a new `Dsr.Architecture.Api` package (if one exists; otherwise in an adapter package).
7. `ValidationCollector.ToResult<T>(Func<T>)` overload for applicative validation.
8. Error catalog (`Dsr.Architecture.Result.Errors.*`) with stable `ErrorCode` constants. Document stability guarantee.

### Phase 3 — Advanced Capabilities (T2–T3)

1. `readonly struct Result<T>` migration. Requires `ApiCompat` review and a coordinated major bump across downstream consumers. Keep `class Result<T>` as a deprecated shim for one release.
2. Source-generated JSON contracts (`JsonSerializerContext`) for AOT compatibility.
3. Applicative `Combine` / `Traverse` / `Zip` with accumulator semantics.
4. `Result<T>.CorrelationId` auto-enriched from `IActivityContextAccessor` at behavior seam.
5. Kleisli composition helpers for EDA consumer pipelines: `Result<T>.FlatMapAsync(...)` that round-trips through retry classifier.
6. Shadow/canary-aware result splitting — a `ShadowResult<T>` that carries both primary and shadow outcomes and a diff for dashboarding.
7. AOT- and trim-safe verification with `PublishAot=true` smoke test project.

---

## 10. Code Proposals

### 10.1 Minimal replacement surface (Phase 2 landing shape)

```csharp
// Result/ResultState.cs
public enum ResultState { Success, Failure }

// Result/ErrorCategory.cs
public enum ErrorCategory
{
    Validation, BusinessRule, Conflict, NotFound, Unauthorized,
    Forbidden, Concurrency, Unavailable, Integration, Critical
}

// Result/ErrorCode.cs
public readonly record struct ErrorCode(string Namespace, string Key)
{
    public override string ToString() => $"{Namespace}.{Key}";
}

// Result/Error.cs
public sealed record Error(
    ErrorCode Code,
    string Message,
    ErrorCategory Category = ErrorCategory.Validation,
    ErrorSeverity Severity = ErrorSeverity.Error,
    string? Identifier = null,
    ImmutableDictionary<string, object?>? Metadata = null,
    [property: JsonIgnore] Exception? Cause = null);

// Result/IResult.cs
public interface IResult
{
    ResultState State { get; }
    IReadOnlyList<Error> Errors { get; }
    string? CorrelationId { get; }
    bool IsSuccess => State == ResultState.Success;
    bool IsFailure => State == ResultState.Failure;
}

public interface IResult<out T> : IResult { T? Value { get; } }

// Result/Result.cs
public readonly struct Result : IResult
{
    public ResultState State { get; }
    public IReadOnlyList<Error> Errors { get; }
    public string? CorrelationId { get; }

    private Result(ResultState s, IReadOnlyList<Error> e, string? cid)
        { State = s; Errors = e; CorrelationId = cid; }

    public static Result Success(string? correlationId = null)
        => new(ResultState.Success, Array.Empty<Error>(), correlationId);

    public static Result Failure(Error error, string? correlationId = null)
        => new(ResultState.Failure, ImmutableArray.Create(error), correlationId);

    public static Result Failure(IEnumerable<Error> errors, string? correlationId = null)
        => new(ResultState.Failure, errors.ToImmutableArray(), correlationId);

    public static Result Invalid(IEnumerable<Error> errors, string? cid = null) => Failure(errors, cid);
    public static Result NotFound(string? resource = null, string? cid = null) =>
        Failure(new Error(CoreErrors.NotFound, resource ?? "Resource not found", ErrorCategory.NotFound), cid);
}

// Result/Result{T}.cs
public readonly struct Result<T> : IResult<T>
{
    public ResultState State { get; }
    public T? Value { get; }
    public IReadOnlyList<Error> Errors { get; }
    public string? CorrelationId { get; }

    private Result(ResultState s, T? v, IReadOnlyList<Error> e, string? cid)
        { State = s; Value = v; Errors = e; CorrelationId = cid; }

    public static Result<T> Success(T value, string? cid = null)
        => new(ResultState.Success, value, Array.Empty<Error>(), cid);

    public static Result<T> Failure(Error error, string? cid = null)
        => new(ResultState.Failure, default, ImmutableArray.Create(error), cid);

    public static Result<T> Failure(IEnumerable<Error> errors, string? cid = null)
        => new(ResultState.Failure, default, errors.ToImmutableArray(), cid);

    public Result<TNext> Map<TNext>(Func<T, TNext> f) =>
        IsSuccess ? Result<TNext>.Success(f(Value!), CorrelationId)
                  : Result<TNext>.Failure(Errors, CorrelationId);

    public Result<TNext> Bind<TNext>(Func<T, Result<TNext>> f) =>
        IsSuccess ? f(Value!) : Result<TNext>.Failure(Errors, CorrelationId);

    public Result<T> Ensure(Func<T, bool> predicate, Error onFalse) =>
        IsSuccess && !predicate(Value!) ? Failure(onFalse, CorrelationId) : this;

    public Result<T> Tap(Action<T> onSuccess)
    { if (IsSuccess) onSuccess(Value!); return this; }

    public TReturn Match<TReturn>(
        Func<T, TReturn> onSuccess,
        Func<IReadOnlyList<Error>, TReturn> onFailure) =>
        IsSuccess ? onSuccess(Value!) : onFailure(Errors);

    public bool IsSuccess => State == ResultState.Success;
    public bool IsFailure => State == ResultState.Failure;
}
```

### 10.2 Before / after

**Before (today):**

```csharp
public async Task<Result<OrderDto>> Handle(PlaceOrderCommand cmd, CancellationToken ct)
{
    if (cmd.CustomerId == Guid.Empty) return Result<OrderDto>.Invalid(new Error { Code = "empty_guid", Message = "Customer required." });
    var customer = await _customers.GetAsync(cmd.CustomerId, ct);
    if (customer is null) return Result<OrderDto>.NotFound("Customer not found.");
    var order = Order.Create(cmd.CustomerId, cmd.Items);
    if (order is null) return Result<OrderDto>.Error("Could not create order.");
    await _orders.AddAsync(order, ct);
    try { await _uow.SaveChangesAsync(ct); }
    catch (DbUpdateConcurrencyException) { return Result<OrderDto>.Conflict("Concurrency failure"); }
    return Result<OrderDto>.Success(order.ToDto(), "Created.");
}
```

**After (Phase 2):**

```csharp
public async Task<Result<OrderDto>> Handle(PlaceOrderCommand cmd, CancellationToken ct) =>
    await ValidateAsync(cmd)
        .BindAsync(v => _customers.GetAsync(v.CustomerId, ct))
        .EnsureAsync(c => c is not null, CustomerErrors.NotFound)
        .MapAsync(c => Order.Create(c!.Id, cmd.Items))
        .BindAsync(order => _orders.AddAsync(order, ct).Map(_ => order))
        .MapAsync(order => order.ToDto())
        .TapError(errors => _log.LogWarning("PlaceOrder failed: {@Errors}", errors));
```

Transaction, exception mapping, validation short-circuit, correlation enrichment, and telemetry are handled by pipeline behaviors — the handler expresses the *happy path* with explicit short-circuiting on failure.

### 10.3 Suggested extension methods

```csharp
public static class ResultAsyncExtensions
{
    public static async Task<Result<TNext>> BindAsync<T, TNext>(
        this Task<Result<T>> task, Func<T, Task<Result<TNext>>> f)
    {
        var r = await task.ConfigureAwait(false);
        return r.IsSuccess ? await f(r.Value!).ConfigureAwait(false)
                           : Result<TNext>.Failure(r.Errors, r.CorrelationId);
    }

    public static async Task<Result<TNext>> MapAsync<T, TNext>(
        this Task<Result<T>> task, Func<T, TNext> f)
    {
        var r = await task.ConfigureAwait(false);
        return r.IsSuccess ? Result<TNext>.Success(f(r.Value!), r.CorrelationId)
                           : Result<TNext>.Failure(r.Errors, r.CorrelationId);
    }

    public static async Task<Result<T>> TapError<T>(
        this Task<Result<T>> task, Action<IReadOnlyList<Error>> onFailure)
    {
        var r = await task.ConfigureAwait(false);
        if (r.IsFailure) onFailure(r.Errors);
        return r;
    }
}
```

### 10.4 Anti-patterns to enforce via analyzer

Ship a Roslyn analyzer (or `BannedApiAnalyzers`) rejecting:

1. `result.Value` access without an `IsSuccess` guard or `Match`.
2. `implicit` conversions of `Result<T>` — already removed, analyzer covers downstream regression.
3. Throwing `Exception` from a method whose return type is `Result<T>` (excluding `OperationCanceledException`).
4. Constructing `Error` with a string literal `Code` (force catalog constants).
5. Referencing `ResultStatus` outside the API-mapper assembly.

---

## 11. Closing Judgment

The current `Dsr.Architecture.Result` is a **v0.5 proof-of-concept dressed as v1.0.0** (per the `.csproj`). It articulates the *intent* of a Result pattern but ships none of the load-bearing capabilities that make the pattern worth adopting over exceptions. Worse, its HTTP-coupled enum, dual error shapes, and implicit conversions *actively erode* architectural boundaries the rest of the framework works hard to maintain.

The fix is not cosmetic. It is a **T3 redesign** (per `CLAUDE.md §B`) with coordinated deprecation, a real functional surface, a single error model, and first-class integrations into MediatR, EF/Mongo, EDA, and OpenTelemetry. Phase 1 can land in a patch with additive extensions and obsolete markers; Phase 2 lands at the next minor bump; Phase 3 requires a major.

Until Phases 1–2 land, this module should be treated as **known debt** and added to `ARCHITECTURE_BACKLOG.md` alongside the EF leak, Mongo `SaveChanges` semantic mismatch, and analytics API consolidation. Do not build new consumer features on top of the current surface — they will need to be rewritten.

**One-line verdict:** rewrite it, don't refine it.
