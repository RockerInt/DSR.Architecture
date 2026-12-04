# Outcome Telemetry Schema

RESULT-2026-Q2 — Observability Engineer deliverable.
**Status:** Ratified at Phase 1 (promoted from Phase 0 draft on 2026-04-20).
Authoritative source of the metric/log/activity shape for V2 outcomes.
Any change to this document requires an ADR and a bump of
`OutcomeMetrics.MeterVersion`.

## Metric: `dsr.application.outcome`

- **Instrument:** `Counter<long>`
- **Unit:** `{outcomes}` (one increment per handled outcome).
- **Description:** Count of Application-pipeline outcomes produced by the
  `IUseCaseBehavior<,>` chain that `IUseCaseDispatcher.SendAsync` runs. Emitted at
  exactly one seam (the outermost default behavior) to prevent double-counting. The
  Logging and Metrics behaviors emit the outcome log fields and the metric below.

### Tag set (bounded, closed catalog)

| Tag             | Source                                         | Cardinality       |
|-----------------|------------------------------------------------|-------------------|
| `request`       | `typeof(TRequest).FullName`                    | bounded by #commands/queries |
| `outcome`       | `"success" | "failure"`                        | 2                 |
| `category`      | `ErrorCategory` enum name or `"none"`          | 11                |
| `code`          | `ErrorCode` from closed catalog or `"none"`    | bounded (Phase 1 catalog ≈ 12) |

Tag values outside the closed catalog are **rejected** at the boundary to
keep cardinality bounded. Enforced by `DSR_RES_001` once shipped.

## Log schema (structured fields at pipeline emission)

| Field             | Type   | Present when     | Notes                                 |
|-------------------|--------|------------------|---------------------------------------|
| `request`         | string | always           | Request type full name                |
| `correlationId`   | string | always           | Inherited at ingress; never fabricated |
| `outcome`         | string | always           | `success` / `failure`                 |
| `errorCategory`   | string | outcome=failure  | `ErrorCategory` enum name             |
| `errorCode`       | string | outcome=failure  | Catalog `ErrorCode`                   |
| `errorMessage`    | string | outcome=failure  | Human-readable, short, PII-free       |
| `durationMs`      | double | always           | Wall-clock pipeline duration          |

## OTel Activity tags

On the pipeline activity span:

- `dsr.outcome` = `success` | `failure`
- `dsr.error.code` = catalog code (only on failure)
- `dsr.error.category` = category (only on failure)

No span attribute carries message text. Logs carry messages; spans carry
categorical data only.

## Schema governance

- This document is ratified by ARCHITECT before Phase 1 code hits `main`.
- Any new tag or field requires a bump of the schema version and an ADR.
- The catalog of valid `ErrorCode` / `ErrorCategory` values is the source
  of truth; tag values outside the catalog are a CODE AUDITOR veto.
