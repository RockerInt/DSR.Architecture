# R2-app: Application / Result / Api / Observability defect hunt

Commit 7ae88d4 (`review/deep-2026-12`). The repository was read only. All executions consume the packed packages from
`../dsr-deep-review-scratch/feed` (Application 2.0.0, Result 1.0.0, Api 1.0.0, Observability 1.0.0,
Infrastructure.EDA 1.0.5). Repro sources:
- `../dsr-deep-review-scratch/verify/R2-app/AppRepro/Program.cs` and `Extra.cs` (console app; the real
  `AddDsrApplication` with the MS DI container, `ValidateOnBuild=true`, `ValidateScopes=true`; the framework's own
  `OutcomeIdempotencyStore`; minimal fakes only for `ITransactionalUnitOfWork`, `IDomainEventCollector` and
  `IDomainEventDispatcher`, which have no framework implementation (REL-037)).
- `../dsr-deep-review-scratch/verify/R2-app/SgProbe/Program.cs` (Result package only, source-gen JSON).

Registered items read first: index, REL-037, REL-046, REL-051. Nothing below repeats them; extensions are flagged as such.

## Findings (ranked)

### CAND-101: JSON round-trip of a failed Outcome yields a SUCCESS (reflection STJ); the source-gen context throws on every Outcome deserialize
- **Severity:** CRITICAL (a failure is reported as success). **Evidence:** EXECUTED.
- **Location:** `src/Dsr.Architecture.Result/Outcome.cs:19-26,41-47` (same in `Outcome.NonGeneric.cs:15-38` and
  `Paging/PagedOutcome.cs:20-51`); `OutcomeJsonSerializerContext.cs:6-31`.
- **Observed:**
  - `[JsonInclude]` get-only properties (`Value`, `Errors`, `CorrelationId`) plus a **public parameterless constructor that builds a
    success** (`_initialized = true`, `Errors = []`). With reflection STJ, deserialization calls that constructor and cannot set the
    get-only properties, so the payload is dropped:
    `Outcome<int>.Failure(NotFound,"cid-1")` → JSON `{"Value":0,"Errors":[{...not_found...}],"CorrelationId":"cid-1"}` →
    deserialized `IsSuccess=True, Errors.Count=0, CorrelationId=''`. The same happens for `Outcome` (A4) and `PagedOutcome<string>` (A5).
  - With the shipped `OutcomeJsonSerializerContext` (the doc says it "drives byte-exact round-trip"), serialization works but
    every deserialization throws `InvalidOperationException: The member 'Outcome.Value' has been annotated with the
    JsonIncludeAttribute but is not visible to the source generator` (`Outcome<int>`, `Outcome<string>`, `Outcome`).
- **Expected:** round-trip preserves `IsSuccess`, `Errors`, `CorrelationId` (invariant I9 in the FS-CONF-D draft, now in WP-15).
- **Why it matters:** any durable `IIdempotencyStore` (the interface demands one for multi-instance use, S3/S6), distributed cache
  of outcomes, or HTTP client that deserializes an `Outcome` turns failures into successes with `default` values. The
  `OutcomeIdempotencyStore.Serialize` helper exists, so the framework invites exactly this. No test deserializes an Outcome:
  `IdempotencyBehaviorEnvelopeStabilityTests` only serializes success objects.
- **Verify:** `cd verify/R2-app/AppRepro && dotnet run -c Release` (lines A1-A5); `cd verify/R2-app/SgProbe && dotnet run -c Release`.
- **Fix:** give each outcome a `[JsonConstructor]` (private/internal is allowed with `[JsonInclude]`-style access in .NET 8+, or a
  custom `JsonConverter`) that goes through `Success`/`Failure` validation. Do not let the public parameterless constructor mean
  "success" (see CAND-118). Add I9 round-trip tests for both reflection and source-gen paths.
- **Related:** REL-046 (same root: the struct's "uninitialized" sentinel design), WP-15 (I9). New defect.

### CAND-102: `IdempotencyBehavior` stores failure outcomes, so a transient failure is replayed for the key's whole TTL (7 days for every EDA message)
- **Severity:** HIGH (CRITICAL in S3: messages are dead-lettered without ever being re-executed). **Evidence:** EXECUTED.
- **Location:** `src/Dsr.Architecture.Application/Behaviors/IdempotencyBehavior.cs:71-73` (`CompleteAsync(response)` with no
  `IsSuccess` check); `Messaging/MessageEnvelope.cs:21-22` (key = MessageId, TTL 7 days);
  `Infrastructure.EDA/Idempotency/OutcomeIdempotencyStore.cs:61-67`.
- **Observed:** F1: a command whose first run returns `Unavailable/dsr.persistence.transient` and would then succeed: 3 sends with
  the same key → `Failure(Unavailable)` three times, `handlerCalls=1`. F2: `IIntegrationEventHandler` through
  `MessageEnvelope<T>` (the EDA path), delivery attempts 1..3 with the same MessageId → three failures, handler ran once. The
  `MediatorConsumerDispatcher` then classifies each replayed failure through the retry policy until it dead-letters. The same
  applies to `TransactionBehavior`'s "Concurrency conflict. Please retry." outcome: the retry it asks for can never run.
- **Expected:** only terminal outcomes are completed. Transient/Concurrency/Unavailable/Critical failures release the reservation
  so a retry executes the handler (or the policy is explicit and configurable).
- **Verify:** AppRepro lines F1, F2.
- **Fix:** complete only on success (or on non-retryable categories); otherwise dispose/release. L1 under §R.2 if the contract is
  read as "dedupe completed work"; the interface doc ("previously-committed outcome") supports that.
- **Related:** REL-029 (EDA inbox marks processed before success, different component, same failure class). New.

### CAND-103: Exception messages are returned to HTTP clients in `ProblemDetails.detail` (information disclosure)
- **Severity:** HIGH (security). **Evidence:** EXECUTED.
- **Location:** `Application/Abstractions/DefaultErrorPolicy.cs:20-35` (`exception.Message` becomes `Error.Message`);
  `Api/ProblemDetails/OutcomeProblemDetailsMapper.cs:39` (`Detail = primary.Message`) and `:93-99` (all messages in `errors`);
  also `Observability/Outcome/OutcomeTelemetry.cs:63` (message as span status description).
- **Observed:** K1: query handler throws `InvalidOperationException("Npgsql: 28P01: password authentication failed for user
  "svc_orders" (Host=pg-prod-01.internal;Database=orders)")` → `ToProblemDetails` → `Status=500
  Detail='Npgsql: 28P01: password authentication failed for user "svc_orders" (Host=pg-prod-01.internal;Database=orders)'`.
  G1 shows an internal message (`Value cannot be null. (Parameter 'source')`) reaching the outcome the same way. The Greenfield
  sample's `/orders/boom` returns `"synthetic handler failure"` in `detail` (not asserted by its test).
- **Expected:** `Critical` (and probably `Integration`/`Unavailable`) errors expose a generic message; the exception text stays
  in logs (`Cause` is already `[JsonIgnore]`, the message is not).
- **Fix:** `DefaultErrorPolicy` fallback uses a fixed message; the mapper never surfaces `Message` for 5xx categories. Contract
  change for the Api wire shape (L3/ADR) unless classified as a security defect fix.
- **Related:** none.

### CAND-104: `PagedOutcome<T>` cannot flow through the pipeline on any failure path (factory missing); the exception escapes the pipeline
- **Severity:** HIGH (advertised response type unusable on its failure path). **Evidence:** EXECUTED.
- **Location:** `Application/Results/OutcomeResponseFactory.cs:54-69` requires `static Failure(IReadOnlyList<Error>, string)`;
  `Result/Paging/PagedOutcome.cs:69-72` only has `Failure(Error, string)`.
- **Observed:** H1: `IQuery<PagedOutcome<string>>` with a failing validator → `Send` throws `InvalidOperationException: Type
  'PagedOutcome`1[...]' has no public static Failure(IReadOnlyList<Error>, string) factory`. Any behavior that builds a failure
  (validation, authorization, exception handling, transaction) does the same; for exceptions the factory throws inside
  `ExceptionHandlingBehavior`'s catch, so nothing is translated.
- **Expected:** a failure `PagedOutcome<T>` (400 for validation).
- **Fix:** add `PagedOutcome<T>.Failure(IReadOnlyList<Error>, string)` (Result surface change, PublicAPI files) or teach the factory
  about `PagedOutcome<T>`. Also add a fitness test that every `IResult` type in Result works with `OutcomeResponseFactory`.
- **Related:** none.

### CAND-105: `ApplicationPipelineOptions.Use*` and `LoggingRedactionOptions.PayloadLogging` are bound but never read
- **Severity:** HIGH (documented switches silently ignored; the same class as REL-051). **Evidence:** EXECUTED.
- **Location:** `Application/Settings/ApplicationPipelineOptions.cs:11-18`, `Settings/LoggingRedactionOptions.cs:11`,
  `DependencyInjection.cs:29-32,63-70` (all 8 behaviors registered unconditionally). `grep` finds no reader of any `Use*` flag or
  of `PayloadLogging` in `src/`.
- **Observed:** E1: `Application:Pipeline:UseValidation=false` and `UseTransaction=false` → the validator still rejects the command
  (`Failure(Validation)`, handler not run). `UseTransaction=false` still requires and calls `ITransactionalUnitOfWork`.
  `LoggingBehavior.cs:32-35` always calls `IRequestSanitizer.Redact(request)`, so a consumer sanitizer that returns a projection
  is logged even with `PayloadLogging=false` (the default, documented as "only the request type name is logged").
- **Expected:** the flags control registration/execution; or they do not exist.
- **Note on the baseline:** ADR-REL-013 (Accepted) keeps `UseValidation`, `UseAuthorization`, `UseLogging`, `UseMetrics` and
  `UseExceptionHandling` in 2.0 and binds them with `ErrorOnUnknownConfiguration`; it does not record that none of them works
  today. WP-02c must implement them or the ADR must drop them.
- **Related:** REL-037 / FS-REL-02c (registration), ADR-REL-013. New defect.

### CAND-106: Concurrent duplicate with the framework's `OutcomeIdempotencyStore` turns into a `Critical` failure
- **Severity:** HIGH (wrong behavior on the very path idempotency exists for). **Evidence:** EXECUTED.
- **Location:** `Infrastructure.EDA/Idempotency/OutcomeIdempotencyStore.cs:44-48,57-58` (in-flight → non-owner with
  `Existing = null`) vs `Application/Abstractions/IIdempotencyStore.cs:9-12` (in-flight MUST throw
  `ConcurrencyConflictException`) and `IdempotencyBehavior.cs:68` (`ForResponse(reservation.Existing!)`).
- **Observed:** G1: second request with the same key while the first is in flight → `Failure(Critical:dsr.critical.unknown)`
  with message `Value cannot be null. (Parameter 'source')` (an `ArgumentNullException` caught by `ExceptionHandlingBehavior`).
  The first request succeeds. HTTP: 500 with that message (CAND-103). EDA: a Critical failure into the retry classifier.
- **Expected:** bounded retry then replay of the first outcome, or a Conflict/in-progress outcome, as the interface documents.
- **Fix:** the reference store throws `ConcurrencyConflictException` for in-flight rows; the behavior treats a non-owner with
  `Existing == null` as contention instead of dereferencing it.
- **Related:** none (the store is in EDA; the defect is the cross-package contract).

### CAND-107: Idempotency keys are not scoped by request type or payload: a different command with the same key gets the other command's success
- **Severity:** HIGH (silently wrong result; needs key reuse by a client). **Evidence:** EXECUTED.
- **Location:** `IdempotencyBehavior.cs:43,55-57,68` (raw key, no request type, no payload fingerprint);
  `OutcomeResponseFactory.cs:45` (`source is TResponse` fast path returns the stored object).
- **Observed:** P1: `CreateInvoice("shared-key")` → `Success(1111…)`; then `CreateRefund("shared-key")` → `Success(1111…)`. The
  refund handler never ran and the caller receives the invoice id. When the stored type differs and is a success,
  `ForResponse` calls `Failure(source.Errors=[])` and throws `ArgumentException` instead (STATIC, `OutcomeResponseFactory.cs:46,29-30`).
- **Expected:** key namespaced by request type at least; mismatched payload for a reused key reported (IETF Idempotency-Key draft: 422).
- **Fix:** prefix the store key with the request type's full name; optionally store a payload hash.
- **Related:** none.

### CAND-108: Command exceptions bypass `IErrorPolicy`; every handler exception becomes `Critical` "Failed to persist changes."
- **Severity:** HIGH. **Evidence:** EXECUTED.
- **Location:** `TransactionBehavior.cs:77-93` catches every exception inside `ExceptionHandlingBehavior`
  (`DependencyInjection.cs:67-69` order), so `IErrorPolicy` ("Single source of truth", `IErrorPolicy.cs:6-8`) never sees command
  exceptions.
- **Observed:** J1: the same `TimeoutException` → query: `Failure(Unavailable:dsr.persistence.transient)` (503, retryable);
  command: `Failure(Critical:dsr.critical.unknown) 'Failed to persist changes.'` (500, typically not retried by EDA classifiers).
  A consumer `IErrorPolicy` (e.g. mapping a domain exception to BusinessRule/422) is ignored for all commands.
- **Expected:** non-persistence exceptions go through `IErrorPolicy` (TransactionBehavior rolls back and rethrows, or calls it).
- **Related:** extends REL-037's third bullet ("maps every non-conflict persistence error to CriticalUnknown"): the scope is every
  handler exception, not only persistence, and it also breaks the IErrorPolicy contract. FS-REL-05.

### CAND-109: Validation and authorization failures (and their exceptions) are outside logging, metrics, tracing and exception handling
- **Severity:** MEDIUM. **Evidence:** EXECUTED.
- **Location:** `DependencyInjection.cs:63-67` (Validation, Authorization run before Logging, Metrics, ExceptionHandling).
- **Observed:** I1: invalid + valid command → measurements only for the valid one
  (`dsr.application.outcome[...outcome=success]`, `usecase.executions_total[...success]`); the validation failure produces no
  metric, no `usecase.*` span and no end log. O1: a validator that throws (`TimeoutException`) escapes `Send` raw, not translated.
  The same applies to `IUseCaseAuthorizer` exceptions (STATIC). `OutcomeMetrics` claims "every V2 pipeline emits through this
  single seam" (`OutcomeMetrics.cs:6-10`).
- **Fix:** put Logging/Metrics/ExceptionHandling outermost (Validation/Authorization inside). Order is asserted by
  `BehaviorOrderingFitnessTests`, which would have to change (contract change: observable ordering).
- **Related:** none.

### CAND-110: Correlation id used as a metric tag (unbounded cardinality)
- **Severity:** MEDIUM. **Evidence:** EXECUTED.
- **Location:** `TransactionBehavior.cs:100-102` (`pipeline.rollbacks_total`), `DomainEventDispatchBehavior.cs:45-51`
  (`domain_events.dispatched_total`, `outbox.write_batch_size`).
- **Observed:** M1: three failed commands → three distinct series
  `pipeline.rollbacks_total[request=FailingCmd,correlationId=7867d3fb…]`, `[…13957496…]`, `[…b93e56d5…]`.
- **Expected:** bounded tags (correlation id belongs on spans/logs). The `OutcomeMetrics` schema itself is bounded.
- **Fix:** drop the `correlationId` metric tag. Also note `outbox.write_batch_size` is recorded by the domain-event behavior
  regardless of whether any outbox exists (misleading name).

### CAND-111: `ExceptionHandlingBehavior` rethrows every `OperationCanceledException`, including timeouts with an uncancelled token
- **Severity:** MEDIUM. **Evidence:** EXECUTED.
- **Location:** `ExceptionHandlingBehavior.cs:35-38` (no `when (cancellationToken.IsCancellationRequested)`, unlike
  `TransactionBehavior.cs:64` and `MediatorConsumerDispatcher.cs:41`).
- **Observed:** R1: query handler throws `TaskCanceledException` (HttpClient timeout) with the caller's token not cancelled →
  raw exception escapes `Send`. For commands the same exception is turned into `Critical` by TransactionBehavior: inconsistent.
- **Fix:** filter on the request token; otherwise route through `IErrorPolicy` (Unavailable).

### CAND-112: ProblemDetails status uses the first error's category, the `category` extension uses `PrimaryCategory`
- **Severity:** MEDIUM. **Evidence:** EXECUTED.
- **Location:** `OutcomeProblemDetailsMapper.cs:24-32` vs `:87`; `IResult.cs:22-27` says `PrimaryCategory` drives ProblemDetails.
- **Observed:** L1: errors `[Validation, Critical]` → `Status=400`, `ValidationProblemDetails` (the critical message is filed
  under the `""` property), `category=Critical`.
- **Fix:** use `PrimaryCategory` for status/title and pick the primary error accordingly.

### CAND-113: Pipeline-built failures never carry the ingress correlation id
- **Severity:** LOW. **Evidence:** EXECUTED.
- **Location:** `ValidationBehavior.cs:51`, `ExceptionHandlingBehavior.cs:52`, `TransactionBehavior.cs:53-93` (no correlation id
  passed although `ICorrelationContext` is injected in sibling behaviors).
- **Observed:** N1: with `ICorrelationContextInitializer.Set("cid-ingress-42")`, validation and exception failures have
  `CorrelationId=''`, so `OutcomeProblemDetailsMapper` writes no `correlationId` extension. `IResult.CorrelationId` doc: "inherited at ingress".

### CAND-114 (extension of REL-046): combinators in Result itself crash on `default(Outcome<T>)`
- **Severity:** (REL-046 stays HIGH). **Evidence:** EXECUTED.
- **Location:** `Functional/OutcomeExtensions.cs:18,27,120`; `Outcome.cs:80`.
- **Observed:** `default(Outcome<int>).Map(...)` → `ArgumentNullException (errors)`; `GetValueOrThrow()` → `NullReferenceException`
  (not the documented `InvalidOperationException`); `Combine` over a sequence containing `default` → `NullReferenceException`.
  New information for the register: the `_initialized` sentinel now makes `IsSuccess=false` and `PrimaryCategory=Critical`, but
  `Errors` is still `null`, and the Result package's own API is not safe for it. The register's evidence list should add these
  call sites; WP-15 scope.

### CAND-115: `DomainEventDispatchBehavior` documentation contradicts its position
- **Severity:** LOW. **Evidence:** EXECUTED (ordering) + STATIC (doc).
- **Location:** `DomainEventDispatchBehavior.cs:10-14` ("after a successful commit only … executes AFTER rollback") vs
  `DependencyInjection.cs:70` (innermost, inside the transaction).
- **Observed:** Q1: `begin -> handler -> dispatch(1) -> commit`. This is correct for the outbox-only dispatcher contract
  (`Application/Abstractions/IDomainEventDispatcher.cs:5-8`), so the defect is the comment, which would lead an implementer to
  publish externally there. Also two public `IDomainEventDispatcher` interfaces with the same name and different signatures exist
  (`Domain/Events/IDomainEventDispatcher.cs:10-15`, `Application/Abstractions/IDomainEventDispatcher.cs:9-14`); importing both
  namespaces is a CS0104 compile error (hit while writing the repro). AI-usability issue.

### CAND-116: `IdempotencyBehavior` retries can re-execute a committed handler (STATIC)
- **Severity:** MEDIUM. **Evidence:** STATIC (not executed: the framework store never throws from `CompleteAsync`).
- **Location:** `IdempotencyBehavior.cs:53-91`: the `catch (ConcurrencyConflictException) when (attempt < MaxAttempts)` covers
  `next()` and `CompleteAsync`. A durable store whose `CompleteAsync` throws `ConcurrencyConflictException` after
  TransactionBehavior committed makes the loop reserve again and run the handler a second time. Also `IIdempotencyReservation`
  says completion "MUST occur within the same transaction as the aggregate write", but the behavior sits outside
  `TransactionBehavior`, so it never can.
- **Fix:** scope the retry to `TryBeginAsync` only; decide (ADR) whether idempotency completion is in-transaction.

### CAND-117: Outcome equality is reference-based on errors
- **Severity:** LOW. **Evidence:** EXECUTED. C1: `Outcome<int>.Failure(e) == Outcome<int>.Failure(e)` → `False` (boxed
  `ImmutableArray` compares array references). Record-struct equality is misleading for tests and caches.

### CAND-118: `new Outcome<T>()` / `new Outcome()` / `new PagedOutcome<T>()` are successes
- **Severity:** LOW on its own (root cause of CAND-101). **Evidence:** EXECUTED (B4: `IsSuccess=True`).
  `Outcome.cs:40-47` comment "for serializer round-trip". It contradicts the "constructors are private and routed through
  Success/Failure" type doc (`Outcome.cs:9-11`), and `new Outcome<Order>()` compiles and reports success with a null value.

## Suspicions checked and found OK
- `DefaultCorrelationContext` is a singleton but backed by `AsyncLocal`, so there is no cross-request leak (and
  `CorrelationPropagationTests` covers async isolation).
- `OutcomeResponseFactory` cache is a `ConcurrentDictionary`; delegate per type; thread-safe.
- `TransactionBehavior` returns the concrete failure response on rollback (no `default(TResponse)`); OCE with the request token
  cancelled is rethrown and the collector cleared; ConcurrencyConflict mapped to Concurrency.
- Open-generic behavior constraints (`ICommand<>`, `IIdempotentCommand`) are honored by MS DI: queries skip Idempotency,
  Transaction and DomainEventDispatch (J1/K1 queries ran without a UoW call).
- `AuthorizationBehavior` handles `default(Outcome)` fail-closed (Forbidden).
- `ConfigureAwait(false)` present on every await in these packages; no `async void`, no `.Result`/`.Wait()`, no fire-and-forget
  in Application/Result/Api/Observability.
- `IdempotencyBehavior` disposes each reservation exactly once (finally + null-out in the retry path).
- `OutcomeMetrics` tag set is bounded (`request`, `outcome`, `category`, `code`); one Meter per singleton, instruments created once.
- Idempotency keys are hashed in logs by default (`LogRawIdempotencyKey=false`).
- `OutcomeProblemDetailsMapper` handles `default` outcomes (no NRE) and throws for success as documented.
- `ValidationCollector` is documented thread-affine; fine.

## FACTS / OPINIONS / RECOMMENDATIONS
**Facts.** All 16 EXECUTED findings above came from the packed packages at this commit. Unit tests in `Application.Tests`
build behaviors directly, without DI; none covers failure caching, paged outcomes, option flags, JSON deserialization, the
in-flight duplicate path or message disclosure. `BehaviorOrderingFitnessTests` locks the current order, including the
observability gap in CAND-109. Greenfield's exception-path test asserts code/category, not that `detail` is generic.

**Architectural opinions.**
- Idempotency semantics (what is stored, the key scope, the in-transaction completion) are under-specified, and the
  reference store contradicts the interface. This is a contract area like the inbox (ADR-REL-002) and deserves the same treatment.
- The struct-based outcome with an "uninitialized" sentinel keeps causing defects (REL-046, CAND-101, 114, 118). A single
  invariant-preserving construction path, including deserialization, would close the family.

**Strategic recommendations.**
1. Before 2.0: fix CAND-101 (round-trip) and CAND-103 (disclosure). Both are cheap and severe.
2. Fold CAND-102/106/107/116 into one idempotency FeatureSpec with the I1/I9 invariants (WP-15).
3. Make WP-02c (ADR-REL-013 builder) implement or drop the `Use*` flags explicitly (CAND-105).
4. Add a fitness test: every `IResult` type in Result works with `OutcomeResponseFactory` and JSON round-trips.

## Executed
1. `dotnet restore` (AppRepro): OK.
2. `dotnet build -c Release` (AppRepro): first attempt failed with CS0104 (ambiguous `IDomainEventDispatcher`, see CAND-115).
   Fixed with an alias, then build OK.
3. `dotnet run -c Release --no-build` (AppRepro), output:
```
[A1] json={"Value":0,"Errors":[{"Code":{"Namespace":"dsr.resource","Key":"not_found"},"Category":3,"Message":"missing"}],"CorrelationId":"cid-1"} | back.IsSuccess=True back.Errors.Count=0 back.CorrelationId=''
[A2] InvalidOperationException: The member 'Outcome.Value' has been annotated with the JsonIncludeAttribute but is not visible to the source generator.
[A3] InvalidOperationException: The member 'Outcome.Errors' has been annotated with the JsonIncludeAttribute but is not visible to the source generator.
[B1 default.Map] ArgumentNullException (Parameter 'errors')   [B2 default.GetValueOrThrow] NullReferenceException   [B3 Combine] NullReferenceException
[B4 new Outcome<int>()] IsSuccess=True   [C1 equal failures ==] Equal=False
[L1] Status=400 Type=ValidationProblemDetails category-ext=Critical PrimaryCategory=Critical
[E1] outcome IsSuccess=False category=Validation handlerRan=0 uowCalls=0 (flags say: no validation, no transaction)
[F1] 1st=Failure(Unavailable:dsr.persistence.transient) 2nd=Failure(Unavailable:...) 3rd=Failure(Unavailable:...) handlerCalls=1
[G1] first=Success second=Failure(Critical:dsr.critical.unknown) msg='Value cannot be null. (Parameter 'source')'
[P1] CreateInvoice=Success value=11111111-... | CreateRefund=Success value=11111111-...
[H1] THREW InvalidOperationException: Type 'Dsr.Architecture.Result.Paging.PagedOutcome`1[[System.String...]]' has no public static Failure(IReadOnlyList<Error>, string) factory...
[I1] invalid=Failure(Validation:dsr.validation.failed) valid=Success measurements: dsr.application.outcome[request=ValidatedCmd,outcome=success,category=none,code=none] ; usecase.executions_total[name=ValidatedCmd,outcome=success,category=none]
[J1] query -> Failure(Unavailable:dsr.persistence.transient) 'upstream timed out' | command -> Failure(Critical:dsr.critical.unknown) 'Failed to persist changes.'
[K1] Status=500 Detail='Npgsql: 28P01: password authentication failed for user "svc_orders" (Host=pg-prod-01.internal;Database=orders)'
[M1] pipeline.rollbacks_total[request=FailingCmd,correlationId=7867d3fb...] ; [...13957496...] ; [...b93e56d5...]
[N1] validation failure CorrelationId='' | exception failure CorrelationId=''
[O1] THREW TimeoutException: validator lookup timed out
[R1] THREW TaskCanceledException: The request was canceled due to the configured HttpClient.Timeout of 100 seconds elapsing.
[Q1] Success order=[begin -> handler -> dispatch(1) -> commit]
[A4 Outcome.Failure reflection] back.IsSuccess=True   [A5 PagedOutcome.Failure reflection] back.IsSuccess=True Items=0
[A6 source-gen Error alone] round-trips OK   [A7 source-gen PagedOutcome<string> typeinfo] ok
[A8 OutcomeIdempotencyStore.Serialize(Outcome<string>.Success)] {"Value":"x","Errors":[],"CorrelationId":""}
[F2 MessageEnvelope redelivery attempt 1/2/3] IsSuccess=False dsr.persistence.transient handlerCalls=1 (all three)
```
   ("2 harness errors" in the raw output = A2/A3 exceptions, which are the finding.)
4. `dotnet run -c Release` (SgProbe): `GetTypeInfo` OK for `Outcome<int>`/`Outcome<string>`/`Outcome`; serializing
   `Outcome<string>.Failure` via the context OK; deserializing it THREW
   `InvalidOperationException: The member 'Outcome.Value' has been annotated with the JsonIncludeAttribute but is not visible to the source generator.`
5. Static greps (`ApplicationPipelineOptions`/`Use*`/`PayloadLogging` readers: none; `IDomainEventCollector` implementations: none;
   `Deserialize` call sites in src).

`docker ps` at the end: `testcontainers-ryuk-97988ab9-… testcontainers/ryuk:0.12.0`. I did not start it (no container was started by
this area); it belongs to another run.
