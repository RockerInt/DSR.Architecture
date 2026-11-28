# ResultMigrationPlaybook

RESULT-2026-Q2 Phase 2 — consumer migration guide.

## 1. Mechanical rewrites

### 1.1 Response type

Before:
```csharp
public sealed record CreateOrder(string CustomerId, int Quantity)
    : ICommand<Result<string>>, IIdempotentCommand
{
    public string IdempotencyKey => $"create-order:{CustomerId}:{Quantity}";
}

public sealed class CreateOrderHandler : IRequestHandler<CreateOrder, Result<string>>
{
    public Task<Result<string>> Handle(CreateOrder c, CancellationToken ct)
    {
        if (c.Quantity <= 0)
            return Task.FromResult(Result<string>.Invalid(new Error { Code = "qty", Message = "must be > 0" }));
        if (c.CustomerId == "banned")
            return Task.FromResult(Result<string>.Forbidden("customer blocked"));
        return Task.FromResult(Result<string>.Success("order-42"));
    }
}
```

After:
```csharp
public sealed record CreateOrder(string CustomerId, int Quantity)
    : ICommandV2<Outcome<string>>, IIdempotentCommandV2
{
    public string IdempotencyKey => $"create-order:{CustomerId}:{Quantity}";
}

public sealed class CreateOrderHandler : IRequestHandler<CreateOrder, Outcome<string>>
{
    public Task<Outcome<string>> Handle(CreateOrder c, CancellationToken ct)
    {
        if (c.Quantity <= 0)
            return Task.FromResult(Outcome<string>.Failure(new Error(
                new ErrorCode("acme.orders", "invalid_quantity"),
                ErrorCategory.Validation,
                "Quantity: must be > 0")));
        if (c.CustomerId == "banned")
            return Task.FromResult(Outcome<string>.Failure(new Error(
                new ErrorCode("acme.orders", "customer_blocked"),
                ErrorCategory.Forbidden,
                "customer blocked")));
        return Task.FromResult(Outcome<string>.Success("order-42"));
    }
}
```

### 1.2 Implicit conversions

| Before | After |
|---|---|
| `Result<Order> r = order;` | `var r = Outcome<Order>.Success(order);` |
| `Order? o = r;` | `Order o = r.GetValueOrThrow();` or `r.Value` (nullable) |

### 1.3 Factory rewrites

| V1 | V2 |
|---|---|
| `Result<T>.Success(v)` | `Outcome<T>.Success(v)` |
| `Result<T>.Error("msg")` | `Outcome<T>.Failure(Error.From(consumerCode, ErrorCategory.BusinessRule, "msg"))` |
| `Result<T>.Invalid(e)` | `Outcome<T>.Failure(new Error(consumerCode, ErrorCategory.Validation, e.Message))` |
| `Result<T>.NotFound(...)` | `Outcome<T>.Failure(new Error(consumerCode, ErrorCategory.NotFound, "..."))` |
| `Result<T>.Forbidden(...)` | `Outcome<T>.Failure(new Error(consumerCode, ErrorCategory.Forbidden, "..."))` |
| `Result<T>.Unauthorized(...)` | `Outcome<T>.Failure(new Error(consumerCode, ErrorCategory.Unauthorized, "..."))` |
| `Result<T>.Conflict(...)` | `Outcome<T>.Failure(new Error(consumerCode, ErrorCategory.Conflict, "..."))` |
| `Result<T>.CriticalError(...)` | `Outcome<T>.Failure(new Error(consumerCode, ErrorCategory.Critical, "..."))` |
| `Result<T>.Unavailable(...)` | `Outcome<T>.Failure(new Error(consumerCode, ErrorCategory.Unavailable, "..."))` |

`consumerCode` MUST be in the consumer's own namespace (not `dsr.*`) —
enforced by `DSR_RES_001` at error severity.

### 1.4 ErrorMessages

| Before | After |
|---|---|
| `r.ErrorMessages` | `r.Errors.Select(e => e.Message)` |
| `ErrorList` | `IReadOnlyList<Error>` |

### 1.5 HTTP mapping

Before (controller):
```csharp
var r = await mediator.Send(cmd);
return r.Status switch
{
    ResultStatus.Ok        => Ok(r.Value),
    ResultStatus.NotFound  => NotFound(),
    ResultStatus.Forbidden => Forbid(),
    _                      => Problem(string.Join("; ", r.ErrorMessages)),
};
```

After (controller):
```csharp
var outcome = await mediator.Send(cmd);
return outcome.ToActionResult();
```

After (minimal API):
```csharp
var outcome = await mediator.Send(cmd);
return outcome.ToHttpResult();
```

## 2. Analyzer-guided migration

Build with:

```bash
dotnet build -p:TreatWarningsAsErrors=true
```

Expected during migration:

| Diagnostic | Source | Fix |
|---|---|---|
| `DSR_RES_OBS_01..08` (CS0618) | V1 implicit conversion, `ErrorMessages`, `ErrorList`, HTTP-flavored `ResultStatus` | Rewrite per §1.1–1.3 |
| `DSR_RES_OBS_10..17` (CS0618) | V1 behavior registration on UseV2Outcome=false | Remove if no V1 consumers remain |
| `DSR_RES_001` (error) | `new ErrorCode("dsr.*", ...)` in a consumer assembly | Use your own namespace |
| `DSR_RES_002` (error) | `new Error(string, ...)` | Supply `ErrorCode` |
| `DSR_RES_003` (warning → error in CI) | New V1 construction inside framework-internal code | Return `Outcome<T>` directly |
| `DSR_DOM_001` (warning) | New `throw new DomainException(...)` | Accumulate via `ValidationCollectorV2` and return `Outcome.Failure(...)` |

## 3. Per-module migration order (plan §Phase 2.3)

Inner first:

1. **Domain** — aggregates use `ValidationCollectorV2`; `DomainException` reserved for unexpected failures only.
2. **Persistence.Abstractions** — V2 overloads become canonical.
3. **Persistence providers** — EF / Mongo / Dapper; V1 overloads delegate to V2 + `LegacyResultAdapter.ToLegacyResult`.
4. **Specifications** — evaluator surfaces `Outcome<IReadOnlyList<T>>`; translation failures → `dsr.spec.translation_failed / Integration`.
5. **Application behaviors** — already default to V2 in Phase 2 DI.
6. **EDA** — `MediatorConsumerDispatcherV2` bound by default.
7. **API** — consumer samples / docs use `Outcome*.ToHttpResult()`.

Each module ships as a separate PR; `ApiCompat` enforced on every merge;
`DualStackEquivalenceTests` (added per plan §Phase 2.4) asserts V1/V2
parity on the scenario baseline.

## 4. Single bridge

`Dsr.Architecture.Result.V2.Adapters.LegacyResultAdapter` is the only
permitted V1↔V2 bridge. New direct cross-usage outside this type is
rejected by `DSR_RES_003`.

## 5. Rollback

- Consumers: set `Application:Pipeline:UseV2Outcome=false` in config and
  keep V1 surface. V1 behaviors (marked `[Obsolete]`) still register in
  that path until Phase 3 deletion.
- Framework maintainers: revert the PR; V1 pipeline unchanged.
