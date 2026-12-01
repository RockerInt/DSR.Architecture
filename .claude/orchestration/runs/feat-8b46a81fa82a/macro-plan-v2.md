# Macro Plan

## 1. Feature Decomposition
- Like-for-like anti-drift score check (criterion a)
  - Define the comparison set: files scored in both the prior baseline and the proposed baseline (the intersection).
  - Score that set on both sides with the existing global weighting, with no second copy of the formula (single-formula principle from FS-QGS-FORMULA).
  - Make the decision with integer arithmetic only. Use the four weights scaled by 10 (10, 6, 3 and 0, from the highest rating to the lowest) and compare the prior and proposed means by cross-multiplication of the integer sums with the file counts. There is no tolerance and no floating point in the decision. Display scores may stay decimal.
  - Replace the comparison of the proposed global score with the prior recorded global score. The new rule is that the like-for-like score must not drop.
  - Accept files that enter the scored set (former failures, formerly suppressed files, new files) at any rating.
  - State the reachability fact: because the per-file downgrade refusal runs first, and rating rank and weight move in the same direction, a like-for-like drop cannot be reached through the full rule. The check stays as a defence-in-depth invariant and is tested at the level of the score-decision function, not through the full rule.
- Keep the existing refusals (criterion b)
  - A per-file downgrade among files scored on both sides is still refused.
  - The existing new-lowest-rating condition and the new-genuine-failure condition still refuse, with unchanged meaning.
- Comparability guard (empty intersection)
  - An empty intersection is allowed only at bootstrap, meaning the prior baseline is absent or has no scored files.
  - In every other case an empty intersection refuses with "no comparable files". The refusal names the prior scored count, the proposed scored count and the entering and leaving counts.
- Track scored-set membership (criteria c, d)
  - Count the files entering and leaving the scored set. Net growth is entering minus leaving, and is reported separately from both.
  - Report each leaving file with its cause:
    - deleted: accepted;
    - became a failure: a genuine failure is already refused by the new-genuine-failure condition;
    - suppressed: accepted, because suppressions have their own expiring process.
  - Leaving files are reported and never refused by the membership step itself (an accepted trade-off, see §4.1).
- Evolve the baseline sidecar metadata (criterion c)
  - Keep the global last score. Add the like-for-like score and the entering and leaving counts.
  - The committed v1 sidecar on main (written at 28eaf6e, without the new fields) must still load.
- Conceptual phasing
  - Phase 1: membership partition, leaving-cause classification, the comparability guard and integer like-for-like scoring, all as pure decision logic.
  - Phase 2: the anti-drift decision rewired to use it.
  - Phase 3: the sidecar schema extended with backward reads.
  - Phase 4: the `baseline update` command reports both scores, the membership counts and each leaving file with its cause.
- Post-merge outcome (criterion e)
  - The QGS run on green main refreshes the baseline by itself, with no force flag and no manual edit.

## 2. Modules Involved
- None under `src/`. No framework project is touched.
- Dsr.Qgs (the quality-gate tool, outside the solution) is involved because its anti-drift rule, sidecar metadata model and `baseline update` command carry the change. The strict gate and the regression detector inside Dsr.Qgs are not modified (see §4.3).
- Dsr.Qgs.Tests (the tool's test project, outside the solution) is involved because the behaviour required by criterion d, the comparability guard and the score-decision invariant are verified here.
- Dsr.Ieg is not involved. It is read-only, and its report is consumed unchanged.

## 3. Data Flow
`baseline update` runs on green main. It loads three things:
- the prior baseline (the per-file rating map, which is the authoritative prior side of the comparison);
- the prior sidecar metadata (the global last score, read for reporting and continuity only);
- the current IEG report, after the existing exclusions and suppressions.

From the report it builds the proposed scored set and the proposed per-file ratings. Membership is then partitioned three ways against the prior map:
- **Intersection:** scored on both sides.
- **Entering:** scored only in the proposed set.
- **Leaving:** scored only in the prior set. Each leaving file is classified as deleted, became a failure, or suppressed.

The anti-drift rule then evaluates, in order:
1. Comparability. An empty intersection refuses with "no comparable files" and names the counts, unless this is a bootstrap (prior baseline absent or with no scored files).
2. Per-file downgrades in the intersection (the existing regression detection, unchanged and shared with the strict gate). Any downgrade refuses.
3. The new-lowest-rating and new-genuine-failure conditions, as today. A leaving file that became a genuine failure is refused here.
4. The like-for-like score. The integer weighted sum of the intersection under the prior ratings is compared with the integer weighted sum under the proposed ratings, by cross-multiplication with the file counts. A drop refuses. Because step 2 already refuses every downgrade, this step cannot refuse when reached through the full rule. It is a defence-in-depth invariant.

Entering files never refuse. Leaving files that were deleted or suppressed are reported with their cause and accepted.

If the update is accepted, the proposed baseline is written. The sidecar is rewritten with the global score (same formula as today, decimal), the like-for-like score (decimal for display, derived from the integer sums) and the entering and leaving counts. The workflow commits both data files.

For the refused main run, the orchestrator executed the comparison. It compared the baseline on main (sha 28eaf6e) with a full-tree IEG report regenerated on main 6851d27, whose `src/` is identical to the refused run's ee19917, using the workflow's command and after the existing exclusion:
- Prior scored 359. Proposed scored 411 (7 failures, all of them projects without a test project and all already genuine failures in the prior baseline, so the new-genuine-failure condition does not fire).
- Intersection 359 (every prior file). Entering 52. Leaving 0. The net growth of 52 is entirely entering. There is no leaving file to classify by cause.
- The 52 entering files by origin:
  - 41 were genuine failures in the prior baseline (for example the EF project files now referenced by a test project);
  - 11 were suppressed (Kafka and Dapper).
  - 46 of the 52 entered at the lowest rating.
- Intersection: 0 downgrades and 21 upgrades.
- Like-for-like integer sums over the 359 files: prior 1311, proposed 1398 (display 36.52 -> 38.94).
- Global display score: 36.52 -> 34.82.

Under the revised rule this update is accepted. The comparability check passes, there are no downgrades, the existing refusals do not fire and the like-for-like score rises, even though the global score falls. Because the intersection is the whole prior set, the like-for-like prior side (36.52) equals the prior global score, so the two prior figures reconcile for this case.

## 4. Risks
### 4.1 Architecture Risks
- **Leaving-file blind spot.** A file that leaves the scored set is excluded from the intersection, so a quality drop caused by a file leaving does not show in the like-for-like score. The mitigation is cause classification:
  - deleted files are accepted;
  - files that became genuine failures are refused by the existing condition;
  - suppressed files are accepted, because suppressions expire through their own process.
  - Residual gap: a file that becomes a non-genuine (environmental) failure is not covered by the new-genuine-failure condition. It is reported under "became a failure" but is not refused, which is unchanged from today. In the main data no file left the scored set, so the gap has no current instance.
- **Unreachable like-for-like drop.** Rating rank and score weight move in the same direction. With the downgrade refusal evaluated first, the like-for-like check can never refuse through the full rule. It is kept on purpose as a defence-in-depth invariant, guarding against future changes to the weights or the rank order, and it is verified at the score-decision function level. The risk is that someone reads it as independent protection. The plan states that it is not.
- **Arithmetic determinism.** Resolved by design. The decision uses integer sums with weights scaled by 10 and cross-multiplication, with no tolerance and no floating point, so an unchanged intersection always compares equal. The remaining risk is that the integer weights drift from the single weighting. They must be derived from the one weight definition and not kept as a second, independent table.
- **Prior-source consistency.** The like-for-like prior side comes from the prior baseline's per-file map, not from the sidecar's global score. If the two prior artifacts were written at different commits, the global and like-for-like figures reported together may not reconcile. Only the per-file map drives the decision. For the main data they do reconcile (see §3).
- **Degenerate intersection.** Resolved by the comparability guard. An empty intersection passes only at bootstrap and otherwise refuses with "no comparable files", naming the counts. A small but non-empty intersection gets no special rule: the downgrade and like-for-like checks apply as usual, and the membership counts make its size visible.
- **Sidecar schema evolution.** The loader is strict today (exact version, all properties required). A version bump or a new required field that rejects the committed v1 file would make `baseline update` fail on main, which would block criterion e. New fields must be optional when read, or v1 must explicitly stay readable.
- **Gate coupling.** Regression detection is shared with `qgs gate` and `baseline diff`. Any change to its verdicts would silently change the strict gate and Gate 5, which are out of scope. Those code paths are not modified (see §4.3).

### 4.2 Testing Risks
- The "exact main case" (global 36.52 -> 34.82 with no downgrades) must be reproduced faithfully enough that the global score really falls while the like-for-like score holds. The fixture should match the executed composition: an intersection equal to the whole prior set, 52 entering files from former failures and suppressions, mostly at the lowest rating, and no leaving files. A simplified fixture could pass without exercising the original refusal.
- The like-for-like drop required by criterion d cannot be reached through the full rule. It must be exercised at the score-decision function level, and the test must not weaken or bypass the downgrade refusal to make a drop reachable.
- Leaving-file reporting must be exercised for each cause (deleted, became a failure, suppressed). The genuine-failure case must show a refusal, and the other two must show the file reported and accepted.
- The comparability guard needs both sides covered: bootstrap is accepted (no prior baseline, or a prior with no scored files), and a non-bootstrap empty intersection is refused with the counts named.
- The integer decision must be shown to give equality on an unchanged intersection, with no tolerance involved.
- Backward loading of the committed v1 sidecar must be verified against its real shape. A hand-built approximation could pass while the real file fails.
- Criterion e (self-refresh on main after merge) cannot be verified inside this run. It is proven only by the next QGS run on main, so the run closes with that criterion still waiting on post-merge evidence (§R.4: green checks are not proof of the contract).
- Unchanged strict-gate behaviour needs evidence that the regression-detection verdicts did not move, not just that the new paths are exercised. The primary evidence is the diff check in §4.3.

### 4.3 Governance Risks
- **C.1:** none. No `<ProjectReference>` in `src/` changes, and the tooling stays outside the solution. This agrees with the architect.
- **C.2:** none. No provider types are involved. Agrees with the architect.
- **C.3:** none. Dsr.Qgs is not a shipped package and the surface delta is none. The sidecar is an internal data contract, kept compatible with old files under criterion c. Agrees with the architect.
- **C.4:** none. No persistence abstraction changes. Agrees with the architect.
- **C.5:** none. Nothing is deprecated, and the global last score stays alongside the new fields. Agrees with the architect.
- **Pipeline exception and self-grading.** The maintainer's written exception (§I.5, 2026-12-01, this run only) lets the implementer and tester edit the gate tool that Gate 5 then runs. The run therefore changes the tool that judges it. Three conditions contain this:
  - The strict gate and the regression detector are unchanged. The auditor verifies this on the diff at Gate 4: there must be no changes to those code paths, and any change there is a finding.
  - The scoring weights and the global formula stay unchanged in behaviour.
  - The exception does not extend to Dsr.Ieg, workflows, `.qgs/` data files or `src/`.
- **Baseline integrity.** No force flag and no manual edit of the baseline or sidecar (§Commands: the baseline is updated only by CI on green main). Every path that writes the baseline must stay CI-driven.
- **Change level.** §B L2, as classified by the delegated approver and accepted by the maintainer. The change is tooling-internal behaviour with no framework public surface. It is not a recovery defect fix under §R.2: no REL-NNN entry is cited, and none is needed because no `src/` contract is affected. Gate 1 is the maintainer's manual approval, because delegation was revoked after the escalation.

## 5. Strategic Options
- **Option A: integer like-for-like score over the intersection, sharing the single weighting, with a comparability guard, leaving-cause reporting, and the sidecar extended through optional fields at the current schema version.** Trade-offs: meets criteria a–d directly, keeps one weighting, is deterministic without a tolerance, and reads old v1 files without a version gate. The cost is a sidecar whose version number no longer fully describes its shape.
- **Option B: same decision logic as A, but bump the sidecar schema to a new version and give the loader explicit v1 compatibility.** Trade-offs: the versioning is explicit and self-documenting, but the loader becomes more complex. Getting the compatibility path wrong breaks `baseline update` on main and blocks criterion e.
- **Option C: drop the score check and rely only on the per-file downgrade check (which the architect shows is equivalent).** Trade-offs: simplest, and no redundant signal. It does not satisfy criterion a as written and removes a defence-in-depth invariant the maintainer asked to keep, so it is rejected.
- **Option D: keep the global comparison and adjust the prior score for set growth.** Trade-offs: no new membership concept, but the adjustment is heuristic and still not like-for-like. It contradicts the single-formula principle and does not meet criterion a. Rejected.

## 6. Recommended Path
- **Primary: Option A.**
  - Partition the scored set into intersection, entering and leaving, and classify each leaving file by cause (deleted, became a failure, suppressed).
  - Decide in this order:
    1. comparability: an empty intersection refuses with "no comparable files" and the counts, except at bootstrap;
    2. downgrades;
    3. the existing refusals;
    4. the like-for-like score, compared as integer sums with weights scaled by 10 by cross-multiplication, with no tolerance and no floating point.
  - Document the like-for-like check as unreachable through the full rule and keep it as a defence-in-depth invariant, tested at the score-decision function level.
  - Report leaving files with their cause. Deleted and suppressed files are accepted. Files that became genuine failures are refused by the existing condition.
  - Extend the sidecar with optional fields at the current version, so the committed v1 file loads unchanged. Display scores stay decimal.
  - Leave the strict gate and the regression detector untouched. The auditor confirms on the diff that those code paths are unchanged.
  - Priority order (§D): correctness of the ratchet comes first, then compatibility of the existing sidecar, then consistency with the single weighting.
- **Fallback: Option B.** Use it if the maintainer wants the sidecar shape change to carry an explicit version. In that case the backward-load requirement for the committed v1 file becomes a hard condition before Gate 5.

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

## Revision Log
- R1 — Applied the maintainer's feedback 1 to 5 and the L2 classification. Changes: §3 uses the executed main data (intersection 359, entering 52 = 41 former genuine failures + 11 formerly suppressed, leaving 0, integer like-for-like 1311 -> 1398) and separates net growth from entering; leaving files are reported per cause (deleted and suppressed accepted, became a genuine failure refused); the plan states that a like-for-like drop is unreachable through the full rule and keeps it as a defence-in-depth invariant tested at the score-decision function level; an empty intersection is allowed only at bootstrap and otherwise refused with "no comparable files" and the counts; the decision uses integer sums with weights scaled by 10 and cross-multiplication, which removes v1's tolerance alternative at the maintainer's direction; v1's "near-empty intersection" clause is removed because the maintainer defined only the empty case (a non-empty intersection uses the normal checks); the strict gate and regression detector are stated as unchanged, with the auditor verifying this on the diff; §4.3 records L2 and the maintainer's manual Gate 1. The residual environmental-failure gap is flagged and stays as in v1 (reported, not refused). The embedded ## Architecture section is unchanged.
