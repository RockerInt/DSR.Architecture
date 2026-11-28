# Quality Governance System (QGS) — Implementation-Ready Design

**Owner:** Principal Architect on duty
**Depends on:** `tools/Dsr.Ieg` (IEG v2), read-only consumer of `IEGv2-report.json`
**Status:** Implementation-ready. No placeholders.

QGS sits on top of IEG v2 and converts its analysis output into **baseline-aware governance**: regression detection, PR scoring, intelligent CI gating, evolution dashboards, and debt prioritization. IEG v2 is not modified.

---

## A. Architecture

### A.1 Component Map

```
                 ┌──────────────────────────────┐
                 │         IEG v2               │
                 │  (tools/Dsr.Ieg, read-only)  │
                 │   → IEGv2-report.json        │
                 └──────────────┬───────────────┘
                                │ JSON contract
                                ▼
 ┌──────────────────────────────────────────────────────────┐
 │                        Dsr.Qgs                           │
 │                                                          │
 │  Core ──────────────────────────────────────────────     │
 │  ├─ IegReportReader       (parses IEGv2-report.json)     │
 │  ├─ BaselineStore         (JSON on disk, git-tracked)    │
 │  ├─ SuppressionRegistry   (known false positives)        │
 │  ├─ TierUpgrader          (LOW → MEDIUM heuristics)      │
 │  └─ Clock                 (DateTimeOffset abstraction)   │
 │                                                          │
 │  Diff ──────────────────────────────────────────────     │
 │  ├─ GitDiffProvider       (`git diff --name-only`)       │
 │  └─ PrScoringEngine       (weighted score + risk)        │
 │                                                          │
 │  Gate ──────────────────────────────────────────────     │
 │  ├─ RegressionDetector    (baseline vs current)          │
 │  ├─ GateEvaluator         (STRICT / NON-STRICT)          │
 │  └─ ExitCodeMapper        (0/1/2 for CI)                 │
 │                                                          │
 │  Trend ─────────────────────────────────────────────     │
 │  ├─ TrendStore            (append-only JSONL)            │
 │  ├─ DashboardBuilder      (JSON + Markdown)              │
 │  └─ HotspotAnalyzer                                      │
 │                                                          │
 │  Debt ──────────────────────────────────────────────     │
 │  ├─ CentralityScorer      (DI fan-in/out)                │
 │  ├─ ChurnScorer           (git log, 90d window)          │
 │  ├─ CriticalityScorer     (layer/project map)            │
 │  └─ DebtPrioritizer       (ranked Top-N)                 │
 │                                                          │
 │  Cli ───────────────────────────────────────────────     │
 │  └─ System.CommandLine entrypoint                        │
 └──────────────────────────────────────────────────────────┘
                                │
                                ▼
                    ┌─────────────────────────┐
                    │  .qgs/                  │
                    │   baseline.json         │
                    │   trend.jsonl           │
                    │   suppressions.json     │
                    │   reports/ (PR, dash)   │
                    └─────────────────────────┘
```

### A.2 Responsibilities

| Component           | Responsibility                                                                     |
|---------------------|------------------------------------------------------------------------------------|
| IegReportReader     | Strongly-typed load of `IEGv2-report.json`. No mutation.                           |
| BaselineStore       | Atomic read/write of `.qgs/baseline.json` with schema version.                     |
| SuppressionRegistry | Classify failures as `Environmental` / `Genuine`. Sourced from `suppressions.json`.|
| TierUpgrader        | Applies LOW → MEDIUM promotion rules (see F.4).                                    |
| GitDiffProvider     | Returns the set of `*.cs` files changed vs a base ref.                             |
| PrScoringEngine     | Weighted per-file score, aggregate, risk classification (SAFE/WARN/BLOCK).         |
| RegressionDetector  | Produces a diff doc between baseline and current (new NONE, downgrades, new fails).|
| GateEvaluator       | Applies STRICT/NON-STRICT rules → `GateDecision`.                                  |
| TrendStore          | Append-only JSONL, one record per CI run.                                          |
| DashboardBuilder    | Emits `dashboard.json` + `dashboard.md` from TrendStore.                           |
| HotspotAnalyzer     | Top-N untested modules per project.                                                |
| DebtPrioritizer     | Composite score: criticality × centrality × churn × tier-weight.                   |

### A.3 Boundary with IEG v2

* QGS **consumes** `IEGv2-report.json` only. No reference from Qgs → Ieg project.
* IEG v2 is invoked as a CLI subprocess by QGS when the report is missing (`--run-ieg`).
* Nothing in IEG v2 is modified. The report schema is the contract.

---

## B. Code Structure (C#)

### B.1 Solution Layout

```
tools/
├── Dsr.Ieg/                         (unchanged)
└── Dsr.Qgs/
    ├── Dsr.Qgs.csproj
    ├── Program.cs
    ├── Core/
    │   ├── IegReportReader.cs
    │   ├── IegReport.cs              (DTOs mirroring JSON)
    │   ├── BaselineStore.cs
    │   ├── Baseline.cs
    │   ├── SuppressionRegistry.cs
    │   ├── Suppression.cs
    │   ├── TierUpgrader.cs
    │   └── IClock.cs
    ├── Diff/
    │   ├── GitDiffProvider.cs
    │   └── PrScoringEngine.cs
    ├── Gate/
    │   ├── RegressionDetector.cs
    │   ├── GateEvaluator.cs
    │   ├── GateDecision.cs
    │   └── ExitCodeMapper.cs
    ├── Trend/
    │   ├── TrendStore.cs
    │   ├── TrendRecord.cs
    │   ├── DashboardBuilder.cs
    │   └── HotspotAnalyzer.cs
    ├── Debt/
    │   ├── CentralityScorer.cs
    │   ├── ChurnScorer.cs
    │   ├── CriticalityScorer.cs
    │   └── DebtPrioritizer.cs
    └── Cli/
        ├── QgsRootCommand.cs
        ├── BaselineCommands.cs
        ├── PrCommand.cs
        ├── GateCommand.cs
        ├── DashboardCommand.cs
        └── DebtCommand.cs

tests/
└── Dsr.Qgs.Tests/
    ├── Dsr.Qgs.Tests.csproj
    ├── Core/         BaselineStoreTests, SuppressionRegistryTests, TierUpgraderTests
    ├── Diff/         PrScoringEngineTests
    ├── Gate/         RegressionDetectorTests, GateEvaluatorTests
    ├── Trend/        DashboardBuilderTests
    └── Debt/         DebtPrioritizerTests
```

### B.2 Key Interfaces

```csharp
namespace Dsr.Qgs.Core;

public interface IClock { DateTimeOffset UtcNow { get; } }

public interface IIegReportReader
{
    Task<IegReport> ReadAsync(string path, CancellationToken ct);
}

public interface IBaselineStore
{
    Task<Baseline?> LoadAsync(string repoRoot, CancellationToken ct);
    Task SaveAsync(string repoRoot, Baseline baseline, CancellationToken ct);
}

public interface ISuppressionRegistry
{
    SuppressionVerdict Classify(IegFailure failure);
}

public interface ITierUpgrader
{
    IegFile Upgrade(IegFile file, TierUpgradeContext ctx);
}
```

```csharp
namespace Dsr.Qgs.Gate;

public interface IRegressionDetector
{
    RegressionReport Detect(Baseline baseline, IegReport current, ISuppressionRegistry s);
}

public interface IGateEvaluator
{
    GateDecision Evaluate(RegressionReport regressions, GateMode mode, IegReport current);
}
```

```csharp
namespace Dsr.Qgs.Diff;

public interface IGitDiffProvider
{
    Task<IReadOnlyList<string>> ChangedCSharpFilesAsync(string baseRef, string headRef, CancellationToken ct);
}

public interface IPrScoringEngine
{
    PrReport Score(IReadOnlyList<string> changedFiles, IegReport current, Baseline? baseline);
}
```

```csharp
namespace Dsr.Qgs.Debt;

public interface IDebtPrioritizer
{
    IReadOnlyList<DebtItem> Rank(IegReport current, DebtSignals signals, int topN);
}
```

### B.3 Core DTOs

```csharp
namespace Dsr.Qgs.Core;

public sealed record IegReport(
    string Status,
    string Summary,
    IReadOnlyList<IegFile> Files,
    IReadOnlyList<IegFailure> Failures,
    IegDiagnostics Diagnostics,
    string Sha,
    DateTimeOffset GeneratedAt);

public sealed record IegFile(
    string Source,
    IReadOnlyList<string> Tests,
    double Confidence,
    string Tier,              // HIGH | MEDIUM | LOW | NONE
    IReadOnlyList<string> Signals);

public sealed record IegFailure(
    string Source,
    string Kind,              // NO_TEST_PROJECT | NO_MAPPING_FOUND | AMBIGUOUS_MAPPING
    string Detail);

public sealed record IegDiagnostics(
    int ProjectCount,
    int DocumentCount,
    int DiGraphNodes,
    int DiGraphEdges,
    int TestFileCount);
```

```csharp
namespace Dsr.Qgs.Core;

public sealed record Baseline(
    int SchemaVersion,           // 1
    string Sha,                  // git HEAD when baseline was taken
    DateTimeOffset CapturedAt,
    IReadOnlyDictionary<string, string> TierByFile,   // source → HIGH/MEDIUM/LOW/NONE
    IReadOnlyDictionary<string, double> ConfidenceByFile,
    IReadOnlyList<IegFailure> SuppressedFailures,
    IReadOnlyList<IegFailure> GenuineFailures,
    IegCounts Counts);

public sealed record IegCounts(int High, int Medium, int Low, int None, int Failures);
```

```csharp
namespace Dsr.Qgs.Gate;

public sealed record RegressionReport(
    IReadOnlyList<string> NewNone,
    IReadOnlyList<TierDowngrade> Downgrades,
    IReadOnlyList<IegFailure> NewGenuineFailures,
    IReadOnlyList<IegFailure> NewEnvironmentalFailures);

public sealed record TierDowngrade(string Source, string From, string To);

public enum GateMode { Strict, NonStrict }

public enum GateOutcome { Pass, Warn, Fail }

public sealed record GateDecision(
    GateOutcome Outcome,
    GateMode Mode,
    IReadOnlyList<string> Reasons,
    RegressionReport Regressions);
```

```csharp
namespace Dsr.Qgs.Diff;

public sealed record PrReport(
    double ScoreOutOf100,
    PrRisk Risk,                 // SAFE | WARN | BLOCK
    IReadOnlyList<FileScore> Files,
    IReadOnlyList<string> Penalties,
    IReadOnlyDictionary<string, int> TierHistogram);

public sealed record FileScore(string Source, string Tier, double Weight, double Penalty);

public enum PrRisk { Safe, Warn, Block }
```

### B.4 Representative Implementations (near-code)

Only the non-trivial logic is shown; the rest is straightforward JSON I/O.

```csharp
// Core/TierUpgrader.cs
public sealed class TierUpgrader : ITierUpgrader
{
    // LOW → MEDIUM promotion rules (see F.4).
    public IegFile Upgrade(IegFile f, TierUpgradeContext ctx)
    {
        if (f.Tier != "LOW") return f;

        int votes = 0;
        if (f.Signals.Contains("namespace_match")) votes++;
        if (f.Signals.Contains("di_registration")) votes++;
        if (ctx.HasDirectTestFile(f.Source)) votes++;
        if (ctx.TestCountFor(f.Source) >= 2) votes++;

        return votes >= 2
            ? f with { Tier = "MEDIUM", Confidence = Math.Max(f.Confidence, 0.55) }
            : f;
    }
}
```

```csharp
// Gate/RegressionDetector.cs
public sealed class RegressionDetector : IRegressionDetector
{
    private static readonly IReadOnlyDictionary<string, int> TierRank =
        new Dictionary<string, int> { ["HIGH"]=3, ["MEDIUM"]=2, ["LOW"]=1, ["NONE"]=0 };

    public RegressionReport Detect(Baseline baseline, IegReport current, ISuppressionRegistry s)
    {
        var currentTier = current.Files.ToDictionary(f => f.Source, f => f.Tier);

        var newNone = currentTier
            .Where(kv => kv.Value == "NONE"
                         && baseline.TierByFile.TryGetValue(kv.Key, out var prev)
                         && prev != "NONE")
            .Select(kv => kv.Key).ToList();

        var downgrades = currentTier
            .Where(kv => baseline.TierByFile.TryGetValue(kv.Key, out var prev)
                         && TierRank[kv.Value] < TierRank[prev])
            .Select(kv => new TierDowngrade(kv.Key, baseline.TierByFile[kv.Key], kv.Value))
            .ToList();

        var baselineGenuine = baseline.GenuineFailures
            .Select(f => (f.Source, f.Kind)).ToHashSet();

        var newGenuine = new List<IegFailure>();
        var newEnv = new List<IegFailure>();
        foreach (var f in current.Failures)
        {
            var verdict = s.Classify(f);
            if (verdict == SuppressionVerdict.Environmental) { newEnv.Add(f); continue; }
            if (!baselineGenuine.Contains((f.Source, f.Kind))) newGenuine.Add(f);
        }

        return new RegressionReport(newNone, downgrades, newGenuine, newEnv);
    }
}
```

```csharp
// Gate/GateEvaluator.cs
public sealed class GateEvaluator : IGateEvaluator
{
    public GateDecision Evaluate(RegressionReport r, GateMode mode, IegReport current)
    {
        var reasons = new List<string>();
        GateOutcome outcome = GateOutcome.Pass;

        void Fail(string why)   { reasons.Add("FAIL: " + why); outcome = GateOutcome.Fail; }
        void Warn(string why)   { reasons.Add("WARN: " + why); if (outcome != GateOutcome.Fail) outcome = GateOutcome.Warn; }

        if (mode == GateMode.Strict)
        {
            if (r.NewNone.Count > 0)           Fail($"{r.NewNone.Count} new NONE vs baseline");
            if (r.Downgrades.Count > 0)        Fail($"{r.Downgrades.Count} tier downgrade(s)");
            if (r.NewGenuineFailures.Count>0)  Fail($"{r.NewGenuineFailures.Count} new genuine failure(s)");
            if (r.NewEnvironmentalFailures.Count > 0)
                Warn($"{r.NewEnvironmentalFailures.Count} environmental failure(s) (suppressed)");
        }
        else // NonStrict
        {
            if (r.NewGenuineFailures.Count > 0) Fail($"{r.NewGenuineFailures.Count} new genuine failure(s)");
            if (r.NewNone.Count > 0)            Warn($"{r.NewNone.Count} new NONE file(s)");
            if (r.Downgrades.Count > 0)         Warn($"{r.Downgrades.Count} tier downgrade(s)");
        }

        return new GateDecision(outcome, mode, reasons, r);
    }
}
```

```csharp
// Diff/PrScoringEngine.cs
public sealed class PrScoringEngine : IPrScoringEngine
{
    private static readonly IReadOnlyDictionary<string, double> W =
        new Dictionary<string, double> { ["HIGH"]=1.0, ["MEDIUM"]=0.6, ["LOW"]=0.3, ["NONE"]=0.0 };

    public PrReport Score(IReadOnlyList<string> changed, IegReport current, Baseline? baseline)
    {
        var tierByFile = current.Files.ToDictionary(f => f.Source, f => f.Tier);
        var prevTier   = baseline?.TierByFile ?? new Dictionary<string,string>();

        var fileScores = new List<FileScore>();
        var penalties  = new List<string>();
        var hist = new Dictionary<string,int>{["HIGH"]=0,["MEDIUM"]=0,["LOW"]=0,["NONE"]=0,["UNKNOWN"]=0};

        double sum = 0; int n = 0;

        foreach (var src in changed)
        {
            var tier = tierByFile.TryGetValue(src, out var t) ? t : "UNKNOWN";
            var weight = tier == "UNKNOWN" ? 0.0 : W[tier];
            double penalty = 0;

            if (tier == "NONE" && (!prevTier.TryGetValue(src, out var p) || p != "NONE"))
            {
                penalty += 0.5; penalties.Add($"new NONE: {src}");
            }

            fileScores.Add(new FileScore(src, tier, weight, penalty));
            hist[tier] = hist.GetValueOrDefault(tier) + 1;
            sum += Math.Max(0, weight - penalty);
            n++;
        }

        double raw = n == 0 ? 1.0 : sum / n;
        double score = Math.Round(raw * 100.0, 2);

        PrRisk risk = score switch
        {
            >= 75 => PrRisk.Safe,
            >= 45 => PrRisk.Warn,
            _     => PrRisk.Block
        };

        return new PrReport(score, risk, fileScores, penalties, hist);
    }
}
```

```csharp
// Debt/DebtPrioritizer.cs
public sealed class DebtPrioritizer : IDebtPrioritizer
{
    public IReadOnlyList<DebtItem> Rank(IegReport report, DebtSignals s, int topN)
    {
        static double TierWeight(string t) => t switch
        {
            "NONE"   => 1.0,
            "LOW"    => 0.7,
            "MEDIUM" => 0.3,
            "HIGH"   => 0.0,
            _        => 0.5
        };

        var items = report.Files.Select(f =>
        {
            double tierW   = TierWeight(f.Tier);
            double central = s.Centrality.GetValueOrDefault(f.Source, 0.0);   // 0..1
            double crit    = s.Criticality.GetValueOrDefault(f.Source, 0.5);  // 0..1
            double churn   = s.Churn.GetValueOrDefault(f.Source, 0.0);        // 0..1

            // Weighted composite; tier dominates, criticality second.
            double score = (0.45 * tierW) + (0.25 * crit) + (0.20 * central) + (0.10 * churn);

            var action = f.Tier switch
            {
                "NONE"   => "Add direct tests",
                "LOW"    => "Improve mapping (rename/move test, align namespace)",
                "MEDIUM" => "Add conformance coverage",
                _        => "Maintain"
            };

            return new DebtItem(f.Source, f.Tier, score, action,
                new DebtBreakdown(tierW, crit, central, churn));
        })
        .OrderByDescending(d => d.Score)
        .Take(topN)
        .ToList();

        return items;
    }
}

public sealed record DebtSignals(
    IReadOnlyDictionary<string,double> Centrality,
    IReadOnlyDictionary<string,double> Criticality,
    IReadOnlyDictionary<string,double> Churn);

public sealed record DebtItem(string Source, string Tier, double Score, string SuggestedAction, DebtBreakdown Breakdown);
public sealed record DebtBreakdown(double TierWeight, double Criticality, double Centrality, double Churn);
```

---

## C. CLI Design

Entrypoint: `dotnet run --project tools/Dsr.Qgs -- <command>` or the packed `qgs` tool alias.

Global flags:

| Flag                 | Default                     | Purpose                               |
|----------------------|-----------------------------|---------------------------------------|
| `--report`           | `docs/Claude/IEGv2-report.json` | Path to IEG v2 report JSON        |
| `--qgs-dir`          | `.qgs`                      | Storage directory (git-tracked)       |
| `--repo-root`        | `.`                         | Repo root for git operations          |
| `--run-ieg`          | `false`                     | Invoke IEG v2 if report missing/stale |
| `--json`             | `false`                     | Machine-readable output               |

### C.1 Commands

**Baseline**
```
qgs baseline create  [--force]
qgs baseline update  [--reason <text>]
qgs baseline diff    [--against <sha>] [--format json|md]
qgs baseline show
```

**PR**
```
qgs pr score  --base <ref>  [--head <ref>]  [--output .qgs/reports/pr.json]
qgs pr gate   --mode strict|non-strict  [--base <ref>]
```

**Gate (full run, typically in CI)**
```
qgs gate run --mode strict|non-strict  [--fail-on warn|fail]
```

**Dashboard**
```
qgs dashboard build  [--since <date>] [--output-dir .qgs/reports]
qgs dashboard hotspots --top 20
```

**Debt**
```
qgs debt rank  --top 25  [--layer Domain|Application|Persistence|...]  [--output .qgs/reports/debt.json]
```

**Suppressions**
```
qgs suppress add     --source <path> --kind <NO_TEST_PROJECT|NO_MAPPING_FOUND|AMBIGUOUS_MAPPING> --reason <text> --expires <yyyy-mm-dd>
qgs suppress remove  --id <guid>
qgs suppress list
```

### C.2 Exit Codes

| Code | Meaning                                |
|------|----------------------------------------|
| 0    | Pass (or Warn if `--fail-on fail`)     |
| 1    | Fail                                   |
| 2    | Configuration / I/O error (no decision)|

---

## D. CI/CD Integration

### D.1 GitHub Actions — `qgs.yml`

```yaml
name: QGS

on:
  pull_request:
    branches: [main]
  push:
    branches: [main]

jobs:
  qgs:
    runs-on: ubuntu-latest
    permissions:
      contents: read
      pull-requests: write
    steps:
      - uses: actions/checkout@v4
        with:
          fetch-depth: 0   # needed for churn + baseline diff

      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: 10.0.x

      - name: Restore
        run: dotnet restore DSR.Architecture.sln

      - name: Run IEG v2
        run: dotnet run -c Release --project tools/Dsr.Ieg --
              --output docs/Claude/IEGv2-report.json

      - name: Determine mode
        id: mode
        run: |
          if [ "${{ github.event_name }}" = "push" ] && [ "${{ github.ref }}" = "refs/heads/main" ]; then
            echo "mode=strict" >> $GITHUB_OUTPUT
          else
            echo "mode=non-strict" >> $GITHUB_OUTPUT
          fi

      - name: PR score (PR only)
        if: github.event_name == 'pull_request'
        run: dotnet run -c Release --project tools/Dsr.Qgs --
              pr score --base origin/${{ github.base_ref }}
              --output .qgs/reports/pr.json

      - name: Gate
        id: gate
        run: dotnet run -c Release --project tools/Dsr.Qgs --
              gate run --mode ${{ steps.mode.outputs.mode }}

      - name: Dashboard
        if: github.event_name == 'push' && github.ref == 'refs/heads/main'
        run: dotnet run -c Release --project tools/Dsr.Qgs --
              dashboard build --output-dir .qgs/reports

      - name: Persist trend + baseline updates
        if: github.event_name == 'push' && github.ref == 'refs/heads/main'
        run: |
          git config user.name  "qgs-bot"
          git config user.email "qgs-bot@users.noreply.github.com"
          git add .qgs/trend.jsonl .qgs/reports/dashboard.*
          git diff --cached --quiet || git commit -m "qgs: update trend + dashboard [skip ci]"
          git push

      - name: Upload artifacts
        uses: actions/upload-artifact@v4
        with:
          name: qgs-reports
          path: .qgs/reports/

      - name: Comment PR
        if: github.event_name == 'pull_request'
        uses: actions/github-script@v7
        with:
          script: |
            const fs = require('fs');
            const body = fs.readFileSync('.qgs/reports/pr.md', 'utf8');
            github.rest.issues.createComment({
              issue_number: context.issue.number,
              owner: context.repo.owner,
              repo:  context.repo.repo,
              body
            });
```

### D.2 Gating Semantics in Pipeline

| Branch kind        | Mode        | FAIL triggers                                               | WARN triggers                       |
|--------------------|-------------|-------------------------------------------------------------|-------------------------------------|
| `main` (push)      | Strict      | new NONE, tier downgrade, new genuine failure               | environmental failures              |
| PR to main         | Non-strict  | new genuine failure                                         | new NONE, tier downgrades, LOW churn|
| Feature branches   | Non-strict  | new genuine failure                                         | ditto                               |

Baseline is **only** refreshed on `main` push, after a passing strict gate. This makes regression detection meaningful on PRs.

---

## E. Data Contracts (JSON Schemas)

All schemas are Draft 2020-12. Schema version is explicit (`schemaVersion: 1`).

### E.1 `.qgs/baseline.json`

```json
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "title": "QgsBaseline",
  "type": "object",
  "required": ["schemaVersion","sha","capturedAt","counts","tiers","confidence","failures"],
  "properties": {
    "schemaVersion": { "type": "integer", "const": 1 },
    "sha":           { "type": "string", "pattern": "^[0-9a-f]{7,40}$" },
    "capturedAt":    { "type": "string", "format": "date-time" },
    "counts": {
      "type": "object",
      "required": ["high","medium","low","none","failures"],
      "properties": {
        "high":     { "type": "integer", "minimum": 0 },
        "medium":   { "type": "integer", "minimum": 0 },
        "low":      { "type": "integer", "minimum": 0 },
        "none":     { "type": "integer", "minimum": 0 },
        "failures": { "type": "integer", "minimum": 0 }
      }
    },
    "tiers": {
      "type": "object",
      "additionalProperties": { "enum": ["HIGH","MEDIUM","LOW","NONE"] }
    },
    "confidence": {
      "type": "object",
      "additionalProperties": { "type": "number", "minimum": 0, "maximum": 1 }
    },
    "failures": {
      "type": "object",
      "required": ["genuine","suppressed"],
      "properties": {
        "genuine":    { "type": "array", "items": { "$ref": "#/$defs/failure" } },
        "suppressed": { "type": "array", "items": { "$ref": "#/$defs/failure" } }
      }
    }
  },
  "$defs": {
    "failure": {
      "type": "object",
      "required": ["source","kind","detail"],
      "properties": {
        "source": { "type": "string" },
        "kind":   { "enum": ["NO_TEST_PROJECT","NO_MAPPING_FOUND","AMBIGUOUS_MAPPING"] },
        "detail": { "type": "string" }
      }
    }
  }
}
```

### E.2 `.qgs/reports/pr.json`

```json
{
  "schemaVersion": 1,
  "generatedAt": "2026-04-20T10:00:00Z",
  "baseRef": "origin/main",
  "headSha": "abc1234",
  "scoreOutOf100": 78.5,
  "risk": "SAFE",
  "tierHistogram": { "HIGH": 3, "MEDIUM": 5, "LOW": 1, "NONE": 0, "UNKNOWN": 0 },
  "penalties": [],
  "files": [
    { "source": "src/X/Y.cs", "tier": "HIGH",   "weight": 1.0, "penalty": 0.0 },
    { "source": "src/X/Z.cs", "tier": "MEDIUM", "weight": 0.6, "penalty": 0.0 }
  ],
  "regressions": {
    "newNone": [],
    "downgrades": [],
    "newGenuineFailures": [],
    "newEnvironmentalFailures": []
  }
}
```

### E.3 `.qgs/reports/dashboard.json`

```json
{
  "schemaVersion": 1,
  "generatedAt": "2026-04-20T10:00:00Z",
  "window": { "from": "2026-01-01", "to": "2026-04-20" },
  "timeSeries": [
    { "date": "2026-04-19", "sha": "...", "high": 42, "medium": 118, "low": 145, "none": 60, "debt": 205 }
  ],
  "perProject": [
    { "project": "Dsr.Architecture.Application", "high": 12, "medium": 20, "low": 18, "none": 4 }
  ],
  "hotspots": [
    { "source": "src/Application/X.cs", "tier": "NONE", "centrality": 0.84, "criticality": 0.9 }
  ]
}
```

### E.4 `.qgs/suppressions.json`

```json
{
  "schemaVersion": 1,
  "rules": [
    {
      "id": "a9c7e0c0-1f38-4b3b-9c7d-4e58fb3fce0c",
      "kind": "NO_MAPPING_FOUND",
      "sourcePattern": "src/Dsr.Architecture.Analyzers/**",
      "detailPattern": ".*MSB.*|.*NuGet.*|.*NU1\\d{3}.*",
      "reason": "MSBuild/NuGet restore flake observed during IEG stress run",
      "createdAt": "2026-03-15T00:00:00Z",
      "expiresAt": "2026-07-15T00:00:00Z",
      "createdBy": "jjimenez"
    }
  ]
}
```

A rule matches a failure iff (`kind` equals) AND (`sourcePattern` globs source) AND (`detailPattern` regex matches detail). Expired rules never match.

### E.5 `.qgs/trend.jsonl`

One JSON object per line (append-only):

```json
{"sha":"abc1234","timestamp":"2026-04-20T10:00:00Z","counts":{"high":42,"medium":118,"low":145,"none":60,"failures":4},"gate":"PASS","mode":"strict"}
```

---

## F. Algorithms

### F.1 PR Scoring

Inputs: `changed[]` (files), `current` IEG report, optional baseline.

```
weights = { HIGH:1.0, MEDIUM:0.6, LOW:0.3, NONE:0.0, UNKNOWN:0.0 }

for each file f in changed:
  tier  = current.tier[f] or UNKNOWN
  w     = weights[tier]
  pen   = 0
  if tier == NONE and (baseline.tier[f] not NONE): pen += 0.5
  if f in NewGenuineFailure.sources: pen += 0.5
  fileScore = max(0, w - pen)

prScore = 100 * mean(fileScore over changed)  ; empty PR → 100

risk = score >= 75 → SAFE
     | score >= 45 → WARN
     | else        → BLOCK
```

Empty PRs (no `*.cs` changes) are SAFE by construction.

### F.2 Regression Detection

```
newNone    = { f | current.tier[f] == NONE ∧ baseline.tier[f] ∈ {HIGH,MEDIUM,LOW} }
downgrades = { f | rank(current.tier[f]) < rank(baseline.tier[f]) }  ; rank HIGH=3..NONE=0
newGenuine = { x ∈ current.failures | classify(x) == Genuine ∧ (x.source,x.kind) ∉ baseline.genuine }
newEnviron = { x ∈ current.failures | classify(x) == Environmental }
```

Files that existed in baseline but not in current are ignored (deletions are not regressions).

### F.3 Gating Rules

```
STRICT:
  FAIL if newNone ≠ ∅
  FAIL if downgrades ≠ ∅
  FAIL if newGenuine ≠ ∅
  WARN if newEnviron ≠ ∅
  else PASS

NON-STRICT:
  FAIL if newGenuine ≠ ∅
  WARN if newNone ≠ ∅ ∨ downgrades ≠ ∅ ∨ newEnviron ≠ ∅
  else PASS
```

### F.4 LOW → MEDIUM Upgrade Heuristics

A file at LOW is upgraded to MEDIUM iff **≥ 2** of the following hold:

1. Signals include `namespace_match`.
2. Signals include `di_registration` (type is resolved via DI in the graph).
3. A direct test file exists matching `{ClassName}Tests.cs` under `tests/`.
4. The file has **≥ 2** distinct tests mapped to it.

If upgraded, confidence is floored at `0.55`. This addresses the LOW tier ambiguity without modifying IEG's scorer.

### F.5 Suppression Classification

```
Classify(failure):
  for rule in suppressions where not expired:
    if rule.kind == failure.kind
       and Glob(rule.sourcePattern, failure.source)
       and Regex(rule.detailPattern, failure.detail):
         return Environmental
  return Genuine
```

Environmental failures never FAIL the gate. They are surfaced as WARNs and listed in dashboards to keep debt visible.

### F.6 Debt Prioritization

```
tierW = NONE:1.0 | LOW:0.7 | MEDIUM:0.3 | HIGH:0.0
score = 0.45*tierW + 0.25*criticality + 0.20*centrality + 0.10*churn
```

* **criticality** (0..1): mapped from layer — `Domain`=1.0, `Application`=0.9, `Persistence.Abstractions`=0.8, providers (`EfCore`/`Mongo`/`Dapper`)=0.6, `Infrastructure.*`=0.5, `Analyzers`=0.4, samples/tools=0.2.
* **centrality** (0..1): normalized `(fanIn + fanOut) / max(fanIn+fanOut)` from IEG's DI graph (`diagnostics.diGraphNodes/Edges` → exposed via a side-channel graph dump — see Migration `M1`).
* **churn** (0..1): normalized count of commits touching the file in the last 90 days (`git log --since=90.days --name-only --pretty=format:`).

Output suggested action:
* `NONE`   → **Add direct tests** (create `{Class}Tests.cs`).
* `LOW`    → **Improve mapping** (rename test file, align namespace, remove helper indirection).
* `MEDIUM` → **Add conformance test** (if cross-provider) or additional scenario coverage.
* `HIGH`   → Maintain.

---

## G. Migration Plan

Adoption is additive and reversible at every step.

### Step M0 — Introduce `Dsr.Qgs` (non-gating)
* Add `tools/Dsr.Qgs` and `tests/Dsr.Qgs.Tests` projects.
* Wire into solution; CI runs QGS in **report-only** mode (`--fail-on never`).
* No change to existing CI gates.
* Duration: one PR.

### Step M1 — Expose DI graph dump from IEG v2 (contract-only)
* Request IEG v2 maintainer to add `--dump-graph <path>` flag (CLI-only, no API change). JSON: `{ nodes: [...], edges: [[from,to], ...] }`.
* If rejected or delayed: QGS parses DI graph from the existing `.sln` using Roslyn (slower, but removes the dependency). Implementation slot: `Debt/CentralityScorer.cs` already abstracted behind a signal provider.

### Step M2 — Seed baseline
* On `main`: `qgs baseline create`.
* Commit `.qgs/baseline.json`.
* Enable `qgs baseline diff` reporting in PRs (still non-gating).

### Step M3 — Seed suppressions
* Run `qgs suppress add` for the 51 known environmental false positives (MSBuild/NuGet) with a 90-day expiry.
* Commit `.qgs/suppressions.json`.
* Review monthly; expiry forces re-validation.

### Step M4 — Turn on non-strict gating for PRs
* Flip CI `qgs gate run --mode non-strict` to fail the job.
* Old gate (`ANY NONE ⇒ FAIL`) is removed.
* Monitor for one week.

### Step M5 — Turn on strict gating for `main`
* `qgs gate run --mode strict` on `main` push.
* Baseline auto-refresh on green `main` runs only.

### Step M6 — Dashboard + Debt in backlog loop
* Dashboard published as artifact; `ARCHITECTURE_BACKLOG.md` linked to Top-N debt items every sprint.
* Hotspots reviewed in architecture review.

### Rollback
* Remove the `qgs.yml` workflow and `.qgs/` directory.
* Old gate can be re-enabled from git history.
* No code in IEG v2 or the framework depends on QGS.

---

## H. How QGS Resolves Each Stated Problem

| Problem                                                    | Resolution                                                        |
|------------------------------------------------------------|-------------------------------------------------------------------|
| Gating too aggressive (`ANY NONE ⇒ FAIL`)                  | Baseline-aware gate, STRICT vs NON-STRICT modes (F.3).            |
| 51 MSBuild/NuGet environmental false positives             | `SuppressionRegistry` + `.qgs/suppressions.json` with expiry (F.5)|
| LOW tier ambiguity (risk zone)                             | `TierUpgrader` LOW → MEDIUM heuristics (F.4).                     |
| Coverage debt (~57%) invisible over time                   | Dashboard time-series + per-project breakdown (E.3).              |
| No prioritization for fixing debt                          | `DebtPrioritizer` composite score (F.6).                          |
| HIGH confidence low (3.6%)                                 | Dashboard tracks HIGH trend; debt rank surfaces high-centrality NONE/LOW files first. |
| PR risk unclear                                            | `PrScoringEngine` → SAFE/WARN/BLOCK + PR comment (D.1).           |
| Regressions invisible                                      | `RegressionDetector` → new NONE / downgrades / new genuine (F.2). |

---

## I. Non-Negotiable Properties

* **Deterministic:** Given identical inputs (IEG report + baseline + suppressions + git state), QGS produces byte-identical JSON output. No wall-clock reads inside decision paths — `IClock` is injected, test-friendly, and captured once.
* **Side-effect free decisions:** Gate/Score/Regression do not mutate `.qgs/`. Only explicit `baseline create|update`, `suppress add|remove`, and the CI "persist" step write.
* **Additive:** QGS never edits files outside `.qgs/` and `docs/Claude/` reports.
* **Offline:** No network calls. Git is local.
* **Observable:** Every decision reports *reasons* as plain strings. `--json` is always available for machine consumption.

---

## J. Test Plan (Aligns with CLAUDE.md §K)

New tests in `tests/Dsr.Qgs.Tests`:

| Test                                  | Tier | Notes                                                               |
|---------------------------------------|------|---------------------------------------------------------------------|
| BaselineStore round-trip              | T0   | Unique temp dir per test (`K.2.5`).                                 |
| BaselineStore schema version reject   | T0   | Rejects `schemaVersion != 1`.                                       |
| SuppressionRegistry expiry            | T0   | `FakeTimeProvider` per `K.2` / `K.3`.                               |
| TierUpgrader threshold                | T0   | Table-driven, 0..4 votes.                                           |
| RegressionDetector matrix             | T0   | New NONE, downgrade, new genuine, new env, no-op.                   |
| GateEvaluator strict/non-strict       | T0   | Property-based on {newNone, downgrades, newGenuine, newEnv}.        |
| PrScoringEngine boundaries            | T0   | Empty PR → 100/SAFE; all NONE → ≤ WARN threshold.                   |
| DashboardBuilder stability            | T1   | Snapshot test via golden JSON; `IClock` fixed.                      |
| DebtPrioritizer ordering              | T1   | Asserts deterministic order (stable sort on ties).                  |
| CLI integration                       | T1   | System.CommandLine smoke tests with tiny fixture report.            |

All tests use FluentAssertions (K.2.7), seeded randomness only (K.2.1), `async Task` (K.5.7), no `Thread.Sleep` (K.5.1).

---

## K. Definition of Done

1. `tools/Dsr.Qgs` builds, tests green, `dotnet pack` produces a `qgs` tool.
2. CI `qgs.yml` is merged and running in report-only mode.
3. `.qgs/baseline.json`, `.qgs/suppressions.json` committed on `main`.
4. PR comments posting `pr.md` on every PR.
5. Dashboard artifact produced on every `main` push.
6. Migration steps M4 and M5 sign-off recorded in `ARCHITECTURE_BACKLOG.md`.
7. Old `ANY NONE ⇒ FAIL` gate removed.

---

**End of QGS Design.**
