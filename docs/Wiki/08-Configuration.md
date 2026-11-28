# 08 — Configuration & Feature Flags

## Configuration Model

The framework uses a mix of configuration approaches:

| Project | Configuration Mechanism | Assessment |
|---------|------------------------|------------|
| Application | `ApplicationPipelineOptions` (action delegate) | Good — strongly typed |
| EF Core | `IConfiguration` section binding + `PersistenceFeatureFlags` | Good — externalized |
| MongoDB | `MongoDbContextOptions` (abstract class) + `IOptions<T>` | Mixed — some manual |
| Dapper | `DapperDbContextOptions` (action delegate) | Good — strongly typed |
| Caching | `IConfiguration` binding + `CacheProfile` definitions | Good — externalized |

---

## Application Pipeline Options

```csharp
public class ApplicationPipelineOptions
{
    public bool UseValidation { get; set; } = true;
    public bool UseAuthorization { get; set; } = true;
    public bool UseLogging { get; set; } = true;
    public bool UseMetrics { get; set; } = true;
    public bool UseIdempotency { get; set; } = true;
    public bool UseTransaction { get; set; } = true;
    // ExceptionHandling: always enabled, not configurable
}
```

**Usage:**
```csharp
services.AddApplicationServices(options =>
{
    options.UseMetrics = false;
    options.UseIdempotency = false;
});
```

**Assessment:**
- Boolean flags are simple and clear
- All default to `true` — secure by default
- ExceptionHandling cannot be disabled — correct for a framework
- No per-use-case overrides — all-or-nothing configuration

---

## EF Core Persistence Feature Flags

### Flag Inventory

| Flag | Default | Risk Level | Description |
|------|---------|------------|-------------|
| `UseBoundedCache` | false | Low | Switch from `ConcurrentDictionary` to `IMemoryCache` with eviction |
| `EnableCanonicalCacheKeys` | false | **Critical** | Canonicalize constants in fingerprinting — **invalidates all existing cache entries** |
| `UseNewSpecificationEvaluator` | false | **High** | Route all queries through new `SpecificationEvaluator` |
| `EnforceSpecCardinality` | false | **Breaking** | Enforce First/Single semantics — changes query behavior |
| `ShadowModeEnabled` | false | Medium | Run new pipeline in background, compare results |
| `ShadowSampleRate` | 0.0 | Low | 0.0–1.0 sampling rate for shadow execution |
| `EnableValidationMode` | false | Medium | Re-execute queries via legacy evaluator, compare |
| `FailOnValidationMismatch` | false | **High** | Throw `MigrationMismatchException` on validation failure |

### Configuration Binding

```json
{
  "FeatureFlags": {
    "Persistence": {
      "UseBoundedCache": false,
      "EnableCanonicalCacheKeys": false,
      "UseNewSpecificationEvaluator": false,
      "ShadowModeEnabled": true,
      "ShadowSampleRate": 0.1,
      "EnableValidationMode": false,
      "FailOnValidationMismatch": false
    }
  }
}
```

### Recommended Migration Path

```mermaid
graph LR
    P1["Phase 1<br/>Shadow Mode<br/>SampleRate: 0.1"] --> P2["Phase 2<br/>Increase Sample<br/>SampleRate: 0.5"]
    P2 --> P3["Phase 3<br/>Validation Mode<br/>EnableValidation: true"]
    P3 --> P4["Phase 4<br/>Fail on Mismatch<br/>FailOnMismatch: true"]
    P4 --> P5["Phase 5<br/>Switch Pipeline<br/>UseNewEvaluator: true"]
    P5 --> P6["Phase 6<br/>Enforce Cardinality<br/>EnforceCardinality: true"]

    classDef low fill:#26de81,color:white
    classDef med fill:#ff9f43,color:white
    classDef high fill:#fc5c65,color:white

    class P1,P2 low
    class P3,P4 med
    class P5,P6 high
```

### Guardrails

- **ShadowModeEnabled = true** requires `ShadowExecutionChannel` to be registered — constructor fails fast if missing
- `ShadowSampleRate` uses `Random.Shared` for thread-safe sampling
- Validation mode creates an isolated `DbContext` via factory — no cross-contamination

### Assessment

**Strengths:**
- Flags enable incremental, safe migration of critical query infrastructure
- Shadow mode with sampling is a production-proven pattern
- Fail-fast guardrails prevent misconfiguration
- Risk levels are well-understood and documented in code comments

**Weaknesses:**
- No runtime toggle mechanism — flags require restart to change
- No flag management UI or API — manual configuration only
- `EnableCanonicalCacheKeys` has no built-in migration tooling — enabling it silently invalidates all cached queries
- No flag audit logging — changes are not tracked

---

## MongoDB Configuration

### Context Configuration

```csharp
public class MyMongoContext : MongoDbContext
{
    public MyMongoContext(MongoDbContextOptions options) : base(options) { }
}

// Options configured via IOptions<T> or constructor
var options = new MongoDbContextOptions
{
    ConnectionString = "mongodb://...",
    DatabaseName = "mydb"
};
```

### Outbox Configuration

```csharp
services.AddMongoPersistenceWithOutbox<MyMongoContext>(options =>
{
    options.PollingInterval = TimeSpan.FromSeconds(5);
    options.MaxRetryAttempts = 3;
    options.BaseRetryDelay = TimeSpan.FromSeconds(1);
});
```

### Assessment

- Context options are straightforward
- Outbox dispatcher options use the `IOptions<T>` pattern correctly
- Resilience policy parameters are currently hardcoded (3 retries, 30s break) — should be configurable

---

## Dapper Configuration

```csharp
services.AddUnifiedDapperPersistence<MyDapperContext>(options =>
{
    options.Provider = DatabaseProvider.PostgreSql;
    options.ConnectionString = "Host=...;Database=...";
    options.CommandTimeout = 30;
});
```

### Assessment

- Clean action-delegate pattern
- Provider enum drives SQL dialect selection
- Command timeout is configurable per context

---

## Cache Configuration

### Profile Registration

```csharp
services.AddDsrCaching(config, options =>
{
    options.DefaultProfile = CacheProfile.ShortLived;
    options.VersionStrategy = CacheVersionStrategy.Assembly;
    options.EnableDistributedInvalidation = true;
    options.RedisConnectionString = "...";
});
```

### Assessment

- Version strategy selection is a unique and valuable configuration point
- Profile system is extensible — consumers can add custom profiles
- Distributed invalidation is opt-in

---

## Runtime Safety Analysis

| Risk | Severity | Mitigation |
|------|----------|------------|
| Misconfigured pipeline options disable validation | Medium | All behaviors default to enabled |
| `EnableCanonicalCacheKeys` invalidates all caches | High | No automatic mitigation — manual warm-up required |
| `FailOnValidationMismatch` throws exceptions in production | High | Only enable after shadow mode confirms parity |
| MongoDB resilience hardcoded | Low | Acceptable defaults for most workloads |
| Dapper no resilience | Medium | Consumers must add their own |
| Cache version mismatch after deployment | Medium | Version strategy handles this automatically |

---

## Configuration Consistency

| Aspect | Application | EF Core | MongoDB | Dapper | Caching |
|--------|-------------|---------|---------|--------|---------|
| Options pattern | Action delegate | IConfiguration | Mixed | Action delegate | IConfiguration |
| Strongly typed | Yes | Yes | Partial | Yes | Yes |
| Validation | None | Guardrails | None | None | None |
| Runtime changeable | No | No | No | No | No |
| Documented defaults | In code | In code | In code | In code | In code |

**Inconsistency:** The configuration mechanism varies by project — some use action delegates, some use `IConfiguration` binding, MongoDB uses a mix. A unified approach would improve developer experience.
