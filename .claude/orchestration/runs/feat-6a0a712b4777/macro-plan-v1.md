# Macro Plan

## 1. Feature Decomposition
- Make the Defect Register machine-readable for releases (criterion a)
  - Add an "Affected packages" column to the summary table, filled for every REL entry with exact NuGet package ids, or the literal `none` for repo-only and process entries.
  - Make each entry's Component line agree with its new column value.
  - Keep the existing known-defects assertion tooling working with the wider table. It finds columns by header name and also checks the column count.
- Register parser as a fail-closed contract (criterion b)
  - Read the table by header name (ID, Severity, Status, Affected packages).
  - Check package ids against the same package set that release discovery uses, so the two lists cannot drift.
  - A missing column, an unknown package id or a malformed row is a tool error (exit 1). It is never "releasable" and never "blocked".
- Release gate in the preflight (criterion c)
  - Runs after the plan is computed and before any verdict or plan output is emitted as releasable. It runs in both dry-run and real modes.
  - Blocking rule: a package in the push set is listed in an entry whose Severity is CRITICAL and whose Status contains the whole-word token REPRODUCES. PARTIAL and mixed statuses that contain the token block. FIXED, STATIC and CANNOT RUN alone do not.
  - Verdict: the existing "blocked" (exit 2), with a report line for each (package, REL-NNN, title) pair. No new verdict and no new exit code.
- Maintainer-signed exceptions (criterion d)
  - A new versioned exceptions file. It starts empty, and each entry holds (package id, package version, REL-NNN, reason, signed-off-by, date).
  - An exception applies only when package id, exact version and REL all match, and the release notes for that version list that REL as a known issue for that package and version. Both conditions are checked.
  - A new code-ownership file names the maintainer as owner of the exceptions file. None exists in the repository today.
- Verification of the gate (criterion e): the self-test cases listed in the FeatureSpec. Test design belongs to the Micro Planner.
- CI and publish behavior (criterion f)
  - The PR dry-run preflight job keeps treating exit 2 as an expected verdict, and its report shows the register blocks.
  - The publish workflow fails on a register block exactly as it does on any other block. Its preflight step already stops before the push step.
- Fitness-floor guard fails closed (criterion h, TESTING-GOVERNANCE-006). **Included:** the change stays L1, see §6.
  - A non-empty base ref that does not resolve to a commit becomes a non-zero exit that names the ref.
  - Only two skip paths remain: the base ref resolves and the floor file is absent there (bootstrap), or the base ref is empty (push to main).
  - The third skip path that exists today (the base floor is present but is not a positive integer) becomes a failure, not a skip.
  - The fixture set gains the two new situations, and the existing cases keep their expected results.
- Constitution sentence update (criterion g), owned by the maintainer
  - The §R.7 sentence saying the preflight "does not read the register today" is updated in the same PR, as a separate commit written or applied by the maintainer.
  - The implementer and tester do not edit the constitution.
- Conceptual phasing
  - Phase 1: register column and parser contract.
  - Phase 2: gate and exceptions.
  - Phase 3: CI and publish behavior confirmed.
  - Phase 4: fitness-floor fail-closed.
  - Phase 5: maintainer constitution commit and branch-protection confirmation, before merge.

## 2. Modules Involved
- None under src/. No src/ project is changed (out of scope, public_surface_delta none).
  - The change is limited to repository tooling (the release preflight and the fitness-floor guard), CI wiring, governance documents (the Defect Register and constitution §R.7) and repository metadata (code ownership and release exceptions).
  - src/ package ids appear only as data. They are register values and release-plan members, for example Dsr.Architecture.Infrastructure.Provider and Dsr.Architecture.Utilities.

## 3. Data Flow
1. Release discovery and graph analysis compute the release plan: the set of packages to push, with their target versions. This step is unchanged.
2. The register parser reads the Defect Register summary table by header name and checks each Affected packages value against the discovered package-id set. Any structural problem ends the run with a tool error (exit 1).
3. For each package in the push set, the gate collects the register entries where that package is listed, Severity is CRITICAL and Status contains REPRODUCES.
4. For each (package, REL) hit, the gate looks up the exceptions file for an entry with the same package id, exact planned version and REL. If one exists, the gate also requires the release-notes document for that version to contain a known-issue entry naming that package id, that version and that REL. An exception counts only when both are present.
5. If any hit is left without a valid exception, the verdict is "blocked" (exit 2), and the report lists each (package, REL-NNN, title) pair. Otherwise the existing verdict logic continues.
6. CI dry run on pull requests: exit 2 is shown as an expected verdict, and the report surfaces the register blocks. Publish workflow: the preflight step fails the job on exit 2 before the push step, which reads the plan and never re-runs the preflight.
7. Separately, on pull requests the fitness-floor guard resolves the base ref. If it does not resolve, the run fails and names the ref. If it resolves without a floor file, the bootstrap skip applies. If it resolves with a floor file that holds a positive integer, the guard enforces non-decreasing and logs that it did. A present but invalid base floor fails.

## 4. Risks
### 4.1 Architecture Risks
- **The register becomes a contract shared by two independent parsers (bash and Python).** Renaming or reordering the ID, Severity, Status or Affected packages headers breaks both.
  - Mitigation: both parsers locate columns by header name and fail closed.
  - The register should carry a short in-document note that these headers are machine-read.
- **Attribution decides who is blocked.** Matching is on the Status token per entry, so for mixed-status entries (for example REL-001, REL-004, REL-011) the Affected packages list is the only scope.
  - Coarse attribution over-blocks. For example, the EF package could be blocked by REL-004 even though EF is "CANNOT RUN" there.
  - Missing attribution under-blocks.
  - Recommendation: attribute every package named in the Component line. Over-blocking is the fail-safe direction, and the exception path exists to release a package deliberately.
- **Release-notes source is not per package version.** The only non-src source is the per-major release-notes document. Per-package release notes in project metadata are src/ and out of scope.
  - Pinned rule: the release notes for a package version are the release-notes document for that version's major line.
  - A known issue matches only when a single known-issue entry contains the exact package id, the exact version string and the exact REL id as whole tokens. A REL-only match, a version range or a loose substring does not count.
  - A missing release-notes document for that major means the exception does not apply, so the package stays blocked.
- **Package-id drift.** If the parser and release discovery used different package sets, a valid id could be reported as "unknown" (tool error), or a stale id could pass. The parser must take its known set from discovery, not from a hard-coded list.
- **Most packages are blocked after merge.** CRITICAL REPRODUCES entries cover the EF, Mongo and Dapper persistence packages, Caching, EDA (Kafka, NATS, Inbox), Application, Result (REL-053) and Provider (REL-055).
  - This is the intended §R.7 behavior, but in practice the 2.0 release is gated on defect fixes or on signed exceptions.
- **End of the C1 interim freeze.**
  - Provider stays blocked mechanically after merge (REL-055).
  - Utilities has no CRITICAL entry (REL-047 is HIGH, and gating on HIGH is out of scope), so the gate does not block it.
  - Recommended: C1 ends at merge for both packages, as its own wording says ("until this spec merges"). Any further Utilities hold is a separate manual decision by the maintainer, outside this spec.
- **Dependency on FS-REL-01c-QUARANTINE-REVIEW.** That spec must be merged, or at least its register effects present, before this one. Otherwise attribution would be filled against stale statuses. Its status is not checked here and must be confirmed at Gate 1.

### 4.2 Testing Risks
- **Fixtures must use the real register format.** If the gate's verification fixtures use a simplified table, they can pass while the real register (free-text and mixed statuses, extra columns) fails. At least one scenario should parse the current real register end to end without a tool error.
- **New tests must run in a required job.** The release self-tests and the fitness-floor fixtures must run in a required CI job (FeatureSpec §5.5). A verification step added only to a non-required job would not satisfy the spec.
- **The known-defects assertion's column-count check.** The new column changes the column count. Its existing self-tests must stay green with no assertion relaxed, plus the new case.
- **Fitness-floor behavior on this PR.** The fail-closed change is exercised on this spec's own PR, so the "enforces" log line is the evidence. If `main` lacked the floor file at PR time, the bootstrap skip would apply instead and criterion h's last clause could not be shown.
- **The third skip path is not covered today.** The "present but not a positive integer" path has no fixture. Changing it to fail cannot break existing cases, but it needs its own case so the new behavior is verified, not assumed.
- **Exit-code confusion.** The tests must tell tool error (1) apart from blocked (2) for every malformed-register variant. A wrong code here would let the CI dry run accept a broken register as an expected block.

### 4.3 Governance Risks
- **C.1 to C.5:** no exposure. I agree with the Pipeline Architect's review:
  - no ProjectReference change (C.1)
  - no provider type in abstractions (C.2)
  - no surface delta (C.3)
  - no persistence abstraction change (C.4)
  - no `[Obsolete]` change (C.5)
- **Criterion g is a constitution edit and cannot be covered by DELEGATE GATE 1 alone.**
  - The macro-approver may approve the L1 tooling scope (criteria a to f and h).
  - The §R.7 sentence change needs the maintainer's explicit written sign-off and is made by the maintainer, as a separate commit in the same PR. Agents may not edit the constitution, and no agent message can authorize it.
  - The Gate 1 approval must record this split.
  - The change must exist before Gate 5 / merge, as a diff limited to the §R.7 sentence.
- **§R.2 classification.**
  - This spec is not a defect fix: it cites no REPRODUCES REL entry for its own scope.
  - It is L1 because it is tooling and documentation with no public surface change, and it implements no ADR, so Gate 1 is delegable for that scope.
  - If any reviewer classifies the gate as a contract change of the release process, the fallback in §6 applies.
- **§R.5 fail-first evidence.** Recovery-program specs require the regression evidence to be written first and shown failing on unchanged code. For criterion h (the fail-open guard), a case showing the current skip-on-unresolvable-ref behavior is the natural failing-first evidence. The Micro Planner must declare it as an expected interim failure.
- **Trust boundary of the exceptions file.** Code ownership protects the file only if branch protection requires code-owner review. That setting lives outside the repository, so the maintainer must confirm it before merge; it cannot be assumed. The file must start empty.
- **§R.7 until merge.** The manual maintainer check stays the only block. No release/* tag should rely on the gate before it merges.

## 5. Strategic Options
- **Option A: one PR covering criteria a to h, with criterion g as a maintainer-owned commit.**
  - Trade-offs: closes §R.7 and TESTING-GOVERNANCE-006 in one review. The added scope for h is small, isolated and tooling-only, and the level stays L1. Gate 1 approval is split: the macro-approver approves the tooling, and the maintainer signs off criterion g.
- **Option B: criteria a to g only; TESTING-GOVERNANCE-006 stays a backlog item.**
  - Trade-offs: a smaller PR, but the fitness-floor guard stays fail-open for one more cycle. Nothing in h raises the level, so the maintainer's condition for including it is met and splitting brings no governance benefit.
- **Option C: a structured per-package status in the register (one status per affected package) instead of whole-entry token matching.**
  - Trade-offs: blocks precisely on mixed entries such as REL-004. However, it restructures the register far beyond the one column the spec allows, widens the two-parser contract, and goes past criteria a and c. Better proposed as a later backlog refinement.
- **Option D: per-package release notes in project metadata as the exception corroboration source.**
  - Trade-offs: the version granularity matches exactly, but it requires src/ changes (out of scope) and adds a second release-notes source. Rejected in favor of the per-major release-notes document with an exact-token known-issue match.
- **Option E: keep the fitness-floor "invalid base floor" path as a skip.**
  - Trade-offs: no behavior change on that path, but it contradicts criterion h's "only two skip paths" and keeps a fail-open hole. Rejected.

## 6. Recommended Path
- Primary: Option A. Criterion h (TESTING-GOVERNANCE-006) is **included**, because it is tooling-only, has no public surface and leaves the spec at L1. The pinned decisions are:
  - Status matching uses the whole-word token REPRODUCES at entry level. Attribution is conservative: every package named in the Component line.
  - The parser takes its known package-id set from release discovery.
  - The exception check uses the per-major release-notes document with an exact package-id, version and REL known-issue match, and fails closed when the notes are missing.
  - The invalid-base-floor path fails closed.
  - C1 ends at merge for both Provider and Utilities. Any further Utilities hold is a separate manual decision by the maintainer.
  - Before merge, the maintainer writes the §R.7 sentence change and confirms that branch protection requires code-owner review.
  - Gate 1 is split: the macro-approver approves criteria a to f and h; the maintainer signs off criterion g in writing.
- Fallback: if Gate 1 does not keep the spec at L1 (for example, the gate is ruled a release-contract change, or the maintainer withholds approval of criterion g's sign-off route), apply Option B.
  - Drop criterion h, which goes back to the backlog as TESTING-GOVERNANCE-006.
  - Escalate Gate 1 for the remaining scope to the maintainer.
  - Leave the C1 freeze in force until the escalated spec merges.

## Architecture

### 1. Domain Impact
- AggregateRoot / Specifications / Persistence.Abstractions / Application / Infrastructure (all src/ projects): no impact. The spec touches no src/ type, member or behavior, and public_surface_delta is "none".
- DefectRegister.md summary table (docs/Refactors/Reliability/DefectRegister.md, header at line 50: ID | Component | Severity | Status | Evidence | Published impact): it becomes a machine-read release contract. It gains an "Affected packages" column, and two independent parsers will read it: assert-known-defects.sh (bash, locates columns by header) and the new release register parser (Python). There are CRITICAL entries whose Status contains REPRODUCES across Persistence.EF/Mongo/Dapper, Caching, EDA (Kafka, NATS, Inbox), Application, Result (REL-053) and Provider (REL-055), so once the gate is live most packages will be blocked by default. This is intended behavior under CLAUDE.md §R.7.
- Release preflight (.github/scripts/release/release.py, report.py, self_test.py): a new blocking input is added between plan computation and the verdict. It reuses the existing exit codes (EXIT_BLOCKED=2, EXIT_TOOL_FAILURE=1) and the verdicts releasable/blocked. No new verdict or exit code is needed.
- Release exceptions file (new, versioned) plus CODEOWNERS (new): no CODEOWNERS file exists in the repo today (Glob for **/CODEOWNERS found none), so criterion d creates it rather than amending it. The exception check depends on a "release notes of that version" source. Today the only one is docs/Releases/2.0/RELEASE-NOTES.md, which is per major release, not per package version. Some csproj files carry PackageReleaseNotes (Dapper, Mongo), but those are src/ and out of scope. The Macro Plan must pin a single non-src release-notes source and a version-matching rule.
- check-fitness-floor.py (criterion h, conditional): the non-decreasing check changes from fail-open to fail-closed on an unresolvable --base-ref. read_base currently maps any `git show` failure to None, which makes an unresolvable ref indistinguishable from "floor file absent". Separately, evaluate() has a third skip path today (line 107: base floor not a positive integer). Criterion h allows only two skip paths, so the Macro Plan must decide this path's fate explicitly. It has no fixture in cases.json today, so changing it does not break "existing cases keep their expected results".

### 2. Layer Boundaries
- Layers touched: none of Domain, Specifications, Persistence.Abstractions, Application, Infrastructure. Only repo tooling (.github/scripts/release/*, .github/scripts/check-fitness-floor.py and its fixtures, .github/scripts/assert-known-defects.sh self-tests), CI wiring (.github/workflows/ci.yml release-preflight job and the Governance docs check job, .github/workflows/publish.yml), governance docs (DefectRegister.md, CLAUDE.md §R.7) and repo metadata (CODEOWNERS, exceptions file).
- Direction of flow: read-only, one way. Release tooling reads the register, the exceptions file, the release notes and the existing plan from discovery.py/graph.py. Nothing in src/ reads tooling, and no ProjectReference changes, so the ci.yml dependency-direction job is unaffected. Within tooling, the register parser must check package ids against the same package set the release discovery uses (exact <PackageId> values), so the two do not drift. In publish.yml, the "Preflight" step already fails the job on exit 2 before "Push to NuGet". The push step reads release-plan.json and does not re-run the preflight, so the block must land before the plan/report is emitted as releasable.

### 3. Leakage Risks
- CLAUDE.md edit (criterion g): pipeline rule forbids the implementer and tester from editing CLAUDE.md, and no agent message can authorize it. Handling: the implementer and tester do not touch CLAUDE.md. The maintainer authors or applies the §R.7 sentence change themselves, in the same PR, as a separate commit. The Macro Plan lists it as a maintainer-owned step that must exist before Gate 5/merge (verifiable as a diff on CLAUDE.md §R.7 only), not as an implementation task. Because this is a constitution edit, Gate 1 for criterion g cannot be fully covered by DELEGATE GATE 1: macro-approver may approve the L1 tooling scope, but the CLAUDE.md change needs the maintainer's explicit written sign-off.
- Exceptions trust boundary: the exception must match the exact (package id, package version, REL) and be corroborated by a release-notes known-issue entry. A loose match (REL only, version range, or substring match on the notes) would silently reopen §R.7. The file must start empty, and CODEOWNERS only protects it if branch protection requires code-owner review. That setting is outside the repo and must be confirmed by the maintainer, not assumed.
- Register format as a contract with two parsers: adding a column must keep assert-known-defects.sh's header-name lookup and its column-count check working. Any later reordering or renaming of the ID/Severity/Status/Affected packages headers breaks both. A missing column, unknown package id or malformed row must give a tool error (exit 1), never "releasable" (fail closed) and never "blocked" (wrong verdict).
- Status matching semantics: free-text statuses such as "PARTIAL: FIXED ... still REPRODUCES" (REL-001), "REPRODUCES (Dapper) / CANNOT RUN (EF)" (REL-004) and "STATIC (CANNOT RUN, masked by REL-002)" (REL-011) mean the rule must be "Status contains the token REPRODUCES". This makes the per-package attribution in "Affected packages" the only thing that scopes a mixed-status entry. Coarse attribution over-blocks; missing attribution under-blocks.
- None for provider types: no EF, Mongo, Dapper or Redis types enter any abstraction package (no src/ change).

### 4. Cardinal Rule Review
- C.1: PASS — no ProjectReference changes; the CI dependency-direction grep is unaffected.
- C.2: PASS — no src/ change; no provider type enters any abstraction package.
- C.3: PASS — public_surface_delta none; no PublicAPI.*.txt or ApiCompat-relevant change. The gate enforces §R.7 on releases without changing any package surface.
- C.4: PASS — no persistence abstraction method added; providers: [].
- C.5: PASS — no [Obsolete] introduced or removed; DEPRECATIONS.md untouched (1.x deprecation explicitly out of scope).

### 5. Known-Debt Interaction
- Y — "Verified reliability defects: `docs/Refactors/Reliability/DefectRegister.md`" (CLAUDE.md §J Known Architectural Debt). The spec reads this debt to block releases and does not extend it; it adds metadata (Affected packages) without changing any entry's severity or status. "Dapper provider at alpha quality (parity gap)" is touched only indirectly: Dapper CRITICAL REPRODUCES entries (REL-012/014/015) will block Dapper releases. The interim rule C1 freezes Infrastructure.Provider and Utilities. Provider is also covered by the new gate (REL-055 CRITICAL REPRODUCES). Utilities has no CRITICAL entry (REL-047 is HIGH; gating on HIGH is out of scope), so after merge the gate does not block Utilities. The Macro Plan must state whether the C1 Utilities freeze ends at merge or stays as a manual maintainer hold. Criterion h (TESTING-GOVERNANCE-006) is tooling-only, has no public surface and does not change the level, so it is compatible with staying L1. The only scope element that is not L1-delegable is the CLAUDE.md §R.7 edit (see Section 3).
