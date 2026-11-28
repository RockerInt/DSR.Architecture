# IEG v2 — Intelligent Execution Guard Implementation Plan

> Principal Engineer spec for a **production-ready** Roslyn-based test impact
> analyzer. Replaces v1 binary source↔test mapping with a confidence-tiered,
> DI-aware, multi-signal model. Deterministic. CI-ready. No LLM at runtime.

---

## 0. Context & Problem Statement

v1 of the Intelligent Execution Guard (IEG) mapped changed source files to
tests via naming heuristics and string transforms. In production it failed on:

| Id   | Failure                                                               |
|------|-----------------------------------------------------------------------|
| F-1  | Benign `WorkspaceDiagnosticKind.Failure` (NU1701/NU1603) halts tool   |
| F-2  | Case-sensitive assembly/project name comparison misses Windows repos  |
| F-3  | Single "no mapping" bucket hides real problems (no tests vs ambiguous)|
| F-4  | Textual `.Result` search flags `task.ResultCode` false-positives      |
| F-5  | `[Theory]`, `MemberData`, `InlineData` tests counted as "no asserts"  |
| F-6  | `Foo` ↔ `FooTests` via string replace misses `FooServiceIntegration`  |
| F-7  | Tests that hit target **through DI** classified as `NO_MAPPING_FOUND` |

v2 fixes all seven and introduces a confidence model that no longer treats
mapping as boolean.

---

## 1. Solution Layout

```
tools/
└── Dsr.Ieg/
    ├── Dsr.Ieg.csproj                    # net8.0, console, exe entry
    ├── Program.cs                        # CLI: ieg guard --changeset ...
    ├── Config/
    │   ├── GuardOptions.cs
    │   └── guard.config.json             # defaults (checked-in)
    ├── Model/
    │   ├── ConfidenceTier.cs
    │   ├── MappingEvidence.cs
    │   ├── ChangeSet.cs
    │   ├── GuardResult.cs
    │   └── MappingFailureKind.cs         # NO_TEST_PROJECT | NO_MAPPING_FOUND | AMBIGUOUS_MAPPING
    ├── Analysis/
    │   ├── WorkspaceLoader.cs            # F-1 diagnostic filter
    │   ├── SemanticModelCache.cs         # P7 perf
    │   ├── SymbolIndex.cs                # reverse index: symbol → defining files
    │   ├── DiGraphBuilder.cs             # F-7 DI-aware type graph
    │   ├── TestDiscovery.cs              # F-5 xUnit/NUnit/MSTest attributes
    │   ├── AssertionValidator.cs         # F-5 semantic assert detection
    │   ├── SyncOverAsyncDetector.cs      # F-4 semantic .Result/.Wait()
    │   └── NameNormalizer.cs             # F-2, F-6 symbol-based
    ├── Mapping/
    │   ├── TestMapperV2.cs               # orchestrates signals
    │   ├── ConfidenceModel.cs            # fixed-weight scorer
    │   └── Signals/
    │       ├── DirectCallSignal.cs       # E5  +0.5
    │       ├── TransitiveCallSignal.cs   # E5b +0.3
    │       ├── NamespaceProximitySignal.cs  # +0.1
    │       ├── ProjectLinkageSignal.cs      # +0.1
    │       └── NameSimilaritySignal.cs      # +0.1
    ├── Execution/
    │   ├── ExecutionGuardV2.cs           # entry facade
    │   ├── DotnetTestRunner.cs           # `dotnet test --filter` wrapper
    │   └── VerdictAggregator.cs          # PART 5 decision logic
    └── Io/
        ├── JsonReportWriter.cs           # PART 6 output
        └── DiffReader.cs                 # git diff / --changeset file
```

Place under `tools/` (not `src/`) — this tool is **not** part of the framework
public surface. It has zero dependency on `Dsr.Architecture.*`.

### 1.1 Package References

```xml
<PackageReference Include="Microsoft.CodeAnalysis.Workspaces.MSBuild" Version="4.11.0" />
<PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="4.11.0" />
<PackageReference Include="Microsoft.Build.Locator"        Version="1.7.8"  />
<PackageReference Include="System.CommandLine"             Version="2.0.0-beta4.22272.1" />
<PackageReference Include="System.Text.Json"               Version="8.0.5"  />
```

---

## 2. Part 1 — Confidence Model

### 2.1 Types

```csharp
// Model/ConfidenceTier.cs
namespace Dsr.Ieg.Model;

public enum ConfidenceTier { HIGH, MEDIUM, LOW, NONE }
```

```csharp
// Model/MappingEvidence.cs
using System.Collections.Generic;

namespace Dsr.Ieg.Model;

public sealed class MappingEvidence
{
    public required string SourceFile { get; init; }
    public required string TestFile   { get; init; }
    public required double Score      { get; init; }     // clamped [0,1]
    public required ConfidenceTier Tier { get; init; }
    public required IReadOnlyList<string> Signals { get; init; }
}
```

### 2.2 Deterministic Scorer

```csharp
// Mapping/ConfidenceModel.cs
using Dsr.Ieg.Model;

namespace Dsr.Ieg.Mapping;

public static class ConfidenceModel
{
    // Fixed weights — do not tune per-repo. Changes to these are a release event.
    public const double W_DirectCall       = 0.5;  // E5
    public const double W_TransitiveCall   = 0.3;  // E5b
    public const double W_NamespaceProx    = 0.1;
    public const double W_ProjectLinkage   = 0.1;
    public const double W_NameSimilarity   = 0.1;

    public const double T_High   = 0.75;
    public const double T_Medium = 0.50;
    public const double T_Low    = 0.25;

    public static (double score, ConfidenceTier tier) Score(SignalSet s)
    {
        double raw =
            (s.HasDirectCall     ? W_DirectCall     : 0) +
            (s.HasTransitiveCall ? W_TransitiveCall : 0) +
            (s.HasNamespaceProx  ? W_NamespaceProx  : 0) +
            (s.HasProjectLinkage ? W_ProjectLinkage : 0) +
            (s.HasNameSimilarity ? W_NameSimilarity : 0);

        double clamped = raw < 0 ? 0 : raw > 1 ? 1 : raw;

        ConfidenceTier tier =
            clamped >= T_High   ? ConfidenceTier.HIGH   :
            clamped >= T_Medium ? ConfidenceTier.MEDIUM :
            clamped >= T_Low    ? ConfidenceTier.LOW    :
                                  ConfidenceTier.NONE;

        return (clamped, tier);
    }
}

public readonly record struct SignalSet(
    bool HasDirectCall,
    bool HasTransitiveCall,
    bool HasNamespaceProx,
    bool HasProjectLinkage,
    bool HasNameSimilarity);
```

**Invariant:** scorer is pure. Given the same `SignalSet` it always returns
the same `(score, tier)`. No IO, no RNG, no time.

---

## 3. Part 2 — DI-Aware Mapping (CRITICAL, fixes F-7)

### 3.1 Detection Targets

`DiGraphBuilder` walks every compilation and records, for each statement of
shape `services.AddXxx<TService, TImpl>()` or factory overload:

| Registration form                                                 | Edge added              |
|-------------------------------------------------------------------|-------------------------|
| `services.AddTransient<IFoo, Foo>()`                              | `IFoo → Foo`            |
| `services.AddScoped<IFoo, Foo>()`                                 | `IFoo → Foo`            |
| `services.AddSingleton<IFoo, Foo>()`                              | `IFoo → Foo`            |
| `services.AddSingleton<IFoo>(sp => new Foo(sp.Get<IBar>()))`      | `IFoo → Foo`            |
| `services.AddSingleton<IFoo>(new Foo())`                          | `IFoo → Foo`            |
| `services.AddTransient(typeof(IFoo<>), typeof(Foo<>))`            | `IFoo<T> → Foo<T>`      |
| Extension method `AddDsrCaching(this IServiceCollection s)` body  | Recurse into body       |

Implementation uses **semantic symbols**, never identifier text:

```csharp
// Analysis/DiGraphBuilder.cs (core loop, abbreviated)
private void VisitInvocation(InvocationExpressionSyntax inv, SemanticModel sm)
{
    var sym = sm.GetSymbolInfo(inv).Symbol as IMethodSymbol;
    if (sym is null) return;
    if (!IsServiceCollectionRegistration(sym)) return;

    // Generic: services.AddTransient<IFoo, Foo>()
    if (sym.IsGenericMethod && sym.TypeArguments.Length == 2)
    {
        var service = sym.TypeArguments[0];
        var impl    = sym.TypeArguments[1];
        _graph.AddEdge(service, impl, EdgeKind.DiRegistration);
        return;
    }

    // Non-generic: AddTransient(typeof(IFoo), typeof(Foo))
    if (sym.Parameters.Length >= 2 &&
        TryReadTypeOf(inv.ArgumentList.Arguments[0], sm, out var svcSym) &&
        TryReadTypeOf(inv.ArgumentList.Arguments[1], sm, out var implSym))
    {
        _graph.AddEdge(svcSym, implSym, EdgeKind.DiRegistration);
        return;
    }

    // Factory overload: AddSingleton<IFoo>(sp => new Foo(...))
    if (sym.IsGenericMethod && sym.TypeArguments.Length == 1)
    {
        var service = sym.TypeArguments[0];
        foreach (var creation in inv.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
        {
            if (sm.GetSymbolInfo(creation).Symbol is IMethodSymbol ctor)
                _graph.AddEdge(service, ctor.ContainingType, EdgeKind.DiFactory);
        }
    }
}
```

`IsServiceCollectionRegistration` checks
`sym.ContainingType.ToDisplayString() == "Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions"`
or that it is an extension method whose receiver type implements
`Microsoft.Extensions.DependencyInjection.IServiceCollection`.

### 3.2 Reachability

```
Test T references IFoo in a ctor or a call
   → edge E5b  (transitive) from T to every impl reachable via DI edges
```

BFS over `{DiRegistration, DiFactory, DirectCall, CtorInjection}` up to
depth `GuardOptions.MaxGraphDepth` (default 6). If the target symbol is
reached, the signal `HasTransitiveCall` is set for that `(Test, Source)`
pair.

### 3.3 Degradation, not Failure

If graph build throws (e.g. partial compilation, generic resolution failure):

1. Log `ieg.digraph.partial` with the assembly name and error.
2. Drop the DI signal for affected types only.
3. Continue with remaining signals — confidence degrades, no crash.

Failure mode F-7 is resolved: DI-indirect tests score `0.3 + 0.1 (ns) = 0.4`
MEDIUM rather than `NO_MAPPING_FOUND`.

### 3.4 Partial Classes & Generics

- **Partial classes**: `INamedTypeSymbol.DeclaringSyntaxReferences` returns
  all parts; the reverse index records every file.
- **Constructed generics**: reduce to `OriginalDefinition` before graph
  lookup so `Repository<Order>` and `Repository<Customer>` collapse to the
  same node.
- **Constructor injection**: read `ctor.Parameters` and walk their types.

---

## 4. Part 3 — Fixes Applied vs F-1..F-7

| Id  | Fix                                                                                                                 | Location                                          |
|-----|---------------------------------------------------------------------------------------------------------------------|---------------------------------------------------|
| F-1 | Only fail on `Failure` whose `Message` is not in the benign allow-list (`NU1701`, `NU1603`, `MSB3277`)              | `WorkspaceLoader.FilterDiagnostics`               |
| F-2 | All name comparisons use `StringComparer.OrdinalIgnoreCase` via `NameNormalizer.ProjectKey`                         | `NameNormalizer`, callers                         |
| F-3 | Mapping result is a discriminated union `MappingFailureKind`: `NO_TEST_PROJECT`, `NO_MAPPING_FOUND`, `AMBIGUOUS`    | `Model/MappingFailureKind.cs`, `TestMapperV2`     |
| F-4 | `.Result` / `.Wait()` detection via `IPropertySymbol`/`IMethodSymbol` whose `ContainingType` is `System.Threading.Tasks.Task` | `SyncOverAsyncDetector`                  |
| F-5 | Enumerate `[Fact]`, `[Theory]`, `[InlineData]`, `[MemberData]`, `[ClassData]`, MSTest `[DataRow]`, NUnit `[TestCase]`. Count asserts via `InvocationExpression` whose symbol is in the assertion allow-list (`FluentAssertions.*.Should*`, `Xunit.Assert.*`, `NUnit.Framework.Assert.*`) | `TestDiscovery`, `AssertionValidator` |
| F-6 | Name similarity uses `INamedTypeSymbol.Name` + namespace, normalized by Levenshtein-on-symbol, NOT string replace of `Tests`/`Test`/`IntegrationTest` suffixes | `NameNormalizer.SymbolRoot`, `NameSimilaritySignal` |
| F-7 | See §3 — DI-aware transitive edges supply E5b                                                                       | `DiGraphBuilder`, `TransitiveCallSignal`          |

### 4.1 F-1 Concrete Code

```csharp
// Analysis/WorkspaceLoader.cs
private static readonly string[] BenignCodes = { "NU1701", "NU1603", "MSB3277" };

public static async Task<Solution> LoadAsync(string path, CancellationToken ct)
{
    MSBuildLocator.RegisterDefaults();
    using var ws = MSBuildWorkspace.Create();
    ws.WorkspaceFailed += (_, e) =>
    {
        if (e.Diagnostic.Kind == WorkspaceDiagnosticKind.Failure &&
            !BenignCodes.Any(c => e.Diagnostic.Message.Contains(c, StringComparison.Ordinal)))
        {
            throw new IegWorkspaceException(e.Diagnostic.Message);
        }
    };
    return await ws.OpenSolutionAsync(path, cancellationToken: ct);
}
```

### 4.2 F-4 Concrete Code

```csharp
// Analysis/SyncOverAsyncDetector.cs
public static bool IsSyncOverAsync(ExpressionSyntax expr, SemanticModel sm)
{
    var symbol = sm.GetSymbolInfo(expr).Symbol;
    return symbol switch
    {
        IPropertySymbol p when p.Name == "Result" && IsTask(p.ContainingType) => true,
        IMethodSymbol   m when m.Name is "Wait" or "GetAwaiter" && IsTask(m.ContainingType) => true,
        _ => false
    };

    static bool IsTask(INamedTypeSymbol t)
        => t.ToDisplayString() is "System.Threading.Tasks.Task"
                                or "System.Threading.Tasks.Task<TResult>";
}
```

### 4.3 F-5 Concrete Code

```csharp
// Analysis/TestDiscovery.cs
private static readonly HashSet<string> TestAttrs = new(StringComparer.Ordinal)
{
    "Xunit.FactAttribute",
    "Xunit.TheoryAttribute",
    "NUnit.Framework.TestAttribute",
    "NUnit.Framework.TestCaseAttribute",
    "Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute",
    "Microsoft.VisualStudio.TestTools.UnitTesting.DataTestMethodAttribute",
};

public bool IsTestMethod(IMethodSymbol m) =>
    m.GetAttributes().Any(a =>
        a.AttributeClass is { } ac &&
        TestAttrs.Contains(ac.ToDisplayString()));
```

```csharp
// Analysis/AssertionValidator.cs
private static readonly string[] AssertPrefixes =
{
    "Xunit.Assert.",
    "NUnit.Framework.Assert.",
    "Microsoft.VisualStudio.TestTools.UnitTesting.Assert.",
    "FluentAssertions."                       // Should(), Should().Be(), etc.
};

public bool HasAssertion(IMethodSymbol testMethod, SemanticModel sm)
{
    foreach (var r in testMethod.DeclaringSyntaxReferences)
    {
        var body = r.GetSyntax();
        foreach (var inv in body.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (sm.GetSymbolInfo(inv).Symbol is IMethodSymbol s)
            {
                var full = s.ContainingType.ToDisplayString() + ".";
                if (AssertPrefixes.Any(p => full.StartsWith(p, StringComparison.Ordinal)))
                    return true;
            }
        }
    }
    return false;
}
```

---

## 5. Part 4 — ExecutionGuardV2

### 5.1 Types

```csharp
// Model/ChangeSet.cs
public sealed class ChangeSet
{
    public required IReadOnlyList<string> AddedOrModified { get; init; }
    public required IReadOnlyList<string> Deleted         { get; init; }
}

// Config/GuardOptions.cs
public sealed class GuardOptions
{
    public string  SolutionPath        { get; init; } = "";
    public bool    StrictMode          { get; init; } = false;      // LOW → FAIL if true
    public int     MaxGraphDepth       { get; init; } = 6;
    public int     DotnetTestTimeoutSec{ get; init; } = 1800;
    public string? TestFilterTemplate  { get; init; } = null;        // default: FullyQualifiedName~{Name}
    public bool    FailOnAmbiguous     { get; init; } = false;
    public string  ReportPath          { get; init; } = "ieg-report.json";
}

// Model/GuardResult.cs
public enum GuardStatus { PASS, WARN, FAIL }

public sealed class GuardResult
{
    public required GuardStatus Status { get; init; }
    public required string Summary     { get; init; }
    public required IReadOnlyList<MappingEvidence> Details { get; init; }
    public required IReadOnlyList<MappingFailure> Failures { get; init; }
    public required TestRunSummary?   TestRun    { get; init; }
}

public sealed record MappingFailure(string SourceFile, MappingFailureKind Kind, string Detail);
public enum MappingFailureKind { NO_TEST_PROJECT, NO_MAPPING_FOUND, AMBIGUOUS_MAPPING }
```

### 5.2 Orchestration

```csharp
// Execution/ExecutionGuardV2.cs
public sealed class ExecutionGuardV2
{
    public async Task<GuardResult> EvaluateAsync(
        ChangeSet changeSet, GuardOptions options, CancellationToken ct)
    {
        var solution = await WorkspaceLoader.LoadAsync(options.SolutionPath, ct);
        var smCache  = new SemanticModelCache(solution);

        var diGraph  = await DiGraphBuilder.BuildAsync(solution, smCache, ct);
        var mapper   = new TestMapperV2(solution, smCache, diGraph);

        var evidences = new List<MappingEvidence>();
        var failures  = new List<MappingFailure>();

        foreach (var src in changeSet.AddedOrModified.Where(IsCSharp))
        {
            var result = await mapper.MapAsync(src, options, ct);
            evidences.AddRange(result.Evidence);
            failures.AddRange(result.Failures);
        }

        // Decision before running tests (fail-fast on NONE)
        var pre = VerdictAggregator.Preflight(evidences, failures, options);
        if (pre.Status == GuardStatus.FAIL)
            return pre with { TestRun = null };

        // Run only mapped tests
        var filter = BuildTestFilter(evidences);
        var testRun = await DotnetTestRunner.RunAsync(options, filter, ct);

        return VerdictAggregator.Finalize(evidences, failures, testRun, options);
    }

    private static bool IsCSharp(string p) =>
        p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
}
```

---

## 6. Part 5 — Decision Logic

```csharp
// Execution/VerdictAggregator.cs
public static class VerdictAggregator
{
    public static GuardResult Preflight(
        IReadOnlyList<MappingEvidence> evidences,
        IReadOnlyList<MappingFailure>  failures,
        GuardOptions options)
    {
        // NO_TEST_PROJECT & NO_MAPPING_FOUND always fail.
        // AMBIGUOUS only fails if configured.
        var hardFail = failures.Any(f =>
            f.Kind != MappingFailureKind.AMBIGUOUS_MAPPING ||
            options.FailOnAmbiguous);

        if (hardFail)
            return Fail("One or more sources have no traceable tests.", evidences, failures);

        // NONE tier is treated as FAIL per spec (confidence == NONE).
        if (evidences.Any(e => e.Tier == ConfidenceTier.NONE))
            return Fail("Some mappings scored below LOW threshold.", evidences, failures);

        return new GuardResult
        {
            Status   = GuardStatus.PASS,
            Summary  = "Preflight OK.",
            Details  = evidences,
            Failures = failures,
            TestRun  = null
        };
    }

    public static GuardResult Finalize(
        IReadOnlyList<MappingEvidence> evidences,
        IReadOnlyList<MappingFailure>  failures,
        TestRunSummary testRun,
        GuardOptions options)
    {
        if (testRun.Failed > 0)
            return Fail($"{testRun.Failed} test(s) failed.", evidences, failures, testRun);

        var hasLow = evidences.Any(e => e.Tier == ConfidenceTier.LOW);
        if (hasLow)
        {
            return options.StrictMode
                ? Fail("Strict mode: LOW-confidence mappings present.", evidences, failures, testRun)
                : new GuardResult
                {
                    Status   = GuardStatus.WARN,
                    Summary  = "LOW-confidence mappings present.",
                    Details  = evidences,
                    Failures = failures,
                    TestRun  = testRun
                };
        }

        return new GuardResult
        {
            Status   = GuardStatus.PASS,
            Summary  = "All mappings at MEDIUM+ and tests passed.",
            Details  = evidences,
            Failures = failures,
            TestRun  = testRun
        };
    }

    private static GuardResult Fail(string msg, IReadOnlyList<MappingEvidence> ev,
        IReadOnlyList<MappingFailure> fs, TestRunSummary? tr = null) =>
        new() { Status = GuardStatus.FAIL, Summary = msg, Details = ev, Failures = fs, TestRun = tr };
}
```

Rules in prose (matches spec Part 5):

```
IF any source has confidence == NONE        → FAIL
ELSE IF LOW exists AND strictMode           → FAIL
ELSE IF LOW exists                          → WARN
ELSE IF tests fail                          → FAIL
ELSE                                        → PASS
```

---

## 7. Part 6 — Output Format

```csharp
// Io/JsonReportWriter.cs
public static async Task WriteAsync(GuardResult r, string path, CancellationToken ct)
{
    var dto = new
    {
        status = r.Status.ToString().ToLowerInvariant() switch
        {
            "pass" => "PASS", "warn" => "WARN", _ => "FAIL"
        },
        summary = r.Summary,
        details = r.Details.GroupBy(d => d.SourceFile).Select(g => new
        {
            source     = g.Key,
            tests      = g.Select(d => d.TestFile).Distinct().ToArray(),
            confidence = Math.Round(g.Max(d => d.Score), 4),
            tier       = g.OrderByDescending(d => d.Score).First().Tier.ToString(),
            signals    = g.SelectMany(d => d.Signals).Distinct().ToArray()
        }),
        failures = r.Failures,
        testRun  = r.TestRun
    };

    var opts = new JsonSerializerOptions { WriteIndented = true };
    await File.WriteAllTextAsync(path, JsonSerializer.Serialize(dto, opts), ct);
}
```

Example:

```json
{
  "status": "WARN",
  "summary": "LOW-confidence mappings present.",
  "details": [
    {
      "source": "src/Dsr.Architecture.Application/Behaviors/IdempotencyBehavior.cs",
      "tests":  ["tests/…/IdempotencyBehaviorTests.cs"],
      "confidence": 0.6,
      "tier": "MEDIUM",
      "signals": ["E5b", "namespace", "project"]
    }
  ]
}
```

---

## 8. Part 7 — Performance

Target: **500 changed files, < 30 s** on an M-series Mac, cold solution load.

Techniques:

1. **SemanticModelCache** — `ConcurrentDictionary<DocumentId, SemanticModel>`.
   Obtained via `doc.GetSemanticModelAsync()` and reused across every signal
   for that document. DiGraphBuilder, SymbolIndex, TestDiscovery all share.
2. **DI graph built once per run.** Not per source file.
3. **Reverse SymbolIndex built once** — `symbol full name → document ids`.
   Makes per-file signal evaluation O(1) hash hits instead of O(files) scans.
4. **Parallel per-source evaluation** — `Parallel.ForEachAsync` over
   `changeSet.AddedOrModified` with `DegreeOfParallelism =
   Environment.ProcessorCount`. Roslyn compilations are thread-safe for read.
5. **Short-circuit strong signals** — if `DirectCallSignal` is true and tier
   already HIGH, remaining signals are still evaluated (so the report shows
   them) but the mapper does not recompute expensive BFS.
6. **Bounded BFS** — `GuardOptions.MaxGraphDepth` default 6 prevents
   pathological service graphs from blowing the budget.

---

## 9. Part 8 — CI Integration (GitHub Actions)

`.github/workflows/ieg.yml`:

```yaml
name: IEG
on:
  pull_request:
    branches: [ main ]

jobs:
  guard:
    runs-on: ubuntu-latest
    timeout-minutes: 30
    steps:
      - uses: actions/checkout@v4
        with:
          fetch-depth: 0

      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '8.0.x'

      - name: Compute changeset
        id: diff
        run: |
          git diff --name-status origin/${{ github.base_ref }}...HEAD \
            | awk '$1 ~ /^(A|M|R)/ {print $NF}' > changeset.txt
          echo "count=$(wc -l < changeset.txt)" >> "$GITHUB_OUTPUT"

      - name: Build IEG
        run: dotnet build tools/Dsr.Ieg/Dsr.Ieg.csproj -c Release

      - name: Run IEG
        id: ieg
        continue-on-error: true
        run: |
          dotnet tools/Dsr.Ieg/bin/Release/net8.0/Dsr.Ieg.dll guard \
            --solution Dsr.Architecture.sln \
            --changeset changeset.txt \
            --report ieg-report.json \
            --strict false

      - name: Upload report
        if: always()
        uses: actions/upload-artifact@v4
        with:
          name: ieg-report
          path: ieg-report.json

      - name: Parse verdict
        run: |
          STATUS=$(jq -r .status ieg-report.json)
          echo "IEG status: $STATUS"
          case "$STATUS" in
            PASS) exit 0 ;;
            WARN) echo "::warning::IEG reported WARN" ; exit 0 ;;
            FAIL) echo "::error::IEG reported FAIL"   ; exit 1 ;;
          esac
```

Exit code contract:

| IEG status | Process exit | Job result |
|------------|--------------|------------|
| PASS       | 0            | ✅         |
| WARN       | 0            | ⚠️ (annotation only) |
| FAIL       | 2            | ❌         |

---

## 10. Edge-Case Validation Results

Each scenario is a fixture under `tools/Dsr.Ieg/test-fixtures/` with an
expected JSON snapshot.

| #  | Scenario                                                     | Expected signals        | Score | Tier    | Verdict |
|----|--------------------------------------------------------------|-------------------------|-------|---------|---------|
| 1  | Test directly calls `Foo.Bar()`                              | E5 + ns + proj + name   | 0.8   | HIGH    | PASS    |
| 2  | Test resolves `IFoo`, DI-mapped to `Foo`                     | E5b + ns + proj         | 0.5   | MEDIUM  | PASS    |
| 3  | Changed source has zero referencing tests anywhere           | —                       | 0.0   | NONE    | FAIL    |
| 4  | Test exists, imports type but has no `Assert`/`Should`       | name + ns               | 0.2   | NONE/LOW| FAIL/WARN*|
| 5  | `[Theory]` + `[InlineData]` calling `Bar(int)`               | E5 + ns + proj + name   | 0.8   | HIGH    | PASS    |
| 6  | Partial class split across 3 files, one changed              | E5b via partial         | 0.6   | MEDIUM  | PASS    |
| 7  | Generic `Repository<T>` DI-registered as open generic        | E5b + ns                | 0.4   | LOW     | WARN    |
| 8  | Factory lambda `sp => new Foo()` registration                | E5b                     | 0.3   | LOW     | WARN    |
| 9  | `task.ResultCode` usage (F-4 regression)                     | not flagged             | —     | —       | PASS    |
| 10 | Project name cased differently on disk vs csproj (F-2)       | matched                 | as #1 | HIGH    | PASS    |

\* #4: if assertion count is zero → `AMBIGUOUS_MAPPING` failure recorded
separately, score remains LOW (surfaces in both `details` and `failures`).

---

## 11. Failure-Mode Fix Matrix (summary)

| Id  | v1 behavior                                        | v2 behavior                                                             |
|-----|----------------------------------------------------|-------------------------------------------------------------------------|
| F-1 | Any `Failure` diagnostic crashes tool              | Allow-list of benign `NU####`/`MSB####` codes; only true failures throw |
| F-2 | `Foo.Tests` ≠ `foo.tests` → missed                 | `NameNormalizer.ProjectKey` = OrdinalIgnoreCase canonical form         |
| F-3 | Single "no mapping" bucket                         | Discriminated `NO_TEST_PROJECT` / `NO_MAPPING_FOUND` / `AMBIGUOUS_MAPPING` |
| F-4 | Text search for `.Result`                          | Semantic `IPropertySymbol`/`IMethodSymbol` against `Task`/`Task<T>`    |
| F-5 | Only `[Fact]` with `Assert.*`                      | All xUnit/NUnit/MSTest data attributes + FluentAssertions              |
| F-6 | `Replace("Tests","")` chain                        | Symbol-rooted similarity on `INamedTypeSymbol` + namespace             |
| F-7 | DI-indirect tests → `NO_MAPPING_FOUND`             | `DiGraphBuilder` + BFS + `TransitiveCallSignal`                        |

---

## 12. CLI Surface

```
ieg guard
  --solution <path>          required
  --changeset <file>         newline-delimited, or - for stdin
  --report <path>            default: ieg-report.json
  --strict                   default: false (LOW → WARN; with flag LOW → FAIL)
  --fail-on-ambiguous        default: false
  --max-graph-depth <n>      default: 6
  --test-timeout-sec <n>     default: 1800
```

Exit codes: `0` PASS/WARN · `1` bad arguments · `2` FAIL · `3` internal error.

---

## 13. Implementation Checklist (execution order)

1. Scaffold `tools/Dsr.Ieg` project (§1.1 references).
2. `WorkspaceLoader` with F-1 diagnostic filter + integration test against
   this solution.
3. `SemanticModelCache`, `NameNormalizer` (F-2, F-6).
4. `TestDiscovery` + `AssertionValidator` (F-5).
5. `SyncOverAsyncDetector` (F-4).
6. `DiGraphBuilder` (F-7) with fixtures for each DI registration form.
7. `ConfidenceModel` + `SignalSet` + each signal class.
8. `TestMapperV2` orchestration + `MappingFailureKind` (F-3).
9. `DotnetTestRunner` with `--filter` assembly-per-project.
10. `VerdictAggregator` + `ExecutionGuardV2`.
11. `JsonReportWriter`, `Program.cs` CLI.
12. Snapshot tests for the 10 edge-case fixtures (§10).
13. `.github/workflows/ieg.yml` (§9).

Each step produces a standalone commit with its own tests. No step depends
on a later step.

---

## 14. Non-Goals (explicit)

- No LLM, embedding, or network call at any point in the runtime path.
- No incremental graph persistence in v2 (can be added in v3).
- No IDE integration — this is a CLI + CI tool only.
- Not part of `Dsr.Architecture.*` public surface. Versioned independently.
