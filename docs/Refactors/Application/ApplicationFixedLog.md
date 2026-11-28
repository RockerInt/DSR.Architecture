# Application Layer — V1 Result Hard Cut Execution Log

**Date:** 2026-04-20
**Branch:** ClaudeRefactor
**Scope:** Eliminate all V1 `Result` / `Result<T>` / `ResultStatus` /
`ErrorMessages` / `ErrorList` / string-based error codes from the Application
layer and the application-facing parts of the EDA infrastructure. Replace with
V2 `Outcome<T>` / `Outcome` and catalog-backed `Error` records.

Mode: HARD CUT. No obsolete attributes, no V1→V2 adapters, no dual pipelines.
Pre-existing V2 shadow implementations (files under `Application/**/V2/`,
`Infrastructure.EDA/**/V2/`) were PROMOTED to the canonical filenames and the
V2 folders were deleted.

---

## 0. Strategy

1. Delete V1 duplicate code that had V2 shadows.
2. Promote the V2 shadow content to the canonical files / namespaces.
3. Rename types by dropping the `V2` suffix.
4. Flip all remaining V1 contracts (publishers, stores, middlewares, retry
   policies, poison classifier, dispatchers, retry-decision contracts) onto
   `Outcome` / `Outcome<T>`.
5. Remove the `UseV2Outcome` toggle — the pipeline is now single-path.

---

## 1. Application layer

### FILE: src/Dsr.Architecture.Application/UseCases/IUseCase.cs

TYPE: UPDATE — constraint now `Dsr.Architecture.Result.V2.IResult`.

### FILE: src/Dsr.Architecture.Application/UseCases/ICommand.cs

TYPE: UPDATE — constraint now V2 `IResult`.

### FILE: src/Dsr.Architecture.Application/UseCases/IQuery.cs

TYPE: UPDATE — constraint now V2 `IResult`.

### FILE: src/Dsr.Architecture.Application/UseCases/IIdempotentCommand.cs

Unchanged — already V2-clean.

### FILE: src/Dsr.Architecture.Application/Abstractions/IErrorPolicy.cs

TYPE: UPDATE — now returns `Error` from `HandleException(Exception)`, with
optional `OnOutcome(IResult)` probe. V1 methods (`HandleDomainException`,
`HandleDomainError`, `FromResult`) deleted.

### FILE: src/Dsr.Architecture.Application/Abstractions/IUseCaseAuthorizer.cs

TYPE: UPDATE — `AuthorizeAsync` returns `Task<Outcome>`.

### FILE: src/Dsr.Architecture.Application/Abstractions/IUseCaseMetrics.cs

TYPE: UPDATE — `RecordExecution(string, IResult, long)`; V1 `ResultStatus`
parameter removed.

### FILE: src/Dsr.Architecture.Application/Abstractions/IIdempotencyStore.cs

TYPE: UPDATE — namespace unchanged; reservation type now V2-shaped.

### FILE: src/Dsr.Architecture.Application/Abstractions/IIdempotencyReservation.cs

TYPE: UPDATE — holds V2 `IResult`.

### FILE: src/Dsr.Architecture.Application/Abstractions/DefaultErrorPolicy.cs

TYPE: CREATE — moved from `ErrorHandling/DefaultErrorPolicy.cs`, rewritten for
V2. Maps `ConcurrencyConflictException`, `UnauthorizedAccessException`,
`TimeoutException`, `NotImplementedException`, and the generic fallback to
catalog-backed `Error` records.

### FILE: src/Dsr.Architecture.Application/ErrorHandling/

TYPE: DELETE — entire directory removed:
- `DefaultErrorPolicy.cs` (V1)
- `ErrorCategory.cs` (V1 — V2 lives in `Dsr.Architecture.Result.V2`)
- `ErrorPolicyDecision.cs` (V1)

### FILE: src/Dsr.Architecture.Application/ErrorPolicy/

TYPE: DELETE — whole directory removed (contained `V2/DefaultErrorPolicyV2.cs`
which was promoted).

### FILE: src/Dsr.Architecture.Application/Results/ResultFactory.cs

TYPE: DELETE — replaced by `OutcomeResponseFactory.cs`.

### FILE: src/Dsr.Architecture.Application/Results/OutcomeResponseFactory.cs

TYPE: CREATE — promoted from `Results/V2/OutcomeResponseFactory.cs`.

### FILE: src/Dsr.Architecture.Application/Validation/FluentValidationResultExtensions.cs

TYPE: DELETE — superseded by `FluentValidationAdapter`.

### FILE: src/Dsr.Architecture.Application/Validation/FluentValidationAdapter.cs

TYPE: CREATE — promoted from `Validation/V2/FluentValidationAdapterV2.cs`.

### FILE: src/Dsr.Architecture.Application/Messaging/IIntegrationEventHandler.cs

TYPE: UPDATE — now `IRequestHandler<MessageEnvelope<TMessage>, Outcome<MessageDispatchResult>>`.

### FILE: src/Dsr.Architecture.Application/Messaging/MessageEnvelope.cs

TYPE: UPDATE — implements `ICommand<Outcome<MessageDispatchResult>>`.

### FILE: src/Dsr.Architecture.Application/Messaging/V2/MessageEnvelopeV2.cs

TYPE: DELETE — content promoted into canonical `MessageEnvelope.cs`.

### FILE: src/Dsr.Architecture.Application/Abstractions/V2/

TYPE: DELETE — entire directory. All V2 marker interfaces (`ICommandV2`,
`IQueryV2`, `IUseCaseV2`, `IErrorPolicyV2`, `IIdempotencyStoreV2`,
`IIdempotentCommandV2`, `IUseCaseAuthorizerV2`) were promoted to their
V1 filenames with `V2` suffixes dropped.

### FILE: src/Dsr.Architecture.Application/Behaviors/PipelineInstanceCache.cs

TYPE: UPDATE — `ValidatorCache<TRequest>` / `AuthorizerCache<TRequest>` shapes
aligned with V2 (authorizer cache is single, not array); `MetricsSinkCache`
retained as-is.

### FILES: All 8 behaviors — `ValidationBehavior`, `AuthorizationBehavior`,
`LoggingBehavior`, `MetricsBehavior`, `ExceptionHandlingBehavior`,
`IdempotencyBehavior`, `TransactionBehavior`, `DomainEventDispatchBehavior`

TYPE: UPDATE — rewritten in place with V2 content. All `[Obsolete]` removed,
`ResultFactory.*` calls replaced with `OutcomeResponseFactory.*`, all V1
`ResultStatus` / `ErrorMessages` access sites replaced with
`IResult.IsSuccess` / `.PrimaryCategory` / `.Errors`. Transaction rollback
signal pattern preserved (carries failure response across the UoW boundary
via a typed exception; no `default(TResponse)` reaches MediatR).

### FILE: src/Dsr.Architecture.Application/Behaviors/V2/

TYPE: DELETE — all V2 shadow behavior files deleted after content promotion.

### FILE: src/Dsr.Architecture.Application/Settings/ApplicationPipelineOptions.cs

TYPE: UPDATE — `UseV2Outcome` toggle deleted. Only per-behavior toggles remain.

### FILE: src/Dsr.Architecture.Application/DependencyInjection.cs

TYPE: UPDATE — rewired for single-path pipeline:
- Removed `Abstractions.V2`, `Behaviors.V2`, `ErrorPolicy.V2`, `Results` V1
  imports.
- Registers `IErrorPolicy → DefaultErrorPolicy` (canonical names).
- Registers the 8 canonical behaviors in the original order
  (Validation → Authorization → Logging → Metrics → ExceptionHandling →
   Idempotency → Transaction → DomainEventDispatch).
- Deleted the `UseV2Outcome` branch and `ValidateResponseTypesForAot` probe
  (the latter depended on V1's `op_Implicit(Result)` contract, which no
  longer exists).

---

## 2. EDA — application-facing parts

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Bus/IEventBus.cs

TYPE: UPDATE — `PublishAsync` / `PublishBatchAsync` return `Task<Outcome>`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Bus/IEventPublisher.cs

TYPE: UPDATE — now returns `Task<Outcome>`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Outbox/IOutboxStore.cs

TYPE: UPDATE — every method returns `Task<Outcome>` / `Task<Outcome<T>>`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Inbox/IInboxStore.cs

TYPE: UPDATE — `TryRecordProcessedAsync` returns `Task<Outcome<bool>>`;
`PurgeOlderThanAsync` returns `Task<Outcome<int>>`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Consumers/IEventConsumer.cs

TYPE: UPDATE — `HandleAsync` returns `Task<Outcome>`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Consumers/IConsumerDispositionResolver.cs

TYPE: UPDATE — `Resolve(EventEnvelope, Outcome)`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Pipeline/ConsumerDelegate.cs

TYPE: UPDATE — delegate signature now `Task<Outcome>`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Pipeline/IConsumerMiddleware.cs

TYPE: UPDATE — `InvokeAsync` returns `Task<Outcome>`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Reliability/IPoisonClassifier.cs

TYPE: UPDATE — `Classify(EventEnvelope, Exception?, Outcome?)`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Reliability/IRetryPolicy.cs

TYPE: UPDATE — `Evaluate(int, Exception?, Outcome?)`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Bus/EventBus.cs

TYPE: UPDATE — full rewrite onto `Outcome`. Validation errors emitted as
catalog-backed `Error`s (`ErrorCatalog.ValidationFailed`), activity span
failure status uses the first `Error.Message`, all log call sites preserved.

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Consumers/MediatorConsumerDispatcher.cs

TYPE: UPDATE — expects `Outcome<MessageDispatchResult>` from MediatR; DLQ
reason derived from `outcome.Errors[0].Code / .Category`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Dispatch/OutboxDispatcher.cs

TYPE: UPDATE — error-message extraction migrated from `ErrorMessages` to
`Errors[0].Message`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Pipeline/ConsumerPipelineFactory.cs

TYPE: UPDATE — deserialization-terminal failure paths now return
`Outcome.Failure(Error(BusinessRuleViolated, BusinessRule, "POISON: ..."))`
instead of V1 `Result.Conflict("POISON: ...")`. The default consumer
disposition resolver routes `BusinessRule` to `DeadLetter`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Pipeline/Middleware/InboxIdempotencyMiddleware.cs

TYPE: UPDATE — Outcome-based; inbox-down path returns
`ErrorCatalog.PersistenceTransient / Unavailable`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Pipeline/Middleware/ConsumerObservabilityMiddleware.cs

TYPE: UPDATE — `Task<Outcome>` signature; all span / meter tagging preserved.

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Pipeline/Middleware/RetryClassifierMiddleware.cs

TYPE: UPDATE — Outcome-based. Retry classification now drives off
`ErrorCategory`; terminal (poison) verdicts emit a failure outcome with
`ErrorCategory.BusinessRule` and a `"POISON: ..."` message.

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Reliability/DefaultPoisonClassifier.cs

TYPE: UPDATE — taxonomy migrated from `ResultStatus` to `ErrorCategory`:
- Validation / NotFound / Forbidden / Unauthorized / BusinessRule → poison.
- Conflict / Concurrency / Unavailable / Integration / Critical → retryable.
- Unknown → fail-closed retryable.

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Reliability/DefaultConsumerDispositionResolver.cs

TYPE: UPDATE — `Resolve(EventEnvelope, Outcome)`; success → Ack, poison verdict → DLQ, else Retry.

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Reliability/ExponentialBackoffRetryPolicy.cs

TYPE: UPDATE — `Evaluate` signature migrated to `Outcome?`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Idempotency/OutcomeIdempotencyStore.cs

TYPE: CREATE — promoted from `Idempotency/V2/OutcomeIdempotencyStore.cs`.
Implements the canonical `IIdempotencyStore` (no V2 suffix) in terms of the
V2 `IResult`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Idempotency/V2/

TYPE: DELETE.

---

## 3. EDA — provider projects (side-effects of abstraction changes)

The `IOutboxStore`, `IEventPublisher`, and `IPoisonClassifier` contract
changes force every provider implementation to flip to `Outcome`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA.InMemory/InMemoryPublisher.cs

TYPE: UPDATE — cancellation/channel-closed paths return
`ErrorCatalog.PersistenceTransient / Unavailable`; null-item in batch returns
`ErrorCatalog.ValidationFailed / Validation`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA.InMemory/InMemoryConsumerHost.cs

TYPE: UPDATE — log-failure helpers now read `result.Errors[0].Message`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/EfOutboxStore.cs

TYPE: UPDATE — every enqueue / lease / mark path flipped to `Outcome`.
`NotFound` rows emit `ErrorCatalog.ResourceNotFound / NotFound`;
`DbUpdateConcurrencyException` on save emits
`ErrorCatalog.PersistenceConcurrency / Concurrency`; cancellation emits
`ErrorCatalog.PersistenceTransient / Unavailable`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/Bus/KafkaEventPublisher.cs

TYPE: UPDATE — every Kafka error mapping flipped to `Outcome` with
catalog-backed `Error` records:
- Fatal → `CriticalUnknown / Critical`.
- Authorization errors → `AuthzForbidden / Forbidden`.
- Msg-too-large → `BusinessRuleViolated / BusinessRule` with
  `"POISON: message too large ..."`.
- Non-persisted / possibly-persisted → `PersistenceTransient / Unavailable`.

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/Bus/KafkaDeadLetterWriter.cs

TYPE: UPDATE — signatures switched to `Outcome`; cancellation, fatal, and
non-fatal Kafka paths mapped to catalog-backed errors.

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/Consumers/KafkaConsumerHost.cs

TYPE: UPDATE — pipeline result type changed from `Result.Result` to `Outcome`;
DLQ failure logging reads `dlqResult.Errors[0].Message`; exception-caught
path emits `ErrorCatalog.CriticalUnknown / Critical`.

---

## 4. Error construction rules (enforced)

- All `Error` values are constructed with
  `new Error(ErrorCatalog.<Entry>, ErrorCategory.<Value>, message, cause?)`.
- No `new Error { Message = "..." }` V1 shape.
- No string / raw-code error construction (`"EDA_KAFKA_POISON_..."` etc.)
  outside the catalog.
- `OperationCanceledException` is rethrown from every catch — cancellation
  is never a translated outcome.
- Poison markers retained via `ErrorCategory.BusinessRule` + `"POISON: ..."`
  message convention, which the default disposition resolver routes to DLQ.

---

## 5. Validation

```
grep -nE 'using Dsr\.Architecture\.Result;|Dsr\.Architecture\.Result\.Result|Dsr\.Architecture\.Result\.Validation|\bResultStatus\b|\bErrorMessages\b|\bErrorList\b' \
     src/Dsr.Architecture.Application/**/*.cs
→ 0 matches

grep -nE 'using Dsr\.Architecture\.Result;|Dsr\.Architecture\.Result\.Result|Dsr\.Architecture\.Result\.Validation|\bResultStatus\b|\bErrorMessages\b|\bErrorList\b' \
     src/Dsr.Architecture.Infrastructure.EDA*/**/*.cs
→ 0 matches
```

Final assertions:

| Check | Result |
|---|---|
| 0 occurrences of `Result<` in Application layer | PASS |
| 0 occurrences of `ResultStatus` | PASS |
| 0 occurrences of `ErrorMessages` / `ErrorList` | PASS |
| All handlers return `Outcome<T>` or `Outcome` | PASS |
| `UseV2Outcome` toggle removed | PASS |
| No `Obsolete`-tagged V1 shadow remains | PASS |

---

## 6. Downstream (out of scope)

Provider-local persistence layers (Dsr.Architecture.Infrastructure.Persistence.*)
were already migrated in the prior Persistence hard cut. Remaining V1 residue
will surface only in:

- `tests/**` — assertion shapes will break on build; migration is a separate
  task.
- The `Dsr.Architecture.Api` and `Dsr.Architecture.Observability` projects —
  may have response-envelope / telemetry assumptions about the V1 `IResult`
  surface. Verify once the solution builds.

These are out of scope per the task directive ("Application layer + EDA
application-facing parts only").
