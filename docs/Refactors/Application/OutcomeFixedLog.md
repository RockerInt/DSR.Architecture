# Outcome Tier 0 Fix Log

**Date:** 2026-04-20
**Scope:** Tier 0 defects identified in `OutcomeAuditReport.md` §3.1, §3.2, §3.5
**Build status:** `dotnet build src/Dsr.Architecture.sln` — 0 errors, 16 warnings (pre-existing)

---

## Fix 1 — `default(Outcome<T>)` is NOT success

Approach: added a private `bool _initialized` sentinel field to each outcome
struct. `default(Outcome<T>)` / `default(Outcome)` / `default(PagedOutcome<T>)`
has `_initialized = false` and is therefore treated as failure. Both
constructors (parameterless for JSON round-trip and private factory ctor) set
`_initialized = true`. `IsSuccess` now requires both the sentinel and a
non-null empty `Errors` list.

### FILE: src/Dsr.Architecture.Result/Outcome.cs
### TYPE: UPDATE
### DIFF:
```diff
 public readonly record struct Outcome<T> : IResult<T>
 {
+    // Sentinel initialization flag. default(Outcome<T>) has _initialized = false
+    // and is therefore NEVER considered success — closes the silent-success hole.
+    private readonly bool _initialized;
+
     [JsonInclude]
     public T? Value { get; }

     [JsonInclude]
     public IReadOnlyList<Error> Errors { get; }

     [JsonInclude]
     public string CorrelationId { get; }

     [JsonIgnore]
-    public bool IsSuccess => Errors.Count == 0;
+    public bool IsSuccess => _initialized && Errors is not null && Errors.Count == 0;

     [JsonIgnore]
     public bool IsFailure => !IsSuccess;

     [JsonIgnore]
-    public ErrorCategory? PrimaryCategory =>
-        Errors.Count == 0 ? null : Errors[0].Category;
+    public ErrorCategory? PrimaryCategory =>
+        !_initialized ? ErrorCategory.Critical
+        : Errors is null || Errors.Count == 0 ? null
+        : ErrorCategoryPrecedence.HighestPrecedence(Errors);

     // Record-struct parameterless ctor for serializer round-trip.
     public Outcome()
     {
+        _initialized  = true;
         Value         = default;
         Errors        = ImmutableArray<Error>.Empty;
         CorrelationId = string.Empty;
     }

     private Outcome(T? value, IReadOnlyList<Error> errors, string correlationId)
     {
+        _initialized  = true;
         Value         = value;
         Errors        = errors;
         CorrelationId = correlationId;
     }
```

### FILE: src/Dsr.Architecture.Result/Outcome.NonGeneric.cs
### TYPE: UPDATE
### DIFF:
```diff
 public readonly record struct Outcome : IResult
 {
+    // Sentinel initialization flag. default(Outcome) has _initialized = false
+    // and is therefore NEVER considered success — closes the silent-success hole.
+    private readonly bool _initialized;
+
     [JsonInclude]
     public IReadOnlyList<Error> Errors { get; }

     [JsonInclude]
     public string CorrelationId { get; }

     [JsonIgnore]
-    public bool IsSuccess => Errors.Count == 0;
+    public bool IsSuccess => _initialized && Errors is not null && Errors.Count == 0;

     [JsonIgnore]
     public bool IsFailure => !IsSuccess;

     [JsonIgnore]
-    public ErrorCategory? PrimaryCategory =>
-        Errors.Count == 0 ? null : Errors[0].Category;
+    public ErrorCategory? PrimaryCategory =>
+        !_initialized ? ErrorCategory.Critical
+        : Errors is null || Errors.Count == 0 ? null
+        : ErrorCategoryPrecedence.HighestPrecedence(Errors);

     public Outcome()
     {
+        _initialized  = true;
         Errors        = ImmutableArray<Error>.Empty;
         CorrelationId = string.Empty;
     }

     private Outcome(IReadOnlyList<Error> errors, string correlationId)
     {
+        _initialized  = true;
         Errors        = errors;
         CorrelationId = correlationId;
     }
```

### FILE: src/Dsr.Architecture.Result/Paging/PagedOutcome.cs
### TYPE: UPDATE
### DIFF:
```diff
 public readonly record struct PagedOutcome<T> : IResult<IReadOnlyList<T>>
 {
+    // Sentinel initialization flag. default(PagedOutcome<T>) has _initialized = false
+    // and is therefore NEVER considered success — closes the silent-success hole.
+    private readonly bool _initialized;
+
     [JsonInclude]
     public IReadOnlyList<T> Items { get; }

     [JsonInclude]
     public PageInfo? Page { get; }

     [JsonInclude]
     public IReadOnlyList<Error> Errors { get; }

     [JsonInclude]
     public string CorrelationId { get; }

     [JsonIgnore]
-    public bool IsSuccess => Errors.Count == 0;
+    public bool IsSuccess => _initialized && Errors is not null && Errors.Count == 0;

     [JsonIgnore]
     public IReadOnlyList<T>? Value => IsSuccess ? Items : null;

     [JsonIgnore]
-    public ErrorCategory? PrimaryCategory =>
-        Errors.Count == 0 ? null : Errors[0].Category;
+    public ErrorCategory? PrimaryCategory =>
+        !_initialized ? ErrorCategory.Critical
+        : Errors is null || Errors.Count == 0 ? null
+        : ErrorCategoryPrecedence.HighestPrecedence(Errors);

     public PagedOutcome()
     {
+        _initialized  = true;
         Items         = ImmutableArray<T>.Empty;
         Page          = null;
         Errors        = ImmutableArray<Error>.Empty;
         CorrelationId = string.Empty;
     }

     private PagedOutcome(IReadOnlyList<T> items, PageInfo? page, IReadOnlyList<Error> errors, string correlationId)
     {
+        _initialized  = true;
         Items         = items;
         Page          = page;
         Errors        = errors;
         CorrelationId = correlationId;
     }
```

---

## Fix 2 — `PrimaryCategory` is precedence-based

Approach: added `internal static class ErrorCategoryPrecedence` alongside
the `ErrorCategory` enum. Exposes `Rank(category)` (higher = higher
precedence) and `HighestPrecedence(errors)` (order-independent max across
the list). All three outcome shapes now call `HighestPrecedence` rather
than `Errors[0].Category`.

Precedence table: `Critical(100) > Concurrency(90) > Conflict(80) >
Integration(70) > Unavailable(60) > BusinessRule(50) > Validation(40) >
NotFound(30) > Forbidden(20) > Unauthorized(10)`.

### FILE: src/Dsr.Architecture.Result/ErrorCategory.cs
### TYPE: UPDATE
### DIFF:
```diff
     /// <summary>Unexpected failure — typically an exception translated by IErrorPolicy.</summary>
     Critical
 }
+
+/// <summary>
+/// Ranks <see cref="ErrorCategory"/> values for <c>PrimaryCategory</c>
+/// resolution. Higher rank = higher precedence. Order-independent — the
+/// highest-precedence category across an error list wins, regardless of
+/// insertion order.
+/// </summary>
+internal static class ErrorCategoryPrecedence
+{
+    /// <summary>Returns the precedence rank for <paramref name="category"/>. Higher wins.</summary>
+    internal static int Rank(ErrorCategory category) => category switch
+    {
+        ErrorCategory.Critical     => 100,
+        ErrorCategory.Concurrency  => 90,
+        ErrorCategory.Conflict     => 80,
+        ErrorCategory.Integration  => 70,
+        ErrorCategory.Unavailable  => 60,
+        ErrorCategory.BusinessRule => 50,
+        ErrorCategory.Validation   => 40,
+        ErrorCategory.NotFound     => 30,
+        ErrorCategory.Forbidden    => 20,
+        ErrorCategory.Unauthorized => 10,
+        _                          => 0,
+    };
+
+    /// <summary>
+    /// Returns the highest-precedence <see cref="ErrorCategory"/> across
+    /// <paramref name="errors"/>. Caller guarantees <paramref name="errors"/>
+    /// is non-null and non-empty.
+    /// </summary>
+    internal static ErrorCategory HighestPrecedence(IReadOnlyList<Error> errors)
+    {
+        var best      = errors[0].Category;
+        var bestRank  = Rank(best);
+        for (var i = 1; i < errors.Count; i++)
+        {
+            var r = Rank(errors[i].Category);
+            if (r > bestRank) { best = errors[i].Category; bestRank = r; }
+        }
+        return best;
+    }
+}
```

---

## Fix 3 — V1 `IRetryPolicy` removed

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Reliability/IRetryPolicy.cs
### TYPE: DELETE

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Reliability/RetryDecision.cs
### TYPE: DELETE

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Reliability/RetryAction.cs
### TYPE: DELETE

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Reliability/RetryPolicyOptions.cs
### TYPE: DELETE

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Reliability/ExponentialBackoffRetryPolicy.cs
### TYPE: DELETE

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Reliability/RetryPolicyOptionsValidator.cs
### TYPE: DELETE

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Configuration/IEdaBuilder.cs
### TYPE: UPDATE
### DIFF:
```diff
 using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
 using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
 using Dsr.Architecture.Infrastructure.EDA.Abstractions.Inbox;
 using Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox;
-using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability;
 using Dsr.Architecture.Infrastructure.EDA.Abstractions.Routing;
 using Dsr.Architecture.Infrastructure.EDA.Abstractions.Serialization;
 using Microsoft.Extensions.DependencyInjection;
@@
 ///   <item><description><b>Routing / Mapping</b> — <see cref="UseTopicResolver{TResolver}"/>, <see cref="MapEvent{TEvent}"/>.</description></item>
-///   <item><description><b>Reliability</b> — <see cref="ConfigureRetry"/>.</description></item>
 ///   <item><description><b>Pipeline</b> — <see cref="ConfigureConsumerPipeline"/>.</description></item>
@@
-    // ── Reliability ───────────────────────────────────────────────────────
-
-    /// <summary>Mutates the default retry policy options.</summary>
-    IEdaBuilder ConfigureRetry(Action<RetryPolicyOptions> configure);
-
     // ── Pipeline ──────────────────────────────────────────────────────────
```

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Configuration/EdaBuilder.cs
### TYPE: UPDATE
### DIFF:
```diff
 using Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox;
-using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability;
 using Dsr.Architecture.Infrastructure.EDA.Abstractions.Routing;
@@
-    public IEdaBuilder ConfigureRetry(Action<RetryPolicyOptions> configure)
-    {
-        ArgumentNullException.ThrowIfNull(configure);
-        Services.Configure(configure);
-        return this;
-    }
-
     public IEdaBuilder AddTransport<TTransport>(Action<TTransport> configure)
```

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Configuration/EdaServiceCollectionExtensions.cs
### TYPE: UPDATE
### DIFF:
```diff
 using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability;
+using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability.V2;
 using Dsr.Architecture.Infrastructure.EDA.Abstractions.Routing;
@@
 using Dsr.Architecture.Infrastructure.EDA.Bus;
 using Dsr.Architecture.Infrastructure.EDA.Dispatch;
 using Dsr.Architecture.Infrastructure.EDA.Reliability;
+using Dsr.Architecture.Infrastructure.EDA.Retry.V2;
 using Dsr.Architecture.Infrastructure.EDA.Routing;
@@
-        services.TryAddSingleton<IRetryPolicy, ExponentialBackoffRetryPolicy>();
+        services.TryAddSingleton<IConsumerRetryPolicy, DefaultConsumerRetryPolicy>();
         services.TryAddSingleton<IPoisonClassifier, DefaultPoisonClassifier>();
@@
         services.AddOptions<EdaConsumerPipelineOptions>();
-        services.AddOptions<RetryPolicyOptions>();
         services.AddOptions<OutboxDispatcherOptions>();
@@
         services.TryAddEnumerable(
             ServiceDescriptor.Singleton<IValidateOptions<OutboxDispatcherOptions>, OutboxDispatcherOptionsValidator>());
-        services.TryAddEnumerable(
-            ServiceDescriptor.Singleton<IValidateOptions<RetryPolicyOptions>, RetryPolicyOptionsValidator>());
```

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Dispatch/OutboxDispatcher.cs
### TYPE: UPDATE
### DIFF:
```diff
 using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
 using Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox;
-using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability;
+using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability.V2;
 using Dsr.Architecture.Infrastructure.EDA.Telemetry;
@@
-/// according to the registered <see cref="IRetryPolicy"/>. One instance per
-/// hosted process; multiple instances coordinate through the lease.
+/// according to the registered <see cref="IConsumerRetryPolicy"/>. One
+/// instance per hosted process; multiple instances coordinate through the
+/// lease.
@@
-        var retry = sp.GetRequiredService<IRetryPolicy>();
+        var retry = sp.GetRequiredService<IConsumerRetryPolicy>();
@@
-        IRetryPolicy retry,
+        IConsumerRetryPolicy retry,
         CancellationToken cancellationToken)
@@
-        var decision = retry.Evaluate(record.DeliveryAttempt, exception: null, publishResult);
+        var decision = retry.Classify(publishResult, record.DeliveryAttempt);
         activity?.SetStatus(ActivityStatusCode.Error, failureReason);

-        if (decision.Action == RetryAction.DeadLetter)
+        if (decision.Action == RetryAction.DeadLetter || decision.Action == RetryAction.DoNotRetry)
         {
             await store
                 .MoveToDeadLetterAsync(record.MessageId, decision.Reason ?? failureReason, cancellationToken)
                 .ConfigureAwait(false);
             EdaMeters.DeadLetters.Add(1, topicTag,
                 new KeyValuePair<string, object?>("reason", decision.Reason ?? "exhausted"));
             LogDeadLettered(logger, headers.MessageType, headers.MessageId,
                 decision.Reason ?? failureReason);
         }
         else
         {
-            var nextAttempt = timeProvider.GetUtcNow().UtcDateTime + decision.Delay;
+            var delay = decision.DelayHint ?? TimeSpan.Zero;
+            var nextAttempt = timeProvider.GetUtcNow().UtcDateTime + delay;
             await store
                 .MarkFailedAsync(record.MessageId, failureReason, nextAttempt, cancellationToken)
                 .ConfigureAwait(false);
             EdaMeters.Retries.Add(1, topicTag);
-            LogRetryScheduled(logger, headers.MessageType, headers.MessageId, decision.Delay);
+            LogRetryScheduled(logger, headers.MessageType, headers.MessageId, delay);
         }
     }
```

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Pipeline/Middleware/RetryClassifierMiddleware.cs
### TYPE: UPDATE
### DIFF:
```diff
 using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
 using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
 using Dsr.Architecture.Infrastructure.EDA.Abstractions.Pipeline;
 using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability;
+using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability.V2;
 using Dsr.Architecture.Infrastructure.EDA.Telemetry;
 using Dsr.Architecture.Result;
@@
-/// poison, then <see cref="IRetryPolicy"/> for attempt-count-based decisions.
+/// poison, then <see cref="IConsumerRetryPolicy"/> for category-driven
+/// attempt-count decisions.
 /// </summary>
 internal sealed class RetryClassifierMiddleware(
-    IRetryPolicy retryPolicy,
+    IConsumerRetryPolicy retryPolicy,
     IPoisonClassifier poisonClassifier) : IConsumerMiddleware
 {
-    private readonly IRetryPolicy _retryPolicy = retryPolicy
+    private readonly IConsumerRetryPolicy _retryPolicy = retryPolicy
         ?? throw new ArgumentNullException(nameof(retryPolicy));
@@
-        var decision = _retryPolicy.Evaluate(context.DeliveryAttempt, exception: null, outcome);
+        var decision = _retryPolicy.Classify(outcome, context.DeliveryAttempt);
         switch (decision.Action)
         {
             case RetryAction.DeadLetter:
+            case RetryAction.DoNotRetry:
                 EdaMeters.DeadLetters.Add(1, topicTag, consumerTag,
                     new KeyValuePair<string, object?>("reason", decision.Reason ?? "exhausted"));
                 return MarkAsPoison(decision.Reason ?? "exhausted", outcome);

-            case RetryAction.Drop:
-                return Outcome.Success();
-
-            case RetryAction.Retry:
+            case RetryAction.RetryWithBackoff:
             default:
                 EdaMeters.Retries.Add(1, topicTag, consumerTag);
                 return outcome;
         }
     }
```

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Reliability/IPoisonClassifier.cs
### TYPE: UPDATE
### DIFF:
```diff
-/// Classifies a failed delivery as poison (terminal — go to DLQ) or as
-/// retryable (consult <see cref="IRetryPolicy"/>). Either
+/// Classifies a failed delivery as poison (terminal — go to DLQ) or as
+/// retryable (consult the consumer retry policy). Either
 /// <paramref name="exception"/> or <paramref name="outcome"/> may be
```

### FILE: src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Configuration/EdaOptions.cs
### TYPE: UPDATE
### DIFF:
```diff
-using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability;
-
 namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
@@
     /// <summary>Hard ceiling on the EnqueueAsync call. Default: 30 seconds.</summary>
     public TimeSpan PublishTimeout { get; set; } = TimeSpan.FromSeconds(30);
-
-    /// <summary>Default retry policy for the bus. May be overridden per consumer.</summary>
-    public RetryPolicyOptions DefaultRetry { get; set; } = new();
 }
```

### FILE: src/Dsr.Architecture.Infrastructure.EDA/Configuration/EdaOptionsValidator.cs
### TYPE: UPDATE
### DIFF:
```diff
         if (options.PublishTimeout <= TimeSpan.Zero)
         {
             failures.Add("EdaOptions.PublishTimeout must be > 0.");
         }
-
-        if (options.DefaultRetry is null)
-        {
-            failures.Add("EdaOptions.DefaultRetry must not be null.");
-        }
-        else
-        {
-            if (options.DefaultRetry.MaxAttempts < 1)
-            {
-                failures.Add("EdaOptions.DefaultRetry.MaxAttempts must be >= 1.");
-            }
-            if (options.DefaultRetry.BaseDelay <= TimeSpan.Zero)
-            {
-                failures.Add("EdaOptions.DefaultRetry.BaseDelay must be > 0.");
-            }
-            if (options.DefaultRetry.MaxDelay < options.DefaultRetry.BaseDelay)
-            {
-                failures.Add("EdaOptions.DefaultRetry.MaxDelay must be >= BaseDelay.");
-            }
-        }

         return failures.Count == 0
```

---

## Validation

- `default(Outcome<T>)` is **NOT** success.
  - `_initialized = false` for `default(...)`; `IsSuccess = _initialized && Errors is not null && Errors.Count == 0`; both conjuncts false for defaults.
  - Applies to `Outcome<T>`, `Outcome`, `PagedOutcome<T>`.
- `PrimaryCategory` is **precedence-based**.
  - Resolved via `ErrorCategoryPrecedence.HighestPrecedence(Errors)`.
  - Order-independent: the highest-precedence category wins regardless of insertion order.
- **Only one retry policy exists**.
  - `IRetryPolicy`, `RetryDecision` (V1), `RetryAction` (V1), `RetryPolicyOptions`, `ExponentialBackoffRetryPolicy`, `RetryPolicyOptionsValidator` deleted.
  - All production usages migrated to `IConsumerRetryPolicy` / `RetryDecision` (V2) / `RetryAction` (V2).
  - `grep -R "IRetryPolicy\b" src/` returns zero matches.
- `dotnet build src/Dsr.Architecture.sln` — **0 errors**.
