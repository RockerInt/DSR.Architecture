# Macro Plan

## 1. Feature Decomposition
- Make the merge-gating CI workflows run on every pull request and every push to main
  - Main CI workflow: remove the changed-path filters from the pull-request trigger and the push trigger. The push branch restriction to main stays.
  - Architecture-gates workflow: remove the changed-path filters from the pull-request trigger and the push trigger.
  - Leave everything else exactly as it is: job steps, concurrency, environment, runners, action versions, timeouts, and the conditions on each job. No job gets a new condition that depends on which files changed.
  - Leave these workflows alone: outcome conformance, outcome round-trip, result surface freeze, analyzer severity enforcement (they keep their path filters), and QGS (it has no filter today).
- Close GOVDOCS-002
  - Once the filters are gone, the Governance docs check also runs on pull requests that change only governance docs. Those are the files it validates.
  - Set the backlog item's status to Closed (FS-CI-REQUIRED) and add the PR number.
- Evidence and hand-off to the maintainer
  - On this spec's PR, every job in both workflows reports a conclusion and none is skipped.
  - A throwaway PR that changes only docs shows the Governance docs check running and passing. Link it from the PR description, then close it.
  - The PR description lists the checks to mark as required on main, using the names GitHub shows. It explains that Release preflight (dry run) is left off the list on purpose, along with the other advisory checks.
  - The governance-docs checker passes both in self-test mode and in a real run.
- Conceptual phasing: (1) change the triggers and the backlog status, (2) collect evidence from this PR and the throwaway PR, (3) after merge, the maintainer sets branch protection. Phase 3 is outside this diff.

## 2. Modules Involved
- None. No project under src/ is touched. The change is limited to repository CI trigger configuration and one governance backlog status entry.

## 3. Data Flow
A pull request is opened or updated, or a commit is pushed to main. GitHub evaluates each workflow's trigger. Today, the main CI and architecture-gates workflows run only when the changed files match their path lists. When nothing matches, the workflow never starts and its checks never report. After the change, both workflows start on every pull request and every push to main. Their jobs run the same steps as today and report a conclusion for each named check, including the Governance docs check, the Cardinal Rule 1 and 2 jobs, forbidden patterns, build, unit tests, integration tests and the FF-002/FF-004/drift scanners. Every check then always reports, so the maintainer can mark the listed checks as required in branch protection without blocking pull requests that touch only docs or tooling. The QGS workflow already runs on every pull request and is unchanged. The four path-filtered advisory workflows keep running only when their paths match, and they are not going to be required.

## 4. Risks
### 4.1 Architecture Risks
- CI cost and latency go up. Every pull request now runs the full Testcontainers suite (SQL Server, Mongo replica set, NATS) and the architecture-gates jobs, which is about 2.5 minutes wall-clock per run based on the last main run. The constraints section of the spec accepts this cost.
- Duplicated work becomes visible. The architecture-gates fitness-function and unit/integration jobs overlap the main CI Unit Tests job, which already runs the EF tests, and they now run on every pull request. This spec does not resolve the overlap. It stays an ARCHITECTURE_BACKLOG.md simplification candidate (out of scope).
- Jobs that were written assuming source changes are present may now run on pull requests without them (docs-only, tooling-only). Examples are diff-based scanners and drift checks that compare against a base. If any of them handles an "empty source diff" badly, it fails on unrelated pull requests. The throwaway docs-only PR is the evidence that settles this.
- Push-to-main runs are no longer path-filtered either. Main CI then runs on every merge, including docs-only merges, which adds runner load.

### 4.2 Testing Risks
- Flaky Testcontainers jobs (Docker pulls, replica-set initialization) now sit in front of every pull request. A flake that used to affect only source pull requests can now block a docs-only one once the check is required.
- Quarantined repro tests. No test with the KnownDefect trait exists today, so removing the filters starts no quarantined repro in a job that will be required. The filter that excludes KnownDefect tests from the main CI test steps belongs to WP-01 (FS-REL-01-HARNESS). If a KnownDefect repro test lands before that filter, it would run inside a job that is now required and break merges. This depends on the order in which the specs land, not on this diff.
- Evidence comes from the hosted CI platform, from this PR and the throwaway PR. A local run cannot reproduce trigger evaluation, so it cannot prove the acceptance criteria. Only the governance-docs checker part can be checked locally.

### 4.3 Governance Risks
- C.1 through C.5: no exposure, in agreement with the Pipeline Architect's Cardinal Rule Review. The Cardinal Rule 1 and Cardinal Rule 2 enforcement jobs keep their steps and now report on every pull request, so enforcement gets stronger.
- The change is §B L1 (CI configuration, no framework surface), and public_surface_delta is none. Because merge gating changes, the spec sends Gate 1 to the maintainer rather than DELEGATE GATE 1. The orchestrator confirms the maintainer approves manually.
- §R.5 ("every new test runs in a required CI job") depends on this spec. The rule is only met once the maintainer actually configures branch protection after merge. Until then, main still has no required checks. That is a residual risk outside this diff, tracked in the Reliability ResidualRisks §6.
- §R.4: green checks prove that the checks pass, not that the contract holds. The listed required checks still include Release preflight's lenient handling of exit 2, which is why it is deliberately left off the list (RELEASE-GATE-001).
- §R.3: no package, provider or capability is removed. Only trigger filters are removed.
- Scope creep is the main risk. Any edit to job steps or to the four advisory workflows would go beyond an L1 trigger-only change and break the spec's byte-identical criterion.

## 5. Strategic Options
- Option A: remove the path filters entirely from both workflows, for pull requests and pushes. Trade-offs: simplest, and every check always reports, which is the precondition for required checks. The cost is the full CI cost on every pull request plus the duplicate EF runs.
- Option B: keep the path filters but widen them to include governance docs and tooling paths. Trade-offs: cheaper, and it fixes the GOVDOCS-002 symptom for current paths. But any pull request outside the widened list still leaves required checks waiting forever, so it does not unblock branch protection. It also adds path lists that drift over time.
- Option C: start every workflow unconditionally but skip expensive jobs on a per-job basis using changed-files detection. Trade-offs: saves cost, but GitHub does not reliably treat a skipped job as satisfying a required check, which brings back the never-reporting problem. The acceptance criteria explicitly forbid it.
- Option D: move the Governance docs check into its own workflow with no filter, and leave the others filtered. Trade-offs: closes GOVDOCS-002 at minimal cost, but the remaining merge-gating checks still cannot be required. It also adds a workflow and changes a job's location, which is outside the spec.

## 6. Recommended Path
- Primary: Option A. It is the only option that meets both goals: every listed check always reports, so the maintainer can require it, and GOVDOCS-002 closes. It also adds no new mechanism and changes no job steps. The extra CI cost is explicitly accepted in the spec's constraints, and the duplicate-job overlap goes to the backlog as a separate simplification.
- Fallback: if the evidence runs show that a job fails on docs-only or tooling-only pull requests because of how it is built, do not patch the job's steps inside this spec. Do not add path conditions either. Leave that check off the recommended required list in the PR description, open a backlog item for the job's behavior on empty diffs, and still merge the trigger change for the other checks. If the failing job is the Governance docs check itself, halt and escalate to the maintainer, because GOVDOCS-002 cannot close.

## Architecture

### 1. Domain Impact
- None (no aggregate or value object): the change is limited to CI trigger configuration (`.github/workflows/ci.yml` lines 3-13 and `.github/workflows/architecture-gates.yml` lines 3-15, the `on.pull_request.paths` / `on.push.paths` keys) plus one status line for GOVDOCS-002 in `ARCHITECTURE_BACKLOG.md`. It touches no type, member or behavior in `src/`.

### 2. Layer Boundaries
- Layers touched: none (no Domain, Specifications, Persistence.Abstractions, Application or Infrastructure project is modified)
- Direction of flow: unchanged. The dependency graph is not altered. The `dependency-direction` job (`Dependency Direction (Cardinal Rule 1)`) that checks the graph mechanically keeps its steps unchanged. After this change it runs on every pull request, so it now reports on pull requests it used to skip.

### 3. Leakage Risks
- None

### 4. Cardinal Rule Review
- C.1: PASS — no `<ProjectReference>` changes. The Cardinal Rule 1 grep job is unchanged and now runs on every pull request.
- C.2: PASS — no code in abstraction packages changes. The `Provider Leakage (Cardinal Rule 2)` job is unchanged and now runs on every pull request.
- C.3: PASS — public_surface_delta is none. PublicAPI files and `src/` are out of scope. `result-surface-freeze.yml` is not edited.
- C.4: PASS — no persistence abstraction member is added or changed, so provider parity is not affected.
- C.5: PASS — no `[Obsolete]`, deprecation or `DEPRECATIONS.md` change is involved.

### 5. Known-Debt Interaction
- N — None. The change does not extend any item under `Known Architectural Debt` in CLAUDE.md. The `Verified reliability defects: docs/Refactors/Reliability/DefectRegister.md` item is related only indirectly: §R.5 needs required CI jobs, and this spec is a precondition for them. The orchestrator confirms that no `KnownDefect`-traited test exists in `tests/` today, so removing the path filters starts no quarantined repro test in a job that will be required. The KnownDefect filter itself stays out of scope (WP-01 FS-REL-01-HARNESS).
