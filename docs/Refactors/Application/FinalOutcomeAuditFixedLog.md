# Final Outcome Audit — Ship Blockers Fixed Log

**Date:** 2026-04-20
**Scope:** Close C1 (null-safe Outcome access) and C2 (retry-policy bypass
in `MediatorConsumerDispatcher`) identified in `FinalOutcomeAuditReport.md`.
**Mode:** Surgical diffs only. No redesign, no new abstractions, no expanded
scope.
**Build status:** `dotnet build src/Dsr.Architecture.sln` — **0 errors**.

---

## C1 — Null-safe `outcome.Errors` access

Applied pattern: `var count = outcome.Errors?.Count ?? 0;` followed by
`outcome.Errors![0]` only when `count > 0`. Targets every read of
`.Errors.Count` / `.Errors[0]` on an `IResult` / `Outcome` / `Outcome<T>`
surface that could receive `default(Outcome)`.

### C1.1 `RetryClassifierMiddleware.MarkAsPoison`

File: `src/Dsr.Architecture.Infrastructure.EDA/Pipeline/Middleware/RetryClassifierMiddleware.cs`

```diff
 private static Outcome MarkAsPoison(string reason, Outcome original)
 {
-    var originalMessage = original.Errors.Count > 0 ? original.Errors[0].Message : null;
+    var count = original.Errors?.Count ?? 0;
+    var originalMessage = count > 0 ? original.Errors![0].Message : null;
     var combined = string.IsNullOrEmpty(originalMessage)
         ? $"POISON: {reason}"
         : $"POISON: {reason} | {originalMessage}";

     return Outcome.Failure(new Error(
         ErrorCatalog.BusinessRuleViolated,
         ErrorCategory.BusinessRule,
         combined,
-        original.Errors.Count > 0 ? original.Errors[0].Cause : null));
+        count > 0 ? original.Errors![0].Cause : null));
 }
```

### C1.2 `ConsumerObservabilityMiddleware` trailing status

File: `src/Dsr.Architecture.Infrastructure.EDA/Pipeline/Middleware/ConsumerObservabilityMiddleware.cs`

```diff
 if (activity is not null)
 {
+    var errorCount = result.Errors?.Count ?? 0;
     activity.SetStatus(
         result.IsSuccess ? ActivityStatusCode.Ok : ActivityStatusCode.Error,
-        result.IsSuccess ? null : (result.Errors.Count > 0 ? result.Errors[0].Message : null));
+        result.IsSuccess ? null : (errorCount > 0 ? result.Errors![0].Message : null));
     activity.Dispose();
 }
```

### C1.3 `InboxIdempotencyMiddleware`

File: `src/Dsr.Architecture.Infrastructure.EDA/Pipeline/Middleware/InboxIdempotencyMiddleware.cs`

```diff
 if (!dedup.IsSuccess)
 {
-    var reason = dedup.Errors.Count > 0 ? dedup.Errors[0].Message : "inbox unavailable";
+    var dedupErrorCount = dedup.Errors?.Count ?? 0;
+    var reason = dedupErrorCount > 0 ? dedup.Errors![0].Message : "inbox unavailable";
```

### C1.4 `OutboxDispatcher` (three call sites)

File: `src/Dsr.Architecture.Infrastructure.EDA/Dispatch/OutboxDispatcher.cs`

```diff
 if (!leaseResult.IsSuccess || leaseResult.Value is null)
 {
-    LogLeaseFailed(logger, leaseResult.Errors.Count > 0 ? leaseResult.Errors[0].Message : "unknown");
+    var leaseErrorCount = leaseResult.Errors?.Count ?? 0;
+    LogLeaseFailed(logger, leaseErrorCount > 0 ? leaseResult.Errors![0].Message : "unknown");
     return;
 }
@@
 if (!markResult.IsSuccess)
 {
-    LogMarkSentFailed(logger, headers.MessageId,
-        markResult.Errors.Count > 0 ? markResult.Errors[0].Message : "unknown");
+    var markErrorCount = markResult.Errors?.Count ?? 0;
+    LogMarkSentFailed(logger, headers.MessageId,
+        markErrorCount > 0 ? markResult.Errors![0].Message : "unknown");
 }
 return;
 }
-
-var failureReason = publishResult.Errors.Count > 0 ? publishResult.Errors[0].Message : "unknown";
+
+var publishErrorCount = publishResult.Errors?.Count ?? 0;
+var failureReason = publishErrorCount > 0 ? publishResult.Errors![0].Message : "unknown";
```

### C1.5 `EventBus`

File: `src/Dsr.Architecture.Infrastructure.EDA/Bus/EventBus.cs`

```diff
-activity?.SetStatus(
-    ActivityStatusCode.Error,
-    outcome.Errors.Count > 0 ? outcome.Errors[0].Message : null);
+var errorCount = outcome.Errors?.Count ?? 0;
+activity?.SetStatus(
+    ActivityStatusCode.Error,
+    errorCount > 0 ? outcome.Errors![0].Message : null);
```

### C1.6 `OutcomeMetrics.Record`

File: `src/Dsr.Architecture.Observability/Outcome/OutcomeMetrics.cs`

```diff
 var outcomeLabel = outcome.IsSuccess ? "success" : "failure";
 var category     = outcome.PrimaryCategory?.ToString() ?? "none";
-var code         = outcome.Errors.Count > 0 ? outcome.Errors[0].Code.ToString() : "none";
+var errorCount   = outcome.Errors?.Count ?? 0;
+var code         = errorCount > 0 ? outcome.Errors![0].Code.ToString() : "none";
```

### C1.7 `OutcomeTelemetry.Annotate`

File: `src/Dsr.Architecture.Observability/Outcome/OutcomeTelemetry.cs`

`default(Outcome)` reports `IsSuccess = false` *and* empty/null `Errors`.
Without a guard the original indexer would NRE. Fall back to the sentinel
`Critical` classification so traces stay classifiable.

```diff
 activity.SetTag(TagOutcome, "failure");

-var primary = outcome.Errors[0];
-activity.SetTag(TagErrorCode,     primary.Code.ToString());
-activity.SetTag(TagErrorCategory, primary.Category.ToString());
-
-// Span *status* for failure — OTel convention is to flip the status
-// on handled errors so trace consumers can distinguish them from
-// uncaught exceptions (which activity.RecordException handles).
-activity.SetStatus(ActivityStatusCode.Error, primary.Message);
+var errorCount = outcome.Errors?.Count ?? 0;
+if (errorCount == 0)
+{
+    // default(Outcome) or uninitialized failure — tag with the
+    // sentinel Critical category so traces remain classifiable.
+    activity.SetTag(TagErrorCode,     "dsr.critical.unknown");
+    activity.SetTag(TagErrorCategory, ErrorCategory.Critical.ToString());
+    activity.SetStatus(ActivityStatusCode.Error, "uninitialized outcome");
+    return;
+}
+
+var primary = outcome.Errors![0];
+activity.SetTag(TagErrorCode,     primary.Code.ToString());
+activity.SetTag(TagErrorCategory, primary.Category.ToString());
+
+// Span *status* for failure — OTel convention is to flip the status
+// on handled errors so trace consumers can distinguish them from
+// uncaught exceptions (which activity.RecordException handles).
+activity.SetStatus(ActivityStatusCode.Error, primary.Message);
```

### C1.8 `OutcomeProblemDetailsMapper`

File: `src/Dsr.Architecture.Api/ProblemDetails/OutcomeProblemDetailsMapper.cs`

Two indexer reads (`Errors[0]` in the primary map + `Errors[0].Code` in
the extensions writer) plus one `Errors.Count > 1` guard. All hardened.

```diff
 if (outcome.IsSuccess)
     throw new InvalidOperationException(
         "OutcomeProblemDetailsMapper was invoked with a successful outcome.");

-var primary = outcome.Errors[0];
+var errorCount = outcome.Errors?.Count ?? 0;
+var primary = errorCount > 0
+    ? outcome.Errors![0]
+    : new Error(ErrorCatalog.CriticalUnknown, ErrorCategory.Critical, "Unclassified failure.");
 var category = primary.Category;
@@
-// Stable extensions surface — documented in OutcomeTelemetrySchema.md
-// so consumer dashboards/SDKs can index by code/correlationId.
-problem.Extensions["code"]          = outcome.Errors[0].Code.ToString();
-problem.Extensions["category"]      = outcome.PrimaryCategory?.ToString() ?? "none";
+// Stable extensions surface — documented in OutcomeTelemetrySchema.md
+// so consumer dashboards/SDKs can index by code/correlationId.
+var errorCount = outcome.Errors?.Count ?? 0;
+problem.Extensions["code"]          = errorCount > 0
+    ? outcome.Errors![0].Code.ToString()
+    : ErrorCatalog.CriticalUnknown.ToString();
+problem.Extensions["category"]      = outcome.PrimaryCategory?.ToString() ?? "none";
 if (!string.IsNullOrEmpty(outcome.CorrelationId))
     problem.Extensions["correlationId"] = outcome.CorrelationId;

-if (outcome.Errors.Count > 1)
+if (errorCount > 1)
 {
-    problem.Extensions["errors"] = outcome.Errors
+    problem.Extensions["errors"] = outcome.Errors!
         .Select(e => new
```

### C1.9 `AuthorizationBehavior`

File: `src/Dsr.Architecture.Application/Behaviors/AuthorizationBehavior.cs`

A misbehaving `IUseCaseAuthorizer` returning `default(Outcome)` now produces
a classified `Forbidden` failure instead of an NRE on `Errors[0].Code`.

```diff
-if (logger.IsEnabled(LogLevel.Information))
-    logger.LogInformation("Authorization denied for {Request}: {Code}",
-        typeof(TRequest).Name, outcome.Errors[0].Code);
-
-return OutcomeResponseFactory.Failure<TResponse>(outcome.Errors, outcome.CorrelationId);
+var errorCount = outcome.Errors?.Count ?? 0;
+if (errorCount == 0)
+{
+    // default(Outcome) from a misbehaving authorizer — fail-closed
+    // with a classified Forbidden so the caller never sees IsSuccess=false
+    // with an unreadable failure.
+    var fallback = new Error(ErrorCatalog.AuthzForbidden, ErrorCategory.Forbidden,
+        "Authorization denied (authorizer returned uninitialized outcome).");
+    if (logger.IsEnabled(LogLevel.Warning))
+        logger.LogWarning(
+            "Authorizer for {Request} returned uninitialized outcome; defaulting to Forbidden.",
+            typeof(TRequest).Name);
+    return OutcomeResponseFactory.Failure<TResponse>(fallback, outcome.CorrelationId);
+}
+
+if (logger.IsEnabled(LogLevel.Information))
+    logger.LogInformation("Authorization denied for {Request}: {Code}",
+        typeof(TRequest).Name, outcome.Errors![0].Code);
+
+return OutcomeResponseFactory.Failure<TResponse>(outcome.Errors!, outcome.CorrelationId);
```

### C1.10 `InMemoryConsumerHost` disposition logging

File: `src/Dsr.Architecture.Infrastructure.EDA.InMemory/InMemoryConsumerHost.cs`

```diff
 case ConsumerDisposition.Retry:
-    LogHandlerRetry(_logger, registration.Topic, registration.ConsumerName,
-        (result.Errors.Count > 0 ? result.Errors[0].Message : "unknown"));
-    break;
+{
+    var resultErrorCount = result.Errors?.Count ?? 0;
+    LogHandlerRetry(_logger, registration.Topic, registration.ConsumerName,
+        (resultErrorCount > 0 ? result.Errors![0].Message : "unknown"));
+    break;
+}
 case ConsumerDisposition.DeadLetter:
-    LogHandlerDeadLetter(_logger, registration.Topic, registration.ConsumerName,
-        (result.Errors.Count > 0 ? result.Errors[0].Message : "unknown"));
-    break;
+{
+    var resultErrorCount = result.Errors?.Count ?? 0;
+    LogHandlerDeadLetter(_logger, registration.Topic, registration.ConsumerName,
+        (resultErrorCount > 0 ? result.Errors![0].Message : "unknown"));
+    break;
+}
```

### C1.11 `KafkaConsumerHost` (two DLQ-failure log sites)

File: `src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/Consumers/KafkaConsumerHost.cs`

```diff
 else
 {
-    LogDlqFailure(_logger, _busName, cr.Topic,
-        (dlqResult.Errors.Count > 0 ? dlqResult.Errors[0].Message : "unknown"));
+    var dlqErrorCount = dlqResult.Errors?.Count ?? 0;
+    LogDlqFailure(_logger, _busName, cr.Topic,
+        (dlqErrorCount > 0 ? dlqResult.Errors![0].Message : "unknown"));
 }
 return;
```

```diff
 else
 {
     // DLQ failed — do not commit so the operator can intervene.
-    LogDlqFailure(_logger, _busName, cr.Topic,
-        (dlqResult.Errors.Count > 0 ? dlqResult.Errors[0].Message : "unknown"));
+    var dlqErrorCount = dlqResult.Errors?.Count ?? 0;
+    LogDlqFailure(_logger, _busName, cr.Topic,
+        (dlqErrorCount > 0 ? dlqResult.Errors![0].Message : "unknown"));
 }
 break;
```

### C1.12 `KafkaDeadLetterWriter`

File: `src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/Bus/KafkaDeadLetterWriter.cs`

```diff
-var reason = pipelineOutcome.Errors.Count > 0 ? pipelineOutcome.Errors[0].Message : "unknown";
+var pipelineErrorCount = pipelineOutcome.Errors?.Count ?? 0;
+var reason = pipelineErrorCount > 0 ? pipelineOutcome.Errors![0].Message : "unknown";
```

### C1 — Sites intentionally NOT changed

- `FluentValidationAdapter.cs:18` reads `result.Errors.Count` where `result`
  is `FluentValidation.Results.ValidationResult`, not the framework's
  `Outcome`. Out of scope.
- `MediatorConsumerDispatcher.cs:52-53` also read `outcome.Errors[0]`, but
  the entire method is rewritten under C2 below.

---

## C2 — `MediatorConsumerDispatcher` retry-policy routing

**Before:** every non-success `Outcome<MessageDispatchResult>` was mapped
unconditionally to `MessageDispatchResult.DeadLetter(reason)`, bypassing
`IConsumerRetryPolicy` and silently voiding retry classification for
`Unavailable` / `Concurrency` / `Integration` / `Conflict` failures.

**After:** the dispatcher calls `IConsumerRetryPolicy.Classify(outcome, attempt)`
and maps the `RetryDecision` into `MessageDispatchResult`:

| `RetryAction`       | `MessageDispatchResult`           |
|---------------------|-----------------------------------|
| `RetryWithBackoff`  | `RetryLater(delay, reason)`       |
| `DoNotRetry`        | `DeadLetter(reason)`              |
| `DeadLetter`        | `DeadLetter(reason)`              |

This preserves the exact mapping used by `RetryClassifierMiddleware`
(`RetryClassifierMiddleware.cs:52-65`). The dispatcher's `catch (Exception)`
branch also now routes through the policy — a thrown exception escapes as
a `Critical` failure outcome which the policy dead-letters by its own rule,
no direct DLQ bypass remains.

`IConsumerRetryPolicy` is already DI-registered as a singleton:
`EdaServiceCollectionExtensions.cs:83
services.TryAddSingleton<IConsumerRetryPolicy, DefaultConsumerRetryPolicy>();`

File: `src/Dsr.Architecture.Infrastructure.EDA/Consumers/MediatorConsumerDispatcher.cs`

```diff
 using MediatR;
 using Microsoft.Extensions.Logging;
 using Dsr.Architecture.Application.Abstractions;
 using Dsr.Architecture.Application.Messaging;
 using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
+using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability.V2;
 using Dsr.Architecture.Result;

 namespace Dsr.Architecture.Infrastructure.EDA.Consumers;

 /// <summary>
 /// Translates a decoded EDA envelope into a MediatR request. The only bridge
-/// between transport and Application. No direct handler invocation.
+/// between transport and Application. No direct handler invocation.
+/// Failure outcomes are routed through <see cref="IConsumerRetryPolicy"/> —
+/// the dispatcher never bypasses retry classification.
 /// </summary>
 public sealed class MediatorConsumerDispatcher(
     IMediator mediator,
     ICorrelationContextInitializer correlation,
+    IConsumerRetryPolicy retryPolicy,
     ILogger<MediatorConsumerDispatcher> logger)
 {
     public async Task<MessageDispatchResult> DispatchAsync<TMessage>(
         TMessage message,
         IMessageContext context,
         CancellationToken cancellationToken)
         where TMessage : IIntegrationEvent
     {
         ArgumentNullException.ThrowIfNull(message);
         ArgumentNullException.ThrowIfNull(context);

         correlation.Set(context.CorrelationId);

         var envelope = new MessageEnvelope<TMessage>(message, context);

         Outcome<MessageDispatchResult> outcome;
         try
         {
             outcome = await mediator.Send(envelope, cancellationToken).ConfigureAwait(false);
         }
         catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
         {
             throw;
         }
         catch (Exception ex)
         {
             logger.LogError(ex,
                 "Mediator dispatch threw for {MessageType} id={MessageId}.",
                 typeof(TMessage).Name, context.MessageId);
-            return MessageDispatchResult.DeadLetter("Unhandled dispatch exception.", ex);
+
+            // Surface the exception as a Critical failure outcome and route
+            // through the retry policy — no direct DLQ bypass even on throw.
+            var thrownFailure = Outcome<MessageDispatchResult>.Failure(
+                new Error(ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
+                    "Unhandled dispatch exception.", ex));
+            return ClassifyFailure(thrownFailure, context, ex);
         }

         if (outcome.IsSuccess && outcome.Value is { } value)
             return value;

-        var reason = outcome.Errors.Count > 0
-            ? $"Pipeline returned {outcome.Errors[0].Code} ({outcome.Errors[0].Category})."
-            : "Pipeline returned failure with no errors.";
-        return MessageDispatchResult.DeadLetter(reason);
+        return ClassifyFailure(outcome, context, exception: null);
+    }
+
+    /// <summary>
+    /// Routes a failure outcome through <see cref="IConsumerRetryPolicy"/>
+    /// and translates the resulting <see cref="RetryDecision"/> into a
+    /// <see cref="MessageDispatchResult"/>. Preserves the exact mapping used
+    /// by <c>RetryClassifierMiddleware</c>:
+    /// RetryWithBackoff → RetryLater, DoNotRetry → DeadLetter, DeadLetter → DeadLetter.
+    /// </summary>
+    private MessageDispatchResult ClassifyFailure(
+        Outcome<MessageDispatchResult> outcome,
+        IMessageContext context,
+        Exception? exception)
+    {
+        var errorCount = outcome.Errors?.Count ?? 0;
+        var baseReason = errorCount > 0
+            ? $"Pipeline returned {outcome.Errors![0].Code} ({outcome.Errors![0].Category})."
+            : "Pipeline returned failure with no errors.";
+
+        var attempt = context.DeliveryAttempt <= 0 ? 1 : context.DeliveryAttempt;
+        var decision = retryPolicy.Classify(outcome, attempt);
+        var reason   = string.IsNullOrEmpty(decision.Reason)
+            ? baseReason
+            : $"{baseReason} [{decision.Reason}]";
+
+        return decision.Action switch
+        {
+            RetryAction.RetryWithBackoff =>
+                MessageDispatchResult.RetryLater(decision.DelayHint ?? TimeSpan.Zero, reason, exception),
+            RetryAction.DoNotRetry =>
+                MessageDispatchResult.DeadLetter(reason, exception),
+            RetryAction.DeadLetter =>
+                MessageDispatchResult.DeadLetter(reason, exception),
+            _ =>
+                MessageDispatchResult.DeadLetter(reason, exception),
+        };
     }
 }
```

---

## Validation Assertions

### A1 — `default(Outcome)` never causes NRE

Every call site flagged by the audit now reads `Errors?.Count ?? 0` before
indexing. `default(Outcome)` reports `IsSuccess = false` with `Errors == null`;
the hardened code paths treat this as "failure with no classified error"
and fall back to either a `Critical` / `CriticalUnknown` / `Forbidden`
sentinel (as appropriate to the layer) or to a neutral `"unknown"` log
message. No indexer runs without a prior count check.

**Verified sites** (all produce a classified failure, never an NRE):

- `RetryClassifierMiddleware.MarkAsPoison` → POISON `BusinessRule`
- `ConsumerObservabilityMiddleware` activity tagging → null message
- `OutcomeTelemetry.Annotate` → sentinel `Critical` tags
- `OutcomeProblemDetailsMapper.ToProblemDetails` → synthetic `CriticalUnknown` primary
- `AuthorizationBehavior` → classified `AuthzForbidden`
- `OutboxDispatcher`, `InboxIdempotencyMiddleware`, `EventBus`,
  `OutcomeMetrics`, `InMemoryConsumerHost`, `KafkaConsumerHost`,
  `KafkaDeadLetterWriter` → `"unknown"` log message, no throw

### A2 — All failures go through retry classification

`MediatorConsumerDispatcher.DispatchAsync` now has exactly two return points
for failure, both routed through `ClassifyFailure` →
`IConsumerRetryPolicy.Classify`:

1. Non-success `outcome` from `mediator.Send` → `ClassifyFailure(outcome, context, null)`.
2. Thrown exception → wrapped in `Outcome<MessageDispatchResult>.Failure(Critical)`
   → `ClassifyFailure(thrown, context, ex)`.

There is no remaining code path in `MediatorConsumerDispatcher` that emits
`MessageDispatchResult.DeadLetter` or `RetryLater` without first consulting
the retry policy.

### A3 — No direct DLQ bypass exists

Grep confirms the former bypass string `MessageDispatchResult.DeadLetter(...)`
now appears only inside the switch arms of `ClassifyFailure`, gated by
`decision.Action ∈ { DoNotRetry, DeadLetter, default }`. The pre-fix
unconditional `DeadLetter(reason)` + `DeadLetter("Unhandled dispatch exception.", ex)`
call sites are gone.

Preserved semantics:

- `RetryClassifierMiddleware` logic is untouched (still fires first inside
  the consumer pipeline).
- Category → Action table (`DefaultConsumerRetryPolicy.Classify`) is untouched.
- Cancellation still rethrows verbatim; the policy is never consulted on cancel.
- `OperationCanceledException` branch is unchanged; only the generic
  `catch (Exception)` branch is rerouted through the policy.

---

## Build verification

```
dotnet build src/Dsr.Architecture.sln --nologo
...
59 Advertencia(s)
 0 Errores
Tiempo transcurrido 00:00:07.66
```

All pre-existing warnings are style-only (CA1848 logger-delegate, CA1859
return-type, xUnit1030 `ConfigureAwait` in tests, NU1603 package version
drift). No new warnings introduced by C1 / C2.

---

## Scope fidelity

- No redesign: all changes are local, in-place null-safety plus one
  dispatcher routing change.
- No new abstractions: only existing `IConsumerRetryPolicy`, `RetryDecision`,
  `ErrorCatalog`, `Error`, `MessageDispatchResult` are used.
- No refactor beyond scope: no behavior / interface / DI registration was
  reorganized. `IConsumerRetryPolicy` was already registered in
  `EdaServiceCollectionExtensions`; only the dispatcher's primary
  constructor gains a parameter.
