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
<!-- run:exec-29817ae0-46e0-48fe-88e1-20e1f7aca268 -->
## Run FS-RELEASE-SAFETY — Diffs (Implementer Summaries, in step order)

Run `feat-ade75bd48854`, Micro Plan v1 (`7e848f31…`). The summaries below are the implementers' own, verbatim apart from heading levels.

### Step 1

#### Implementer Summary (Execution Step 1)

BUILD: OK. The CI-form solution build (`dotnet restore`, then `dotnet build src/Dsr.Architecture.sln -c Release --no-restore -p:TreatWarningsAsErrors=true`) gives 0 errors. Nothing under `src/` or `tests/` changed. `self_test.py` was not written.

##### FINDING for the orchestrator (blocks later steps)
`.gitignore` line 10 contains `[Rr]elease/`. This ignores the whole `.github/scripts/release/` and `.github/scripts/fixtures/release/` trees. `git status` shows none of the new files, and `git check-ignore` confirms the rule. Unless fixed, they never reach the commit or PR, so the CI job and `publish.yml` would find nothing. `.gitignore` is not in the Micro Plan. The options are a re-plan to add negation rules to `.gitignore`, or `git add -f` for these files. This is your call. The tester's `self_test.py` and `check-release-wiring.sh` are affected too.

##### Files (all change_type: new)
- `.github/scripts/fixtures/release/FixtureLib/FixtureLib.csproj`
  - net10.0 class library with `IsPackable=false` and no package references.
  - Build it with `dotnet build -c Release -o <dir> -p:DefineConstants=<VARIANT>`.
- `.github/scripts/fixtures/release/FixtureLib/Widget.cs`
  - One public surface: `Widget.Compute(int x, int y = 5)`, `Make<T>() where T : class`, and `enum Shade { Light = 1, Dark = 3 }`.
  - Variants: BASE (no symbol defined), INTERNAL_ONLY, API_CHANGED, OBSOLETE_ADDED, DEFAULT_CHANGED, CONSTRAINT_CHANGED, ENUM_VALUE_CHANGED.
  - I built all variants. INTERNAL_ONLY has different bytes from BASE and an identical dump. Every other variant produces a dump diff.
- `.github/scripts/fixtures/release/cases.json`
  - 23 cases: the 9 required by the Micro Plan plus the extras it lists (default, constraint and enum changes, analyzers folder, all-NEW closed set, unreachable and malformed feed).
  - The schema is documented in its `_schema` block and in the `release.py` docstring.
  - Per case: `repo[]` and `published[]` packages `{id, version, assets:[{folder, variant}], dependencies?:[{tfm, id, version}]}`.
  - `feed` is one of `ok`, `missing_root`, `malformed_index` or `missing_nupkg`.
  - `expect` has `exit_code`, plus `verdict`, `classifications`, `closure_failures` (exact messages), `push_order` and `already_published`.
  - The `dependency_cycle` and feed-failure cases have only `exit_code` (1).
- `.github/scripts/release/ApiDump.cs`
  - .NET 10 file-based program using the in-box System.Reflection.Metadata.
  - It takes several assemblies per call and prints `=== <index>` sections, so the output contains no paths.
  - Header line: `# apidump-format 1`.
  - It dumps the public and protected surface:
    - types and bases
    - interfaces
    - members and signatures
    - generic parameters and constraints
    - parameter defaults, `params`, `out` and `in`
    - `[Obsolete]` with message, error flag and named arguments
    - constants, including enum values
  - There is no MVID, timestamp or file version, and nothing is whitelisted.
- `.github/scripts/release/feed.py`
  - Flat-container client with 3 retries.
  - A 404 or missing `index.json` returns None (never published). Everything else raises `FeedError`.
  - `Feed(None)` is live nuget.org. `Feed(<dir>)` is a stub. A URL or a missing stub root raises `FeedError`.
  - It also holds `normalize_version`, a version sort key and `copy_into_stub(nupkg, stub_root, id, version)`. The tester can use `copy_into_stub` to build the stub feed.
- `.github/scripts/release/graph.py`
  - `read_package` returns id, normalized version, dependency groups, assembly paths and asset folders.
  - The nuspec is capped at 1 MiB, and DTD and entities are rejected.
  - `push_order` uses Kahn's algorithm with a heap, so ties break by id. A cycle raises `GraphError`.
- `.github/scripts/release/discovery.py`
  - Takes `src/*/*.csproj` and keeps those with `-getProperty:IsPackable` true. It never reads the `.sln`.
  - Per project it runs restore, then `build -c Release --no-restore -p:TreatWarningsAsErrors=true`, then `pack -c Release --no-build -o`. It stops at the first failure.
- `.github/scripts/release/preflight.py`
  - Classifies each package as NEW, IDENTICAL or CONFLICT using the API dump in both directions, normalized dependency groups, the asset folder set and the assembly set.
  - The closure check uses the lower bound of each declared range. A dependency counts as satisfied if it is in the run with the same version and not CONFLICT, or if that version is on the feed.
  - The closure message format is exactly as specified. The two reasons are `dependency is CONFLICT: changed without version bump` and `not in this release and not on nuget.org`.
- `.github/scripts/release/report.py`
  - Markdown and JSON output, ordered by push order. `release.py` documents the JSON fields.
- `.github/scripts/release/push.py`
  - Reads `NUGET_API_KEY` from the environment. It checks the plan's SHA-256 for all files before the first push and again before each push.
  - It refuses a plan that is not releasable or came from a dry run.
  - It never prints the command or environment, and masks the key in any tool output.
  - It has no duplicate-skip flag.
- `.github/scripts/release/release.py`
  - `guard`, `run` and `push` subcommands. Any unexpected exception returns 1. argparse errors also return 1, so they cannot be mistaken for 2.
  - `guard` returns 2 for a rule violation: tag regex, ref, or ancestry via `git merge-base --is-ancestor <sha> <main-ref>`. It returns 1 if git itself fails.
  - `run` writes `release-report.json`, `release-report.md` and `release-plan.json` to `--out-dir` (default `./release-out`). It also appends to `$GITHUB_STEP_SUMMARY`.

##### Hooks for the tester
- `run --dry-run --packages-dir <dir> --feed <stub dir> --out-dir <tmp> [--apidump <path>]`
- `guard --event --ref --sha --dry-run true|false --main-ref <ref> --repo-root <dir>`, which works against a temporary git repo.
- `push --plan <file> --source <local dir>`.
- `discovery.discover(repo_root)` can be pointed at a temporary tree.
- Python 3.9 is installed locally, and the code is 3.9-compatible. The modules import each other as siblings, so run them from the script directory or with that directory on `sys.path`.

**Local folder push does not reject duplicates.** Pushing the same package twice to a local folder source succeeds both times, which I confirmed. The tester must therefore simulate a failing push, for example with an unwritable or invalid `--source`, and assert that push.py stops at the first failure and that the package is not listed as pushed.

##### Smoke checks
- `python3 .github/scripts/release/release.py run --dry-run` against live nuget.org took about 77 seconds.
  - It reported 22 discovered, 7 CONFLICT (Domain 1.0.6, Domain.Specifications 1.0.5, Persistence.Abstractions 1.0.7, TryCatch 1.0.0, EntityFramework 1.0.5, Utilities 1.0.5, Provider 1.0.4), 15 NEW and 0 IDENTICAL.
  - The verdict was blocked, the exit code was 2, and closure failures were reported for the NEW packages that depend on a CONFLICT package.
  - The output includes the push order.
- An offline run with an empty stub feed and the packed output gave 22 NEW and exit 0.
- Passing an https `--feed` gave exit 1. An unknown argument gave exit 1.
- `guard` returned 0 for a valid tag, and 2 for a bad tag and for a non-dry-run dispatch outside main.
- A grep over the new files for `dorny`, `paths-filter`, `secrets.NUGET_API_KEY` and the duplicate-skip flag found nothing.
- I removed the FixtureLib bin and obj directories that my builds created.

Absolute paths: all files are under `/Users/jjimenez/Code/DSR.Architecture/.github/scripts/release/` and `/Users/jjimenez/Code/DSR.Architecture/.github/scripts/fixtures/release/`.

### Step 2

#### Implementer Summary (Execution Step 2)

BUILD: OK. Step 2 touches only workflow YAML, so no .NET build was needed or run. Nothing under `src/` or `tests/` changed.

##### /Users/jjimenez/Code/DSR.Architecture/.github/workflows/publish.yml
- change_type: modify (full rewrite).
- Triggers are only `push.tags: ['release/*']` and `workflow_dispatch` with a boolean `dry_run` input that defaults to true.
- It sets workflow-level `permissions: contents: read`, and concurrency group `nuget-release` with `cancel-in-progress: false`.
- It has a single job `release` with these steps, in order:
  - checkout@v4 with `fetch-depth: 0`
  - an explicit `git fetch --no-tags origin main:refs/remotes/origin/main`, so the ancestry guard has `origin/main`
  - setup-dotnet@v4 `10.0.x`
  - `release.py guard --dry-run "$DRY_RUN"`
  - `self_test.py`
  - `release.py run --out-dir release-out`, with `--dry-run` added when `DRY_RUN=true`
  - upload-artifact@v4 of `release-report.json`, with `if: always()`
  - the push step
- The job-level `DRY_RUN` env is `github.event_name == 'workflow_dispatch' && inputs.dry_run != false && 'true' || 'false'`. A tag push therefore gives 'false', and a dispatch gives 'true' unless `dry_run` is false.
- The `run` step exits 2 or 1 on a blocked or failed preflight. That fails the step and the job, and the push step's `success()` condition then skips it.
- The push step runs `release.py push --plan release-out/release-plan.json`. Its condition is `success() && (github.event_name == 'push' || inputs.dry_run == false)`. It is the only place `${{ secrets.NUGET_API_KEY }}` appears, as env `NUGET_API_KEY`. `grep -c "secrets\."` over the file gives 1.
- It names no individual project and has no paths-filter.
- The step summary is not a separate step. `release.py run` appends the Markdown to `$GITHUB_STEP_SUMMARY` itself, as noted in the step-1 summary.
- The artifact uploads only `release-report.json`. The plan and the Markdown are not uploaded, because the plan holds file hashes and a local path. Say so if you want them added.

##### Deleted with `git rm` (change_type: delete, 13 files)
All 13 `.github/workflows/publish-Dsr.Architecture.*.yml` files are deleted and staged: Application, Domain.Specifications, Domain, EventSourcing, Infrastructure.Caching, Infrastructure.Persistence.Dapper, Infrastructure.Persistence.EntityFramework, Infrastructure.Persistence.Mongo, Infrastructure.Provider, Outbox, Persistence.Abstractions, TryCatch and Utilities. `.github/workflows/` now contains no `publish-Dsr.Architecture.*` file.

##### Validation
- `yq` is not installed locally, so I used PyYAML. The file parses, and `on` has keys `[push, workflow_dispatch]`. `push` is `{tags: ['release/*']}` and `dry_run` is boolean with default True. Permissions are `{contents: read}`. Concurrency is `{group: nuget-release, cancel-in-progress: False}`.
- Hint for the tester's `check-release-wiring.sh`: `yq '.on | keys'` is the mikefarah v4 form, and the script is meant to run on ubuntu-latest.

##### Notes for the orchestrator
- The step-1 finding is still open. `.gitignore` line 10 (`[Rr]elease/`) ignores the `.github/scripts/release/` and `.github/scripts/fixtures/release/` trees. The step-1 files show as `A` in the initial git status, so they may already be force-added, but `check-release-wiring.sh` and `self_test.py` will be ignored unless that is handled.
- I did not touch `ci.yml`, `ARCHITECTURE_BACKLOG.md`, `.gitignore`, `check-release-wiring.sh` or any step-1 file. Nothing is committed. The workflow is not enabled in GitHub.

### Step 3

#### Implementer Summary
##### /Users/jjimenez/Code/DSR.Architecture/ARCHITECTURE_BACKLOG.md
- change_type: modify
- summary:
  - Added `### CORRECTNESS-002: Dsr.Architecture.EventSourcing is packable but not in the solution`. It sits under `## Correctness Items`, after CORRECTNESS-001. It is Open, uses the same fields as CORRECTNESS-001, and cites the read-only comparison of 2026-11-28 (main b8f9318). It says the item must be resolved before the first release.
  - Added `### CORRECTNESS-003: Domain.Specifications package dependency on EF Core and the Provider Leakage check`. It is Open and cites the same comparison. It records the `Microsoft.EntityFrameworkCore` 10.0.3 dependency (csproj line 33), CLAUDE.md §C.2 and the §J Known Architectural Debt entry. It also records what the ci.yml "Provider Leakage (Cardinal Rule 2)" job scans:
    - It greps only `*.cs` files, and only in Domain, Application and Persistence.Abstractions. Domain.Specifications is not in that target list.
    - For Domain.Specifications it only prints an INFO line (DEBT-001, "tracked, not blocking"), and only for `.cs` references.
    - It never inspects csproj `<PackageReference>` entries.
  - No existing item was edited, moved or renumbered. ci.yml and the csproj files are unchanged. Nothing was committed. The diff is +29 lines.

BUILD: OK (not run; the change is markdown only)

### Step 4

#### Implementer Summary (Execution Step 4)
##### .github/workflows/ci.yml
- change_type: modify
- summary:
  - Added one job `release-preflight` (`name: Release preflight (dry run)`, ubuntu-latest, job-level `permissions: contents: read`, no secrets). It was appended after `forbidden-patterns`.
  - Steps: checkout@v4, setup-dotnet@v4 (`10.0.x`), `check-release-wiring.sh`, `python3 self_test.py`, then the live `release.py run --dry-run --out-dir release-out`. The dry-run step captures the exit code with `|| code=$?`, so `-e` cannot abort first. It passes on 0 or 2 and fails with `::error::` on any other code. Last step: upload `release-out/release-report.json` as artifact `release-report` with `if: always()` and `if-no-files-found: ignore`. The 7/15/0 counts are not asserted.
  - Wiring script: no explicit yq step. The script itself fails when yq is missing, and ubuntu-latest preinstalls it.

Validation:
- The YAML parses. Jobs: build-all, test-unit, test-integration, dependency-direction, provider-leakage, forbidden-patterns, release-preflight.
- `git diff --stat`: `.github/workflows/ci.yml | 38 ++++++++++++++++++++++++++++++++++++++`, 1 file changed, 38 insertions(+), 0 deletions. There are no removed lines, so the existing content (`on`, `concurrency`, `env` and the six existing jobs) is byte-identical.
- The forbidden literals (`dorny`, `paths-filter`, `secrets.NUGET_API_KEY`) match 0 times in ci.yml.
- I did not run the job's live parts locally (live nuget.org dry run, wiring script against the new job). The job name and permissions match what test-2.md says the wiring script expects.
- I did not run `dotnet build`. This step changes only workflow YAML.

BUILD: OK (no source changes; YAML validated only)

Nothing was committed.

Tester-owned files (not Implementer Summaries): `.github/scripts/release/self_test.py` (step 1), `.github/scripts/release/check-release-wiring.sh` (step 2).

Orchestrator note: `.gitignore` line 10 (`[Rr]elease/`) ignores `.github/scripts/release/` and `.github/scripts/fixtures/release/`. The new files were added to the index with `git add -f`; `.gitignore` itself is unchanged (not in the Micro Plan).
<!-- /run:exec-29817ae0-46e0-48fe-88e1-20e1f7aca268 -->
<!-- run:exec-cb5a53ce-4af3-40ad-a381-13d54050857b -->
## Run FS-CLOSE-HYGIENE — Diffs (Implementer Summaries, in step order)

Run `feat-7f78ca065fa2`. The first pass halted at Gate 2 (six governance-doc rows without a test file); the FeatureSpec was amended (item e, commit 2b3911c) and the run re-initialized. Micro Plan v1 (3 steps), then two remediation Micro Plans after the Gate 4 CONDITIONAL_APPROVE (v2 halted in Stage 3 with TESTS: FAILED; v3 completed). Summaries below are condensed from the implementers' reports.

#### Step 1 — .gitignore
- Added a comment and two anchored negation rules directly after `[Rr]eleases/`: `!/.github/scripts/release/` and `!/.github/scripts/fixtures/release/`.
- `[Rr]elease/` and `[Rr]eleases/` unchanged; `[Bb]in/`/`[Oo]bj/` unchanged, so FixtureLib bin/obj stay ignored. Parent directories were never excluded, so directory-level negations suffice; no wildcard negation.
- Evidence: both probes exit 1 (not ignored); docs/Release/probe.txt matched by `.gitignore:10:[Rr]elease/`; only 4 FixtureLib/obj/Debug/net10.0 files listed as ignored; no new untracked files, no __pycache__.
- BUILD: OK (not affected; no src/ change).

#### Step 2 — nullability-aware ApiDump, fixtures
- `.github/scripts/release/ApiDump.cs`: DumpFormatVersion 1 -> 2. Every reference-type position carries an inline suffix `^o` (oblivious), `^n` (not-annotated), `^a` (annotated): returns, parameters, fields, properties (incl. indexer parameters), events, generic arguments, generic parameters, constraints. Precedence NullableAttribute -> member NullableContextAttribute -> enclosing types' contexts -> oblivious; in-box System.Reflection.Metadata only. Signature provider returns a TypeNode tree rendered pre-order so flag indexes align with the Nullable byte array (non-generic value types take no byte; generic value types consume a 0 byte with no marker; arrays/generic instantiations take a byte; by-ref/pointer/modifier/pinned wrappers do not; single-element array applies to all). Generic parameter without struct constraint gets `^x`. Not covered: base types and interface implementations (not in plan).
- `.github/scripts/fixtures/release/FixtureLib/Widget.cs`: new `Registry` class only under NULL_ANNOTATED / NULL_NONNULL / NULL_OBLIVIOUS (oblivious in a `#nullable disable` region); property, method return+parameter, `List<string?>`, `Dictionary<int,string?>`. Unconditional `using System.Collections.Generic;` (no surface effect). Existing variants and BASE unchanged.
- `.github/scripts/fixtures/release/cases.json`: 3 variants and 3 cases (two CONFLICT with `reasons_contain` naming `Registry|method|public Lookup` and `Registry|property|Name`; one IDENTICAL); `_schema.expect` documents `reasons_contain`; 23 existing cases unchanged.
- b3 live dry run: before (PR #10) exit 2, blocked, 22 / 15 NEW / 0 IDENTICAL / 7 CONFLICT; after exit 2, blocked, 22 / 15 / 0 / 7. No package moved IDENTICAL -> CONFLICT (none was IDENTICAL); no other classification change; same 7 CONFLICT packages, all with pre-existing non-nullability reasons.
- BUILD: OK (ApiDump.cs compiles under dotnet run; all FixtureLib variants built).

#### Step 3 — governance docs, governance-docs check, Node 24 action majors
- Action verification (d1), source `gh api repos/actions/<name>/releases/latest` + `contents/action.yml?ref=<tag>`, 2026-11-29:
  - actions/checkout v7.0.1, node24. v6 stores credentials under $RUNNER_TEMP (runner >= 2.329.0); v7 blocks fork-PR checkout for pull_request_target/workflow_run (no workflow uses those) and moves to ESM. fetch-depth unchanged; qgs.yml's later `git push` is unaffected.
  - actions/setup-dotnet v6.1.0, node24. v5 Node 24 (runner >= 2.327.1), optional new inputs; v6 ESM; v6.1 optional check-latest / skip-lts-prepass. dotnet-version unchanged.
  - actions/upload-artifact v7.0.2, node24. v7 adds optional `archive` input (default still zip), ESM. name/path/if-no-files-found/retention-days unchanged.
  - actions/github-script v9.0.0, node24. v9 makes @actions/github ESM-only; qgs.yml script uses only require('fs'), core, github.rest.issues.createComment and context, so unaffected.
  - No input lost its meaning; no HALT. Uses after change: checkout@v7 x21, setup-dotnet@v6 x15, upload-artifact@v7 x8, github-script@v9 x1.
- 8 workflows: only `uses:` lines changed, plus new ci.yml job `governance-docs` ("Governance docs check": checkout only, permissions contents: read, no secrets, runs --self-test then the real-tree check). publish.yml triggers untouched.
- Six docs: interim-failure rule added (contracts.md §3 section + §5 tester list; stage-gates.md Gate 2 predicate incl. "ctx.py does not validate this table"; pipeline.md Stage 3 halt window step <= X < resolved_by_step applied by the orchestrator; SKILL.md implementation row; micro-planner.md template + rules; tester.md reporting rules).
- Real findings fixed in the six docs: nonexistent example paths `src/A.cs`, `tests/ATests.cs` (micro-planner.md and contracts.md §3) and `src/Project/Folder/File.cs` (micro-planner.md) replaced with placeholders.
- `.github/scripts/check-governance-docs.py` (new): stdlib Python >= 3.9, offline, read-only; checks interim-rule, ctx-cli (help-only invocations), agent-names, repo-paths; exceptions matched on (check, file, text) without line numbers; stale/malformed/unknown-backlog/six-document/interim-rule exceptions fail under check id `exceptions`; `--self-test` runs 18 fixed cases from the manifest in a temp dir with stubbed help.
- `.github/scripts/fixtures/governance-docs/cases.json` (new): base fake tree, stub help, fake backlog, 18 cases.
- `.github/scripts/governance-docs-exceptions.txt` (new): one line `repo-paths | CLAUDE.md | docs/Wiki/01-11 | GOVDOCS-001`.
- `ARCHITECTURE_BACKLOG.md`: new section `## Governance Docs Items` with Open item `### GOVDOCS-001` (CLAUDE.md range path `docs/Wiki/01-11`).
- Note: ci.yml `paths:` filter untouched (spec limit), so a PR touching only `.claude/**` would not trigger the governance-docs job.
- BUILD: OK (no src/ change). check-release-wiring.sh expected to fail only on its two tester-owned @v4 selectors until the tester's edit.

#### Remediation step — ApiDump fixes, mixed-position fixtures, backlog
- `ApiDump.cs`: `System.Nullable`1` instantiations (recognised after stripping any `[scope]` prefix) consume no flag byte and show no marker; other generic value types keep consuming a 0 byte. Indexer parameters use `ReadContext(accessor attrs) ?? _typeContext`. Markers emitted: exactly ^o/^n/^a (^x never). DumpFormatVersion stays 2; `git grep "apidump-format 2"` finds no persisted dump.
- `Widget.cs`: NULL_MIXED_A/_B/_ONE with `MixedRegistry` (Transform Func<int?,string?>, Pair (string,string?), ArrayOne string?[], ArrayTwo string[]?, ArrayThree string?[]?, Nested Dictionary<string,List<string?>>, Mixed Dictionary<string,string?>) and `IndexedRegistry` (type context 1; getter NullableContext 2; indexer string? this[string? key, string? other]). B changes one inner position per member; ONE differs from A only in Mixed's value argument. Metadata evidence: getter carries its own NullableContext[2], parameters have no own NullableAttribute in A.
- `cases.json`: 3 variants, 4 cases (mixed A->B, B->A with 8 reasons_contain needles; single-position ONE<-A and A<-ONE naming `MixedRegistry|property|Mixed`); 26 existing cases unchanged.
- `ARCHITECTURE_BACKLOG.md`: GOVDOCS-002 (High, ci.yml paths filter), GOVDOCS-003 (one normative interim-failure text), GOVDOCS-004 (split SKILL.md implementation cell), new `## Release Tooling Items` with RELEASE-001 (base-type / interface nullability not compared). Added on the user's written instruction (deviation from FS Scope, which allows only (e2) backlog items).
- Live dry run: exit 2, blocked. Counts 22/15/0/7 for the pre-FS tool, the v1 step-2 tool and the fixed tool. No classification change between any two. Versus the pre-FS tool, 4 CONFLICT packages (Domain, Domain.Specifications, Persistence.Abstractions, Infrastructure.Persistence.EntityFramework) differ only in reason text: nullability markers added to lines already reported as -/+, no member added or removed. The Nullable<T> and indexer fixes change nothing on the real tree.
- Governance-docs real-tree check exit 0. BUILD: OK.

#### Remediation v3 — complete member lists, summary abbreviation, discriminating Transform fixture
- `Widget.cs`: `MixedRegistry.Transform` is `Func<int?, string, string?, string>` (A, ONE) / `Func<int?, string?, string?, string>` (B). NullableAttribute bytes A [1,1,2,1], B [1,2,2,1], ONE [1,1,2,1]. ApiDump: A/ONE `Func`4<Nullable`1<int>,string^n,string^a,string^n>^n`, B `Func`4<Nullable`1<int>,string^a,string^a,string^n>^n`.
- `cases.json`: `expect.members` (exact removed/added/changed key sets) on the 4 mixed/single-position cases (21 changed keys for A<->B; 3 for ONE<->A) and new cases `api_many_added` / `api_many_removed` (30 keys each); member-key needles; schema doc extended; 26 original cases unchanged.
- `preflight.py`: pure `member_key` / `member_changes`, `_method_name` helper (handles compiler names such as `<Clone>$`, found on the live run; nothing skipped), prefix constants. `compare()` writes the header, `members: R removed, A added, C changed`, every removed/added/changed key line, then up to 5 `-`/`+` signature lines with an exact "(k more … signature lines not shown)" line. Classification unchanged.
- `report.py`: `to_summary` with `MAX_SUMMARY_MEMBERS_SHOWN = 20` and "… and N more, see the report artifact"; conflict reasons in a text fence; `to_markdown`/`to_json` complete (shared `_render`).
- `release.py`: `$GITHUB_STEP_SUMMARY` gets `to_summary`; `.md`, `.json` and stdout complete; docstring updated.
- Live dry run (scratchpad/live-v3): exit 2, blocked, 22/15/0/7. Members (removed/added/changed): Domain 191/6/8; Domain.Specifications 0/38/2; Persistence.Abstractions 13/2/15; Infrastructure.Persistence.EntityFramework 32/292/28; TryCatch, Utilities, Infrastructure.Provider have no API diff (dependency / asset / assembly-set reasons). Summary abbreviations all state exact N; JSON and .md hold full lists.
- Governance-docs real tree exit 0. BUILD: OK.

Tester-owned files (not Implementer Summaries): `.github/scripts/release/self_test.py` (Micro Plan v1 step 2 and both remediation steps) and `.github/scripts/release/check-release-wiring.sh` (Micro Plan v1 step 3).
<!-- /run:exec-cb5a53ce-4af3-40ad-a381-13d54050857b -->
<!-- run:exec-4fba1e3c-54c6-4a45-9b39-ed5f5fd2ade5 -->
## Run FS-PREFLIGHT-TFM — Diffs (Implementer Summaries, in step order)

Run `feat-de80d043cdcf`. Micro Plan v1, single step. Condensed from the implementer's report.

### Implementer Summary (step 1)
- preflight.py (modify): compare() no early return; coarse "asset folders differ"/"assembly set differs" replaced by: dependency lines, `target framework <tfm> dropped`, `target framework <tfm> added (informational)`, `assembly removed: <path>`, `assembly added: <path>`, residual `asset folders differ: only in repo=[..] only in published=[..]`, then API diffs. Header `public API of <pub> (published) vs <repo> (repo) differs: <a> added, <r> removed`. classify(): CONFLICT iff a non-informational reason. New: tfm_order_key, pair_assemblies -> AssemblyPairing(pairs, removed, added), tfm_changes (lib/ref only), is_informational, API_HEADER_PREFIX, TFM_PREFIX. Call contracts of extract_assemblies/dump_assemblies unchanged. analyzers/ and TFM-less paths pair by path below root, no TFM wording.
- report.py (modify): `### Informational` section in to_markdown and to_summary for non-CONFLICT packages with informational reasons; imports is_informational.
- release.py (modify): docstring only.
- cases.json (modify): 32 existing cases untouched (round trip byte-identical); added tfm_moved_api_changed, tfm_moved_same_api, tfm_multi_dropped, tfm_added_only, assembly_one_sided; _schema documents asset `file` and expect.reasons_absent.
- Observed self_test.py: 1428 passed, 10 failed, 37/37 executed; failures await tester (reasons_absent key, make_nupkg `file`, test_cap_lines header).

Tester-owned file (not an Implementer Summary): `.github/scripts/release/self_test.py` (+113/-3).
<!-- /run:exec-4fba1e3c-54c6-4a45-9b39-ed5f5fd2ade5 -->
<!-- run:exec-9a48ead5-573d-41ab-a7f5-6c0f72659f19 -->
## Run FS-CI-REQUIRED — Diffs (Implementer Summaries, in step order)

Run `feat-e7fd67032b90`. Micro Plan v1, single step. Condensed from the implementer's report.

### Implementer Summary (step 1)
- `.github/workflows/architecture-gates.yml` (modify): deleted the `paths:` lists under `on.pull_request` (5 entries) and `on.push` (2 entries). `push.branches: [main]`, `concurrency`, `env` and the five jobs unchanged.
- `.github/workflows/ci.yml` (modify): deleted the `paths:` lists under `on.pull_request` (5 entries) and `on.push` (3 entries). `push.branches: [main]`, `concurrency`, `env` and the eight jobs unchanged.
- `ARCHITECTURE_BACKLOG.md` (modify): GOVDOCS-002 `- **Status:** Open` → `- **Status:** Closed (FS-CI-REQUIRED, PR #16)`; heading, Finding and Next step unchanged.
- Total diff: 1 insertion, 20 deletions. Governance-docs check `--self-test` and real tree exit 0. BUILD: OK (0 errors).

No tester-owned files (no test file created or modified).
<!-- /run:exec-9a48ead5-573d-41ab-a7f5-6c0f72659f19 -->
<!-- run:exec-7d0a48f5-1bf9-46a3-897e-ba83741b1578 -->
## Run FS-REL-01a-QUARANTINE — Implementer Summaries

Run `feat-daa49cd7083b` (Micro Plan v5 after four remediation loops; earlier plan versions' summaries are superseded by the final state below). Step order of Micro Plan v5.

### Step 1 — CI quarantine plumbing (implemented in v1/v2, verified unchanged in v3–v5)
- `.github/scripts/assert-known-defects.sh` (new): verdict script for criterion f. Per-REL quarantined TRX (`REL-NNN.trx`), controls TRX plus `expected-controls.txt` from `dotnet test --list-tests --filter "Category=Contract"`; fails on an unexpected pass, a REPRODUCES/Evidence=test entry with no quarantined test, a control not passed or missing by name ("environment broken: quarantined failures are not evidence"), or a malformed register table.
- `.github/scripts/check-test-filters.py` (new): guard for criterion e with `--self-test`; every `dotnet test` outside `known-defects.yml` must carry `KnownDefect!~REL-`.
- `.github/workflows/ci.yml`, `architecture-gates.yml`, `outcome-conformance.yml`, `outcome-round-trip.yml` (modify): `KnownDefect!~REL-` on every test step; Caching Unit step `Category!=Conformance&KnownDefect!~REL-`; four new Integration steps with `assert-tests-ran.sh`; three Governance-docs-check steps. No job renamed.
- `.github/workflows/known-defects.yml` (new, non-required).

### Step 2 — test projects and imports
- `src/Dsr.Architecture.sln` (modify): membership of Persistence.Conformance.Tests, Conformance.Eda.Tests, Infrastructure.EDA.Providers.Kafka.Tests (maintainer-allowed; no other src/ change).
- csprojs: Conformance.Eda.Tests and Kafka.Tests (new; Testcontainers 4.4.0, SSH.NET 2026.0.0, Npgsql EF 10.0.0 confined here); Persistence.Conformance.Tests (modify; no Npgsql EF; resolves Npgsql 9.0.0); Caching.Tests (+ Testcontainers.Redis).

### Step 3 — new ADR-REL-013 prerequisite repros (tester files only)

### Step 4 — FF-T01/FF-T07 compliance (tester files only)
- Harness types internal; Theory enum parameters mapped from strings; `CountingSourceState<T>` / `RecordingPublisherState` per-test state; `EfHarness.StandardSeed` deterministic ids (v4).

### Step 5 — docs and QGS
- `.qgs/suppressions.json`: Kafka and Dapper NO_TEST_PROJECT rules removed via `qgs suppress remove` (rules `[]`).
- `docs/Refactors/Reliability/DefectRegister.md`: Evidence column; REL-051 added (totals 51); REL-036/038 REPRODUCES (EXECUTED); REL-037/041/042 REPRODUCES (EXECUTED, registration-level; container level masked by REL-001); REL-027 SQL Server note; REL-008/015 sibling links.
- `docs/Refactors/Reliability/ResidualRisks.md`: §5.1 workaround table (19 sites); §5.2 accepted/fixed testing deviations (maintainer acceptance 2026-12-01); §6 required-checks row refreshed.
- `docs/Refactors/Reliability/WorkPackages.md`: WP-02 deviation note (verbatim).
- `docs/Claude/featurespecs/FS-REL-02-COMPOSITION.json`: workaround-removal criterion covers the 9 Dapper sibling cases; new criterion to replace quarantined composition repros against the new builder API.
<!-- /run:exec-7d0a48f5-1bf9-46a3-897e-ba83741b1578 -->

<!-- run:exec-76e0c467-15b7-4da2-ad24-0a7f67364bf1 -->
## Run FS-REL-01a-CI-FIX — Implementer Summaries

Run `feat-4035c34fc41e` (Micro Plan v1, single step).

### Step 1 — image pre-pull, drift guard, controls-first, OR-bypass check
- `.github/scripts/assert-known-defects.sh` (modify): control evaluation factored into one function `check_controls`, used by both the full verdict and the new `--controls-gate --controls <dir>...` mode. The gate prints "Controls gate: OK" (exit 0) or "Controls gate: FAILED" with findings containing "environment broken: quarantined failures are not evidence" (exit 1); `--register`/`--quarantined` with it, or no `--controls`, exit 2. Full verdict mode unchanged.
- `.github/scripts/check-test-filters.py` (modify): structural `filter_problem()`; after stripping wrapping parentheses it fails on a top-level `|`, on `KnownDefect!~REL-` not being exactly one top-level `&` conjunct, on unbalanced parentheses and on a backslash escape. Existing messages kept; real tree passes.
- `.github/scripts/container-images.py` (new): stdlib-only shared extractor and drift guard. Resolves every Testcontainers image under `tests/` from unqualified consts (scoped to the enclosing type), qualified consts and inline literals (multi-line chains); fails closed on unresolved/ambiguous arguments, a Testcontainers builder without `WithImage` and invalid references. Modes: `--list`, `--pull` (3 attempts, backoff 5 s / 15 s, exit 1 if any image still fails), default real-tree check (extraction plus pre-pull wiring before the first `dotnet test` in the 'Integration Tests (Testcontainers)' job and in known-defects.yml), `--self-test` (manifest documented in the docstring). Real tree: 9 images.
- `.github/workflows/ci.yml` (modify): step 'Pre-pull Testcontainers images' in 'Integration Tests (Testcontainers)' after 'Restore & Build', before the unchanged 'Pre-pull NATS test image'; steps 'Container image guard self-test' and 'Container image guard (real tree)' in 'Governance docs check'. No job added, renamed or removed; no filter changed.
- `.github/workflows/known-defects.yml` (modify): 'Pre-pull Testcontainers images' step; per project: expected-controls listing, controls run, `--controls-gate`; on gate failure `::error::environment broken: quarantined failures are not evidence (<project>)`, repros skipped, step exits 1 at the end; otherwise per-REL repros. 'Assert known-defects verdict' runs with `if: ${{ !cancelled() }}`. Job name unchanged.
<!-- /run:exec-76e0c467-15b7-4da2-ad24-0a7f67364bf1 -->

<!-- run:exec-13f2faa8-2f0b-489f-aac3-002e4147f20a -->
## Run FS-QGS-RATCHET — Implementer Summaries

Run `feat-8b46a81fa82a` (Micro Plan v3 after two remediation loops; written under the maintainer's pipeline exception for `tools/Dsr.Qgs`). Final state, single step.

### Step 1 — like-for-like ratchet (v1), invariant culture (remediation 1), FF-T01 visibility (remediation 2)
- `tools/Dsr.Qgs/Core/BaselineMeta.cs` (modify): `BaselineMeta` gains optional `LikeForLikeScore`, `EnteringCount`, `LeavingCount` at schemaVersion 1 (absent or null reads as null; always written). `BaselineScore.TenthsOf` is the single weight definition (10/6/3/0); `SelfScore` derives from it with bit-identical output; `DisplayScore` and `HasDropped` (`long` cross-multiplication, no tolerance, no floating point) added. `BaselineDriftRule.Evaluate` order: comparability ("no comparable files" unless bootstrap), downgrades, new NONE, new genuine failures, like-for-like (documented defence-in-depth invariant); the `prior.LastScore` comparison is removed. Reason strings and `lastUpdated` formatted with the invariant culture.
- `tools/Dsr.Qgs/Core/ScoredSetMembership.cs` (new): pure partition of the prior baseline's per-file map against the proposed report into intersection, entering, leaving (ordinal, sorted); leaving cause Deleted / Suppressed / BecameFailure; counts, net growth, bootstrap flag. Never refuses.
- `tools/Dsr.Qgs/Program.cs` (modify): `baseline update` computes membership and integer sums from the prior baseline, prints global, like-for-like, scored-set and per-leaving-file lines before the verdict, and writes the new sidecar fields. Explicit invariant culture at the listed format/parse sites. Strict gate, `qgs pr`, `baseline diff` logic, `--force` and `create` unchanged.
<!-- /run:exec-13f2faa8-2f0b-489f-aac3-002e4147f20a -->

<!-- run:exec-9efca27c-251f-4038-9a84-dd99c90c4685 -->
## Run FS-REL-02a-PERSISTENCE — Implementer Summaries

Run `feat-49461e3c8321` (Micro Plan v3 after one remediation loop, REL-052). Steps in order; each block condenses the implementer's own `## Implementer Summary`. Step 1 had no implementer files (tests only).

### Step 2 — `RepositoryRegistration` (v2; verified unchanged under v3)
- `src/Dsr.Architecture.Persistence.Abstractions/Dsr.Architecture.Persistence.Abstractions.csproj` (modify): one new `PackageReference Microsoft.Extensions.DependencyInjection.Abstractions` 10.0.3; nothing else.
- `src/Dsr.Architecture.Persistence.Abstractions/RepositoryRegistration.cs` (new): public sealed `RepositoryRegistration<TId,TAggregate>`, private constructor, static `Add(IServiceCollection, Type contextType, IReadOnlyList<ServiceDescriptor>)`, `Services`, `ReadRepositoryDescriptor` (null when no `IReadRepository<,>` descriptor). `Add` claims the pair in the owner index first, then adds the descriptors in order; a second claim of the same `(TId,TAggregate)` throws `InvalidOperationException` naming both context types, across modes and call order. Owner index: non-generic `internal sealed class RepositoryOwnerIndex`, one singleton instance descriptor per collection; not a C# `file` type (CS9051). Build-forced deviations: `where TId : IEquatable<TId>, IComparable<TId>` added (CS0314, required by `IReadRepository<,>`); `[SuppressMessage("Design","CA1000")]` with justification on `Add`.

### Step 3 — builders, retirements, REL-010 (v2) and REL-052 (v3 remediation)
- `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperPersistenceBuilder.cs` (new): public sealed `DapperPersistenceBuilder<TContext>` with `AddRepository`/`AddReadRepository`/`AddWriteRepository<TId,TAggregate>()` through `RepositoryRegistration.Add`; closed scoped descriptors; unified forwards `IReadRepository`/`IWriteRepository` to the same `DapperRepository`. No `ITransactionalUnitOfWork`. Internal `DapperContextOptions<TContext>` holder so each context captures its own connection settings.
- `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DependencyInjection.cs` (modify): `AddDapperPersistence<TContext>(Action<DapperDbContextOptions>)` returns the builder; per-context options with start-time validation naming `ConnectionString`. Evaluator, `ISqlBuilder`, `ISqlStatementBuilder`, `DapperAnalyticsBuilder`, shared `DapperDbContextOptions` and the `Persistence.Abstractions.IUnitOfWork` forward use TryAdd (first context wins; residual risk). Removed `AddUnifiedDapperPersistence`, `AddReadOnlyDapperPersistence`, `AddWriteDapperPersistence`, `AddTransactionalDapperUnitOfWork`.
- `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/Dsr.Architecture.Infrastructure.Persistence.Dapper.csproj` (modify): `PackageReference Microsoft.Extensions.Options` 10.0.3.
- `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/EfPersistenceBuilder.cs` (new): public sealed `EfPersistenceBuilder<TContext>`, three modes with closed scoped factory descriptors that call exactly one constructor (`IUnitOfWork<TContext>` by default; `ITransactionalEFUnitOfWork` when enlisted, after `IDbContextAccessor.GetOrAdd<TContext>()`). `EnlistInMultiContextUnitOfWork()` sets a per-builder flag read at resolution (order-independent) and TryAdds `ScopedDbContextAccessor`/`MultiContextUnitOfWork`. Does not forward `ITransactionalUnitOfWork` or touch the `TContext` descriptor. Internal `EfContextStartupCheck<TContext>`/`EfContextStartupValidator<TContext>` (no provider, or relational with neither connection string nor connection, fails naming `ConnectionString`).
- `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/DependencyInjection.cs` (modify): `AddEfPersistence<TContext>(Action<DbContextOptionsBuilder>)`; no query infrastructure (`AddCompiledQueriesPersistence()` stays separate). REL-010: `ValidationMode` registered by a factory; `AddValidationMode` reads `PersistenceFeatureFlags` from the instance descriptor instead of `BuildServiceProvider()`, signatures unchanged. Five 1.0.5 methods marked `[Obsolete(<message>, error: true)]`, bodies unchanged. v3 (REL-052): `AddDbContext<TContext>(options, contextLifetime: Scoped, optionsLifetime: Singleton)` with a REL-052 comment; nothing else changed.
- `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/DependencyInjection.cs` (modify): `AddMongoPersistence<TContext>(Action<MongoDbContextOptions>)` returns the builder (options, validator + `ValidateOnStart`, scoped context, `IUnitOfWork<TContext>`, `IMongoUnitOfWork`, TryAdd provider singletons; no `IndexInitializer`, no `IHostedService`). `AddUnifiedMongoPersistence` made internal (body unchanged); `AddReadOnlyMongoPersistence`/`AddWriteMongoPersistence` removed; `AddMongoPersistenceWithOutbox` unchanged.
- `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/MongoPersistenceBuilder.cs` (new): public sealed `MongoPersistenceBuilder<TContext>`, three modes; unified forwards to `MongoRepository`; no `.WithOutbox`. Internal `MongoDbContextOptionsValidator` naming `ConnectionString` and `Database`.
- `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Repositories/MongoRepository.cs` (new): public `MongoRepository<TContext,TId,TAggregate> : IRepository<TId,TAggregate>` composing `MongoReadRepository` and `MongoWriteRepository` over the same `IUnitOfWork<TContext>`; pure delegation.

### Step 4 — package READMEs
- `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/README.md` (modify): one marked registration snippet (`AddDapperPersistence<AppDbContext>(...).AddRepository<Guid, Order>()`); three modes, one-owner rule and host-start `ConnectionString` failure in prose; samples renamed to `Order`/`AppDbContext`.
- `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/README.md` (modify): four marked snippets (unified, read, write, two-context enlisted), each starting with `services.AddCompiledQueriesPersistence();`; atomicity claims removed; NOTE on singleton `DbContextOptions<TContext>` (REL-052). A maintainer-authorized re-dispatch within step 4 fixed the Scenario 4 call order.
- `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/README.md` (modify): one marked snippet (`AddMongoPersistence<AppDbContext>(...).AddRepository<ObjectId, Order>()`); custom context uses the `IOptions<MongoDbContextOptions>` constructor; no outbox mention.
- `src/Dsr.Architecture.Persistence.Abstractions/README.md` (modify): "Repository Registration" section (member signatures, one-owner rule, owner index is non-contract); no registration snippet.

### Step 5 — governance docs (plus the Gate 4 re-dispatch)
- `docs/Refactors/Reliability/DefectRegister.md`: REL-001 partial close (FIXED for the builders, REPRODUCES on `AddMongoPersistenceWithOutbox` until 02d); REL-010 FIXED (L1, trait removed); REL-037 evidence via the builders, still REPRODUCES; REL-038 partial close; REL-041 FIXED (registration; constructor part by construction; atomicity to ADR-REL-007); new REL-052 FIXED by construction. Gate 4 re-dispatch: REL-010 status reworded as a design constraint on unpublished API with the FS-REL-02a-EF-PROBE gap.
- `docs/Refactors/Reliability/ContractMatrix.md`: composition cells VERIFIED for SQL Server, Mongo builder and Dapper builder; Mongo outbox stays BROKEN; multi-context atomicity UNVERIFIED.
- `docs/Refactors/Reliability/ResidualRisks.md`: REL-001/010 workaround rows closed; new §5.4 (interim `IndexInitializer` gap, outbox one-owner bypass, shared Mongo/Dapper singletons, Mongo `IRepository` exposure, Dapper alpha).
- `docs/Refactors/Reliability/WorkPackages.md`: WP-02a outbox exception and partial close; WP-02d takes the outbox removal and `IndexInitializer` registration.
- `ARCHITECTURE_BACKLOG.md`: BUILD-DEPS-001, TESTING-SNIPPETS-001; Gate 4 re-dispatch added FS-REL-02a-EF-PROBE (Medium, before 2.0), TESTING-OBSOLETE-001, TESTING-TRAITS-001.
- `DEPRECATIONS.md`: one entry for the five EF methods (removal 3.0, phase plan), messages generated from source; re-dispatch fixed the `AddMultiContextUnitOfWork` method cell.
- `docs/Releases/2.0/RELEASE-NOTES.md`: Persistence API delta per package, the five migration messages, REL-052 singleton options, `AddCompiledQueriesPersistence()` requirement, known issues; re-dispatch fixed the method cell, rewrote the compiled-queries note and added the REL-010 `AddValidationMode` note and the EF-PROBE known issue. The path is gitignored (`[Rr]eleases/`) and is force-added.
<!-- /run:exec-9efca27c-251f-4038-9a84-dd99c90c4685 -->

<!-- run:exec-1f9c62f0-fceb-46f1-9b74-88df38ccefb0 -->
## Run FS-REL-01c-QUARANTINE-REVIEW — Implementer Summaries

Run `feat-a8d79aa6ca9b` (Micro Plan v2 steps 1–6, then remediation Micro Plans v3 and v4, each a single step). Each block condenses the implementer's own `## Implementer Summary`. Steps 2–5 of v2 had no implementer rows (test files only); v3 and v4 were test-only (tester) apart from the orchestrator-written `ARCHITECTURE_BACKLOG.md` row in v4. No `src/*.cs` file changed.

### v2 step 1 — solution membership and required CI step (re-verified unchanged after the v2 reset)
- `src/Dsr.Architecture.sln` (modify): adds `tests/Dsr.Architecture.Conformance.Core.Tests` next to `Conformance.Eda.Tests` (12 configuration lines, same tests solution folder), per FeatureSpec criterion f (existing Conformance convention).
- `.github/workflows/ci.yml` (modify): new step "Run Core Conformance Tests" in the existing `Unit Tests` job (after Analyzers): `dotnet test` on the Core project with `--no-restore --filter "KnownDefect!~REL-"` and a TRX logger, then `assert-tests-ran.sh test-results/core-conformance.trx`. No job or check name changed; `check-test-filters.py` passes.

### v2 step 6 — known-defects wiring and register reconciliation
- `.github/workflows/known-defects.yml` (modify): `Dsr.Architecture.Conformance.Core.Tests` and `Dsr.Architecture.Analyzers.Tests` added to the `projects=( … )` list; nothing else.
- `docs/Refactors/Reliability/DefectRegister.md` (modify): Evidence non-test → test for REL-047, 049 (TryCatch part), 053–067, 069–072, each entry naming its test path, quarantined test count and asserted behavior; REL-069 records the 8 aspects and the ProjectionMember Contract control (maintainer decision); REL-066 records 7 observed DSR0007 diagnostics vs 6; REL-068 and REL-073 not ported (REL-073: release-preflight or pack-and-restore recommendation, nothing built); header records the harness `../dsr-deep-review-harness/` at 8149ea4, tests run against main 352cda4, workaround IDs REL-001/036/037/042/051. Evidence totals 58 test / 15 non-test.
<!-- /run:exec-1f9c62f0-fceb-46f1-9b74-88df38ccefb0 -->

<!-- run:exec-0c4f6ce7-a7f2-4a4b-af0f-4281efe8d526 -->
## Run FS-TESTING-GOVERNANCE-005 — Implementer Summaries

Run `feat-1a4436207939` (Micro Plan v1, single step). The block condenses the implementer's own `## Implementer Summary`; the tester's rows (FF-T07 fix and self-test, guard self-tests and fixtures) are listed in the Generated Files section and the Safety Summary. No `src/` file changed.

### Step 1
- `.github/scripts/assert-tests-ran.sh` (modify): usage `<trx> [<trx>...] [--fail-on-skipped] [--min <N>]`. Per-file zero-test and `--fail-on-skipped` checks and the `Executed N test(s)` line unchanged; `--min` sums the `executed` counter (not `total`), prints per-file counts and `Executed total: X; floor: N; PASS|FAIL`, appends to `$GITHUB_STEP_SUMMARY` when set; exit 1 below the floor or when a file lacks `executed`, exit 2 on a missing, non-integer or negative `--min`, an unknown flag or no file.
- `.github/scripts/check-fitness-floor.py` (new): stdlib only, `--base-ref`, `--root`, `--self-test`, `--fixtures`; pure `evaluate()`. Head floor must be a positive integer equal to the inventory's single `Fitness-function test total: <N>` line; on a base ref with a floor file, a lower head floor fails unless the base inventory total dropped by at least as much; messages name `.github/scripts/fitness-function-floor.txt` and the old/new values; empty base ref or a base without the floor file is a stated skip (exit 0). `cases.json` schema in the docstring.
- `.github/scripts/fitness-function-floor.txt` (new): `113`.
- `.github/workflows/ci.yml` (modify): 'Unit Tests' gains a last step "Fitness function count guard (floor)" (`dotnet test --no-restore --filter "Category=FitnessFunction&KnownDefect!~REL-"` on EF.Tests, NATS.Tests and Application.Tests, then `assert-tests-ran.sh <3 trx> --min <floor>`); 'Governance docs check' gains "assert-tests-ran self-test", "Fitness floor guard self-test" and "Fitness floor guard (non-decreasing)" (fetches `origin/$BASE_REF` on PRs; empty base ref on push). No job added, renamed or removed.
- `ARCHITECTURE_BACKLOG.md` (modify): TESTING-GOVERNANCE-005 Finding corrected (EF.Tests already ran in the required 'Unit Tests' job; the gaps were inventory and count guard), Resolution links the inventory; TESTING-GOVERNANCE-004 and -005 Done.
- `docs/Claude/FitnessFunctionInventory.md` (new): every `Category=FitnessFunction` test per project and file (EF.Tests 35 in 6 files, NATS.Tests 72 in 17 classes, Application.Tests 6 in 3 classes), the CI job/step mapping with required status against the 11 contexts, the script/grep fitness checks (FF-002, FF-004, Dependency Direction, Provider Leakage, Forbidden Patterns, Internal Dependency Drift), the counting method (`dotnet test --list-tests` with the filter, cross-checked by trait grep), and `Fitness-function test total: 113`.
<!-- /run:exec-0c4f6ce7-a7f2-4a4b-af0f-4281efe8d526 -->

<!-- run:exec-5c3f8788-e2a4-42ee-b26f-1b44712b4c91 -->
## Run FS-REL-RELEASE-GATE — Implementer Summaries

Run `feat-6a0a712b4777` (Micro Plan v1, six steps). The blocks condense the implementer's own `## Implementer Summary` per step; the tester's rows (fixtures and self-tests) are listed in the Generated Files section and the Safety Summary. No `src/` or `tests/` file changed.

### Step 1
- No production file (the only row, `.github/scripts/fixtures/fitness-floor/cases.json`, is tester-owned). BUILD: OK, empty step.

### Step 2
- `.github/scripts/check-fitness-floor.py` (modify): `evaluate()` takes `base_resolves` (default true). Empty base ref skips; a non-empty ref that does not resolve (`git rev-parse --verify --quiet <ref>^{commit}`) is exit 1 naming the ref; a resolved base without the floor file skips; a base floor that is not a positive integer is exit 1 (was a skip). `read_base` uses `git ls-tree` to tell a path absent at a resolved ref from other git failures (`GitError`, exit 2). Pass line: `floor N -> N, not decreasing (non-decreasing check enforced against <ref>)`.

### Step 3
- `docs/Refactors/Reliability/DefectRegister.md` (modify): Summary table gains a last column "Affected packages" for all 73 REL rows (exact PackageIds from `dotnet msbuild -getProperty:IsPackable,PackageId` on the 22 `src/` projects, comma-separated, conservative attribution); Component lines of REL-029, REL-043 and REL-046 aligned; a "Machine-read headers" note. No Severity or Status value changed.

### Step 4
- No production file (both rows tester-owned).

### Step 5
- `.github/scripts/release/register.py` (new): stdlib; `RegisterError`, `parse_register`, `parse_exceptions`, `load_exceptions`, `compute_blocks`. Reads the `## Summary` table by header name; tool error on a missing column, unknown package id, malformed or duplicate row, or empty cell; blocks on Severity `CRITICAL` with the whole-word token `REPRODUCES` in Status; an exception applies only on an exact (package, version, REL) match plus one `## Known issues` bullet in `docs/Releases/<major>.0/RELEASE-NOTES.md` holding all three as whole tokens.
- `.github/scripts/release/release.py` (modify): `run` (dry and real) computes register blocks for NEW packages in the push set and passes them to the report; blocks give the existing exit 2; `RegisterError` ends in exit 1 ("release tool failure"). Self-test-only flags `--register`, `--exceptions`, `--release-notes-root`; defaults anchored at the script's repo root. Deviation: the unknown-id check is skipped (`known_ids=None`) only when `--packages-dir` is given without `--register` (self-test path; the workflows never pass `--packages-dir`).
- `.github/scripts/release/report.py` (modify): `build(..., register_blocks=None)` forces the blocked verdict when non-empty; JSON field `register_blocks`; markdown and summary render `### Register blocks (CLAUDE.md §R.7)`.
- `.github/scripts/release/discovery.py` (modify): `evaluate()` returns `(IsPackable, PackageId)`; `discover_package_ids(repo_root)`.
- `.github/release-exceptions.json` (new): `{"schema": 1, "exceptions": []}`.
- `.github/CODEOWNERS` (new): `@RockerInt` owns `/.github/release-exceptions.json` and `/.github/CODEOWNERS`.

### Step 6
- `.github/workflows/ci.yml` (modify): "Release register gate self-test" (`python3 .github/scripts/release/self_test.py --group register`) in the required job 'Unit Tests', after "Restore & Build". No job added, renamed or removed.
- `ARCHITECTURE_BACKLOG.md` (modify): TESTING-GOVERNANCE-006 Done (FS-REL-RELEASE-GATE).

### Maintainer-owned (outside the agents)
- `CLAUDE.md` §R.7 (commit 857cd5c, criterion g): maintainer-written text applied on the maintainer's written authorization, plus the interim sentence "Until RELEASE-GATE-002 is merged, the maintainer also checks the register before creating any `release/*` tag."
<!-- /run:exec-5c3f8788-e2a4-42ee-b26f-1b44712b4c91 -->

<!-- run:exec-c7b8a545-db5c-4f7c-9e5e-fb7ac0bc3685 -->
## Run FS-DR-04 — Implementer Summaries

Run `feat-773c58f6a946` (Micro Plan v2, four steps; v1 halted at step 2 on test-project NU1605 pins and was re-planned on maintainer instruction). The blocks condense the implementer's own `## Implementer Summary` per step; tester rows are listed in the Generated Files section and the Safety Summary. No `src/**/*.cs` or `PublicAPI*.txt` change.

### Step 1
- `.github/scripts/consumer-restore.py` (new): packs every packable `src/` project (set from `release/discovery.py`) to a temp feed and restores, per package, a fresh `net10.0` consumer referencing only that package (`WarningsAsErrors=NU1605;NU1603;NU1608`, `<clear/>` + local feed + nuget.org, `packageSourceMapping` Dsr.Architecture.* -> local, isolated NUGET_PACKAGES/HTTP cache). One `dotnet_env` function gives every dotnet subprocess `DOTNET_CLI_UI_LANGUAGE=en`. Retries only on NU1301. Per-package PASS/FAIL lines, `--report` JSON (head sha, `src_clean`), `--no-build`, `--self-test`.

### Step 2
- `src/Directory.Packages.props` (new): `ManagePackageVersionsCentrally=true`, transitive pinning off, 29 exact PackageVersions (highest version restored on the parent; Npgsql 10.0.0 per R-DEP-3); dated `VersionOverride` reason for Utilities' MongoDB.Bson 3.6.0.
- 18 `src/` csproj (modify): Version attributes removed; TryCatch PackageReference deleted from EF, Mongo and Dapper; Provider -> Utilities is a ProjectReference (Provider `<Version>` 1.0.4, Utilities 1.0.5 unchanged); Utilities MongoDB.Bson `VersionOverride="3.6.0"`.
- `tests/Dsr.Architecture.Conformance.Core.Tests/…csproj`: comment only.

### Step 3
- `.github/scripts/dependency-graph/csproj_graph.py` (new): stdlib csproj/props parser (ProjectReference, Dsr.* and third-party PackageReference, Version/VersionOverride, Update=, conditional ItemGroups).
- `.github/scripts/dependency-graph/allowed-edges.json` (new): default-deny matrix for all 22 projects; no Dsr.* PackageReference allowed; Rule 2 targets and forbidden-provider patterns; exceptions FS-ARCH-C-01 (expires 2027-02-28), DEBT-001 and DEBT-002 (exact ids, tracked, fail when stale).
- `.github/scripts/dependency-graph/check.py` (new): `rule1`, `rule2`, `cpm`, `newtonsoft`, `legacy-comparison [--check|--write]`, `--self-test`.
- `.github/scripts/dependency-graph/legacy-comparison.md` (new, generated): old grep rules vs matrix per project (equal for Result, Observability, Domain, Application, TryCatch; tighter elsewhere; none looser) and the three injected-edge failure lines (R-DEP-4).
- `.github/workflows/ci.yml` (modify): 'Dependency Direction (Cardinal Rule 1)' runs the self-test, `cpm`, `rule1`, `legacy-comparison --check`; 'Provider Leakage (Cardinal Rule 2)' keeps its `.cs` scan and adds `rule2`; 'Build (All Projects)' adds the consumer-restore self-test, the Newtonsoft guard, the consumer restore and its report upload. Job names unchanged; no `dotnet test` step changed.

### Step 4
- `docs/Refactors/Reliability/DefectRegister.md` (modify): REL-073 FIXED (EXECUTED; FS-DR-04), Affected packages = `Dsr.Architecture.Application` (the earlier Infrastructure.EDA guess superseded by the evidence), step-1 and step-2 per-package tables, totals updated.
- `docs/Releases/2.0/RELEASE-NOTES.md` (modify): `## Dependencies (FS-DR-04)` before `## Known issues`.

### Orchestrator-owned (maintainer-directed, outside the agents)
- `docs/Reviews/2026-12-DeepReview/DECISIONS.md` §6: maintainer rulings R-DEP-1..4, verbatim.
- `ARCHITECTURE_BACKLOG.md`: TESTING-DEPS-003 (CPM for `tests/`) and an update to TESTING-DEPS-002 (Npgsql unified by R-DEP-3).
<!-- /run:exec-c7b8a545-db5c-4f7c-9e5e-fb7ac0bc3685 -->

<!-- run:exec-0886abfd-b89b-4c65-beea-accd2fe7ce59 -->
## Run FS-DR-04-FIX — Implementer Summaries

Run `feat-33b543af86ea` (Micro Plan v1, one step). Follow-up to FS-DR-04 after PR #42 CI failed (`Build (All Projects)`, step 'Consumer restore (every package)': NU5026, `pack --no-build` of Dsr.Architecture.EventSourcing, which is not in the solution). No `src/` change.

### Step 1
- `.github/scripts/consumer-restore-exceptions.json` (new): version 1; one entry, `src/Dsr.Architecture.EventSourcing/Dsr.Architecture.EventSourcing.csproj`, tracking CORRECTNESS-002, expires 2027-02-28.
- `.github/scripts/consumer-restore.py` (modify): register loading/validation (malformed = tool error, exit 1), `.sln` membership parsing, reconciliation of packable-but-out-of-solution projects (unlisted, expired when UTC today > expires, stale), explicit restore + CI-form build of excepted projects in `--no-build` mode (`build (exception <tracking>) <path>` line each), pre-pack output-assembly verification, `--today`; self-test drives the new `exception_cases` fixture section. Default build mode's build/pack flow unchanged; reconciliation runs in both modes (Gate 4 ruling).

### Orchestrator-owned (maintainer-directed)
- `ARCHITECTURE_BACKLOG.md` CORRECTNESS-002: exception and the maintainer's split instruction (commit 5263708).
<!-- /run:exec-0886abfd-b89b-4c65-beea-accd2fe7ce59 -->

<!-- run:exec-1c96059f-62f5-445e-87a5-93e2c2ea7e6c -->
## Run FS-DR-04-FIX2 — Implementer Summaries

Run `feat-ef02aa5ba2dc` (Micro Plan v1, two steps). Toolchain determinism after PR #42 CI ran on SDK 11.0.100 / 10.0.404 while local gates used 10.0.103. No `src/` or `tests/` change.

### Step 1
- `global.json` (new): `{"sdk": {"version": "10.0.103", "rollForward": "patch", "allowPrerelease": false}}`.
- `.github/scripts/check-sdk-version.py` (new): stdlib; pure `evaluate(global_json_text, reported_version)`; real mode runs `dotnet --version` at the repo root and requires an exact match with `sdk.version`, `rollForward == "patch"`, `allowPrerelease == false`; `--self-test` offline over the fixture.

### Step 2
- 9 workflows (analyzer-severity-enforcement, architecture-gates, ci, known-defects, outcome-conformance, outcome-round-trip, publish, qgs, result-surface-freeze): all 16 `actions/setup-dotnet@v6` steps use `global-json-file: global.json` and are followed by `SDK version check`; ci.yml `governance-docs` adds `SDK version check self-test`. Job names, triggers and other steps unchanged.
- `.github/scripts/release/check-release-wiring.sh`: the `10.0.x` assertion on publish.yml replaced by `global-json-file == global.json`, `dotnet-version == null`, a step running `check-sdk-version.py`.

### Orchestrator-owned (maintainer-directed)
- `ARCHITECTURE_BACKLOG.md` TESTING-DEPS-004 (fidelity test vs SDK package pruning), in the spec commit.
<!-- /run:exec-1c96059f-62f5-445e-87a5-93e2c2ea7e6c -->

<!-- run:exec-3253b70d-dd6a-40f0-91d4-c4fd1ff25d06 -->
## Run FS-DR-04-FIX3 — Implementer Summaries

Run `feat-f788285592da` (Macro Plan v2 approved by the maintainer; Micro Plan v1, three steps). No `src/` change.

### Step 1
- `global.json`: SDK `10.0.404`, `rollForward: "disable"`, `allowPrerelease: false` (maintainer ruling: exact pin, overriding the spec's latestPatch).
- `.github/scripts/check-sdk-version.py`: policy requires `rollForward == "disable"`; exact string match unchanged. Fixture (tester): 29 cases (same-band 10.0.405 and 10.0.403 added; `patch` now rejected).

### Step 2 (tester rows)
- Three `DeclaredProviderDependencies.cs` copies (EF.Tests, Mongo.Tests, Persistence.Conformance.Tests): framework-aware fidelity rule (location-based framework detection; framework >= declared, otherwise exact). Three new `ProviderDependencyFidelityRuleTests.cs`; live fidelity tests delegate to the same decision function and log branch/version/directory per package.

### Step 3
- `.github/scripts/release/ApiDump.cs`: required `--out <path>`; dump written once to the file (format unchanged, byte-identical); nothing on stdout.
- `.github/scripts/release/preflight.py`: runs ApiDump with `--out` in a temp dir, tool output inherited into the log, reads the file; missing/empty dump file -> PreflightError (exit 1).
- `.github/scripts/release/self_test.py` (tester): `api_dump` uses the file; new `dump channel` group (warning on stdout passes; missing/empty dump fails), 2132 checks.

### Orchestrator-owned (maintainer-directed)
- `ARCHITECTURE_BACKLOG.md`: TESTING-DEPS-004 cause confirmed and closed; BUILD-DEPS-002, PLATFORM-NET11, TESTING-HARNESS-003 added.
<!-- /run:exec-3253b70d-dd6a-40f0-91d4-c4fd1ff25d06 -->

<!-- run:exec-e54942cb-0b78-4c1b-bacd-ce9c768c5517 -->
## Run FS-DR-MEDIATR — Implementer Summaries

Run `feat-bb9203a99b1d` (Macro Plan R2 `88310adf…` approved by the maintainer at manual Gate 1; Micro Plan v1 `888106ff…`, six steps; remediation Micro Plan v2 `3322f807…`, two steps).

### Step 1 (Application, Observability)
- New public contracts: `IUseCaseHandler<TUseCase,TResponse>` (`Task<TResponse> HandleAsync(TUseCase, CancellationToken)`), `IUseCaseBehavior<TUseCase,TResponse>` (`HandleAsync(TUseCase, Func<CancellationToken, Task<TResponse>> next, CancellationToken)`), `IUseCaseDispatcher` (`SendAsync<TResponse>(IUseCase<TResponse>, CancellationToken = default) where TResponse : IResult`; the constraint is compiler-required). `IUseCase<out TResponse>` loses its `IRequest<TResponse>` base.
- Internal `UseCaseDispatcher` (registry lookup only; InvalidOperationException naming the use case and `AddDsrApplication(configuration, assemblies)`), `UseCaseInvoker` (behaviors outermost first, handler resolved at the innermost step), `UseCaseHandlerRegistration` (RUC/RDC scan, startup fail-fast on missing/duplicate handlers, registry built at registration and merged on repeated calls).
- `AddDsrApplication`: AddMediatR removed; scan, dispatcher and the 8 behaviors in the pinned order; RUC/RDC. Behaviors migrated mechanically (`Handle` → `HandleAsync`, Func continuation). `IIntegrationEventHandler<T>` now derives from `IUseCaseHandler<,>`. MediatR wording removed from docs/messages (Application, Observability `OutcomeMetrics`).

### Step 2 (EDA, Greenfield sample)
- `MediatorConsumerDispatcher` renamed (git mv) to `UseCaseConsumerDispatcher`, takes `IUseCaseDispatcher`; cancellation, Critical mapping and retry classification unchanged; no framework registration (FS-REL-02d).
- `samples/GreenfieldOutcomeService`: `GetOrderById` → `IUseCaseHandler`/`HandleAsync`; `Program.cs` → `IUseCaseDispatcher.SendAsync`; README line 10 neutral wording (other V2 content left for FS-DR-02/AIX-612).

### Step 3 (Analyzers)
- DSR0005 matches `Dsr.Architecture.Application.UseCases.IUseCaseBehavior`2` and `MediatR.IPipelineBehavior`2` by metadata name; active when either resolves; descriptor title/message, AnalyzerReleases.Unshipped.md and package Description dispatcher-neutral. ID/category/severity unchanged; DSR0007 untouched.

### Step 4 (tester only)
- Quarantined harnesses (Persistence.Conformance, Conformance.Eda) migrated by type swap only; no assertion or trait changed.

### Step 5
- MediatR removed from `src/Directory.Packages.props` and the Application and Infrastructure.EDA csproj files.

### Step 6 (evidence and docs)
- `benchmarks/Dsr.Architecture.Benchmarks` (framework-only, BenchmarkDotNet 0.15.8, outside src/ and the solution, not packed; seed for FS-DR-13).
- Evidence: `docs/Refactors/Reliability/Evidence/FS-DR-MEDIATR/` (MediatR 14 baseline run outside the repo on ed0db43; new-dispatcher run; package validation).
- ADR-REL-020 implementation section; ContractMatrix dispatcher row; 2.0 RELEASE-NOTES "IRequest → IUseCase" section (after snippets marked for compilation, before snippets illustrative); DECISIONS.md §8 (DEBT-306/GAP-408 resolved). FeatureSpec edits (FS-DR-MEDIATR summary and criteria 4–7, 9, §5.6; FS-REL-01c DONE) verified.

### Remediation step 2 (audit Required Actions 1 and 3)
- `AddDsrApplication`: `TryAddTransient` for the dispatcher, `TryAddEnumerable` for the 8 behaviors in pinned order (repeated calls register each once). MediatR 14.0.0 on ed0db43 confirmed by execution outside the repo: 8 behavior descriptors after 1 call and after 2; recorded in ADR-REL-020.
- `/// <inheritdoc />` on the public `HandleAsync` of the 8 behaviors.
<!-- /run:exec-e54942cb-0b78-4c1b-bacd-ce9c768c5517 -->

<!-- run:exec-00aacd08-5b4c-4f6b-922d-5264c846039e -->
## Run FS-DR-MEDIATR-FIX — Implementer Summaries

Run `feat-3cc2dbe28c55` (Macro Plan v3 `bcf7b7bd…` approved by the maintainer at Gate 1 after a delegated macro-approver ESCALATE; Micro Plan v1 `67a4c58a…`, four steps). Follow-up to FS-DR-MEDIATR on PR #44, closing the PR #44 review MEDIUM findings.

### Step 2 (Application)
- New internal `UseCaseRegistrationState` (per-IServiceCollection, never static, lock-guarded): use cases and handlers merged across every `AddDsrApplication` call; eager duplicate check throws `InvalidOperationException` at the introducing call naming the use case, both handlers and both scanned-assembly sources (ordinal-sorted, state untouched on failure); one shared `FindMissingHandlers` routine; `BuildRegistry` runs the no-host fallback check once (`InvalidOperationException`, same text).
- New internal `UseCaseHandlerStartupOptions` + `IValidateOptions<>`: registered once with `ValidateOnStart`; at host start fails with `OptionsValidationException` before any hosted service starts.
- `UseCaseHandlerRegistration`: merges into the state; `TryAddTransient` only after the duplicate check; validation, `ValidateOnStart` and the registry singleton factory registered on the first call only; per-call missing-handler throw and `PublishRegistry` removed.
- `UseCaseInvoker`: comment marking the innermost `GetRequiredService` as a defensive guard (timing unchanged, decision 13). `AddDsrApplication`: XML docs only (check points, exception types, ValidateOnBuild note).

### Step 4 (docs)
- ADR-REL-020 amendment (2026-12-04, L3, maintainer-approved, raised by the PR #44 review, no REL entry; ruling E-1; PERF-01 rewording). DECISIONS.md §9. 2.0 release notes: DX-01 warning and checklist, failure surface and exception type per check point. DX-02: Application-Layer-Patterns.md, OutcomeTelemetrySchema.md. DX-03: Application README section "Use cases, handlers and dispatch" (4 CI-compiled blocks, before/after ordering). ARCHITECTURE_BACKLOG.md: FS-DR-03 DSR0005 entry, open LOW findings with review IDs, closures.
<!-- /run:exec-00aacd08-5b4c-4f6b-922d-5264c846039e -->
