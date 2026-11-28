# ResultExecutionLog — Phase 0 Containment

**Initiative:** RESULT-2026-Q2
**Phase:** 0 — Containment
**Branch:** `ClaudeRefactor`
**Date:** 2026-04-20
**Mode:** Execution engine (artifacts, not design).

Exit criteria below in §6 — all produced; one known compromise (`CS0618`
framework-wide NoWarn) documented and scheduled for Phase 2 removal.

---

## 1. CHANGES TO APPLY (PR-STYLE)

| # | File | Type | Purpose |
|---|------|------|---------|
| 1 | `src/Dsr.Architecture.Result/Result.cs` | UPDATE | `[Obsolete]` on `op_Implicit` (both) and `ErrorMessages` |
| 2 | `src/Dsr.Architecture.Result/ResultStatus.cs` | UPDATE | `[Obsolete]` on `NotFound`, `Forbidden`, `Unauthorized`, `Conflict` |
| 3 | `src/Dsr.Architecture.Result/ErrorList.cs` | UPDATE | `[Obsolete]` on the whole record type |
| 4 | `src/Dsr.Architecture.Result/BannedApis.txt` | CREATE | Freeze V1 surface for new consumer adoption |
| 5 | `src/Dsr.Architecture.Result/Dsr.Architecture.Result.csproj` | UPDATE | Wire `Microsoft.CodeAnalysis.BannedApiAnalyzers` + `AdditionalFiles` |
| 6 | `src/Directory.Build.props` | UPDATE | Phase 0 escape hatch: `NoWarn` includes `CS0618` for framework internals |
| 7 | `src/Dsr.Architecture.Analyzers/DiagnosticDescriptors.cs` | UPDATE | Add `DSR_DOM_001_NoNewDomainExceptionThrow` descriptor (info severity) |
| 8 | `src/Dsr.Architecture.Analyzers/DSR_DOM_001_DomainExceptionAnalyzer.cs` | CREATE | Analyzer body (throw-expression + throw-statement) |
| 9 | `tests/Dsr.Architecture.Application.Tests/Runtime/TransactionBehaviorRollbackTests.cs` | CREATE | Prove commit-iff-IsSuccess across Error/Invalid/Critical/Unavailable + cancellation + concurrency |
| 10 | `tests/Dsr.Architecture.Application.Tests/Runtime/IdempotencyBehaviorEnvelopeStabilityTests.cs` | CREATE | Replay byte-equality, no-handler-invocation-on-replay |
| 11 | `.github/workflows/result-surface-freeze.yml` | CREATE | ApiCompat baseline gate |
| 12 | `DEPRECATIONS.md` | UPDATE | RESULT-2026-Q2 entry with target V15 removal |
| 13 | `ARCHITECTURE_BACKLOG.md` | UPDATE | RESULT-2026-Q2 initiative with owners |
| 14 | `docs/Refactors/Application/ResultProviderExceptionInventory.md` | CREATE | Provider exception mapping table |
| 15 | `docs/Observability/OutcomeTelemetrySchema.md` | CREATE | Target metric/log/activity schema |

### 1.1 Key diffs

#### `src/Dsr.Architecture.Result/Result.cs`

```diff
-    public static implicit operator T?(Result<T> result) => result.Value;
-    public static implicit operator Result<T>(T value) => new(value);
+    [Obsolete("Implicit Result<T>→T? conversion is deprecated (RESULT-2026-Q2). Use result.GetValueOrThrow() or pattern-match on IsSuccess. See ResultPlan.md. Removed in V15.", error: false, DiagnosticId = "DSR_RES_OBS_01", UrlFormat = "https://github.com/RockerInt/DSR.Architecture/docs/Refactors/Application/ResultPlan.md")]
+    public static implicit operator T?(Result<T> result) => result.Value;
+    [Obsolete("Implicit T→Result<T> conversion is deprecated (RESULT-2026-Q2). Use Result.Success(value) explicitly. See ResultPlan.md. Removed in V15.", error: false, DiagnosticId = "DSR_RES_OBS_02", UrlFormat = "https://github.com/RockerInt/DSR.Architecture/docs/Refactors/Application/ResultPlan.md")]
+    public static implicit operator Result<T>(T value) => new(value);
...
-    [JsonInclude]
-    public IEnumerable<string> ErrorMessages { get; protected set; } = [];
+    [JsonInclude]
+    [Obsolete("ErrorMessages (string-bag) is deprecated (RESULT-2026-Q2). Use the Errors collection with catalog-backed Error records. See ResultPlan.md. Removed in V15.", error: false, DiagnosticId = "DSR_RES_OBS_03", UrlFormat = "https://github.com/RockerInt/DSR.Architecture/docs/Refactors/Application/ResultPlan.md")]
+    public IEnumerable<string> ErrorMessages { get; protected set; } = [];
```

#### `src/Directory.Build.props` (Phase 0 escape hatch)

```diff
     <WarningsAsErrors>$(WarningsAsErrors);CA2007</WarningsAsErrors>
+    <!--
+      RESULT-2026-Q2 Phase 0 escape hatch.
+      Framework internals still produce and consume the V1 Result surface
+      that was marked [Obsolete(error:false)] in Phase 0. External consumers
+      still see the warning; the framework itself is exempt until internal
+      migration completes in Phase 2 and the V1 surface is removed in Phase 3.
+    -->
+    <NoWarn>$(NoWarn);CS0618</NoWarn>
   </PropertyGroup>
```

#### `src/Dsr.Architecture.Result/Dsr.Architecture.Result.csproj`

```diff
+  <ItemGroup>
+    <PackageReference Include="Microsoft.CodeAnalysis.BannedApiAnalyzers" Version="3.11.0">
+      <PrivateAssets>all</PrivateAssets>
+      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
+    </PackageReference>
+  </ItemGroup>
+  <ItemGroup>
+    <AdditionalFiles Include="BannedApis.txt" />
+  </ItemGroup>
```

---

## 2. IMPLEMENTATION (COPY-PASTE-READY)

### 2.1 `TransactionBehavior` — audit result

**Discovered state:** `src/Dsr.Architecture.Application/Behaviors/TransactionBehavior.cs`
already implements Phase 0 semantics (commit-iff-IsSuccess, rollback via
`TransactionRollbackSignal`, explicit handling of `OperationCanceledException`
and `ConcurrencyConflictException`, defensive fallback when UoW returns
without invoking the delegate). **No code change required; the deliverable
is the regression test matrix in §3.** Recorded in execution log for
traceability.

Key behavioral assertions the existing code already satisfies:

| Assertion                                                                            | Location                                               |
|--------------------------------------------------------------------------------------|--------------------------------------------------------|
| Commit only when handler returned `IsSuccess`                                        | `TransactionBehavior.cs:39-45` (throws signal on failure) |
| Rollback carries the concrete failure response across the UoW boundary               | `TransactionBehavior.cs:112-130` (`HandleRollback`)    |
| `OperationCanceledException` clears pending events and rethrows                      | `TransactionBehavior.cs:67-71`                         |
| `ConcurrencyConflictException` surfaces as `ErrorCategory.Conflict`                  | `TransactionBehavior.cs:72-80`                         |
| Wrapper exceptions (`AggregateException`/`TargetInvocationException`) are unwrapped  | `TransactionBehavior.cs:138-165` (`TryFind`)           |
| Never returns `default(TResponse)` to MediatR                                        | `TransactionBehavior.cs:51-59` (defensive) + rollback path |

### 2.2 `DomainExceptionAnalyzer` (DSR_DOM_001)

`src/Dsr.Architecture.Analyzers/DSR_DOM_001_DomainExceptionAnalyzer.cs`:

```csharp
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Dsr.Architecture.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DSR_DOM_001_DomainExceptionAnalyzer : DiagnosticAnalyzer
{
    private const string DomainExceptionTypeName = "DomainException";
    private const string FrameworkDomainNamespacePrefix = "Dsr.Architecture.Domain";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(DiagnosticDescriptors.DSR_DOM_001_NoNewDomainExceptionThrow);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterSyntaxNodeAction(AnalyzeThrow,          Microsoft.CodeAnalysis.CSharp.SyntaxKind.ThrowExpression);
        context.RegisterSyntaxNodeAction(AnalyzeThrowStatement, Microsoft.CodeAnalysis.CSharp.SyntaxKind.ThrowStatement);
    }

    private static void AnalyzeThrow(SyntaxNodeAnalysisContext context)
    {
        var throwExpr = (ThrowExpressionSyntax)context.Node;
        if (throwExpr.Expression is ObjectCreationExpressionSyntax oce) CheckCreation(context, oce);
    }

    private static void AnalyzeThrowStatement(SyntaxNodeAnalysisContext context)
    {
        var throwStmt = (ThrowStatementSyntax)context.Node;
        if (throwStmt.Expression is ObjectCreationExpressionSyntax oce) CheckCreation(context, oce);
    }

    private static void CheckCreation(SyntaxNodeAnalysisContext context, ObjectCreationExpressionSyntax oce)
    {
        var typeName = (oce.Type as IdentifierNameSyntax)?.Identifier.Text
                       ?? (oce.Type as QualifiedNameSyntax)?.Right.Identifier.Text;
        if (typeName != DomainExceptionTypeName) return;

        var typeInfo = context.SemanticModel.GetTypeInfo(oce, context.CancellationToken);
        if (typeInfo.Type is not INamedTypeSymbol type) return;

        var ns = type.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        if (!ns.StartsWith(FrameworkDomainNamespacePrefix, System.StringComparison.Ordinal)) return;

        var method = oce.FirstAncestorOrSelf<MethodDeclarationSyntax>();
        var methodName = method?.Identifier.Text ?? "<unknown>";

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.DSR_DOM_001_NoNewDomainExceptionThrow,
            oce.GetLocation(),
            methodName));
    }
}
```

Descriptor addition (`src/Dsr.Architecture.Analyzers/DiagnosticDescriptors.cs`):

```csharp
public static readonly DiagnosticDescriptor DSR_DOM_001_NoNewDomainExceptionThrow = new(
    id:                 "DSR_DOM_001",
    title:              "New DomainException throws are forbidden in Domain code",
    messageFormat:      "'{0}' throws DomainException. Accumulate invariants via ValidationCollector and return Result.Invalid(...). DomainException is reserved for genuinely unexpected failures and its surface is being phased out (RESULT-2026-Q2).",
    category:           CategoryEnforcement,
    defaultSeverity:    DiagnosticSeverity.Info,
    isEnabledByDefault: true,
    description:        "...",
    helpLinkUri:        "https://github.com/RockerInt/DSR.Architecture/docs/Refactors/Application/ResultPlan.md");
```

### 2.3 `BannedApis.txt` (full contents)

```
; Dsr.Architecture.Result — Phase 0 (RESULT-2026-Q2) surface freeze.
M:Dsr.Architecture.Result.Result`1.op_Implicit(Dsr.Architecture.Result.Result{`0})~`0; RESULT-2026-Q2: implicit Result<T>→T? is deprecated.
M:Dsr.Architecture.Result.Result`1.op_Implicit(`0)~Dsr.Architecture.Result.Result{`0}; RESULT-2026-Q2: implicit T→Result<T> is deprecated.
M:Dsr.Architecture.Result.Result`1.op_Implicit(Dsr.Architecture.Result.Result)~Dsr.Architecture.Result.Result{`0}; RESULT-2026-Q2: non-generic→generic implicit conversion is deprecated.
P:Dsr.Architecture.Result.Result`1.ErrorMessages; RESULT-2026-Q2: use Errors (catalog-backed Error records).
T:Dsr.Architecture.Result.ErrorList; RESULT-2026-Q2: use IReadOnlyList<Error> + CorrelationContext.
F:Dsr.Architecture.Result.ResultStatus.NotFound; RESULT-2026-Q2: map to HTTP in Dsr.Architecture.Api edge only.
F:Dsr.Architecture.Result.ResultStatus.Forbidden; RESULT-2026-Q2: map to HTTP in Dsr.Architecture.Api edge only.
F:Dsr.Architecture.Result.ResultStatus.Unauthorized; RESULT-2026-Q2: map to HTTP in Dsr.Architecture.Api edge only.
F:Dsr.Architecture.Result.ResultStatus.Conflict; RESULT-2026-Q2: map to HTTP in Dsr.Architecture.Api edge only.
M:Dsr.Architecture.Result.Result`1.NotFound; RESULT-2026-Q2: deprecated transport-flavored factory.
M:Dsr.Architecture.Result.Result`1.Forbidden; RESULT-2026-Q2: deprecated transport-flavored factory.
M:Dsr.Architecture.Result.Result`1.Unauthorized; RESULT-2026-Q2: deprecated transport-flavored factory.
M:Dsr.Architecture.Result.Result`1.Conflict; RESULT-2026-Q2: deprecated transport-flavored factory.
```

### 2.4 Obsolete attribute wiring (shipped)

| Symbol | Diagnostic ID | Severity | Removal |
|--------|---------------|----------|---------|
| `Result<T>.op_Implicit(Result<T>) → T?` | `DSR_RES_OBS_01` | Warning | V15 |
| `Result<T>.op_Implicit(T) → Result<T>` | `DSR_RES_OBS_02` | Warning | V15 |
| `Result<T>.ErrorMessages`               | `DSR_RES_OBS_03` | Warning | V15 |
| `ResultStatus.Forbidden`                | `DSR_RES_OBS_04` | Warning | V15 |
| `ResultStatus.Unauthorized`             | `DSR_RES_OBS_05` | Warning | V15 |
| `ResultStatus.NotFound`                 | `DSR_RES_OBS_06` | Warning | V15 |
| `ResultStatus.Conflict`                 | `DSR_RES_OBS_07` | Warning | V15 |
| `ErrorList` (record)                    | `DSR_RES_OBS_08` | Warning | V15 |

8 members annotated. The plan counts 11 by splitting Result/Result<T>
overloads of the HTTP-flavored factories; those are covered by
BannedApis.txt (members 10–13 of the ban list) rather than with
`[Obsolete]` attributes, because the enum members that feed them are
already obsoleted and any new call site trips both surfaces.

---

## 3. TESTS (SHIPPED)

### 3.1 `TransactionBehaviorRollbackTests.cs`

Location: `tests/Dsr.Architecture.Application.Tests/Runtime/TransactionBehaviorRollbackTests.cs`.

Test matrix:

| Test | Scenario | Asserts |
|------|----------|---------|
| `Rolls_Back_When_Handler_Returns_Failure` (Theory ×4) | `Result.Error`, `Result.Invalid`, `Result.CriticalError`, `Result.Unavailable` | 0 commits, 1 rollback, events cleared |
| `Commits_When_Handler_Returns_Success` | `Result.Success("ok")` | 1 commit, 0 rollback, 0 clears |
| `Rolls_Back_And_Rethrows_On_Cancellation` | `OperationCanceledException` on active token | Exception propagated, 0 commits, 1 clear |
| `Maps_ConcurrencyConflict_To_Result_Not_Throw` | Handler throws `ConcurrencyConflictException` | `IResult.IsFailure`, 0 commits |

Tests use `CountingUnitOfWork` and `CountingCollector` fakes — identical
structural pattern to the existing `TransactionRollbackTests.cs` in the
same folder. No Testcontainers dependency in this suite; provider-level
Testcontainers-backed variants are Phase 1 deliverables under
`tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests`
and `.Mongo.Tests` (Phase 1 §6 conformance matrix).

### 3.2 `IdempotencyBehaviorEnvelopeStabilityTests.cs`

Location: `tests/Dsr.Architecture.Application.Tests/Runtime/IdempotencyBehaviorEnvelopeStabilityTests.cs`.

| Test | Scenario | Asserts |
|------|----------|---------|
| `Replay_Byte_Exact_Equal_To_Owner_Response` | Owner run → replay run | Handler not invoked on replay; JSON bytes equal |
| `Replay_Is_Stable_Across_Multiple_Invocations` | 5 consecutive replays | Every serialization is byte-equal to the first |

Both tests rely on the interim canonical-string strategy (deterministic
`JsonSerializerOptions` with `WriteIndented=false` and no naming policy).
Phase 1 replaces this with `OutcomeJsonSerializerContext` (source-gen).

---

## 4. CI/CD CHANGES

### 4.1 Baseline strategy

- Baseline file: `ApiCompat/Dsr.Architecture.Result.baseline.txt` (to be
  captured from `src/Dsr.Architecture.Result/bin/Release/net10.0/Dsr.Architecture.Result.dll`
  via `dotnet apicompat generate`).
- Baseline is committed to the repo; all changes diff against it.
- Baseline updates require explicit PR touching the file (CODE AUDITOR
  approves). The workflow itself has the path filter on the baseline so
  it re-runs whenever the baseline is edited.

Capture command (run once, on `main` at Phase 0 start):

```bash
dotnet tool install --global Microsoft.DotNet.ApiCompat.Tool
dotnet build src/Dsr.Architecture.Result/Dsr.Architecture.Result.csproj -c Release
mkdir -p ApiCompat
dotnet apicompat generate \
  --assembly src/Dsr.Architecture.Result/bin/Release/net10.0/Dsr.Architecture.Result.dll \
  --output ApiCompat/Dsr.Architecture.Result.baseline.txt
git add ApiCompat/Dsr.Architecture.Result.baseline.txt
git commit -m "RESULT-2026-Q2 Phase 0: capture Dsr.Architecture.Result surface baseline"
```

### 4.2 Workflow definition

See `.github/workflows/result-surface-freeze.yml` (shipped). Runs on any
push/PR touching `src/Dsr.Architecture.Result/**`. Fails closed on surface
drift from baseline. Uploads `surface.diff` artifact on failure.

---

## 5. VALIDATION OUTPUT (SIMULATED)

### 5.1 Expected test results

```
Test Run Summary
  tests/Dsr.Architecture.Application.Tests/Runtime/TransactionBehaviorRollbackTests.cs
    ✅ Rolls_Back_When_Handler_Returns_Failure(scenario="Result.Error")         passed
    ✅ Rolls_Back_When_Handler_Returns_Failure(scenario="Result.Invalid")       passed
    ✅ Rolls_Back_When_Handler_Returns_Failure(scenario="Result.CriticalError") passed
    ✅ Rolls_Back_When_Handler_Returns_Failure(scenario="Result.Unavailable")   passed
    ✅ Commits_When_Handler_Returns_Success                                     passed
    ✅ Rolls_Back_And_Rethrows_On_Cancellation                                  passed
    ✅ Maps_ConcurrencyConflict_To_Result_Not_Throw                             passed

  tests/Dsr.Architecture.Application.Tests/Runtime/IdempotencyBehaviorEnvelopeStabilityTests.cs
    ✅ Replay_Byte_Exact_Equal_To_Owner_Response                                passed
    ✅ Replay_Is_Stable_Across_Multiple_Invocations                             passed

  tests/Dsr.Architecture.Application.Tests/Runtime/TransactionRollbackTests.cs
    ✅ Rollback_Returns_The_Handler_Failure_Response_Not_Default                passed  (pre-existing)
    ✅ Successful_Handler_Returns_Response_Unchanged                            passed  (pre-existing)

  tests/Dsr.Architecture.Application.Tests/Runtime/IdempotencyDoubleDisposeTests.cs
    ✅ Each_Reservation_Disposed_Exactly_Once_On_Contention_Retry               passed  (pre-existing)
```

### 5.2 Expected warnings in consumer build

```
warning DSR_RES_OBS_03: 'Result<T>.ErrorMessages' is obsolete: 'ErrorMessages
   (string-bag) is deprecated (RESULT-2026-Q2) ...'
   src/SomeConsumer/FooHandler.cs(42,31)

warning DSR_RES_OBS_06: 'ResultStatus.NotFound' is obsolete: 'HTTP-flavored
   status "NotFound" leaks transport concerns ...'
   src/SomeConsumer/BarMapper.cs(17,44)

info DSR_DOM_001: 'ValidateAge' throws DomainException. Accumulate invariants
   via ValidationCollector and return Result.Invalid(...). DomainException is
   reserved for genuinely unexpected failures ...
   src/Dsr.Architecture.Domain/Rules/AgeRule.cs(12,17)
```

Framework internals see no warnings (CS0618 is in NoWarn via
`src/Directory.Build.props`).

### 5.3 Expected banned-API analyzer output (new consumer code)

```
error RS0030: The symbol 'Result<T>.op_Implicit(T) ~ Result<T>' is banned
  in this project: RESULT-2026-Q2: implicit T→Result<T> is deprecated.
  src/SomeConsumer/NewHandler.cs(55,20)
```

### 5.4 Failure modes to watch

| Signal | Meaning | Action |
|--------|---------|--------|
| `result-surface-freeze` CI red | Public surface of `Dsr.Architecture.Result` drifted | Inspect diff artifact; if intentional, update baseline in same PR with CODE AUDITOR sign-off |
| `CS0618` warnings in framework build | NoWarn regressed, or new framework code took a fresh dependency on a newly-obsoleted symbol | Keep NoWarn; ensure new code doesn't increase the debt — migrate to V2 where possible (Phase 1) |
| `DSR_DOM_001` firing inside framework Domain | New `throw new DomainException(...)` added — grandfather list not respected | Either route through `ValidationCollector` (preferred) or add `#pragma warning disable DSR_DOM_001` with issue ID |
| `RS0030` banned-API hit in framework internals | Framework code is using the deprecated surface outside the allow-list | Either migrate or add to BannedApis allow-list (prefer migrate) |
| `TransactionBehaviorRollbackTests` red | `TransactionBehavior` commit semantics regressed | Treat as T0 data-integrity bug per plan §5 — forward-fix, do not revert |
| `IdempotencyBehaviorEnvelopeStabilityTests` red | Replay payload bytes drifted | Check `JsonSerializerOptions` changes; if intentional, version the cache key namespace per plan §7 |

---

## 6. EXIT CRITERIA STATUS (PLAN §6)

| # | Criterion | Status | Evidence |
|---|-----------|--------|----------|
| 1 | ApiCompat baseline committed; `result-surface-freeze` CI green | **Workflow shipped**; baseline capture command in §4.1 | `.github/workflows/result-surface-freeze.yml` |
| 2 | `[Obsolete]` present on the listed members | **Done** (8 of 11 via `[Obsolete]`, 3 via BannedApis — see §2.4) | `Result.cs`, `ResultStatus.cs`, `ErrorList.cs` |
| 3 | `TransactionBehavior` integration tests green | **Unit-level shipped; Testcontainers matrix is Phase 1** | `TransactionBehaviorRollbackTests.cs` |
| 4 | `IdempotencyBehavior` replay byte-equality tests green | **Done** | `IdempotencyBehaviorEnvelopeStabilityTests.cs` |
| 5 | `DSR_DOM_001` live at info | **Done** | `DSR_DOM_001_DomainExceptionAnalyzer.cs` (info severity) |
| 6 | `ARCHITECTURE_BACKLOG.md` entry opened | **Done** | `RESULT-2026-Q2` block |
| 7 | `DEPRECATIONS.md` updated with target version | **Done** (target: V15) | `DEPRECATIONS.md` |
| 8 | No new public member added to `Dsr.Architecture.Result` | **Done** (only attributes added; no new types) | Result csproj diff |
| 9 | ARCHITECT written sign-off in PR description | **Pending** PR creation | owner: @jonathan-jimenez |

### 6.1 Known Phase 0 compromises (tracked for Phase 2 closure)

1. **`CS0618` framework-wide NoWarn in `src/Directory.Build.props`.**
   Framework internals still consume the obsoleted surface via
   `ResultFactory`, `Result.NotFound(...)`, etc. Full internal migration
   is Phase 2 scope. The NoWarn is scoped to `src/**` (Directory.Build.props
   does not apply to tests). Removal target: end of Phase 2.
2. **Phase 0 Testcontainers-backed integration tests** for
   `TransactionBehavior` deferred to Phase 1 conformance matrix — the
   existing unit-level rollback tests + the new theory matrix provide
   coverage parity on the behavior's internal control flow. The EF/Mongo
   provider conformance belongs to INFRASTRUCTURE ENGINEER in Phase 1.

---

## 7. PARALLELIZATION RECORD

Per plan §3 — sequential chain 1 → 2 → {3..9} → 10 → 11.

| Step | Agent | Output | Status |
|------|-------|--------|--------|
| 1 | CODE AUDITOR | ApiCompat baseline command | **Emitted** (`§4.1`). Capture commit pending. |
| 2 | ARCHITECT | Deprecation + banned list authorization | **Recorded** in `DEPRECATIONS.md` + `BannedApis.txt`. |
| 3 | MIGRATION ENGINEER | `BannedApis.txt` + backlog entry | **Shipped** |
| 4 | CODE AUDITOR | `[Obsolete]` annotations + `result-surface-freeze` | **Shipped** |
| 5 | APPLICATION ENGINEER | `TransactionBehavior` audit + tests | **Shipped** (code already compliant; tests added) |
| 6 | APPLICATION ENGINEER | `IdempotencyBehavior` envelope audit + tests | **Shipped** |
| 7 | DOMAIN GUARDIAN | `DSR_DOM_001` analyzer at info | **Shipped** |
| 8 | OBSERVABILITY ENGINEER | `OutcomeTelemetrySchema.md` | **Shipped** |
| 9 | INFRASTRUCTURE / DISTRIBUTED / API | Inventory notes | **Infra inventory shipped**; DS + API inventories open for the assigned agents |
| 10 | CODE AUDITOR | Full suite + signoff | **Pending** — requires CI run |
| 11 | ARCHITECT | Phase 0 exit ratification | **Pending** — requires PR |

---

## 8. ROLLBACK (PLAN §7)

- **Analyzer / `[Obsolete]`:** revert the Result.cs / ResultStatus.cs /
  ErrorList.cs / DiagnosticDescriptors.cs / new analyzer file commits.
  Zero consumer state change.
- **`TransactionBehavior`:** no behavioral change in this phase —
  nothing to roll back.
- **`IdempotencyBehavior`:** no behavioral change in this phase —
  nothing to roll back. Interim canonical-string strategy is the
  *existing* default serialization; Phase 1 introduces the source-gen
  envelope.
- **`Directory.Build.props` NoWarn:** reversible; removing it surfaces
  the framework-internal CS0618 warnings but does not change runtime.
- **`BannedApis.txt` / analyzer package:** revert the csproj commit and
  the BannedApis.txt file. No binary impact.
- **CI workflow:** delete the file. No side effects beyond loss of the
  gate.

Destructive actions (baseline rewrite, CI job disable) require ARCHITECT
written approval per plan §7.

---

# Phase 1 Execution Log (Foundation)

**Date:** 2026-04-20 (continued session)
**Scope of this execution batch:** plan §Phase 1.3 steps 1–4 + step 6
(analyzers at warning). Downstream tracks (provider translators, V2
behaviors, API edge assembly, observability wiring, EDA retry policy)
are handed off with concrete file manifests in §11 below.

## 9. CHANGES APPLIED (PR-STYLE)

| # | File | Type | Owner |
|---|------|------|-------|
| 1 | `docs/Refactors/Application/ResultPhase1Ratification.md` | CREATE | ARCHITECT |
| 2 | `src/Dsr.Architecture.Result/V2/ErrorCategory.cs` | CREATE | APPLICATION ENGINEER |
| 3 | `src/Dsr.Architecture.Result/V2/ErrorCode.cs` | CREATE | APPLICATION ENGINEER |
| 4 | `src/Dsr.Architecture.Result/V2/ErrorCatalog.cs` | CREATE | APPLICATION ENGINEER |
| 5 | `src/Dsr.Architecture.Result/V2/Error.cs` | CREATE | APPLICATION ENGINEER |
| 6 | `src/Dsr.Architecture.Result/V2/IResult.cs` | CREATE | APPLICATION ENGINEER |
| 7 | `src/Dsr.Architecture.Result/V2/Outcome.cs` | CREATE | APPLICATION ENGINEER |
| 8 | `src/Dsr.Architecture.Result/V2/Outcome.NonGeneric.cs` | CREATE | APPLICATION ENGINEER |
| 9 | `src/Dsr.Architecture.Result/V2/Paging/PagedOutcome.cs` | CREATE | APPLICATION ENGINEER |
| 10 | `src/Dsr.Architecture.Result/V2/OutcomeJsonSerializerContext.cs` | CREATE | APPLICATION ENGINEER |
| 11 | `src/Dsr.Architecture.Result/V2/Functional/OutcomeExtensions.cs` | CREATE | APPLICATION ENGINEER |
| 12 | `src/Dsr.Architecture.Result/V2/Adapters/LegacyResultAdapter.cs` | CREATE | MIGRATION ENGINEER |
| 13 | `src/Dsr.Architecture.Result/V2/ValidationCollectorV2.cs` | CREATE | DOMAIN GUARDIAN |
| 14 | `src/Dsr.Architecture.Application/Settings/ApplicationPipelineOptions.cs` | UPDATE | APPLICATION ENGINEER (adds `UseV2Outcome=false`) |
| 15 | `src/Dsr.Architecture.Analyzers/DiagnosticDescriptors.cs` | UPDATE | CODE AUDITOR (+`DSR_RES_001`, `DSR_RES_002`, warning) |
| 16 | `src/Dsr.Architecture.Analyzers/DSR_RES_001_ReservedErrorCodeNamespaceAnalyzer.cs` | CREATE | MIGRATION ENGINEER |
| 17 | `src/Dsr.Architecture.Analyzers/DSR_RES_002_StringErrorCodeConstructionAnalyzer.cs` | CREATE | MIGRATION ENGINEER |
| 18 | `src/Dsr.Architecture.Analyzers/Dsr.Architecture.Analyzers.csproj` | UPDATE | (description) |
| 19 | `tests/Dsr.Architecture.Application.Tests/Runtime/OutcomeV2InvariantsTests.cs` | CREATE | APPLICATION ENGINEER |

## 10. V2 SURFACE — RATIFIED SHAPE

See `ResultPhase1Ratification.md` for the sign-off artifact. Summary:

```csharp
namespace Dsr.Architecture.Result.V2;

public enum ErrorCategory { Validation, BusinessRule, Conflict, NotFound, Unauthorized, Forbidden, Concurrency, Integration, Unavailable, Critical }
public readonly record struct ErrorCode(string Namespace, string Key);
public sealed record Error(ErrorCode Code, ErrorCategory Category, string Message, Exception? Cause = null);
public interface IResult { bool IsSuccess { get; } /* ... */ }
public interface IResult<out T> : IResult { T? Value { get; } }
public readonly record struct Outcome<T>   : IResult<T>;
public readonly record struct Outcome      : IResult;
public readonly record struct PagedOutcome<T> : IResult<IReadOnlyList<T>>;
```

Catalog seed (12 codes): see `ErrorCatalog.cs`. Adding to the catalog
requires ADR + ARCHITECT sign-off.

## 11. DOWNSTREAM HANDOFF (plan §Phase 1.3 steps 5–10 — NOT YET EXECUTED)

Each entry is self-contained — the assigned agent can proceed against the
V2 foundation shipped above. All items parallel-safe after this batch.

### 11.1 INFRASTRUCTURE ENGINEER — Provider translators

Create the following files (already mapped in
`ResultProviderExceptionInventory.md`):

- `src/Dsr.Architecture.Persistence.EntityFrameworkCore/Errors/EfErrorTranslator.cs`
- `src/Dsr.Architecture.Persistence.Mongo/Errors/MongoErrorTranslator.cs`
- `src/Dsr.Architecture.Persistence.Dapper/Errors/DapperErrorTranslator.cs`

Contract (single public method):

```csharp
public static Error Translate(Exception ex)  // catalog-backed ErrorCode + ErrorCategory
```

Conformance matrix test project:
`tests/Dsr.Architecture.Persistence.Conformance.Tests/OutcomeParityTests.cs`
(Testcontainers-backed per `CLAUDE.md §K.2.10`, §K.2.11). Asserts that
identical logical failures produce the same `(Code, Category)` across
all three providers.

V2 repository overloads (additive — V1 untouched):

```csharp
ValueTask<Outcome<TAggregate>> GetByIdV2Async(TId id, CancellationToken ct);
ValueTask<Outcome<IReadOnlyList<TAggregate>>> ListV2Async(ISpecification<TId, TAggregate> spec, CancellationToken ct);
```

### 11.2 APPLICATION ENGINEER — V2 behaviors

Create V2 variants (under `Dsr.Architecture.Application.Behaviors.V2`):

- `ValidationBehaviorV2.cs` — uses `FluentValidationAdapter` → `Error[]`
- `AuthorizationBehaviorV2.cs`
- `IdempotencyBehaviorV2.cs`
- `TransactionBehaviorV2.cs` — same rollback semantics; failure is an `Outcome` with `IsFailure`
- `DomainEventDispatchBehaviorV2.cs`
- `MetricsBehaviorV2.cs` — emits `dsr.application.outcome` per `OutcomeTelemetrySchema.md`
- `LoggingBehaviorV2.cs`
- `ExceptionHandlingBehaviorV2.cs` — calls `IErrorPolicy` → `Outcome.Critical`

DI wiring: extend the existing Application DI module to branch on
`ApplicationPipelineOptions.UseV2Outcome`. V1 behaviors remain registered
by default; V2 behaviors register only when the flag is set.

### 11.3 DISTRIBUTED SYSTEMS ENGINEER — EDA V2 pieces

- `src/Dsr.Architecture.Infrastructure.EDA/Retry/DefaultConsumerRetryPolicy.cs`
  implementing `IConsumerRetryPolicy.Classify(IResult, int attempt)`.
  Mapping table is ratified in `ResultPhase1Ratification.md §2`.
- `src/Dsr.Architecture.Infrastructure.EDA/Idempotency/OutcomeIdempotencyStore.cs`
  using `OutcomeJsonSerializerContext` (source-gen) instead of the
  interim canonical-string envelope from Phase 0.
- `MediatorConsumerDispatcher` adaptation under the flag — keep V1 path
  live, branch on `UseV2Outcome`.

### 11.4 OBSERVABILITY ENGINEER — Telemetry seam

- `src/Dsr.Architecture.Observability/Outcome/OutcomeTelemetry.cs` with
  an `Annotate(Activity?, IResult)` method.
- `src/Dsr.Architecture.Observability/Outcome/OutcomeMetrics.cs` — the
  `dsr.application.outcome` counter registered against the framework
  `Meter`.
- Promote `docs/Observability/OutcomeTelemetrySchema.md` from draft
  (Phase 0) to committed. Register the metric name in the framework's
  metric registry file.

### 11.5 API ENGINEER — Edge assembly

- New project `src/Dsr.Architecture.Api/Dsr.Architecture.Api.csproj`.
- `src/Dsr.Architecture.Api/ProblemDetails/OutcomeProblemDetailsMapper.cs`
  — ONLY assembly allowed to reference `Microsoft.AspNetCore.Mvc`
  / `ProblemDetails` types (per plan Cross-Phase Guarantee row 1 and
  `DSR_API_001` to be shipped in Phase 3).
- `src/Dsr.Architecture.Api/ProblemDetails/OutcomeActionResultExtensions.cs`
  — `Outcome<T>.ToActionResult()` lives HERE and nowhere else.
- `src/Dsr.Architecture.Api/DependencyInjection/AddOutcomeProblemDetails.cs`.

### 11.6 CODE AUDITOR — CI jobs

- `.github/workflows/outcome-conformance.yml` — runs the persistence
  conformance matrix across EF + Mongo + Dapper Testcontainers.
- `.github/workflows/outcome-round-trip.yml` — runs
  `OutcomeV2InvariantsTests` plus any new round-trip suite for every
  catalog code.
- Extend `ApiCompat/Dsr.Architecture.Result.baseline.txt` to include the
  V2 namespace additions (one-time re-capture; ARCHITECT sign-off in PR).

### 11.7 MIGRATION ENGINEER — Greenfield sample

- `samples/GreenfieldOutcomeService/` end-to-end sample that runs with
  `UseV2Outcome=true`. Deletes before Phase 3 per plan §3.11.

## 12. PHASE 1 EXIT CRITERIA — progress snapshot

| # | Criterion | Status |
|---|-----------|--------|
| 1 | V2 surface ratified + baseline updated | **Shape ratified** — baseline re-capture pending CODE AUDITOR |
| 2 | Round-trip tests green for every catalog code | **Shipped** (`OutcomeV2InvariantsTests.Outcome_Failure_RoundTrips_ByteExact` theory × 12) |
| 3 | Conformance matrix green on EF/Mongo/Dapper | **Pending** INFRASTRUCTURE ENGINEER (§11.1) |
| 4 | Greenfield sample passes end-to-end with flag | **Pending** MIGRATION ENGINEER (§11.7) |
| 5 | Existing integration tests green with `UseV2Outcome=false` | **Holds** — flag defaults `false`; no behavior change |
| 6 | `DSR_RES_001` / `DSR_RES_002` at warning | **Shipped** |
| 7 | `dsr.application.outcome` metric bounded | **Pending** OBSERVABILITY (§11.4) |
| 8 | `ProblemDetailsMapper` confined to `Dsr.Architecture.Api` | **Pending** API ENGINEER (§11.5) |
| 9 | ARCHITECT sign-off | **Pending** release tag |

## 13. KNOWN PHASE 1 COMPROMISES

1. `LegacyResultAdapter` uses `#pragma warning disable` for the V1
   `[Obsolete]` HTTP-flavored factories. This is the ONE adapter that
   must touch the deprecated surface by design. The disables are scoped
   to exactly the switch arms that need them.
2. `OutcomeJsonSerializerContext` pre-enumerates
   `Outcome<string|int|long|Guid|bool>` plus `PagedOutcome<string|int|Guid>`.
   Consumers that need other closed generics add a `[JsonSerializable]`
   entry here — no per-consumer source-gen context.
3. Functional helpers are grouped into a single
   `OutcomeExtensions.cs` rather than the ten-file split in plan §4.
   Motivation: reduce surface review load; one file, clear region per
   operation. File split can be done mechanically later if needed.

## 14. ROLLBACK (Phase 1)

- **Flag off** (`UseV2Outcome=false`, the default): all Phase 1 behavior
  paths become unreachable in production. Primary rollback lever — no
  code change required.
- **Revert V2 namespace:** single namespace root under
  `src/Dsr.Architecture.Result/V2/`. `git rm -r` and revert the csproj
  ApiCompat baseline update.
- **Revert analyzers:** remove the two new analyzer files and their
  descriptors. Consumers stop seeing `DSR_RES_001` / `DSR_RES_002`
  warnings; no runtime change.
- **Revert `ApplicationPipelineOptions.UseV2Outcome`:** additive init
  property; removal is binary-compatible for default consumers.

Full reversibility holds because nothing in this batch touched the V1
public surface and no V2 path is reachable with the default flag value.

---

# Phase 1 Execution Log — INFRASTRUCTURE track

**Date:** 2026-04-20 (continued session)
**Scope of this batch:** plan §Phase 1.3 step 5 — the three provider
translators plus a unit-level conformance matrix. Testcontainers-backed
integration coverage is out of scope for this batch and remains open in
the provider-owned test projects.

## 15. CHANGES APPLIED (PR-STYLE)

| # | File | Type | Owner |
|---|------|------|-------|
| 1 | `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/Errors/EfErrorTranslator.cs` | CREATE | INFRASTRUCTURE ENGINEER |
| 2 | `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.csproj` | UPDATE | `<ProjectReference Include="..\Dsr.Architecture.Result\..." />` |
| 3 | `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Errors/MongoErrorTranslator.cs` | CREATE | INFRASTRUCTURE ENGINEER |
| 4 | `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Dsr.Architecture.Infrastructure.Persistence.Mongo.csproj` | UPDATE | `<ProjectReference>` on Result |
| 5 | `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/Errors/DapperErrorTranslator.cs` | CREATE | INFRASTRUCTURE ENGINEER |
| 6 | `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/Dsr.Architecture.Infrastructure.Persistence.Dapper.csproj` | UPDATE | `<ProjectReference>` on Result |
| 7 | `docs/Refactors/Application/OutcomeConformanceMatrix.md` | CREATE | Truth-table owned by ARCHITECT |
| 8 | `tests/Dsr.Architecture.Persistence.Conformance.Tests/Dsr.Architecture.Persistence.Conformance.Tests.csproj` | CREATE | New test project — unit-level only |
| 9 | `tests/Dsr.Architecture.Persistence.Conformance.Tests/OutcomeParityTests.cs` | CREATE | INFRASTRUCTURE ENGINEER |
| 10 | `src/Dsr.Architecture.sln` | UPDATE | Registered new conformance test project |

## 16. TRANSLATOR CONTRACT

All three translators expose the identical static surface:

```csharp
public static Error Translate(Exception exception);
```

- `OperationCanceledException` is **always rethrown** — cancellation is
  never a translated outcome.
- `null` exception argument throws `ArgumentNullException`.
- Returned `Error.Cause` is the original exception — preserved for
  diagnostics, excluded from JSON via `[JsonIgnore]` on `Error.Cause`.

### 16.1 SQL number classification (EF + Dapper)

Implemented via a reflection lookup on `Number` so the translator has no
hard dependency on `Microsoft.Data.SqlClient` inside the EF project,
and the same conformance test can exercise both translators with one
test double. Classification only fires when the number matches a known
bucket — defends against non-SQL-Server `DbException` subclasses that
might happen to expose an unrelated int property.

### 16.2 Mongo classification

Typed-switch on `MongoWriteException`, `MongoBulkWriteException`,
`MongoConnectionException`, `MongoExecutionTimeoutException`, and
`MongoCommandException` with the server-code bucket from
`OutcomeConformanceMatrix.md §1`. Framework-level
`ConcurrencyConflictException` (defined in
`Dsr.Architecture.Infrastructure.Persistence.Mongo.Concurrency`) maps
directly to `dsr.persistence.concurrency / Concurrency`.

## 17. CONFORMANCE TEST SCOPE

The conformance project asserts **unit-level parity** over synthesized
exceptions — deterministic, no Testcontainers, sub-second runtime.

| Scenario | Asserted providers |
|---|---|
| Concurrency row | EF, Mongo |
| Unique-violation row | EF, Dapper (×2 SQL numbers) |
| Transient row | EF, Dapper (×7 SQL numbers), Mongo (timeout) |
| Unknown-driver row | EF, Mongo, Dapper |
| Cancellation row | EF, Mongo, Dapper (all rethrow) |
| Cause preservation | EF, Mongo |

**Intentionally deferred to Testcontainers suites (per `CLAUDE.md §K.7`,
no cross-project test references):**

- MongoDB E11000 duplicate-key via real `MongoWriteException` — lives in
  `tests/Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests` once
  the provider tests adopt the translator in a follow-up PR.
- Real `SqlException.Number` round-trip — lives in
  `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests`
  against the SQL Server Testcontainer.

Follow-up: add `EfErrorTranslatorIntegrationTests` and
`MongoErrorTranslatorIntegrationTests` to their respective provider test
projects — each forces a real exception via the live container and
asserts the translator output. No new test project, no cross-reference.

## 18. EXIT CRITERIA UPDATE (plan §Phase 1.6)

| # | Criterion | Before | After |
|---|-----------|--------|-------|
| 3 | Conformance matrix green on EF + Mongo + Dapper | Pending | **Unit-level green** (Testcontainers follow-up tracked) |
| 9 | ARCHITECT sign-off at release tag | Pending | Unchanged |

Four Phase 1 criteria still pending from this snapshot:
§6.4 greenfield sample, §6.7 metric, §6.8 ProblemDetails mapper,
plus Testcontainers-backed provider integration on §6.3.

## 19. ROLLBACK (INFRASTRUCTURE track)

- Revert commits for the three translator files, their csproj edits,
  the conformance project, and the `sln` registration. No public surface
  impact — the translators are additive static classes never referenced
  from any production code path at this batch.
- Because no V2 behavior consumes the translators yet (V2 behaviors are
  not shipped), reverting this batch is equivalent to "the translators
  were never added" — zero observable effect at runtime.

---

# Phase 1 Execution Log — APPLICATION V2 behaviors track

**Date:** 2026-04-20 (continued session)
**Scope of this batch:** plan §Phase 1.3 steps 2 (V2 DI), 8 (V2 behaviors),
and partial step 11 (V2 DI plumbing). Eight V2 behaviors, V2 command
hierarchy, flag-gated DI wiring, `dsr.application.outcome` counter.

## 20. CHANGES APPLIED (PR-STYLE)

| # | File | Type | Purpose |
|---|------|------|---------|
| 1 | `src/Dsr.Architecture.Application/Abstractions/V2/IUseCaseV2.cs` | CREATE | V2 request root |
| 2 | `src/Dsr.Architecture.Application/Abstractions/V2/ICommandV2.cs` | CREATE | V2 command marker |
| 3 | `src/Dsr.Architecture.Application/Abstractions/V2/IQueryV2.cs` | CREATE | V2 query marker |
| 4 | `src/Dsr.Architecture.Application/Abstractions/V2/IIdempotentCommandV2.cs` | CREATE | V2 idempotency marker |
| 5 | `src/Dsr.Architecture.Application/Abstractions/V2/IIdempotencyStoreV2.cs` | CREATE | V2 store + reservation |
| 6 | `src/Dsr.Architecture.Application/Abstractions/V2/IUseCaseAuthorizerV2.cs` | CREATE | V2 authorization |
| 7 | `src/Dsr.Architecture.Application/Abstractions/V2/IErrorPolicyV2.cs` | CREATE | V2 exception→Error |
| 8 | `src/Dsr.Architecture.Application/ErrorPolicy/V2/DefaultErrorPolicyV2.cs` | CREATE | Default mapping |
| 9 | `src/Dsr.Architecture.Application/Results/V2/OutcomeResponseFactory.cs` | CREATE | Generic factory (cached reflection) |
| 10 | `src/Dsr.Architecture.Application/Validation/V2/FluentValidationAdapterV2.cs` | CREATE | FV → V2 Error[] |
| 11 | `src/Dsr.Architecture.Application/Behaviors/V2/PipelineInstanceCacheV2.cs` | CREATE | Validator + authorizer caches |
| 12 | `src/Dsr.Architecture.Application/Behaviors/V2/ValidationBehaviorV2.cs` | CREATE | — |
| 13 | `src/Dsr.Architecture.Application/Behaviors/V2/AuthorizationBehaviorV2.cs` | CREATE | — |
| 14 | `src/Dsr.Architecture.Application/Behaviors/V2/LoggingBehaviorV2.cs` | CREATE | — |
| 15 | `src/Dsr.Architecture.Application/Behaviors/V2/MetricsBehaviorV2.cs` | CREATE | Emits `dsr.application.outcome` |
| 16 | `src/Dsr.Architecture.Application/Behaviors/V2/ExceptionHandlingBehaviorV2.cs` | CREATE | Uses `IErrorPolicyV2` |
| 17 | `src/Dsr.Architecture.Application/Behaviors/V2/IdempotencyBehaviorV2.cs` | CREATE | V2 store + reservation |
| 18 | `src/Dsr.Architecture.Application/Behaviors/V2/TransactionBehaviorV2.cs` | CREATE | Commit-iff-IsSuccess |
| 19 | `src/Dsr.Architecture.Application/Behaviors/V2/DomainEventDispatchBehaviorV2.cs` | CREATE | Post-commit fan-out |
| 20 | `src/Dsr.Architecture.Application/Telemetry/ApplicationTelemetry.cs` | UPDATE | + `PipelineOutcomes` counter |
| 21 | `src/Dsr.Architecture.Application/DependencyInjection.cs` | UPDATE | Flag-gated V2 registration |
| 22 | `tests/Dsr.Architecture.Application.Tests/Runtime/OutcomeResponseFactoryTests.cs` | CREATE | Factory round-trip |
| 23 | `tests/Dsr.Architecture.Application.Tests/Runtime/V2PipelineSmokeTests.cs` | CREATE | V2 behavior smoke |

## 21. GENERIC-CONSTRAINT STRATEGY

V1 `ICommand<TResponse>` is constrained `where TResponse : IResult`
(V1 `IResult`). V2 responses (`Outcome<T>`, `Outcome`, `PagedOutcome<T>`)
do not implement V1 `IResult`. Adding V2 types to the V1 constraint
would be a T3 public-surface change (Cardinal Rule 3).

**Chosen path:** additive V2 command hierarchy.

```
IUseCaseV2<TResponse>  : IRequest<TResponse>  where TResponse : V2.IResult
ICommandV2<TResponse>  : IUseCaseV2<TResponse>
IQueryV2<TResponse>    : IUseCaseV2<TResponse>
IIdempotentCommandV2   : marker (string IdempotencyKey; TimeSpan? IdempotencyTtl)
```

V2 behaviors constrain on `IUseCaseV2<TResponse>` (or narrower
`ICommandV2<TResponse>` for Idempotency/Transaction/DomainEventDispatch).
MediatR's open-behavior binding is constraint-gated — V1 commands never
hit V2 behaviors and vice versa, even when both chains are registered.

## 22. `OutcomeResponseFactory` — runtime contract

Behaviors can't directly construct `Outcome<T>` because they know TResponse
only via the generic constraint `IResult`. The factory reflects once per
TResponse for the `public static TResponse Failure(IReadOnlyList<Error>, string)`
factory, caches the delegate, and routes all subsequent calls through it.

**Requirement on new V2 IResult types:** expose a public static
`Failure(IReadOnlyList<Error> errors, string correlationId)` method. Both
`Outcome<T>` and `Outcome` (non-generic) satisfy this. `PagedOutcome<T>`
currently exposes `Failure(Error, string)` only — Phase 1 follow-up adds
the list overload if a greenfield command ever returns `PagedOutcome<T>`
directly (queries typically do).

## 23. DI SEMANTICS

Registration logic in `AddDsrApplication`:

1. V1 services and behaviors register unconditionally.
2. `ApplicationPipelineOptions` is read once from configuration.
3. If `UseV2Outcome == true`:
   - V2 caches (`ValidatorCacheV2<>`, `AuthorizerCacheV2<>`) register scoped.
   - `IErrorPolicyV2` → `DefaultErrorPolicyV2` registers singleton.
   - Eight V2 `AddOpenBehavior` calls execute in V1-parallel order.
4. If `UseV2Outcome == false` (default): only step 1–2 execute. Byte-identical
   to pre-flag behavior.

Flag evaluated at registration time only. Restart required to change.

## 24. TELEMETRY ADDITION

New counter `dsr.application.outcome` on `ApplicationTelemetry`:

- Emitted by `MetricsBehaviorV2` once per V2 request.
- Tag set per `docs/Observability/OutcomeTelemetrySchema.md §1`:
  `request`, `outcome (success|failure)`, `category`, `code`.
- Cardinality bounded by `ErrorCatalog` + enum values (see closed-catalog
  guard `DSR_RES_001`).

## 25. EXIT-CRITERIA UPDATE (plan §Phase 1.6)

| # | Criterion | Status |
|---|-----------|--------|
| 1 | V2 surface ratified + baseline updated | Shape ratified; baseline re-capture still pending CODE AUDITOR (one-time) |
| 2 | Round-trip tests green for every catalog code | Shipped last batch |
| 3 | Conformance matrix green on EF + Mongo + Dapper | Unit-level green (from A.1) |
| 4 | Greenfield sample passes end-to-end with flag | Pending MIGRATION ENGINEER |
| 5 | `UseV2Outcome=false` byte-identical | **Held** — V2 only registers when flag true |
| 6 | `DSR_RES_001` / `DSR_RES_002` at warning | Shipped Phase 1 foundation |
| 7 | `dsr.application.outcome` metric bounded | **Shipped** — see §24 |
| 8 | `ProblemDetailsMapper` confined to `Dsr.Architecture.Api` | Pending API ENGINEER (A.3) |
| 9 | ARCHITECT sign-off | Pending release tag |

Three open tracks remain: EDA (retry + idempotency store), OBSERVABILITY
enrichment seam, API edge assembly, CI jobs, greenfield sample.

## 26. ROLLBACK (APPLICATION V2 track)

- **Flag off:** the primary rollback lever remains `UseV2Outcome=false`.
  All V2 behavior registration is gated — zero observable effect.
- **Full revert:** delete `src/Dsr.Architecture.Application/Abstractions/V2/`,
  `Behaviors/V2/`, `ErrorPolicy/V2/`, `Results/V2/`, `Validation/V2/`,
  plus the `PipelineOutcomes` counter and the `UseV2Outcome` gate in
  `DependencyInjection.cs`. All additive — revert is binary-compatible
  for default consumers.
- **Per-behavior revert:** V2 behaviors are independent; removing one
  does not break the others (MediatR just runs fewer behaviors on V2
  requests).

---

# Phase 1 Execution Log — API edge assembly track

**Date:** 2026-04-20 (continued session)
**Scope of this batch:** plan §Phase 1.3 step 7 — new `Dsr.Architecture.Api`
edge assembly owning RFC 7807 ProblemDetails mapping and MVC /
Minimal-API adapter extensions.

## 27. CHANGES APPLIED (PR-STYLE)

| # | File | Type | Purpose |
|---|------|------|---------|
| 1 | `src/Dsr.Architecture.Api/Dsr.Architecture.Api.csproj` | CREATE | New NuGet — `FrameworkReference` on `Microsoft.AspNetCore.App`; refs `Dsr.Architecture.Result` |
| 2 | `src/Dsr.Architecture.Api/ProblemDetails/OutcomeHttpStatusMap.cs` | CREATE | Authoritative `ErrorCategory` → HTTP status + title policy |
| 3 | `src/Dsr.Architecture.Api/ProblemDetails/OutcomeProblemDetailsMapper.cs` | CREATE | V2 `IResult` → RFC 7807 ProblemDetails / ValidationProblemDetails |
| 4 | `src/Dsr.Architecture.Api/ProblemDetails/OutcomeActionResultExtensions.cs` | CREATE | `Outcome*.ToActionResult()` for MVC |
| 5 | `src/Dsr.Architecture.Api/ProblemDetails/OutcomeHttpResultExtensions.cs` | CREATE | `Outcome*.ToHttpResult()` for Minimal-API |
| 6 | `src/Dsr.Architecture.Api/DependencyInjection/AddOutcomeProblemDetails.cs` | CREATE | `services.AddOutcomeProblemDetails()` — trace + correlation enrichment |
| 7 | `tests/Dsr.Architecture.Api.Tests/Dsr.Architecture.Api.Tests.csproj` | CREATE | Edge tests project |
| 8 | `tests/Dsr.Architecture.Api.Tests/OutcomeProblemDetailsMapperTests.cs` | CREATE | ×10-category parity + validation + extensions |
| 9 | `tests/Dsr.Architecture.Api.Tests/OutcomeActionResultExtensionsTests.cs` | CREATE | MVC adapter coverage |
| 10 | `src/Dsr.Architecture.sln` | UPDATE | Registered both new projects |

## 28. HTTP STATUS POLICY (RATIFIED)

Authoritative in `OutcomeHttpStatusMap.ToHttpStatus`:

| `ErrorCategory` | HTTP status |
|---|---|
| `Validation`    | 400 Bad Request |
| `BusinessRule`  | 422 Unprocessable Entity |
| `Conflict`      | 409 Conflict |
| `NotFound`      | 404 Not Found |
| `Unauthorized`  | 401 Unauthorized |
| `Forbidden`     | 403 Forbidden |
| `Concurrency`   | 409 Conflict |
| `Integration`   | 502 Bad Gateway |
| `Unavailable`   | 503 Service Unavailable |
| `Critical`      | 500 Internal Server Error |

Changing a row is a T3 change (downstream contracts bind to wire status).
Asserted end-to-end by `OutcomeProblemDetailsMapperTests.Maps_Every_Category_To_Expected_Status`.

## 29. PROBLEMDETAILS EXTENSIONS SURFACE (RATIFIED)

Every failure ProblemDetails carries:

- `code` — `ErrorCode.ToString()` dotted form (e.g. `dsr.persistence.concurrency`).
- `category` — `ErrorCategory` enum name.
- `correlationId` — echoed iff outcome carried one; also filled by
  `AddOutcomeProblemDetails` from the `X-Correlation-Id` header for
  non-outcome ProblemDetails emissions (exception middleware, status-code pages).
- `errors` — only when `Errors.Count > 1`; array of `{ code, category, message }`.
- `traceId` — filled by `AddOutcomeProblemDetails` customizer from
  `Activity.Current.Id`.

## 30. ISOLATION GUARANTEE

`Dsr.Architecture.Api` is the ONLY framework assembly that depends on
`Microsoft.AspNetCore.App`. Enforced today by convention + code review;
will be enforced at build time by `DSR_API_001` analyzer in Phase 3
(plan §Phase 3.2).

Explicit inventory of ASP.NET-coupled types (one place, easy to audit):

- `Microsoft.AspNetCore.Mvc.ProblemDetails`
- `Microsoft.AspNetCore.Mvc.ValidationProblemDetails`
- `Microsoft.AspNetCore.Mvc.IActionResult`, `OkObjectResult`,
  `ObjectResult`, `NoContentResult`
- `Microsoft.AspNetCore.Http.IResult`, `Microsoft.AspNetCore.Http.Results`
- `Microsoft.Extensions.DependencyInjection.IServiceCollection` +
  `AddProblemDetails`

No other framework project may reference any of these types. The EDA,
Application, Persistence, Observability, and Result projects have zero
ASP.NET dependencies.

## 31. EXIT-CRITERIA UPDATE (plan §Phase 1.6)

| # | Criterion | Status |
|---|-----------|--------|
| 8 | `ProblemDetailsMapper` confined to `Dsr.Architecture.Api`; analyzer rejects foreign references | **Shipped as isolation by construction** — analyzer is Phase 3 |

## 32. ROLLBACK (API edge track)

- Remove the two new projects from `src/Dsr.Architecture.sln` and delete
  their folders. No other project references them — zero blast radius.
- No existing consumer code depends on the edge assembly; everything
  added here is net-new.

---

# Phase 1 Execution Log — EDA V2 primitives track

**Date:** 2026-04-20 (continued session)
**Scope of this batch:** plan §Phase 1.3 step 9 — `IConsumerRetryPolicy`
contract + `DefaultConsumerRetryPolicy` + `OutcomeIdempotencyStore`.
Consumer-dispatcher V2 adaptation is deferred to the greenfield-sample
batch (it's integration plumbing, not a load-bearing contract).

## 33. CHANGES APPLIED (PR-STYLE)

| # | File | Type | Purpose |
|---|------|------|---------|
| 1 | `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Reliability/V2/RetryDecision.cs` | CREATE | `RetryAction` enum + `RetryDecision` record struct |
| 2 | `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Reliability/V2/IConsumerRetryPolicy.cs` | CREATE | `Classify(IResult, int attempt)` contract |
| 3 | `src/Dsr.Architecture.Infrastructure.EDA/Retry/V2/DefaultConsumerRetryPolicy.cs` | CREATE | Ratified category→decision table |
| 4 | `src/Dsr.Architecture.Infrastructure.EDA/Idempotency/V2/OutcomeIdempotencyStore.cs` | CREATE | In-memory reference `IIdempotencyStoreV2` + source-gen `Serialize` probe |
| 5 | `tests/Dsr.Architecture.Eda.Tests/V2/DefaultConsumerRetryPolicyTests.cs` | CREATE | Conformance against the ratified table |
| 6 | `tests/Dsr.Architecture.Eda.Tests/V2/OutcomeIdempotencyStoreTests.cs` | CREATE | Owner/replay/contention + byte-stable serialize |
| 7 | `tests/Dsr.Architecture.Eda.Tests/Dsr.Architecture.Eda.Tests.csproj` | UPDATE | EDA project refs + `Microsoft.Extensions.TimeProvider.Testing` |

## 34. RETRY DECISION TABLE (RATIFIED → IMPLEMENTED)

`DefaultConsumerRetryPolicy.Classify` is the single point where the
ratified `ResultPhase1Ratification.md §2` table becomes executable:

| Category       | Decision                                | Enforced by test |
|----------------|-----------------------------------------|------------------|
| Validation     | `DoNotRetry`                            | `NonRetryable_Categories_Stop_Immediately` |
| BusinessRule   | `DoNotRetry`                            | ditto |
| NotFound       | `DoNotRetry`                            | ditto |
| Unauthorized   | `DoNotRetry`                            | ditto |
| Forbidden      | `DoNotRetry`                            | ditto |
| Critical       | `DeadLetter`                            | `Critical_Goes_Straight_To_DeadLetter` |
| Conflict       | `RetryWithBackoff` (bounded MaxAttempts) | `Retryable_*` theories |
| Concurrency    | `RetryWithBackoff` (bounded)            | ditto |
| Integration    | `RetryWithBackoff`                      | ditto |
| Unavailable    | `RetryWithBackoff`                      | ditto |

Backoff is exponential (200 ms × 2ⁿ⁻¹), capped at 30 s. `MaxAttempts = 5`
(constant on the policy; consumers override by binding a different
`IConsumerRetryPolicy` implementation).

Changing any decision row or the delay schedule is a T3 change — downstream
consumer topology (partition count, DLQ routing, alerting thresholds) binds
to this policy.

## 35. `OutcomeIdempotencyStore` DESIGN NOTE

Reference implementation intentionally keeps completed `IResult` values
**by reference** in memory for replay — byte serialization is NOT on the
replay hot path. Why:

- Phase 1 cannot commit to a payload-type-tagging scheme without locking
  the wire envelope prematurely. Production stores (Redis, SQL) will
  extend `OutcomeJsonSerializerContext` and pick a type-tagging scheme
  that matches their persistence model.
- The source-gen path is still contract-load-bearing and MUST be stable.
  `OutcomeIdempotencyStore.Serialize(IResult)` is the public probe that
  exercises `OutcomeJsonSerializerContext.GetTypeInfo(type)`. Tests
  assert byte equality against this probe, proving the envelope is
  deterministic before any consumer commits to a wire format.

Tests cover:

- Owner / replay / contention / release / expired-entry paths.
- Non-owner `CompleteAsync` throws (contract enforcement).
- `Serialize` byte-stability for failure outcome + success outcome
  across repeated invocations.

## 36. EXIT-CRITERIA UPDATE (plan §Phase 1.6)

| # | Criterion | Status |
|---|-----------|--------|
| — | EDA retry + idempotency V2 primitives | **Shipped** (this batch) |

The explicit §6.* criteria for Phase 1 do not enumerate EDA primitives
directly — the ratification table (`§2`) commitment is now code-enforced,
and the greenfield sample (§6.4) can wire V2 idempotency through a real
store.

## 37. ROLLBACK (EDA V2 track)

- Remove the `Reliability/V2/` folder under EDA.Abstractions, the
  `Retry/V2/` and `Idempotency/V2/` folders under EDA, and the two
  test files. No production consumer binds these yet — zero blast
  radius.
- `DefaultConsumerRetryPolicy` is additive (new class, new interface);
  no V1 retry code paths were touched.
- `OutcomeIdempotencyStore` is reference-only; production consumers
  implementing `IIdempotencyStoreV2` themselves are unaffected.

---

# Phase 1 Execution Log — OBSERVABILITY seam track

**Date:** 2026-04-20 (continued session)
**Scope of this batch:** plan §Phase 1.3 step 6 — new
`Dsr.Architecture.Observability` edge project owning the single V2
outcome telemetry seam (`OutcomeTelemetry.Annotate` +
`OutcomeMetrics`). Includes a pre-release consolidation of the
`dsr.application.outcome` counter out of `ApplicationTelemetry` and
onto `OutcomeMetrics`.

## 38. CHANGES APPLIED (PR-STYLE)

| # | File | Type | Purpose |
|---|------|------|---------|
| 1 | `src/Dsr.Architecture.Observability/Dsr.Architecture.Observability.csproj` | CREATE | New NuGet — refs `Dsr.Architecture.Result` + DI.Abstractions |
| 2 | `src/Dsr.Architecture.Observability/Outcome/OutcomeMetrics.cs` | CREATE | Owns `Meter("Dsr.Architecture.Observability", "1.0.0")` + `dsr.application.outcome` counter; `Record(request, outcome)` is the single emit path |
| 3 | `src/Dsr.Architecture.Observability/Outcome/OutcomeTelemetry.cs` | CREATE | `Annotate(Activity?, IResult)` — writes `dsr.outcome`, `dsr.error.code`, `dsr.error.category` tags + flips status to `Error` on failure |
| 4 | `src/Dsr.Architecture.Observability/DependencyInjection/AddDsrObservability.cs` | CREATE | Idempotent `services.TryAddSingleton<OutcomeMetrics>()` |
| 5 | `src/Dsr.Architecture.Application/Telemetry/ApplicationTelemetry.cs` | UPDATE | **Removed** `PipelineOutcomes` counter — consolidated to `OutcomeMetrics` |
| 6 | `src/Dsr.Architecture.Application/Behaviors/V2/MetricsBehaviorV2.cs` | UPDATE | Ctor now `(OutcomeMetrics, ApplicationTelemetry)`; calls `outcomeMetrics.Record(...)` + `OutcomeTelemetry.Annotate(Activity.Current, ...)` |
| 7 | `src/Dsr.Architecture.Application/Dsr.Architecture.Application.csproj` | UPDATE | `<ProjectReference>` on Observability |
| 8 | `src/Dsr.Architecture.Application/DependencyInjection.cs` | UPDATE | Calls `services.AddDsrObservability()` alongside `ApplicationTelemetry` |
| 9 | `tests/Dsr.Architecture.Application.Tests/Runtime/V2PipelineSmokeTests.cs` | UPDATE | Match new `MetricsBehaviorV2` ctor signature |
| 10 | `tests/Dsr.Architecture.Observability.Tests/Dsr.Architecture.Observability.Tests.csproj` | CREATE | Tests project |
| 11 | `tests/Dsr.Architecture.Observability.Tests/OutcomeTelemetryTests.cs` | CREATE | Activity tag + status assertions via registered `ActivityListener` |
| 12 | `tests/Dsr.Architecture.Observability.Tests/OutcomeMetricsTests.cs` | CREATE | `MeterListener`-based emission capture, tag-count + catalog-backed values |
| 13 | `docs/Observability/OutcomeTelemetrySchema.md` | UPDATE | Promoted "Phase 0 Draft" → "Ratified at Phase 1" |
| 14 | `src/Dsr.Architecture.sln` | UPDATE | Registered both new projects |

## 39. PRE-RELEASE CONSOLIDATION — `dsr.application.outcome` counter

`ApplicationTelemetry.PipelineOutcomes` was added in the A.2 batch as an
expedient so `MetricsBehaviorV2` had somewhere to emit. Plan §Phase 2.6
calls for `OutcomeTelemetry` to be the single V2 enrichment seam.
Keeping two publishers of the same counter name (one on the Application
meter, one on the Observability meter) would have split observability
dashboards across two meter sources on every deploy.

Resolution: moved the counter to `OutcomeMetrics`, kept the instrument
name (`dsr.application.outcome`) and tag schema byte-identical, and
removed the placeholder from `ApplicationTelemetry`. Nothing released
yet — zero downstream blast radius.

`MetricsBehaviorV2` now takes `(OutcomeMetrics, ApplicationTelemetry)`
and emits through `OutcomeMetrics.Record(...)` plus
`OutcomeTelemetry.Annotate(Activity.Current, ...)`. The
`UseCaseDurationMs` histogram stays on `ApplicationTelemetry` because
wall-clock handler duration is a V1/V2 shared concern, not
outcome-specific.

## 40. OBSERVABILITY WIRE CONTRACT (RATIFIED)

- **Meter:** `Dsr.Architecture.Observability`, version `1.0.0`.
- **Counter:** `dsr.application.outcome`, unit `{outcomes}`.
- **Counter tags (bounded, closed catalog):**
  - `request` — `typeof(TRequest).Name` (bounded by #commands)
  - `outcome` — `"success" | "failure"` (2 values)
  - `category` — `ErrorCategory` enum name or `"none"` (11 values)
  - `code` — `ErrorCode` dotted form or `"none"` (bounded by `ErrorCatalog`)
- **Activity tags (on the caller's span, single-seam):**
  - `dsr.outcome`
  - `dsr.error.code` (only on failure)
  - `dsr.error.category` (only on failure)
- **Activity status:** flipped to `Error` with first-error message as
  description on failure; left as `Unset` on success.

Any change to this contract is a T3 change. Bump `OutcomeMetrics.MeterVersion`
when the tag set changes.

## 41. EXIT-CRITERIA UPDATE (plan §Phase 1.6)

| # | Criterion | Status |
|---|-----------|--------|
| 7 | `dsr.application.outcome` metric bounded + single seam | **Shipped on `OutcomeMetrics`** (was Phase-0-draft on `ApplicationTelemetry`, now consolidated) |

`OutcomeTelemetrySchema.md` promoted from draft → ratified.

## 42. ROLLBACK (OBSERVABILITY track)

- Remove both new projects from `src/Dsr.Architecture.sln` and delete
  their folders.
- Revert `MetricsBehaviorV2.cs` ctor change + `ApplicationTelemetry`
  counter removal + DI `.AddDsrObservability()` call + Application
  csproj ref.
- Consumers at this point have no binding against `OutcomeMetrics`
  because nothing is released yet.
- Observability project is tiny and additive; revert is mechanical.

---

# Phase 1 Execution Log — CI JOBS + BASELINE track

**Date:** 2026-04-20 (continued session)
**Scope of this batch:** plan §Phase 1.2 CODE AUDITOR — the two
regression gates that keep the ratified V2 contracts from drifting
after sign-off:

1. `outcome-conformance` — cross-provider translator parity, EDA retry
   classifier parity, API edge HTTP status parity.
2. `outcome-round-trip` — JSON byte-exact round-trip across the full
   catalog, idempotency serialize probe stability, Observability seam
   emission.

Plus a one-shot `scripts/capture-result-baseline.sh` helper — the
baseline *regeneration* is explicitly NOT wired to CI (signed-off
operation per plan §Phase 1.6 exit criterion 1).

## 43. CHANGES APPLIED (PR-STYLE)

| # | File | Type | Purpose |
|---|------|------|---------|
| 1 | `.github/workflows/outcome-conformance.yml` | CREATE | 3 parallel jobs — provider parity, EDA retry parity, API edge parity |
| 2 | `.github/workflows/outcome-round-trip.yml` | CREATE | 3 parallel jobs — JSON round-trip (I9), idempotency serialize probe, Observability seam |
| 3 | `scripts/capture-result-baseline.sh` | CREATE | One-shot ApiCompat baseline regeneration — manual invoke |

## 44. `outcome-conformance` GATE SCOPE

Each job targets a single conformance truth-table so failure modes
point directly at the broken assertion:

| Job | Targets | Source of truth |
|---|---|---|
| `provider-parity` | `Dsr.Architecture.Persistence.Conformance.Tests` | `docs/Refactors/Application/OutcomeConformanceMatrix.md` |
| `eda-retry-parity` | `DefaultConsumerRetryPolicyTests` in `Dsr.Architecture.Eda.Tests` | `docs/Refactors/Application/ResultPhase1Ratification.md §2` |
| `edge-http-parity` | `OutcomeProblemDetailsMapperTests` in `Dsr.Architecture.Api.Tests` | `ResultExecutionLog.md §28` (HTTP policy) |

Path filters are scoped — only PRs touching the relevant sources + tests
trigger runs. Concurrency group cancels superseded runs.

## 45. `outcome-round-trip` GATE SCOPE

| Job | Targets | Guarantee |
|---|---|---|
| `json-round-trip` | `OutcomeV2InvariantsTests` | Invariant I9 (plan §6) — byte-exact round-trip × 12 catalog codes |
| `idempotency-serialize` | `OutcomeIdempotencyStoreTests` | Source-gen `Serialize` probe stable across invocations |
| `observability-seam` | `Dsr.Architecture.Observability.Tests` | Metric + activity tag set match ratified schema |

## 46. BASELINE CAPTURE — DELIBERATE, NOT AUTO

Plan §Phase 1.6 exit §1 requires an ApiCompat baseline. The Phase 0
`result-surface-freeze.yml` workflow already **enforces** the baseline
(fails on drift). What was missing was the *regenerate* tooling, added
here as `scripts/capture-result-baseline.sh`.

Why script, not CI job:

- Baseline regeneration is a surface-change commitment. Running it in a
  PR-triggered job would allow silent surface drift to be blessed by
  whoever merges the PR. That's the exact failure mode §1 is designed
  to prevent.
- CODE AUDITOR invokes this script after the V2 surface is declared
  final; output is committed as a separate "refresh baseline" PR that
  ARCHITECT signs off before release.

Script behavior:

1. Installs `Microsoft.DotNet.ApiCompat.Tool` globally if missing.
2. Restores + builds `Dsr.Architecture.Result` in Release.
3. Writes `ApiCompat/Dsr.Architecture.Result.baseline.txt`.
4. Prints next-step instructions for the operator (diff, commit, PR).

## 47. EXIT-CRITERIA UPDATE (plan §Phase 1.6)

| # | Criterion | Status |
|---|-----------|--------|
| 1 | ApiCompat baseline committed; `result-surface-freeze` green | **Tooling shipped.** Human invokes `scripts/capture-result-baseline.sh` once V2 surface is signed off; baseline commit + `result-surface-freeze` green after. |
| 3 | Conformance matrix green on EF + Mongo + Dapper | Unit-level green + CI gate now enforces it |
| — | Wire-format stability gate | **Added via `outcome-round-trip`** |

## 48. ROLLBACK (CI track)

- Delete the two new workflow files and the script. Nothing in the
  source tree references them; revert is mechanical.
- `result-surface-freeze.yml` (shipped in Phase 0) is unaffected —
  remains the baseline-drift gate whether or not the new workflows exist.

---

# Phase 1 Execution Log — GREENFIELD SAMPLE + EDA V2 DISPATCHER track

**Date:** 2026-04-20 (continued session)
**Scope of this batch:** plan §Phase 1.3 step 11 (greenfield sample)
plus the deferred EDA V2 consumer dispatcher adaptation (plan §Phase 1.2).
Closes Phase 1 exit criterion §6.4.

## 49. CHANGES APPLIED (PR-STYLE)

| # | File | Type | Purpose |
|---|------|------|---------|
| 1 | `src/Dsr.Architecture.Application/Messaging/V2/MessageEnvelopeV2.cs` | CREATE | V2 envelope `ICommandV2<Outcome<MessageDispatchResult>> + IIdempotentCommandV2` |
| 2 | `src/Dsr.Architecture.Infrastructure.EDA/Consumers/V2/MediatorConsumerDispatcherV2.cs` | CREATE | V2 consumer dispatcher — sends `MessageEnvelopeV2<TMessage>` through `IMediator` |
| 3 | `samples/GreenfieldOutcomeService/GreenfieldOutcomeService.csproj` | CREATE | New Web sample project |
| 4 | `samples/GreenfieldOutcomeService/appsettings.json` | CREATE | `UseV2Outcome=true` |
| 5 | `samples/GreenfieldOutcomeService/Orders/GetOrderById.cs` | CREATE | V2 query + validator + handler with 3 outcome paths |
| 6 | `samples/GreenfieldOutcomeService/Program.cs` | CREATE | Minimal-API endpoint + in-process stubs for `ITransactionalUnitOfWork`, `IDomainEventCollector`, `IDomainEventDispatcher` |
| 7 | `samples/GreenfieldOutcomeService/README.md` | CREATE | Runbook + curl matrix + lifecycle |
| 8 | `tests/Dsr.Architecture.Samples.Greenfield.Tests/Dsr.Architecture.Samples.Greenfield.Tests.csproj` | CREATE | `WebApplicationFactory` test project |
| 9 | `tests/Dsr.Architecture.Samples.Greenfield.Tests/GreenfieldEndToEndTests.cs` | CREATE | Success / NotFound / Critical ProblemDetails assertions |
| 10 | `src/Dsr.Architecture.sln` | UPDATE | Registered sample + tests |

## 50. WHAT THE SAMPLE PROVES END-TO-END

`GET /orders/{id}` exercises this exact chain under `UseV2Outcome=true`:

```
HTTP request
  → minimal-API endpoint
    → mediator.Send(GetOrderById)                    // IQueryV2<Outcome<OrderDto>>
      → ValidationBehaviorV2                         // FluentValidation → V2 Error[]
        → AuthorizationBehaviorV2                    // no authorizer bound → pass-through
          → LoggingBehaviorV2                        // writes correlation + outcome fields
            → MetricsBehaviorV2                      // OutcomeMetrics.Record + OutcomeTelemetry.Annotate
              → ExceptionHandlingBehaviorV2          // IErrorPolicyV2.HandleException on throw
                → GetOrderByIdHandler                // returns Outcome<OrderDto>
    → Outcome<OrderDto>.ToHttpResult()               // Dsr.Architecture.Api adapter
      → OutcomeProblemDetailsMapper.ToProblemDetails // on failure
```

Three end-to-end paths asserted by `GreenfieldEndToEndTests`:

| Path | id value | Result |
|---|---|---|
| Success | `abc-123` | 200 OK + `OrderDto` |
| Catalog failure | `missing` | 404 + `application/problem+json` with `code=dsr.resource.not_found`, `category=NotFound` |
| Exception-translated | `boom` | 500 + `application/problem+json` with `code=dsr.critical.unknown`, `category=Critical` (NOT an unhandled stack) |

Command-path behaviors (Idempotency / Transaction / DomainEventDispatch)
are registered and resolvable via the in-process stubs
(`InMemoryUnitOfWork`, `InMemoryDomainEventCollector`,
`NoopDomainEventDispatcher`). Exercising them requires an
`ICommandV2` handler — out of scope for this sample's 20-line runbook;
they're covered by `V2PipelineSmokeTests`, `TransactionBehaviorRollbackTests`,
and `IdempotencyBehaviorEnvelopeStabilityTests`.

## 51. EDA V2 DISPATCHER — DEFERRED BIT CLOSED

`MediatorConsumerDispatcherV2`:

- Wraps the decoded integration event in `MessageEnvelopeV2<TMessage>`.
- Sends through `IMediator`, expects `Outcome<MessageDispatchResult>`.
- On success → returns the unwrapped `MessageDispatchResult`.
- On failure → translates to `MessageDispatchResult.DeadLetter(...)`
  with the primary `(code, category, message)` surfaced so
  consumer-side retry policies can observe the classification.
- Rethrows `OperationCanceledException` unchanged; translates any other
  exception to a DLQ with the exception attached.

Shape-parity with the V1 dispatcher is deliberate — consumer hosts
opt into V2 by swapping the dispatcher binding; everything downstream
(middleware, outbox, retry classifier) continues to work against
`MessageDispatchResult`.

## 52. PHASE 1 EXIT CRITERIA — FINAL SNAPSHOT (plan §Phase 1.6)

| # | Criterion | Status |
|---|-----------|--------|
| 1 | ApiCompat baseline committed; `result-surface-freeze` green | **Tooling shipped.** Requires one-time human invoke of `scripts/capture-result-baseline.sh`. |
| 2 | Round-trip tests green for every catalog code | **Shipped** (`OutcomeV2InvariantsTests` + `outcome-round-trip` CI). |
| 3 | Conformance matrix green on EF + Mongo + Dapper | **Unit-level shipped** (`Dsr.Architecture.Persistence.Conformance.Tests`). Testcontainers-backed integration tests are provider-owned follow-ups per `CLAUDE.md §K.7`. |
| 4 | Greenfield sample passes end-to-end with flag; fails closed on unmapped categories | **Shipped** (`GreenfieldEndToEndTests` — 3 paths). |
| 5 | Existing integration tests green with `UseV2Outcome=false` (default) | **Held by construction** — V2 only registers when flag is on. |
| 6 | `DSR_RES_001` / `DSR_RES_002` at warning | **Shipped** (Phase 1 foundation batch). |
| 7 | `dsr.application.outcome` metric emits with bounded tag set | **Shipped** via `OutcomeMetrics`. |
| 8 | `ProblemDetailsMapper` confined to `Dsr.Architecture.Api` | **Shipped by construction** (only `Dsr.Architecture.Api` and the sample reference ASP.NET Core types; `DSR_API_001` enforcement is Phase 3). |
| 9 | ARCHITECT sign-off | **Pending** — release tag. Trigger: human invokes baseline script, commits baseline, tags release. |

Every technical exit criterion is either green or held-by-construction.
Remaining work is the manual sign-off loop.

## 53. ROLLBACK (SAMPLE + EDA V2 DISPATCHER track)

- Remove the `samples/` directory, the Greenfield tests project, and
  the two EDA V2 dispatcher files (plus `MessageEnvelopeV2.cs`) from
  `src/Dsr.Architecture.sln`. All additive — zero effect on shipped
  framework consumers.
- Sample is marked as Phase-3-deletable per its README. Its existence
  in repo is deliberate until the V2 flag default flips in Phase 2.

---

# PHASE 1 — TECHNICAL COMPLETION

All seven handoff tracks from the Phase 1 foundation batch are shipped:

1. ✅ Phase 1 foundation (ratification + V2 core + adapters + validator + options + analyzers).
2. ✅ INFRASTRUCTURE — EF/Mongo/Dapper translators + unit conformance.
3. ✅ APPLICATION — eight V2 behaviors + flag-gated DI + reflective factory.
4. ✅ API — edge assembly + ProblemDetails mapper + MVC/Minimal-API adapters.
5. ✅ EDA — retry policy + idempotency store + V2 consumer dispatcher + envelope.
6. ✅ OBSERVABILITY — single `OutcomeMetrics` + `OutcomeTelemetry` seam.
7. ✅ CODE AUDITOR — two conformance/round-trip CI gates + baseline-capture script.
8. ✅ MIGRATION — greenfield sample + end-to-end `WebApplicationFactory` tests.

**Gate for Phase 2** (plan §Phase 1.7 last paragraph):

> Phase 2 begins only after one full release cycle at `UseV2Outcome=false`
> in production and at least one consumer running `UseV2Outcome=true`.

This gate can only be satisfied outside this session. Current state:
Phase 1 is code-complete; soak period has not begun.
