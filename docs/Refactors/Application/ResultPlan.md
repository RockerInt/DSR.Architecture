# Dsr.Architecture.Result — Ecosystem Evolution Plan

**Input:** `docs/Refactors/Application/ResultReview.md`
**Scope:** the entire framework (Domain, Application, Persistence, Specifications, EDA, Observability, API boundary, analyzers).
**Audience:** Framework Guardian, downstream consumer teams, and the release manager of the next major bump.

This is not a summary of the review. This is the **system-level plan** that treats the Result module as the symptom and the framework as the patient.

---

## 1. Core Architectural Failures

These are the *philosophical* mistakes that produced the module's surface issues. The module is the evidence; the failures are the cause.

### F1 — "Result as DTO" instead of "Result as a category"

The module treats `Result` as a **payload envelope** (status, messages, value) rather than as a **categorical data type** (success-xor-failure, composable, closed). DTO thinking produced mutable setters, two parallel error shapes, HTTP-flavored status codes, and implicit conversions — all of which are natural for a transport object and fatal for a control-flow primitive. A Result type is a *monad with a dual error channel*, not a response envelope.

### F2 — Missing layer ownership for "outcome"

The codebase has one name — `Result` — doing four jobs: a domain outcome, an application outcome, a transport outcome, and a carrier for paging metadata. Because no layer *owns* the concept, every layer imposes its own needs on a single shared class. This is the root cause of `ResultStatus` containing `Created`, `NoContent`, `Forbidden`, and `Unavailable` — REST stamped its vocabulary onto a domain primitive because nothing stopped it.

### F3 — Inverted dependency direction for cross-cutting concerns

Cardinal Rule 1 says dependencies flow inward. The Result module imports nothing, which *looks* compliant, but in practice forces *outer* layers to flow outward to rehydrate missing context (FluentValidation adapter, ProblemDetails, OTel enrichment, retry classifier). Each consumer rebuilds the bridge, and cross-provider parity (Cardinal Rule 4) silently degrades. The real violation is not a `using` statement — it is **the absence of mandatory integration seams**.

### F4 — Exceptions and Results treated as interchangeable channels

The framework tolerates both control-flow mechanisms simultaneously. `ValidationBehavior` throws `ValidationException`; handlers return `Result`; `ExceptionHandlingBehavior` catches and converts. Two channels, two vocabularies, two retry policies, two serialization paths. DDD is explicit that invariants are enforced by the aggregate, but the framework has never decided whether a violated invariant produces an `Error` or a `DomainException`. The `TryCatch` project's existence is the tell — we have a dedicated module whose purpose is reconciling the two channels.

### F5 — Weak typing where the domain demands discriminated unions

`ResultStatus` is an *open enum* used as a *closed sum type*. `Error.Code` is `string` used as an *identity*. `ErrorMessages: IEnumerable<string>` is *unstructured data* used as *telemetry payload*. Every one of these would be a `sealed record` hierarchy or a catalog constant in a type-disciplined design. Weak typing is the root cause of free-text error codes, regex-based retry classifiers, and "works until it doesn't" ProblemDetails mappers.

### F6 — No applicative validation model

The framework needs two validation shapes: *short-circuit* (monadic) for sequential preconditions, and *accumulate* (applicative) for independent invariants. `ValidationCollector` accumulates, but the handler-level composition is purely imperative (guard clauses). There is no type that expresses "collect all errors across independent branches, short-circuit only at sequencing boundaries". The absence forces handlers to choose between noisy partial validation and silent first-error truncation.

### F7 — Observability treated as caller responsibility

`CorrelationId` lives on the Result, but enrichment — spans, metrics, structured logs — is performed by whoever remembers. In a framework the size of Dsr.Architecture, "whoever remembers" means "eventually nobody on the page that matters". Observability must be a pipeline invariant, not a discipline.

### F8 — Wire format assumed to be System.Text.Json at rest

`[JsonInclude]` + `protected set` + `IEnumerable<Error>` + polymorphic subclasses (`PagedResult<T>`) indicate that serialization was bolted on with the shape of the in-memory type taken as given. Wire format should be a **derived contract** with an explicit versioning policy (source-generated `JsonSerializerContext`, `[JsonDerivedType]`, AOT-safe), not a side effect of property attributes. This is a special case of F1 — treating the Result as a DTO means whatever STJ decides is the contract.

### F9 — AI-usability was aspirational, not designed

`CLAUDE.md §D.5` elevates AI usability to a first-class concern, but the module fails every property that matters: ambiguous implicit conversions, dual error shapes that an LLM has to learn by reading handlers, unstructured error codes that cannot be enumerated from the type system, and no `Match(...)` exhaustion that would let an LLM prove it handled every case. An AI-hostile API is also a human-hostile API; the module is unfriendly to both.

### F10 — No single owner of the "failure lifecycle"

From the moment a failure is raised (validation, invariant, persistence, integration, transport) to the moment it becomes telemetry and an HTTP response, the failure passes through 6–8 components. None of them own the full lifecycle, and none of them see the full shape. This is why redaction, i18n, retry-classification, and idempotency keying are all implemented ad-hoc per consumer.

---

## 2. Systemic Impact Analysis

The review enumerated integration gaps. This section maps each failure to the *production risk* it creates in each layer.

### 2.1 Application layer (MediatR behaviors)

- **Broken today:** `ValidationBehavior` throws while handlers return `Result`. `TransactionBehavior` likely rolls back on exception only, not on `IsFailure` — meaning a returned-but-failing Result can commit a partial write. `IdempotencyBehavior` uses `ErrorMessages` or `Errors` inconsistently as the cache key shape, risking replay of different envelope shapes for the same logical outcome.
- **Production risk:** committed partial writes on failed Results (data corruption, T0 incident class). Duplicate command execution when idempotency replay returns a differently-shaped failure envelope than the first attempt.
- **Hidden coupling:** every behavior knows the layout of `Result` (which field holds errors, which status means "rollback"). That knowledge is duplicated eight times in `Behaviors/`.

### 2.2 Domain layer

- **Broken today:** invariants throw `DomainException`. `Error`/`Result` live in an outer package (`Dsr.Architecture.Result`) that Domain references. The direction is fine, but the *semantics* are: `DomainException` is the enforcement tool while `Error`/`ValidationCollector` are the reporting tool. Which is canonical? Nobody has decided.
- **Production risk:** aggregates silently choose one channel — the next maintainer adds the other and now both coexist in the same aggregate. Exception-driven invariants cannot participate in applicative validation (they short-circuit the CLR stack).
- **Hidden coupling:** `Domain → Result` is acceptable. `Domain → DomainException → Application translator` creates a second path that must stay in sync. Two paths, one contract, zero guards.

### 2.3 Persistence (EF Core, MongoDB, Dapper)

- **Broken today:** provider exceptions (`DbUpdateConcurrencyException`, `MongoConnectionException`, `SqlException`, unique-constraint violations) reach the `ExceptionHandlingBehavior` as raw exceptions and are flattened to strings. The framework advertises cross-provider parity (Cardinal Rule 4); it delivers divergent string representations of the same logical failure.
- **Production risk:** retry policies that branch on message regex. Dashboard aggregations keyed by unstable strings. An EF transient becomes a Mongo non-transient in metrics because the string doesn't match.
- **Hidden coupling:** consumer services encode provider choice into their retry logic because the Result cannot tell them `IsTransient`. The framework's value proposition (provider-agnostic persistence) is eroded at the failure boundary.

### 2.4 Specification pattern

- **Broken today:** `persistence/expression-translation-safety` skill exists because specs fail at translation time with provider-specific exceptions. The Result pipeline has no `Error.Category = Integration` representation, so a spec translation failure looks identical to a domain validation failure in the envelope.
- **Production risk:** consumer code that retries on validation (never retry) will also retry on translation failures (never succeed). Observability dashboards cannot distinguish "unsupported spec" from "bad user input".
- **Hidden coupling:** the spec evaluator must throw to surface translation failure, coupling Specifications back to exceptions — contradicting the Result-first direction.

### 2.5 Distributed systems (EDA, idempotency, retries)

- **Broken today:** retry classifier has no deterministic input. `IErrorPolicy` exists (`src/Dsr.Architecture.Application/Abstractions/IErrorPolicy.cs`) but its decisions are only as good as the unstructured inputs it receives. Idempotency cache stores `IResult` envelopes with mutable collections and polymorphic JSON — replay reliability is accidental.
- **Production risk:** retry storms on permanent failures. Silent non-retries on transient failures. Duplicate side effects when idempotency replay deserializes a zeroed-out envelope (see JSON round-trip bug in the review).
- **Hidden coupling:** Kafka consumer pipeline (`Dsr.Architecture.Infrastructure.EDA.Providers.Kafka`) must know the internal shape of `Result` to reach a retry decision. When Result changes, Kafka breaks.

### 2.6 Observability

- **Broken today:** `Activity.SetStatus` and `RecordException` are optional; `ILogger` scope enrichment is optional; `dsr.result.outcome` metrics do not exist. Each service invents its own enrichment, and differences show up as noise in dashboards.
- **Production risk:** on-call pages without actionable context. Traces with `Unset` status on failed requests. Metric cardinality explosions when free-text error strings leak into tag values.
- **Hidden coupling:** OTel tag schema is implicit and per-service — a central dashboard cannot aggregate. SLOs become per-service, not per-framework.

---

## 3. Target Result Architecture

One mental model for the entire framework. Every layer reads from the same page.

### 3.1 The conceptual model (non-negotiable)

```
              ┌──────────────────────────────────────────────────┐
              │                  Outcome<T>                      │
              │                                                  │
              │   Success(T value, CorrelationId)                │
              │       ────────── xor ──────────                  │
              │   Failure(ErrorSet errors, CorrelationId)        │
              │                                                  │
              │   Closed sum type. No third state. No mutation.  │
              └──────────────────────────────────────────────────┘
                                   │
                     ┌─────────────┴─────────────┐
                     │                           │
                     ▼                           ▼
              Domain outcome                Transport outcome
              (invariants, policies)       (API edge, ProblemDetails)
              No HTTP vocabulary.          Owns HTTP vocabulary.
              Uses ErrorCategory.          Translates ErrorCategory → status.
```

*(Naming note: the ecosystem currently uses `Result`. The model's intent is unchanged; rename is optional but recommended because `Result` is overloaded industry-wide and a clean name makes the old/new coexistence trivially greppable. If we keep `Result`, we must keep the namespace change obvious.)*

### 3.2 Layer ownership of the Outcome concept

| Layer              | Owns                                                                                     | Forbidden from                                                                   |
| ------------------ | ---------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------- |
| **Domain**         | Producing `Error(Code, Category ∈ {Validation, BusinessRule, Conflict, NotFound})`       | Knowing HTTP, retry, or serialization                                            |
| **Application**    | Composing Outcomes via pipeline behaviors; classifying exceptions to `Error`              | Defining new `ErrorCategory` values; defining wire schema                        |
| **Persistence**    | Mapping provider exceptions → `Error(Category ∈ {Concurrency, Conflict, Unavailable, Integration, Critical})` | Throwing from repository methods once the Outcome surface is enabled |
| **EDA**            | Reading `Error.Category` for retry/DLQ decisions                                          | Pattern-matching on `Error.Message`                                              |
| **Observability**  | Enriching spans/metrics/logs from the failure envelope, once per pipeline hop             | Generating new error codes or interpreting messages                              |
| **API edge**       | Mapping `ErrorCategory` → HTTP status + ProblemDetails shape                              | Leaking HTTP codes upward into Application or Domain                             |

### 3.3 Result module's scope — what it MUST and MUST NOT do

**MUST:**

1. Be a closed sum type: success XOR failure, no third state, no mixed state.
2. Be immutable by construction (`readonly struct` / `sealed record`). No post-construction mutation path exists.
3. Expose a single error shape: `Error` (structured, categorized, code-catalogued).
4. Offer a complete functional surface: `Map`, `Bind`, `Ensure`, `Tap`, `TapError`, `Match`, `Recover`, `Try`, `Combine`, plus async overloads and `Task<Result<T>>` extensions.
5. Carry `CorrelationId` as a first-class field.
6. Carry an optional `Exception? Cause` channel, never serialized by default.
7. Ship a stable wire contract: source-generated `JsonSerializerContext`, explicit polymorphism, AOT-safe.
8. Provide `ErrorCategory` classifications sufficient to drive retry, HTTP mapping, and telemetry decisions deterministically.

**MUST NOT:**

1. Know about HTTP status codes. Ever.
2. Know about MediatR, EF, Mongo, Kafka, OpenTelemetry, or any integration.
3. Expose implicit conversions between `T` and `Result<T>`.
4. Expose mutable state (`set`, `protected set`, mutable dictionaries, mutable collections).
5. Expose `object?` accessors that box value types.
6. Define `Error.Code` as a free string — codes are catalog-backed `ErrorCode` values.
7. Accept `IEnumerable<Error>` as the failure shape — it accepts `IReadOnlyList<Error>` materialized once.
8. Throw from any method on the happy path.

### 3.4 Non-negotiable invariants

**I1.** For any `Result<T>`, exactly one of `{IsSuccess, IsFailure}` is true. There is no "success with errors" or "failure with value".

**I2.** A `Result<T>` instance cannot be mutated after construction. `Map`/`Bind` return new instances.

**I3.** Every `Error` carries a catalog-resolved `ErrorCode`. Construction with a string literal code is a compile-time analyzer error inside the framework.

**I4.** `Error.Category` is a closed enum. Adding a value is a T3 change (`CLAUDE.md §B`).

**I5.** Persistence providers do not throw to callers through repository methods. Exceptions are captured and translated at the provider boundary.

**I6.** Application handlers do not throw business failures. Exceptions leaving a handler are always unexpected (bugs, cancellation, infrastructure) and are handled by `ExceptionHandlingBehavior` into a `Result.Critical` or `Result.Unavailable`.

**I7.** The API edge is the only place `HttpStatusCode`, `ProblemDetails`, or `IActionResult` may reference `ErrorCategory`.

**I8.** `CorrelationId` flows from `ICorrelationContext` at ingress; every Result produced downstream inherits it. Behaviors do not fabricate new correlation IDs.

**I9.** Serialization round-trip is a contract, not an implementation detail. A Result serialized at hop N and deserialized at hop N+1 is byte-for-byte equal to its pre-serialization representation (modulo non-serialized `Cause`).

**I10.** The failure envelope is cardinality-bounded: `Errors.Count ≤ 128` (or a configured ceiling). Unbounded failure sets are a metric tag bomb.

---

## 4. Integration Blueprint

Contracts, data flow, and responsibility boundaries. One seam per concern; seams are mandatory, not optional.

### 4.1 Application layer

**Contract — Pipeline generic constraints:**

```csharp
public sealed class ValidationBehavior<TRequest, TResponse>
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest  : IRequest<TResponse>
    where TResponse : IResult                       // constrained; non-Result handlers rejected at build
```

**Data flow for a command:**

```
Ingress (HTTP) ──► CorrelationContext enrichment ──► AuthorizationBehavior
  │
  ▼
ValidationBehavior  ──► [Invalid] ──► Result.Invalid(errors)  ──► (no transaction; no handler; telemetry; ProblemDetails)
  │
  ▼
IdempotencyBehavior ──► [Replay] ──► Result from cache (byte-exact)
  │
  ▼
TransactionBehavior ──► begin tx
  │
  ▼
Handler ──► Result<T>
  │
  ▼
TransactionBehavior ──► commit if IsSuccess, rollback if IsFailure
  │
  ▼
DomainEventDispatchBehavior ──► dispatch only on IsSuccess
  │
  ▼
MetricsBehavior + LoggingBehavior ──► enrich from Error.Category / Code
  │
  ▼
ExceptionHandlingBehavior (outermost) ──► any uncaught Exception ⇒ IErrorPolicy.Classify(ex) ⇒ Result.Failure(error)
```

**Responsibility boundaries:**

- `ValidationBehavior`: produces `Result.Invalid(errors)` via `FluentValidationAdapter`. Never throws.
- `AuthorizationBehavior`: produces `Result.Unauthorized`/`Result.Forbidden`. Never throws.
- `TransactionBehavior`: **commits on `IsSuccess` only**. This is a breaking semantic change from today's exception-driven rollback.
- `IdempotencyBehavior`: caches the *materialized wire envelope* (post source-gen JSON). Key = `(command-type, idempotency-key)`. Replay returns the envelope verbatim.
- `DomainEventDispatchBehavior`: no events dispatched on failure. Today this is probably correct but undocumented — document it.
- `ExceptionHandlingBehavior`: **outermost**. Only `OperationCanceledException` passes through. Everything else → `IErrorPolicy.Classify(ex)` → `Result`.

**`IErrorPolicy`** (already defined at `src/Dsr.Architecture.Application/Abstractions/IErrorPolicy.cs`) is the single exception-to-Error classifier. It is registered once, overridable per-service, and its contract is *frozen*:

```csharp
ErrorPolicyDecision FromResult(IResult result);        // retry/DLQ/terminal
ErrorPolicyDecision HandleException(Exception ex);     // classify unknown exception
ErrorPolicyDecision HandleDomainException(DomainException ex);
ErrorPolicyDecision HandleDomainError(Error err);
```

### 4.2 Infrastructure — Persistence

**Contract:**

```csharp
public interface IWriteRepository<TId, TAggregate>
    where TAggregate : IAggregateRoot<TId>
{
    ValueTask<Result<TAggregate>> AddAsync(TAggregate a, CancellationToken ct);
    ValueTask<Result> UpdateAsync(TAggregate a, CancellationToken ct);
    ValueTask<Result> RemoveAsync(TId id, CancellationToken ct);
}
```

**Exception → Error mapping (per-provider, deterministic):**

| Provider exception                            | Error.Code (catalog)               | Error.Category |
| --------------------------------------------- | ---------------------------------- | -------------- |
| `DbUpdateConcurrencyException`                | `dsr.persistence.concurrency`      | Concurrency    |
| `DbUpdateException` w/ unique-index violation | `dsr.persistence.unique_violation` | Conflict       |
| `SqlException` w/ transient numbers           | `dsr.persistence.transient`        | Unavailable    |
| `MongoCommandException` w/ DuplicateKey       | `dsr.persistence.unique_violation` | Conflict       |
| `MongoConnectionException`                    | `dsr.persistence.transient`        | Unavailable    |
| `MongoWriteException` w/ `WriteConflict`      | `dsr.persistence.concurrency`      | Concurrency    |
| Dapper `SqlException` transient               | `dsr.persistence.transient`        | Unavailable    |
| Anything else                                 | `dsr.persistence.unknown`          | Critical       |

**Test invariant (cross-provider parity per Cardinal Rule 4):** the *conformance suite* must assert that identical logical failures produce identical `(Code, Category)` pairs across EF, Mongo, and Dapper. Any drift is a T0 REJECT.

### 4.3 Infrastructure — Specification

Specifications return `Result<IReadOnlyList<T>>` at evaluation time. Translation errors are captured:

```csharp
ValueTask<Result<IReadOnlyList<T>>> QueryAsync<TId, T>(
    ISpecification<TId, T> spec, CancellationToken ct);
```

Translation failure → `Error(Code: dsr.spec.translation_failed, Category: Integration, Cause: ex)`.

### 4.4 EDA — retry and DLQ

**Retry classifier contract (consumer pipeline):**

```csharp
public enum RetryDecision { Retry, Deadletter, Terminate }

public interface IConsumerRetryPolicy
{
    RetryDecision Classify(IResult result, int attempt);
}
```

**Mapping:**

- `Category ∈ {Unavailable, Concurrency}` → `Retry` (with backoff).
- `Category ∈ {Validation, BusinessRule, Conflict, NotFound, Unauthorized, Forbidden}` → `Deadletter` (poison message or user-visible).
- `Category = Integration` → `Retry` up to N attempts, then `Deadletter`.
- `Category = Critical` → `Deadletter` and page.

**Idempotency replay:** `IIdempotencyStore` stores the *JSON-source-generated* envelope. Replay `IResult` is re-hydrated via the source generator context. Key stability is guaranteed by `I9`.

### 4.5 Observability

**Pipeline invariant:** exactly one enrichment hop per pipeline.

```csharp
internal static class OutcomeTelemetry
{
    public static void Annotate(IResult result, Activity? activity, ILogger logger, ICounter<long> outcomeCounter)
    {
        if (result.IsSuccess)
        {
            activity?.SetStatus(ActivityStatusCode.Ok);
            outcomeCounter.Add(1, new("status","success"));
            return;
        }

        var e = result.Errors[0];
        activity?.SetStatus(ActivityStatusCode.Error, e.Message);
        activity?.SetTag("dsr.error.code",     e.Code.ToString());
        activity?.SetTag("dsr.error.category", e.Category.ToString());
        if (e.Cause is not null) activity?.RecordException(e.Cause);

        outcomeCounter.Add(1,
            new("status","failure"),
            new("category", e.Category.ToString()),
            new("code", e.Code.ToString()));   // bounded-cardinality by I10 + closed catalog

        logger.LogWarning("Outcome failure {ErrorCode} {ErrorCategory} {CorrelationId}",
            e.Code, e.Category, result.CorrelationId);
    }
}
```

**Metric:** `dsr.application.outcome` (counter) with tags `{status, category, code, handler}`. Cardinality is bounded because `code` is a catalog-closed set.

**Log schema:** `error.code`, `error.category`, `error.severity`, `correlation.id` as structured fields. Nothing else is allowed to differ per-service.

### 4.6 API edge

Single mapper, single package (new `Dsr.Architecture.Api` or existing adapter):

```csharp
(int Status, string Title) Map(ErrorCategory c) => c switch
{
    Validation   => (400, "Validation failed"),
    Unauthorized => (401, "Unauthorized"),
    Forbidden    => (403, "Forbidden"),
    NotFound     => (404, "Not found"),
    Conflict     => (409, "Conflict"),
    Concurrency  => (412, "Concurrency conflict"),
    BusinessRule => (422, "Business rule violated"),
    Unavailable  => (503, "Service unavailable"),
    Integration  => (502, "Upstream integration error"),
    Critical     => (500, "Internal error"),
};
```

**Versioning implication:** `ErrorCategory` additions are T3; consumer-side code that switches on `ErrorCategory` must be warned not to switch *exhaustively without a default* to preserve forward-compat. This is guidance + analyzer, not prohibition.

---

## 5. Migration Plan

A refactor of the Result module touches every assembly. Freeze-the-world is not acceptable. The path below supports dual operation.

### Phase 0 — Containment (week of decision; no code freeze)

Goal: **stop the bleeding** while the redesign is specified.

1. **Freeze the public surface of `Dsr.Architecture.Result`.** No additions, no new factories, no new extension methods. Any change is deferred to the new model. Add a `BannedApiAnalyzers.txt` pinning every current public member.
2. **Mark the cardinal hazards `[Obsolete(..., error: false)]`:**
   - `implicit operator T?(Result<T>)`
   - `implicit operator Result<T>(T)`
   - `IEnumerable<string> ErrorMessages`
   - `ErrorList`
   - `ResultStatus.Created`, `NoContent`, `Forbidden`, `Unauthorized`, `Conflict`, `Unavailable` (HTTP-flavored)
3. **Introduce `ARCHITECTURE_BACKLOG.md` entry** with this plan's link and a per-item owner.
4. **Kill the dual-channel ambiguity in `DomainException` usage:** forbid new throws of `DomainException` in Domain code via analyzer (existing usages grandfathered). Invariants accumulate via `ValidationCollector` and return `Result.Invalid`.
5. **Audit `TransactionBehavior`** (highest blast-radius gap): ensure it rolls back on `IsFailure`. If not, this is an **immediate bug fix**, not a migration item.
6. **Audit `IdempotencyBehavior`** for envelope-shape stability. If it stores live `IResult` via default STJ, either freeze the schema or redirect to an in-memory canonical-string cache key until Phase 1's source-gen lands.

**Exit criteria:** no new consumer can adopt the deprecated members without warning; transactional rollback semantics correct; backlog published.

### Phase 1 — Compatibility Layer (one minor release)

Goal: **introduce the new model alongside the old** with bidirectional adapters. Consumers unchanged.

1. **New namespace:** `Dsr.Architecture.Result.V2` (ships in the same assembly to avoid package multiplication). Contains `Outcome<T>` (or `Result<T>` v2), `Error` v2, `ErrorCategory`, `ErrorCode`, catalog constants, functional surface, async extensions.
2. **Adapters in both directions:**
   - `Result<T>.ToOutcome() → Outcome<T>` — maps `ResultStatus` → `ErrorCategory` via a table.
   - `Outcome<T>.ToLegacyResult() → Result<T>` — for boundaries that have not migrated.
3. **`IResult` v2** interface (status + error list + correlation id) is the canonical pipeline seam; `Result` v1 implements it adaptively.
4. **Source-gen JSON:** ship `OutcomeJsonSerializerContext` with `[JsonDerivedType]` for paged outcomes.
5. **Analyzer shipped:** enforces catalog-code-only construction, flags `Result` v1 usage in new files.
6. **New integrations land in V2 namespace:**
   - `FluentValidationAdapter`
   - `IErrorPolicy` default implementation covering EF, Mongo, Dapper
   - `OutcomeTelemetry.Annotate`
   - `ProblemDetailsMapper`
7. **Pipeline behaviors adopt V2 under feature flag** (`ApplicationPipelineOptions.UseV2Outcome`, default `false`). V2 path is opt-in per-service for one release.

**Exit criteria:** a greenfield service can adopt V2 exclusively; an existing service sees no behavior change with flag off.

### Phase 2 — Incremental Refactor (one to two minor releases)

Goal: **migrate internal producers and consumers** module-by-module, in dependency order.

Order (least-dependent first; see `CLAUDE.md §C` dependency direction):

1. **`Dsr.Architecture.Domain`** — Domain aggregates/invariants produce `Error` v2 via updated `ValidationCollector`. `DomainException` grandfathered usages untouched; new invariants use V2.
2. **`Dsr.Architecture.Persistence.Abstractions`** — repository interfaces add `ValueTask<Result<...>>` V2 overloads (additive). Legacy signatures remain.
3. **Persistence providers (EF, Mongo, Dapper)** — implement V2 overloads with deterministic error mapping; conformance suites updated to assert parity on `(Code, Category)`.
4. **Specifications** — evaluator returns V2 outcomes; translation failures categorized `Integration`.
5. **`Dsr.Architecture.Application` behaviors** — V2 path becomes the default (flag flipped to `true` at the minor bump); legacy path retained for one more minor.
6. **EDA consumer pipeline** — retry classifier consumes `Error.Category` directly; idempotency store writes V2 envelopes.
7. **API boundary** — `ProblemDetailsMapper` becomes the mandatory outbound translator.

**Risk:** dual-stack period means two code paths per concern. Mitigation: every behavior has two unit tests (v1 and v2) and one integration test asserting they produce identical user-visible outcomes for a baseline scenario set.

**Exit criteria:** every in-repo module produces and consumes V2; v1 remains only as the public-facing shim.

### Phase 3 — Full Replacement (major bump)

Goal: **delete v1**; V2 becomes `Dsr.Architecture.Result` (non-namespaced).

1. Rename `Dsr.Architecture.Result.V2.*` → `Dsr.Architecture.Result.*`. Old types removed.
2. Update `DEPRECATIONS.md` with removal record per `CLAUDE.md §C.5`.
3. Consumer migration script (Roslyn-based code-fix) ships in release notes:
   - `Result.Success(x)` signature unchanged (factory identical).
   - `Result.Error(string)` → `Result.Failure(Error.From(string))` auto-rewrite.
   - `result.Value` without null-check → `result.GetValueOrThrow()` suggestion.
   - Implicit conversions removed → compile error + fix-it suggestions.
4. ApiCompat produces a major-version diff report; consumers update in lockstep.
5. `Dsr.Architecture.TryCatch` is evaluated: if its only purpose was bridging two channels, it is deleted. If it earned an independent role (e.g., async-safe exception boundary), it stays and documents that role explicitly.

**Exit criteria:** no `[Obsolete]` markers tied to the Result model; zero dual paths; conformance suites green on all three providers.

### Rollback strategy

At any phase, rollback = flip the `UseV2Outcome` flag off. Until Phase 3, the legacy code path is always present and tested. Phase 3 is the point of no return — it requires sign-off from downstream consumers.

---

## 6. Priority Matrix

Ordered by (blast radius × reversibility × production risk).

### Critical (fix immediately, Phase 0)

| # | Item                                                                                 | Why                                                                                |
| - | ------------------------------------------------------------------------------------ | ---------------------------------------------------------------------------------- |
| 1 | `TransactionBehavior` rolls back on `IsFailure`, not only on exception                | Silent partial commits are a T0 data-integrity incident class                      |
| 2 | Remove implicit conversions `T ↔ Result<T>` (deprecate now, delete Phase 3)           | Silent failure loss corrupts control flow; invisible in reviews                    |
| 3 | Freeze public surface of `Dsr.Architecture.Result`                                    | Prevents new consumers from entrenching the current shape                          |
| 4 | Audit `IdempotencyBehavior` envelope stability                                         | Duplicate command execution risk in production is non-hypothetical                 |
| 5 | Ban new `DomainException` throws in Domain via analyzer                                | Closes the dual-channel ambiguity                                                  |

### High impact (Phase 1, one minor)

| # | Item                                                                            | Why                                                                       |
| - | ------------------------------------------------------------------------------- | ------------------------------------------------------------------------- |
| 6  | Ship `Error` v2 + `ErrorCategory` + `ErrorCode` catalog                         | Every downstream decision (retry, HTTP, telemetry) depends on this        |
| 7  | Source-generated `JsonSerializerContext` for V2                                 | Fixes broken round-trip; enables AOT; unblocks idempotency cache stability |
| 8  | `IErrorPolicy` default implementation for EF/Mongo/Dapper                       | Closes retry-classification determinism gap                               |
| 9  | `FluentValidationAdapter` replacing the deleted `FluentValidationResultExtension.cs` | Restores validation pipeline functionality                                |
| 10 | `OutcomeTelemetry.Annotate` + `dsr.application.outcome` metric                  | One seam for observability instead of N                                   |
| 11 | `ProblemDetailsMapper` shipped at API edge                                      | Cross-consumer parity on HTTP mapping                                     |

### Medium (Phase 2)

| #  | Item                                                                   | Why                                                           |
| -- | ---------------------------------------------------------------------- | ------------------------------------------------------------- |
| 12 | `readonly struct` migration for `Result<T>`                            | Performance + immutability guarantees; requires coordinated ApiCompat |
| 13 | Functional surface (`Map`/`Bind`/`Match`/`Ensure`/`Tap`/`Recover`/`Try`/`Combine`) | DX + AI-usability                                 |
| 14 | Cross-provider conformance suite asserting `(Code, Category)` parity   | Enforces Cardinal Rule 4                                      |
| 15 | Applicative validation (`ValidationCollector` accumulation)            | Replaces imperative guard chains in handlers                  |

### Low (Phase 3+)

| #  | Item                                                      | Why                                         |
| -- | --------------------------------------------------------- | ------------------------------------------- |
| 16 | Evaluate deleting `Dsr.Architecture.TryCatch`             | If only used as channel bridge              |
| 17 | Source-generated code-fix for consumer migration          | Quality-of-life at major bump               |
| 18 | Localization hook (`ErrorCode` → resource key)            | Only after catalog is stable                |
| 19 | Shadow/canary `ShadowResult<T>` (progressive delivery)    | Needs the rest of the model first          |

---

## 7. Architectural Principles (Extracted)

Enforceable, strict, cite-able in PR reviews. These are the rules the next module shouldn't get wrong because this one did.

1. **Transport concerns never leak into domain primitives.** HTTP, gRPC, Kafka, and JSON vocabulary live at the edge assemblies only.
2. **Every cross-cutting outcome is a closed sum type, not a DTO.** If it has more than two states or mutable fields, it is not an outcome — it is a carrier with an identity crisis.
3. **One error shape, one catalog.** Free-string error codes are banned at analyzer level. `ErrorCode` values come from a catalog and are versioned.
4. **Exceptions are for the unexpected, outcomes are for the predicted.** A framework seam that throws on a known business failure is a bug.
5. **Integration seams are mandatory, not optional.** If the framework defines a concept, it defines the bridge to every cross-cutting concern (OTel, logging, HTTP, retry, idempotency). Consumers do not reinvent the bridge.
6. **Cross-provider parity is asserted by conformance tests, not by hope.** Every abstraction has a test matrix that proves identical logical failures produce identical observable outcomes across providers.
7. **Mutable outcomes are a bug.** Any `set`, `protected set`, or mutable reference in an outcome type is rejected at review.
8. **The wire format is a derived contract, not an accident.** Serialization uses source-generated contexts with explicit polymorphism; round-trip is a test invariant.
9. **Pipeline invariants are enforced once, at one seam.** Observability, correlation, transaction commit/rollback, idempotency keying — each has exactly one owner in the pipeline.
10. **Cardinality of error metadata is bounded.** Error codes are closed; metric tags drawn from them are safe; no free-text fields feed telemetry.
11. **AI-usability is a first-class constraint.** Every public API has an unambiguous Match-able shape; an LLM must be able to infer correct usage from signature without reading the body.
12. **Boolean parameters are forbidden in public outcome methods.** (`CLAUDE.md §F` extended to this model.) Named options types only.
13. **Coexisting APIs that do the same thing live at most two minor versions.** If we have `Result` v1 and v2 past that point, we have failed.
14. **No `Obsolete` without a removal version.** Every deprecation ships with the exact target version in `DEPRECATIONS.md`. (`CLAUDE.md §C.5`, restated.)
15. **The API edge is the only place HTTP exists.** `ProblemDetails`, status codes, action results live in exactly one assembly.

---

## 8. Risks & Trade-offs of the Redesign

I designed it; I challenge it.

### Risk R1 — Dual-stack period amplifies complexity

Phase 1–2 keeps both models alive. Every behavior, adapter, and test has two paths. **Worst case:** the framework ships "v1-only" and "v2-only" silos that never converge.

**Mitigation:** hard date on Phase 3 (major bump). Adapter tests run in CI and fail if the mapping table drifts. Flag `UseV2Outcome` is a gate, not a switch — it flips exactly once per release.

### Risk R2 — `readonly struct` migration interacts with polymorphism

`PagedResult<T>` is a subclass of `Result<T>` today. Structs cannot inherit. If V2 keeps struct as the target, `PagedOutcome<T>` becomes a *composition*, not an inheritance — producing a subtle ApiCompat break for anyone who wrote `Result<T> r = pagedResult;`.

**Mitigation:** provide explicit `Outcome<T>.WithPaging(PageInfo)` that returns a distinct type (`PagedOutcome<T>`) implementing `IResult<T>` + `IPagedResult`. Document the pattern; ship a Roslyn code-fix.

### Risk R3 — `ErrorCategory` is still an enum

Enums are closed *until they're not*. Adding a value (say, `RateLimited`) is a T3 change per `CLAUDE.md §B`. Consumers who `switch` on `ErrorCategory` without a default break.

**Mitigation:** ship a `CategoryClassifier` analyzer that flags non-defaulted switches; document the forward-compat stance; add values only at major bumps.

### Risk R4 — Catalog inflation

An `ErrorCode` catalog with no discipline grows into an unusable dictionary of near-duplicates (`min_length` / `min_size` / `too_short`). Consumer teams add codes as they go.

**Mitigation:** catalog is owned by the framework, not consumers. Consumer-specific codes live in consumer namespaces (`myservice.orders.*`), not `dsr.*`. Codes in `dsr.*` require a framework PR + T2 approval.

### Risk R5 — Behaviors-first design pays forward in rigidity

Once every behavior is coupled to V2, changing V2 means changing behaviors. This is good for consistency and bad for agility.

**Mitigation:** freeze V2 Phase 3. Changes to V2 after the major bump are T3 only, gated by `api-contract/breaking-change-pipeline`.

### Risk R6 — Exception channel elimination is incomplete without discipline

Handlers that throw (out of habit, or because a third-party library does) will re-pollute the Result model via `ExceptionHandlingBehavior.Classify`. Over time, `Error` category `Critical` becomes the dumping ground.

**Mitigation:** `Critical` count is a metric with an SLO. If `dsr.application.outcome{category="critical"}` rises, a runbook triggers — the framework notices its own failure.

### Risk R7 — Observability metric cardinality explosion if catalog is not closed

`dsr.application.outcome{code=...}` is fine when `code` is closed. If a consumer smuggles dynamic codes (e.g., from external API responses) into framework-namespaced `dsr.*` codes, metric cardinality explodes.

**Mitigation:** analyzer forbids `new ErrorCode("dsr.*", ...)` outside the framework assembly. Consumers create their own catalog in their own namespace; their metric tags are their operational concern.

### Trade-off T1 — Loss of DTO-like ergonomics

Today's class-based `Result<T>` is trivially mutable, trivially deserializable "somehow", trivially extendable. V2 is strict. New-user onboarding cost goes up; accidental-complexity cost goes down. This is the right trade for a framework; document it explicitly.

### Trade-off T2 — Struct-vs-class forces discipline on generics

`Task<Result<T>>` vs `ValueTask<Result<T>>` matter more when `Result<T>` is a struct (boxing via `Task` is undesirable). We standardize on `ValueTask` for Result-returning async methods — a small rule with long-lived implications.

### Trade-off T3 — Adding a layer (API-edge mapper) increases code volume

For simple services, the `ProblemDetailsMapper` adds an assembly/dependency. Measured against cross-consumer parity, this cost is negligible. Measured against "I just want a quick endpoint", it's noticeable. Ship a sensible default registration; don't force consumer code.

### Trade-off T4 — Analyzer-enforced rules are high-friction at first adoption

New rules on existing codebases produce warning floods. Mitigation: ship analyzers at `info` severity for one release before promoting to `warning`, and never as `error` in a minor bump (`CLAUDE.md §C.3`).

---

## 9. Final Verdict

The Result module is not the problem. It is the **most-visible symptom** of a framework that has not decided whether *outcome* is a domain concept, a transport concept, or a carrier — and has paid for the ambiguity in every adjacent assembly.

The fix is not to refine the module's shape; it is to **declare the layer ownership of outcome** and then refactor every seam to match. That declaration is section 3 of this document. Phases 0–3 convert it into code. The principles in section 7 keep it from regressing.

**Commit to this plan or keep the current model — do not do both.** The hybrid state (some services on V2, some on v1, some exceptions, some Results) is worse than either endpoint. If the plan cannot be committed to within one release cycle, the alternative is explicit: **freeze the Result module at v1 and accept the known debt in `ARCHITECTURE_BACKLOG.md` with no promise of convergence**. That is a worse outcome, but an honest one.

My recommendation as Framework Guardian: **commit**. The cost of containment (Phase 0) is days. The cost of non-commitment is measurable in every future incident that crosses the failure boundary. This framework claims high-scale production suitability (`CLAUDE.md §A`); that claim requires this plan or equivalent, not polite iteration on the current surface.

**One-line verdict:** decide what "outcome" means in Dsr.Architecture, ship the decision across every layer, and let the Result module be the smallest consequence of a bigger agreement.
