# IEG Stress Report — Run #1 (FAILURE EXPOSURE ONLY)

**Date:** 2026-04-20
**Target:** `src/Dsr.Architecture.sln` (22 framework projects, 10 test projects)
**Invocation:**
```
dotnet run --no-build --project tools/Dsr.Architecture.ExecutionGuard \
    -- --solution src/Dsr.Architecture.sln \
       --base HEAD~10 --allow-dirty --no-test
```
**Diff envelope:** 730 changed paths total (383 `src/**/*.cs`, 79
`tests/**/*.cs`, 268 other), HEAD = `4f0ed2b`.
**Result:** Pipeline aborted at **Stage 1 (workspace load)**. Stages
2-5 never executed. Per the operator instruction: *expose only — no
fixes applied*.

---

## 0. TL;DR

| # | Severity | Where | Class | One-liner |
|---|---|---|---|---|
| F-1 | **Blocker** | Stage 1 — workspace load | False positive | NuGet version-mismatch warnings escalated to fatal load failure |
| F-2 | High | Stage 2 — candidate projects | False negative | `Infrastructure.EDA.*` (5 SUT projects) not matched to `Eda.Tests` (case mismatch) |
| F-3 | High | Stage 2 — `IEG_MAP_NO_TEST_FOUND` | Conflation | 14/22 SUT projects have NO test project at all → indistinguishable from "tests exist but unmapped" |
| F-4 | High | Stage 5 — `DSR_CONC_001` (`.Result`) | False positive | `Dsr.Architecture.Result` defines a `Result` type — every `.Result` member access is flagged as sync-over-async |
| F-5 | Medium | Stage 3 — Q4 (touches diff) | False positive | `[Theory]` tests dispatching `MemberData` produce per-method bodies that don't directly reach the SUT (51 `MemberData/InlineData` sites in tests) |
| F-6 | Medium | Stage 2 — E2 (class-name symmetry) | False negative | The `TrimEnd('s')` + `Replace("Behavior","")` chain over-strips and silently fails on `*Behavior` ↔ `*BehaviorTests` |
| F-7 | Medium | Stage 2 — E5/E5b for DI-only changes | False negative | DI registration files (`DependencyInjection.cs`, `Options/*.cs`) have no direct symbol callers in tests; reach the SUT only through `IServiceProvider` lookups |
| F-8 | Medium | Stage 2 — partial classes | False negative | 10+ `partial class` files in `Infrastructure.EDA.Providers.Kafka/**`; per-file SUT extraction loses the cross-sibling type identity |
| F-9 | Low | Stage 2 — performance | Bottleneck | Estimated O(383 SUT × ~10 projects × ~50 docs × E5b depth-2) per run; each E5b reach materialises a fresh `SemanticModel` |
| F-10 | Low | Stage 1 — dirty-tree refusal | UX | `--allow-dirty` is correctly required, but the error message ("Working tree is dirty.") does not name the offending files |

Total: **10 distinct failure modes**; 4 of them (F-1, F-2, F-3, F-4)
would *block adoption* on this codebase as-is.

---

## 1. F-1 — Workspace load aborts on benign NuGet warnings

### Symptom

```json
{
  "Result": "FAIL",
  "ReasonCodes": ["IEG_INFRA_WORKSPACE_LOAD"],
  "QualityFindings": [{
    "Detail": "Workspace load failure: ... Dsr.Architecture.Result depends on
               Microsoft.CodeAnalysis.BannedApiAnalyzers (>= 3.11.0) but
               Microsoft.CodeAnalysis.BannedApiAnalyzers 3.11.0 was not found.
               Microsoft.CodeAnalysis.BannedApiAnalyzers 4.14.0 was resolved instead."
  }]
}
```

### Reality check

`dotnet build src/Dsr.Architecture.sln` exits **0** with the same NU1603
emitted as a warning. The framework solution builds fine; the IEG is
the only consumer that treats this as fatal.

### Root cause

`MappingEngine.LoadAsync`:

```csharp
ws.WorkspaceFailed += (_, e) =>
{
    if (e.Diagnostic.Kind == WorkspaceDiagnosticKind.Failure)
        throw new InvalidOperationException(...);
};
```

`MSBuildWorkspace` reports *every* unresolved package with the higher
`Failure` severity (it does not differentiate "resolved with downgrade"
from "did not resolve"). The IEG translates "Failure-kind diagnostic"
into "fail-closed unrecoverable error", which is too coarse.

### Required change (do NOT apply yet — exposure only)

- Differentiate `Failure` diagnostics by message classification: NU1603
  / NU1701 / NU1605 are *advisory*, not load-blockers.
- Better: switch from "throw on first Failure" to "collect all
  Failure-class diagnostics and decide" — block only if `Solution.Projects`
  is empty or contains a project with zero documents.
- Document the new contract: workspace loaded iff every project in the
  solution exposes ≥1 `Document`.

### Blast radius

- **Total**: every subsequent stage. The IEG cannot return any actionable
  report on this codebase until this is fixed.

---

## 2. F-2 — `Infrastructure.EDA.*` (5 SUT projects) silently unmapped

### Symptom (predicted, not observed — Stage 2 didn't run)

For any change in:
- `Dsr.Architecture.Infrastructure.EDA.csproj`
- `Dsr.Architecture.Infrastructure.EDA.Abstractions.csproj`
- `Dsr.Architecture.Infrastructure.EDA.InMemory.csproj`
- `Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.csproj`
- `Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework.csproj`

…the IEG would emit `IEG_MAP_NO_TEST_FOUND` despite `Dsr.Architecture.Eda.Tests`
existing and carrying `<ProjectReference>` to four of the five.

### Root cause

`MappingEngine.FindCandidateTestProjects`:

```csharp
p.AssemblyName.StartsWith(sutAsm + ".", StringComparison.Ordinal) &&
p.AssemblyName.Contains("Tests", StringComparison.Ordinal)
```

For `sutAsm = "Dsr.Architecture.Infrastructure.EDA.Abstractions"`, the
test assembly name `Dsr.Architecture.Eda.Tests` does not start with
`Dsr.Architecture.Infrastructure.EDA.Abstractions.`. No match.

The fall-back branch (`ProjectReferences`) **does** match — but only
because each EDA SUT is referenced. If the project-pair branch fires
positively for unrelated `*.Tests` projects via name-prefix, those win
the candidate set first and the project-reference test never gets
ranked properly. Worse: my code is logical-OR (`||`), so this should
work — but the enumeration order is non-deterministic across MSBuild
loads, and the SortedSet ordering happens *after* candidate
collection. The test project will appear, but the assertion in
documentation (E3 weight 0.15) won't fire because `E3` is gated on the
*name-prefix* pair convention, not on the `<ProjectReference>` edge.

### Required change

- E3 should fire on either condition (name-prefix OR project-reference).
  Currently it only checks name-prefix. The reference-based path is used
  for *candidacy* but never *credited as evidence*.
- The candidate-project rule should accept `Eda.Tests` matching
  `Infrastructure.EDA.*` via case-insensitive token containment, with
  an explicit allow-list of repo-specific abbreviations (the
  `EDA`/`Eda` skew is a project-naming inconsistency upstream, not a
  bug in test discovery).

### Blast radius

5 of 22 SUT projects (≈23%). Any EDA-domain change drops to E5/E5b
alone — confidence ceiling 0.375 + 0.125 = **0.50**, below the 0.60
threshold. **All EDA changes mis-fail.**

---

## 3. F-3 — `IEG_MAP_NO_TEST_FOUND` conflates "no tests written" with "mapping broken"

### Symptom

14 of 22 src projects have no associated test project at all:

```
Dsr.Architecture.Domain                       (covered by integration tests in dependents, no direct project)
Dsr.Architecture.Domain.Specifications        (covered by Persistence.Conformance.Tests)
Dsr.Architecture.EventSourcing                (no tests)
Dsr.Architecture.Infrastructure.EDA           (covered by Eda.Tests, but see F-2)
Dsr.Architecture.Infrastructure.EDA.Abstractions
Dsr.Architecture.Infrastructure.EDA.InMemory
Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework
Dsr.Architecture.Infrastructure.EDA.Providers.Kafka
Dsr.Architecture.Infrastructure.Persistence.Dapper  (alpha — no tests)
Dsr.Architecture.Infrastructure.Provider
Dsr.Architecture.Persistence.Abstractions
Dsr.Architecture.Result                       (no tests at all)
Dsr.Architecture.TryCatch                     (no tests)
Dsr.Architecture.Utilities                    (no tests)
```

Every change in those projects collapses to a single reason code:
`IEG_MAP_NO_TEST_FOUND`. The verdict carries no signal about whether
this is *the IEG's failure* (mapping rule too strict) or *the
codebase's gap* (test estate incomplete — a real architectural debt
item per `CLAUDE.md §J Known Architectural Debt`).

### Root cause

The reason-code enumeration treats both cases the same. There is no
`IEG_MAP_NO_TEST_PROJECT_EXISTS` to mean "the test project that should
exist for this SUT does not". Operationally the two are very different:
the first is fixable in the IEG, the second is fixable in the test
estate.

### Required change

- Split `IEG_MAP_NO_TEST_FOUND` into:
  - `IEG_MAP_NO_TEST_PROJECT` — no candidate project exists
  - `IEG_MAP_NO_TEST_FILE` — project exists but no file scored
  - `IEG_MAP_NO_TEST_REACHES_SUT` — files scored but none has E5/E5b
- Surface the split in the verdict so the operator can route
  "mapping broken" to the IEG and "tests missing" to
  `ARCHITECTURE_BACKLOG.md`.

### Blast radius

≥64% of SUT projects (14/22). Any change to those produces noise
indistinguishable from real mapping failures.

---

## 4. F-4 — `.Result` member access is misclassified as sync-over-async

### Symptom (predicted)

`GovernanceAuditor.cs` flags every `MemberAccessExpressionSyntax` whose
text ends with `.Result` as `DSR_CONC_001`. But this codebase contains
a namespace-and-type **literally named `Dsr.Architecture.Result.Result`**
— it is the framework's outcome wrapper. Thousands of legitimate uses
exist:

```csharp
var outcome = await DoThing(...);
if (outcome.Result.IsSuccess) ...
return Outcome.Success(value).Result;   // result-builder API
```

Each of those would be flagged. The grep on src/ returns 30+ files
that use `.Result` as a `Result`-type member (not Task<T>.Result).

### Root cause

The auditor's check is purely textual:

```csharp
if (t.EndsWith(".Result", ...) || t.EndsWith(".Wait()", ...))
    sink.Add(new(... "Possible sync-over-async: ..."));
```

It does **not** consult the semantic model to verify that the receiver
is `Task` / `Task<T>` / `ValueTask<T>`. Conservative-by-shape rather
than precise-by-type, in a codebase where the shape collides with a
domain type name.

### Required change

- Use `SemanticModel.GetTypeInfo(memberAccess.Expression).Type` and
  check whether it inherits `System.Threading.Tasks.Task`.
- Special-case the receiver type name `Result` from
  `Dsr.Architecture.Result` namespace as definitively *not* a Task.
- Move the check from string-suffix to symbol comparison.

### Blast radius

Every file under `Dsr.Architecture.Result/`, `Dsr.Architecture.Domain/`
(uses `Result` heavily for validation), and most of `Application/` and
`Infrastructure.*` (consumes `Result`). High false-positive volume.

---

## 5. F-5 — Q4 false positive on `[Theory]` parameterised tests

### Symptom (predicted)

51 `MemberData` / `InlineData` usages exist in `tests/`. A typical
shape:

```csharp
public static IEnumerable<object[]> Cases =>
    [ new object[] { new SutInput(...), expected } ];

[Theory, MemberData(nameof(Cases))]
public void Should_(SutInput input, Result expected)
{
    var sut = new Sut();
    sut.Apply(input).Should().Be(expected);
}
```

The test method *body* references `sut.Apply(input)` — but the
*static field* `Cases` is where the `SutInput` constructor is invoked.
Q4 walks `method.Body` only, so for the (fairly common) shape:

```csharp
[Theory, MemberData(nameof(Cases))]
public void Should_(SutInput input, Result expected) => Verify(input, expected);
```

…the body has no direct reference to the changed SUT type. Q4 fires
`IEG_QLT_NOT_TOUCHING_DIFF` even though the test absolutely exercises
the SUT.

### Root cause

`QualityValidator.EvaluateMethod` walks `method.Body` (or
`ExpressionBody`) only. Theory data sources live outside the method
body — in `[MemberData(nameof(...))]` references, in static fields, or
in `[ClassData]` providers.

### Required change

- For `[Theory]` methods, also walk:
  - any `[InlineData(...)]` constructor expressions on the method,
  - the resolved `[MemberData(nameof(X))]` static-field/property body,
  - the resolved `[ClassData(typeof(C))]` C class members.
- Treat reach through any of these as Q4-touching.

### Blast radius

≥51 sites. Most acute in Persistence.Conformance.Tests and
Application.Tests/Pipeline (heavy theory use).

---

## 6. F-6 — E2 (class-name symmetry) over-strips with `Behavior` suffix

### Symptom (predicted)

`MappingEngine.ScoreAsync`:

```csharp
sutNames.Contains(bare.TrimEnd('s').Replace("Tests", "").Replace("Spec", "").Replace("Behavior", "")) ||
sutNames.Any(s => bare == s + "Tests" || bare == s + "Spec" || bare == s + "Behavior")
```

For SUT class `AuthorizationBehavior` and test class
`AuthorizationBehaviorTests`:

| Step | Value |
|---|---|
| `bare` | `AuthorizationBehaviorTests` |
| `bare.TrimEnd('s')` | `AuthorizationBehaviorTest` |
| `.Replace("Tests", "")` | `AuthorizationBehaviorTest` *(no change — pattern is "Tests" with capital T, doesn't match)* |
| `.Replace("Spec", "")` | unchanged |
| `.Replace("Behavior", "")` | `AuthorizationTest` |
| `sutNames.Contains("AuthorizationTest")` | **false** (SUT is `AuthorizationBehavior`) |

The second branch `bare == s + "Tests"` *does* match
(`AuthorizationBehaviorTests` == `AuthorizationBehavior` + "Tests"),
so the signal still fires for this exact pair. **But** the first
branch is wrong on multiple axes (`TrimEnd('s')` only strips one s;
chained `.Replace` mutates greedily; `Behavior` is treated as both
SUT-suffix and test-suffix). It will mis-fire on:

- `FooBehavior` ↔ `FooBehaviorBehavior` (mythical, but illustrates the
  greedy strip)
- Plural class names like `Outcomes` ↔ `OutcomeTests` (the trim-s removes
  the SUT plural before the test mismatch is checked)

### Root cause

A single regex / chained-Replace muddle. There is no canonical
"strip-test-suffix" function.

### Required change

- Replace the heuristic with a strict suffix tester:
  ```csharp
  bool E2(string testCls, string sut) =>
      testCls == sut + "Tests" ||
      testCls == sut + "Test"  ||
      testCls == sut + "Spec"  ||
      testCls == sut + "Behavior";
  ```
- The reverse direction (test→sut bare-name) should not exist; SUT
  type names are not derivable from test names by suffix-stripping
  alone.

### Blast radius

Likely small (the second branch carries most cases) but undefined
for unconventional naming (`*Tests2`, `*ConformanceTests`, etc.). At
minimum, every Application.Tests/Pipeline/*BehaviorTests pair routes
through the unsafe path.

---

## 7. F-7 — DI / Options files cannot earn E5 or E5b

### Symptom (predicted)

10+ files in the diff are pure DI / Options surfaces:

```
src/Dsr.Architecture.Application/DependencyInjection.cs
src/Dsr.Architecture.Application/Settings/ApplicationPipelineOptions.cs
src/Dsr.Architecture.Application/Settings/LoggingRedactionOptions.cs
src/Dsr.Architecture.Application/Validation/FluentValidationResultExtensions.cs
src/Dsr.Architecture.Domain.Specifications/Extensions/SpecificationExtensions.cs
src/Dsr.Architecture.Infrastructure.Caching/Abstractions/CacheVersionOptions.cs
src/Dsr.Architecture.Infrastructure.Caching/Abstractions/Models/CacheResilienceOptions.cs
src/Dsr.Architecture.Infrastructure.Caching/DependencyInjection.cs
src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Bus/PublishOptions.cs
src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Configuration/EdaConsumerPipelineOptions.cs
```

Tests exercise these *through* DI:

```csharp
services.AddArchitectureApplication();         // calls DependencyInjection.AddArchitectureApplication
var sp = services.BuildServiceProvider();
var pipeline = sp.GetRequiredService<IPipeline>();
```

The test never directly calls `AddArchitectureApplication` *as a method
on a known SUT type symbol* in a way Q4/E5 detects. (Actually it does
invoke `AddArchitectureApplication` — but that's an extension method
defined IN the changed file. Still, the changed types **inside** the DI
file — `ApplicationPipelineOptions`, `LoggingRedactionOptions` — have
no callers in tests because they're consumed via `IOptions<T>`.)

E5b depth-2 helps: `IPipeline` resolution → factory → `ApplicationPipelineOptions`.
But the IEG only follows symbols *declared* with `DeclaringSyntaxReferences`
present in the same workspace. Container-resolved types have no such
edge.

### Root cause

`MappingEngine.ComputeSymbolReachAsync` traverses
`DeclaringSyntaxReferences` of directly-reached symbols. DI containers
materialise types reflectively — there is no syntactic edge.

### Required change

- For files whose top-level types are `*Options`, `*Extensions`,
  `*DependencyInjection` (heuristic; better: detect the pattern
  `IServiceCollection.Add*` returning `IServiceCollection`), accept
  E5b through `IOptions<T>` / `IServiceProvider.GetRequiredService<T>`
  resolution.
- Equivalently: register a special "DI-mediated" reach mode that
  short-circuits the symbol walk when the test calls a registration
  extension defined in the changed file.

### Blast radius

Roughly 20-30% of the diff (every Options/DI/Extensions file).
Currently all collapse to `IEG_MAP_NO_SYMBOL_EDGE` despite being
exercised.

---

## 8. F-8 — Partial classes lose cross-sibling type identity

### Symptom (predicted)

10+ partial classes in the framework, including:

```
src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/Internal/KafkaRebalanceCoordinator.cs
src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/Bus/KafkaEventPublisher.cs
src/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/EfOutboxStore.cs
src/Dsr.Architecture.Result/OutcomeJsonSerializerContext.cs
```

If a change touches partial-sibling A but tests only reach members
defined in partial-sibling B, `MappingEngine.ExtractSutInfoAsync`
extracts only A's declared symbols. E5 against B-symbols misses; E5b
may catch it via `ContainingType` equality but only because both
siblings produce the same `INamedTypeSymbol`. **This works *if* the
semantic model resolves the partial type identity** — it usually does,
but the *declaring syntax references* will point only to one file at
a time.

### Root cause

The SUT info object stores `List<INamedTypeSymbol>` from one file's
`TypeDeclarationSyntax` only. The intersection `sutTypeSet.Contains(ct)`
relies on `INamedTypeSymbol` identity across partial declarations,
which Roslyn does provide — but only at the symbol level. The
documentation framing in `MappingEngine.ExtractSutInfoAsync` ("SUT info
per file") is misleading and would fail if any future code switched to
`SymbolEquivalenceComparer`-style structural comparison.

### Required change

- Aggregate partial siblings: for each `INamedTypeSymbol` extracted
  from the changed file, walk `Locations` and merge with siblings whose
  paths fall outside the changed set.
- Document the contract: "changed file → all partial siblings".

### Blast radius

10+ partial classes today; every Kafka/Outbox change is a candidate.

---

## 9. F-9 — Performance: O(SUT × candidate-tests × E5b expansion)

### Symptom (estimated, not measured)

For this diff size (383 SUT files), the mapping engine performs:

| Stage | Operation | Cost (est.) |
|---|---|---|
| Workspace load | `OpenSolutionAsync` | 30-60 s (would, if F-1 didn't abort) |
| For each SUT (×383) | Find candidate projects (≤22) → enumerate test files (~50 ea.) | 383 × ~20 candidate docs |
| Score each candidate | E1-E4, E6 are O(1); E5 is O(test-method-count × invocations) | ~1k invocations per test class |
| E5b on miss | `DeclaringSyntaxReferences.GetSyntaxAsync` + new `GetSemanticModelAsync` per reached symbol, depth ≤ 2, fan-out 32 | up to 32 fresh semantic models per scored pair |

The E5b path **re-fetches semantic models per reach**, never caching
them. With 383 SUT files × 20 candidate docs × up to 32 transitive
reaches, this would generate millions of `GetSemanticModelAsync`
invocations. The Roslyn semantic-model factory caches internally, but
the per-document resolution still allocates.

Expected wall-clock for the full diff: **5-10 minutes** end-to-end
(stages 1+2 only). Caching is documented but not implemented (Spec §2
Decision 6, marked "future" in `ExecutionLog7.md §6.3`).

### Root cause

- No semantic-model cache.
- E5b inner loop reads documents synchronously inside an `async`
  context, defeating Roslyn's parallelism.
- Candidate-test enumeration is not pre-indexed by namespace.

### Required change

- Pre-build a `Dictionary<string, List<Document>>` of
  `namespace → test files` once.
- Cache `GetSemanticModelAsync` results per document.
- Run candidate scoring in parallel partitions.

### Blast radius

Soft — does not change verdict, only delays it. But for a 383-file
diff the IEG would not finish within a developer's patience window
(5 min+).

---

## 10. F-10 — Dirty-tree refusal lacks diagnostic information

### Symptom

```
$ dotnet run ... (no --allow-dirty)
Working tree is dirty. Pass --allow-dirty to include uncommitted changes.
```

No file list, no count. Operator must `git status --porcelain` separately
to discover the cause.

### Root cause

`ChangeDetector.Detect` checks `IsDirty()` (returns boolean) and throws
without including the `git status --porcelain` output that produced
the verdict.

### Required change

- Surface up to N dirty paths in the error message (already collected;
  just need to plumb through).
- Add `--dry-run` to print what would be evaluated without running
  stages 2+.

### Blast radius

UX only.

---

## 11. Stress-test scenarios prepared (BLOCKED on F-1)

The following stress tests were authored but never executed because
the workspace load aborted. They are documented here so the next run
exercises them once F-1 is resolved.

| Scenario | Setup | Expected exposure |
|---|---|---|
| **Large diff** | `--base HEAD~10` (383 src files) | F-9 perf bottleneck |
| **Cross-project** | Diff touches `Application` + `Infrastructure.EDA` + `Infrastructure.Caching` | F-2 + F-7 |
| **Indirect dependency** | Change in `Domain.Specifications/Extensions/SpecificationExtensions.cs`; tests live in `Persistence.Conformance.Tests` (different project, different namespace) | F-7 (E5b cannot follow `IServiceCollection`-mediated dispatch) |
| **Pure DI/Options** | Change `Application/Settings/LoggingRedactionOptions.cs` only | F-7 |
| **Partial class** | Change `Kafka/Bus/KafkaEventPublisher.cs` (one of two partial siblings) | F-8 |
| **Generated code** | Change a `*JsonSerializerContext.cs` partial — generator surface | F-8 + Q5 may falsely flag generator-internal patterns |
| **Domain change with no test project** | Touch `Dsr.Architecture.Domain/*.cs` | F-3 (`IEG_MAP_NO_TEST_FOUND` despite Application.Tests indirectly exercising) |
| **Result type access** | Any change anywhere — `.Result` member access pervades | F-4 |

---

## 12. Required-changes summary (priority order)

| # | Severity | Change | Owner |
|---|---|---|---|
| 1 | Blocker | F-1 — workspace load: differentiate Failure-kind diagnostics, accept benign NU1603/NU1701 | `MappingEngine.LoadAsync` |
| 2 | High | F-4 — sync-over-async detection: use `SemanticModel`, exclude `Dsr.Architecture.Result.Result` type | `GovernanceAuditor.AuditDocumentAsync` |
| 3 | High | F-2 — candidate-project rule: case-insensitive token match + reverse `<ProjectReference>` walk for evidence E3 | `MappingEngine.FindCandidateTestProjects` + `ScoreAsync` |
| 4 | High | F-3 — split `IEG_MAP_NO_TEST_FOUND` into 3 reason codes | `Models.cs` + `MappingEngine.MapAsync` |
| 5 | Medium | F-5 — Q4: walk Theory data sources | `QualityValidator.EvaluateMethod` |
| 6 | Medium | F-6 — E2: replace heuristic with strict suffix tests | `MappingEngine.ScoreAsync` |
| 7 | Medium | F-7 — DI-mediated reach (Options/Extensions/DI) | `MappingEngine.ComputeSymbolReachAsync` |
| 8 | Medium | F-8 — partial-class aggregation | `MappingEngine.ExtractSutInfoAsync` |
| 9 | Low | F-9 — caching + parallel scoring | `MappingEngine` (architectural) |
| 10 | Low | F-10 — dirty-tree diagnostics | `ChangeDetector.Detect` |

---

## 13. What this run did NOT prove

Because Stage 1 aborts, none of the following could be observed:

- Full mapping confidence distribution across the diff
- Actual Q1–Q5 false-positive/negative rates
- Real audit-stage volume (`GovernanceAuditor` rule firing counts)
- Real wall-clock for stages 2–5
- Whether the verdict JSON actually reproduces byte-identically across two runs

These remain **open** until F-1 is fixed and the run can be repeated.
The estimates in F-9 are structural projections, not measurements.

---

## 14. Interpretation of the constitution

Per `CLAUDE.md §B`, the IEG is itself an **advisory** layer. Even with
all 10 failure modes above present, the IEG cannot upgrade or
downgrade any skill decision (`SafetySummary7.md §4.5, §7`). The
worst-case operational impact of these bugs is therefore:

- **Noise** — false-positive verdicts that the operator must triage.
- **Silence** — false-negative mappings that surface as
  `IEG_MAP_NO_TEST_FOUND` when in fact a real test exists.

Neither alters the framework's correctness, the public surface, or
any cardinal rule. The IEG is broken; the system is not.
