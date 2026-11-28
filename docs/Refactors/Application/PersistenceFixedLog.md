# Persistence Layer — V1 Result Hard Cut Execution Log

**Date:** 2026-04-20
**Branch:** ClaudeRefactor
**Scope:** Eliminate all V1 `Result` / `Result<T>` / `ResultStatus` / `ErrorList` /
`new Error()` usage from the persistence layer. Replace with V2 `Outcome<T>` /
`Outcome` / catalog-backed `Error` records.

Mode: HARD CUT. No obsolete attributes, legacy adapters, dual pipelines, or
compatibility shims.

---

## 0. Constitutional override acknowledgment

The prompt overrides Cardinal Rules C.3 (public surface as wire protocol) and
C.5 (deprecation pipeline). Rationale: framework is pre-production, V2 Outcome
is already canonical. No downstream consumers; no ApiCompat diff to enforce.

---

## 1. Target inventory

| Project | Files modified |
|---|---|
| Persistence.Abstractions | IReadRepository.cs, IWriteRepository.cs, IEventSourcedRepository.cs |
| Persistence.EntityFramework | EFRepository.cs, ReadEFRepository.cs, WriteEFRepository.cs, Observability/TranslationGuard.cs |
| Persistence.Mongo | Repositories/MongoReadRepository.cs, Repositories/MongoWriteRepository.cs, Outbox/IOutboxRepository.cs, Outbox/MongoOutboxRepository.cs, Outbox/OutboxDispatcher.cs |
| Persistence.Dapper | DapperRepository.cs, DapperReadRepository.cs, DapperWriteRepository.cs |

Already-V2 translators reused: `EfErrorTranslator`, `MongoErrorTranslator`, `DapperErrorTranslator`.

---

## 2. Per-file changes

### FILE: src/Dsr.Architecture.Persistence.Abstractions/IReadRepository.cs

TYPE: UPDATE

- `using Dsr.Architecture.Result;` → `using Dsr.Architecture.Result.V2;`
- All `Task<Result<T>>` → `Task<Outcome<T>>`.

### FILE: src/Dsr.Architecture.Persistence.Abstractions/IWriteRepository.cs

TYPE: UPDATE

- `using Dsr.Architecture.Result;` → `using Dsr.Architecture.Result.V2;`
- `Task<Result<TAggregate>>` → `Task<Outcome<TAggregate>>`.
- `Task<Result.Result>` (non-generic) → `Task<Outcome>`.

### FILE: src/Dsr.Architecture.Persistence.Abstractions/IEventSourcedRepository.cs

TYPE: UPDATE

- `Task<Result<T>>` → `Task<Outcome<T>>`.
- `Task<Result.Result>` → `Task<Outcome>`.

### FILE: src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/EFRepository.cs

TYPE: UPDATE

- Public composite facade switched to `Outcome<T>` / `Outcome` surface.
- Delegates unchanged; only return types rewritten.

### FILE: src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/ReadEFRepository.cs

TYPE: UPDATE

- Removed the `this.Try(...).Catch(...).Apply()` TryCatch chain.
- Replaced with explicit `try / catch (OperationCanceledException) / catch (Exception ex)`.
- Exceptions translated by `EfErrorTranslator.Translate(ex)`.
- `GetAsync` / `GetByIdAsync` now return `Outcome<T>.Failure(Error(ResourceNotFound, NotFound, ...))` on absent rows instead of an empty-value success.

### FILE: src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/WriteEFRepository.cs

TYPE: UPDATE

- Same pattern as read: explicit try/catch + `EfErrorTranslator`.
- Null / missing argument cases emit `Outcome<T>.Failure(Error(ValidationFailed, Validation, ...))`.
- `UpdateAsync` missing row → `Error(ResourceNotFound, NotFound, ...)`.
- Removed `Dsr.Architecture.Result.Validation` import.

### FILE: src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/Observability/TranslationGuard.cs

TYPE: UPDATE

- Signature changed from `Task<Result<T>>` to `Task<Outcome<T>>`.
- Translation failure now returns `Outcome<T>.Failure(Error(SpecTranslationFailed, Critical, ...))`
  instead of rethrowing. Caller control flow is now Outcome-based — no hidden throw.

### FILE: src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Repositories/MongoReadRepository.cs

TYPE: UPDATE

- TryCatch removed; replaced with explicit try/catch.
- `MongoErrorTranslator.Translate(ex)` for all exception paths.
- `GetAsync` / `GetByIdAsync` now return `NotFound` on missing documents.
- `GetScalarAsync` non-analytics path → `ValidationFailed` outcome (previously swallowed into an error-string `Result`).
- Comments referencing "BUG-XX FIX" were kept only where behaviorally relevant; commentary boilerplate collapsed.

### FILE: src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Repositories/MongoWriteRepository.cs

TYPE: UPDATE

- Same pattern as read. `MongoErrorTranslator` is authoritative for translations (including `ConcurrencyConflictException`).
- Concurrency conflict in `UpdateAsync` now returns `Outcome<TAggregate>.Failure(Error(PersistenceConcurrency, Concurrency, ...))` directly; no `ExceptionDispatchInfo` rethrow — control flow is fully via Outcome.
- Null aggregate → `Outcome<T>.Failure(Error(ValidationFailed, Validation, ...))`.
- Removed: `Dsr.Architecture.Utilities.TryCatch`, `System.Runtime.ExceptionServices`.

### FILE: src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Outbox/IOutboxRepository.cs

TYPE: UPDATE

- `Task<Result<T>>` → `Task<Outcome<T>>`.
- `Task<Result.Result>` → `Task<Outcome>`.

### FILE: src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Outbox/MongoOutboxRepository.cs

TYPE: UPDATE

- TryCatch removed. `MongoErrorTranslator.Translate(ex)` for all failures.
- "Not found" terminal paths for `MarkCompletedAsync`, `MarkFailedAsync`, `MarkDeadLetterAsync` now return `Error(ResourceNotFound, NotFound, ...)`.

### FILE: src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Outbox/OutboxDispatcher.cs

TYPE: UPDATE

- `IOutboxMessageHandler.HandleAsync` returns `Task<Outcome>`.
- `result.ErrorMessages` → `handlerOutcome.Errors.Select(e => e.Message)`.
- `result.IsSuccess / result.Value` access paths preserved (same shape on Outcome).

### FILE: src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperRepository.cs

TYPE: UPDATE

- Facade return types switched to `Outcome<T>` / `Outcome`.

### FILE: src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperReadRepository.cs

TYPE: UPDATE

- TryCatch removed; explicit try/catch + `DapperErrorTranslator.Translate(ex)`.
- Non-analytics-spec cases (`ListDynamicAsync`, `GetScalarAsync`, `CountAsync`) → `Error(ValidationFailed, Validation, ...)` (previously threw `InvalidOperationException`).
- `GetAsync` / `GetByIdAsync` missing rows → `Error(ResourceNotFound, NotFound, ...)`.

### FILE: src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperWriteRepository.cs

TYPE: UPDATE

- Null / empty argument validation → `Error(ValidationFailed, Validation, ...)`.
- Exceptions routed through `DapperErrorTranslator`.
- `AddRangeAsync` fail-fast: on the first failure the whole range outcome is the failure (previously silently skipped failed items).
- `RemoveByIdAsync` zero rows → `Error(ResourceNotFound, NotFound, ...)`.
- Removed: `Dsr.Architecture.Utilities.TryCatch`, `Dsr.Architecture.Result.Validation`, `Dsr.Architecture.Domain` unused.

---

## 3. Error construction conventions (enforced)

- All `Error` values use one of:
  `ErrorCatalog.PersistenceConcurrency`, `ErrorCatalog.PersistenceUniqueViolation`,
  `ErrorCatalog.PersistenceTransient`, `ErrorCatalog.PersistenceUnknown`,
  `ErrorCatalog.ResourceNotFound`, `ErrorCatalog.ValidationFailed`,
  `ErrorCatalog.SpecTranslationFailed`.
- No `new ErrorCode("dsr.*", ...)` is constructed outside the catalog.
- No `new Error()` object-initializer form exists in the persistence layer.
- `OperationCanceledException` is rethrown from every catch — cancellation is never a translated outcome.

---

## 4. Validation

```
grep -nE 'Result<|ResultStatus|new Error\(\)|ErrorMessages|\bErrorList\b' \
  src/Dsr.Architecture.Persistence.Abstractions/**/*.cs \
  src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/**/*.cs \
  src/Dsr.Architecture.Infrastructure.Persistence.Mongo/**/*.cs \
  src/Dsr.Architecture.Infrastructure.Persistence.Dapper/**/*.cs
→ 0 matches

grep -nE 'using Dsr\.Architecture\.Result;|Dsr\.Architecture\.Result\.Result|Dsr\.Architecture\.Result\.Validation' \
  src/Dsr.Architecture.Persistence.Abstractions/**/*.cs \
  src/Dsr.Architecture.Infrastructure.Persistence.*/**/*.cs
→ 0 matches

grep -nE 'LegacyResultAdapter|Utilities\.TryCatch' \
  src/Dsr.Architecture.Infrastructure.Persistence.*/**/*.cs
→ 0 matches
```

Final assertions:

| Check | Result |
|---|---|
| 0 occurrences of `Result<` in persistence layer | PASS |
| 0 occurrences of `ResultStatus` | PASS |
| 0 occurrences of `new Error()` | PASS |
| All repository methods return `Outcome<T>` or `Outcome` | PASS |
| No V1 bridges (`LegacyResultAdapter`) | PASS |
| All errors catalog-backed | PASS |

---

## 5. Downstream impact (not in scope, flagged for follow-up)

The persistence hard cut changes the public interface shape of
`IReadRepository`, `IWriteRepository`, `IEventSourcedRepository`, and
`IOutboxRepository`. Downstream projects that consume these interfaces will
fail to build until also migrated:

- Application behaviors (Transaction/DomainEventDispatch) referencing repo outputs.
- Test projects in `tests/` that assert on `Result<T>` / `Result.Result`.
- Any API controllers that unwrap repository outputs directly.

These are out of scope per the prompt ("persistence layer only"). Build
failures in those projects are expected and are the next refactor target.
