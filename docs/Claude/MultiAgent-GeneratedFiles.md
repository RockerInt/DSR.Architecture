# MultiAgent Generated Files — Stage 6 Production Readiness

**Run:** 2026-04-27

---

## Added (4 files)

### 1. `src/Dsr.Architecture.Infrastructure.EDA.Providers.NATS/Startup/NatsStartupHostedService.cs`

- **Purpose (TASK 1):** `IHostedService` that resolves `NatsStartupOrchestrator` and runs the three-phase pipeline at app start.
- **Type:** `internal sealed class NatsStartupHostedService : IHostedService`.
- **Co-located internal type:** `NatsStartupRequestSource` — accumulator for intents, declarations, expected infrastructure, and discovery mode.
- **IEG Tier:** HIGH.
- **Classification:** T1.

### 2. `tests/.../Startup/NatsStartupHostedServiceTests.cs`

- **Purpose (TASK 1 verification):** 4 unit tests covering Phase-1 failure propagation, Phase-3 failure propagation, StopAsync no-op, RequestSource builder behavior.
- **CI-blocking:** yes.

### 3. `tests/.../EndToEnd/NatsProviderEndToEndTests.cs`

- **Purpose (TASK 2):** 6 `[SkippableFact]` integration tests covering the 5 user-mandated scenarios.
- **Docker-gated:** skips cleanly via `Skip.IfNot(_dockerAvailable, ...)` when Docker is absent.
- **CI-blocking:** when Docker is available; skipped otherwise.

### 4. `tests/.../Telemetry/ObservabilityVerificationTests.cs`

- **Purpose (TASK 3):** 7+ trace-completeness assertions across the publish / consume / DLQ enrichment surfaces.
- **CI-blocking:** yes.

---

## Modified (1 file)

### `src/.../Configuration/NatsTransportBuilder.cs`

- **Change:** Registers `NatsStartupRequestSource` (singleton) + `NatsStartupHostedService` (via `AddHostedService<>`). Two new lines.
- **Behavioral impact:** Application now starts the orchestrator automatically.

### `.claude/orchestration/context.json`

- **Change:** Stage 6 state + history entries.

---

## Public Surface Delta

**Zero.** Both new types are `internal`. The hosted-service registration is observable via DI but adds no public symbol.

---

## TASK ⇄ Test Map

| TASK | Spec requirement | Verification |
|------|------------------|--------------|
| 1 | IHostedService resolves orchestrator | `NatsStartupHostedService` ctor takes `NatsStartupOrchestrator` (verified at runtime by DI resolution) |
| 1 | Executes RunAsync on app start | `StartAsync` calls `_orchestrator.RunAsync(...)` (verified by `RequestSource_Builds_StartupRequest_With_All_Inputs` + Phase-1/3 failure tests) |
| 1 | Fails application if startup fails | `try/catch` rethrows; behavioral test `StartAsync_Throws_When_Phase1_Validation_Fails` |
| 2.1 | publish → consume flow | `Scenario1_Publish_To_Subject_Reaches_Subscriber` |
| 2.2 | retry behavior (transient vs terminal) | `Scenario2_Transient_Failures_Are_Classified_As_Retriable` + `Scenario2_Terminal_Failures_Are_Classified_As_NonRetriable` |
| 2.3 | DLQ emission | `Scenario3_DLQ_Subject_Receives_Message_With_Augmentation_Headers` |
| 2.4 | JetStream ack/nak/term | `Scenario4_JetStream_Ack_Disposition_Is_Honored_By_Broker` (broker reachability + Step-21 unit tests for full mapping) |
| 2.5 | startup failure when infra missing (Assert mode) | `Scenario5_Startup_Fails_When_Expected_Stream_Is_Missing_Under_Assert_Mode` |
| 3 | traces emitted correctly | All `Enrich*_Emits_All_Required_Attributes_*` tests |
| 3 | DLQ events observable | `EnrichDlq_Emits_All_Required_Attributes_Including_Reason` |
| 3 | no missing attributes | `AssertAllPresent` helper + per-surface required-key arrays |

---

## CI-Blocking Guards (status after Stage 6)

| Guard | State |
|-------|-------|
| `CapabilityRuntimeIsolationGuard` | ✅ unchanged |
| `BindingImmutabilityGuard` | ✅ unchanged |
| `ConnectionDescriptorImmutabilityGuard` | ✅ unchanged |
| `ConnectionManagerPureExecutorGuard` | ✅ unchanged |
| `OptionsRuntimeIsolationGuard` (Stage 5) | ✅ unchanged |

---

## Not Generated

- **No new architectural guard.** Existing guards remain sufficient. Stage 6 is integration / verification, not architectural enforcement.
- **No test csproj edit.** `Microsoft.Extensions.Hosting.Abstractions` is already a dep of the production project; tests inherit transitively.
- **No JetStream stream-creation helper** — out of Stage 6 scope; Phase 3 remains read-only per Step 22.

---

## File Scope Verification

- Production: 1 new file under `src/…Providers.NATS/Startup/`; 1 modification to `src/…Providers.NATS/Configuration/NatsTransportBuilder.cs` (registration only).
- Tests: 3 new files (`tests/…Startup/`, `tests/…EndToEnd/`, `tests/…Telemetry/`).
- State: `.claude/orchestration/context.json`.
- Governance: four `docs/Claude/MultiAgent-*.md`.
- No file under any other location touched.
- Kafka provider, EDA.Abstractions, CLAUDE.md untouched.

---

<!-- run:exec-4b31d681-3469-4eb4-a016-f3015e0e2735 -->
## Run FS-NATS-CLOSE — Generated Files

Run `feat-3f9c0203314f`. These are the files that are new relative to `main`: the `new` rows of Micro Plan v3, plus test files created in earlier steps of this run.

| file | kind | owner |
|------|------|-------|
| `.github/scripts/fixtures/assert-tests-ran/one-skipped.trx.xml` | probe TRX fixture (1 passed, 1 NotExecuted). Named `.trx.xml` because `*.trx` is git-ignored | tester |
| `tests/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests/Infrastructure/NatsBrokerTestBase.cs` | public abstract `IAsyncLifetime` broker-lifecycle base; doc comment records the CS0060/HC4, Option D/K.3.3 and FF-T01 justifications | tester |
| `tests/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests/Infrastructure/NatsE2eDescriptors.cs` | internal descriptor fixture for the E2E scenarios | tester |
| `tests/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests/Infrastructure/NatsTestEnvironment.cs` | internal CI/local Docker gate: reads `CI` only, local skip reason carries `TESTING-ENV-001`, CI failure carries the probe exception | tester |
| `tests/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests/Unit/NatsTestEnvironmentTests.cs` | unit tests for the decision table, the tracking-id resolution and the CI failure message | tester |
| `docs/Claude/featurespecs/FS-NATS-CLOSE.json` | FeatureSpec, committed before the run as `d9205b2` | orchestrator |

- The `Scenario2_*` tests named in this file's earlier run section are gone. This run first moved them to `Bus/NatsCoreEventPublisherTests.cs`, then removed them as duplicates of the existing `Classify_*` unit tests.
- `Infrastructure/NatsTestEnvironmentTests.cs` existed only briefly during step 1 and was moved to `Unit/`, so it is not in the PR.
<!-- /run:exec-4b31d681-3469-4eb4-a016-f3015e0e2735 -->
<!-- run:exec-ffd5f0b8-c0d2-441d-89bc-9bfea00a21a0 -->
## Run FS-RETRY-DETERMINISM — Generated Files

Run `feat-07fdee2fed47`. Neither Micro Plan has a `new` row and the tester created no test file: every change modifies an existing file.

| file | kind | owner |
|------|------|-------|
| `docs/Claude/featurespecs/FS-RETRY-DETERMINISM.json` | FeatureSpec, committed before the run as `7f1fd1e` | orchestrator |

- New tests inside an existing file: `Retry_WithExponentialBackoff_ShouldRethrow_WhenRetriesExhausted` and `Convergence_ShouldIncludeFinalProbeFailure_WhenFinalProbeThrows` in `ResilienceScenarioTests` (FailureInjectionTests.cs).
<!-- /run:exec-ffd5f0b8-c0d2-441d-89bc-9bfea00a21a0 -->
<!-- run:exec-3bb24864-ace2-42bf-92e3-192326109ff5 -->
## Run FS-NATS-CI-PULL — Generated Files

Run `feat-cfcd482aea51`. The `new` rows of Micro Plan v1, plus the FeatureSpec.

| file | kind | owner |
|------|------|-------|
| `tests/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests/Infrastructure/NatsTestImage.cs` | `internal static class NatsTestImage` holding the single `internal const string Reference` (the pinned NATS test image; the CI pre-pull step reads this declaration) | tester |
| `docs/Claude/featurespecs/FS-NATS-CI-PULL.json` | FeatureSpec, committed before the run as `0ce84b5` | orchestrator |
<!-- /run:exec-3bb24864-ace2-42bf-92e3-192326109ff5 -->
<!-- run:exec-a3b711e0-4b32-47c4-9448-efac71eb616d -->
## Run FS-QGS-A — Generated Files

Run `feat-d741cbb44f51`. Micro Plan v2 has no `new` rows; every change is a `modify`.

| file | kind | owner |
|------|------|-------|
| `docs/Claude/featurespecs/FS-QGS-A.json` | FeatureSpec, revalidated; committed before the run as `e83f847` | orchestrator |
<!-- /run:exec-a3b711e0-4b32-47c4-9448-efac71eb616d -->
<!-- run:exec-29817ae0-46e0-48fe-88e1-20e1f7aca268 -->
## Run FS-RELEASE-SAFETY — Generated Files

Run `feat-ade75bd48854`. `new` rows of Micro Plan v1 plus new test files.

| file | kind | owner |
|------|------|-------|
| `.github/scripts/fixtures/release/FixtureLib/FixtureLib.csproj` | release fixture | implementer (step 1) |
| `.github/scripts/fixtures/release/FixtureLib/Widget.cs` | release fixture | implementer (step 1) |
| `.github/scripts/fixtures/release/cases.json` | release fixture | implementer (step 1) |
| `.github/scripts/release/ApiDump.cs` | release tooling | implementer (step 1) |
| `.github/scripts/release/discovery.py` | release tooling | implementer (step 1) |
| `.github/scripts/release/feed.py` | release tooling | implementer (step 1) |
| `.github/scripts/release/graph.py` | release tooling | implementer (step 1) |
| `.github/scripts/release/preflight.py` | release tooling | implementer (step 1) |
| `.github/scripts/release/push.py` | release tooling | implementer (step 1) |
| `.github/scripts/release/release.py` | release tooling | implementer (step 1) |
| `.github/scripts/release/report.py` | release tooling | implementer (step 1) |
| `.github/scripts/release/self_test.py` | network-free self-test runner | tester (step 1) |
| `.github/scripts/release/check-release-wiring.sh` | release wiring conformance check | tester (step 2) |
| `docs/Claude/featurespecs/FS-RELEASE-SAFETY.json` | FeatureSpec, committed before the run as `7fdaa21` | orchestrator |
<!-- /run:exec-29817ae0-46e0-48fe-88e1-20e1f7aca268 -->
<!-- run:exec-cb5a53ce-4af3-40ad-a381-13d54050857b -->
## Run FS-CLOSE-HYGIENE — Generated Files

Run `feat-7f78ca065fa2`. `new` rows of Micro Plan v1.

| file | kind | owner |
|------|------|-------|
| `.github/scripts/check-governance-docs.py` | governance-docs checker (stdlib Python, offline, `--self-test`) | implementer |
| `.github/scripts/fixtures/governance-docs/cases.json` | checker self-test manifest (18 cases) | implementer |
| `.github/scripts/governance-docs-exceptions.txt` | known findings outside the six changed docs (1 line, GOVDOCS-001) | implementer |
| `docs/Claude/featurespecs/FS-CLOSE-HYGIENE.json` | FeatureSpec (5843f46, amended 2b3911c) | orchestrator |
<!-- /run:exec-cb5a53ce-4af3-40ad-a381-13d54050857b -->
<!-- run:exec-4fba1e3c-54c6-4a45-9b39-ed5f5fd2ade5 -->
## Run FS-PREFLIGHT-TFM — Generated Files

Run `feat-de80d043cdcf`. Micro Plan v1 has no `new` rows; every repo change is a `modify`.

| file | kind | owner |
|------|------|-------|
| `docs/Claude/featurespecs/FS-PREFLIGHT-TFM.json` | FeatureSpec (c7efeaf) | orchestrator |
<!-- /run:exec-4fba1e3c-54c6-4a45-9b39-ed5f5fd2ade5 -->
<!-- run:exec-9a48ead5-573d-41ab-a7f5-6c0f72659f19 -->
## Run FS-CI-REQUIRED — Generated Files

Run `feat-e7fd67032b90`. Micro Plan v1 has no `new` rows; every repo change is a `modify`.

| file | kind | owner |
|------|------|-------|
| `docs/Claude/featurespecs/FS-CI-REQUIRED.json` | FeatureSpec (drafted 2026-11-29, committed with this run) | orchestrator |
<!-- /run:exec-9a48ead5-573d-41ab-a7f5-6c0f72659f19 -->
<!-- run:exec-7d0a48f5-1bf9-46a3-897e-ba83741b1578 -->
## Run FS-REL-01a-QUARANTINE — Generated Files

Run `feat-daa49cd7083b`, Micro Plan v5 rows with change_type `new`:

- `.github/scripts/check-test-filters.py`
- `.github/scripts/fixtures/test-filters/cases.json`
- `tests/Dsr.Architecture.Conformance.Eda.Tests/Composition/EdaCompositionReproTests.cs`
- `tests/Dsr.Architecture.Conformance.Eda.Tests/Dsr.Architecture.Conformance.Eda.Tests.csproj`
- `tests/Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaContainers.cs`
- `tests/Dsr.Architecture.Conformance.Eda.Tests/Nats/NatsReproTests.cs`
- `tests/Dsr.Architecture.Conformance.Eda.Tests/Persistence/EfPostgreSql/EfPostgresTranslationTests.cs`
- `tests/Dsr.Architecture.Infrastructure.Caching.Tests/Conformance/CachingContractControlTests.cs`
- `tests/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/AssemblyInfo.cs`
- `tests/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Composition/EdaInboxCompositionReproTests.cs`
- `tests/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests.csproj`
- `tests/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaContainers.cs`
- `tests/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/KafkaReproTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/ApplicationPipelineCompositionReproTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/CachedRepositoryCompositionReproTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/CompositionReproTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/EfMultiContextCompositionReproTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/MongoOutboxCompositionReproTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Dapper/DapperSqliteTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/EntityFramework/EfAlternatePathTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/EntityFramework/EfReproTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Containers.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Mongo/MongoReproTests.cs`
<!-- /run:exec-7d0a48f5-1bf9-46a3-897e-ba83741b1578 -->

<!-- run:exec-76e0c467-15b7-4da2-ad24-0a7f67364bf1 -->
## Run FS-REL-01a-CI-FIX — Generated Files

Run `feat-4035c34fc41e`, Micro Plan v1 rows with change_type `new`:

- `.github/scripts/container-images.py`
- `.github/scripts/fixtures/container-images/cases.json` (44 self-test cases)
<!-- /run:exec-76e0c467-15b7-4da2-ad24-0a7f67364bf1 -->

<!-- run:exec-13f2faa8-2f0b-489f-aac3-002e4147f20a -->
## Run FS-QGS-RATCHET — Generated Files

Run `feat-8b46a81fa82a`, Micro Plan v3 rows with change_type `new`:

- `tools/Dsr.Qgs/Core/ScoredSetMembership.cs`
- `tests/Dsr.Qgs.Tests/Core/BaselineDriftRuleCultureTests.cs`
- `tests/Dsr.Qgs.Tests/Core/BaselineMetaIoTests.cs`
- `tests/Dsr.Qgs.Tests/Core/ScoredSetMembershipTests.cs`
<!-- /run:exec-13f2faa8-2f0b-489f-aac3-002e4147f20a -->

<!-- run:exec-9efca27c-251f-4038-9a84-dd99c90c4685 -->
## Run FS-REL-02a-PERSISTENCE — Generated Files

Run `feat-49461e3c8321`, Micro Plan v3 rows with change_type `new`:

- `src/Dsr.Architecture.Persistence.Abstractions/RepositoryRegistration.cs`
- `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/EfPersistenceBuilder.cs`
- `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/MongoPersistenceBuilder.cs`
- `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Repositories/MongoRepository.cs`
- `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperPersistenceBuilder.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/RepositoryRegistrationTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/EfPersistenceCompositionTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/MongoPersistenceCompositionTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/DapperPersistenceCompositionTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/ObsoleteMessageReleaseNotesTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/CompositionAssertions.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/ReadmeSnippets/ReadmeSampleSources.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/ReadmeSnippets/ReadmeSnippetCompiler.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/ReadmeSnippets/ReadmeSnippetExtractor.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/ReadmeSnippets/README.md`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/ReadmeSnippets/ReadmeSnippetTests.cs`

Also new on disk, under a `modify` row: `docs/Releases/2.0/RELEASE-NOTES.md` (the file did not exist yet; gitignored path, force-added).
<!-- /run:exec-9efca27c-251f-4038-9a84-dd99c90c4685 -->

<!-- run:exec-1f9c62f0-fceb-46f1-9b74-88df38ccefb0 -->
## Run FS-REL-01c-QUARANTINE-REVIEW — Generated Files

Run `feat-a8d79aa6ca9b`, Micro Plan v2 rows with change_type `new` (v3 and v4 created no file):

- `tests/Dsr.Architecture.Conformance.Core.Tests/Dsr.Architecture.Conformance.Core.Tests.csproj`
- `tests/Dsr.Architecture.Conformance.Core.Tests/Infrastructure/ConsoleCaptureCollection.cs`
- `tests/Dsr.Architecture.Conformance.Core.Tests/Infrastructure/CoreOrder.cs`
- `tests/Dsr.Architecture.Conformance.Core.Tests/Infrastructure/StubHttpMessageHandler.cs`
- `tests/Dsr.Architecture.Conformance.Core.Tests/Provider/ProviderClientReproTests.cs`
- `tests/Dsr.Architecture.Conformance.Core.Tests/Result/OutcomeSerializationReproTests.cs`
- `tests/Dsr.Architecture.Conformance.Core.Tests/Specifications/SpecificationCompositionReproTests.cs`
- `tests/Dsr.Architecture.Conformance.Core.Tests/TryCatch/TryCatchReproTests.cs`
- `tests/Dsr.Architecture.Conformance.Core.Tests/Utilities/WebUtilitiesHeaderReproTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/ApplicationPipelineHarness.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Application/IdempotencyReproTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Application/PipelineBehaviorReproTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Application/ProblemDetailsLeakReproTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/EntityFramework/ShapeKeyReproTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/EntityFramework/EfPostgresUnitOfWorkReproTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Mongo/MongoOutboxLeaseReproTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Mongo/MongoAnalyticsReproTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Dapper/DapperAnalyticsReproTests.cs`
- `tests/Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/ApplicationPipelineSeams.cs`
- `tests/Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/RecordingOutbox.cs`
- `tests/Dsr.Architecture.Conformance.Eda.Tests/Idempotency/InFlightIdempotencyReproTests.cs`
- `tests/Dsr.Architecture.Conformance.Eda.Tests/Bus/PublishOptionsReproTests.cs`
- `tests/Dsr.Architecture.Conformance.Eda.Tests/Outbox/EfOutboxFactoryReproTests.cs`
- `tests/Dsr.Architecture.Analyzers.Tests/Infrastructure/MetadataReferenceAnalyzerRunner.cs`
- `tests/Dsr.Architecture.Analyzers.Tests/DSR0007MetadataReferenceReproTests.cs`
<!-- /run:exec-1f9c62f0-fceb-46f1-9b74-88df38ccefb0 -->

<!-- run:exec-0c4f6ce7-a7f2-4a4b-af0f-4281efe8d526 -->
## Run FS-TESTING-GOVERNANCE-005 — Generated Files

Run `feat-1a4436207939`, Micro Plan v1 rows with change_type `new`:

- `.github/scripts/check-fitness-floor.py`
- `.github/scripts/fitness-function-floor.txt`
- `.github/scripts/fixtures/assert-tests-ran/three-passed.trx.xml`
- `.github/scripts/fixtures/fitness-floor/cases.json`
- `.github/scripts/test-assert-tests-ran.sh`
- `docs/Claude/FitnessFunctionInventory.md`

New tests inside a `modify` row: the FF-T07 self-test in `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FitnessFunctions/TestingGovernancePhase4Tests.cs` (one `[Theory]` with two `using static` rows that must not be flagged, one `[Fact]` for a static mutable field that must be flagged).
<!-- /run:exec-0c4f6ce7-a7f2-4a4b-af0f-4281efe8d526 -->

<!-- run:exec-5c3f8788-e2a4-42ee-b26f-1b44712b4c91 -->
## Run FS-REL-RELEASE-GATE — Generated Files

Run `feat-6a0a712b4777`, Micro Plan v1 rows with change_type `new`:

- `.github/CODEOWNERS`
- `.github/release-exceptions.json`
- `.github/scripts/fixtures/release/register-gate-cases.json`
- `.github/scripts/release/register.py`

New tests inside `modify` rows: three cases in `.github/scripts/fixtures/fitness-floor/cases.json` (unresolvable base ref fails; resolvable base without floor file skips; base floor not a positive integer fails); cases c09c and c09d in `.github/scripts/test-assert-known-defects.sh` (wide header with "Affected packages" parses; column-count check still active); the `--group register` groups in `.github/scripts/release/self_test.py` (39 fixture cases, `REQUIRED_REGISTER_CASES`, real-register and real-exceptions parses, CODEOWNERS check, report renders, discovery PackageId, `release.py run` subprocess cases including one real-mode blocked plan refused by `push`).
<!-- /run:exec-5c3f8788-e2a4-42ee-b26f-1b44712b4c91 -->

<!-- run:exec-c7b8a545-db5c-4f7c-9e5e-fb7ac0bc3685 -->
## Run FS-DR-04 — Generated Files

Run `feat-773c58f6a946`, Micro Plan v2 rows with change_type `new`:

- `.github/scripts/consumer-restore.py`
- `.github/scripts/dependency-graph/allowed-edges.json`
- `.github/scripts/dependency-graph/check.py`
- `.github/scripts/dependency-graph/csproj_graph.py`
- `.github/scripts/dependency-graph/legacy-comparison.md` (generated by `check.py legacy-comparison --write`)
- `.github/scripts/fixtures/consumer-restore/cases.json`
- `.github/scripts/fixtures/dependency-graph/cases.json` (22 cases)
- `src/Directory.Packages.props`
- `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Infrastructure/DeclaredProviderDependencies.cs`
- `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Packaging/ProviderDependencyFidelityTests.cs`
- `tests/Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests/Infrastructure/DeclaredProviderDependencies.cs`
- `tests/Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests/Packaging/ProviderDependencyFidelityTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/DeclaredProviderDependencies.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Packaging/ProviderDependencyFidelityTests.cs`

New tests: 5 declared-vs-loaded cases (EF.Tests 1, Mongo.Tests 1, Persistence.Conformance.Tests Theory 3, all `Category=Conformance`); the consumer-restore self-test; the dependency-graph self-test (3 injected edges, expiry boundary, unlisted project, stale exceptions, DEBT-001 exactness, CPM and Newtonsoft cases, real-tree pass, legacy-comparison freshness).
<!-- /run:exec-c7b8a545-db5c-4f7c-9e5e-fb7ac0bc3685 -->

<!-- run:exec-0886abfd-b89b-4c65-beea-accd2fe7ce59 -->
## Run FS-DR-04-FIX — Generated Files

Run `feat-33b543af86ea`, Micro Plan v1 rows with change_type `new`:

- `.github/scripts/consumer-restore-exceptions.json`

Modified: `.github/scripts/consumer-restore.py`, `.github/scripts/fixtures/consumer-restore/cases.json` (+19 `exception_cases`: reconcile 5, register 9, sln 1, plan 1, outputs 3).
<!-- /run:exec-0886abfd-b89b-4c65-beea-accd2fe7ce59 -->

<!-- run:exec-1c96059f-62f5-445e-87a5-93e2c2ea7e6c -->
## Run FS-DR-04-FIX2 — Generated Files

Run `feat-ef02aa5ba2dc`, Micro Plan v1 rows with change_type `new`:

- `global.json`
- `.github/scripts/check-sdk-version.py`
- `.github/scripts/fixtures/sdk-version/cases.json` (27 cases)
<!-- /run:exec-1c96059f-62f5-445e-87a5-93e2c2ea7e6c -->

<!-- run:exec-3253b70d-dd6a-40f0-91d4-c4fd1ff25d06 -->
## Run FS-DR-04-FIX3 — Generated Files

Run `feat-f788285592da`, Micro Plan v1 rows with change_type `new`:

- `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Packaging/ProviderDependencyFidelityRuleTests.cs`
- `tests/Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests/Packaging/ProviderDependencyFidelityRuleTests.cs`
- `tests/Dsr.Architecture.Persistence.Conformance.Tests/Packaging/ProviderDependencyFidelityRuleTests.cs`
<!-- /run:exec-3253b70d-dd6a-40f0-91d4-c4fd1ff25d06 -->

<!-- run:exec-e54942cb-0b78-4c1b-bacd-ce9c768c5517 -->
## Run FS-DR-MEDIATR — Generated Files

Run `feat-bb9203a99b1d`, Micro Plan rows with change_type `new`, plus new test files:

- `src/Dsr.Architecture.Application/UseCases/IUseCaseHandler.cs`
- `src/Dsr.Architecture.Application/UseCases/IUseCaseBehavior.cs`
- `src/Dsr.Architecture.Application/UseCases/IUseCaseDispatcher.cs`
- `src/Dsr.Architecture.Application/Dispatching/UseCaseDispatcher.cs`
- `src/Dsr.Architecture.Application/Dispatching/UseCaseHandlerRegistration.cs`
- `src/Dsr.Architecture.Application/Dispatching/UseCaseInvoker.cs`
- `src/Dsr.Architecture.Infrastructure.EDA/Consumers/UseCaseConsumerDispatcher.cs` (rename of MediatorConsumerDispatcher.cs)
- `benchmarks/Dsr.Architecture.Benchmarks/Dsr.Architecture.Benchmarks.csproj`
- `benchmarks/Dsr.Architecture.Benchmarks/Program.cs`
- `benchmarks/Dsr.Architecture.Benchmarks/UseCaseDispatchBenchmarks.cs`
- `docs/Refactors/Reliability/Evidence/FS-DR-MEDIATR/benchmark-mediatr-14-baseline.md`
- `docs/Refactors/Reliability/Evidence/FS-DR-MEDIATR/benchmark-usecase-dispatcher.md`
- `docs/Refactors/Reliability/Evidence/FS-DR-MEDIATR/package-validation.md`
- `tests/Dsr.Architecture.Application.Tests/Dispatching/UseCaseContractFitnessTests.cs`
- `tests/Dsr.Architecture.Application.Tests/Dispatching/UseCaseDispatcherCompositionTests.cs`
- `tests/Dsr.Architecture.Application.Tests/Dispatching/UseCaseHandlerRegistrationTests.cs`
- `tests/Dsr.Architecture.Application.Tests/Infrastructure/InMemoryAssemblyCompiler.cs`
- `tests/Dsr.Architecture.Application.Tests/Infrastructure/PipelineOrderRecorder.cs`
- `tests/Dsr.Architecture.Application.Tests/Infrastructure/ReleaseNotesSnippetExtractor.cs`
- `tests/Dsr.Architecture.Application.Tests/ReleaseNotes/ReleaseNotesSnippetTests.cs`
- `tests/Dsr.Architecture.Eda.Tests/Consumers/UseCaseConsumerDispatcherTests.cs`
<!-- /run:exec-e54942cb-0b78-4c1b-bacd-ce9c768c5517 -->

<!-- run:exec-00aacd08-5b4c-4f6b-922d-5264c846039e -->
## Run FS-DR-MEDIATR-FIX — Generated Files

Run `feat-3cc2dbe28c55`, Micro Plan rows with change_type `new`:

- `src/Dsr.Architecture.Application/Dispatching/UseCaseRegistrationState.cs`
- `src/Dsr.Architecture.Application/Dispatching/UseCaseHandlerStartupValidation.cs`
- `tests/Dsr.Architecture.Application.Tests/Dispatching/UseCaseCrossCallCompositionTests.cs`
- `tests/Dsr.Architecture.Application.Tests/Dispatching/UseCaseDispatcherFailurePathTests.cs`
- `tests/Dsr.Architecture.Application.Tests/Readme/ApplicationReadmeSnippetTests.cs`
<!-- /run:exec-00aacd08-5b4c-4f6b-922d-5264c846039e -->
