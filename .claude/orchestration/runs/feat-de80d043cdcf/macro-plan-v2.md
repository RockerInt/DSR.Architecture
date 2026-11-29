# Macro Plan

## 1. Feature Decomposition
- Always compare the public API in the release preflight
  - Remove the short-circuit. A difference in the assembly layout (lib, ref, analyzers) no longer stops the public API comparison.
  - The API comparison runs for every assembly pair that the pairing step produces.
- Pair assemblies across target frameworks
  - Within each asset root, pair assemblies by file name, case-insensitively, when they sit under the same TFM folder on both sides.
  - When the TFM set of a root changes, also pair each dropped published TFM with the repo TFM that replaces it. The replacement is the lowest repo TFM that is not lower than the dropped one, or otherwise the highest repo TFM. The reason text states the chosen pairing.
  - Every API-difference reason names both paths that were compared.
- Classify target framework changes
  - A dropped TFM gets its own reason, "target framework <tfm> dropped". It is a consumer break and makes the package CONFLICT on its own.
  - An added TFM gets an informational reason, "target framework <tfm> added (informational)". It never makes the package CONFLICT on its own.
- Account for one-sided assemblies
  - An assembly file name with no counterpart in any TFM of its root is reported as "assembly removed: <path>" or "assembly added: <path>". Both are CONFLICT.
  - Coverage invariant: every assembly path of both packages ends up in a compared pair or in one of those lines. Nothing is silently skipped.
  - The offline self-test asserts this coverage invariant for every fixture case: for each case, every assembly path of both the repo and the published package must appear in a compared pair or in an "assembly removed:" or "assembly added:" line, as criterion (4) requires.
- Replace the coarse layout reasons (this resolves the architect's open decision, see §6)
  - The finer reasons above replace the existing all-or-nothing "asset folders differ" and "assembly set differs" reasons.
  - A residual folder reason is kept only for folder differences that no TFM change or assembly line explains.
- Carry the new reason lines through every report: the JSON report, the Markdown report and the job summary.
- Extend the offline fixtures with cases (a) to (e) from the FeatureSpec. The 32 existing cases stay unchanged.
- Re-validate against the live feed
  - Run the live dry run and confirm the counts are unchanged (22 / 15 / 0 / 7).
  - Confirm the three affected packages now show their real API differences.
  - Regenerate the "Release conflict members" page from the real report.
  - Closure condition for the FeatureSpec "CI" criterion: every existing CI check passes on the PR, including 'Release preflight (dry run)', 'Release wiring check' and 'Governance docs check'. The publish workflow is not changed, enabled or run.

## 2. Modules Involved
- None under src/. No project under src/ is involved, and no package, csproj or public surface changes.
- Outside src/, the only things involved are the release tooling (the preflight comparison, the package model it reads, the report writers and the offline self-test) and its release fixtures. These sit outside the solution and are not shipped.

## 3. Data Flow
1. The release run discovers the 22 packable repo packages, builds them, and fetches the published counterpart of each from the feed. In the self-test the feed is the offline stub.
2. For each repo/published pair, the package model already gives the sorted assembly paths and asset folders under the lib, ref and analyzers roots.
3. The comparison:
   1. Compares dependencies, as today.
   2. Breaks each assembly path into root, TFM segment and file name.
   3. Works out the dropped and added TFMs for each root.
   4. Builds the pair set: same-TFM pairs first, then cross-TFM pairs for each dropped TFM and its chosen replacement.
   5. Collects the leftover one-sided assemblies.
4. Each pair is extracted and dumped with the in-box metadata-based API dumper, and the member diff is computed, as today. The reasons now carry both compared paths.
5. The reasons are assembled:
   - Dependency reasons.
   - TFM dropped reasons (CONFLICT).
   - TFM added reasons (informational, not CONFLICT).
   - Assembly removed or added reasons (CONFLICT).
   - A residual folder reason, if any (CONFLICT).
   - API-difference and member lines (CONFLICT).
6. Classification:
   - CONFLICT if any reason other than an informational one is present.
   - IDENTICAL if there are no reasons or only informational ones.
   - NEW if nothing is published.
7. The JSON report, the Markdown report and the job summary render all reason lines, the informational ones included. The verdict and exit code follow from the classifications, as today.
8. The live dry run's real report is the only source for the regenerated "Release conflict members" page.

## 4. Risks
### 4.1 Architecture Risks
- **Classification semantics change.** Today every reason is CONFLICT. Adding an informational reason class brings in a CONFLICT/informational distinction. If that distinction leaks inconsistently into the verdict, the JSON or the summary, an otherwise equivalent package can be misclassified. The distinction must live in one place that all three outputs consume.
- **Overlap with the existing coarse reasons.** If the "asset folders differ" and "assembly set differs" reasons stay unconditional, fixture case (d) cannot be IDENTICAL, and case (b) cannot avoid redundant layout lines. If they are dropped outright, a folder-only difference that no TFM change or assembly explains could go unreported. See §6 for the resolution.
- **The analyzers root does not hold TFMs.** Its first segment (for example "dotnet") is not a framework moniker. Treating that segment as the "TFM" for pairing is enough, but the "target framework ... dropped/added" wording would be misleading for that root. The reason wording has to stay accurate per root.
- **TFM ordering.** "Lowest repo TFM not lower than the dropped one" needs a version-aware order of moniker strings: net9.0 sorts before net10.0, which plain string order gets wrong. A wrong order silently picks the wrong replacement pair.
- **A cross-TFM pair can also hit a same-TFM pair.** When one published TFM is dropped and another is kept, the same file name can appear in both a same-TFM and a cross-TFM comparison. The member lines must not be double-counted or contradict each other.

### 4.2 Testing Risks
- **Existing cases.** The 32 existing fixture cases must stay unchanged and passing.
  - The existing TFM-move-with-same-API case keeps its CONFLICT expectation through the new "dropped" reason.
  - No existing case asserts the old coarse reason text, but any case that depends on a folder-only difference must still classify the same way.
- **Live dry run against nuget.org.**
  - The live run depends on what is currently published. If the feed changes, the 22 / 15 / 0 / 7 counts or the member lists could drift for reasons unrelated to this change.
  - The FeatureSpec asks for any difference to be recorded, not hidden.
  - The four CONFLICT packages that were already compared must keep exactly their PR #11 member lists. That is the regression signal for the pairing change.
- **Independent cross-check.** The expected member lists for TryCatch, Utilities and Infrastructure.Provider come from an independent check run on 2026-11-29. A mismatch has to be investigated rather than accepted as the new baseline.

### 4.3 Governance Risks
- None. I agree with the Pipeline Architect's Cardinal Rule Review.
  - C.1: no project reference changes.
  - C.2: no abstraction package is touched.
  - C.3: there is no surface delta, and the guard on the wire protocol gets stronger, because a dropped TFM is now named as a consumer break.
  - C.4: provider-neutral tooling.
  - C.5: the change only reports existing `[Obsolete]` additions.
- Scope guard: the FeatureSpec forbids changes to src/, tests/, workflows and the publish workflow. The live run must use the existing dry-run job only.

## 5. Strategic Options
- **Option A: keep both coarse reasons as they are and add the new reasons next to them.**
  - Trade-offs: smallest diff, and the existing wording is kept.
  - It cannot meet criterion (5)(d): an added-only TFM would still produce a CONFLICT folder line.
  - Case (b) carries redundant layout lines.
  - Rejected.
- **Option B: replace both coarse reasons entirely with the TFM and assembly reasons.**
  - Trade-offs: the simplest and cleanest output, and it meets (b) and (d).
  - A difference in non-assembly asset folders that no TFM change explains (for example a new subfolder holding only non-dll files under an existing TFM) would no longer be reported. That is a silent loss of a CONFLICT signal.
- **Option C: replace the coarse reasons with the TFM and assembly reasons, and keep one residual folder reason for differences nothing else explains.**
  - Trade-offs: meets (b) and (d), keeps today's folder-level CONFLICT sensitivity for edge cases, and follows the "never silently skip" intent of criterion (4).
  - Costs a little more reasoning about which folders an added or dropped TFM accounts for.
- **Option D: keep the coarse reasons, but downgrade them to informational.**
  - Trade-offs: keeps the old wording.
  - It weakens the folder-only CONFLICT signal and duplicates the new lines.
  - Rejected for added clutter with no benefit.

## 6. Recommended Path
- **Primary: Option C.**
  - Remove the early return and pair assemblies by root and file name, with the stated cross-TFM replacement rule.
  - Emit "target framework <tfm> dropped" as CONFLICT, "target framework <tfm> added (informational)" as informational, and "assembly removed/added: <path>" as CONFLICT.
  - Make every API-difference reason name both compared paths.
  - Replace both "asset folders differ" and "assembly set differs" with these finer reasons.
  - Keep a single residual folder-difference reason (CONFLICT) only for folders that no dropped or added TFM explains. This is why case (d) comes out IDENTICAL, why case (b) carries only the two TFM lines, and why no folder difference is ever silently lost.
  - Define the informational/CONFLICT distinction once and use it in the verdict, the JSON, the Markdown and the job summary.
  - Phasing, conceptually:
    1. Comparison semantics and the fixtures (a) to (e), with the existing 32 cases unchanged. In this phase the offline self-test asserts the coverage invariant for every fixture case: every assembly path of both packages appears in a compared pair or in an "assembly removed:" or "assembly added:" line (criterion (4)).
    2. The live dry-run confirmation.
    3. Regenerating the member-list page from the real report.
- **Fallback: Option B** (replace the coarse reasons entirely, with no residual folder reason). Use it if keeping a residual folder reason makes criterion (5)(b) or (d) ambiguous, or if review finds that the build cannot produce folder-only differences outside TFM changes. Record the dropped folder-level signal as a known limitation in the release plan.

## Architecture

### 1. Domain Impact
- No domain aggregate or value object is affected. Under the FeatureSpec scope, no file under src/ or tests/ changes.
- Release tooling model (`PackageInfo` in /Users/jjimenez/Code/DSR.Architecture/.github/scripts/release/graph.py, with `assembly_paths` and `asset_folders`). The shape it carries today is enough. Pairing by asset root, TFM and file name can be worked out from the existing `assembly_paths`, so no new field is required on this model.
- Release verdict semantics (`compare()` in /Users/jjimenez/Code/DSR.Architecture/.github/scripts/release/preflight.py, around lines 163-187). These change:
  - The early return after "assembly set differs" is removed.
  - The new reasons are: TFM dropped (CONFLICT), TFM added (informational, not CONFLICT), assembly removed or added (CONFLICT), and API differences that name both compared paths.
  - The overlap between the existing "asset folders differ" and "assembly set differs" reasons and the new TFM reasons needs a decision. With both kept, fixture case (d) cannot be IDENTICAL. The existing line 173 emits a CONFLICT-bearing reason on any folder-set difference, which includes a TFM that was only added.
- Release report contract (report.py: JSON, Markdown, job summary) gains the new reason lines. This is a tooling artifact contract, not a NuGet public surface.

### 2. Layer Boundaries
- Layers touched: None of Domain, Specifications, Persistence.Abstractions, Application or Infrastructure. Only the out-of-solution release tooling (.github/scripts/release/) and its fixtures (.github/scripts/fixtures/release/) change.
- Direction of flow: Unchanged and not applicable. The tooling reads built and published .nupkg artifacts and runs ApiDump (in-box System.Reflection.Metadata) over them as an external observer. No `<ProjectReference>` is added or changed, so the ci.yml `dependency-direction` job is unaffected.

### 3. Leakage Risks
- None. The change adds no EF, Mongo, Dapper or Redis types to any abstraction package. Per the FeatureSpec, ApiDump.cs keeps using only in-box System.Reflection.Metadata.

### 4. Cardinal Rule Review
- C.1: PASS — no project reference or src/ dependency changes.
- C.2: PASS — no abstraction package is touched.
- C.3: PASS — public_surface_delta is none, and the change makes the comparison that guards the wire protocol more accurate: TFM moves that hid API differences, and dropped TFMs as consumer breaks, are now reported.
- C.4: PASS — no persistence abstraction changes. The tooling treats all packages the same, whatever their provider.
- C.5: PASS — no `[Obsolete]` is added. The change only reports existing `[Obsolete]` additions (TryCatch, Utilities) to the release plan, which strengthens the deprecation pipeline.

### 5. Known-Debt Interaction
- N — None. This change does not touch any item under `Known Architectural Debt`. It also does not extend RELEASE-001 or GOVDOCS-002 in ARCHITECTURE_BACKLOG.md, which the FeatureSpec lists as out of scope.

## Revision Log
- R1 — Applied macro-approver Required Revisions on v1: §1 "Account for one-sided assemblies" and §6 phase 1 now say the offline self-test asserts the coverage invariant for every fixture case (criterion (4)). §1 "Re-validate" now has a closure condition for the FeatureSpec "CI" criterion: every existing CI check passes on the PR, naming 'Release preflight (dry run)', 'Release wiring check' and 'Governance docs check', and the publish workflow is not changed, enabled or run. §4.3 now says "the publish workflow" instead of the file name (contracts §2: no paths outside Architecture). Nothing was removed, and `## Architecture` is unchanged.
