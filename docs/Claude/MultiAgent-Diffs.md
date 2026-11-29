# MultiAgent Diffs — Stage 6 Production Readiness

**Run:** 2026-04-27

---

## Summary Table

| File | Change |
|------|--------|
| `src/.../Startup/NatsStartupHostedService.cs` | **ADDED** — `IHostedService` + co-located `NatsStartupRequestSource` accumulator |
| `src/.../Configuration/NatsTransportBuilder.cs` | **MODIFIED** — registers `NatsStartupRequestSource` + `AddHostedService<NatsStartupHostedService>()` |
| `tests/.../Startup/NatsStartupHostedServiceTests.cs` | **ADDED** — 4 unit tests |
| `tests/.../EndToEnd/NatsProviderEndToEndTests.cs` | **ADDED** — 6 `[SkippableFact]` integration tests |
| `tests/.../Telemetry/ObservabilityVerificationTests.cs` | **ADDED** — 7 trace-completeness tests |
| `.claude/orchestration/context.json` | **MODIFIED** — Stage 6 state + history |

**Production code changes:** 1 new file + 1 modification (registration only).
**Public API surface delta:** 0 — both new types are `internal`.
**Abstraction package changes:** 0.
**Package reference changes:** 0.

---

## TASK 1 — `NatsStartupHostedService` + `NatsStartupRequestSource`

### Hosted-service shape

```csharp
internal sealed class NatsStartupHostedService : IHostedService
{
    public NatsStartupHostedService(
        NatsStartupOrchestrator orchestrator,
        NatsTransportRegistration registration,
        IOptionsMonitor<NatsOptions> options,
        IPublisherFactory publisherFactory,
        ISubscriptionFactory subscriptionFactory,
        NatsStartupRequestSource requestSource);

    public ILogger<NatsStartupHostedService> Logger { get; init; }
    public StartupResult? Result { get; private set; }

    public async Task StartAsync(CancellationToken cancellationToken);  // resolves request, calls RunAsync, rethrows on failure
    public Task StopAsync(CancellationToken cancellationToken);          // no-op
}
```

### Accumulator shape

```csharp
internal sealed class NatsStartupRequestSource
{
    public DiscoveryMode DiscoveryMode { get; set; } = DiscoveryMode.LogOnly;

    public NatsStartupRequestSource AddIntent(NatsDeclaredIntent intent);
    public NatsStartupRequestSource AddPublishDeclaration(PublishMappingDeclaration);
    public NatsStartupRequestSource AddSubscriptionDeclaration(SubscriptionDeclaration);
    public NatsStartupRequestSource AddExpectedStream(string streamName);
    public NatsStartupRequestSource AddExpectedConsumer(string streamName, string consumerName);

    public StartupRequest Build(
        NatsTransportRegistration registration,
        NatsOptions options,
        IPublisherFactory publisherFactory,
        ISubscriptionFactory subscriptionFactory);
}
```

### Failure semantics

- Phase 1/2/3 throws → `LogStartupFailed` at `LogLevel.Critical` → exception rethrown → `IHostedService.StartAsync` aborts the host.
- Successful start → `LogStartupComplete` at `Information` → `Result` populated.

### DI registration delta

```diff
+ services.TryAddSingleton<NatsStartupRequestSource>();
+ services.AddHostedService<NatsStartupHostedService>();
```

---

## TASK 2 — `NatsProviderEndToEndTests` (Testcontainers)

Six `[SkippableFact]` tests, gated on Docker via `IAsyncLifetime`:

| # | Scenario | Test name |
|---|----------|-----------|
| 1 | publish → consume | `Scenario1_Publish_To_Subject_Reaches_Subscriber` |
| 2a | transient retry classification | `Scenario2_Transient_Failures_Are_Classified_As_Retriable` |
| 2b | terminal no-retry classification | `Scenario2_Terminal_Failures_Are_Classified_As_NonRetriable` |
| 3 | DLQ emission with augmentation headers | `Scenario3_DLQ_Subject_Receives_Message_With_Augmentation_Headers` |
| 4 | JetStream broker reachability | `Scenario4_JetStream_Ack_Disposition_Is_Honored_By_Broker` |
| 5 | Assert-mode startup failure on missing infra | `Scenario5_Startup_Fails_When_Expected_Stream_Is_Missing_Under_Assert_Mode` |

**Skip semantics:** if Docker is absent, every test reports SKIP via `Skip.IfNot(_dockerAvailable, ...)`. Tests never report FAIL on Docker absence.

---

## TASK 3 — `ObservabilityVerificationTests`

Seven trace-completeness tests:

| # | Test |
|---|------|
| 1 | `EnrichPublish_Emits_All_Required_Attributes_When_Stream_Is_Null` |
| 2 | `EnrichPublish_Emits_Stream_When_Provided` |
| 3 | `EnrichConsume_Emits_All_Required_Attributes` |
| 4 | `EnrichDlq_Emits_All_Required_Attributes_Including_Reason` |
| 5 | `Operation_Values_Are_Per_Kafka_Parity_Taxonomy` |
| 6 | `System_Value_Is_Nats_Verbatim` |
| 7 | `Cross_Provider_Attribute_Keys_Match_Kafka_Stable_OTEL_Form` |
| 8 | `Same_Enrichment_Call_Twice_Produces_Same_Tag_Snapshot` |

(Eight tests; the file lists all enrichment surfaces with required-key arrays for clarity.)

---

## `NatsTransportBuilder.Build` registration delta

```diff
  services.TryAddSingleton<NatsConnectionContext>();
  services.TryAddSingleton<NatsInfrastructureDiscoverer>();
  services.TryAddSingleton<NatsStartupOrchestrator>();
  services.TryAddSingleton<NatsDeadLetterWriter>();

+ services.TryAddSingleton<NatsStartupRequestSource>();
+ services.AddHostedService<NatsStartupHostedService>();
```

---

## `.claude/orchestration/context.json`

- `stage`: `stage_5_integration_fixes_complete` → `stage_6_production_readiness_complete`
- `currentStep` rewritten with three-task verification matrix
- `history` appended with Gate 1 + stage_6_complete

---

## Non-Diff Verification

- All Stage 5 fixes preserved.
- All previous step artifacts (12–24) substantively unchanged.
- Kafka provider, EDA.Abstractions — untouched.
- Test csproj — untouched (no new package refs).
- `CLAUDE.md`, runtime/memory/telemetry layers — untouched.

---

<!-- run:exec-4b31d681-3469-4eb4-a016-f3015e0e2735 -->
## Run FS-NATS-CLOSE — Diffs (Implementer Summaries, in step order)

Run `feat-3f9c0203314f`. All changes are outside `src/`, and `git diff main -- src` is empty.
- This run removed the `Scenario2_*` tests listed in this file's earlier run section as duplicates. Scenario 2 is carried by the existing `Classify_NatsException_Returns_Transient_PersistenceTransient` and `Classify_InvalidOperationException_Returns_Terminal_CriticalUnknown` unit tests, and `tests/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests/Bus/NatsCoreEventPublisherTests.cs` is identical to `main`.

### Micro Plan v1 → v2, step 1 — `ARCHITECTURE_BACKLOG.md`
- Added `TESTING-ENV-001` (Docker availability for local NATS integration runs; CI never skips, enforced by `--fail-on-skipped` on the "Run NATS Tests" step).
- Added `UNIFICATION-003` (the joint NATS/Kafka `Task.Run` runner launch at NatsCoreSubscriptionHost.cs:102, JetStreamSubscriptionHost.cs:101 and KafkaConsumerHost.cs:106; it also records that the JetStream background consume loop is NOT covered).
- Added `CORRECTNESS-001` (NatsInfrastructureDiscoverer `StreamExistsAsync`/`ConsumerExistsAsync` treat any `NatsJSException` as "not found"; narrowing the catch is an L3 decision, deferred).
- BUILD: OK.

### Micro Plan v2, step 3 — `.github/scripts/assert-tests-ran.sh`, `.github/workflows/ci.yml`
- `assert-tests-ran.sh` gains an opt-in `--fail-on-skipped` second argument.
  - With the flag, the script fails when `<Counters notExecuted>` is above 0 or the attribute is missing.
  - An unknown or extra argument now exits 2.
  - Without the flag, the existing exit codes and messages are unchanged for every one of the 16 other callers.
- `ci.yml` changes only in "Run NATS Tests":
  - The comment now says no skips are allowed in CI.
  - The flag probe runs before `dotnet test`: it must fail with the flag and pass without it.
  - The guard on `test-results/nats.trx` is called with `--fail-on-skipped`.
- BUILD: OK.

### Micro Plan v2, step 4 — `docs/Claude/MultiAgent-ExecutionLog.md`, `docs/Claude/MultiAgent-SafetySummary.md`
- Corrected the TASK 2 table, the Docker-gating paragraph and the Notes, and the §15 Final Verdict, to the coverage that actually ships, marked "Correction by FS-NATS-CLOSE".
- Both state that the consume loop is not covered (`UNIFICATION-003`) and that `CORRECTNESS-001` is open.
- BUILD: OK.

### Micro Plan v3, step 3 — `ARCHITECTURE_BACKLOG.md`, `docs/Claude/MultiAgent-ExecutionLog.md`, `docs/Claude/MultiAgent-SafetySummary.md`
- Added `SIMPLIFICATION-005`: one broker container per test, 8 in the E2E suite and 6 in the Connection suite, 14 per run, with the K.2.3/K.2.4 condition for a per-class fixture.
- Added `TESTING-OBSERVABILITY-001`: missing span assertions (K.3.4), out of scope.
- TASK 2 rows 2a/2b and §15 now name the `Classify_*` tests.
- The Docker-gating text names `Infrastructure/NatsBrokerTestBase.cs` and says the CI failure carries the probe exception's type and message.
- BUILD: OK.

Test-file changes, by the tester and not part of the Implementer Summaries: `tests/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests/EndToEnd/NatsProviderEndToEndTests.cs`, `Connection/NatsConnectionManagerIntegrationTests.cs`, `Bus/NatsDeadLetterContractTests.cs`, `Serialization/NatsMessageMapperTests.cs`, `Subjects/NatsSubjectRuleEnforcerTests.cs` and `Subjects/NatsSubjectRuleSetTests.cs`, plus the new files listed in MultiAgent-GeneratedFiles.md.
<!-- /run:exec-4b31d681-3469-4eb4-a016-f3015e0e2735 -->
<!-- run:exec-ffd5f0b8-c0d2-441d-89bc-9bfea00a21a0 -->
## Run FS-RETRY-DETERMINISM — Diffs (Implementer Summaries, in step order)

Run `feat-07fdee2fed47`. All changes are outside `src/`; `git diff main -- src` is empty.

### Micro Plan v1, step 1 — `ARCHITECTURE_BACKLOG.md`, `tests/Dsr.Architecture.Eda.Tests/Infrastructure/InProcessRetryExecutor.cs`, `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Infrastructure/FailureInjector.cs`
- `ARCHITECTURE_BACKLOG.md`: added `TESTING-DETERMINISM-001` (Medium: out-of-scope wall-clock usages in Caching.Tests, Mongo.Tests and Eda.Tests; production retry/backoff policies without a deterministic schedule test, noting `DefaultConsumerRetryPolicy` is already covered) and `TESTING-GOVERNANCE-001` (High: FF-T09/FF-T10 are report-only).
- `InProcessRetryExecutor`: the attempt log is `(int Attempt, TimeSpan ScheduledDelay, bool Succeeded, Exception? Exception)`. A failed transient attempt followed by another attempt records the delay from the existing formula (`initialDelay * 2^(attempt-1)`, capped at 5 s); every other entry records `TimeSpan.Zero`. No `DateTime` is left. Still `internal sealed`.
- `ConvergenceAwaiter.WaitForAsync<T>` (body only): the final-probe `catch { }` became `catch (Exception ex)`. When the final probe throws, the timeout message gains ` Final probe failed with {Type}: {Message}`; otherwise the message is unchanged. Signatures unchanged.
- BUILD: FAILED on an intermediate state: exactly 2 CS1061 errors in `RetryChainTests.cs`, the tester-owned file of the same step. The orchestrator continued to the tester; after it, the CI-form build succeeded. The user accepted this, it is recorded as the `halt_override` event, and the rule is now codified in `pipeline.md` Stage 3 (commit `ab665fa`).

### Micro Plan v2 (remediation), step 1 — `ARCHITECTURE_BACKLOG.md`
- Added `TESTING-GOVERNANCE-002` (Medium: empty `catch { }` in `FailureInjectorTests` at FailureInjectionTests.cs:119,122; backlog entry only, per user decision).
- Added `TESTING-BUILD-001` (Medium: the EF test project fails a `-p:TreatWarningsAsErrors=true` build on CS0618 at TestEntities.cs:133,149,155,161,166 and CS0162 at TestingGovernanceFitnessTests.cs:206).
- BUILD: OK.

Test-file changes, by the tester and not part of the Implementer Summaries: `tests/Dsr.Architecture.Eda.Tests/Retry/RetryChainTests.cs` and `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FailureInjection/FailureInjectionTests.cs`.
<!-- /run:exec-ffd5f0b8-c0d2-441d-89bc-9bfea00a21a0 -->
<!-- run:exec-3bb24864-ace2-42bf-92e3-192326109ff5 -->
## Run FS-NATS-CI-PULL — Diffs (Implementer Summaries, in step order)

Run `feat-cfcd482aea51`. All changes are outside `src/`; `git diff main -- src` is empty.

### Micro Plan v1, step 1 — `.github/workflows/ci.yml`, `ARCHITECTURE_BACKLOG.md`
- `ci.yml`: new step "Pre-pull NATS test image" in job `test-integration`, immediately before "Run Mongo Tests". It runs under `set -euo pipefail`, reads the image reference with `sed` from the `Reference` constant declaration in `tests/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests/Infrastructure/NatsTestImage.cs`, fails with `::error::` if the value is empty or not `name:major.minor.patch`, then runs `docker pull`. No `|| true`, no `continue-on-error`, and no copy of the tag in the workflow. Other jobs and steps are untouched.
- `ARCHITECTURE_BACKLOG.md`: one "Note (FS-NATS-CI-PULL)" bullet under `SIMPLIFICATION-005` (the pre-pull removes the concurrent-pull race, not the per-test container cost). Status stays Open.
- BUILD: OK.

Test-file changes, by the tester and not part of the Implementer Summaries: `tests/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests/Infrastructure/NatsBrokerTestBase.cs` and `Connection/NatsConnectionManagerIntegrationTests.cs` (builders gain `.WithImage(NatsTestImage.Reference)`), plus the new file listed in MultiAgent-GeneratedFiles.md.
<!-- /run:exec-3bb24864-ace2-42bf-92e3-192326109ff5 -->
<!-- run:exec-a3b711e0-4b32-47c4-9448-efac71eb616d -->
## Run FS-QGS-A — Diffs (Implementer Summaries, in step order)

Run `feat-d741cbb44f51`. Micro Plan v2, the remediation plan. Micro Plan v1 halted in step 2 because Testcontainers 4.14.0 broke test `.cs` files. No `.cs` file changes in this run.

### Step 1 — `src/` project files (applied under v1 step 1, re-verified under v2)
- `Dsr.Architecture.Infrastructure.Persistence.Dapper.csproj`:
  - Microsoft.Data.Sqlite 10.0.3 -> 10.0.13.
  - Microsoft.Data.SqlClient 6.0.2 -> 6.1.8.
  - Version 1.0.0 -> 1.1.0.
  - New `PackageReleaseNotes`: raised floors; GHSA-2m69-gcr7-jv3q, GHSA-846f-f764-76mx, GHSA-2fmv-rv2c-59x7; "Action required" for the SqlClient 6.1 SqlDecimal conversion change.
- `Dsr.Architecture.Infrastructure.Persistence.Mongo.csproj`:
  - MongoDB.Bson and MongoDB.Driver 3.6.0 -> 3.9.0.
  - Version 1.0.7 -> 1.1.0.
  - New `PackageReleaseNotes`: GHSA-6c8g-7p36-r338, GHSA-pggp-6c3x-2xmx; "Action required (CSHARP-5629)". MongoEntity/IMongoEntity are unaffected.
- `Dsr.Architecture.Result.csproj`: Microsoft.CodeAnalysis.BannedApiAnalyzers 3.11.0 -> 4.14.0. This is the version that already resolved, so the rule set does not change.
- BUILD: OK.

### Step 2 — governance records
- `ARCHITECTURE_BACKLOG.md`:
  - New `TESTING-DEPS-001`, the Testcontainers 4.14 migration. It lists file:line for the obsolete `NatsBuilder()` and `MsSqlBuilder()` constructors and the removed `GetDockerClientConfiguration` and `UntilPortIsAvailable`.
  - A note on `TESTING-BUILD-001` about the EF.Tests `WarningsNotAsErrors` demotion. Both items stay Open.
- `CLAUDE.md`: one Commands bullet now records what FS-QGS-A resolved. The Test.Sdk 17.15.0 NU1603 and Analyzers.Tests NU1701 stay open.
- BUILD: OK.

Test-project changes, made by the tester and not part of the Implementer Summaries:
- An exact direct test-only `SSH.NET` 2026.0.0 reference in the NATS.Tests, Mongo.Tests and EF.Tests csproj files. Testcontainers stays on 4.0.0, 4.4.0 and 4.4.0.
- In EF.Tests, an exact `System.Security.Cryptography.Pkcs` 9.0.21 reference and `<WarningsNotAsErrors>$(WarningsNotAsErrors);CS0618;CS0162</WarningsNotAsErrors>`, which cites TESTING-BUILD-001.
<!-- /run:exec-a3b711e0-4b32-47c4-9448-efac71eb616d -->
