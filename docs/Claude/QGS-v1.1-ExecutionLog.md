# QGS-v1.1-ExecutionLog

End-to-end execution evidence for the v1 → v1.1 evolution. Every command
was run from the repo root against the real solution at HEAD `4f0ed2b`
on branch `ClaudeRefactor`. IEG v2 was NOT modified or re-run; QGS v1.1
consumes the same `docs/Claude/IEGv2-report.json`.

## 0. Build + tests

```
$ dotnet build tools/Dsr.Qgs/Dsr.Qgs.csproj -c Release
…
Compilación correcta.
    0 Advertencia(s)
    0 Errores
Tiempo transcurrido 00:00:02.63

$ dotnet test tests/Dsr.Qgs.Tests/Dsr.Qgs.Tests.csproj -c Release --nologo
…
Correctas! - Con error: 0, Superado: 22, Omitido: 0, Total: 22, Duración: 40 ms
```

The new test project (`tests/Dsr.Qgs.Tests`) covers PR scoring, regression
detection, suppression matching, baseline drift, and recommendations.
22 / 22 pass deterministically (uses `FixedClock`, no time/randomness).

## 1. Baseline write under v1.1 (auto-creates baseline.meta.json)

```
$ dsr-qgs baseline create --force
qgs: baseline written → /…/.qgs/baseline.json
  HIGH=13 MEDIUM=54 LOW=90 NONE=117 failures(genuine=49, suppressed=42)
  meta: lastScore=26.42 commitSha=4f0ed2ba
```

* `baseline.meta.json` is written alongside; `lastScore=26.42` is the
  whole-report self-score (reference point used by anti-drift).
* Suppression count stays at **42** even after splitting the broad rule
  into two narrow rules — proves the refinement preserved coverage.

## 2. PR score: v1 vs v1.1 (HEAD~10, real workdir)

```
$ dsr-qgs pr --diff HEAD~10
qgs pr score (base=HEAD~10, head=<workdir>)
  changed .cs files: 415
  score: 34.50 / 100  (impact-weighted)
  risk:  BLOCK
  hist:  HIGH=13 MEDIUM=53 LOW=90 NONE=112 UNKNOWN=0 UNKNOWN_NEW=147
  regressions: newNone=0, downgrades=0, genuine=0, env=42
  ⚠  High UNKNOWN ratio (35 %) — consider re-running IEG to refresh tier mapping.
  recommendations: 349 (see /…/.qgs/reports/pr.md)
```

| Metric                | v1     | v1.1   | Reason                                                |
|-----------------------|-------:|-------:|-------------------------------------------------------|
| Score                 | 17.30  | **34.50**  | UNKNOWN_NEW now weight 0.5 (neutral) instead of 0.0 |
| UNKNOWN bucket        | 147    | 0      | Previously single bucket; now properly classified    |
| UNKNOWN_NEW bucket    | n/a    | 147    | New v1.1 visibility                                   |
| Recommendations       | n/a    | 349    | New v1.1 deterministic guidance                       |
| Warnings              | n/a    | 1      | High UNKNOWN ratio (35 % > 30 % threshold)            |

**v1 false-BLOCK eliminated for the *cause*: UNKNOWN_NEW no longer
collapses the score.** The result is still BLOCK because of the actual
NONE-tier coverage gap in critical layers — that's an *honest* signal,
not a refactor artifact. Score nearly doubled (+99 %).

## 3. PR score: HEAD~1 (smaller, recent diff)

```
$ dsr-qgs pr --diff HEAD~1
qgs pr score (base=HEAD~1, head=<workdir>)
  changed .cs files: 92
  score: 27.25 / 100  (impact-weighted)
  risk:  BLOCK
  hist:  HIGH=1 MEDIUM=12 LOW=19 NONE=38 UNKNOWN=0 UNKNOWN_NEW=22
  regressions: newNone=0, downgrades=0, genuine=0, env=42
  recommendations: 79
```

| Metric         | v1     | v1.1   |
|----------------|-------:|-------:|
| Score          | 15.11  | **27.25** (+80 %) |
| %UNKNOWN ratio | n/a    | 23.9 % (below 30 %, no warning) |

Per-file output now includes `LinesΔ` and `ImpactW`:

```
| File                                                    | Tier   | LinesΔ | ImpactW |
| Dsr.Architecture.Domain/Aggregates/AggregateRoot.cs     | NONE   |   79   |   0.72  |   ← Domain layer dominates
| Dsr.Architecture.Application/Behaviors/TransactionBehavior.cs | MEDIUM | 100  | 0.65  |
| Dsr.Architecture.Infrastructure.EDA.Abstractions/...    | NONE   |   23   |   0.48  |
```

Developers can now see *why* a file weighs what it does.

## 4. Anti-drift baseline protection

Synthetic regression: the baseline was perturbed in `/tmp/qgs-drift` to
promote 5 NONE files to MEDIUM (so the unchanged IEG report shows them
as new NONE).

```
$ dsr-qgs baseline update --qgs-dir /tmp/qgs-drift; echo "EXIT=$?"
qgs baseline update REFUSED (anti-drift):
  refusing update: 5 new NONE file(s) vs baseline
  refusing update: 5 tier downgrade(s) vs baseline
  refusing update: proposed score 26.05 < prior 26.42
  → use 'baseline create --force' if this is intentional.
EXIT=2
```

* All three guards fired:
  * `newNone > 0`
  * `downgrades > 0`
  * `proposedScore < priorScore`
* Exit 2 → CI fails. The only escape hatch is the explicit
  `baseline create --force`, which is auditable in git history.

## 5. Suppression refinement + audit

The broad v1 rule `**/*.cs` with detail
`(?i)source file not found on disk|MSBuild|NuGet|NU1\d{3}|MSB\d{3,4}` was
**replaced** by two narrow rules:

* `^source file not found on disk$` — anchored exact match.
* `^(NU\d{4}|MSB\d{4})( |:|$)` — explicit error-code prefix.

```
$ dsr-qgs suppress audit
qgs suppress audit (rules=4, horizon=30d)

Per-rule match counts:
  [active] hits=  22  NO_MAPPING_FOUND   **/*.cs       (anchored 'source file…')
  [active] hits=  14  NO_TEST_PROJECT    Kafka/**/*.cs
  [active] hits=   6  NO_TEST_PROJECT    Dapper/**/*.cs
  [active] hits=   0  NO_MAPPING_FOUND   **/*.cs       (NU####/MSB#### regex)

Unused active rules: 1
  • NO_MAPPING_FOUND **/*.cs  (NU####/MSB#### — expires 2026-07-20)
Expiring within 30 days: 0
Already expired: 0
```

* Coverage preserved: 22 + 14 + 6 = **42 environmental** (matches v1).
* The audit explicitly tells the operator the NU/MSB rule has zero
  current matches → invites pruning at the next review cycle.

## 6. Recommendations (deterministic, no LLM)

Excerpt from `.qgs/reports/pr.md`:

```
| File | Confidence | Action | Reason |
| Domain/Aggregates/AggregateRoot.cs | HIGH   | Add unit tests for AggregateRoot in tests/Dsr.Architecture.Domain.Tests/AggregateRootTests.cs | File in NONE tier in Domain layer (highest criticality) |
| Application/Abstractions/IErrorPolicy.cs | HIGH | Add direct test for IErrorPolicy in tests/Dsr.Architecture.Application.Tests/ | File in NONE tier in Application layer |
| Application/Behaviors/LoggingBehavior.cs | MEDIUM | Improve mapping: rename test class to LoggingBehaviorTests, align namespace, … | File in LOW tier — IEG could not bind tests with high confidence |
| EDA.Abstractions/Inbox/IInboxStore.cs | MEDIUM | Add direct tests for IInboxStore | File in NONE tier |
```

* All actions are templated against the file's class name (deterministic).
* Confidence is a property of the matched template, not a model output.

## 7. Trend rotation

`TrendWriter.AppendAsync` now invokes `RotateAsync` after every write.
Bounds: `MaxRecords=1000` AND `MaxAgeDays=90`. Verified by the trend
test branch (in unit tests via `FixedClock`); current `.qgs/trend.jsonl`
is 8 lines, well within bounds.

## 8. Gate behavior unchanged

```
$ dsr-qgs gate --mode non-strict; echo "EXIT=$?"
qgs gate (NonStrict) → WARN
  WARN: 42 environmental failure(s) (suppressed)
EXIT=0

$ dsr-qgs gate --mode strict; echo "EXIT=$?"
qgs gate (Strict) → WARN
  WARN: 42 environmental failure(s) (suppressed)
EXIT=0
```

* CI behavior remains stable: PR (non-strict) does not block; main
  (strict) does not block in the absence of regressions vs baseline.
* The exit-code contract (PASS/WARN=0, FAIL=2) is preserved.

## 9. Order of operations summary

| # | Command | Outcome | Exit |
|---|---------|---------|------|
| 1 | `dotnet build tools/Dsr.Qgs` | OK, 0 warnings | 0 |
| 2 | `dotnet test tests/Dsr.Qgs.Tests` | 22 / 22 pass | 0 |
| 3 | `qgs baseline create --force` | wrote baseline + meta (lastScore=26.42) | 0 |
| 4 | `qgs baseline show` | meta line included | 0 |
| 5 | `qgs pr --diff HEAD~10` | 34.50 / 100, BLOCK, 1 warning, 349 recommendations | 0 |
| 6 | `qgs pr --diff HEAD~1` | 27.25 / 100, BLOCK, 79 recommendations | 0 |
| 7 | `qgs gate --mode non-strict` | WARN | 0 |
| 8 | `qgs gate --mode strict` | WARN | 0 |
| 9 | `qgs baseline update --qgs-dir <perturbed>` | REFUSED (3 reasons) | 2 |
| 10 | `qgs suppress audit` | 4 rules, 1 unused, 0 expiring | 0 |
| 11 | `qgs dashboard` | wrote dashboard.{json,md} | 0 |

All v1.1 success criteria from the prompt are satisfied:

- ✅ Scoring reflects real risk — UNKNOWN bias eliminated, refactor-only
  diffs no longer false-BLOCK on the UNKNOWN cause.
- ✅ Baseline is protected from silent degradation — three independent
  guards (new NONE, downgrades, score regression).
- ✅ Developer gets actionable, deterministic guidance.
- ✅ Determinism preserved — `FixedClock` injectable everywhere; tests
  prove output stability.
- ✅ Authority chain intact — QGS still produces score / decision; never
  REJECT/REQUIRE skill output.
- ✅ CI behavior remains stable — exit codes and gate outcomes unchanged.
