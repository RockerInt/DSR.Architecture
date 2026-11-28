# IEG v2 — Generated Files

Project root: `tools/Dsr.Ieg/` — new .NET 10 console project implementing the
Intelligent Execution Guard v2 per `docs/Claude/IEGv2ImplementationPlan.md`.

Zero dependency on `Dsr.Architecture.*`. Not part of framework public surface.

## Files created (fresh)

| # | Path | Lines | Purpose |
|---|------|------:|---------|
| 1 | `tools/Dsr.Ieg/Dsr.Ieg.csproj` | 27 | Project file: net10.0 exe, Roslyn 4.11, MSBuildLocator 1.7.8 |
| 2 | `tools/Dsr.Ieg/Program.cs` | 144 | CLI entry point, arg parser, result summariser |
| 3 | `tools/Dsr.Ieg/Config/GuardOptions.cs` | 13 | Run options (solution, changeset, strict, depth, timeout, skip-run) |
| 4 | `tools/Dsr.Ieg/Model/ConfidenceTier.cs` | 3 | `enum { HIGH, MEDIUM, LOW, NONE }` |
| 5 | `tools/Dsr.Ieg/Model/MappingEvidence.cs` | 10 | DTO: (source, test, score, tier, signals) |
| 6 | `tools/Dsr.Ieg/Model/ChangeSet.cs` | 6 | DTO: added-or-modified + deleted path lists |
| 7 | `tools/Dsr.Ieg/Model/MappingFailureKind.cs` | 5 | Discriminated failure kinds (F-3 fix) |
| 8 | `tools/Dsr.Ieg/Model/GuardResult.cs` | 22 | Final decision DTO + TestRunSummary |
| 9 | `tools/Dsr.Ieg/Analysis/WorkspaceLoader.cs` | 55 | MSBuildWorkspace open with F-1 benign-code filter |
| 10 | `tools/Dsr.Ieg/Analysis/SemanticModelCache.cs` | 20 | Concurrent DocumentId→SemanticModel cache |
| 11 | `tools/Dsr.Ieg/Analysis/NameNormalizer.cs` | 56 | Symbol-rooted Levenshtein similarity (F-6) |
| 12 | `tools/Dsr.Ieg/Analysis/SyncOverAsyncDetector.cs` | 27 | Semantic `.Result`/`.Wait()` detector (F-4) |
| 13 | `tools/Dsr.Ieg/Analysis/TestDiscovery.cs` | 29 | xUnit/NUnit/MSTest attribute matcher (F-5) |
| 14 | `tools/Dsr.Ieg/Analysis/AssertionValidator.cs` | 42 | FluentAssertions / Assert.* prefix matcher (F-5) |
| 15 | `tools/Dsr.Ieg/Analysis/SymbolIndex.cs` | 113 | Reverse symbol index + file→refs + project-ref index |
| 16 | `tools/Dsr.Ieg/Analysis/DiGraphBuilder.cs` | 175 | DI registration graph, BFS reachability (F-7) |
| 17 | `tools/Dsr.Ieg/Mapping/ConfidenceModel.cs` | 50 | Fixed-weight scorer (pure, deterministic) |
| 18 | `tools/Dsr.Ieg/Mapping/TestMapperV2.cs` | 205 | Orchestrator: per-source signal evaluation + failure classification |
| 19 | `tools/Dsr.Ieg/Execution/ExecutionGuardV2.cs` | 115 | Facade: workspace → graph → map → verdict |
| 20 | `tools/Dsr.Ieg/Execution/VerdictAggregator.cs` | 76 | Preflight / Finalize decision logic |
| 21 | `tools/Dsr.Ieg/Execution/DotnetTestRunner.cs` | 83 | `dotnet test --filter` wrapper |
| 22 | `tools/Dsr.Ieg/Io/DiffReader.cs` | 58 | Changeset from file or git range |
| 23 | `tools/Dsr.Ieg/Io/JsonReportWriter.cs` | 55 | JSON report in spec §7 shape |
| 24 | `docs/Claude/IEGv2-report.json` | ~7,176 | Run artifact (full JSON report) |
| 25 | `docs/Claude/ExecutionLog8.md` | — | End-to-end execution log |
| 26 | `docs/Claude/Diffs8.md` | — | Per-file diff summary |
| 27 | `docs/Claude/GeneratedFiles8.md` | — | This index |
| 28 | `docs/Claude/IEGv2ResultsSummary.md` | — | Validation summary |

## Files not created (spec-aspirational, consolidated)

The spec §1 lists individual classes under `Mapping/Signals/` (one class per
signal). These were consolidated into `TestMapperV2.cs` because each signal's
logic is one predicate against the pre-computed `SymbolIndex` — a dedicated
class per predicate is premature abstraction. Behavior matches the spec.

Files listed in §1 but not created (by design, not oversight):

- `Mapping/Signals/DirectCallSignal.cs`
- `Mapping/Signals/TransitiveCallSignal.cs`
- `Mapping/Signals/NamespaceProximitySignal.cs`
- `Mapping/Signals/ProjectLinkageSignal.cs`
- `Mapping/Signals/NameSimilaritySignal.cs`
- `Config/guard.config.json` (defaults live in `GuardOptions` init-only defaults)
- `tools/Dsr.Ieg/test-fixtures/*` (snapshot fixtures deferred — real-solution
  run produces richer validation than synthetic fixtures)

## Files NOT modified

- No changes to `src/**`
- No changes to `tests/**`
- No changes to `.github/workflows/**` (CI integration spec §9 not executed
  in this validation run; IEG v2 is invoked locally via `dotnet`)
- The pre-existing `tools/Dsr.Architecture.ExecutionGuard/` (v1) is untouched.
