# Macro Plan

## 1. Feature Decomposition
- Make the conformance test environment deterministic (criterion a)
  - Find every container image the conformance suites need (persistence, EDA, Kafka, caching), using the fixtures' own image references as the source of truth.
  - Pull those images, with retries, before any test step that needs them. Do this in the required integration job and in the known-defects workflow, following the existing NATS pre-pull pattern.
  - Validate each image reference before pulling it, so a malformed or empty reference fails loudly instead of being skipped.
- Stop the pre-pull list from drifting (criterion b)
  - Add a governance check, run in the required governance-docs job, that compares every image referenced by any Testcontainers fixture in the test tree against the pre-pull list.
  - Recognize every form a fixture uses to name an image: named constants, cross-type constant references and inline literals.
  - Add a self-test mode that proves the guard catches each form and the drift cases.
- Run controls first in the known-defects workflow (criterion c)
  - For each project, find the expected contract controls before running anything.
  - Run the controls first. If any control fails, or an expected control did not run, skip that project's quarantined repros and fail the job with the environment-broken message.
  - Add the matching synthetic case to the known-defects assertion tooling's existing self-checks.
- Close the OR bypass in the test-filter check (criterion d)
  - Reject filters where the known-defect exclusion sits in a top-level OR, because the exclusion stops applying to the other side.
  - Keep accepting valid AND combinations, and extend the self-test with the bypass case and the valid case.
- Show it working on PR #29's CI (criterion e)
  - All integration-job steps run, 494 tests execute, and the known-defects job passes with controls run first.

## 2. Modules Involved
- None under `src/`. Nothing in `src/` changes (out_of_scope). The work is limited to CI workflows and governance scripts outside the framework's dependency graph. Test fixtures are read as plain text only and are not modified.

## 3. Data Flow
The image references declared in the Testcontainers fixtures in the test tree are the single source of truth, and nothing changes them. At CI time, extraction logic reads them as text. It resolves constants and literals into concrete image references and validates each one. The required integration job and the known-defects workflow then pull those images, with retries, before their first test step. The conformance suites (persistence, EDA, Kafka, caching) start from images already in the local cache, so Testcontainers never hits "No such image".

The governance-docs job does a parallel read-only pass over the same fixture sources. It builds the set of referenced images and compares it with the pre-pull list (or lists). Any image missing from the list fails the job.

In the known-defects workflow, each project goes through this sequence:
1. Find the expected contract controls.
2. Run the controls.
3. Check that every expected control ran and passed.
4. If the check succeeds, run the quarantined repros and apply the existing check that the repros still fail as expected. If it does not, stop that project and fail the job as "environment broken".

The test-filter check stays a static pass over the declared filter expressions. It checks where the known-defect exclusion sits in the expression's operator structure, and rejects it when it is in a top-level OR.

## 4. Risks
### 4.1 Architecture Risks
- The pre-pull list is duplicated. Two workflows need the same images. Separate hand-written lists can drift from each other even when each one passes the drift guard. Either both lists derive from one source, or the guard checks both.
- The guard parses C# source text, not a compiled contract. Image references built by concatenation, interpolation or indirection the parser does not recognize could escape it (false negatives). The guard has to fail closed on any image argument it cannot resolve, not ignore it.
- Some fixtures outside the conformance projects use floating tags (`2022-latest`, `mongo:7`). Criterion b covers "any fixture under tests/", while criterion a only requires pre-pulls for the conformance projects. The pre-pull list must therefore also include these non-conformance images, or the guard must be scoped explicitly. Leaving this unresolved will either break the guard or narrow criterion b without saying so.
- Pulling from public registries adds a dependency on registry availability and rate limits. The SQL Server image is large, so pulling it once per job adds noticeable time to both workflows.
- Controls are discovered by listing tests, which needs a successful build. If the build fails or the listing comes back empty, that must count as a failure ("missing"), not as zero expected controls that are trivially satisfied.
- Deciding whether an OR is at the top level depends on operator precedence and parentheses in the filter grammar. A naive string split could produce false accepts with nested parentheses, or false rejects on valid AND-only filters.

### 4.2 Testing Risks
- Criterion e can only be proven by a real CI run on PR #29. Local runs and self-tests do not show that the pre-pull fixes the Docker environment on GitHub-hosted runners (§R.4: green checks are evidence only of what they actually ran).
- The 494 count assumes the EDA, Kafka and Caching conformance steps, which were skipped in the failing run, now run with exactly the expected test inventory. Any skipped or extra test changes the count. The count has to be read from the run, not inferred.
- A project with no contract controls would make the controls-first step fail by design. Before landing, confirm that every project with quarantined repros has at least one expected control.
- Transient pull failures can still occur despite retries. A flaky pull is now reported as an environment failure, which is the intended behavior, but it can make the job look unstable.
- The self-test cases are synthetic. Their value depends on covering every image-reference form and every filter shape that actually appears in the repository.

### 4.3 Governance Risks
- C.1 to C.5: no exposure, consistent with the Pipeline Architect's Cardinal Rule Review (all PASS). The plan does not contradict it.
- C.5 / required check names: no workflow job may be renamed or removed, so the 11 required check names in the main ruleset keep matching. New steps go inside existing jobs. The known-defects job is never added to the ruleset.
- §R.5: quarantined repros must never run in a required job or in the Gate 5 filter. The pre-pull work in the required integration job must not change its filters. The OR-bypass check strengthens this rule. The Gate 5 filter in the orchestration tooling is already committed and stays unchanged.
- §R.2 classification: this spec fixes no REL defect and cites no REPRODUCES register entry, so it is not a defect fix under §R.2. Because it changes no public surface and implements no recovery ADR, it is CI and governance tooling hygiene with no L3 exposure.
- Known debt (Verified reliability defects): the work hardens the quarantine mechanism without changing any register status. Doing so would be out of scope.

## 5. Strategic Options
- Option A: one shared extractor. The pre-pull steps in both workflows and the drift guard all use the same extraction logic over the fixture sources, and the guard fails on any image argument it cannot resolve. Trade-offs: there is no list to drift, and it extends the NATS precedent of reading references from source. Every consumer depends on the extractor being correct, and the guard turns into a check of "does the extractor understand every form" rather than a list comparison.
- Option B: one explicit, checked-in image list. Both workflows read the list, and the guard compares fixture references against it. Trade-offs: easy to review and diff in PRs, and the guard is a plain set comparison. A new fixture image needs a manual list update, which is the drift the guard exists to catch. This departs from the "read from the fixtures' constants" wording of criterion a.
- Option C: separate inline lists in each workflow, with the guard checking both. Trade-offs: the least new structure. The image lists are duplicated, so the guard has to understand both workflow layouts, which makes it the most fragile option.
- Controls-first placement: put the sequencing in the workflow (a controls step, then a gated repros step per project), or in the known-defects assertion tooling. Trade-offs: in the workflow, the order is visible in the CI log but the logic is spread across YAML. In the tooling, the self-checks can test it directly (criterion c's synthetic case), but the workflow becomes a thin wrapper.
- OR-bypass detection: a parenthesis-aware parse of the top-level operator structure, or a conservative rule that rejects any OR in a filter containing the exclusion. Trade-offs: the parse is precise but needs grammar care. The conservative rule is simple and fails closed, but may reject legitimate future filters.

## 6. Recommended Path
- Primary: Option A, a single extractor shared by both workflows' pre-pull steps and the drift guard. It fails closed on unresolved image arguments and explicitly covers the non-conformance fixtures with floating tags, so criterion b's "any fixture under tests/" holds. Put the controls-first sequencing in the known-defects assertion tooling, so the synthetic case in its self-checks exercises it directly and the workflow only calls it per project. Treat an empty or failed control listing as "missing". For criterion d, use a parenthesis-aware check of the top-level operator structure. Conceptual phasing: filter check and drift guard first (static, no Docker), then the pre-pull, then controls-first, then the confirming CI run on PR #29 for criterion e.
- Fallback: if the shared extractor proves unreliable for the fixture forms, use Option B (one checked-in list consumed by both workflows, with the guard as a set comparison). If the parenthesis-aware filter check is ambiguous for any filter shape in the repository, fall back to the conservative rule (reject any OR in a filter that contains the exclusion).

## Architecture

### 1. Domain Impact
- None (aggregates, entities, value objects): out_of_scope excludes any src/ change and public_surface_delta is "none". Only CI workflows (.github/workflows/ci.yml, .github/workflows/known-defects.yml) and governance scripts (.github/scripts/assert-known-defects.sh, .github/scripts/check-governance-docs.py or a new sibling guard, .github/scripts/check-test-filters.py with fixtures/test-filters/cases.json, .github/scripts/test-assert-known-defects.sh) change.
- Test fixture image constants (read-only inputs): these are the source of truth for the pre-pull list and the drift guard and stay unchanged. They are Containers.cs (mssql 2022-CU14-ubuntu-22.04, postgres:16.4-alpine, mongo:7.0.14), EdaContainers.cs (postgres:16.4-alpine, mssql 2022-CU14, nats:2.10.22), KafkaContainers.cs (postgres:16.4-alpine, confluentinc/cp-kafka:7.6.1), CachingConformanceHarness.cs (redis:7.4.1-alpine) and NatsTestImage.Reference.
- Testcontainers fixtures outside the conformance projects that use inline string literals (read-only inputs for the criterion b guard): EF.Tests SqlServerTestFixture (`mcr.microsoft.com/mssql/server:2022-latest`) and Mongo.Tests MongoTestFixture (`mongo:7`). They have no `const Image` symbol, so the guard has to read inline `WithImage("...")` literals as well as constant references such as `WithImage(Image)` and `WithImage(NatsTestImage.Reference)`.

### 2. Layer Boundaries
- Layers touched: none of Domain, Specifications, Persistence.Abstractions, Application or Infrastructure. Changes are only in CI/governance tooling (.github/), outside the framework's dependency graph.
- Direction of flow: one way only, from the test fixture sources under tests/ to the CI scripts, which read image references as plain text. No ProjectReference is added or changed, so the `dependency-direction` grep job in ci.yml is unaffected.

### 3. Leakage Risks
- None for provider-type leakage: no abstraction package is edited.
- Coupling: the drift guard reads C# source text in tests/ rather than a compiled contract. Inline literals, constant references and concatenation in fixtures can diverge from what the guard parses, which gives false negatives. Criterion b's --self-test has to cover each of these forms.
- Duplication: the pre-pull list lives in two places, the required 'Integration Tests (Testcontainers)' job and known-defects.yml, and can drift between them. The criterion b guard only proves that fixture images are in "the pre-pull list". If the two workflows keep separate lists, the guard has to check both, or both have to come from one source.

### 4. Cardinal Rule Review
- C.1: PASS — no ProjectReference or src/ change, so dependency direction is unchanged.
- C.2: PASS — no abstraction package is touched, so no EF, Mongo, Dapper or Redis types are introduced.
- C.3: PASS — public_surface_delta is none, and the Result PublicAPI files and ApiCompat surface are untouched.
- C.4: PASS — no persistence abstraction method is added. Pre-pulling covers the conformance images for all three persistence providers (SQL Server, Postgres, Mongo) equally.
- C.5: PASS — no `[Obsolete]` and no deprecation. No workflow job is renamed or removed, so the 11 required check names stay stable.

### 5. Known-Debt Interaction
- Y — "Verified reliability defects: `docs/Refactors/Reliability/DefectRegister.md`". This spec hardens the §R.5 KnownDefect quarantine: controls run first, and `KnownDefect!~REL-` cannot be bypassed by OR (`|`). It fixes no REL entry and does not change register statuses.
