# Macro Plan

## 1. Feature Decomposition
- Goal: stop the Docker image-pull race in the CI NATS integration step (PR #7, run 46205285316, job 141166637159: four tests failed with "lease does not exist" and "failed commit on ref index-sha256:00e8be05…"). The fix is to pull the NATS test image once, up front, before any test step runs, so the concurrently starting per-test brokers find the image already local.
- Phase A: one pinned image reference, defined once (covers acceptance criteria 1, 3)
  - Add one internal constant to the infrastructure folder of the NATS provider's integration test project, either in an existing file there or in one new file. It is the only definition of the image reference anywhere in the test and CI trees.
  - Pin value: nats:2.9.25. Why this exact tag:
    - Today neither builder names an image, so both get the Testcontainers.Nats 4.0.0 default nats:2.9. That is a floating minor tag that moves whenever upstream publishes a new 2.9.x patch.
    - A full major.minor.patch tag (not latest, not 2 or 2.9) makes what the tests start, and what CI pulls, one fixed and reproducible artifact.
    - On Docker Hub, nats:2.9.25 currently resolves to sha256:00e8be056a52303b8462161e443d5dca02115cbbed7562da42943857a33bf385. That is the same digest nats:2.9 resolves to today, so the broker under test does not change, and the out-of-scope rule "no change to the NATS major/minor version under test" holds.
  - The single-definition check: a literal search for the 2.9 tag prefix across the test and CI trees returns exactly one line, the constant. So no other test file and no workflow may hold a copy of the tag.
- Phase B: both container builders use the constant (covers acceptance criteria 2, 5)
  - The shared JetStream broker test base keeps its JetStream command and gains the explicit image from the constant.
  - The connection-manager integration test class gains the explicit image from the constant.
  - Every NATS builder construction in the test tree also sets the image from the constant. No builder is left on the library default.
  - Nothing else in test code changes: assertions, arrange/act logic, test names, attributes, and the skip/fail decision in the NATS test environment helper and the broker base's initialization all stay as they are.
- Phase C: CI pre-pull step (covers acceptance criterion 4)
  - In the "Integration Tests (Testcontainers)" job (test-integration), add one step that pulls the pinned image. It is placed before every test step of that job, so before both "Run Mongo Tests" and "Run NATS Tests".
  - The step gets the image reference by reading the constant from Phase A out of the test source. The workflow holds no second copy of the tag.
  - The step fails loudly in two cases: the extracted reference is empty, or the pull exits non-zero. The pull's error output stays in the step log. There is no error-swallowing fallback and no continue-on-error.
- Phase D: backlog note (covers acceptance criterion 8)
  - SIMPLIFICATION-005 (one Testcontainers broker per NATS integration test) stays Status: Open for the shared-broker-per-test-class work.
  - Optionally add one line saying the CI pre-pull (FS-NATS-CI-PULL) removes the concurrent-pull race but not the cost of one container per test.
- Phase E: evidence (covers acceptance criteria 6, 7, 9)
  - Local:
    - The solution builds in Release with warnings treated as errors, without restore.
    - The full NATS integration test project passes with Docker running: every test executed, none skipped.
    - The same extraction the CI step uses, run locally, prints exactly nats:2.9.25.
  - CI, on this change's PR:
    - The "Integration Tests (Testcontainers)" check passes.
    - The pre-pull step log shows nats:2.9.25 being pulled.
    - "Run NATS Tests" reports 0 failed and 0 skipped.
  - Change footprint:
    - Changed: the NATS test project's infrastructure folder (constant), the broker test base, the connection-manager integration test class, the CI workflow and the architecture backlog.
    - Allowed in addition: the pipeline's own orchestration records and multi-agent docs.
    - Nothing else changes.

## 2. Modules Involved
- None under `src/`. No production project is read from or written to (acceptance criteria 5 and 9; out_of_scope "No src/ changes").
- These parts outside `src/` are involved and named descriptively here; none of them is a `src/` project:
  - The NATS provider's integration test project: holds the new constant and the two builder call sites.
  - The repository's CI workflow, Integration Tests job: holds the pre-pull step.
  - The architecture backlog document: gets the optional SIMPLIFICATION-005 note.

## 3. Data Flow
The pinned image reference has one source, the internal constant in the NATS test project. It reaches two consumers along separate paths:

1. Compile-time path (tests). Both NATS container builders read the constant when they configure their container. At test runtime, Testcontainers asks the local Docker daemon for nats:2.9.25. With the default "pull if missing" behaviour, an image that is already present is used as is, so no registry pull happens.
2. CI-time path (workflow). The Integration Tests job checks out the repository. Before any test step, the pre-pull step reads the constant's value out of the test source as text, checks that it is not empty, and pulls that image once, failing the job on any error. Then "Run Mongo Tests" and "Run NATS Tests" run. When the NATS tests start their per-test brokers in parallel, the image is already local, so the concurrent pulls that caused the "lease does not exist" and "failed commit on ref" errors never happen.

Because both paths read the same constant, the tag cannot drift between what CI pulls and what the tests start. Changing the pin later means editing exactly one line. No data or dependency flows into or out of any `src/` project.

## 4. Risks
### 4.1 Architecture Risks
- The CI step depends on the text of a C# source file, not on a compiled artifact. If someone reformats or renames the constant, the extraction can return nothing or the wrong text. Mitigations:
  - Criterion 4 requires the step to fail on an empty result, so the job goes red instead of skipping the pull.
  - Criterion 6 requires the extraction to be checked locally to print exactly nats:2.9.25.
  - The extraction must match one specific constant, not any string that looks like an image reference.
- The pin stays equivalent only while upstream leaves the patch tag alone. A full patch tag on an official library image is normally immutable in practice, but this is not guaranteed, and the digest match is a check done today. Acceptable: the pin still removes the floating-minor exposure that exists now, and criterion 3 records the digest for later checks.
- The pre-pull helps only while Testcontainers uses a "pull if missing" policy. If a builder were set to always pull, the race would come back. This change does not touch pull policy and must not add one.
- Image-name normalisation: Testcontainers and the Docker CLI must resolve nats:2.9.25 to the same local image (the Docker Hub library namespace). Both use the standard short-name resolution, and the CI evidence criterion (0 failed, 0 skipped after the pre-pull) confirms it in practice.
- The Testcontainers resource-reaper image is still pulled at test time. It is started once per test session, not per test, so it is not exposed to the same concurrent-pull race. It is out of scope, which matches the out_of_scope rule "no pre-pull for other images".

### 4.2 Testing Risks
- Local evidence needs a running Docker daemon. Without one, the NATS test environment's skip logic would skip tests, and criterion 6 (none skipped) would not be met. Evidence collected on a machine without Docker is invalid and must be re-run with Docker running.
- CI evidence (criterion 7) exists only after the PR runs. It cannot be produced locally, so it remains an open item until the PR check is green. A transient Docker Hub failure or rate limit during the pre-pull now fails the job early, on purpose, with the pull error visible in the log. That is a correct, diagnosable red, not a regression.
- The race may not show up on every run. One green CI run is necessary evidence but does not prove the race is gone. The structural argument (the image is local before any parallel start) is the main justification, and the CI run confirms it.
- Behaviour must not change: the only test-code change allowed is the image source on the two builders. Any drift into assertions, attributes, or the skip/fail decision breaks criterion 5 and must be rejected at review.

### 4.3 Governance Risks
- None. I agree with the Pipeline Architect's Cardinal Rule Review:
  - C.1 is not exposed: no project or package reference changes, and the CI step reads source text with no compile-time edge.
  - C.2 is not exposed: the container and image details stay internal to the NATS test project.
  - C.3 is not exposed: public_surface_delta is none, and the constant is internal test code.
  - C.4 is not exposed: no persistence abstraction member is added, and pre-pulls for other images are out of scope.
  - C.5 is not exposed: nothing is deprecated.
- The change is L1 under CLAUDE.md §B: a test-infrastructure and CI change with no public surface change, and reversible in one commit.
- SIMPLIFICATION-005 is a backlog item, not Known Architectural Debt under CLAUDE.md §J, and it stays Open (criterion 8).

## 5. Strategic Options
- Option A: a single internal test constant, which the builders use and the CI step reads from the test source before pulling (as specified).
  - Trade-offs: one place to edit the pin, and CI and the tests cannot drift. The cost is a text-level coupling between the workflow and a C# source line, which the fail-on-empty rule and the local extraction check (criteria 4 and 6) contain. This satisfies every acceptance criterion.
- Option B: define the tag as a workflow-level environment variable, and have the tests read it with a fallback.
  - Trade-offs: no source parsing in CI. But the tag would then live in two places (the workflow plus a test-side fallback), or the tests would depend on the environment and change their skip/fail behaviour when run locally. That violates criteria 1, 4 and 5. Rejected.
- Option C: hard-code the tag both in the CI pull step and in the constant.
  - Trade-offs: the simplest step. It is explicitly forbidden by criterion 4 ("no second copy of the tag") and fails criterion 1's single-line check. Rejected.
- Option D: add retry around container start in test code, or serialise the NATS tests.
  - Trade-offs: hides the race and does not remove it. Retry is explicitly out of scope, and serialising tests would change test attributes (criterion 5). Rejected.
- Option E: one shared broker per test class or collection (SIMPLIFICATION-005).
  - Trade-offs: removes both the race and the per-test container cost, but it is a much larger behavioural change to test infrastructure and explicitly out of scope. It stays the long-term backlog item.

## 6. Recommended Path
- Primary: Option A.
  - Pin the image to the full patch tag nats:2.9.25 (same digest as today's implicit nats:2.9, so the broker under test does not change) in one internal constant in the NATS test project's infrastructure folder.
  - Point both NATS builders at it.
  - Add a fail-loud pre-pull step to the Integration Tests job, placed before all test steps, that reads the constant.
  - Optionally note in SIMPLIFICATION-005 that the race is resolved while the per-test cost remains.
  - Collect the local evidence (Release build with warnings as errors, full NATS test run with Docker and none skipped, extraction prints exactly nats:2.9.25) and the CI evidence (Integration Tests check green, pre-pull log shows nats:2.9.25, NATS step 0 failed / 0 skipped).
- Fallback: keep Option A's single constant and pre-pull ordering, but make the CI extraction stricter, matching only the named constant's declaration and checking that the extracted value has a full major.minor.patch form, before pulling. Use this if the first extraction proves fragile in local verification or in CI. It changes how the reference is read, not where it is defined, so every acceptance criterion still holds. Do not fall back to a second copy of the tag or to a retry wrapper.

## Architecture

### 1. Domain Impact
- None (no aggregate or value object): the FeatureSpec changes only test infrastructure (`tests/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests/`), `.github/workflows/ci.yml` (job `test-integration`) and `ARCHITECTURE_BACKLOG.md`. No Domain, Specifications, Persistence.Abstractions, Application or Infrastructure production type is touched.

### 2. Layer Boundaries
- Layers touched: None in `src/`. Outside the layer graph: the CI workflow (`.github/workflows/ci.yml`) and the test project `Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests`, which already references Infrastructure.EDA, Infrastructure.EDA.Abstractions, Infrastructure.EDA.Providers.NATS and Result.
- Direction of flow: no change. The test project stays a leaf consumer of the Infrastructure layer. No `<ProjectReference>` or package reference is added. The new constant is internal to the test project, so no `src/` project can depend on it. The ci.yml step reads a test source file at CI time only, which adds no compile-time edge, so the `dependency-direction` job's `<ProjectReference>` checks are unaffected.

### 3. Leakage Risks
- None. Testcontainers.Nats types (`NatsBuilder`, `NatsContainer`) are already used only inside the NATS test project (`Infrastructure/NatsBrokerTestBase.cs:42`, `Connection/NatsConnectionManagerIntegrationTests.cs:30`), and the image constant stays `internal` there. No provider or container type reaches any abstraction package.

### 4. Cardinal Rule Review
- C.1: PASS — no project reference changes, and no `src/` project gains a dependency.
- C.2: PASS — no abstraction package is touched, and the container and image details stay internal to the NATS test project.
- C.3: PASS — public_surface_delta is none, no PublicAPI file or public `src/` type changes, and the constant is internal test code.
- C.4: PASS — no persistence abstraction member is added. The pin covers only the NATS test broker, and MongoDB/SQL Server pre-pulls are explicitly out of scope, so persistence-provider parity does not apply.
- C.5: PASS — no deprecation or `[Obsolete]` is introduced or changed.

### 5. Known-Debt Interaction
- N — None. SIMPLIFICATION-005 (one Testcontainers broker per NATS integration test) is an `ARCHITECTURE_BACKLOG.md` item, not an entry under `Known Architectural Debt` in CLAUDE.md §J. It stays Open, and this change does not extend it.
