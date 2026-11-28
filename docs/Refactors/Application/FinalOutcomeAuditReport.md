# Final System Validation — Outcome as Deterministic Execution Primitive

**Audit date:** 2026-04-20
**Auditor:** Principal Architect on duty (Framework Guardian)
**Scope:** End-to-end flow `Domain → Application → Persistence → EDA → API`
  with the stabilized `Outcome<T>` primitive as the single failure carrier
**Mode:** Final validation. No redesign proposals — only real, observable risks.
**Precondition verified:** the three Tier 0 gates from `OutcomeAuditReport.md`
  (§3.1 default-success, §3.2 PrimaryCategory precedence, §3.5 V1 retry
  coexistence) are all closed in `src/`. This report is the ratification audit
  on top of that fixed baseline.

---

## 1. Verdict

**PRODUCTION-READY WITH NARROW CONDITIONS.**

The framework now behaves as a deterministic execution system: every failure
has exactly one `ErrorCategory`, every `ErrorCategory` maps deterministically
to a `RetryDecision`, and every `RetryDecision` maps to a host-actionable
disposition. The happy path is allocation-bounded; the failure path is fully
catalog-driven. No silent success paths remain in the primitive.

Ship gates (must close before GA):

- **C1** — Fix the null-deref in `RetryClassifierMiddleware.MarkAsPoison`
  against `default(Outcome)` (Risk R3). Ten-line guard; blocks a latent
  crash on the consumer hot path.
- **C2** — Collapse the disposition-model fork in
  `MediatorConsumerDispatcher` (Risks R6 + R11). Today any non-success
  Outcome is unconditionally dead-lettered at the ingress, which silently
  voids retry classification for transient categories.

Soft gates (accepted as written contract, documented in operator runbook):

- **S1** — `OutcomeIdempotencyStore` is in-process only; production multi-
  instance deployments MUST bind a distributed `IIdempotencyStore`.
- **S2** — `OutcomeJsonSerializerContext` covers 5 `T` closures; consumer
  aggregates fall back to reflection-based STJ.
- **S3** — `DefaultErrorPolicy` is intentionally thin; provider-specific
  translators are a consumer responsibility until `IErrorPolicy` composition
  lands.

Once C1 and C2 close, the primitive can anchor the public surface for the
next several major versions without re-litigation.

---

## 2. Verified Guarantees

The following invariants were walked end-to-end and are currently **true**
in the repository as of this audit:

### 2.1 `Outcome<T>` is a tight primitive

- `default(Outcome<T>)` reports `IsSuccess = false` and
  `PrimaryCategory = Critical`. The sentinel `_initialized` flag closes
  the silent-success hole. *(`Outcome.cs:17,29,35`; `Outcome.NonGeneric.cs:13,22,28`)*
- Factory construction is the sole success path; `Failure(IReadOnlyList<Error>)`
  rejects empty lists; `Failure(Error)` rejects null.
- `PrimaryCategory` uses the precedence table `Critical(100) > Concurrency(90)
  > Conflict(80) > Integration(70) > Unavailable(60) > BusinessRule(50)
  > Validation(40) > NotFound(30) > Forbidden(20) > Unauthorized(10)`.
  Distributed behavior is now order-independent across the producer's
  error append sequence. *(`ErrorCategory.cs:48-82`)*
- Record-struct shape; happy path is stack-only; `ImmutableArray<Error>.Empty`
  is a shared singleton — zero heap on success.

### 2.2 Application pipeline is exception-free on the outcome paths

Registration order in `DependencyInjection.cs:63-70` is deterministic and
matches the documented comment:

```
Validation → Authorization → Logging → Metrics → ExceptionHandling
          → Idempotency → Transaction → DomainEventDispatch → handler
```

- `ValidationBehavior` runs every registered validator applicatively — no
  short-circuit, one Outcome with the full error set. *(`ValidationBehavior.cs:37-51`)*
- `AuthorizationBehavior` emits catalog-backed `AuthzUnauthorized` /
  `AuthzForbidden` — no local error construction. *(`AuthorizationBehavior.cs:31-39`)*
- `ExceptionHandlingBehavior` is the single quarantine: all non-cancellation
  exceptions are translated through `IErrorPolicy.HandleException` into a
  catalog-backed `Error`. `OperationCanceledException` is rethrown verbatim.
  *(`ExceptionHandlingBehavior.cs:31-53`)*
- `IdempotencyBehavior` uses bounded jittered backoff (4 attempts,
  exponential 25→400ms), dispose-on-exit via `finally`, and replays stored
  `IResult` verbatim via `OutcomeResponseFactory.ForResponse<TResponse>`.
  *(`IdempotencyBehavior.cs:50-97`)*
- `DomainEventDispatchBehavior` short-circuits on `!response.IsSuccess` —
  events never dispatch on failure; and it is registered **inside**
  `TransactionBehavior`, so dispatched events participate in the transaction
  scope when the dispatcher is outbox-backed. *(`DependencyInjection.cs:69-70`;
  `DomainEventDispatchBehavior.cs:32-44`)*

### 2.3 Retry + DLQ is a pure function of `PrimaryCategory`

- `DefaultConsumerRetryPolicy.Classify(outcome, attempt)` is deterministic,
  with no reflection, randomness, or hidden dispatch. *(`DefaultConsumerRetryPolicy.cs:21-50`)*
- Ratified table:
  - `Validation | BusinessRule | NotFound | Unauthorized | Forbidden`
    → `Stop` (non-retryable).
  - `Critical` → `DeadLetter` immediately.
  - `Conflict | Concurrency | Integration | Unavailable` → `Retry` with
    exponential backoff (200ms→30s cap), `DeadLetter` on attempt ≥ 5.
- `RetryClassifierMiddleware` is the mandatory innermost middleware on the
  consumer pipeline. Poison detection fires first, retry classification
  second; telemetry (`EdaMeters.DeadLetters`, `EdaMeters.Retries`) is
  tagged with bounded cardinality `(topic, consumer, reason)`.
  *(`RetryClassifierMiddleware.cs:27-65`)*
- `OutboxDispatcher` consumes the **same** `IConsumerRetryPolicy` the inbound
  consumer pipeline uses — producer and consumer share one retry brain,
  not two. *(`OutboxDispatcher.cs:61-64,143-167`)*

### 2.4 Idempotency is layered correctly

Three layers, distinct responsibilities, all present:

| Layer | Component | Responsibility |
|---|---|---|
| L1 Command | `IdempotencyBehavior` | client-supplied key → replay Outcome for duplicate `ICommand<T>` |
| L2 Outbox | `OutboxDispatcher.MarkSentAsync` + `MessageId` | at-most-once publish from transactional outbox |
| L3 Consumer | `InboxIdempotencyMiddleware.TryRecordProcessedAsync` | effective exactly-once handler invocation per `(consumer, messageId)` |

`InboxIdempotencyMiddleware` is explicitly **fail-closed** — on dedup-store
transient failure it returns `Unavailable`, causing the retry classifier to
treat it as retryable. It does not silently invoke the handler when dedup
state is uncertain. *(`InboxIdempotencyMiddleware.cs:36-43`)*

### 2.5 V1/V2 retry coexistence is gone

Exhaustive grep confirms `IRetryPolicy` no longer exists under `src/`; only
`Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability.V2.IConsumerRetryPolicy`
remains. The deprecation pipeline item from §3.5 of the prior audit is
closed by **removal**, not annotation — cleaner than required.

### 2.6 Observability is wired on the EDA ingress

- `ConsumerObservabilityMiddleware` stitches consumer spans to the producer's
  W3C `TraceParent` when present; when absent, starts a new trace. Tag set
  is bounded: `(topic, consumer, result)`. Records `Consumed` counter,
  `ConsumeDuration` histogram, `ConsumerLag` histogram (event-time, not
  enqueue-time). Throws are recorded before rethrow. *(`ConsumerObservabilityMiddleware.cs:51-107`)*
- `OutboxDispatcher` mirrors the producer side: `Published`, `PublishDuration`,
  `OutboxLag` (create-to-dispatch) with identical tag set. Activity set to
  `ActivityStatusCode.Error` on failure with the first error message.

### 2.7 Public surface is catalog-closed

- `ErrorCatalog` codes are the only `dsr.*` namespace; consumers use
  their own prefix. Enforced at analysis time by `DSR0001`/`DSR0002`.
- `Error` factory is `Error.From(code, category, message, cause)` — positional
  ctor still exists but is not the documented path.

---

## 3. Remaining Risks

Ranked by blast radius × likelihood. R-numbers are cross-referenced from the
verdict in §1.

### R1 — `TransactionRollbackSignal` exception-as-control-flow (Tier 1)

*Status:* Unresolved from `OutcomeAuditReport.md §3.4`.

`TransactionBehavior.cs:40-46,124-127` still throws `TransactionRollbackSignal`
inside `ExecuteInTransactionAsync` to cue rollback, catches it at 60-63 and
60 via `TryExtract` at 79 (handles wrapping `AggregateException` /
`TargetInvocationException` up to 8 levels deep). The extraction logic is
defensive, but the primitive is still a thrown exception for every failing
command that reaches the transactional scope.

**Impact.**
- p99 latency inflated by exception construction + stack capture on every
  failure path (validation caught inside the tx scope, BusinessRule failures,
  etc.).
- The `catch (Exception ex)` at line 77 + `TryExtract<TransactionRollbackSignal>`
  at line 79 is a tell: the primary handler already missed the signal because
  some UoW implementation wrapped it. That extraction chain itself is an
  exception-analysis hot path.
- Violates the framework's own pitch ("exception-free on happy/failure paths").

**Not a ship blocker.** It's a coherence + perf tax. Fix is a bool-returning
UoW overload per the prior audit.

### R2 — Reflection-based `Failure` contract on response types (Tier 1)

*Status:* Unresolved from `OutcomeAuditReport.md §3.3`.

`OutcomeResponseFactory.BuildFailureFactory` (`OutcomeResponseFactory.cs:54-70`)
still reflects on `TResponse.Failure(IReadOnlyList<Error>, string)` and throws
`InvalidOperationException` at runtime when missing. No analyzer exists today
(`DSR0003` was deleted per git status; only `DSR0001`/`DSR0002` remain in
`DiagnosticDescriptors.cs`).

**Impact.**
- Adding a new response type that forgets the factory fails in production
  at first call, not at build.
- AOT/trimming: the `[UnconditionalSuppressMessage]` at `OutcomeResponseFactory.cs:49-53`
  is a bare assertion, not a proof.

**Not a ship blocker** — all existing response types (`Outcome`, `Outcome<T>`,
`PagedOutcome<T>` by inspection) expose the factory. But the contract is
invisible to compile-time tools and LLM code generation.

### R3 — Null-deref on `default(Outcome)` at the EDA boundary (Tier 1 — **SHIP BLOCKER**)

`RetryClassifierMiddleware.MarkAsPoison` at `RetryClassifierMiddleware.cs:73-85`:

```csharp
var originalMessage = original.Errors.Count > 0 ? original.Errors[0].Message : null;
// ...
original.Errors.Count > 0 ? original.Errors[0].Cause : null
```

For `default(Outcome)`, `_initialized` is false so `IsSuccess` is false and
the middleware proceeds past the fast-path check at line 38. `PrimaryCategory`
returns `Critical`, so the DeadLetter branch executes. It then calls
`MarkAsPoison(reason, original)` — and `original.Errors` is `null` (the
record-struct default, because C# does not invoke `public Outcome()` on
`default`). Accessing `.Count` on `null` throws `NullReferenceException`.

**Attack vector.** Any consumer middleware / handler / misconfigured test
double that returns `default(Outcome)` instead of `Outcome.Success()` or
`Outcome.Failure(...)` now crashes the consumer worker with an NRE instead
of producing a structured failure. The primitive's new sentinel design
**explicitly allows** `default(Outcome)` to flow through `IsSuccess = false`;
downstream code must be defensive.

**Fix.** `var count = original.Errors?.Count ?? 0;` then gate on `count > 0`.
Also worth checking for the same pattern in `ConsumerObservabilityMiddleware.cs:120`
(`result.Errors[0].Message` — same NRE surface).

**This is the C1 ship gate.**

### R4 — `DomainEventDispatchBehavior` runs inside the transaction (Tier 2)

`DependencyInjection.cs:69-70` registers `TransactionBehavior` outer and
`DomainEventDispatchBehavior` inner. Dispatch therefore runs **before** the
transaction commits. Two implications:

1. **Positive path.** When the dispatcher is outbox-backed (writes to an
   `IOutboxWriter` that participates in the same DbContext), dispatch and
   commit are atomic — the standard transactional-outbox pattern. Safe.
2. **Failure path.** If a consumer binds a direct-to-bus `IDomainEventDispatcher`
   (e.g., pushes straight to an in-memory or Kafka producer), events are
   observable to external subscribers **before** the transaction commits.
   A subsequent commit failure rolls back the aggregate state but cannot
   un-publish the events. Partial inconsistency.

**Impact.** The framework does not prevent binding a non-outbox
`IDomainEventDispatcher`. The invariant "events iff commit" is a contract
imposed on consumers by convention, not by type.

**Not a ship blocker** — the framework ships an outbox dispatcher and that
is the documented path. But `IDomainEventDispatcher` should be annotated
with a written contract: "implementations MUST participate in the current
unit-of-work or defer publication to a post-commit handler."

### R5 — `IErrorPolicy.OnOutcome` default is no-op; traces are not classified (Tier 2)

`IErrorPolicy.cs:19` declares `void OnOutcome(IResult outcome) { }` — the
default is empty. No behavior in the pipeline invokes it after a failure,
and no framework-default decorator stamps `error.code` / `error.category` /
`error.correlation_id` on `Activity.Current`. `ConsumerObservabilityMiddleware`
sets `ActivityStatusCode.Error` with the first error **message** only
(`ConsumerObservabilityMiddleware.cs:119-121`). The primary category, which is
the determinant of retry/DLQ/HTTP mapping, never makes it onto the trace.

**Impact.** Failures are traceable via logs but are **not classified at the
trace level**. An operator querying "show me all `Concurrency` failures in
the last hour" has to reconstruct the category from the log message.

**Not a ship blocker.** Low-cost additive fix: a `TelemetryErrorPolicy`
decorator registered by default that tags `Activity.Current` on failure.

### R6 — Disposition-model fork in `MediatorConsumerDispatcher` (Tier 1 — **SHIP BLOCKER**)

`MediatorConsumerDispatcher.DispatchAsync` at `MediatorConsumerDispatcher.cs:49-55`:

```csharp
if (outcome.IsSuccess && outcome.Value is { } value)
    return value;

var reason = outcome.Errors.Count > 0
    ? $"Pipeline returned {outcome.Errors[0].Code} ({outcome.Errors[0].Category})."
    : "Pipeline returned failure with no errors.";
return MessageDispatchResult.DeadLetter(reason);
```

Every non-success Outcome from the mediator is **unconditionally**
converted to `MessageDispatchResult.DeadLetter`. This bypasses
`IConsumerRetryPolicy.Classify` entirely at the ingress.

**Consequence.** A transient `Unavailable` (broker hiccup, upstream 503) or
`Concurrency` failure from the pipeline — both categories that the ratified
retry table classifies as `RetryWithBackoff` — is immediately DLQ'd at
layer 0 of the consumer. The `RetryClassifierMiddleware` never sees them
because they are intercepted by the dispatcher before the middleware chain
runs, in consumer-host implementations that route through
`MediatorConsumerDispatcher` as the handler invocation point.

**Also:** the dispatcher's `catch (Exception ex)` at
`MediatorConsumerDispatcher.cs:41-47` DLQs every escape from
`ExceptionHandlingBehavior`. If a cancellation race produces an
`AggregateException` (not `OperationCanceledException`) at the top of the
pipeline, it becomes a permanent DLQ rather than a requeue.

**Relatedly — R11.** `MessageDispatchResult` (`Success/Retry/RetryDelay/Reason/Exception`)
and `RetryDecision` (`Action/DelayHint/Reason`) are two parallel disposition
models in the same framework. They do not compose; `MediatorConsumerDispatcher`
does not invoke any `IConsumerRetryPolicy` to produce the `DeadLetter`.

**Fix (both R6 and R11).** `MediatorConsumerDispatcher` must consult the
registered `IConsumerRetryPolicy` on failure outcome and translate its
`RetryDecision` into `MessageDispatchResult`:

- `RetryAction.RetryWithBackoff` → `MessageDispatchResult.RetryLater(delay, reason)`
- `RetryAction.DoNotRetry | DeadLetter` → `MessageDispatchResult.DeadLetter(reason)`

Without this translation, the consumer pipeline's retry brain is a no-op
for anything that reaches mediator — meaning most of the actual workload.

**This is the C2 ship gate.**

### R7 — In-memory `OutcomeIdempotencyStore` is not cluster-safe (Tier 2)

`OutcomeIdempotencyStore.cs:16-17` is `ConcurrentDictionary`-backed. A
second process running the same service has an independent dictionary;
`IIdempotencyReservation.IsOwner` can be true on two processes simultaneously
for the same key. L1 command-level idempotency becomes at-most-once **per
process**, not per system.

**Impact.** Production clustered deployments MUST bind a distributed store.
This is a framework-provided reference implementation, not the production
default — but the documentation should be explicit about when it is unsafe.

### R8 — `OutcomeJsonSerializerContext` closed over 5 types (Tier 2)

Source-generated for `Outcome<string>`, `Outcome<int>`, `Outcome<long>`,
`Outcome<Guid>`, `Outcome<bool>`. Any consumer `T` outside this set falls
back to reflection-based STJ at `OutcomeIdempotencyStore.Serialize`
(`OutcomeIdempotencyStore.cs:83-90`). Two costs:

- AOT trim failure on consumer `T` unless the consumer ships its own
  `JsonSerializerContext`.
- Per-serialize reflection cost on idempotency replay writes.

**Documented gap, not a bug.** Consumer contract: ship your own context
for domain `T`s.

### R9 — `DefaultErrorPolicy` translator surface is thin (Tier 2)

`DefaultErrorPolicy.HandleException` (`DefaultErrorPolicy.cs:18-36`) maps
4 exception types (`ConcurrencyConflictException`, `UnauthorizedAccessException`,
`TimeoutException`, `NotImplementedException`) and collapses the rest to
`CriticalUnknown`. Known gaps:

- `DbUpdateException` with unique-constraint SQLSTATE → silently `CriticalUnknown`
  instead of `PersistenceUniqueViolation` (the catalog code exists but is
  unpopulated).
- Transient `DbException` / `MongoConnectionException` / `SocketException` →
  `CriticalUnknown` (DLQ) instead of `PersistenceTransient` (`Unavailable`,
  retryable).

**Impact.** Real transient DB hiccups from EF/Mongo get DLQ'd instead of
retried. The wire category is wrong for a meaningful subset of production
failures.

**Not a ship blocker.** Consumer applications can register their own
`IErrorPolicy`. But the default is lossy.

### R10 — `Dsr.Architecture.Result` namespace hosts the `Outcome` model (Tier 1)

*Status:* Unresolved from `OutcomeAuditReport.md §3.6`.

The package, assembly, and root namespace are still `Dsr.Architecture.Result`.
The model inside is `Outcome`. LLM code generation will predictably hallucinate
a `Result` type on `using Dsr.Architecture.Result;` — especially given
`ResultMigrationPlaybook.md` and similarly named docs in the refactor history.

**Impact.** AI-usability hazard. Not a correctness defect.

### R11 — See R6.

### R12 — Stored `Exception Cause` retention (Tier 2)

`Error.Cause` is `[JsonIgnore] Exception?` — kept for diagnostics, not for
the wire. In-memory idempotency replay holds the full `IResult` by reference
(`OutcomeIdempotencyStore.cs:66-67`). Failure Outcomes in the store therefore
keep the live `Exception` (with its captured stack, locals, and potentially
large `InnerException` graph) alive for the TTL of the reservation — default
1 hour. In fan-out scenarios (thousands of concurrent failures replayable
from cache) this can retain meaningful heap.

**Not a ship blocker.** Observe RSS under failure storms in staging.

### R13 — `PoisonVerdict` orthogonal to `ErrorCategory` (Tier 2)

`IPoisonClassifier.Classify` returns a `PoisonVerdict(bool IsPoison, string? Reason)`
that runs ahead of `IConsumerRetryPolicy.Classify`. Today the retry policy's
own `Critical → DeadLetter` branch overlaps with most IsPoison = true
verdicts. One concept, two representations. No correctness defect — just
surface overlap that will drift over time.

---

## 4. Hidden Failure Modes — Targeted Review

### 4.1 Concurrency

- `IdempotencyBehavior` retries on `ConcurrencyConflictException` with
  bounded jittered backoff; reservation disposal is in `finally` — dispose
  is exactly-once per reservation (idempotent via `_disposed` flag at
  `OutcomeIdempotencyStore.cs:97,122`). **Safe.**
- `OutboxDispatcher` uses `LeasePendingAsync` with a time-bounded lease; two
  dispatcher instances competing for the same batch rely on the store's
  atomic lease semantics. Not audited here; contract documented.
- `TransactionBehavior.TryExtract` walks up to 8 levels of exception wrapping
  (`AggregateException`, `TargetInvocationException`, `InnerException`) — if
  a UoW implementation wraps signals more than 8 deep, the signal is lost
  and the exception collapses into `CriticalUnknown`. Low-probability.

### 4.2 Partial failures

- **Outbox write + bus publish:** outbox-backed dispatcher writes in the
  same DbContext → atomic with aggregate mutation. Direct-to-bus dispatcher
  (R4) is a partial-failure surface.
- **Idempotency reservation + handler invocation:** owner reservation
  completes the store only after the handler returns (`IdempotencyBehavior.cs:71-72`).
  A crash between handler return and `CompleteAsync` leaves the reservation
  in the "placeholder, not-yet-completed" state; a retry from the next
  caller sees `IsOwner = false, Existing = null` and short-circuits to
  `OutcomeResponseFactory.ForResponse<TResponse>(null!)` — null-deref on
  `reservation.Existing!`. **This is a real edge case** (IdempotencyBehavior.cs:68).
  The bang operator hides the risk; in practice the store expires the
  placeholder at TTL, but a caller racing within TTL sees an NRE.
- **EDA at-least-once → exactly-once handler:** inbox dedup (`TryRecordProcessedAsync`)
  and the handler invocation are not transactional with each other in the
  default configuration. A crash between dedup record and handler commit
  produces a handler-never-ran outcome that the inbox thinks it ran. The
  middleware docs acknowledge this implicitly — "effective exactly-once"
  not "exactly-once".

### 4.3 Serialization edges

- `OutcomeJsonSerializerContext` closed set (R8).
- `Error.Cause` is `[JsonIgnore]` — diagnostics stay in-process, wire payload
  is catalog-only. **Correct and verified.**
- `OutcomeIdempotencyStore.Serialize` uses `GetType()` at dispatch time; a
  caller passing a boxed `IResult` with a derived type not in the source-gen
  context silently reflects.
- Record-struct round-trip: the `public Outcome()` parameterless ctor exists
  for STJ; on deserialization of a manually-crafted JSON with zero fields,
  `_initialized` is set true (ctor runs), `Errors = ImmutableArray<Error>.Empty`,
  `IsSuccess = true`. **Hostile-payload concern:** if an attacker can inject
  an empty Outcome JSON into a caller-trusted channel, the deserialized
  Outcome is "success with default Value". Mitigated by the fact that all
  ingress points deserialize into an envelope type, not directly into
  Outcome. But the round-trip contract (success iff `Errors.Count == 0`
  without proof of producer identity) is thin.

### 4.4 Cancellation

- `OperationCanceledException` is rethrown by `ExceptionHandlingBehavior`
  and `TransactionBehavior`. `MediatorConsumerDispatcher` special-cases
  cancellation before the generic `catch (Exception)`. **Consistent across
  the pipeline.**
- Cancellation during `IdempotencyBehavior.Task.Delay` propagates; the
  reservation is disposed via `finally`. **Safe.**
- Cancellation during `OutboxDispatcher.ProcessBatchAsync` leaves leased
  records; the lease expires and another dispatcher picks them up.

---

## 5. AI Usability — Handler Generation

**Can an LLM generate a correct `ICommand<Outcome<T>>` handler on the first
try?** Evaluation against the current state:

- `Outcome<T>.Success(value)` / `Outcome<T>.Failure(error)` — unambiguous. ✓
- Catalog-backed `Error.From(code, category, message)` — single factory;
  LLMs default to it. ✓
- `ErrorCategory` enum is closed and semantic. LLMs pattern-match correctly. ✓
- `ValidationCollector.Against.Ensure(...)` — reads like FluentValidation;
  no surprises. ✓

Remaining ambiguities:

- **Namespace/model mismatch** (R10). LLMs will import
  `Dsr.Architecture.Result` and then write `return Result.Success(x);` which
  does not compile. This is the single highest-yield AI-usability fix
  outstanding.
- `Outcome<T>` vs non-generic `Outcome`. LLMs occasionally emit
  `return Outcome.Success();` when the response type is `Outcome<Unit>`.
  The reflection factory at `OutcomeResponseFactory` catches the mismatch
  at runtime, but not at generation time. A Roslyn analyzer (empty slot
  `DSR0003`) would close this.
- Positional `Error(Code, Category, Message, Cause)` ctor is still public.
  LLMs sometimes emit positional construction and then swap Category and
  Message by position. `Error.From(...)` is strictly safer.
- `CorrelationId` is a `string` with `""` as "none". LLMs may fabricate
  Guid strings. The doc on `IResult.CorrelationId` says "inherited at ingress;
  never fabricated" — correct, but relies on docs rather than type.
- Async bridge: `OutcomeExtensions` has `ValueTask` overloads; handlers that
  return `Task<Outcome<T>>` cannot fluent-chain without `.AsTask()` boxing.

**AI-readiness score (current state): 7.5/10.** Closing R10 and adding a
`DSR0003` factory analyzer would move this to 9.

---

## 6. End-to-End Trace — Traceability and Classifiability

For a command `Domain → Application → Persistence → EDA → API`, the
current observability surface:

| Stage | Classifiable? | Notes |
|---|---|---|
| Domain (aggregate mutation) | ✗ | Domain emits events, not traces. Correct — domain is pure. |
| Application (pipeline) | partial | `telemetry.PipelineExceptions` / `PipelineRollbacks` / `IdempotencyReplays` / `DomainEventsDispatched` are counters with bounded tags (`request`, `correlationId`). No span-level `error.code`/`error.category`. See R5. |
| Persistence | partial | Failures collapse to `CriticalUnknown` for most shapes. See R9. |
| EDA producer | ✓ | `OutboxDispatcher` sets activity status + tags with message metadata and publish duration. |
| EDA consumer | partial | `ConsumerObservabilityMiddleware` sets activity status + first error message. No `error.category` tag. |
| API | ✓ | `OutcomeHttpStatusMap` is total; `OutcomeProblemDetailsMapper` emits RFC 7807 with extension members `code`, `category`, `correlationId`. |

**Every failure can be traced.** Not every failure can be *classified at the
trace level* — that requires R5.

---

## 7. Final Production Readiness Verdict

**CONDITIONAL PRODUCTION-READY.** The system is deterministic enough to
ship once the two ship gates close:

1. **C1 (R3)** — Null-safe guard in `RetryClassifierMiddleware.MarkAsPoison`
   and defensive read in `ConsumerObservabilityMiddleware` error-message
   access. Trivially fixable.
2. **C2 (R6 + R11)** — `MediatorConsumerDispatcher` must consult
   `IConsumerRetryPolicy` before returning `MessageDispatchResult`.
   Translating between the two disposition models is a narrow change
   localized to the dispatcher.

After C1 and C2 close:

- Tier 0 invariants (§2.1, §2.2, §2.3) are verifiably true.
- Retry + idempotency + DLQ form a closed, deterministic system
  driven by one enum and one ratified table.
- Observability covers every layer at counter granularity and every I/O
  crossing at span granularity. Classification-at-trace (R5) is a
  non-blocking hardening item.
- AI usability is acceptable; the namespace rename (R10) is strongly
  recommended before the next public major.

**Soft conditions** (documented, not blocking):

- S1 (R7) — bind distributed `IIdempotencyStore` in clustered prod.
- S2 (R8) — ship consumer `JsonSerializerContext` for AOT.
- S3 (R9) — register an application-specific `IErrorPolicy` for provider-
  specific exception shapes.

**Residual hardening backlog** (tracked, not blocking): R1 (transactional
signal), R2 (reflection factory / `DSR0003` analyzer), R4 (dispatcher
contract), R5 (telemetry decorator), R12 (Cause retention), R13 (poison
orthogonality).

---

### Decision Log

- C1, C2 are derived REJECT conditions under §J Step 4 because they surface
  known-at-audit-time defects the Tier 0 fixes did not close. They are
  correctness defects (R3) and pipeline-consistency defects (R6/R11),
  respectively — Section D priorities 1 and 3.
- R1, R2, R10 remain as in the previous audit. They are Tier 1 and
  accepted as *un-closed* but justified, per the original CONDITIONAL
  APPROVE.
- R4 upgraded from implicit to explicit: the positioning of
  `DomainEventDispatchBehavior` inside `TransactionBehavior` is correct
  for the outbox pattern and incorrect for a direct-bus pattern. The
  framework ships the outbox; the contract on `IDomainEventDispatcher`
  must be written.
- R5, R9, R13 are advisory.

### Skill Decision Summary

| Skill | Decision | Scope |
|---|---|---|
| governance/abstraction-leakage-detector | APPROVE | No provider leakage into `Outcome`, `Error`, `ErrorCatalog`. |
| governance/dependency-direction-enforcer | APPROVE | Dependencies flow inward through the pipeline. |
| governance/concurrency-safety | APPROVE with note on R3 | Bounded retries, finally-dispose, no sync-over-async. |
| governance/over-engineering-guard | APPROVE | Functional surface restrained; no `SelectMany`/LINQ comp. |
| governance/test-contract-enforcer | n/a | Out of scope. |
| api-contract/public-surface-diff | APPROVE | V1 retry removed; public surface narrowed. |
| api-contract/breaking-change-pipeline | APPROVE | Deprecation pipeline executed by removal. |
| persistence/provider-convergence | PROPOSE on R9 | DefaultErrorPolicy translator set is thin. |
| persistence/expression-translation-safety | n/a | Out of scope for this audit. |
| performance/compiled-query-stability | n/a | Out of scope. |
| performance/cache-correctness | APPROVE | Idempotency store TTL + dispose semantics verified. |
| distributed-systems/event-contract-stability | APPROVE | `PrimaryCategory` precedence stabilizes contract. |
| distributed-systems/failure-mode-validator | **REJECT on R3, R6** | `default(Outcome)` NRE; dispatcher bypasses retry policy. |
| observability/observability-standards | PROPOSE on R5 | No `error.code`/`error.category` at span level. |
| ai-usability/api-design-standards | PROPOSE on R10 | Namespace/model name mismatch. |
| ai-usability/cognitive-load-budget | PROPOSE on R11 | Two disposition models in the same package. |
| architecture/system-simplifier | PROPOSE on R11, R13 | Fold `PoisonVerdict`; unify disposition. |
| evolution/feature-flag-lifecycle | APPROVE | No flag residue. |
| evolution/api-currency-verifier | PROPOSE on R10 | Namespace currency. |

**Overall:** `CONDITIONAL_APPROVE` pending C1 (R3) and C2 (R6/R11). All
other residual risks are accepted as backlog with documented operator
contracts.
