# Outcome Architecture Audit Report

**Audit date:** 2026-04-20
**Auditor:** Principal Architect (Framework Guardian)
**Scope:** `Outcome<T>` as the single outcome primitive of Dsr.Architecture
**Position:** final architecture audit — Outcome is the target state, not a transitional layer

---

## 1. Executive Summary

The Outcome model is **architecturally sound** as the system's failure primitive. The shape (`IsSuccess XOR IsFailure` by construction, catalog-backed `Error`, behavior-oriented `ErrorCategory`) is the correct model for a framework that has to serve DDD, CQRS, and EDA simultaneously. Retry/idempotency/DLQ semantics emerge deterministically from `PrimaryCategory`, which is the critical property that distinguishes this design from functional-programming imports like `Either` or `OneOf`.

However, the audit surfaced a small number of **concrete correctness and coherence defects** that must be addressed before the model can be declared stable:

1. A `default(Outcome<T>)` is a silent **"success with default value"** — an invalid state the invariants claim to prevent.
2. `PrimaryCategory` is documented as *highest-precedence* but is implemented as *first-in-list*. Retry, ProblemDetails, and DLQ routing all depend on this property.
3. `OutcomeResponseFactory` enforces a duck-typed `static Failure(IReadOnlyList<Error>, string)` contract through reflection — a runtime-only invariant with no compile-time proof.
4. `TransactionBehavior` still uses an exception (`TransactionRollbackSignal`) as control flow despite the rest of the pipeline being exception-free on the happy/failure paths.
5. **V1 `IRetryPolicy` coexists with V2 `IConsumerRetryPolicy`** in `Infrastructure.EDA.Abstractions.Reliability` — the V1 interface still takes a nullable `Outcome?` and is a direct violation of the two-minor-version coexistence rule in Section H.
6. The package and root namespace are still called `Dsr.Architecture.Result` while the model is `Outcome`. This naming split is an AI-usability hazard and a deprecation accident waiting to happen.

None of these are structural — the model is the right model. All six are fixable inside a single minor bump.

Final verdict: **CONDITIONAL APPROVE**. The model is ratifiable once the six items above are resolved. Items 1, 2, and 5 are REJECT-level under Section D.1 Tier 0; items 3, 4, and 6 are REJECT-under-justification under Tier 1.

---

## 2. What Is Architecturally Correct

The following properties are load-bearing and should be preserved verbatim across future evolution:

### 2.1 Shape
- `Outcome<T>` and `Outcome` are `readonly record struct` — zero-alloc happy path, immutable by construction, record-equality for tests.
- Factories (`Success`, `Failure`) are the only non-serialization construction paths. Private constructors keep the `IsSuccess ^ IsFailure` invariant ownable by one file.
- `Errors` is `IReadOnlyList<Error>` backed by `ImmutableArray<Error>` — immutable, O(1) indexed, serializer-friendly.
- `Error` is a sealed `record` with `[JsonIgnore] Exception? Cause` — the diagnostic carrier stays in-process and never leaks over the wire. This is correct.

### 2.2 Separation of Code and Category
`ErrorCode` (two-part catalog identifier) and `ErrorCategory` (behavioral enum) are split on purpose. `ErrorCode` is for telemetry and caller contracts; `ErrorCategory` is for runtime behavior (retry, HTTP mapping, poison detection). **This is the single most important design decision in the model** — it is what makes the system deterministic in the distributed case. Do not merge them.

### 2.3 Catalog Discipline
- `ErrorCatalog` is a closed, ratified set of framework-owned codes.
- `DSR_RES_001` analyzer forbids consumers from constructing `dsr.*` codes.
- `DSR_RES_002` (string-form construction) closes the backdoor.
- Framework assemblies are exempt by prefix check — correct.

This gives the framework real ownership of its error namespace without runtime enforcement, and consumers a clean path to their own `MyApp.*` namespaces.

### 2.4 Deterministic Retry Classification
`DefaultConsumerRetryPolicy.Classify(IResult, attempt)` is a pure function of `PrimaryCategory` + `attempt`. The table is ratified in `ResultPhase1Ratification.md §2`. No randomness, no reflection, no hidden dispatch. **This is the model's killer feature** against FluentResults/LanguageExt/OneOf.

### 2.5 Pipeline Integration
- `ExceptionHandlingBehavior` is the single quarantine point for exceptions — everything below it produces Outcomes; everything above it consumes them.
- `OperationCanceledException` is explicitly rethrown (per framework convention). Cancellation is a propagation event, not an Outcome — this is correct.
- `ValidationBehavior` accumulates applicatively (not short-circuit). Consumers get every violation per attempt — the right default.
- `IdempotencyBehavior` stores the full `IResult` (not a tombstone) and replays it via `OutcomeResponseFactory.ForResponse<TResponse>` — idempotent replay returns the same shape as the original call.
- `AuthorizationBehavior` emits `AuthzUnauthorized` / `AuthzForbidden` from the catalog — no local error construction.

### 2.6 HTTP Boundary
`OutcomeHttpStatusMap` is a pure total mapping `ErrorCategory → int`. `OutcomeProblemDetailsMapper` produces RFC 7807-compliant payloads and drops `ValidationProblemDetails` when the primary category is `Validation` — matching ASP.NET's standard shape. The extensions surface (`code`, `category`, `correlationId`, `errors[]`) is stable and documentable.

### 2.7 Functional Surface Restraint
`OutcomeExtensions` exposes `Map`, `Bind`, `Match`, `Ensure`, `Tap`, `TapError`, `Recover`, `Try`, `Combine`, `MapAsync`, `BindAsync`. No `SelectMany` / LINQ query-comprehension sugar. No `implicit operator`. This is the right level — functional enough for expression-ergonomic handlers, restrained enough to keep LLMs on a rail.

---

## 3. Critical Risks

### 3.1 `default(Outcome<T>)` is a silent success (Tier 0 — REJECT)

The record-struct default parameterless ctor initializes:

```
Value = default(T)
Errors = ImmutableArray<Error>.Empty
CorrelationId = ""
```

`IsSuccess` is defined as `Errors.Count == 0`. Therefore `default(Outcome<T>)` reports `IsSuccess == true` with `Value == default(T)` (null for reference types, `0`/empty for value types). This is **exactly the class of bug the record-struct design is claiming to prevent**.

Vector:
- Uninitialized array slots (`new Outcome<Order>[n]`) are all "success with null Order".
- Any serializer that skips the ctor on missing-field input produces the same silent-success.
- A field of type `Outcome<T>` on a struct that the developer forgets to assign is "success".

The JSON source-generator comment in `OutcomeJsonSerializerContext` explicitly requires the parameterless ctor for round-trip — so the ctor cannot simply be removed. The fix is to distinguish the sentinel:

- Either add a private `bool _initialized` shadow field that `IsSuccess` consults, or
- Invert the invariant so the default is failure (e.g., a singleton `CriticalUninitialized` Error populated via a `[ModuleInitializer]` and a custom converter).

This is a correctness defect in the primitive itself. It MUST be closed.

### 3.2 `PrimaryCategory` documentation lies (Tier 0 — REJECT)

`IResult.PrimaryCategory` is documented as:

> Highest-precedence category across Errors

The implementation is:

```csharp
PrimaryCategory => Errors.Count == 0 ? null : Errors[0].Category;
```

That is **first-in-list**, not highest-precedence. Because retry classification, ProblemDetails mapping, and DLQ routing all pivot on this single property, the order in which errors were appended at the producer determines system behavior. A handler that reports a `Validation` error before a `Concurrency` error will be classified as non-retryable. A handler that reports them in the opposite order will be retried.

The fix is either:
- Define a precedence table (`Critical > Concurrency > Conflict > Integration > Unavailable > BusinessRule > Validation > NotFound > Forbidden > Unauthorized`, or whatever is correct for the domain) and compute the max, or
- Change the contract to document "primary = first", document the producer ordering convention, and enforce it in `ValidationCollector` and `IErrorPolicy`.

Either is acceptable. The current state — docs say one thing, code does another, distributed behavior depends on it — is not.

### 3.3 Reflection-based `Failure` contract (Tier 1 — REJECT under justification)

`OutcomeResponseFactory.BuildFailureFactory` requires every `TResponse : IResult` to expose a `public static Failure(IReadOnlyList<Error>, string)` method. This is checked at first-call of that response type, then cached. Violations throw at runtime.

Consequences:
- Adding a new response type that forgets this signature fails in production, not at build time.
- The contract is not in `IResult` (interfaces can't require static members without `static abstract` — and even then only for generic constraints); it is in a reflection call.
- AOT/trimming risk is acknowledged via `[UnconditionalSuppressMessage]`, but that suppression is a plain assertion — it does not produce a safer binary.

Candidate fixes (in decreasing order of preference):
1. Make `IResult<out T>` (and `IResult`) declare `static abstract TResponse Failure(IReadOnlyList<Error>, string)`. Requires `TResponse : IResult<TResponse>` self-reference on pipeline generics. This moves the check to compile time and eliminates the reflection cache.
2. Introduce a closed factory service `IOutcomeFactory<TResponse>` registered per response type, and require handlers to consume it. Verbose but AOT-safe.
3. Keep reflection but emit a Roslyn analyzer (`DSR_RES_003_OutcomeMissingFailureFactory`) that reports the missing method at compile time.

Option 1 is correct for a .NET 10 framework. Option 3 is the minimum-viable mitigation.

### 3.4 Exception-as-control-flow in `TransactionBehavior` (Tier 1 — REJECT under justification)

`TransactionBehavior` throws `TransactionRollbackSignal` inside `unitOfWork.ExecuteInTransactionAsync` to signal rollback, then catches and unwraps it. This is the one place in the pipeline where an exception is the rollback mechanism.

Rationale likely present: `ITransactionalUnitOfWork` has no commit/rollback overload that takes "commit?" — commit happens on clean exit, rollback on throw. That is the EF Core / System.Transactions idiom.

Two issues:
1. **Cost**: the throw-catch on every failure inflates p99 when a handler fails predictably (e.g., validation caught at the inner boundary but re-run inside a transaction scope).
2. **Coherence**: the forbidden pattern list in CLAUDE.md §F says "no sync-over-async" but is silent on exception-as-control-flow. The pipeline docs claim Outcomes eliminate exception-as-control-flow at the application layer. The one exception (pun intended) contradicts that claim.

Recommended fix: add a bool-returning overload to `ITransactionalUnitOfWork.ExecuteInTransactionAsync` — `ValueTask<bool> ExecuteInTransactionAsync(Func<CancellationToken, ValueTask<bool>> work, CancellationToken ct)`. The work delegate returns true = commit, false = rollback. This removes the signal exception without changing the handler shape, because the signal is entirely within the behavior itself.

### 3.5 Coexistence of V1 `IRetryPolicy` and V2 `IConsumerRetryPolicy` (Tier 0 — REJECT)

Both live in `Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability`:
- `IRetryPolicy.Evaluate(int attempt, Exception? exception, Outcome? outcome)` — V1, accepts either shape.
- `IConsumerRetryPolicy.Classify(IResult outcome, int attempt)` — V2, pure outcome-driven.

Under CLAUDE.md Section H ("Coexisting APIs that do the same thing live max two minor versions") **and** cardinal rule 5 ("Deprecations are pipelines, not annotations"), this state is a violation unless:
- `IRetryPolicy` is marked `[Obsolete]` with a removal version.
- `DEPRECATIONS.md` has an entry.
- `V2` is the default and DI wires it.

Grep the codebase: `IRetryPolicy` is still referenced in `ExponentialBackoffRetryPolicy.cs` and is not `[Obsolete]`. **This is the same debt pattern called out in Known Architectural Debt as "three coexisting analytics APIs"** — only here it is two coexisting retry APIs in the same package.

Required action: `[Obsolete("Use IConsumerRetryPolicy. Removed in V2.", DiagnosticId = "DSR_RES_004")]` on `IRetryPolicy`, plus a migration note, plus a `DEPRECATIONS.md` row.

### 3.6 Namespace `Dsr.Architecture.Result` for a Result-less model (Tier 1 — REJECT under justification)

The containing project is `Dsr.Architecture.Result.csproj` and the root namespace is `Dsr.Architecture.Result`. The model inside is `Outcome`. Consumers and LLMs reading `using Dsr.Architecture.Result;` to get `Outcome<T>` will experience persistent, low-grade confusion — and in copilot-assisted code generation, LLMs will hallucinate a `Result` type because the namespace strongly implies one.

This is a public-surface change (T3), so it cannot be silent. The correct pipeline is:
1. Publish `Dsr.Architecture.Outcome` (new package), forwarding all types via `TypeForwardedTo` from the old assembly.
2. Mark `Dsr.Architecture.Result` as `[Obsolete]` at the assembly level.
3. Remove in V(N+2).

If that is too expensive, at minimum add a `docs/AI-Conventions.md` entry stating explicitly that the `Result` namespace hosts the `Outcome` model and that no `Result` type exists or will be reintroduced. This is a documentation fix for AI usability, not a structural one.

---

## 4. Integration Quality Assessment

| Layer | Integration Quality | Notes |
|---|---|---|
| Domain | ✅ Strong | `ValidationCollector` is catalog-aware; domain never throws into the pipeline. |
| Application | ✅ Strong | Every behavior produces `TResponse : IResult`; no exceptions on the happy/fail paths except 3.4. |
| Persistence | ⚠ Adequate | `ConcurrencyConflictException` is translated by `IErrorPolicy` and `TransactionBehavior`. Other exception shapes collapse to `CriticalUnknown` — low granularity. See §9.1. |
| EDA | ⚠ Mixed | V2 retry pivots on `PrimaryCategory` correctly; V1 still coexists (see 3.5). Poison classification is a separate concept (`PoisonVerdict`) rather than an `ErrorCategory`. See §9.3. |
| API | ✅ Strong | `OutcomeHttpStatusMap` and `OutcomeProblemDetailsMapper` are pure, total, and documented. |
| Observability | ⚠ Adequate | `ApplicationTelemetry` captures pipeline-level counters. Individual Outcome failures do not auto-tag traces with `error.code` / `error.category` — that relies on `IErrorPolicy.OnOutcome`, which is a default-implementation no-op. See §9.2. |

Integration correctness score: **8/10**. The layers do not leak Outcome through abstractions they shouldn't, and do not force Outcome through layers they shouldn't. The two half-points are (a) coarse persistence error translation and (b) passive trace enrichment.

---

## 5. AI-Readiness Evaluation

This is a framework whose CLAUDE.md explicitly requires AI usability as an architectural dimension. The Outcome model is above-average here, with concrete gaps.

**Unambiguous on first LLM try:**
- `Outcome<T>.Success(value)` / `Outcome<T>.Failure(error)` — no overload ambiguity.
- `ErrorCategory` is a closed enum; LLMs pattern-match it correctly.
- `ValidationCollector.Against.Ensure(x.IsPositive, "...")` reads the way FluentValidation reads — existing weights carry over.
- `Map` / `Bind` / `Match` / `Ensure` are the standard functional names — LLMs already know these.

**Ambiguous / error-prone for LLMs:**
- `PrimaryCategory` docs versus implementation (§3.2) — LLMs will write precedence-assuming code that will silently behave differently.
- `Outcome<T>` and `Outcome` (non-generic) both exist and the choice is easy to get wrong. An LLM will happily produce `return Outcome.Success();` when a handler's response type is `Outcome<Unit>`, and the reflection factory will translate the mismatch at runtime, not at generation time.
- `CorrelationId` is a `string` with `""` as "none" — LLMs will fabricate Guid strings in examples unless the docs say "pass the inbound correlation id verbatim; never fabricate."
- `Error` has four constructor positional parameters (`Code, Category, Message, Cause`) — positional `record` primary ctors are LLM-error-prone. `Error.From(code, category, message)` helps; deleting the positional overload (or making it internal) would help more.
- Functional bridge is `ValueTask<Outcome<T>>`-only. LLMs will generate `Task<Outcome<T>>` chains and fail to compile. Either add `Task` overloads or document the constraint sharply.

**Hidden behavior that LLMs will not infer:**
- `OperationCanceledException` rethrow semantics. No `ErrorCategory.Canceled`.
- `TransactionRollbackSignal` being an exception. A handler author cannot catch-all without stripping it.
- The reflection contract on `TResponse.Failure(...)`.

AI-readiness score: **7/10**. The closed enum categories and factory-style construction are doing a lot of work in your favor. Cleaning up §3.2 and §4.4 would move this to 9.

---

## 6. Performance Notes

- `Outcome<T>` is a `readonly record struct` — happy path is stack-allocated. No allocation unless the caller boxes into `IResult`.
- Happy path: `Outcome<T>.Success(value)` allocates one `ImmutableArray<Error>.Empty` reference (shared singleton). Effectively zero heap.
- Failure path: one `ImmutableArray<Error>` plus the `Error` records. `ErrorCatalog` entries are readonly statics — the `ErrorCode` is cheap.
- Interface dispatch: the pipeline boxes `TResponse` to `IResult` in exactly one place per behavior (the reflection factory entry). The size of the struct (`Value` + list ref + string ref) is 3 machine words on x64 — boxing is tolerable. Measure.
- `OutcomeResponseFactory` reflection is one-shot per `TResponse` type via `ConcurrentDictionary` — amortized negligible; cold start has a small reflective hit.
- Serialization: `OutcomeJsonSerializerContext` is source-generated for a fixed set of `Outcome<T>` closures (`string`, `int`, `long`, `Guid`, `bool`). **Any consumer T outside this set silently falls back to reflection-based JSON** — performance regression *and* AOT break. This is not mentioned anywhere. Either widen the source-gen set or document the need for consumer-owned contexts.
- `Cause` (`Exception`) retention: failure Outcomes carry a live `Exception` reference through the pipeline. This extends the lifetime of the exception's stack + captured locals until the Outcome is GC'd. Normally fine; in fan-out scenarios (e.g., `Combine` over thousands of outcomes) this can retain meaningful memory. Consider `Cause` being `string? StackTraceRef` instead.

Performance verdict: the primitive itself is well-dimensioned. The only real hot-path concern is (a) reflection-based JSON fallback for unregistered `T` and (b) retained exceptions in large batches.

---

## 7. Comparative Analysis

| Property | `Outcome<T>` | FluentResults | OneOf | LanguageExt `Either<L,R>` |
|---|---|---|---|---|
| Closed failure taxonomy | ✅ `ErrorCategory` enum | ❌ open | ✅ T0..Tn | ❌ `L` is anything |
| Catalog-backed codes | ✅ `ErrorCatalog` + analyzer | ⚠ IError open | ❌ | ❌ |
| Retry semantics derivable from type | ✅ category-driven | ❌ | ❌ | ❌ |
| DLQ semantics derivable from type | ✅ category-driven | ❌ | ❌ | ❌ |
| ProblemDetails mapping | ✅ pure total function | ⚠ requires error-type convention | ⚠ per-case | ❌ |
| Applicative combination | ✅ `Combine` | ⚠ partial | ❌ | ⚠ via `Validation` |
| Zero-alloc happy path | ✅ record struct | ❌ class | ⚠ `ValueTuple`-ish | ❌ class |
| AI-inferable control flow | ✅ explicit | ⚠ overloaded API | ⚠ `Match` partiality | ❌ category theory vocabulary |
| Serialization | ✅ source-gen | ⚠ Newtonsoft-default | ❌ custom | ❌ custom |
| Composability | ⚠ tight (deliberate) | ✅ | ✅ | ✅ |

The chosen model **wins decisively** on the properties that matter for a distributed DDD/CQRS/EDA framework: determinism, behavioral categorization, and zero-allocation happy path. It **loses** on raw functional composability (`LanguageExt` is richer) — this is the right trade-off for this framework.

The model is **closer to Rust's `Result<T, E>` with a domain-specific `E`** than to any of the .NET alternatives. That is a correct reference point for LLM prompting.

---

## 8. Critical Risks Roll-up

| # | Risk | Section | Tier | Blocker? |
|---|---|---|---|---|
| 1 | `default(Outcome<T>)` is silent success | 3.1 | T0 | Yes |
| 2 | `PrimaryCategory` doc/impl mismatch | 3.2 | T0 | Yes |
| 3 | Reflection-based `Failure` contract | 3.3 | T1 | No (justified) |
| 4 | Exception-as-control-flow in TransactionBehavior | 3.4 | T1 | No (justified) |
| 5 | V1/V2 retry policies coexist un-obsoleted | 3.5 | T0 (Rule 5) | Yes |
| 6 | `Result` namespace for `Outcome` model | 3.6 | T1 | No (documented) |
| 7 | JSON source-gen set is closed to 5 types | §6 | T1 | No (documented) |
| 8 | No `Task<Outcome<T>>` async bridge | §5 | T2 | No |
| 9 | `PoisonVerdict` orthogonal to `ErrorCategory` | §9.3 | T2 | No |
| 10 | `IErrorPolicy.OnOutcome` default is no-op | §4 | T2 | No |

Items 1, 2, 5 gate ratification. Items 3, 4, 6, 7 gate the V(N+1) milestone. Items 8–10 are backlog.

---

## 9. Improvement Opportunities

These are **constrained proposals** — no speculative abstractions, no coexistence with current types. Every item is a removal, merger, or narrow addition.

### 9.1 Widen persistence error translation (narrow addition)

Today `DefaultErrorPolicy` maps four exception shapes and collapses the rest to `CriticalUnknown`. The known gaps:
- EF/Dapper `DbUpdateException` on unique constraints → `PersistenceUniqueViolation` (the catalog entry exists but nothing populates it).
- Transient `DbException` / `MongoConnectionException` / `SocketException` → `PersistenceTransient`.
- Mongo write concern failures that are not conflict → `IntegrationUpstreamError`.

Action: split `DefaultErrorPolicy` into `DefaultApplicationErrorPolicy` (cancellation, authorization, not-implemented) and extend each provider to contribute `IExceptionTranslator` entries. `IErrorPolicy.HandleException` becomes a composite.

### 9.2 Require `OnOutcome` to stamp the active span (narrow addition)

`IErrorPolicy.OnOutcome` has a default empty body. Provide a `TelemetryErrorPolicy` decorator that tags `Activity.Current` with `error.code`, `error.category`, `error.correlation_id` whenever the outcome is a failure. Register it by default in `AddApplicationPipeline`. This is a pure-additive improvement — no public-surface change.

### 9.3 Fold poison detection into `ErrorCategory`

`PoisonVerdict(bool IsPoison, string? Reason)` is orthogonal to `ErrorCategory`. Today the V2 retry policy treats `ErrorCategory.Critical` as dead-letter — which is what poison detection is. Consider deleting `IPoisonClassifier` / `PoisonVerdict` and letting the category enum drive DLQ routing entirely. Save a concept. This is a **removal** — prefer it.

### 9.4 Introduce `Outcome<T>` → `Task<Outcome<T>>` bridges

Add:
```
public static Task<Outcome<TOut>> MapAsync<TIn, TOut>(this Task<Outcome<TIn>>, Func<TIn, TOut>)
public static Task<Outcome<TOut>> BindAsync<TIn, TOut>(this Task<Outcome<TIn>>, Func<TIn, Task<Outcome<TOut>>>)
```
The `ValueTask` overloads already exist. Handlers that return `Task<Outcome<T>>` cannot use the fluent pipeline today — which will push consumers toward `.AsTask()` boxing. Additive, low risk.

### 9.5 Delete the positional primary ctor on `Error`

`Error.From(code, category, message)` is the one true factory. The positional ctor is redundant and error-prone in LLM-generated code. Make it `internal` or collapse to `From`. Saves a surface.

### 9.6 Seal the `default(Outcome<T>)` hole

See §3.1. The cheapest fix is an uninit sentinel. The correct fix is to require a custom `JsonConverter<Outcome<T>>` that rejects missing fields and emits a `CriticalUninitialized` Error for any binary default. The JSON source-gen comment already asserts byte-exact round-trip — the converter is the right place to enforce it.

### 9.7 Rationalize `PagedOutcome<T>`

`PagedOutcome<T>` duplicates the structural fields of `Outcome<IReadOnlyList<T>>` rather than composing. Prefer:

```
readonly record struct PagedOutcome<T>(Outcome<IReadOnlyList<T>> Outcome, PageInfo? Page)
```

Same wire shape, one fewer type to maintain, and `Combine` / `Map` / `Bind` automatically flow through. The current comment ("composition over inheritance — pairs an Outcome<T> with PageInfo") is *aspirational*; the code does not match the comment.

---

## 10. Final Verdict

**CONDITIONAL APPROVE.**

The Outcome model is the correct primitive for this framework. The behavioral `ErrorCategory` enum, catalog-backed `ErrorCode`, and category-driven retry/DLQ classification are the design decisions a Principal Architect would make from scratch today for a DDD/CQRS/EDA framework on .NET 10. The model meaningfully beats FluentResults, OneOf, and LanguageExt on the axes this framework actually cares about.

However, it is not ratifiable in its current state. Three items must close before stamping V(final):

1. **Seal `default(Outcome<T>)` as success** (§3.1). Silent success is a correctness defect in the primitive.
2. **Resolve `PrimaryCategory` doc vs implementation** (§3.2). Distributed behavior depends on this property; divergence between docs and code is an architectural bug.
3. **Obsolete V1 `IRetryPolicy`** (§3.5). The rule is explicit in CLAUDE.md §H — two retry APIs in the same package cannot coexist without a deprecation pipeline.

Three additional items are strongly recommended before the next minor bump:

4. Replace `TransactionRollbackSignal` with a boolean-returning UoW method (§3.4).
5. Replace the reflective `Failure` contract with `static abstract` on `IResult<T>` or a compile-time analyzer (§3.3).
6. Publish `Dsr.Architecture.Outcome` as a renaming pipeline and obsolete `Dsr.Architecture.Result` (§3.6).

Once items 1–3 close, the Outcome model is a **stable public primitive** ready to anchor the framework's public surface for the next several major versions. Items 4–6 are quality-of-life. Items 7–10 in §8 are backlog and should be tracked in `ARCHITECTURE_BACKLOG.md`.

**The architecture is correct. The last mile is not.**

---

### Conflict Log

- `governance/over-engineering-guard` vs `ai-usability/api-design-standards` — §9.5 (delete positional ctor). Winner: `ai-usability` (Section D priority 5 > priority 6). Justification: positional `record` ctors are a documented LLM error vector; fluent factory is strictly better for agent-first APIs.
- `api-contract/breaking-change-pipeline` vs `architecture/system-simplifier` — §3.6 (rename namespace). Winner: `api-contract`. Justification: Section D priority 2 (backward compatibility) dominates AI-usability improvement; the path is a renaming *pipeline*, not a rename.
- `governance/dependency-direction-enforcer` vs `performance/hot-path-optimizer` — §6 (Cause retention). Winner: `governance`. Justification: retaining the original Exception as `Cause` is a correctness/diagnostic decision; perf mitigation is a separate backlog item.

### Skill Decision Summary

| Skill | Decision | Scope |
|---|---|---|
| governance/abstraction-leakage-detector | APPROVE | No provider leakage found in `Outcome`, `Error`, `ErrorCatalog`, `ErrorCategory`. |
| governance/over-engineering-guard | APPROVE | Functional surface is restrained; no `SelectMany`/LINQ query comprehension added. |
| governance/concurrency-safety | APPROVE | `ValidationCollector` doc is explicit about thread-affinity. |
| api-contract/public-surface-diff | REJECT on §3.2, §3.5 | `PrimaryCategory` behavior divergence; `IRetryPolicy` un-obsoleted. |
| api-contract/breaking-change-pipeline | REQUIRE on §3.5, §3.6 | Deprecation pipeline for V1 retry and `Result` namespace. |
| persistence/provider-convergence | PROPOSE on §9.1 | Broaden translator coverage symmetrically across EF/Mongo/Dapper. |
| performance/compiled-query-stability | n/a | Out of scope for this audit. |
| distributed-systems/event-contract-stability | APPROVE with PROPOSE on §9.3 | `ErrorCategory` is stable; consider merging `PoisonVerdict` into it. |
| observability/observability-standards | PROPOSE on §9.2 | `OnOutcome` default is no-op; add telemetry decorator. |
| ai-usability/api-design-standards | REJECT on §3.2, PROPOSE on §3.6, §9.5 | `PrimaryCategory` doc/impl divergence is an LLM hazard. |
| ai-usability/cognitive-load-budget | PROPOSE on §9.5, §9.7 | Delete redundant ctor; collapse `PagedOutcome` onto `Outcome` composition. |
| architecture/system-simplifier | PROPOSE on §9.3, §9.7 | Remove `PoisonVerdict`; compose `PagedOutcome` from `Outcome`. |
| evolution/feature-flag-lifecycle | REQUIRE on §3.5 | V1 retry coexistence must enter deprecation pipeline this minor. |
| evolution/api-currency-verifier | REJECT on §3.6 | Namespace/model name mismatch is a currency defect. |

**Overall:** `CONDITIONAL_APPROVE` — pending §3.1, §3.2, §3.5.
