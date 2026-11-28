# DSR.Architecture V3 — Enforcement Fix Log

Date: 2026-04-18
Scope: Lockdown fixes derived from `docs/Refactors/Application/AuditReport2.md`.
Mission: convert V3 from "Correct but breakable" to "Self-protected and
enforcement-driven" with the minimum set of changes that produce
production-grade safety.

Outcome:

| Suite                                        | Result  |
|----------------------------------------------|---------|
| `src/Dsr.Architecture.Application` build     | 0/0     |
| `src/Dsr.Architecture.Analyzers` build       | 0/0     |
| Full solution build                          | 0 errors, pre-existing warnings only |
| `Dsr.Architecture.Application.Tests`         | 11/11   |
| `Dsr.Architecture.Analyzers.Tests`           | 8/8     |
| `Dsr.Architecture.Eda.Tests` (Idempotency)   | 9/9     |

---

## FIX 1 — ExceptionHandlingBehavior PII sanitization

**Problem**
Audit §2.7 / S-1: `logger.LogError(ex, …)` / `LogWarning(ex, …)` attached the
raw `Exception` object, leaking its message + stacktrace to the sink.
`throw new DomainException($"Invalid SSN {input}")` produced a log line
containing the SSN verbatim.

**Root cause**
`ex` argument to structured-logging extensions serializes the full exception
payload. No sanitization pass. `ILogger`'s default console/file sinks persist
the message without scrubbing.

**Solution**
Inject `IRequestSanitizer`. Log exception **type name** + a **sanitized
projection** of `ex.Message`. Never attach the raw `Exception`. No stacktrace
in default log output. The sanitizer is the consumer's seam for custom
redaction policy; the default (`NoOpRequestSanitizer`) returns the type name
for opaque payloads, which is the correct conservative choice.

Also wired `ApplicationTelemetry.PipelineExceptions` counter tagged by
request / exception type / error category (Phase 4).

**FILES MODIFIED**

- `src/Dsr.Architecture.Application/Behaviors/ExceptionHandlingBehavior.cs`

**WHY SAFE**

- No architectural drift: same pipeline position, same catch set, same
  `ErrorPolicyDecision` contract, same `ResultFactory` projection.
- Preserves the public behavior surface — class remains `sealed` with the
  same type parameters and generic constraints.
- `IRequestSanitizer` was already on the DI seam for `LoggingBehavior`;
  reusing it introduces zero new abstractions.
- Trade-off disclosed: stacktrace no longer reaches the log sink by default.
  Operators who rely on stacktrace for triage must register a sanitizer
  whose `Redact(Exception)` returns the desired projection — this is the
  correct safety default for regulated workloads.

---

## FIX 2 — IdempotencyBehavior key fingerprinting

**Problem**
Audit §2.7 / S-2: `IIdempotentCommand.IdempotencyKey` is consumer-supplied and
frequently derived from external request ids that carry PII
(email-based correlation ids, per-user opaque tokens, device serials).
`logger.LogInformation("Idempotent replay {Request} key={Key}.", …, key)`
shipped the raw value to the log estate.

**Root cause**
No redaction at the logging call site. Consumers with no control over the
framework's log format cannot opt out without forking.

**Solution**
Project the key to a short **SHA-256 fingerprint** (first 16 hex chars = 64
bits) before logging. Opt-in raw logging via
`LoggingRedactionOptions.LogRawIdempotencyKey = true` for trusted,
non-regulated environments. `ConcurrencyConflictException` messages no
longer include the raw key either.

**FILES MODIFIED**

- `src/Dsr.Architecture.Application/Behaviors/IdempotencyBehavior.cs`
- `src/Dsr.Architecture.Application/Settings/LoggingRedactionOptions.cs`

**WHY SAFE**

- Hashing is one-way. A 64-bit fingerprint preserves correlation ability in
  log search (duplicate keys produce duplicate hashes) without exposing the
  raw value.
- Raw-logging opt-in is explicit (`init`-only, default `false`) — consumers
  must opt in per deployment.
- No breaking change to `IIdempotentCommand` or `IIdempotencyStore`
  surfaces. The store still receives the raw key; only the **log projection**
  changes.

---

## FIX 3 — DSR0007 analyzer (DomainEventDispatcher boundary)

**Problem**
Audit §2.4.3 / H-R-1: the **entire motivation for V3** is "no broker
publish inside the transaction". The interface (`IDomainEventDispatcher`)
declares this in XML doc, and a fitness test checks pipeline-behavior
ctors — but a consumer `IDomainEventDispatcher` impl whose body calls
`IEventPublisher.PublishAsync` ships to production unchallenged.

**Root cause**
Convention-only enforcement. Interface surface has one method; body is
consumer code the framework never sees.

**Solution**
Roslyn analyzer `DSR0007_DomainEventDispatcherBoundaryAnalyzer`. For every
named type implementing `IDomainEventDispatcher`, walks the declaring syntax
references and flags any referenced symbol whose
`ContainingAssembly.Name` is outside the allowlist:

- `Dsr.Architecture.Persistence.Abstractions`
- `Dsr.Architecture.Domain`
- `Dsr.Architecture.Application.Abstractions` (for `IOutboxWriter`,
  `IDomainEventCollector`)
- `System`, `mscorlib`, `netstandard`
- `Microsoft.Extensions.Logging` / `.Options`
- `MediatR`
- The compilation's own assembly (consumer helpers)

Namespace-level hard blocks: `Confluent.Kafka`, `Azure.Messaging`,
`RabbitMQ.Client`, `Amazon.SQS`, `Amazon.SimpleNotificationService`,
`Microsoft.ServiceBus`, `Google.Cloud.PubSub`, `MongoDB`,
`StackExchange.Redis` — and **specifically `IEventPublisher`**.

**FILES MODIFIED / CREATED**

- `src/Dsr.Architecture.Analyzers/Dsr.Architecture.Analyzers.csproj`
- `src/Dsr.Architecture.Analyzers/DiagnosticDescriptors.cs`
- `src/Dsr.Architecture.Analyzers/DSR0007_DomainEventDispatcherBoundaryAnalyzer.cs`
- `src/Dsr.Architecture.Analyzers/AnalyzerReleases.Shipped.md`
- `src/Dsr.Architecture.Analyzers/AnalyzerReleases.Unshipped.md`
- `tests/Dsr.Architecture.Analyzers.Tests/DSR0007Tests.cs`
- `tests/Dsr.Architecture.Analyzers.Tests/AnalyzerTestHarness.cs`
- `src/Dsr.Architecture.sln` (added both projects)

**WHY SAFE**

- Compile-time enforcement. No runtime behavior change. No public surface
  change to the Application pipeline.
- Allowlist is narrow and explicit; ambiguity goes to REJECT by default.
  Transitive scans through consumer helpers are out of scope (documented
  caveat) to keep the analyzer deterministic.
- Severity `Error` + `isEnabledByDefault: true` — the invariant is
  constitutional. Analyzer release tracked in
  `AnalyzerReleases.Unshipped.md`.

---

## FIX 4 — DSR0003 analyzer (Result cast restriction)

**Problem**
Audit E-1: `(TResponse)(object)result` casts anywhere in a pipeline
behavior or handler bypass `ResultFactory` and lose `Result` metadata
(status, errors, correlation).

**Root cause**
Convention. `ResultFactory` is documented as the canonical constructor, but
nothing stops a developer from writing the cast inline.

**Solution**
Roslyn analyzer `DSR0003_ResultCastAnalyzer`. Flags `CastExpression` and
`AsExpression` whose target type is a type parameter **constrained to
`Dsr.Architecture.Result.IResult`**, outside the `ResultFactory` class.
Unconstrained-generic casts are ignored — they are not part of the Result
wire protocol.

**FILES MODIFIED / CREATED**

- `src/Dsr.Architecture.Analyzers/DSR0003_ResultCastAnalyzer.cs`
- `tests/Dsr.Architecture.Analyzers.Tests/DSR0003Tests.cs`

**WHY SAFE**

- Compile-time rule, severity `Error`. No runtime change.
- Allowlists the single legal home (`ResultFactory`). Scope tested via
  three unit tests:
  - flags cast in a behavior,
  - permits cast inside `ResultFactory`,
  - ignores unrelated unconstrained generic casts.

---

## FIX 5 — DSR0005 analyzer (IEventPublisher in pipeline behaviors)

**Problem**
Audit E-2: a consumer-written `IPipelineBehavior` that injects
`IEventPublisher` (ctor, field, local, or method-body use) publishes
mid-transaction, re-entrantly through the outbox. Existing fitness test
checks ctor parameters of framework-owned behaviors only.

**Root cause**
Fitness test runs against framework types only. Consumer-registered
behaviors are invisible to it.

**Solution**
Roslyn analyzer
`DSR0005_EventPublisherInPipelineBehaviorAnalyzer`. For every class
implementing `MediatR.IPipelineBehavior<,>`, flags any reference to
`IEventPublisher` — field, property, parameter, method body, local.

**FILES MODIFIED / CREATED**

- `src/Dsr.Architecture.Analyzers/DSR0005_EventPublisherInPipelineBehaviorAnalyzer.cs`
- `tests/Dsr.Architecture.Analyzers.Tests/DSR0005Tests.cs`

**WHY SAFE**

- Compile-time rule, severity `Error`. No runtime change.
- Does not flag `IEventPublisher` usage outside pipeline behaviors — the
  outbox relay still legitimately uses it.

---

## FIX 6 — TransactionRollbackSignal unwrap

**Problem**
Audit §2.4.2 Bug 2 / H-R-3: if an `ITransactionalUnitOfWork` impl wraps the
delegate exception into `AggregateException` / `TargetInvocationException` /
`UnitOfWorkException`, the `catch (TransactionRollbackSignal)` never fires.
Control falls to `catch (Exception)` which returns `ErrorCategory.Critical`
— silently demoting a handler-driven rollback to a critical failure.

**Root cause**
Exception-type-based signaling is brittle when intermediate layers
interpose wrappers.

**Solution**
In the generic `catch (Exception ex)`, walk the exception chain (bounded
depth 8) covering:
- `ex.InnerException`
- `AggregateException.InnerExceptions`
- `TargetInvocationException.InnerException`

If a preserved `TransactionRollbackSignal` is found, route to
`HandleRollback`. Same unwrap applied to `ConcurrencyConflictException`
(wrapped UoW concurrency conflicts no longer get demoted to `Critical`
either).

Also wired `ApplicationTelemetry.PipelineRollbacks` counter tagged by
request + correlation id.

**FILES MODIFIED**

- `src/Dsr.Architecture.Application/Behaviors/TransactionBehavior.cs`
- `tests/Dsr.Architecture.Application.Tests/Runtime/TransactionRollbackTests.cs` (updated ctor — added telemetry + correlation injection)

**WHY SAFE**

- No public surface change. `TransactionRollbackSignal` remains a private
  nested class; its payload shape is unchanged.
- Bounded walk (`MaxDepth = 8`) defends against pathological self-referential
  chains. Production UoW wrappers do not exceed 2–3 levels.
- Existing `TransactionRollbackTests` continue to pass unchanged.

---

## FIX 7 — FactoryCache AOT startup probe

**Problem**
Audit §2.8 row 4: `ResultFactory.FactoryCache<TResponse>` uses reflection to
resolve `op_Implicit(Result) -> TResponse`. Suppressed via
`[UnconditionalSuppressMessage(IL2090)]`. In AOT / trimmed deployments, a
consumer's `TResponse` type trimmed past its `op_Implicit` throws
`InvalidOperationException` at **first pipeline hop per request class** —
late, loud, and nondeterministic.

**Root cause**
Probe was lazy (per-type, per-first-use). Trim hazard surfaced at runtime.

**Solution**
1. Added `ResultFactory.EnsureImplicitConversionExists(Type)` that probes a
   single response type and throws `InvalidOperationException` with an
   actionable message naming the offending type and pointing at
   `DynamicDependency` as the mitigation.
2. `AddDsrApplication(...)` now scans the supplied assemblies for closed
   `IRequest<TResponse>` implementations, extracts distinct `TResponse`
   types where `TResponse : IResult`, and calls the probe on each. Failing
   here fires once at DI-build time, deterministic and debuggable.
3. Trim suppressions on the probe are justified and narrow
   (`IL2075`, `IL2062`).

**FILES MODIFIED**

- `src/Dsr.Architecture.Application/Results/ResultFactory.cs`
- `src/Dsr.Architecture.Application/DependencyInjection.cs`

**WHY SAFE**

- Opt-in: triggered automatically only when the consumer calls
  `AddDsrApplication`. Hosts that already know their `TResponse` set or
  deliberately defer validation can still avoid the scan by calling
  `EnsureImplicitConversionExists` manually per-type.
- Scan uses `Assembly.GetTypes()` with `ReflectionTypeLoadException`
  recovery (partial-load tolerance).
- Does not pre-build the factory delegate — only verifies the metadata
  exists. Cold-start cost is one reflected `GetMethod` per distinct
  `TResponse`, paid once at boot.

---

## FIX 8 — Observability counters (rollbacks / exceptions / outbox batch)

**Problem**
Audit §2.6: three counters were missing so first-incident investigations
required log grepping.

**Solution**
Added to `ApplicationTelemetry`:

- `Counter<long>  PipelineRollbacks`     → `pipeline.rollbacks_total`
- `Counter<long>  PipelineExceptions`    → `pipeline.exceptions_total`
- `Histogram<int> OutboxWriteBatchSize`  → `outbox.write_batch_size`

Wired into `TransactionBehavior` (rollbacks), `ExceptionHandlingBehavior`
(exceptions), and `DomainEventDispatchBehavior` (batch size). Tags include
`request`, `correlationId`, `exceptionType`, `category` where applicable.

**FILES MODIFIED**

- `src/Dsr.Architecture.Application/Telemetry/ApplicationTelemetry.cs`
- `src/Dsr.Architecture.Application/Behaviors/TransactionBehavior.cs`
- `src/Dsr.Architecture.Application/Behaviors/ExceptionHandlingBehavior.cs`
- `src/Dsr.Architecture.Application/Behaviors/DomainEventDispatchBehavior.cs`

**WHY SAFE**

- Additive. No existing counter semantics changed. Tag sets are consistent
  with the existing `name` / `request` tagging pattern already used by
  `UseCaseExecutions` and `DomainEventsDispatched`.
- Correlation id propagation uses the existing `ICorrelationContext` seam.

---

## FIX 9 — Pre-materialized DI arrays (Validation / Authorization / Metrics)

**Problem**
Audit §2.8 row 1 / H-R-4: `[.. validators]` etc. allocate a fresh array on
**every** MediatR behavior construction (per request in MediatR 14).
Measurable at p99.

**Root cause**
`IEnumerable<IValidator<TRequest>>` is not array-shaped when delivered by
MS.DI, so the spread-copy always fires.

**Solution**
Added three cache holders:

- `ValidatorCache<TRequest>`   (scoped, generic)
- `AuthorizerCache<TRequest>`  (scoped, generic)
- `MetricsSinkCache`           (singleton, non-generic)

Registered via `AddDsrApplication`. Each holder materializes the array in
its constructor; behaviors inject the holder and read `.Items` directly
— the array allocation moves out of the behavior's per-request hot path.

Validator / authorizer caches are scoped to remain compatible with scoped
FluentValidation validators (one cache per request scope). Metrics sinks
are singleton because they are request-type-agnostic and conventionally
stateless.

**FILES MODIFIED / CREATED**

- `src/Dsr.Architecture.Application/Behaviors/PipelineInstanceCache.cs` (new)
- `src/Dsr.Architecture.Application/Behaviors/ValidationBehavior.cs`
- `src/Dsr.Architecture.Application/Behaviors/AuthorizationBehavior.cs`
- `src/Dsr.Architecture.Application/Behaviors/MetricsBehavior.cs`
- `src/Dsr.Architecture.Application/DependencyInjection.cs`

**WHY SAFE**

- Contracts unchanged. Behaviors remain public sealed types over the same
  generic constraints.
- Scoped holders preserve correctness with scoped validators. Consumers
  who register singleton validators get singleton-speed reads
  transitively (the cache reference they hand out points to the same array).
- The spread-copy fallback is preserved in the holder's ctor for
  correctness if DI hands over a non-array enumerable.

---

## Constraints Honored

- No redesign.
- No new abstractions beyond the three sealed DI holders + three analyzer
  classes + one `EnsureImplicitConversionExists` probe method. All are
  motivated 1:1 by a specific validation-report finding.
- No breaking public contracts: `IDomainEventDispatcher`, `IEventPublisher`,
  `IRequestSanitizer`, `ApplicationTelemetry` (additive), behaviors'
  generic constraints — all unchanged.
- Targeted fixes only — remaining audit items (DSR0016, DSR0018,
  `<NoWarn>` retirement, `ICurrentUserService` removal, README rewrite,
  `MaxAttempts` as option) are out of scope per priority order.

## Test Evidence

```
Dsr.Architecture.Application.Tests   : 11/11 passing
Dsr.Architecture.Analyzers.Tests     :  8/8  passing
Dsr.Architecture.Eda.Tests (Idemp.)  :  9/9  passing
Full solution build                  :  0 errors
```

## Deferred Items

Not in scope of this lockdown pass. Track as separate PRs:

- DSR0016 (`IIntegrationEventHandler` marker enforcement) — E-5.
- DSR0018 (`DomainException` interpolated-string ban) — E-7.
- `BehaviorOrderingFitnessTests` factory-delegate registration guard — E-4.
- `MaxAttempts` / `BaseDelayMs` / `MaxDelayMs` → `ApplicationPipelineOptions`
  — E-6.
- `<NoWarn>` retirement in `Dsr.Architecture.Application.csproj`.
- `ICurrentUserService` dead-code removal + README rewrite (§2.1).
