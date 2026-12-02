# Macro Plan

## 1. Feature Decomposition
- Fitness-function visibility (inventory)
  - Count every attribute-tagged fitness function across all test and tool projects. The expected total is 110: 32 in the EF test project, 72 in the NATS test project and 6 in the Application test project. Re-verify this on the PR commit and record how the count was made.
  - List every script- and grep-based fitness check that the workflows run: reflection scanner, sync-over-async scanner, dependency direction, provider leakage and forbidden patterns.
  - For each entry, record how it is selected and every workflow, job and step that runs it. Mark whether that job is one of the 11 required status checks of ruleset 28406048.
  - Link the inventory from the backlog item and summarize it in the PR description.
- Required-job coverage
  - Confirm that every inventory entry already runs in at least one required job. Pre-draft facts say they all do. The EF test project runs in full in the required 'Unit Tests' job.
  - Move any entry found outside a required job into an existing required job. Do not rename jobs or add new required contexts.
  - Keep the EF test project outside the solution (the spec's default).
- Count guard (lower bound)
  - Extend the existing zero-test guard so it can enforce a minimum count, instead of adding a parallel guard.
  - Add a step inside an existing required job. It runs the fitness functions with the FitnessFunction filter plus the known-defect exclusion, reports the total in the job log and the step summary, and fails below the floor.
  - Keep one committed floor value. Its starting value is the count measured on this PR, including the new self-test cases.
  - Add self-test fixtures for the guard's four outcomes: below the floor, equal, above, and a malformed argument.
- Non-decreasing floor
  - A required check compares the PR's floor value with the base branch value. A decrease fails unless the same PR removes the matching inventory entries. The failure message names the file and the old and new values.
  - Raising the floor is allowed and expected.
- Fix the static-mutable-field fitness function (TESTING-GOVERNANCE-004)
  - Stop reporting `using static` and `global using static` directives as static mutable fields. Real static mutable fields must still be reported.
  - Add a self-test in the same test project, tagged so the count guard counts it. It must fail on the unfixed line matcher first.
  - Do not widen any existing exclusion beyond `using static` directives. The function must report zero violations on the repository after the change.
- Governance closure
  - Correct the TESTING-GOVERNANCE-005 finding to the verified facts.
  - Mark TESTING-GOVERNANCE-004 and TESTING-GOVERNANCE-005 Done with the PR reference.
  - Record per-job and per-assembly test counts against the latest green main run in the PR description.

## 2. Modules Involved
- None. No project under `src/` is involved. The FeatureSpec puts any `src/` change out of scope, `public_surface_delta` is none and `providers` is []. The work is confined to CI workflows and scripts, the EF test project's fitness-function sources, and governance documents.

## 3. Data Flow
A required CI job builds the test projects that contain fitness functions. A new guard step in an existing required job runs the fitness functions with the FitnessFunction filter (known-defect repros excluded). The test runner produces per-assembly executed counts, which the guard adds up. The guard reads the committed floor value, compares the total with it, and writes the total, the floor and the verdict to the job log and the step summary. It exits non-zero below the floor or on bad arguments.

On pull requests, a second comparison reads the floor value on the base branch and on the PR head. It rejects a decrease unless the inventory changes accordingly in the same PR.

Separately, the corrected static-mutable-field fitness function reads repository source lines through its line matcher. `using static` directives are skipped, real static mutable fields are still reported, and its self-test confirms both cases. The self-test cases add to the counted total, and that total becomes the starting floor.

The inventory and the backlog are documentation outputs. CI reads neither, except for the inventory edit that the non-decreasing check requires.

## 4. Risks
### 4.1 Architecture Risks
- Fitness functions run in two required jobs. The EF and Application ones run in 'Unit Tests'; the NATS ones run in 'Integration Tests (Testcontainers)'. A single guard step in one job either has to run all three test projects there, or the floor has to be split per job. A split weakens the "one committed file" intent and adds coordination.
- The NATS fitness functions might need Docker or Testcontainers fixtures at collection or run time. If so, running them inside 'Unit Tests' could add runtime or flakiness. Pin this down before choosing where the guard step lives.
- Running the fitness functions again in a dedicated guard step duplicates work the job already does. Counting from the existing step's output avoids the duplication but couples the guard to that step's filter and log format.
- The non-decreasing check needs a base reference. On push-to-main and other non-PR events, the check must degrade to a no-op or compare with the previous commit. A wrong design either blocks main or fails silently.
- Adding the EF test project to the solution (the alternative the spec allows) would change what 'Build (All Projects)', the solution-level test runs and `ctx.py qgs-gate` discovery run. It would also bring SQL Server Testcontainers into those runs. The architect notes this changes scope but not any project's dependency direction.

### 4.2 Testing Risks
- The inventory count may differ from the filtered count. Fitness functions that also carry a known-defect trait are excluded by the filter, so the floor must be based on the filtered count, and the inventory must explain any difference.
- The count guard depends on parsing test-runner output. A runner or logger format change could make the total read as zero or wrong, so the guard must fail closed on input it cannot parse.
- The self-test for the matcher fix must be shown failing on the unfixed matcher first (criterion e). If the matcher is not reachable from a test, it has to be extracted into a test-local unit. That is a refactor inside the test project.
- Criterion g (no drop in executed tests per job and per assembly) relies on manually comparing CI logs from the latest green main run. A test removed by mistake in an unrelated assembly would only be caught by this manual comparison.
- The test-filter linter must keep passing with the new filter expression (criterion c).

### 4.3 Governance Risks
- C.1 to C.5: no exposure. This agrees with the Pipeline Architect's Cardinal Rule Review (all PASS). No `src/` project, project reference, abstraction, public surface or deprecation is touched.
- Required status-check names (criterion f): renaming or removing a job that produces one of the 11 required contexts would silently drop branch protection. The guard has to be added as a step, not as a new or renamed job.
- §R.5: the new self-test must run in a required job, and no assertion may be weakened. Widening the matcher exclusion beyond `using static` would weaken an existing fitness function.
- §R.4: the backlog's premise that some fitness functions run only by hand is a stale claim. The inventory must come from CI logs on the current commit, not from backlog text.
- CLAUDE.md "Repository Gotchas" says the EF test project is not in the solution. If the Micro Plan chooses the alternative and adds it, that constitution text would need a matching edit. That edit falls under §R.2's "same PR" rule and pushes the change beyond pure L1 scope.
- Gate 1 can be delegated: this is L1 (tests, CI scripts and docs), the spec implements no ADR, and the out-of-scope list rules out any `.claude/` change.

## 5. Strategic Options
- **Option A — one aggregated guard in the required 'Unit Tests' job, EF test project kept outside the solution.** One step runs the fitness functions of all three test projects under the FitnessFunction filter (known defects excluded), adds up the counts and checks them against a single committed floor. Trade-offs: matches the spec's "one committed file" and "existing required job" wording, and the floor covers everything. It costs some duplicated execution, and if the NATS fitness functions need container infrastructure, the Unit Tests job may slow down or become flaky.
- **Option B — a guard in each required job that already runs fitness functions, with per-job floors.** 'Unit Tests' covers EF and Application; 'Integration Tests (Testcontainers)' covers NATS. Trade-offs: no new infrastructure needs in either job and each count sits next to its execution. But there are two floor values, the non-decreasing check is more complex, and it departs from the single-file intent unless both values live in one file.
- **Option C — add the EF test project to the solution.** Trade-offs: discovery becomes uniform. But it changes solution-level builds, test runs and the QGS gate's discovery, and brings SQL Server Testcontainers into them for no coverage gain. It also requires a CLAUDE.md edit. The spec advises against it.

## 6. Recommended Path
- Primary: Option A. Keep the EF test project outside the solution. Extend the existing zero-test guard with a minimum-count mode, and add one guard step in the required 'Unit Tests' job. That step runs every attribute-tagged fitness function under the FitnessFunction filter with known defects excluded, and checks the total against a single committed floor. Put the non-decreasing floor check in the same required job, and make it a no-op when there is no base reference. Fix the static-mutable-field matcher with a failing-first self-test that the guard counts. Then write the inventory from that PR's CI logs, setting the floor to the measured total, and close both backlog items.
- Fallback: Option B. Use it if the NATS fitness functions turn out to need container infrastructure that 'Unit Tests' does not provide. Keep both per-job floor values in one committed file, and have the non-decreasing check compare each value. Option C is not recommended under any finding in this plan.

## Architecture

### 1. Domain Impact
- None — no aggregate, value object, specification or other `src/` type is touched (FeatureSpec out_of_scope: "Any src/ change"; public_surface_delta: none; providers: [])

### 2. Layer Boundaries
- Layers touched: none of the five framework layers (Domain, Specifications, Persistence.Abstractions, Application, Infrastructure). The change stays in non-shipped artifacts: CI scripts and workflow steps (`.github/scripts/assert-tests-ran.sh` and its fixtures, `.github/workflows/ci.yml` required jobs), one test project (`tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests`, FF-T07 in `FitnessFunctions/TestingGovernancePhase4Tests.cs` lines ~127-210), and docs (the inventory, the floor file, `ARCHITECTURE_BACKLOG.md`)
- Direction of flow: unchanged. EF.Tests keeps its existing ProjectReferences (Domain, Domain.Specifications, Infrastructure.Persistence.EntityFramework) and needs no new reference. The FF-T07 self-test exercises a test-local line matcher, not framework code. The spec's default keeps EF.Tests outside `src/Dsr.Architecture.sln`, so the solution graph and the `dependency-direction` CI job input do not change. If the Micro Plan adds EF.Tests to the solution instead, it changes the scope of solution-level test runs and `ctx.py qgs-gate` discovery, but not any project's dependency direction.

### 3. Leakage Risks
- None — no provider type (EF Core / MongoDB / Dapper / Redis) enters or leaves an abstraction package. The FF-T07 matcher change only affects detection inside test sources. The spec limits it to `using static` / `global using static` directives and forbids widening any existing exclusion (criterion e).

### 4. Cardinal Rule Review
- C.1: PASS — no `<ProjectReference>` is added or changed, and the required 'Dependency Direction (Cardinal Rule 1)' check keeps its name and job (criterion f)
- C.2: PASS — no abstraction package is modified and the required 'Provider Leakage (Cardinal Rule 2)' check is unchanged
- C.3: PASS — public_surface_delta is none, there is no `src/` change and no PublicAPI.*.txt edit
- C.4: PASS — no persistence abstraction method is added or changed, and providers is []
- C.5: PASS — no `[Obsolete]`, deprecation or removal is introduced

### 5. Known-Debt Interaction
- N — None
