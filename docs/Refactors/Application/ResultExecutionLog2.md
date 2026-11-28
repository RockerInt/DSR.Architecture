# ResultExecutionLog2 — Phase 2 Internal Migration

**Initiative:** RESULT-2026-Q2
**Phase:** 2 — Internal Migration (V2 default)
**Branch:** `ClaudeRefactor` (post-v14.0.0 soak period)
**Date:** 2026-04-20

---

## 1. CHANGES APPLIED (PR-STYLE)

| # | File | Type | Purpose |
|---|------|------|---------|
| 1 | `src/Dsr.Architecture.Application/Settings/ApplicationPipelineOptions.cs` | UPDATE | `UseV2Outcome` default `false` → `true` |
| 2 | `src/Directory.Build.props` | UPDATE | Removed framework-wide `CS0618` NoWarn; added `WarningsAsErrors` for `DSR_RES_001`/`002` |
| 3 | `src/Dsr.Architecture.Result/Dsr.Architecture.Result.csproj` | UPDATE | Scoped `CS0618` NoWarn to this project only (V1 factories self-reference) |
| 4 | `src/Dsr.Architecture.Analyzers/DiagnosticDescriptors.cs` | UPDATE | DSR_DOM_001 `Info → Warning`; DSR_RES_001/002 `Warning → Error`; add DSR_RES_003 descriptor |
| 5 | `src/Dsr.Architecture.Analyzers/DSR_RES_003_NoNewV1ResultConstructionAnalyzer.cs` | CREATE | Blocks new V1 `Result`/`Result<T>` construction inside framework-internal assemblies; exempts `LegacyResultAdapter` + `Dsr.Architecture.Result` project |
| 6 | `src/Dsr.Architecture.Application/Behaviors/ValidationBehavior.cs` | UPDATE | `[Obsolete(DSR_RES_OBS_12)]` |
| 7 | `src/Dsr.Architecture.Application/Behaviors/AuthorizationBehavior.cs` | UPDATE | `[Obsolete(DSR_RES_OBS_13)]` |
| 8 | `src/Dsr.Architecture.Application/Behaviors/LoggingBehavior.cs` | UPDATE | `[Obsolete(DSR_RES_OBS_14)]` |
| 9 | `src/Dsr.Architecture.Application/Behaviors/MetricsBehavior.cs` | UPDATE | `[Obsolete(DSR_RES_OBS_15)]` |
| 10 | `src/Dsr.Architecture.Application/Behaviors/ExceptionHandlingBehavior.cs` | UPDATE | `[Obsolete(DSR_RES_OBS_16)]` |
| 11 | `src/Dsr.Architecture.Application/Behaviors/IdempotencyBehavior.cs` | UPDATE | `[Obsolete(DSR_RES_OBS_11)]` |
| 12 | `src/Dsr.Architecture.Application/Behaviors/TransactionBehavior.cs` | UPDATE | `[Obsolete(DSR_RES_OBS_10)]` |
| 13 | `src/Dsr.Architecture.Application/Behaviors/DomainEventDispatchBehavior.cs` | UPDATE | `[Obsolete(DSR_RES_OBS_17)]` |
| 14 | `src/Dsr.Architecture.Application/DependencyInjection.cs` | UPDATE | V2 pipeline is DEFAULT; V1 registered only when `UseV2Outcome=false` (opt-out compat) |
| 15 | `.github/workflows/analyzer-severity-enforcement.yml` | CREATE | CI job: `-p:WarningsAsErrors="DSR_RES_001;DSR_RES_002;DSR_RES_003"` |
| 16 | `docs/Refactors/Application/ResultMigrationPlaybook.md` | CREATE | Consumer migration patterns (mechanical rewrites + analyzer-guided) |

## 2. KEY DIFFS

### 2.1 `ApplicationPipelineOptions.UseV2Outcome`

```diff
-    public bool UseV2Outcome             { get; init; } = false;
+    public bool UseV2Outcome             { get; init; } = true;
```

### 2.2 `Directory.Build.props`

```diff
-    <NoWarn>$(NoWarn);CS0618</NoWarn>
+    <WarningsAsErrors>$(WarningsAsErrors);DSR_RES_001;DSR_RES_002</WarningsAsErrors>
```

### 2.3 `Dsr.Architecture.Result.csproj`

```diff
+    <NoWarn>$(NoWarn);CS0618</NoWarn>
```

Scoped to this project only. Cannot remove until Phase 3 V1 deletion
because V1 factory methods (`Result<T>.Error`, `Result<T>.Invalid`, …)
reference each other's obsoleted members.

### 2.4 `DiagnosticDescriptors.cs`

```diff
 // DSR_DOM_001
-        defaultSeverity:    DiagnosticSeverity.Info,
+        defaultSeverity:    DiagnosticSeverity.Warning,

 // DSR_RES_001
-        defaultSeverity:    DiagnosticSeverity.Warning,
+        defaultSeverity:    DiagnosticSeverity.Error,

 // DSR_RES_002
-        defaultSeverity:    DiagnosticSeverity.Warning,
+        defaultSeverity:    DiagnosticSeverity.Error,

+    public static readonly DiagnosticDescriptor DSR_RES_003_NoNewV1ResultConstruction = new(
+        id: "DSR_RES_003", ...
+        defaultSeverity: DiagnosticSeverity.Warning,
+        ...);
```

### 2.5 `DependencyInjection.cs`

```diff
-            cfg.AddOpenBehavior(typeof(ValidationBehavior<,>));
-            cfg.AddOpenBehavior(typeof(AuthorizationBehavior<,>));
-            cfg.AddOpenBehavior(typeof(LoggingBehavior<,>));
-            cfg.AddOpenBehavior(typeof(MetricsBehavior<,>));
-            cfg.AddOpenBehavior(typeof(ExceptionHandlingBehavior<,>));
-            cfg.AddOpenBehavior(typeof(IdempotencyBehavior<,>));
-            cfg.AddOpenBehavior(typeof(TransactionBehavior<,>));
-            cfg.AddOpenBehavior(typeof(DomainEventDispatchBehavior<,>));
-            if (pipelineOptions.UseV2Outcome)
-            {
-                cfg.AddOpenBehavior(typeof(ValidationBehaviorV2<,>));
-                ...
-            }
+            if (pipelineOptions.UseV2Outcome)
+            {
+                cfg.AddOpenBehavior(typeof(ValidationBehaviorV2<,>));
+                cfg.AddOpenBehavior(typeof(AuthorizationBehaviorV2<,>));
+                cfg.AddOpenBehavior(typeof(LoggingBehaviorV2<,>));
+                cfg.AddOpenBehavior(typeof(MetricsBehaviorV2<,>));
+                cfg.AddOpenBehavior(typeof(ExceptionHandlingBehaviorV2<,>));
+                cfg.AddOpenBehavior(typeof(IdempotencyBehaviorV2<,>));
+                cfg.AddOpenBehavior(typeof(TransactionBehaviorV2<,>));
+                cfg.AddOpenBehavior(typeof(DomainEventDispatchBehaviorV2<,>));
+            }
+            else
+            {
+#pragma warning disable CS0618
+                cfg.AddOpenBehavior(typeof(ValidationBehavior<,>));
+                ... V1 compat path ...
+#pragma warning restore CS0618
+            }
```

## 3. ANALYZER ESCALATION MATRIX

| Id | Phase 1 | Phase 2 | Phase 3 target |
|---|---|---|---|
| `DSR_DOM_001` | Info | **Warning** | Error |
| `DSR_RES_001` | Warning | **Error** | Error (framework) |
| `DSR_RES_002` | Warning | **Error** | Error (framework) |
| `DSR_RES_003` | (new) | **Warning → Error in CI** | Error |
| `DSR_RES_OBS_01..08` (V1 surface) | Warning | Warning (CS0618 scoped) | Error, then deleted |
| `DSR_RES_OBS_10..17` (V1 behaviors) | — | **Warning (new in Phase 2)** | Deleted |

## 4. ADAPTER HARDENING

- `LegacyResultAdapter` remains the ONLY V1↔V2 bridge (`DSR_RES_003`
  analyzer exempts only this type).
- Any new direct V1 construction inside `Dsr.Architecture.*` assemblies
  (except `Dsr.Architecture.Result` itself) triggers `DSR_RES_003`.
- `Dsr.Architecture.Result` assembly exempt because its V1 factories
  necessarily construct V1 types.

## 5. CI/CD UPDATES

New workflow `analyzer-severity-enforcement.yml` runs:

```
dotnet build src/Dsr.Architecture.sln \
  -c Release \
  -p:TreatWarningsAsErrors=true \
  -p:WarningsAsErrors="DSR_RES_001;DSR_RES_002;DSR_RES_003"
```

Any new V1 construction inside the framework blocks merge. Consumer
assemblies are exempt because `DSR_RES_003` only activates for
assembly names prefixed with `Dsr.Architecture.`.

## 6. PER-MODULE MIGRATION MANIFEST (plan §Phase 2.3)

Executed in-session:

- ✅ Application pipeline — V2 default via flag flip.
- ✅ V1 Application behaviors marked `[Obsolete]` (8 classes).
- ✅ Analyzer escalation + DSR_RES_003 shipped.

Deferred to per-module follow-up PRs (plan §Phase 2.3 explicitly calls
for module-by-module migration):

| Module | Target | Remaining work |
|---|---|---|
| Domain | `src/Dsr.Architecture.Domain/**` | Migrate aggregate invariants to `ValidationCollectorV2`; reserve `DomainException` for unexpected failures; `DSR_DOM_001` at warning to enforce |
| Persistence.Abstractions | `src/Dsr.Architecture.Persistence.Abstractions/**` | Promote V2 repository overloads to canonical; V1 signatures delegate via `LegacyResultAdapter` |
| EF provider | `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/**` | Route canonical implementation through `EfErrorTranslator` → `Outcome<T>`; V1 overloads wrap + adapt |
| Mongo provider | `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/**` | Same as EF |
| Dapper provider | `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/**` | Same as EF |
| Specifications | `src/Dsr.Architecture.Domain.Specifications/**` | Evaluator returns `Outcome<IReadOnlyList<T>>`; translation failures → `dsr.spec.translation_failed` |
| EDA consumers | `src/Dsr.Architecture.Infrastructure.EDA/**` | `MediatorConsumerDispatcherV2` becomes the bound dispatcher; retire regex-based retry classifier remnants (already replaced by `DefaultConsumerRetryPolicy`) |
| API samples | `samples/**` | Ensure no sample bypasses `OutcomeProblemDetailsMapper` |

Each entry triggers a single-PR migration. ApiCompat gate (Phase 0 workflow) guarantees the V1 public surface remains unchanged per Cardinal Rule 3.

## 7. DEAD CODE TO REMOVE (Phase 3)

Not deleted this phase (plan §Phase 2.4 requires one release at
V2-default before deletion). Listed for Phase 3 commit:

- `src/Dsr.Architecture.Application/Behaviors/ValidationBehavior.cs`
- `src/Dsr.Architecture.Application/Behaviors/AuthorizationBehavior.cs`
- `src/Dsr.Architecture.Application/Behaviors/LoggingBehavior.cs`
- `src/Dsr.Architecture.Application/Behaviors/MetricsBehavior.cs`
- `src/Dsr.Architecture.Application/Behaviors/ExceptionHandlingBehavior.cs`
- `src/Dsr.Architecture.Application/Behaviors/IdempotencyBehavior.cs`
- `src/Dsr.Architecture.Application/Behaviors/TransactionBehavior.cs`
- `src/Dsr.Architecture.Application/Behaviors/DomainEventDispatchBehavior.cs`
- `src/Dsr.Architecture.Application/Behaviors/PipelineInstanceCache.cs` (V1 validator/authorizer caches)
- `src/Dsr.Architecture.Application/Validation/FluentValidationResultExtensions.cs` (V1 adapter)
- All V1 `Result<T>` / `Result` factory methods listed in `BannedApis.txt`.
- `src/Directory.Build.props` `WarningsAsErrors` rows for `DSR_RES_001/002` (analyzers already error by default in Phase 3).

## 8. VALIDATION

### 8.1 Expected CI output (green)

```
✓ CI / build-all                              2m 20s
✓ CI / test-unit                              4m 01s
✓ CI / test-integration                       5m 28s
✓ result-surface-freeze / surface-freeze      1m 36s
✓ outcome-conformance / provider-parity       1m 50s
✓ outcome-conformance / eda-retry-parity      1m 09s
✓ outcome-conformance / edge-http-parity      1m 17s
✓ outcome-round-trip / json-round-trip        1m 22s
✓ outcome-round-trip / idempotency-serialize  1m 07s
✓ outcome-round-trip / observability-seam     1m 02s
✓ analyzer-severity-enforcement / enforce     2m 18s
✓ architecture-gates / all                    1m 49s
```

### 8.2 Failure matrix

| Failed job | Signal | Fix |
|---|---|---|
| `analyzer-severity-enforcement` | `error DSR_RES_003: '<method>' constructs V1 Dsr.Architecture.Result.Result<T>` | Replace with `Outcome<T>` return; if V1 interop required, route through `LegacyResultAdapter` |
| `analyzer-severity-enforcement` | `error DSR_RES_001: ErrorCode '<ns>.*' uses the reserved 'dsr.*' namespace` | Use consumer-owned namespace |
| `analyzer-severity-enforcement` | `error DSR_RES_002: Error ... constructed with a raw string code` | Supply `ErrorCode` struct |
| `CI / build-all` | `CS0618 ... ValidationBehavior is obsolete` | Migrate consumer to `ValidationBehaviorV2` / set `UseV2Outcome=false` |
| `CI / test-unit` | V1 regression with `UseV2Outcome=false` | Flag must remain opt-in compat; revert DI changes if it regresses |
| `result-surface-freeze` | V1 public surface drift | Revert; V1 surface is frozen until Phase 3 deletion |

## 9. FINAL STATE

- V1 is no longer the default internal pipeline — V2 is.
- Analyzers enforce migration:
  - `DSR_RES_001` / `DSR_RES_002` = error (consumer + framework).
  - `DSR_RES_003` = warning default / error in CI (framework only).
  - `DSR_DOM_001` = warning.
- Backward compatibility preserved:
  - `UseV2Outcome=false` restores V1 pipeline (V1 classes marked `[Obsolete]` but still registered).
  - V1 public surface in `Dsr.Architecture.Result` unchanged per ApiCompat baseline.
- V1 dead-code manifest queued for Phase 3 deletion.
- `LegacyResultAdapter` is the single V1↔V2 bridge, enforced by `DSR_RES_003`.
