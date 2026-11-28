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
