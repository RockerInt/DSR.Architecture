# Macro Plan

## 1. Feature Decomposition
- Like-for-like anti-drift score check (criterion a)
  - Define the comparison set: files scored in both the prior baseline and the proposed baseline.
  - Score that set on both sides with the existing global weighting, with no second copy of the formula (single-formula principle from FS-QGS-FORMULA).
  - Replace the comparison of the proposed global score with the prior recorded global score. The new rule is that the like-for-like score must not drop.
  - Accept files that enter the scored set (former failures, formerly suppressed files, new files) at any rating.
- Keep the existing refusals (criterion b)
  - A per-file downgrade among files scored on both sides is still refused.
  - The existing new-lowest-rating condition and the new-genuine-failure condition still refuse, with unchanged meaning.
- Track scored-set membership (criteria c, d)
  - Count the files entering and leaving the scored set.
  - Report leaving files and do not refuse them (an accepted trade-off, see §4.1).
- Evolve the baseline sidecar metadata (criterion c)
  - Keep the global last score. Add the like-for-like score and the entering and leaving counts.
  - The committed v1 sidecar on main (written at 28eaf6e, without the new fields) must still load.
- Conceptual phasing
  - Phase 1: membership and like-for-like scoring as pure decision logic.
  - Phase 2: the anti-drift decision rewired to use it.
  - Phase 3: the sidecar schema extended with backward reads.
  - Phase 4: the `baseline update` command reports both scores and the membership counts.
- Post-merge outcome (criterion e)
  - The QGS run on green main refreshes the baseline by itself, with no force flag and no manual edit.

## 2. Modules Involved
- None under `src/`. No framework project is touched.
- Dsr.Qgs (the quality-gate tool, outside the solution) is involved because its anti-drift rule, sidecar metadata model and `baseline update` command carry the change.
- Dsr.Qgs.Tests (the tool's test project, outside the solution) is involved because the behaviour required by criterion d is verified here.
- Dsr.Ieg is not involved. It is read-only, and its report is consumed unchanged.

## 3. Data Flow
`baseline update` runs on green main. It loads three things:
- the prior baseline (the per-file rating map, which is the authoritative prior side of the comparison);
- the prior sidecar metadata (the global last score, read for reporting and continuity only);
- the current IEG report, after the existing exclusions and suppressions.

From the report it builds the proposed scored set and the proposed per-file ratings. Membership is then partitioned three ways against the prior map:
- **Intersection:** scored on both sides.
- **Entering:** scored only in the proposed set.
- **Leaving:** scored only in the prior set.

The anti-drift rule then evaluates, in order:
1. Per-file downgrades in the intersection (the existing regression detection, unchanged and shared with the strict gate). Any downgrade refuses.
2. The new-lowest-rating and new-genuine-failure conditions, as today.
3. The like-for-like score: the intersection scored with the prior ratings, compared with the intersection scored with the proposed ratings. A drop refuses.

Entering files never refuse. Leaving files are counted and reported.

If the update is accepted, the proposed baseline is written. The sidecar is rewritten with the global score (same formula as today), the like-for-like score and the entering and leaving counts. The workflow commits both data files.

For the refused main run this means: 52 files entered (359 -> 411 scored), the intersection had no downgrades, the like-for-like score held, and the update is accepted even though the global score fell from 36.52 to 34.82.

## 4. Risks
### 4.1 Architecture Risks
- **Leaving-file blind spot.** A file that leaves the scored set is excluded from the intersection, so a quality drop caused by a file leaving does not show in the like-for-like score. Only genuine failures are refused. Environmental or suppressed exits are only reported. The spec accepts this trade-off, and the plan states it explicitly rather than hiding it.
- **Redundant signal.** The architect notes that rating rank and score weight move in the same direction. With zero downgrades in the intersection, the like-for-like score cannot drop, so the check is a defensive restatement of the downgrade check. The risk is false confidence that it adds independent protection. It is still required by criterion a and costs little.
- **Floating-point comparison.** An unchanged intersection must produce an equal score on both sides. A strict comparison with rounding noise could refuse a valid refresh and repeat the failure this spec fixes. The comparison has to be deterministic, either using the same arithmetic path on both sides or an explicitly defined tolerance.
- **Prior-source consistency.** The like-for-like prior side comes from the prior baseline's per-file map, not from the sidecar's global score. If the two prior artifacts were written at different commits, the global and like-for-like figures reported together may not reconcile. Only the per-file map should drive the decision.
- **Degenerate intersection.** An empty or near-empty intersection (first baseline, mass rename) needs defined behaviour so the rule neither crashes nor passes vacuously without that being reported.
- **Sidecar schema evolution.** The loader is strict today (exact version, all properties required). A version bump or a new required field that rejects the committed v1 file would make `baseline update` fail on main, which would block criterion e. New fields must be optional when read, or v1 must explicitly stay readable.
- **Gate coupling.** Regression detection is shared with `qgs gate` and `baseline diff`. Any change to its verdicts would silently change the strict gate and Gate 5, which are out of scope.

### 4.2 Testing Risks
- The "exact main case" (global 36.52 -> 34.82 with no downgrades) must be reproduced faithfully enough that the global score really falls while the like-for-like score holds. A simplified fixture could pass without exercising the original refusal.
- Backward loading of the committed v1 sidecar must be verified against its real shape. A hand-built approximation could pass while the real file fails.
- Criterion e (self-refresh on main after merge) cannot be verified inside this run. It is proven only by the next QGS run on main, so the run closes with that criterion still waiting on post-merge evidence (§R.4: green checks are not proof of the contract).
- Unchanged strict-gate behaviour needs evidence that regression-detection verdicts did not move, not just that the new paths are exercised.

### 4.3 Governance Risks
- **C.1:** none. No `<ProjectReference>` in `src/` changes, and the tooling stays outside the solution. This agrees with the architect.
- **C.2:** none. No provider types are involved. Agrees with the architect.
- **C.3:** none. Dsr.Qgs is not a shipped package and the surface delta is none. The sidecar is an internal data contract, kept compatible with old files under criterion c. Agrees with the architect.
- **C.4:** none. No persistence abstraction changes. Agrees with the architect.
- **C.5:** none. Nothing is deprecated, and the global last score stays alongside the new fields. Agrees with the architect.
- **Pipeline exception and self-grading.** The maintainer's written exception (§I.5, 2026-12-01, this run only) lets the implementer and tester edit the gate tool that Gate 5 then runs. The run therefore changes the tool that judges it. Two conditions contain this:
  - The strict gate verdict logic and the scoring weights are out of scope and must stay byte-for-byte unchanged in behaviour.
  - The exception must not extend to Dsr.Ieg, workflows, `.qgs/` data files or `src/`.
- **Baseline integrity.** No force flag and no manual edit of the baseline or sidecar (§Commands: the baseline is updated only by CI on green main). Every path that writes the baseline must stay CI-driven.
- **Change level.** This is tooling-internal behaviour with no framework public surface, so it is effectively §B L1/L2 for the tool. It is not a recovery defect fix under §R.2: no REL-NNN entry is cited, and none is needed because no `src/` contract is affected.

## 5. Strategic Options
- **Option A: like-for-like score over the intersection, sharing the global weighting, with the sidecar extended through optional fields at the current schema version.** Trade-offs: meets criteria a–c directly, keeps one formula, and reads old v1 files without a version gate. The cost is a sidecar whose version number no longer fully describes its shape.
- **Option B: same decision logic as A, but bump the sidecar schema to a new version and give the loader explicit v1 compatibility.** Trade-offs: the versioning is explicit and self-documenting, but the loader becomes more complex. Getting the compatibility path wrong breaks `baseline update` on main and blocks criterion e.
- **Option C: drop the score check and rely only on the per-file downgrade check (which the architect shows is equivalent).** Trade-offs: simplest, and no redundant signal. It does not satisfy criterion a as written and removes a defensive check, so it is rejected.
- **Option D: keep the global comparison and adjust the prior score for set growth.** Trade-offs: no new membership concept, but the adjustment is heuristic and still not like-for-like. It contradicts the single-formula principle and does not meet criterion a. Rejected.

## 6. Recommended Path
- **Primary: Option A.**
  - Partition the scored set into intersection, entering and leaving.
  - Decide in this order: downgrade, then the existing refusals, then a deterministic like-for-like score that reuses the single weighting.
  - Report leaving files and do not refuse them.
  - Extend the sidecar with optional fields at the current version, so the committed v1 file loads unchanged.
  - Leave regression detection and the strict gate untouched.
  - Priority order (§D): correctness of the ratchet comes first, then compatibility of the existing sidecar, then consistency with the single formula.
- **Fallback: Option B.** Use it if maintainers want the sidecar shape change to carry an explicit version. In that case the backward-load requirement for the committed v1 file becomes a hard condition before Gate 5.

## Architecture

### 1. Domain Impact
- Baseline (`tools/Dsr.Qgs/Core/Baseline.cs`): no change to its record shape or the `baseline.json` contract. Its per-file `TierByFile` map becomes the prior side of the like-for-like comparison, so it is read in a new way but its shape stays the same.
- BaselineDriftRule (`tools/Dsr.Qgs/Core/BaselineMeta.cs`): the score condition changes from comparing the proposed global score with `prior.LastScore` to comparing scores over the intersection of the two scored sets. The new-NONE, downgrade and new-genuine-failure refusals stay the same (criteria a, b). Observation: tier rank (`TierConstants.RankOf`) and score weight move in the same direction, so with zero downgrades in the intersection the like-for-like score cannot drop. The like-for-like check is therefore a defensive restatement of the downgrade check, not an independent signal.
- BaselineMeta / BaselineMetaIo (`tools/Dsr.Qgs/Core/BaselineMeta.cs`): the sidecar schema gains likeForLikeScore and the entering/leaving counts (criterion c). The loader checks strictly for `schemaVersion == 1` and requires every property. The committed main meta (schemaVersion 1, 28eaf6e, without the new fields) must still load, so the schema has to evolve in a way that also reads old files.
- BaselineScore.SelfScore (`tools/Dsr.Qgs/Core/BaselineMeta.cs`): the global formula and weights do not change (out of scope). The like-for-like score must use the same weighting over the intersection, so the two calculations must not drift apart (the FS-QGS-FORMULA single-formula principle).
- RegressionDetector (`tools/Dsr.Qgs/Gate/RegressionDetector.cs`): it is shared with the strict gate (`qgs gate`) and `baseline diff`. Its verdicts must stay the same, because the strict gate is out of scope. It already ignores files absent from the prior `TierByFile`, so files entering at NONE (111 -> 147 in the refused run) are not flagged as new NONE. That matches criterion a.
- Scored-set membership (entering and leaving files): today, files in the prior `TierByFile` but missing from the proposed `report.Files` are not reported at all. Criteria c and d make leaving files visible. Leaving is reported, not refused. Detailed under section 3.

### 2. Layer Boundaries
- Layers touched: none of the framework layers (Domain, Specifications, Persistence.Abstractions, Application, Infrastructure). Scope is limited to `tools/Dsr.Qgs` (Core: BaselineMeta, BaselineMetaIo, BaselineDriftRule; the CLI `baseline update` path in `Program.cs`) and `tests/Dsr.Qgs.Tests`.
- Direction of flow: tooling stays outside `src/` and outside the solution. Inside the tool, flow stays CLI (`Program.cs`) -> Core (pure drift rule and meta I/O) and Gate (RegressionDetector) -> Core types. No `src/` project gains a reference to or from `tools/Dsr.Qgs`. `tools/Dsr.Ieg` stays read-only. The only cross-boundary contract is the `.qgs/baseline.meta.json` data file, which `.github/workflows/qgs.yml` (line 107) commits but does not parse.

### 3. Leakage Risks
- Gate coupling: making the drift decision like-for-like must not change `RegressionDetector` verdicts that `qgs gate` and `baseline diff` consume. The strict gate and Gate 5 (`ctx.py qgs-gate`) must keep identical behaviour.
- Leaving-file blind spot: a file that leaves the scored set (deleted, or moved to failures/suppressed) is excluded from the intersection, so a drop that comes from a file leaving would be invisible to the like-for-like score. Only the new-genuine-failure refusal catches part of this, and environmental/suppressed failures escape it. Criteria c and d make it visible (reported) but not refused. This is an accepted trade-off of the spec and should be stated explicitly.
- Prior-score source ambiguity: `prior.LastScore` in the meta is a global score over the old scored set. The like-for-like prior side can only be derived from the prior `baseline.json` `TierByFile`, not from the meta. If the two prior sources disagree (for example the meta and baseline were written at different commits), the comparison is no longer like-for-like.
- Schema compatibility: the strict `schemaVersion` check and the required-property loading in `BaselineMetaIo.LoadAsync` are the only versioning mechanism. Any version bump or new required field that rejects the committed v1 file would break `baseline update` on main, which would itself be a refusal path that blocks criterion e.

### 4. Cardinal Rule Review
- C.1: PASS — only `tools/Dsr.Qgs` and its tests change; no `<ProjectReference>` is touched in `src/`, and the CI dependency-direction check is unaffected.
- C.2: PASS — no EF Core, MongoDB, Dapper or Redis types are involved; the change is confined to QGS tooling.
- C.3: PASS — `public_surface_delta` is none; `tools/Dsr.Qgs` is not a shipped package; the meta file is an internal data contract that must keep reading old files (criterion c).
- C.4: PASS — no persistence abstraction changes; `providers` is empty.
- C.5: PASS — no `[Obsolete]` or deprecation; the global `lastScore` field stays alongside the new fields and is not removed.

### 5. Known-Debt Interaction
- N — None. The change is QGS tooling and does not touch any item under `Known Architectural Debt` in `CLAUDE.md` §J. The REL-* register is unaffected: this run unblocks the post-FS-REL-01a baseline refresh but changes no `src/` behaviour.
