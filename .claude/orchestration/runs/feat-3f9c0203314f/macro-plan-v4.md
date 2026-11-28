# Macro Plan

## 1. Feature Decomposition
- Make the NATS end-to-end suite deterministic and honest. "End-to-end" is the suite's name only. It does not claim coverage of the JetStream background consume loop.
  - Core publish/subscribe scenario: replace the fire-and-forget background launch and fixed-delay synchronisation with an explicit subscription registration, a broker round trip that confirms the subscription before publishing, and a bounded receive that reports a diagnostic on timeout. Every cancellation source is disposed.
  - JetStream acknowledgement scenario: replace the reachability-only check with a real JetStream round trip. Use a stream and durable consumer unique to the test. Drive messages through the provider's JetStream subscription host by its per-message processing entry point (Option D). Verify the broker-side effect of each settlement outcome (ack, nak, term) by bounded polling of broker state. Nothing swallows failures or forces a skip. This scenario covers per-message settlement only. The host's background consume loop (the runner) is not exercised and is recorded as a coverage gap.
  - Infrastructure discovery scenario: first prove that JetStream is enabled on the broker. Then show that Assert-mode discovery names a missing stream and, separately, a missing consumer. Include a positive control, bounded cancellation and disposal of the connection manager. The discoverer stays as it is.
- Remove silent-skip behaviour from suite initialisation
  - The end-to-end suite and the connection-manager integration suite stop swallowing container start failures.
  - The behaviour depends on the environment, detected by reading the CI environment variable. The tests only read it and never set it.
    - Local runs (CI not set to true): an explicit Docker availability pre-check may skip the tests. The skip reason carries a tracking id. A container start failure after a successful pre-check is a test failure.
    - CI runs (CI=true): the pre-check never skips. Docker absence or a container start failure is a test failure.
  - The skip reason's tracking id must resolve to a real item: an entry in the architecture backlog or an existing GitHub issue. Placeholders are not allowed. No existing backlog entry covers Docker availability for local test runs, so this change adds a dedicated backlog entry for it (see "Record the source-side and test-environment findings"), and the skip reason carries that entry's id. That id has the tracking-ID form the FeatureSpec requires (acceptance criterion 5): an uppercase prefix, a hyphen, then digits, in the style of the existing backlog ids.
- Make "zero skipped" a mechanical CI gate
  - Extend the CI zero-tests guard script with an opt-in `--fail-on-skipped` flag. With the flag, the script fails when the test-results file reports one or more skipped tests, in addition to its existing zero-total check. Without the flag, its behaviour is unchanged: it fails only when the reported total is zero.
  - Pass the flag only from the CI workflow's NATS test step. Every other CI step that calls the script keeps calling it without the flag and keeps its current behaviour.
  - That step runs the whole NATS test project (unit and integration tests) into one test-results file, so under the flag no test in the NATS test project may be skipped in CI, not just the integration tests.
  - The step's existing comment, which says broker tests skip when Docker is absent, is corrected to match the new CI behaviour (no skips in CI).
- Reclassify misfiled tests
  - The two classification-only failure tests move out of the integration suite into unit-category tests with no Docker dependency. Dead connection code and no-op awaits are removed.
- Enforce determinism across the NATS test project
  - Seeded fuzz tests (mapper, subject rule enforcer, subject rule set) log their seed to test output. The mapper fuzz derives its identifiers from the seeded generator, not from random identifier generation.
  - Wall-clock reads in the dead-letter contract tests and the connection-manager integration test are replaced with fixed UTC instants.
  - A project-wide scan for forbidden nondeterminism and swallowing patterns comes back clean, except for source-text guard literals. Read-only access to the CI environment variable is allowed. Setting environment variables is not.
- Record the source-side and test-environment findings without acting on the source
  - Backlog entry: the discoverer's broad JetStream-exception catch is treated as "not found". Narrowing it is an L3 decision, because it changes the exception that escapes startup.
  - Backlog entry: the background runner launch in the NATS subscription hosts mirrors the Kafka consumer host. This is a joint NATS/Kafka concurrency-safety item. The entry also records the coverage gap: the JetStream background consume loop (the runner) is not covered by the NATS test suite, and closing that gap belongs to this joint item.
  - Backlog entry: Docker availability for local runs of the NATS integration tests. This is the real item the local skip reason references. It states that CI never skips these tests, and that the CI workflow's NATS test step enforces this mechanically.
- Correct governance records
  - The multi-agent execution log (TASK 2 table and notes) and the safety summary are restated to describe the coverage that actually ships.
  - Both records state that JetStream settlement is verified through the host's per-message processing entry point, and that the JetStream background consume loop (the runner) is not covered by this suite. They point to the joint NATS/Kafka backlog item for that gap.
  - No document produced or corrected by this change may claim end-to-end consume-loop coverage.
- Closure verification
  - Nothing changes in any `src/` project.
  - The strict warnings-as-errors build passes.
  - The NATS test project passes with Docker.
  - CI's zero-tests guard for the NATS step still passes, now invoked with the opt-in skipped-tests flag.
  - In the CI run, the NATS integration tests are executed, not skipped. The NATS step reports them as run, with zero of them skipped, and this is enforced mechanically by the flag rather than by inspection.
  - Flag probe: a probe test-results file containing exactly one skipped test (and at least one executed test) makes the guard script fail when the flag is passed and pass when it is not.
  - Every other CI step that calls the guard script still calls it without the flag, and its behaviour is unchanged.
  - The local skip reason carries the id of the new local-Docker-availability backlog entry. That id has the FeatureSpec's required tracking-ID form (acceptance criterion 5): an uppercase prefix, a hyphen, then digits, in the style of the existing backlog ids. The id resolves to an existing backlog entry (or GitHub issue).
  - No governance record or backlog entry claims end-to-end consume-loop coverage.

## 2. Modules Involved
- Dsr.Architecture.Infrastructure.EDA.Providers.NATS: the system under test, used read-only. The tests exercise its JetStream subscription host (per-message processing entry point only, not the background runner), infrastructure discoverer, discovery mode, expected-consumer model and connection manager, through the existing internals visibility grant. No change.
- Dsr.Architecture.Infrastructure.EDA: exercised transitively through the provider's subscription and dispatch path. Read-only, no change.
- Dsr.Architecture.Infrastructure.EDA.Abstractions: supplies the message and settlement contracts the tests assert against. Read-only, no change (explicitly out of scope).
- Dsr.Architecture.Result: leaf package the test project already references, used for outcome assertions. Read-only, no change.

All edits fall outside `src/`: in the NATS provider's test project, in the governance documentation (backlog, execution log, safety summary), and in CI tooling limited to the CI zero-tests guard script and the CI workflow's NATS test step.

## 3. Data Flow
Fixture path, in order:
1. The test fixture reads the CI environment variable (read-only).
2. Local branch: the Docker availability pre-check runs. If Docker is absent, the tests skip with a reason that carries the tracking id of a real backlog entry.
3. CI branch: the pre-check never skips. Docker absence is a test failure.
4. The container starts with JetStream explicitly enabled. A start failure is a test failure in both branches.
5. The connection manager opens a connection to the broker.

Core path: the test registers a subscription → a broker round trip confirms the subscription is live → publish → bounded receive → assert the payload, or fail with a diagnostic.

JetStream path:
1. The test provisions a uniquely named stream and durable consumer, then publishes messages.
2. Each message is handed to the provider's JetStream subscription host through its per-message processing entry point, which applies a settlement outcome. The background runner is not involved.
3. The test reads broker-side consumer and stream state through the JetStream management context, with bounded polling.
4. It asserts:
   - ack leaves nothing pending
   - nak causes a redelivery
   - term causes no further redelivery

Discovery path:
1. The test proves JetStream is enabled (account information succeeds).
2. It runs Assert-mode discovery three times:
   - against a missing stream, expecting an error that names the stream
   - against an existing stream with a missing consumer, expecting an error that names the consumer
   - against an existing stream with no expected consumers, as a positive control that raises no error
3. Every call carries a bounded cancellation token, and the connection manager is disposed.

Unit path: classification-only tests feed failure inputs straight to the classifier, with no broker involved.

CI gate path:
1. The CI workflow's NATS test step runs the whole NATS test project and writes one test-results file.
2. It calls the CI zero-tests guard script with the opt-in skipped-tests flag.
3. The script fails if the reported total is zero (existing check) or, because the flag is present, if the reported skipped count is greater than zero.
4. All other CI steps call the script without the flag, so only the zero-total check applies to them.

Documentation flow:
- Three deferred entries go to the backlog:
  - the discoverer catch
  - the joint NATS/Kafka runner launch, which also records the consume-loop coverage gap
  - Docker availability for local runs
- The corrected coverage statements go to the execution log and safety summary. They explicitly exclude the background consume loop.

## 4. Risks
### 4.1 Architecture Risks
- Scope creep into source: making the JetStream or discovery scenarios pass reliably may tempt someone to "fix" the discoverer's broad catch or the hosts' background runner launch. Either change would alter exception or concurrency semantics under `src/` and raise this work from L1 to L3. Both must stay backlog-only.
- Provider-concept leakage through helpers: the JetStream state-polling helper, the Docker-availability helper and the CI-detection helper must stay inside the NATS test project. Moving them to a shared test or abstraction package would carry NATS.Net and Testcontainers concepts across the provider boundary.
- Coupling to non-contract internals: driving the subscription host through its per-message entry point, rather than through its runner, must use only members that belong to the internal contract. It must never reach private state by reflection. Otherwise future internal refactors would look like breaks.
- Known debt (floating package versions): adding any new package reference to the test project would extend the "no centralized package versioning" debt. The work must use only the packages already referenced.
- Shared CI tooling: the CI zero-tests guard script is used by many CI steps. Changing its default behaviour, rather than adding an opt-in flag, would silently tighten every other gate. The flag must be opt-in, and absent the flag the script's result must be identical to today's for every input.

### 4.2 Testing Risks
- Broker-state timing: JetStream redelivery and pending-ack counters converge asynchronously. Polling bounds that are too tight cause flakiness, and bounds that are too loose slow the suite. Nak redelivery also depends on the consumer's ack-wait and backoff configuration, which the test must set explicitly.
- Cross-test interference: stream and consumer names must be unique per test, so that parallel or repeated runs against a shared container do not see each other's state.
- Visibility change: removing the swallowing catches turns environments without Docker from silent passes into failures. In CI this is intended, because the NATS step must have Docker and a missing Docker daemon now fails the run. Locally, only the explicit pre-check may skip. The zero-tests guard must still see executed tests after the reclassification.
- CI detection fidelity: the CI/local split depends on the CI environment variable. GitHub Actions sets it to true, so the NATS step is covered. Two edge cases remain:
  - A CI system that does not set the variable would fall back to local behaviour and could skip.
  - A developer who sets the variable locally would get failures instead of skips.

  The closure criterion (executed, not skipped, in the CI run) guards the first case for this repository's pipeline, and the skipped-tests flag on the NATS step now turns any such skip into a CI failure. The tests read the variable only and never set it.
- Skipped-versus-executed accounting: a guard that counts discovered tests may accept a run in which the integration tests were all skipped. Today's guard script has exactly this weakness: it fails only on a zero total. The opt-in skipped-tests flag on the NATS step closes it mechanically, and the closure criterion still requires the NATS integration tests to be reported as executed, with zero skipped, in the CI run.
- Whole-project scope of the flag: the NATS step writes unit and integration results to one file, so the flag rejects a skip anywhere in the NATS test project. Any test in that project that is skipped by design in CI would now fail the step. The project must contain no such skip, and a future need for one would have to be resolved explicitly rather than tolerated.
- Skipped-count parsing: the script must read the skipped count from the test-results file's counters reliably. A wrong or missing counter could make the flag pass vacuously (always zero) or fail spuriously. The flag probe in the closure criteria (one skipped test fails with the flag and passes without it) guards against the vacuous case.
- Coverage gap (accepted): with Option D, the background consume loop is not exercised by any test. Regressions in the runner's lifecycle, loop error handling or shutdown would not be detected by this suite. The gap is accepted, recorded in the joint NATS/Kafka backlog item, and stated in the governance records.
- Discovery false positive: if JetStream is not demonstrably enabled, the discoverer's broad catch would make "missing stream" pass for the wrong reason. The account-information proof must come before the discovery assertions.
- Fuzz reproducibility: deriving identifiers from the seeded generator changes the generated corpus. Any previously passing case that depended on random identifiers is replaced by cases reproducible from the seed.

### 4.3 Governance Risks
- C.1: exposure only if a new project reference were introduced. None is planned, and the CI dependency-direction job is unaffected (the CI edit is limited to the guard script and the NATS test step). Consistent with the Pipeline Architect's PASS.
- C.2: exposure only if a NATS-specific helper moved into a shared or abstraction package (see 4.1). Consistent with PASS.
- C.3: exposure if any `src/` member, exception contract or PublicAPI declaration changed, including a "small" narrowing of the discoverer catch. The public surface delta is none. The CI tooling change is not part of the public surface. Consistent with PASS.
- C.4: exposure if the background-runner launch were replaced in the NATS hosts alone, because NATS would then diverge from the Kafka consumer host. Deferring it as a joint item preserves parity. Consistent with PASS.
- C.5: no exposure, since nothing is deprecated. Consistent with PASS.
- Governance-record accuracy: the corrected execution log and safety summary must describe only coverage that is actually delivered, so the earlier overstatement is not repeated. Specifically:
  - Both records must state that the JetStream background consume loop is not covered.
  - No document may claim end-to-end consume-loop coverage.
- Tracking-id integrity: the local skip reason must reference an id that exists when the change merges. A dangling or placeholder id would recreate an untraceable silent skip.
- Test-rule compliance: the CI/local split relies only on reading an environment variable. Setting environment variables in tests stays forbidden.
- CI gate integrity: the guard script backs the "stop CI gates passing on zero tests" fix. Any change to it must keep every existing caller's outcome unchanged, so that extending it for NATS does not weaken or silently alter other gates.

## 5. Strategic Options
- Option A: test-only closure, with source findings deferred to the backlog (as specified).
  - Zero public-surface and parity risk, and the work stays L1.
  - The discovery scenario has to compensate for the discoverer's broad catch by proving JetStream is enabled first.
  - The two source defects stay open until their own L3 and joint-item decisions.
- Option B: test closure combined with narrowing the discoverer catch. Rejected.
  - The discovery scenario becomes simpler and more honest.
  - The change becomes L3 (a different exception escapes startup) and conflicts with the FeatureSpec's out-of-scope list.
- Option C: test closure combined with replacing the background runner launch in the NATS hosts. Rejected.
  - It removes a concurrency smell.
  - NATS diverges from Kafka (C.4), and the change breaches the spec's exclusions on Kafka and `src/`.
- Option D (sub-choice within A, accepted by the user): drive JetStream settlement through the host's per-message processing entry point rather than its background runner.
  - More deterministic, with no dependence on the runner's lifecycle, and the entry point couples to a narrower internal surface.
  - It does not exercise the background consume loop. That gap is explicit: it is stated in the governance records and recorded in the joint NATS/Kafka backlog item, and no document may claim end-to-end consume-loop coverage.
- Option E (sub-choice within A, partially adopted): always fail when Docker is absent.
  - Adopted for CI runs, where Docker absence or a container start failure is a failure.
  - Not adopted for local runs, which keep an explicit pre-check skip whose reason references a real backlog entry, so developers without Docker are not blocked.
  - Trade-off: the strict signal now lands where it matters (CI), at the cost of depending on the CI environment variable to tell the two contexts apart. The skipped-tests flag (Option G) removes the residual risk that a mis-detected CI run skips silently.
- Option F (sub-choice for the tracking id): reference a GitHub issue instead of a new backlog entry.
  - Keeps the backlog smaller.
  - Depends on an external system, and the id cannot be checked from the repository alone.
  - Kept as the fallback only.
- Option G (sub-choice for the "zero skipped" criterion, adopted by the user): enforce it mechanically with an opt-in skipped-tests flag on the CI zero-tests guard script, passed only by the CI workflow's NATS test step.
  - Turns the closure criterion into a permanent gate, not a one-time inspection, so a future regression to silent skips fails CI.
  - Opt-in keeps every other caller's behaviour unchanged.
  - Cost: the edit scope grows beyond the test project into CI tooling, and the flag applies to the whole NATS test project because that step writes one results file.
  - Alternatives not adopted: making skip-failure the script's default (would tighten every other gate, outside the feedback's scope); verifying zero skipped by inspecting one CI run only (not durable).

## 6. Recommended Path
- Primary: Option A with Option D and Option G.
  - JetStream settlement: drive it through the host's per-message processing entry point, and assert every outcome against broker state with bounded polling.
  - Docker handling, applying Option E to CI:
    - CI (CI environment variable read as true, never set by the tests): Docker absence or a container start failure is a test failure.
    - Local runs: an explicit Docker availability pre-check may skip. Its reason references the id of a new entry in the architecture backlog for local Docker availability, added in the same change.
  - CI gate (Option G): add the opt-in `--fail-on-skipped` flag to the CI zero-tests guard script, pass it only from the CI workflow's NATS test step, and leave every other caller unchanged. Prove it with the flag probe: a test-results file with one skipped test fails with the flag and passes without it.
  - Backlog: record the two source findings. The joint NATS/Kafka runner entry also records that the background consume loop is not covered by the suite.
  - Governance records: correct the execution log and safety summary in the same change. Both state the consume-loop gap explicitly, and neither claims end-to-end consume-loop coverage.
  - Closure: the change closes only when the NATS integration tests are executed, not skipped, in the CI run, as enforced by the flagged guard on the NATS step, and the flag probe behaves as specified.
- Fallback 1 (settlement): use this only if the per-message entry point cannot reproduce redelivery semantics faithfully, for example if nak redelivery requires the live consume loop.
  - Drive the scenario through the host's runner, with bounded start and stop, and still make no `src/` change.
  - If the runner proves insufficiently observable, record that in the existing joint concurrency backlog item instead of altering the host.
  - The governance records then describe exactly what the runner-driven scenario verifies. They still do not claim end-to-end consume-loop coverage unless the loop's lifecycle and error paths are actually asserted.
- Fallback 2 (tracking id): if a backlog entry is not wanted, reference an existing GitHub issue instead (Option F). The issue must exist before merge, and its number must be verified, not a placeholder.

## Architecture

### 1. Domain Impact
- Aggregates, value objects, specifications: no impact. The spec changes nothing under src/, so no Domain or Domain.Specifications type is touched.
- Documentation artifacts (ARCHITECTURE_BACKLOG.md, docs/Claude/MultiAgent-ExecutionLog.md, docs/Claude/MultiAgent-SafetySummary.md): these are governance records, not architecture. Two backlog entries are added (the NatsInfrastructureDiscoverer NatsJSException catch, and Task.Run in the NATS and Kafka hosts), and the coverage claims are corrected. No domain semantics change.
- NATS provider internal types (JetStreamSubscriptionHost, NatsInfrastructureDiscoverer, DiscoveryMode, ExpectedConsumer, NatsConnectionManager): these are used only from tests through the existing InternalsVisibleTo (provider csproj line 33). Their behavior and contracts stay as they are.

### 2. Layer Boundaries
- Layers touched: Infrastructure (test project tests/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests only, read-only use of Infrastructure.EDA.Abstractions, Infrastructure.EDA and Infrastructure.EDA.Providers.NATS; Result, which the test project already references, is a leaf package)
- Direction of flow: the test project depends inward on the NATS provider, EDA, EDA.Abstractions and Result. All four ProjectReferences already exist and none is added. No src/ project reference changes, so the provider's references to EDA.Abstractions and EDA stay as they are, and the CI dependency-direction job is unaffected.

### 3. Leakage Risks
- Shared test helpers: NATS.Net types (NatsJSContext, NatsJSException, consumer and stream configs) and Testcontainers.Nats types must stay inside the NATS test project. If a helper for JetStream state polling or Docker availability checks moved into a shared test or abstraction package, it would carry provider concepts out of the provider boundary.
- Source-side fixes: if either backlog item were fixed as part of this spec (narrowing the NatsJSException catch, or replacing Task.Run in the hosts), it would change exception or concurrency semantics in src/ and turn this L1 test-only change into an L3 change. Both are correctly marked out of scope.
- Internal types: tests use internal types through InternalsVisibleTo. That is not leakage, but tests must not depend on members that are not part of the internal contract (for example private fields reached by reflection). That would make internal refactors look like breaking changes.

### 4. Cardinal Rule Review
- C.1: PASS — No src/ ProjectReference changes. The test project's existing references point inward toward Infrastructure.EDA.Abstractions and Result.
- C.2: PASS — No abstraction package is modified. NATS types stay confined to the NATS provider and its test project.
- C.3: PASS — public_surface_delta is "none". No PublicAPI files, public types or exception contracts change. The catch narrowing that would change the contract is deferred to the backlog as an L3 decision.
- C.4: PASS — No method is added to any persistence or EDA abstraction. The joint NATS/Kafka Task.Run item is deferred, so the providers do not diverge.
- C.5: PASS — No [Obsolete] attribute is added or removed and no API is deprecated.

### 5. Known-Debt Interaction
- Y — "No centralized package versioning (`Directory.Packages.props` missing)". The FeatureSpec explicitly keeps floating NATS.Net and Microsoft.Extensions versions out of scope. The test project must not add new floating package references, so the debt is not extended. No other Known Architectural Debt item is touched.

## Revision Log
- R1 — Applied the Gate 1 feedback on v1:
  - (1) The Docker pre-check skips only in local runs. Under CI=true, which the tests only read, Docker absence or a container start failure fails the tests, and closure requires that the NATS integration tests are executed, not skipped, in the CI run. Option E is now partially adopted, for CI only.
  - (2) Option D is the accepted primary. The governance records and the joint NATS/Kafka backlog item must state that the JetStream background consume loop (the runner) is not covered, and no document may claim end-to-end consume-loop coverage. This also bounds the settlement fallback.
  - (3) The skip reason's tracking id must reference a real item. No existing entry in the architecture backlog covers local Docker availability, so a third backlog entry is added in the same change, with an existing GitHub issue as the fallback (new Option F).
  - No risks or options were removed. The embedded Architecture section is kept verbatim because the feedback does not target it. Its line "Two backlog entries are added" now understates the three entries planned in sections 1, 3 and 6. This is flagged for the user rather than edited silently.
- R2 — Applied the user's feedback on v2:
  - (1) "Zero skipped" is now a mechanical CI gate (new Option G, adopted). The edit scope is extended to the CI zero-tests guard script, which gains an opt-in `--fail-on-skipped` flag, and to the CI workflow's NATS test step, the only caller that passes it. All other callers keep their current behaviour. A new closure criterion was added: a probe test-results file with one skipped test fails with the flag and passes without it.
  - (2) Updated sections 1, 2, 3, 4.1, 4.2, 4.3, 5 and 6 to match. New risks: shared-script default drift, the flag applying to the whole NATS test project because that step writes one results file, and skipped-count parsing. The existing "skipped-versus-executed accounting" risk was revised, not removed: it now records that the flag closes the gap. No risks or options were removed.
  - (3) The user explicitly accepts the Architecture section's stale "Two backlog entries" sentence as is. The section is kept verbatim. It also does not mention the CI tooling scope, and it is left unchanged under the same instruction.
- R3 — Applied the macro-approver's Required Revisions on v3:
  - (1) Replaced the repository file name of the backlog with the descriptive reference "the architecture backlog" in §1 ("Remove silent-skip behaviour", tracking-id sub-bullet), §6 (Primary, Docker handling, local-runs bullet) and R1(3). The file name now occurs only inside the embedded Architecture section, which is unchanged. Conflict resolution for R1(3): the macro-reviewer definition keeps earlier log entries unchanged, but contracts §2 (authoritative schema, "no file paths beyond project names under `src/`") applies to the whole plan, including the log. I resolved it in favour of the schema and limited the R1(3) edit to that one token swap. R1's meaning, wording and structure are otherwise unchanged, and this note records the edit.
  - (2) §1 "Remove silent-skip behaviour" and §1 "Closure verification" now state that the new local-Docker-availability backlog entry's id has the FeatureSpec's required tracking-ID form (acceptance criterion 5): an uppercase prefix, a hyphen, then digits, in the style of the existing backlog ids. Both also state that the skip reason carries that id.
  - No risks, options or sections were removed, and nothing else was changed. Flagged for the user, not edited because the feedback does not target it: acceptance criterion 5's id form also applies to the GitHub-issue fallback (Option F, Fallback 2), and a bare issue number would not satisfy it.
