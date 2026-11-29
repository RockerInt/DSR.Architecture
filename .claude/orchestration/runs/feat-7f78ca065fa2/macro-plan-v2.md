# Macro Plan

## 1. Feature Decomposition
- (a) Ignore-rule exception for the release tooling
  - Re-include the release scripts folder and the release fixtures folder under the existing case-insensitive "release" ignore rules. Those rules stay in force for every other path.
  - Fixture build output stays ignored by its own bin/obj rules.
  - Every source file in both folders becomes tracked normally, with no force-adding.
- (b) Nullability-aware API comparison in the release preflight
  - (b1) The API dump records the nullable annotation (oblivious, not-annotated, annotated) of every reference-type position in the public and protected surface. That covers returns, parameters, fields, properties, events, generic arguments and generic constraints. It follows the compiler's precedence: member-level nullable metadata first, then the member's nullable context, then the context of the enclosing types. Assemblies compiled without nullable context still give a stable dump. The dump format version goes up. The tool still uses only in-box metadata reading.
  - (b2) The self-test corpus gains three nullability cases: non-nullable to nullable is CONFLICT with the member named, nullable to non-nullable is CONFLICT with the member named, and an unchanged annotated surface is IDENTICAL. The existing 23 cases still pass.
  - (b3) The live dry run against nuget.org is repeated locally and in CI. The verdict stays "blocked". The report gives the before and after counts and states explicitly whether any package moved from IDENTICAL to CONFLICT, plus any other classification change and its reason.
- (c) Interim-failure rule for the governed pipeline
  - (c1) The MicroPlan contract gains an optional "Expected Interim Failures" table (step, check, resolved_by_step). It is allowed only when Execution Steps exist, both steps must exist, resolved_by_step must be later than step, and there is one row per check and step.
  - (c2) Gate 2 validates the table. A violation is a HALT.
  - (c3) Stage 3 halt window: at step X, a failing check is tolerated only when a row has step <= X < resolved_by_step. Every other failure halts, as before. The tester never decides that a failure is acceptable.
  - (c4) The micro-planner and tester agent definitions are aligned. The planner gets the template and its rules, which say the table is never used to mask a failure in the step's own files, and that a listed check that unexpectedly passes is reported as passing. The tester reports every check as observed and lists tolerated failures separately.
- (d) Node 24 action majors
  - (d1) Every workflow use of the checkout, .NET setup, artifact upload and script-runner actions moves to its current node24 major, re-verified from the official repositories at implementation time. Any other node20-pinned action found is also moved. Existing inputs keep their meaning, checked against the release notes.
  - (d2) The release wiring check stops hard-coding the old major and passes.
  - (d3) Evidence: only the new majors appear in the workflows, and no check run on the PR head carries the Node 20 deprecation annotation.
- (e) Governance-docs check
  - (e1) A new single-file, offline, read-only checker over a fixed document set. Exit codes are 0 (all checks pass), 1 (findings) and 2 (usage or I/O error). It runs four stable-id checks: interim-rule consistency across the six changed documents, context-CLI subcommand and flag existence (help output only, never a mutating subcommand), agent-name existence, and existence of backticked repository paths (placeholders skipped).
  - (e2) Known exceptions: findings in documents this spec does not change are recorded in an exceptions list. Each line is tied to an architecture-backlog item. Unexcepted findings fail, and stale exception lines also fail, so the list can only shrink. Each distinct problem outside the six documents gets one new Open backlog item. Inconsistencies inside the six documents are fixed, not excepted.
  - (e3) An offline self-test with a fake document tree and stubbed CLI help output. It has a passing and a failing case for each check, plus a stale-exception case and a placeholder-skip case.
  - (e4) CI wiring: a "Governance docs check" step or job runs the self-test, then the real-tree check, with read-only contents permission and no secrets.
  - (e5) This run's Micro Plan uses the checker as the test target for the six governance-document rows, so no modify row is left without a test.
- Invariants that apply to the whole change
  - The publish workflow keeps exactly its triggers (release tag push and manual dispatch), only its action version lines change, and it stays disabled and is never run.
  - Nothing outside the allowed path set changes: no source or test projects, no package identity, versioning or packability settings, no public surface.
  - Every existing CI check passes on the PR, including the release preflight dry run, which accepts the "blocked" exit.

## 2. Modules Involved
- None. No project under src/ is involved. The whole change is in repository-level tooling and configuration outside the framework solution:
  - repository ignore rules, for item (a)
  - release preflight tooling and its fixture corpus, for item (b) and the wiring check in (d2)
  - CI workflow definitions, for item (d) and the new step in (e4)
  - governed-pipeline documents (orchestration contract, stage gates, pipeline definition, orchestrator skill, micro-planner and tester agents), for items (c) and (e)
  - the new governance-docs checker, its exceptions list, self-test and fixtures, for item (e)
  - the architecture backlog, which only gets new Open items under (e2)

## 3. Data Flow
1. Release preflight (item b): the locally packed candidate and the published nuget.org package each go into the API dump. The dump now carries a nullability annotation on every reference-type position, resolved through the member, then enclosing-context, precedence chain. The comparator diffs the two dumps. Packages with no published version are NEW, identical dumps are IDENTICAL, and any difference, including nullability-only differences, is CONFLICT with the changed members named. Classifications roll up into the "blocked" or "clear" verdict and the run report. Both sides are dumped by the same new tool in the same run, so the format version bump does not cause spurious mismatches.
2. Interim-failure governance (item c): the micro-planner may emit an "Expected Interim Failures" table next to Execution Steps. Gate 2 validates the table's structure against the plan's steps. At each Stage 3 step, the tester reports every check as observed and separates listed interim failures. The orchestrator, not the tester, applies the halt window. A check outside its window, or still failing at or after its resolved_by_step, halts.
3. Governance-docs check (item e): the checker reads the fixed document set, the non-mutating help output of the context CLI, the agent front matter and the working tree. It produces findings with stable check ids and filters them through the exceptions list. Unexcepted findings, and exception lines that match no finding, give exit 1. CI runs the self-test against the fake tree first, then the real tree.
4. CI runtime (item d): every workflow resolves its actions to current node24 majors. The release wiring check reads the publish workflow and matches its checkout and .NET setup steps by the new majors explicitly, with no hard-coded old major. The PR's check runs are then inspected for the absence of the Node 20 deprecation annotation.
5. Repository hygiene (item a): new files in the release tooling folders become visible to the index through the negation rules. The build output under the fixture library is still excluded by the bin/obj rules.

## 4. Risks
### 4.1 Architecture Risks
- Nullable metadata decoding is position-indexed. The compiler emits either one byte for a whole signature or a flattened byte array in a fixed traversal order: the outer type first, then generic arguments and array elements depth-first. Value types take no byte for themselves, but their type arguments do. An indexing error would silently misattribute annotations and give false IDENTICAL or false CONFLICT results.
- The precedence chain (member, then member context, then enclosing type contexts, outermost last) has to be resolved the same way for every member kind, including generic-parameter constraints, events and property accessors. Otherwise the dump is unstable across compilations of the same source.
- Oblivious assemblies (no nullable context) must give a deterministic dump, so that the existing non-nullable fixtures and older published packages compare the same as before. Only the format version changes.
- Ignore-rule ordering: git cannot re-include a file whose parent directory is excluded. The negation has to re-include the directories themselves. A too-broad negation that matches every descendant could re-include the fixture build output, which would break (a)'s bin/obj expectation.
- Action major upgrades can change behaviour: input defaults, artifact naming or immutability, cache defaults, script-runner API versions. A semantic change to an existing input that cannot be kept within version-line edits plus input-neutral equivalents breaks the "existing inputs keep their meaning" criterion. That is a HALT returned to the user, not a partial upgrade.
- If at implementation time any targeted action's latest major does not run on node24, or other node20-pinned actions have no node24 major, (d1) and (d3) cannot be met. That is a HALT returned to the user.
- Governance-checker parsing (CLI mentions in prose, backticked path detection) can produce false positives that bloat the exceptions list, or false negatives that let drift through. Both erode the check's value.
- The ctx-cli check depends on the context CLI's help output. If it runs a subcommand that has side effects, it breaks the read-only guarantee. Only help invocations are allowed.

### 4.2 Testing Risks
- The live re-classification (b3) and the CI preflight depend on nuget.org being reachable. A transient outage can fail the run for reasons unrelated to the change.
- The no-annotation evidence (d3) can only be observed after the PR's CI has run. It cannot be confirmed before push, so Stage 4 has to inspect the head commit's check runs.
- Help-text formatting can differ between Python versions. The real-tree ctx-cli check must parse it robustly, and the self-test isolates itself with a stubbed help source.
- Nullability fixtures need fixture-library variants compiled with nullable context enabled. Without them, the new cases would pass trivially against oblivious metadata.
- The existing CI checks that use Docker (Testcontainers) must still pass. They are unaffected by this change, but they are part of the "every existing CI check passes" criterion and can be flaky for infrastructure reasons.

### 4.3 Governance Risks
- C.1: the dependency-direction job only gets a new checkout major. Its reference checks must stay byte-for-byte the same apart from that. This agrees with the Pipeline Architect's PASS.
- C.3: public_surface_delta is none, and no package identity or version settings change. The stricter classification helps C.3 by catching nullability stealth breaks. This agrees with the Architect's PASS.
- C.5: exception lines are tracked backlog-linked findings, not deprecations, and stale entries fail. This agrees with the Architect's PASS.
- C.2 and C.4: not exposed. This agrees with the Architect.
- Bootstrap exposure: the interim-failure rule is introduced by this run. This run's Gate 2 and Stage 3 are judged by the stage-gate and pipeline rules in force when they are evaluated. This run's Micro Plan therefore has to be ordered so that it needs no tolerated interim failures, and must not rely on the new table before that table is part of the governing rules.
- The self-referential test target (e5): the governance-docs checker is created in the same run that uses it as the test target for the six documents. The six documents and the checker have to land so that the checker passes on the final tree. A real inconsistency in those six documents is fixed there, never excepted (e2).
- Removal bias (constitution §D.1, §H): the checker is an addition. It is justified because no existing check reads these documents, which caused the earlier Gate 2 HALT in this run. It adds no framework surface.
- Out-of-scope edits: the root and tests constitutions must not be edited, even when the checker reports findings in them. Those findings become exceptions plus backlog items.
- Publish safety: changing the publish workflow's action versions must not change its triggers, enable it or start a run of it.

## 5. Strategic Options
- Checker implementation, Python standard library vs. bash with coreutils and grep — trade-offs: Python gives structured parsing of help output, front matter and backticked spans, a clean exit-code contract and an easy self-test mode, and it matches the existing Python release tooling. Bash has fewer runtime assumptions but is brittle for multi-pattern parsing and agreement checks. Python is preferred.
- Self-test as a mode of the checker vs. a separate self-test file — trade-offs: a mode keeps one script and one CI invocation surface. A separate file splits concerns but adds a file to track. Both satisfy (e3).
- Nullability inline on each type position in the dump vs. a parallel per-member annotation record — trade-offs: inline keeps every difference local to the changed member, so the CONFLICT detail names it naturally, but it changes every line of reference-type dumps. A parallel record keeps the type text unchanged but needs careful alignment to name members in diffs. Both satisfy (b1) and the format version bump.
- Ignore rule as directory-level negations vs. a broad descendant negation — trade-offs: directory-level re-inclusion leaves the bin/obj rules effective. A broad descendant negation risks re-including build output. Directory-level is preferred.
- Wiring-check matching by the new majors explicitly vs. by an "any major" pattern — trade-offs: explicit new majors are what (d2) requires ("selects ... by the new majors") and they catch accidental downgrades, but each future upgrade needs an edit. An "any major" pattern survives future upgrades but would also accept an old or downgraded major. It does not satisfy (d2) and is rejected.
- One PR covering all of (a) to (e) vs. separate PRs — trade-offs: the FeatureSpec scopes one change with shared CI evidence, so one PR is required. Separate PRs would split the evidence and are not considered further.

## 6. Recommended Path
- Primary: one PR, phased conceptually so that no phase depends on a tolerated interim failure.
  1. The ignore-rule exception, so later files in the release tooling folders are tracked normally.
  2. The nullability-aware dump with directory-level re-inclusion already in place, inline per-position annotations, the format version bump, the three nullability fixture cases, and the live before/after re-classification report.
  3. Node 24 action majors in every workflow, after re-verifying each action's latest release and runtime from its official repository and checking its release notes. The Implementer Summary records, for each upgraded action, the verification source (official repository, latest release tag, and the runs.using value in the action's metadata) and the result. The wiring check is updated in the same phase so that it matches the publish workflow's checkout and .NET setup steps by the new majors explicitly, hard-codes no old major, and passes.
  4. The interim-failure rule written into all six governance documents, landing together with the Python standard-library governance-docs checker (self-test mode, fixtures, exceptions list), the backlog items for out-of-scope findings and the CI "Governance docs check" step. Both the self-test and the real-tree check exit 0 on the final tree. Every real inconsistency fixed in the six changed governance documents is listed in the Implementer Summary.

  Closing evidence: the publish workflow's triggers are unchanged and it is still disabled, the path scope is respected, and every PR check is green with no Node 20 deprecation annotation.
- Fallback: same full scope and every acceptance criterion still met, with these alternatives:
  - If inline annotation makes the dump unstable, use a parallel per-member nullability record.
  - If a self-test mode complicates the checker's exit-code contract, use a separate self-test file.
  - If directory-level negation behaves differently across git versions, use explicit per-directory re-inclusion followed by restating the bin/obj exclusions after it.

  Any condition that would leave a criterion unmet is a HALT returned to the user with the evidence, never a partial completion. Examples: an action without a current node24 major, a major upgrade whose input semantics cannot be kept within version-line edits, a nuget.org re-classification showing an unexplained classification change, or a governance finding inside the six changed documents that cannot be fixed within scope.

## Architecture

### 1. Domain Impact
- Aggregates, entities, value objects and specifications: no impact. The FeatureSpec changes nothing under src/ or tests/, so no domain type is touched.
- Governance documents (.claude/orchestration/contracts.md, .claude/orchestration/pipeline.md, .claude/orchestration/stage-gates.md, .claude/skills/multi-agent-governed-execution/SKILL.md, .claude/agents/micro-planner.md, .claude/agents/tester.md): the pipeline's process contract changes. It gains an optional "## Expected Interim Failures" Micro Plan section, a Gate 2 rule that checks it, and a strict Stage 3 halt window. None of this is framework surface.
- Release tooling (.github/scripts/release/ApiDump.cs and its fixtures): the API dump now records nullability and DumpFormatVersion goes up. Packages that differ only in nullability are now classified more strictly, so more of them count as CONFLICT. No framework package or assembly changes.
- Repository governance tooling (new .github/scripts/ governance-docs check, its exceptions file, self-test and fixtures, new ARCHITECTURE_BACKLOG.md Open items): a new offline check of the docs. It only reads the repo and adds nothing to the framework.
- Repository hygiene (.gitignore negation rules, .github/workflows/* "uses:" majors, one new ci.yml "Governance docs check" step or job, check-release-wiring.sh): this is CI and repo configuration only. The existing dependency-direction job (ci.yml line 213) and its ProjectReference greps are unchanged except for the checkout major.

### 2. Layer Boundaries
- Layers touched: None (Domain, Specifications, Persistence.Abstractions, Application and Infrastructure are all unchanged)
- Direction of flow: Unchanged. No csproj, ProjectReference or src/ file changes. ApiDump.cs and FixtureLib sit outside src/Dsr.Architecture.sln and only read built assemblies through in-box System.Reflection.Metadata. The governance-docs check reads only docs and ctx.py --help output. Nothing new references a framework project, so no new edge enters the layer graph.

### 3. Leakage Risks
- None

### 4. Cardinal Rule Review
- C.1: PASS — no ProjectReference or src/ change. The new ci.yml step is separate from the dependency-direction job, and that job's checks stay the same apart from the checkout major.
- C.2: PASS — no abstraction package changes, and no EF Core, MongoDB, Dapper or Redis type is added anywhere.
- C.3: PASS — public_surface_delta is none and no package version or PublicAPI file changes. The nullability-aware ApiDump makes surface classification stricter (string to string? becomes CONFLICT instead of IDENTICAL), which supports C.3.
- C.4: PASS — no persistence abstraction method is added or changed, so there are no parity obligations.
- C.5: PASS — no [Obsolete] or deprecation is introduced. Finding exceptions are tied to ARCHITECTURE_BACKLOG.md items, and stale exception lines fail, so the list can only shrink. They are tracked items, not silent annotations.

### 5. Known-Debt Interaction
- N — None. The amended scope (the governance-docs check, its exceptions file, the ci.yml step and the ARCHITECTURE_BACKLOG.md items) touches none of the eight Known Architectural Debt items in CLAUDE.md §J. CLAUDE.md and tests/CLAUDE.md are out of scope for editing, so the debt list itself is unchanged. The earlier pre-amendment result (all PASS, no debt interaction) still holds.

## Revision Log
- R1 — Per macro-approver iteration 0: (d2) the wiring check now matches the new majors explicitly in §3, §5 and §6, and "any major" stays only as a rejected §5 option because it does not satisfy (d2). (d1) §6 step 3 now has the Implementer Summary record each upgraded action's verification source and result. (e2) §6 step 4 now has the Implementer Summary list every inconsistency fixed in the six documents. (c4) §1 now has the micro-planner's no-masking and unexpected-pass rules. Architecture section unchanged.
