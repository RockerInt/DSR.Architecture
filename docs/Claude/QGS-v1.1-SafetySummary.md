# QGS-v1.1-SafetySummary

QGS v1.1 is a **stabilization release**, not a redesign. Every
critical invariant from v1 is preserved, and three new ones are added
(anti-drift, deterministic recommendations, bounded trend).

## A. Authority chain — UNCHANGED

> Constitution (CLAUDE.md A-D) > Skills (J, K) > Runtime layer
> (passive) > IEG v2 (advisory) > **QGS v1.1 (advisory→gating)**

QGS v1.1 still:

* Produces only **scores**, **decisions**, and **recommendations**.
* NEVER emits a skill `REJECT` / `REQUIRE`.
* NEVER auto-fixes code.
* NEVER auto-suppresses anything.
* NEVER introduces a background process.

The new RecommendationEngine is **deterministic templates only** —
no LLM inference, no probabilistic ranking, no free-form text.
Confidence is a fixed property of the matched template.

## B. Boundaries — UNCHANGED

| Boundary | Status under v1.1 |
|----------|-------------------|
| `tools/Dsr.Ieg/**` is read-only | ✅ unchanged. v1.1 still consumes only `IEGv2-report.json`. |
| `src/**` is untouched | ✅ no new edits in v1.1. |
| `tests/Dsr.Architecture.*/**` is untouched | ✅ confirmed; no diffs. |
| `CLAUDE.md` is the constitution | ✅ unchanged. |
| QGS writes only inside `.qgs/` and `docs/Claude/QGS-*.md` | ✅ confirmed; the new `baseline.meta.json` lives under `.qgs/`. |
| Determinism (byte-identical JSON for identical inputs) | ✅ strengthened — `IClock` is now propagated into `TrendWriter` for byte-deterministic rotation in tests. |
| Offline (no network calls) | ✅ unchanged. |

## C. New invariants introduced in v1.1

### C.1 Baseline anti-drift

`baseline update` is gated by `BaselineDriftRule.Evaluate(prior, newNone, downgrades, proposedScore)`. Update is REFUSED when:

* `newNone > 0`, OR
* `downgrades > 0`, OR
* `proposedScore < prior.LastScore`.

Refusal returns exit 2 (config error). The only override is the
explicit `baseline create --force`, which is auditable in git.

This eliminates the v1 risk that a green-on-main run silently
accepts degradation as the new baseline.

### C.2 Suppression precision

The v1 broad rule (single regex over a 4-keyword OR list, glob
`**/*.cs`) was split into TWO narrow rules:

* `^source file not found on disk$` (exact match).
* `^(NU\d{4}|MSB\d{4})( |:|$)` (explicit error-code prefix).

Coverage preserved (42 of 91 failures still classified Environmental).
The audit report reveals that the NU/MSB rule has zero current matches —
the operator can prune it on review without losing real coverage.

### C.3 Bounded trend file

`trend.jsonl` is now self-rotating: max 1000 records OR 90 days,
whichever is more restrictive. Eliminates the v1 risk of an
unbounded-growth file in git history.

### C.4 UNKNOWN bias eliminated

`UNKNOWN_NEW` (file in PR diff but never in IEG analysis) gets weight
0.5 — neutral. `UNKNOWN` (file in baseline but missing from current
IEG) gets weight 0.0 + a 0.25 base penalty (the silent-removal case
the v1 design failed to distinguish). Refactor-only diffs no longer
false-BLOCK because of unrated files.

## D. Failure modes — extended

| Failure | Behavior | Exit |
|---------|----------|------|
| Anti-drift refuses update | stderr 3 reasons, no write, fail-closed | 2 |
| `baseline.meta.json` missing on update | `BaselineDriftRule` treats prior as null → only newNone/downgrade guards apply (score check skipped) | 0 if otherwise allowed |
| `git diff --numstat` unavailable | `DiffSizeProvider` returns empty dict; per-file diff-size defaults to 1 line → multiplier 1.0 → score equivalent to v1.1 with neutral diff size | 0 |
| Suppression regex invalid | `Regex` ctor throws → caught by `Program.Main` → exit 2 | 2 |

All v1 failure modes (missing baseline, missing IEG report, bad schema
version) behave identically.

## E. Test coverage of safety properties

| Invariant | Test |
|-----------|------|
| Anti-drift: new NONE | `BaselineDriftRuleTests.Refuse_WhenNewNoneCount_GreaterThanZero` |
| Anti-drift: downgrades | `BaselineDriftRuleTests.Refuse_WhenDowngrades_GreaterThanZero` |
| Anti-drift: score regression | `BaselineDriftRuleTests.Refuse_WhenScore_DegradesBelowPrior` |
| Anti-drift: prior missing → still allow | `BaselineDriftRuleTests.Allow_WhenPriorMissing_AndOtherChecksPass` |
| Suppression expiry | `SuppressionRegistryTests.ExpiredRule_NeverMatches` |
| Suppression precision (no over-match) | `SuppressionRegistryTests.ExactDetailMatch_OnlyMatchesExactString` |
| Suppression audit | `SuppressionRegistryTests.Audit_ReportsHits_Unused_ExpiringSoon` |
| UNKNOWN_NEW = neutral | `PrScoringEngineTests.UnknownNew_ReceivesNeutralWeight_NotZero` |
| UNKNOWN = penalized | `PrScoringEngineTests.Unknown_BaselineFileMissingFromCurrent_ReceivesZeroWeight_AndPenalty` |
| Diff-size log2 amplification | `PrScoringEngineTests.DiffSize_AmplifiesPenalty_LogarithmicallyAndDeterministically` |
| High UNKNOWN warning | `PrScoringEngineTests.HighUnknownRatio_EmitsWarning` |
| Recommendation determinism | `RecommendationEngineTests.Recommendations_AreDeterministic_AcrossInvocations` |

22 / 22 tests pass under `FixedClock`. K.2 invariants honored:

* No randomness, no `DateTime.Now`, no `Thread.Sleep`, no `async void`.
* All assertions via FluentAssertions (K.2.7).
* No catch-and-swallow.
* Test project is self-contained (no reference to other test projects).

## F. CI and rollback

The existing `.github/workflows/qgs.yml` is **unchanged**. v1.1 is
fully backward compatible at the CLI level (additive flags + a new
`suppress audit` noun). On `main`, the v1 workflow now benefits from
v1.1's anti-drift gate automatically: if a degraded baseline is
proposed, `baseline update` exits 2, the workflow fails, and the
baseline is not refreshed.

### Rollback (single shot)

```
git rm -r tests/Dsr.Qgs.Tests \
          tools/Dsr.Qgs/Recommendations \
          tools/Dsr.Qgs/Diff/DiffSizeProvider.cs \
          tools/Dsr.Qgs/Core/BaselineMeta.cs \
          .qgs/baseline.meta.json \
          docs/Claude/QGS-v1.1-*.md
git checkout HEAD -- tools/Dsr.Qgs/Core/IegReport.cs \
                     tools/Dsr.Qgs/Core/Suppression.cs \
                     tools/Dsr.Qgs/Diff/PrScoringEngine.cs \
                     tools/Dsr.Qgs/Trend/TrendWriter.cs \
                     tools/Dsr.Qgs/Cli/ReportRenderer.cs \
                     tools/Dsr.Qgs/Program.cs \
                     .qgs/suppressions.json
```

Result: v1 is restored exactly. IEG v2, `src/`, and the existing test
estate remain byte-identical throughout.

## G. Cardinal-rule compliance (CLAUDE.md §C)

| Rule | Compliance |
|------|------------|
| Dependencies flow inward | ✅ QGS still has zero `Dsr.Architecture.*` references. |
| Provider concepts in provider projects | ✅ no EF/Mongo/Dapper/Redis types. |
| Public API is wire protocol | ✅ no public framework API touched. JSON schema bumped 1 → 2 with additive-only fields. |
| Cross-provider parity | ✅ N/A. |
| Deprecations are pipelines | ✅ no deprecations introduced. |

## H. What this delivery is NOT

* Not a redesign — the v1 component map and data contracts are intact.
* Not a feature push — the changes are stabilization (UNKNOWN bias,
  drift, suppression precision).
* Not a CI flip — the gate's exit-code semantics and the
  `qgs.yml` workflow are unchanged.
* Not a probabilistic system — every decision and recommendation is
  derived from a fixed template or a pure function of inputs.
