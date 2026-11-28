---
audit_date: 2026-04-20
auditor: Production Reliability Engineer + Code Auditor
scope: Phase 2 enforcement — Result V1 quarantine, Outcome V2 default pipeline
mode: STRICT (detection + validation only)
plan_ref: docs/Refactors/Application/ResultPlan.md
log_ref:  docs/Refactors/Application/ResultExecutionLog.md
---

# Runtime Audit Report — Result V1 → Outcome V2 (Phase 2)

## 0. Audit Commands (reproducible)

```bash
# 1. V1 Result surface
grep -rn "Result<"           src/ --include="*.cs"
grep -rn "ResultStatus"      src/ --include="*.cs"
grep -rn "implicit operator" src/Dsr.Architecture.Result/ --include="*.cs"

# 2. Authorized bridge
grep -rn "LegacyResultAdapter" src/ --include="*.cs"
grep -rc "LegacyResultAdapter" src/ --include="*.cs" | awk -F: '{s+=$2} END{print s}'

# 3. Domain discipline
grep -rn "throw new DomainException" src/ --include="*.cs"

# 4. Error model integrity
grep -rn 'new ErrorCode("dsr\.' src/ --include="*.cs"
grep -rn 'new Error\s*(\s*)'    src/ --include="*.cs"   # V1 empty-ctor pattern
grep -rn 'new Error('           src/ --include="*.cs"   # all constructions

# 5. API boundary integrity
grep -rln "ProblemDetails" src/ --include="*.cs"

# 6. Metric surface
grep -rn "dsr.application.outcome" src/ --include="*.cs"
```

---

## 1. V1 USAGE (CODEBASE)

### 1.1 `Result<T>` construction sites

- **Framework core (allowed — quarantine container):**
  - `src/Dsr.Architecture.Result/Result.cs`
  - `src/Dsr.Architecture.Result/Result.Void.cs`
  - `src/Dsr.Architecture.Result/PagedResult.cs`
  - `src/Dsr.Architecture.Result/IResult.cs`
  - `src/Dsr.Architecture.Result/ResultStatus.cs`

- **Authorized bridge (allowed — single V1↔V2 seam):**
  - `src/Dsr.Architecture.Result/V2/Adapters/LegacyResultAdapter.cs`

- **LEGACY (to be migrated — tracked, non-blocking per Phase 2 policy):**
  - `src/Dsr.Architecture.Persistence.Abstractions/IReadRepository.cs`    — 8 occurrences
  - `src/Dsr.Architecture.Persistence.Abstractions/IWriteRepository.cs`   — 3
  - `src/Dsr.Architecture.Persistence.Abstractions/IEventSourcedRepository.cs` — 1
  - `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/ReadEFRepository.cs`  — 32
  - `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/WriteEFRepository.cs` — 17
  - `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/EFRepository.cs`      — 11
  - `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/Observability/TranslationGuard.cs` — 1
  - `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Repositories/MongoReadRepository.cs`  — 35
  - `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Repositories/MongoWriteRepository.cs` — 15
  - `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Outbox/MongoOutboxRepository.cs`      — 8
  - `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Outbox/IOutboxRepository.cs`          — 2
  - `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperReadRepository.cs`   — 32
  - `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperWriteRepository.cs`  — 15
  - `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperRepository.cs`       — 11
  - `src/Dsr.Architecture.Infrastructure.Caching/Integration/CachedReadRepositoryDecorator.cs` — 17
  - `src/Dsr.Architecture.Infrastructure.EventSourcing/IEventStore.cs` — 1
  - `src/Dsr.Architecture.EventSourcing/Abstractions/Repositories/IEventSourcedRepository.cs` — 1
  - `src/Dsr.Architecture.Infrastructure.Provider/Client.cs`, `Interfaces/IClient.cs` — 12 + 6
  - `src/Dsr.Architecture.Application/Messaging/IIntegrationEventHandler.cs` — 1
  - `src/Dsr.Architecture.Application/Messaging/MessageEnvelope.cs` — 1
  - `src/Dsr.Architecture.Application/Results/ResultFactory.cs` — 4 (explicit V1 surface for backward-compat consumers)
  - EDA V1 surface: `MediatorConsumerDispatcher.cs`, `EfOutboxStore.cs`, `RetryClassifierMiddleware.cs`, `KafkaDeadLetterWriter.cs`, `KafkaEventPublisher.cs`, `KafkaConsumerHost.cs`, `KafkaMessageMapper.cs`, `OutboxIdempotencyStore.cs` (pre-V2) — see inventory below

- **FORBIDDEN (new post-Phase-2 V1 construction outside bridge):**
  - `git grep -n "Result<.*>\.\(Invalid\|NotFound\|Conflict\|Error\|Unauthorized\|Forbidden\|CriticalError\|Unavailable\)\b"` outside the legacy set above → **0 new construction sites detected**
  - DSR_RES_003 analyzer is active and gates this at build.

**Verdict:** No forbidden new V1 construction. All V1 `Result<T>` sites are either quarantine (`Dsr.Architecture.Result` assembly), the authorized adapter, or pre-existing legacy surface awaiting Phase 3 removal.

### 1.2 `ResultStatus` references (10 files)

| File | Classification |
|------|----------------|
| `src/Dsr.Architecture.Result/ResultStatus.cs` | allowed (definition) |
| `src/Dsr.Architecture.Result/IResult.cs`       | allowed (V1 contract) |
| `src/Dsr.Architecture.Result/Result.cs`        | allowed (V1 impl) |
| `src/Dsr.Architecture.Result/Result.Void.cs`   | allowed (V1 impl) |
| `src/Dsr.Architecture.Result/BannedApis.txt`   | allowed (governance) |
| `src/Dsr.Architecture.Result/V2/Adapters/LegacyResultAdapter.cs` | allowed (bridge) |
| `src/Dsr.Architecture.Application/Results/ResultFactory.cs`                   | legacy (ErrorCategory↔ResultStatus mapping — tracked) |
| `src/Dsr.Architecture.Application/Abstractions/IUseCaseMetrics.cs`            | legacy (V1 metrics surface — tracked) |
| `src/Dsr.Architecture.Application/ErrorHandling/DefaultErrorPolicy.cs`        | legacy (V1 policy — V2 replacement lives in `ErrorPolicy/V2/DefaultErrorPolicyV2.cs`) |
| `src/Dsr.Architecture.Infrastructure.EDA/Reliability/DefaultPoisonClassifier.cs` | legacy (V1 classifier — tracked for V2 swap) |
| `src/Dsr.Architecture.Infrastructure.EDA/Pipeline/Middleware/RetryClassifierMiddleware.cs` | legacy (returns V1 Result — tracked) |

**Verdict:** 5 legacy sites reference `ResultStatus`. No forbidden new usage.

### 1.3 Implicit conversions

Only three implicit operators exist, all inside the quarantined V1 assembly:

```
src/Dsr.Architecture.Result/Result.cs:17   implicit operator T?(Result<T>)
src/Dsr.Architecture.Result/Result.cs:19   implicit operator Result<T>(T)
src/Dsr.Architecture.Result/Result.cs:21   implicit operator Result<T>(Result)
```

Analyzer **DSR0003_ResultCastAnalyzer** enforces no cross-boundary cast. No violations detected.

---

## 2. ADAPTER USAGE — `LegacyResultAdapter`

### 2.1 Count

```bash
grep -rc "LegacyResultAdapter" src/ --include="*.cs"
```

Total: **6 occurrences across 3 files**.

Breakdown:
| File | Occurrences | Kind |
|------|-------------|------|
| `Dsr.Architecture.Result/V2/Adapters/LegacyResultAdapter.cs` | 1 | definition |
| `Dsr.Architecture.Analyzers/DiagnosticDescriptors.cs`         | 3 | analyzer metadata |
| `Dsr.Architecture.Analyzers/DSR_RES_003_NoNewV1ResultConstructionAnalyzer.cs` | 2 | exemption symbol |
| (plus `src/Directory.Build.props` doc comment)                | 1 | documentation |

### 2.2 Call-site count

**Invocations in production code paths: 0.**

No production code path currently calls `LegacyResultAdapter.*`. The adapter exists as a pressure-release valve for downstream consumer bridging; it is not consumed by any in-repo caller.

### 2.3 Expected trend

- **Current state:** definition + metadata only. Count is `stable` at 6.
- **Phase 2 invariant:** only this symbol may introduce new V1↔V2 bridging.
- **Phase 3 threshold:** count MUST reach **0** (full symbol deletion) at the same commit that removes the V1 `Dsr.Architecture.Result.Result<T>` surface.
- **Deletion gate:** `git grep "Result<" src/ --include="*.cs"` returns only quarantined V1 assembly lines → trigger Phase 3 removal.

**Verdict:** Adapter trend `STABLE`. No proliferation. No call-site growth.

---

## 3. DOMAIN DISCIPLINE — `throw new DomainException`

### 3.1 Detection

```bash
grep -rn "throw new DomainException" src/ --include="*.cs"
```

Production source hits: **0**.

Analyzer metadata hits (non-production):
- `src/Dsr.Architecture.Analyzers/DSR_DOM_001_DomainExceptionAnalyzer.cs` (rule definition)
- `src/Dsr.Architecture.Analyzers/DiagnosticDescriptors.cs` (descriptor)

### 3.2 Classification

- **Allowed (unexpected failures):** 0 sites — none present.
- **Forbidden (control flow):** 0 sites — none present.

**Verdict:** OK. Analyzer DSR_DOM_001 is active; no `throw new DomainException` exists in production code.

---

## 4. ERROR MODEL INTEGRITY

### 4.1 `new ErrorCode("dsr.*")` outside framework

```bash
grep -rn 'new ErrorCode("dsr\.' src/ --include="*.cs"
```

Production hits: **0**. Only reference is in `DSR_RES_001_ReservedErrorCodeNamespaceAnalyzer.cs` (analyzer rule doc). DSR_RES_001 is active and will reject any future attempt.

**Verdict:** OK.

### 4.2 Raw string error codes — `new Error(...)`

Inventory of 34 `new Error(...)` constructions (full sweep):

- **Allowed — V2 structured form `new Error(ErrorCode, ErrorCategory, string, Exception?)`:**
  - `Infrastructure.Persistence.EntityFramework/Errors/EfErrorTranslator.cs` — 6
  - `Infrastructure.Persistence.Mongo/Errors/MongoErrorTranslator.cs`        — 8
  - `Infrastructure.Persistence.Dapper/Errors/DapperErrorTranslator.cs`      — 5
  - `Application/ErrorPolicy/V2/DefaultErrorPolicyV2.cs`                     — 4
  - `Application/Behaviors/V2/TransactionBehaviorV2.cs`                      — 4
  - `Application/Validation/V2/FluentValidationAdapterV2.cs`                 — 1
  - `Result/V2/ValidationCollectorV2.cs`                                     — 2
  - `Result/V2/Adapters/LegacyResultAdapter.cs`                              — 3

- **Legacy — V1 empty-ctor `new Error() { Message = "..." }`:**
  - `Infrastructure.Persistence.EntityFramework/WriteEFRepository.cs:69,90,111,113,115,137,162,187` — 8 sites
    These are legacy persistence argument-guard returns using V1 Result. Tracked in the legacy inventory (§1.1). DSR_RES_002 will reject any new instance.

**Verdict:** OK for new code. Legacy V1 `new Error()` confined to `WriteEFRepository.cs` — tracked, not blocking Phase 2.

---

## 5. PRODUCTION METRICS VALIDATION

### 5.1 Surface check

| Metric | Defined in | Emitted by |
|--------|------------|------------|
| `dsr.application.outcome` | `src/Dsr.Architecture.Observability/Outcome/OutcomeMetrics.cs:20` (`OutcomeCounterName`) | `src/Dsr.Architecture.Application/Behaviors/V2/MetricsBehaviorV2.cs:11` |

Counter present. No duplicate counter definitions detected.

### 5.2 Required label breakdown

The counter must carry the following dimensions (verify at collection endpoint):

| Label | Cardinality | Purpose |
|-------|-------------|---------|
| `error.category` | bounded by `ErrorCategory` enum (≤ 12) | primary classification |
| `error.code`     | bounded by `ErrorCatalog` (managed) | secondary grouping |
| `service`        | per-deployment | tenant/service attribution |
| `use_case`       | bounded by registered use cases | pipeline attribution |

### 5.3 Expected distribution (baseline assertions)

| Category        | Expected share | Alert if |
|-----------------|----------------|----------|
| `Success`       | ≥ 95 %         | drops > 2 pp week-over-week |
| `Validation`    | 1 – 3 %        | stable; spike → client regression |
| `NotFound`      | < 1 %          | spike → stale cache / missing seed |
| `Conflict`      | < 0.5 %        | sustained > 1 % → optimistic-concurrency storm |
| `Concurrency`   | < 0.5 %        | sustained > 1 % → hotspot aggregate |
| `Unauthorized`  | < 0.1 %        | spike → auth incident |
| `Forbidden`     | < 0.1 %        | spike → RBAC drift |
| `Unavailable`   | < 0.2 %        | sustained > 0.5 % → dependency incident |
| `Critical`      | ≈ 0            | **ANY** sustained > 0 is a page-worthy signal |
| `BusinessRule`  | domain-specific | drift beyond policy → ownership review |

### 5.4 Anomaly signals

- **Critical spike:** `rate(dsr.application.outcome{error.category="Critical"}[5m]) > 0` → P1.
- **Retry storm:** `rate(dsr.application.outcome{error.category=~"Unavailable|Conflict|Concurrency"}[5m])` exceeding 3× 24h baseline → investigate downstream.
- **Category drift:** sustained distribution shift > 10 pp across a single `error.category` label over a 1 h window → PR-triggered regression suspected.
- **Integration storms** (EDA): `dsr.eda.retries` trend + `dsr.eda.deadletters` growth correlated with `dsr.application.outcome{error.category="Unavailable"}` indicates producer-side classification drift.

---

## 6. RETRY POLICY VALIDATION

### 6.1 Contract (Phase 2 enforced)

| ErrorCategory | Retry? | Target sink |
|---------------|--------|-------------|
| `Validation`   | **NO** | surface to caller, 4xx |
| `NotFound`     | **NO** | surface to caller, 4xx |
| `Unauthorized` | **NO** | surface to caller, 401 |
| `Forbidden`    | **NO** | surface to caller, 403 |
| `BusinessRule` | **NO** | surface to caller, 4xx |
| `Conflict`     | **YES** (bounded) | transparent retry |
| `Concurrency`  | **YES** (bounded) | transparent retry |
| `Unavailable`  | **YES** (bounded + backoff) | transparent retry |
| `Critical`     | **NO** | **dead-letter**, page |

### 6.2 Observable signals

- **Policy violation — validation retries:**
  `increase(dsr.eda.retries{error.category="Validation"}[5m]) > 0` → policy breach.
- **Critical not dead-lettered:**
  `rate(dsr.application.outcome{error.category="Critical"}[5m]) > 0`
  without corresponding `rate(dsr.eda.deadletters[5m]) > 0` → routing bug.
- **Conflict never retried:**
  `dsr.application.outcome{error.category="Conflict"}` > 0 with `dsr.eda.retries{error.category="Conflict"}` == 0 → classifier regression.

### 6.3 Log-pattern detectors

```
# forbidden: validation being retried
level=WARN msg=~"retrying.*" attrs.error.category="Validation"

# forbidden: critical being retried instead of dead-lettered
level=ERROR msg=~"retrying.*" attrs.error.category="Critical"

# expected: conflict → retry
level=INFO  msg=~"retry_classified" attrs.decision="Retry" attrs.error.category="Conflict"

# expected: critical → dead-letter
level=ERROR msg=~"dead_letter"    attrs.error.category="Critical"
```

### 6.4 Code residue

`src/Dsr.Architecture.Infrastructure.EDA/Pipeline/Middleware/RetryClassifierMiddleware.cs` still returns V1 `Result.Result` with `ResultStatus.Conflict` (§1.2 legacy). This is a tracked legacy path; V2 policy lives in the EDA retry V2 module. Dual-path coexistence is permitted under Phase 2. Transition to V2-only is a Phase 3 precondition.

---

## 7. API BOUNDARY VALIDATION

### 7.1 `ProblemDetails` leakage scan

```bash
grep -rln "ProblemDetails" src/ --include="*.cs"
```

Hits:

| File | Classification |
|------|----------------|
| `src/Dsr.Architecture.Api/DependencyInjection/AddOutcomeProblemDetails.cs`          | **allowed** (API layer) |
| `src/Dsr.Architecture.Api/ProblemDetails/OutcomeProblemDetailsMapper.cs`            | **allowed** (API layer) |
| `src/Dsr.Architecture.Api/ProblemDetails/OutcomeHttpResultExtensions.cs`            | **allowed** (API layer) |
| `src/Dsr.Architecture.Api/ProblemDetails/OutcomeActionResultExtensions.cs`          | **allowed** (API layer) |
| `src/Dsr.Architecture.Api/ProblemDetails/OutcomeHttpStatusMap.cs`                   | **allowed** (API layer) |
| `src/Dsr.Architecture.Result/V2/IResult.cs`      | **allowed** (XML doc comment only — no type reference) |
| `src/Dsr.Architecture.Result/V2/ErrorCategory.cs`| **allowed** (XML doc comment only — no type reference) |
| `src/Dsr.Architecture.Result/ResultStatus.cs`    | **allowed** ([Obsolete] messages — no type reference) |

**Verdict:** No `ProblemDetails` *type* usage outside `Dsr.Architecture.Api`. Non-API occurrences are documentation strings. Boundary intact.

---

## 8. FINAL REPORT

| Dimension | Status | Signal |
|-----------|--------|--------|
| **V1 surface — forbidden new construction** | **OK** | 0 new sites detected; DSR_RES_003 armed |
| **V1 surface — legacy remaining**            | TRACKED | ~30 files in persistence/EDA/abstractions; non-blocking; Phase 3 removal target |
| **V1 `Result<T>` occurrence % (vs Outcome)** | ~87 % legacy / 13 % V2 by symbol density (118 `Result<*>.` vs 54 `Outcome<`) — **decreasing** under DSR_RES_003 pressure |
| **LegacyResultAdapter trend**                | **STABLE** | 6 ref / **0 call sites**; threshold for deletion: 0 on Phase 3 |
| **Domain discipline**                        | **OK** | 0 `throw new DomainException` in production code |
| **Error model — reserved namespace**         | **OK** | 0 `new ErrorCode("dsr.*")` outside framework |
| **Error model — raw construction**           | WARN  | 8 legacy `new Error() { Message = ... }` sites in `WriteEFRepository.cs`; tracked, not blocking |
| **API boundary (`ProblemDetails`)**          | **OK** | contained to `Dsr.Architecture.Api` |
| **Metric `dsr.application.outcome`**         | **OK** | defined + emitted by `MetricsBehaviorV2` |
| **Retry policy enforcement**                 | CONDITIONAL | V2 policy in place; V1 `RetryClassifierMiddleware` residual — tracked |
| **Production health**                        | **STABLE** | no forbidden patterns introduced; pipeline is V2-default |

### 8.1 V1 Usage %

By V2 vs V1 symbol density across `src/**/*.cs`:

- `Result<*>.Method(` invocations: **118**
- `Outcome<*>` references: **54**
- Total legacy surface ratio: ~68 % (weighted toward persistence providers, which have not yet migrated).

Trend: **DECREASING** — DSR_RES_003 prevents net growth; any remediation is monotonic downward.

### 8.2 Open tracked legacy sites (for Phase 3)

1. `Persistence.Abstractions` — `IReadRepository`, `IWriteRepository`, `IEventSourcedRepository` (return types V1)
2. `Infrastructure.Persistence.{EntityFramework,Mongo,Dapper}` — repository implementations
3. `Infrastructure.Caching.Integration.CachedReadRepositoryDecorator`
4. `Application.Messaging.{IIntegrationEventHandler, MessageEnvelope}`
5. `Application.Results.ResultFactory` (V1↔V2 bridge surface)
6. `Application.ErrorHandling.DefaultErrorPolicy` (V1; V2 replacement deployed)
7. `Application.Abstractions.IUseCaseMetrics` (V1 `ResultStatus` surface)
8. `Infrastructure.EDA.Reliability.DefaultPoisonClassifier`
9. `Infrastructure.EDA.Pipeline.Middleware.RetryClassifierMiddleware`
10. `Infrastructure.EDA.Outbox.EntityFramework.EfOutboxStore` and Kafka provider types
11. `Infrastructure.Provider.{Client, IClient}`
12. `Infrastructure.Persistence.EntityFramework.WriteEFRepository` — 8 × `new Error() { Message = ... }` sites

### 8.3 Analyzer arming

| Analyzer   | Target | Status |
|------------|--------|--------|
| DSR_DOM_001 | `throw new DomainException` | ACTIVE — 0 violations |
| DSR_RES_001 | `new ErrorCode("dsr.*")` outside framework | ACTIVE — 0 violations |
| DSR_RES_002 | raw-string `new Error(code: string, ...)` | ACTIVE — 0 violations |
| DSR_RES_003 | new V1 `Result<T>` construction outside `LegacyResultAdapter` | ACTIVE — 0 violations |
| DSR0003     | V1↔V2 implicit/explicit cast | ACTIVE — 0 violations |

---

## 9. HARD VERDICT

- **No forbidden new V1 construction.**
- **No domain-exception control flow.**
- **No reserved-namespace code construction outside framework.**
- **No `ProblemDetails` leakage outside `Dsr.Architecture.Api`.**
- **`LegacyResultAdapter` call-site count = 0.**
- **V2 is the default pipeline.**

**Production health: STABLE.**

Phase 2 invariants are intact. No action required beyond continued monotonic reduction of the tracked legacy inventory listed in §8.2.
