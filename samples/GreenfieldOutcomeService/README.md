# GreenfieldOutcomeService

**RESULT-2026-Q2 Phase 1 — throwaway greenfield sample.**
Plan §Phase 1.3 step 11; deleted before Phase 3 per §Phase 3.3.

Proves that every V2 foundation piece shipped in Phase 1 composes
end-to-end under `UseV2Outcome=true`:

- V2 command hierarchy (`IUseCaseV2` / `IQueryV2`).
- V2 use-case pipeline (`ValidationBehaviorV2` → `AuthorizationBehaviorV2`
  → `LoggingBehaviorV2` → `MetricsBehaviorV2` → `ExceptionHandlingBehaviorV2`
  → `IdempotencyBehaviorV2` → `TransactionBehaviorV2` →
  `DomainEventDispatchBehaviorV2`).
- Observability seam (`OutcomeMetrics.Record` + `OutcomeTelemetry.Annotate`).
- Edge adapters (`Outcome*.ToHttpResult()` + `OutcomeProblemDetailsMapper`).
- Reference `OutcomeIdempotencyStore` (in-memory) wired as
  `IIdempotencyStoreV2`.

## Run

```bash
dotnet run --project samples/GreenfieldOutcomeService
```

## Endpoints

| Method | Path              | Success         | Failure path                                    |
|--------|-------------------|-----------------|-------------------------------------------------|
| GET    | `/orders/{id}`    | 200 + OrderDto  | `id=missing` → 404 `dsr.resource.not_found`; `id=""` → 400 validation; `id=boom` → 500 `dsr.critical.unknown` (via `DefaultErrorPolicyV2`) |

## Sample calls

```bash
# Success
curl -i localhost:5000/orders/abc-123
# → 200 OK; { "orderId":"abc-123", ... }

# NotFound (catalog-backed failure)
curl -i localhost:5000/orders/missing
# → 404 Not Found; application/problem+json
# → extensions: { "code":"dsr.resource.not_found", "category":"NotFound" }

# Validation failure (empty path segment -> route-level 404; use bad query instead)
curl -i --data-urlencode "id=" localhost:5000/orders/
# → 400; ValidationProblemDetails grouped by property

# Exception path
curl -i localhost:5000/orders/boom
# → 500; extensions: { "code":"dsr.critical.unknown", "category":"Critical" }
```

## Flag control

`appsettings.json → Application:Pipeline:UseV2Outcome = true` activates
the V2 behavior chain. Setting it to `false` keeps the V2 endpoint wired
but V2 behaviors are not registered — command-path `ICommandV2` handlers
would short-circuit without the pipeline. Default for the framework is
`false`; this sample deliberately flips it `true`.

## What it does NOT prove

- Testcontainers-backed provider translators (covered by
  `tests/Dsr.Architecture.Persistence.Conformance.Tests` and per-provider
  integration suites).
- Real EDA inbound consumer path (covered by
  `MediatorConsumerDispatcherV2` + `tests/Dsr.Architecture.Eda.Tests`).

## Lifecycle

| Phase | State |
|-------|-------|
| Phase 1 | Shipped — 2026-04-20 |
| Phase 2 | Kept until flag flips to `true` by default, then retired |
| Phase 3 | **Deleted** (plan §Phase 3.3) |
