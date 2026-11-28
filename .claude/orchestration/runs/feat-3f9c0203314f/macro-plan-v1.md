# Macro Plan

## 1. Feature Decomposition
- Make the NATS end-to-end suite deterministic and honest
  - Core publish/subscribe scenario: replace fire-and-forget background launch and fixed-delay synchronisation with an explicit subscription registration, a broker round-trip confirmation before publishing, and a bounded receive that reports a diagnostic on timeout. All cancellation sources are disposed.
  - JetStream acknowledgement scenario: replace the reachability-only check with a real JetStream round trip. Use a stream and durable consumer unique to the test, drive messages through the provider's JetStream subscription host, and verify the broker-side effect of each settlement outcome (ack, nak, term) by bounded polling of broker state. Nothing swallows failures or forces a skip.
  - Infrastructure discovery scenario: first prove JetStream is enabled on the broker, then show that Assert-mode discovery names a missing stream and, separately, a missing consumer. Include a positive control, bounded cancellation and disposal of the connection manager. The discoverer stays as it is.
- Remove silent-skip behaviour from suite initialisation
  - The end-to-end suite and the connection-manager integration suite stop swallowing container start failures, so a start failure fails the run.
  - Any remaining Docker-absent skip is an explicit availability pre-check whose reason carries a tracking id.
- Reclassify misfiled tests
  - The two classification-only failure tests move out of the integration suite into unit-category tests with no Docker dependency. Dead connection code and no-op awaits are removed.
- Enforce determinism across the NATS test project
  - Seeded fuzz tests (mapper, subject rule enforcer, subject rule set) log their seed to test output. The mapper fuzz derives its identifiers from the seeded generator, not from random identifier generation.
  - Wall-clock reads in the dead-letter contract tests and the connection-manager integration test are replaced with fixed UTC instants.
  - A project-wide scan for forbidden nondeterminism and swallowing patterns comes back clean, except for source-text guard literals.
- Record the source-side findings without acting on them
  - Backlog entry: the discoverer's broad JetStream-exception catch treated as "not found" (an L3 decision, because narrowing it changes the exception that escapes startup).
  - Backlog entry: background runner launch in the NATS subscription hosts, which mirrors the Kafka consumer host (a joint NATS/Kafka concurrency-safety item).
- Correct governance records
  - The multi-agent execution log (TASK 2 table and notes) and the safety summary are restated to describe the coverage that actually ships.
- Closure verification
  - Nothing changes in any `src/` project, the strict warnings-as-errors build passes, the NATS test project passes with Docker, and CI's zero-tests guard for the NATS step still passes.

## 2. Modules Involved
- Dsr.Architecture.Infrastructure.EDA.Providers.NATS: system under test, used read-only. The tests exercise its JetStream subscription host, infrastructure discoverer, discovery mode and expected-consumer model, and connection manager through the existing internals visibility grant. No change.
- Dsr.Architecture.Infrastructure.EDA: transitively exercised through the provider's subscription and dispatch path. Read-only, no change.
- Dsr.Architecture.Infrastructure.EDA.Abstractions: supplies the message and settlement contracts the tests assert against. Read-only, no change (explicitly out of scope).
- Dsr.Architecture.Result: leaf package that the test project already references, for outcome assertions. Read-only, no change.

All edits fall in the NATS provider's test project (outside `src/`) and in the governance documentation (backlog, execution log, safety summary).

## 3. Data Flow
Test fixture → explicit Docker availability pre-check (skip only with a tracking id) → container start with JetStream explicitly enabled (a failure surfaces as a test failure) → connection manager opens a connection to the broker.

Core path: the test registers a subscription → a broker round trip confirms the subscription is live → publish → bounded receive → assert the payload, or fail with a diagnostic.

JetStream path: the test provisions a uniquely named stream and durable consumer → publishes messages → the provider's JetStream subscription host consumes them and applies a settlement outcome → the test reads broker-side consumer and stream state through the JetStream management context with bounded polling → asserts:
- ack leaves nothing pending
- nak causes a redelivery
- term causes no further redelivery

Discovery path: the test proves JetStream is enabled (account information succeeds) → runs Assert-mode discovery against a missing stream (expects an error naming the stream), against an existing stream with a missing consumer (expects an error naming the consumer), and against an existing stream with no expected consumers (positive control, no error). Every call carries a bounded cancellation token, and the connection manager is disposed.

Unit path: classification-only tests feed failure inputs straight to the classifier with no broker involved.

Documentation flow: the findings from this work go to the backlog as two deferred entries, and the corrected coverage statements go to the execution log and safety summary.

## 4. Risks
### 4.1 Architecture Risks
- Scope creep into source: making the JetStream or discovery scenarios pass reliably may tempt someone to "fix" the discoverer's broad catch or the hosts' background runner launch. Either change would alter exception or concurrency semantics under `src/` and raise this from L1 to L3. Both must stay backlog-only.
- Provider-concept leakage through helpers: JetStream state-polling or Docker-availability helpers must stay inside the NATS test project. Moving them to a shared test or abstraction package would carry NATS.Net and Testcontainers concepts across the provider boundary.
- Coupling to non-contract internals: driving the subscription host directly, rather than through its runner, must use only members that belong to the internal contract and never reach private state by reflection. Otherwise future internal refactors would look like breaks.
- Known debt (floating package versions): adding any new package reference to the test project would extend the "no centralized package versioning" debt. The work must use only the packages already referenced.

### 4.2 Testing Risks
- Broker-state timing: JetStream redelivery and pending-ack counters converge asynchronously. Polling bounds that are too tight cause flakiness, and bounds that are too loose slow the suite. Nak redelivery also depends on consumer ack-wait and backoff configuration, which the test must set explicitly.
- Cross-test interference: stream and consumer names must be unique per test so that parallel or repeated runs against a shared container do not observe each other's state.
- Visibility change: removing the swallowing catches turns environments without Docker from silent passes into failures, unless the explicit pre-check is in place. CI must still have Docker available for the NATS step, and the zero-tests guard must still see executed tests after the reclassification.
- Discovery false positive: if JetStream is not demonstrably enabled, the discoverer's broad catch would make "missing stream" pass for the wrong reason. The account-information proof must come before the discovery assertions.
- Fuzz reproducibility: deriving identifiers from the seeded generator changes the generated corpus. Any previously passing case that depended on random identifiers is replaced by seed-reproducible cases.

### 4.3 Governance Risks
- C.1: exposure only if a new project reference were introduced. None is planned, and the CI dependency-direction job is unaffected. Consistent with the Pipeline Architect's PASS.
- C.2: exposure only if a NATS-specific helper moved into a shared or abstraction package (see 4.1). Consistent with PASS.
- C.3: exposure if any `src/` member, exception contract or PublicAPI declaration changed, including a "small" narrowing of the discoverer catch. The public surface delta is none. Consistent with PASS.
- C.4: exposure if the background-runner launch were replaced in the NATS hosts alone, because NATS would then diverge from the Kafka consumer host. Deferring it as a joint item preserves parity. Consistent with PASS.
- C.5: no exposure, since nothing is deprecated. Consistent with PASS.
- Governance-record accuracy: the corrected execution log and safety summary must describe only coverage that is actually delivered, so the earlier overstatement is not repeated.

## 5. Strategic Options
- Option A: test-only closure with source findings deferred to the backlog (as specified). Trade-offs: zero public-surface and parity risk, and the work stays L1. The discovery scenario has to compensate for the discoverer's broad catch by proving JetStream is enabled first. The two source defects stay open until their own L3 and joint-item decisions.
- Option B: test closure combined with narrowing the discoverer catch. Trade-offs: the discovery scenario becomes simpler and more honest, but the change becomes L3 (a different exception escapes startup) and conflicts with the FeatureSpec's out-of-scope list. Rejected.
- Option C: test closure combined with replacing the background runner launch in the NATS hosts. Trade-offs: it removes a concurrency smell, but NATS diverges from Kafka (C.4) and the change breaches the spec's exclusions on Kafka and `src/`. Rejected.
- Option D (sub-choice within A): drive JetStream settlement through the host's per-message processing entry point rather than its background runner. Trade-offs: more deterministic, with no dependence on the runner's lifecycle. It exercises less of the real consume loop and couples to a narrower internal entry point.
- Option E (sub-choice within A): always fail when Docker is absent, rather than skipping explicitly with a tracking id. Trade-offs: the strictest signal, but developers without Docker would see failures. The explicit pre-check with a tracking id is the compliant middle ground.

## 6. Recommended Path
- Primary: Option A. Drive JetStream settlement through the host's per-message processing entry point (Option D) for determinism, and assert every outcome against broker state with bounded polling. Keep an explicit Docker availability pre-check with a tracking id for local runs, and treat any container start failure after that check as a hard failure. Record both source findings in the backlog and correct the governance records in the same change.
- Fallback: if the per-message entry point cannot reproduce redelivery semantics faithfully (for example, nak redelivery requires the live consume loop), drive the scenario through the host's runner with bounded start and stop. Still make no `src/` change, and if the runner proves insufficiently observable, record that in the existing joint concurrency backlog item instead of altering the host.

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
