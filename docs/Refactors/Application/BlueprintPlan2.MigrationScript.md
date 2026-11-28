# §6 — Risk-Free Migration Script

> Companion to `BlueprintPlan2.md`. Deployment order, feature-flag rollout,
> monitoring hooks, and rollback code for multi-team consumers.

---

## 6.1 Assumptions

- Framework is published as NuGet packages to an internal feed.
- Consumers take a direct NuGet dependency on `Dsr.Architecture.Application`.
- Semantic versioning is enforced per §E.3 (patch=0 API change, minor=additive,
  major=removals/semantic changes).
- Each consumer has its own deployment pipeline; rollout is staggered.

---

## 6.2 Release / deployment order

```
framework:1.1.0 (additive)
   └─► consumer-A (canary, 10%)
        └─► consumer-A (100%)
             └─► consumer-B, C, D ...

framework:1.2.0 (dual-mode)
   └─► consumer-A flips feature flags (UseLegacyTransaction=false, etc.)
        └─► consumer-B, C, D flip flags (team by team)

framework:2.0.0 (cutover)
   └─► consumer-A (after all flags flipped, 2 weeks stable)
        └─► consumer-B, C, D
```

Each transition **requires a full OTel check** (counters stable, error rates
within baseline) before the next team moves.

---

## 6.3 Feature-flag rollout strategy

### 6.3.1 Flag lifecycle per consumer

| Step | Flag state                                                                    | Verification gate                                                                                       |
|------|-------------------------------------------------------------------------------|---------------------------------------------------------------------------------------------------------|
| 1    | `UseLegacyTransaction=true, UseLegacyIdempotency=true, UseLegacyUseCase=true` | Consumer upgrades to 1.1.0. NO semantic change. Metric: `use_case.executions_total` stable.            |
| 2    | `UseLegacyTransaction=false` — register `ITransactionalUnitOfWork` explicitly | Integration test suite passes. Metric: `use_case.duration_ms` p99 ≤ +5% vs baseline.                   |
| 3    | `UseLegacyIdempotency=false` — migrate to new store                            | Race-condition integration test passes. Metric: `idempotency.replays_total` > 0 confirms path active. |
| 4    | Convert consumer's abstract `Command<>`/`Query<>` to `sealed record` types     | Build succeeds. `DSR0010` analyzer reports 0 warnings.                                                  |
| 5    | `UseLegacyUseCase=false`                                                       | All consumer handlers resolve. No `MissingMethodException` at startup.                                  |
| 6    | Framework upgraded to 2.0.0                                                   | Startup succeeds. Smoke test passes.                                                                     |

### 6.3.2 Flag configuration via `appsettings.json`

```json
{
  "DsrApplication": {
    "Pipeline": {
      "UseValidation": true,
      "UseAuthorization": true,
      "UseLogging": true,
      "UseMetrics": true,
      "UseIdempotency": true,
      "UseTransaction": true,
      "UseDomainEventDispatch": true,
      "UseLegacyTransaction": true,
      "UseLegacyIdempotency": true,
      "UseLegacyUseCase": true
    },
    "Logging": {
      "PayloadLogging": false,
      "MaxPayloadChars": 2000
    }
  }
}
```

### 6.3.3 Host wiring — configuration-driven

```csharp
var pipelineSection = builder.Configuration.GetSection("DsrApplication:Pipeline");
var redactionSection = builder.Configuration.GetSection("DsrApplication:Logging");

builder.Services.AddApplicationServices(opts => pipelineSection.Bind(opts));
builder.Services.Configure<LoggingRedactionOptions>(redactionSection);
```

Per-team flag flips become **configuration changes**, not code deploys. This
is the central risk-reduction lever.

---

## 6.4 Pre-flight checklist (framework side, per release)

Before publishing any framework version:

```bash
# 1. Public-API compat check against baseline
dotnet tool run ApiCompat \
  --baseline PublicAPI.Shipped.txt \
  --assembly src/Dsr.Architecture.Application/bin/Release/net10.0/Dsr.Architecture.Application.dll

# 2. Architecture tests
dotnet test tests/Dsr.Architecture.Architecture.Tests --filter Category=Architecture

# 3. Conformance tests (multi-provider)
dotnet test tests/Dsr.Architecture.Application.Tests --filter Category=Conformance

# 4. Benchmarks
dotnet run -c Release --project perf/Dsr.Architecture.Application.Benchmarks -- --filter "*"
# Compare against baseline.json — p99 delta MUST be ≤ 5%.

# 5. Analyzer gate
dotnet build /warnaserror /p:TreatWarningsAsErrors=true
```

Any failure blocks publish.

---

## 6.5 Canary deployment script (per consumer)

```bash
#!/usr/bin/env bash
# File: scripts/deploy-consumer-canary.sh
# Requires: kubectl, helm, grafana-api, dotnet-sdk

set -euo pipefail

SERVICE="${1:?usage: $0 <service> <framework-version>}"
FX_VER="${2:?usage: $0 <service> <framework-version>}"
NAMESPACE="${NAMESPACE:-prod}"
CANARY_PCT="${CANARY_PCT:-10}"
BAKE_MINUTES="${BAKE_MINUTES:-30}"

echo "==> Bumping ${SERVICE} to Dsr.Architecture.Application ${FX_VER} (canary ${CANARY_PCT}%)"

# 1. Update package reference in a dedicated branch
git -C "services/${SERVICE}" checkout -b "chore/framework-${FX_VER}"
dotnet add "services/${SERVICE}" package Dsr.Architecture.Application --version "${FX_VER}"
dotnet build "services/${SERVICE}" /warnaserror

# 2. Run consumer's test suite
dotnet test "services/${SERVICE}" --filter 'Category!=Slow'

# 3. Build + push image
docker build -t "registry/${SERVICE}:${FX_VER}" "services/${SERVICE}"
docker push "registry/${SERVICE}:${FX_VER}"

# 4. Canary rollout
helm upgrade --install "${SERVICE}" "charts/${SERVICE}" \
  --namespace "${NAMESPACE}" \
  --set image.tag="${FX_VER}" \
  --set canary.enabled=true \
  --set canary.weight="${CANARY_PCT}"

# 5. Bake + monitor
echo "==> Baking for ${BAKE_MINUTES} min. Watching canary error rate."
./scripts/watch-canary-metrics.sh "${SERVICE}" "${BAKE_MINUTES}" || {
  echo "!!! Canary metrics exceeded threshold — ROLLING BACK"
  ./scripts/rollback-consumer.sh "${SERVICE}"
  exit 1
}

# 6. Promote
helm upgrade "${SERVICE}" "charts/${SERVICE}" \
  --namespace "${NAMESPACE}" \
  --set image.tag="${FX_VER}" \
  --set canary.enabled=false

echo "==> ${SERVICE} promoted to ${FX_VER}"
```

### 6.5.1 `watch-canary-metrics.sh`

```bash
#!/usr/bin/env bash
# Compares canary vs baseline for use_case.executions_total{status} and
# use_case.duration_ms p99. Exits 1 if threshold breached.

set -euo pipefail

SERVICE="$1"
DURATION_MIN="$2"
ERR_RATE_THRESHOLD="${ERR_RATE_THRESHOLD:-0.02}"   # 2%
LATENCY_P99_THRESHOLD_MS="${LATENCY_P99_THRESHOLD_MS:-500}"

END=$(( $(date +%s) + DURATION_MIN * 60 ))

while [ "$(date +%s)" -lt "$END" ]; do
  ERR=$(curl -sf "${PROM_URL}/api/v1/query?query=\
sum(rate(use_case_executions_total{service=\"${SERVICE}\",variant=\"canary\",status!~\"Ok|Created|NoContent\"}[5m]))\
/sum(rate(use_case_executions_total{service=\"${SERVICE}\",variant=\"canary\"}[5m]))" \
        | jq -r '.data.result[0].value[1] // "0"')

  P99=$(curl -sf "${PROM_URL}/api/v1/query?query=\
histogram_quantile(0.99,sum(rate(use_case_duration_ms_bucket{service=\"${SERVICE}\",variant=\"canary\"}[5m]))by(le))" \
        | jq -r '.data.result[0].value[1] // "0"')

  echo "  err-rate=${ERR} p99=${P99}ms"

  awk -v a="$ERR" -v b="$ERR_RATE_THRESHOLD" 'BEGIN { exit !(a+0 > b+0) }' && {
    echo "!! error rate breach (${ERR} > ${ERR_RATE_THRESHOLD})"; exit 1; }
  awk -v a="$P99" -v b="$LATENCY_P99_THRESHOLD_MS" 'BEGIN { exit !(a+0 > b+0) }' && {
    echo "!! p99 latency breach (${P99} > ${LATENCY_P99_THRESHOLD_MS})"; exit 1; }

  sleep 60
done

echo "==> Canary metrics healthy for ${DURATION_MIN} minutes."
```

### 6.5.2 `rollback-consumer.sh`

```bash
#!/usr/bin/env bash
# File: scripts/rollback-consumer.sh
# Rolls the consumer deployment to the previous known-good image.

set -euo pipefail
SERVICE="$1"
NAMESPACE="${NAMESPACE:-prod}"

PREV_REVISION=$(helm history "${SERVICE}" --namespace "${NAMESPACE}" -o json \
  | jq -r '[.[] | select(.status=="deployed" or .status=="superseded")] | sort_by(.revision) | .[-2].revision')

echo "==> Rolling ${SERVICE} back to revision ${PREV_REVISION}"
helm rollback "${SERVICE}" "${PREV_REVISION}" --namespace "${NAMESPACE}" --wait

kubectl -n "${NAMESPACE}" annotate deployment "${SERVICE}" \
  "dsr.architecture/rollback-at=$(date -u +%FT%TZ)" \
  "dsr.architecture/rollback-reason=canary-metrics-breach" \
  --overwrite

# Emit rollback event for observability
curl -sS -X POST "${ALERT_WEBHOOK}" -H 'Content-Type: application/json' \
  -d "{\"service\":\"${SERVICE}\",\"event\":\"rollback\",\"reason\":\"canary metrics breach\"}"
```

---

## 6.6 Database migration rollback (idempotency store)

Phase 2 introduces a new idempotency table with atomic-reserve semantics.
Schema change is additive (new table). Rollback is trivial: drop the table.

### 6.6.1 Forward migration

```sql
-- EF Core migration: 20260420_AddIdempotencyStore
CREATE TABLE idempotency_records (
    id_key         VARCHAR(200) NOT NULL PRIMARY KEY,
    status         VARCHAR(16)  NOT NULL,    -- 'Pending' | 'Completed'
    result_json    TEXT         NULL,
    expires_at_utc TIMESTAMP    NOT NULL,
    created_at_utc TIMESTAMP    NOT NULL DEFAULT (now() at time zone 'utc'),
    completed_at_utc TIMESTAMP  NULL
);

CREATE UNIQUE INDEX ux_idempotency_key ON idempotency_records (id_key);
CREATE INDEX ix_idempotency_expires ON idempotency_records (expires_at_utc);
```

### 6.6.2 Forward migration — concurrent-safe UPSERT

Consumed by `EfIdempotencyStore.TryBeginAsync`:

```sql
INSERT INTO idempotency_records (id_key, status, expires_at_utc)
VALUES (@key, 'Pending', @expires)
ON CONFLICT (id_key) DO NOTHING
RETURNING id_key;
```

### 6.6.3 Backward migration

```sql
-- EF Core migration: 20260420_AddIdempotencyStore (Down)
DROP INDEX IF EXISTS ix_idempotency_expires;
DROP INDEX IF EXISTS ux_idempotency_key;
DROP TABLE IF EXISTS idempotency_records;
```

### 6.6.4 Rollback ordering

Because the feature flag `UseLegacyIdempotency=true` falls back to the
consumer's previous store, rollback is:

1. Flip `UseLegacyIdempotency=true` via config (no code change, no deploy).
2. Observe `idempotency.replays_total` stabilizes.
3. Run `DOWN` migration only after all instances pick up the new config.

---

## 6.7 Code-level rollback primitives

Emergency revert patterns that DO NOT require a new framework release.

### 6.7.1 Disable all new behaviors

```csharp
services.AddApplicationServices(o =>
{
    o.UseIdempotency             = false;
    o.UseTransaction             = false;
    o.UseDomainEventDispatch     = false;
    o.UseLegacyTransaction       = true;
    o.UseLegacyIdempotency       = true;
    o.UseLegacyUseCase           = true;
});
```

Framework behaves as 1.0.x. Pipeline is effectively identical.

### 6.7.2 Per-request escape hatch

```csharp
// Consumer can wrap a risky call and force legacy by swapping the scoped factory:
services.AddScoped<IIdempotencyStore>(sp =>
    sp.GetRequiredService<LegacyIdempotencyStoreAdapter>());
```

### 6.7.3 Kill-switch via environment variable

```csharp
// In DependencyInjection.AddApplicationServices(), honor env var:
if (Environment.GetEnvironmentVariable("DSR_FORCE_LEGACY") == "1")
{
    opts.UseLegacyTransaction    = true;
    opts.UseLegacyIdempotency    = true;
    opts.UseLegacyUseCase        = true;
    opts.UseDomainEventDispatch  = false;
}
```

Set via `kubectl set env deploy/<svc> DSR_FORCE_LEGACY=1` for instant rollback
without helm revision churn.

---

## 6.8 Multi-service coordination — rollout table

| Week | Consumers upgraded to         | Flag state                                      |
|------|-------------------------------|-------------------------------------------------|
| 1    | `ordering-api` → 1.1.0        | all legacy flags = true                         |
| 2    | `payments-api`, `inventory`   | all legacy flags = true                         |
| 3    | `ordering-api` flips `UseLegacyTransaction=false` | `Transaction` fully new; others legacy |
| 4    | Other consumers flip `UseLegacyTransaction=false` |                                               |
| 5    | `ordering-api` flips `UseLegacyIdempotency=false` | idempotency store migration deployed    |
| 6    | Other consumers flip `UseLegacyIdempotency=false` |                                               |
| 7    | All consumers convert abstract bases → records    | `DSR0010` at 0                         |
| 8    | All flip `UseLegacyUseCase=false`                  |                                                |
| 9    | Framework 2.0.0-rc published                      | soak in staging                                |
| 10   | 2.0.0 GA; consumers upgrade in the original order |                                                |

Gate between each row: error-rate and p99 latency within canary thresholds for
48 hours.

---

## 6.9 Risk matrix (final)

| Risk                                                    | Prob. | Impact | Mitigation                                                                   |
|---------------------------------------------------------|-------|--------|------------------------------------------------------------------------------|
| Consumer misses `AddLegacyIdempotencyStore` in 1.1.0    | Med   | Low    | Startup log warning; null-object store falls through safely.                |
| Transactional behavior slows down low-cardinality cmds  | Low   | Low    | BenchmarkDotNet gate (≤5% p99 delta); adjust isolation level if breached.    |
| Outbox table grows unbounded                            | Med   | Med    | Shipped retention job in `Infrastructure.EDA.Outbox.EntityFramework`.        |
| Idempotency table grows unbounded                       | Med   | Med    | TTL column + `ix_idempotency_expires` index. Background cleanup job.         |
| Consumer holds a dynamic-typed handler in 1.1.0         | High  | Low    | Adapter preserves `object?` behavior. Analyzer flags it pre-2.0.             |
| Kafka consumer scaled to N replicas → inbox contention  | Med   | Low    | Inbox uses `SELECT ... FOR UPDATE SKIP LOCKED` (provider-specific).          |
| Consumer flips `PayloadLogging=true` and leaks PII      | Med   | High   | `IRequestSanitizer` mandatory wiring; default is false. Compliance review at flip time. |
| Partial upgrade (service A on 1.2.0, B on 1.1.0) emits events B can't parse | Low | Med | EventEnvelope schema is additive only; consumers tolerate unknown fields. |

---

## 6.10 Definition of Done (framework 2.0.0 GA)

- [ ] All consumers running 1.2.0 with all legacy flags = `false` for ≥ 14 days.
- [ ] `DSR0010` analyzer warning count = 0 across all consumer repos.
- [ ] `idempotency.replays_total > 0` observed for at least one consumer
      (confirms new path is exercised).
- [ ] `use_case.duration_ms` p99 within ±5% of 1.0.x baseline.
- [ ] `domain_events.dispatched_total > 0` in all services that raise events.
- [ ] Outbox retention job scheduled.
- [ ] `DEPRECATIONS.md` lists every removed type with date and replacement.
- [ ] ApiCompat diff: major-version-appropriate (removals allowed).
- [ ] Architecture tests green; `testing/persistence` conformance green on
      EF + Mongo (+ Dapper if parity achieved).
- [ ] Governance skills all report APPROVE.

---

*End of §6 — Risk-Free Migration Script.*
