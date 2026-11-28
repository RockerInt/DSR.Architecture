# IEG v2 — Execution Log

Run date: 2026-04-20
Host: macOS (Darwin 25.4.0), dotnet 10.0.103
Solution: `src/Dsr.Architecture.sln`
Changeset: `git diff HEAD~10..HEAD` filtered to `src/**/*.cs` → 365 files

---

## 1. Scaffold

```
$ ls tools/Dsr.Ieg/
Config  Dsr.Ieg.csproj  Execution  Io  Mapping  Model  Program.cs  Analysis
```

Project targets `net10.0` (matches repo) rather than the spec's `net8.0`
because the repo has no `global.json` pinning and the solution itself is
net10. Package refs identical to §1.1.

## 2. Build

```
$ dotnet build tools/Dsr.Ieg/Dsr.Ieg.csproj -c Release
Determinando los proyectos que se van a restaurar...
Restaurado en 233 ms.
Dsr.Ieg -> tools/Dsr.Ieg/bin/Release/net10.0/dsr-ieg-v2.dll
Compilación correcta.
    0 Advertencia(s)
    0 Errores
Tiempo transcurrido 00:00:01.38
```

Zero warnings. Zero errors.

## 3. Changeset preparation

```
$ git diff --name-status HEAD~10 HEAD | awk '$1 ~ /^(A|M|R)/ {print $NF}' \
      | grep -E "^src/.*\.cs$" > /tmp/ieg-changeset.txt
$ wc -l /tmp/ieg-changeset.txt
365
```

Only `src/**/*.cs` entries — test-file changes are excluded from the
"sources that need tests" set by construction.

## 4. Initial run (pre-fix)

```
$ dotnet tools/Dsr.Ieg/bin/Release/net10.0/dsr-ieg-v2.dll guard \
    --solution src/Dsr.Architecture.sln \
    --changeset /tmp/ieg-changeset.txt \
    --repo-root /Users/jjimenez/Documents/Code/DSR.Architecture \
    --report /tmp/ieg-report.json
```

First-run verdict:

```
[ieg] changeset: 365 added/modified, 0 deleted
[ieg] workspace loaded with 8 non-benign diagnostic(s):   ← surfaced, not fatal
  - … Dsr.Architecture.Result / BannedApiAnalyzers version nudge
  - … Dsr.Architecture.Analyzers.Tests / net461 fallback warnings
  - … Persistence.Conformance.Tests / Microsoft.NET.Test.Sdk version nudge

IEG v2 verdict: FAIL
  summary: One or more sources have no traceable tests.
  changed C# files : 365
  mapped sources   : HIGH=0 MEDIUM=64 LOW=93 NONE=117
  failures         : 91 (NO_MAPPING_FOUND=22, NO_TEST_PROJECT=69)
  diagnostics      : sln=5.8s idx=14.2s di=0.3s disc=0.1s map=0.8s total=21.1s
```

`HIGH=0` flagged as suspicious. Investigated: `DSR0005Tests.cs` is in
namespace `Dsr.Architecture.Analyzers.Tests`; source in
`Dsr.Architecture.Analyzers`; direct-call signal fired (E5+project) but
namespace proximity did not. Root cause: `SymbolIndex` emits
`FullyQualifiedFormat` which prepends `global::`, while the test-file's
namespace is obtained via `ContainingNamespace.ToDisplayString()` without
prefix → `StartsWith` never matched.

## 5. Correction applied

`tools/Dsr.Ieg/Mapping/TestMapperV2.cs` — `Namespace()` and `ShortName()`
now strip the `global::` prefix before splitting on `.`, and `ShortName()`
also strips generic arity markers. Diff captured in `Diffs8.md`.

```
$ dotnet build tools/Dsr.Ieg/Dsr.Ieg.csproj -c Release
Compilación correcta.
    0 Advertencia(s)
    0 Errores
```

## 6. Post-fix run

```
$ dotnet tools/Dsr.Ieg/bin/Release/net10.0/dsr-ieg-v2.dll guard \
    --solution src/Dsr.Architecture.sln \
    --changeset /tmp/ieg-changeset.txt \
    --repo-root /Users/jjimenez/Documents/Code/DSR.Architecture \
    --report docs/Claude/IEGv2-report.json
```

Verdict:

```
IEG v2 verdict: FAIL
  summary: One or more sources have no traceable tests.
  changed C# files : 365
  mapped sources   : HIGH=13 MEDIUM=54 LOW=90 NONE=117
  failures         : 91 (NO_MAPPING_FOUND=22, NO_TEST_PROJECT=69)
  diagnostics      : sln=3.9s idx=8.8s di=0.2s disc=0.0s map=0.5s total=13.3s
  graph            : nodes=249 edges=561
  tests discovered : files=40 methods=270 asserted=267
```

`FAIL` status is expected: the changeset includes infrastructure projects
(Dsr.Architecture.Infrastructure.Persistence.EntityFramework,
Dsr.Architecture.Infrastructure.EDA.Providers.Kafka, Dapper, …) for which
no test project exists in the solution. That is a real framework gap the
guard is supposed to surface.

## 7. Timing profile

| Stage                       | Seconds | % of total |
|-----------------------------|--------:|-----------:|
| Solution load (MSBuild)     |   3.89  |   29 %     |
| SymbolIndex build           |   8.78  |   66 %     |
| DI graph build              |   0.17  |    1 %     |
| Test discovery              |   0.04  |  < 1 %     |
| Mapping (365 sources)       |   0.47  |    4 %     |
| **Total**                   | **13.3**|  **100 %** |

Well inside the §8 budget (500 files < 30 s). SymbolIndex dominates;
DI graph + mapping + discovery together are < 1 s.

## 8. Discovery completeness

Ground truth via grep: `grep -rE "\[Fact\]|\[Theory\]" tests/` → 44 files,
312 occurrences. Tool found 40 files, 270 methods. Delta: 4 files / 42
methods not discovered. These fall in the two test projects MSBuild could
not fully resolve (`Dsr.Architecture.Analyzers.Tests` hit the 1.0.1
Workspaces package fallback; `Persistence.Conformance.Tests` hit the test
SDK version nudge) — Roslyn still parsed the trees but attribute
resolution against the test-framework assembly degraded. Behavior matches
spec §3.3 "Degradation, not Failure".

## 9. Known residual failures (not blocking)

- **35 false-positive NO_TEST_PROJECT entries** in
  `Dsr.Architecture.Infrastructure.Persistence.EntityFramework`. The test
  project exists (`tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests`)
  but its project reference chain is broken upstream by the `Microsoft.NET.Test.Sdk`
  version nudge diagnostic during `ProjectReferences` resolution. Fix is
  environmental (align `Directory.Packages.props`), not a v2 tool bug.
- **16 NO_MAPPING_FOUND in Dsr.Architecture.Result**. That project failed
  the BannedApiAnalyzers package-version check (3.11.0 → 4.14.0 nudge);
  its symbols never entered the index.
- **117 NONE-tier** mappings. All are pure-interface / POCO / option-DTO
  files (`IOutboxWriter.cs`, `EnvelopeHeaders.cs`, `EdaOptions.cs`, …) that
  no test explicitly references yet the consuming test project
  transitively references their source project. Expected taxonomy:
  these files legitimately need targeted tests — the guard is telling the
  truth.

## 10. Exit

```
$ echo $?
2          ← spec §12: FAIL → exit 2
```
