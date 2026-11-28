# IEG v2 — Per-File Diffs

All changes are **adds** to a new tree under `tools/Dsr.Ieg/` plus four docs
in `docs/Claude/`. No existing framework file was modified.

Full source of each new file is in the repository; this document records
the single **in-place edit** applied during validation (the `global::`
normalization fix).

---

## 1. Edit — `tools/Dsr.Ieg/Mapping/TestMapperV2.cs`

Applied after the initial run surfaced `HIGH=0`. Root cause: symbol FQNs
from `SymbolDisplayFormat.FullyQualifiedFormat` are prefixed with
`global::`, but `INamespaceSymbol.ToDisplayString()` is not — so namespace
proximity and name similarity signals never fired across that boundary.

### 1.a — `Namespace(string)`

```diff
 private static string Namespace(string fqn)
 {
+    // Strip leading "global::" introduced by FullyQualifiedFormat
+    if (fqn.StartsWith("global::", StringComparison.Ordinal))
+        fqn = fqn.Substring(8);
     var idx = fqn.LastIndexOf('.');
     return idx >= 0 ? fqn[..idx] : "";
 }
```

### 1.b — `ShortName(string)`

```diff
 private static string ShortName(string fqn)
 {
+    if (fqn.StartsWith("global::", StringComparison.Ordinal))
+        fqn = fqn.Substring(8);
+    // strip generic markers
+    var gen = fqn.IndexOf('<');
+    if (gen > 0) fqn = fqn.Substring(0, gen);
     var idx = fqn.LastIndexOf('.');
     return idx >= 0 ? fqn[(idx + 1)..] : fqn;
 }
```

**Effect on metrics** (same changeset, same solution):

| Metric      | Pre-fix | Post-fix | Δ        |
|-------------|--------:|---------:|---------:|
| HIGH        |    0    |   13     | +13      |
| MEDIUM      |   64    |   54     | -10      |
| LOW         |   93    |   90     |  -3      |
| NONE        |  117    |  117     |   0      |
| Failures    |   91    |   91     |   0      |
| Total time  | 21.1 s  | 13.3 s   | -7.8 s * |

\* Total time also dropped because the second run benefited from MSBuild
NuGet restore caching; the tool cost profile is unchanged (SymbolIndex
dominates at ~66 %).

---

## 2. New files (complete additions)

These files are **net-new** — there is no "diff" in the before/after
sense. They are summarised in `GeneratedFiles8.md` and their full source
lives in:

```
tools/Dsr.Ieg/
  Dsr.Ieg.csproj
  Program.cs
  Config/GuardOptions.cs
  Model/ConfidenceTier.cs
  Model/MappingEvidence.cs
  Model/ChangeSet.cs
  Model/MappingFailureKind.cs
  Model/GuardResult.cs
  Analysis/WorkspaceLoader.cs
  Analysis/SemanticModelCache.cs
  Analysis/NameNormalizer.cs
  Analysis/SyncOverAsyncDetector.cs
  Analysis/TestDiscovery.cs
  Analysis/AssertionValidator.cs
  Analysis/SymbolIndex.cs
  Analysis/DiGraphBuilder.cs
  Mapping/ConfidenceModel.cs
  Mapping/TestMapperV2.cs
  Execution/ExecutionGuardV2.cs
  Execution/VerdictAggregator.cs
  Execution/DotnetTestRunner.cs
  Io/DiffReader.cs
  Io/JsonReportWriter.cs

docs/Claude/
  IEGv2-report.json          ← run artifact
  ExecutionLog8.md           ← this run's log
  Diffs8.md                  ← this file
  GeneratedFiles8.md
  IEGv2ResultsSummary.md
```

## 3. Files NOT touched

- `src/**` — zero changes
- `tests/**` — zero changes
- `.github/workflows/**` — zero changes (CI wiring deferred)
- `tools/Dsr.Architecture.ExecutionGuard/` (v1) — left in place untouched
- `CLAUDE.md`, `ARCHITECTURE_BACKLOG.md`, `DEPRECATIONS.md` — zero changes
- `src/Directory.Build.props` — zero changes (tool lives under `tools/`
  and does not inherit framework warnings-as-errors)
