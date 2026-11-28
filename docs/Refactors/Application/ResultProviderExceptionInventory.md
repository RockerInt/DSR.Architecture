# Provider Exception Inventory (Phase 0)

RESULT-2026-Q2 — Infrastructure Engineer deliverable.
Captures the current exception flow from each persistence provider through
`ExceptionHandlingBehavior`. Phase 1 maps these to `(ErrorCode, ErrorCategory)`
via `EfErrorTranslator`, `MongoErrorTranslator`, `DapperErrorTranslator`.

## Entity Framework Core

| Raised by                                 | Current propagation                                 | Phase 1 mapping                         |
|-------------------------------------------|-----------------------------------------------------|-----------------------------------------|
| `DbUpdateConcurrencyException`            | → `ConcurrencyConflictException` (repo wrapper)     | `dsr.persistence.concurrency` / `Concurrency` |
| `DbUpdateException` (unique-index)        | → `ConcurrencyConflictException` or `UniqueViolationException` (where wrapped) | `dsr.persistence.unique_violation` / `Conflict` |
| `SqlException` number ∈ {-2, 1205, 49920} | Uncaught, reaches `ExceptionHandlingBehavior`       | `dsr.persistence.transient` / `Unavailable` |
| Other `SqlException`                      | Uncaught                                            | `dsr.persistence.unknown` / `Critical`  |
| `OperationCanceledException` on token     | Rethrown by `TransactionBehavior`                   | Do not map — propagate                  |

## MongoDB

| Raised by                                 | Current propagation                                 | Phase 1 mapping                         |
|-------------------------------------------|-----------------------------------------------------|-----------------------------------------|
| `MongoWriteException` (E11000 duplicate)  | → `ConcurrencyConflictException`                    | `dsr.persistence.unique_violation` / `Conflict` |
| `MongoCommandException` (Interrupted)     | Uncaught                                            | `dsr.persistence.transient` / `Unavailable` |
| `MongoConnectionException`                | Uncaught                                            | `dsr.persistence.transient` / `Unavailable` |
| `MongoExecutionTimeoutException`          | Uncaught                                            | `dsr.persistence.transient` / `Unavailable` |
| Replica-set step-down                     | Typically surfaces as `MongoConnectionException`    | `dsr.persistence.transient` / `Unavailable` |

## Dapper

| Raised by                                 | Current propagation                                 | Phase 1 mapping                         |
|-------------------------------------------|-----------------------------------------------------|-----------------------------------------|
| `SqlException` (see EF row)               | Uncaught in current provider                        | Same mapping as EF                      |
| `DbException` from other providers        | Uncaught                                            | `dsr.persistence.unknown` / `Critical`  |
| Custom `DapperSpecificationException`     | Rethrown                                            | `dsr.spec.translation_failed` / `Integration` |

## Observations for Phase 1

1. Only EF currently wraps concurrency into a framework-level type. Mongo
   and Dapper use the provider's own exception — Phase 1 translators must
   normalize this so retry classifiers do not need provider-specific logic.
2. Transient classification today is implicit (retry middleware's regex).
   Phase 1 moves this into the translator output so `IConsumerRetryPolicy`
   decides solely on `Error.Category`.
3. No provider currently swallows exceptions before they reach
   `ExceptionHandlingBehavior`. Safe to refactor in Phase 1 without
   surprise regressions.
