# Outcome Conformance Matrix

RESULT-2026-Q2 — Phase 1 INFRASTRUCTURE ENGINEER deliverable.
This is the authoritative truth-table the three provider translators
(`EfErrorTranslator`, `MongoErrorTranslator`, `DapperErrorTranslator`)
are asserted against by
`tests/Dsr.Architecture.Persistence.Conformance.Tests/OutcomeParityTests.cs`.

Cross-provider parity on `(ErrorCode, ErrorCategory)` is Cardinal Rule 4
(`CLAUDE.md §C`). Adding a logical failure requires updating this table,
the three translators, and the conformance test.

## 1. Cross-provider parity table

| Logical failure | EF Core trigger | MongoDB trigger | Dapper / ADO.NET trigger | `ErrorCode` | `ErrorCategory` |
|---|---|---|---|---|---|
| Optimistic concurrency | `DbUpdateConcurrencyException` | `ConcurrencyConflictException` (framework wrapper) | n/a at Phase 1 (manual detect) | `dsr.persistence.concurrency` | `Concurrency` |
| Unique-index / PK violation | `DbUpdateException → SqlException.Number ∈ {2627, 2601}` | `MongoWriteException` `WriteError.Code == 11000` (incl. `MongoBulkWriteException`) | `SqlException.Number ∈ {2627, 2601}` | `dsr.persistence.unique_violation` | `Conflict` |
| Transient / retryable | `SqlException.Number ∈ {-2, 1205, 49920, 40613, 10928, 10929, 4060}` | `MongoConnectionException` / `MongoExecutionTimeoutException` / `MongoCommandException.Code ∈ {11600, 11602, 189, 91, 7, 6, 89, 64, 133}` | `SqlException.Number ∈ {-2, 1205, 49920, 40613, 10928, 10929, 4060}` | `dsr.persistence.transient` | `Unavailable` |
| Other driver-level failure | `DbException` (non-matched) | `MongoException` (non-matched) | `DbException` (non-matched) | `dsr.persistence.unknown` | `Critical` |
| Cancellation | `OperationCanceledException` (rethrown) | `OperationCanceledException` (rethrown) | `OperationCanceledException` (rethrown) | — (never translated) | — |

Every row MUST produce the exact `(Code, Category)` listed, regardless of
provider. The conformance test iterates this table programmatically.

## 2. Excluded from Phase 1 matrix (deferred)

- Npgsql-specific SQLSTATE mapping (Dapper row) — Phase 1 maps everything
  except SqlException to `dsr.persistence.unknown / Critical`. Phase 2
  extends Dapper's translator with SQLSTATE classification when the
  Postgres consumer base justifies the surface.
- Sqlite-specific constraint codes — same deferral rationale.
- Mongo causally-consistent read concern failures — Phase 1 treats them
  as unknown/critical; Phase 2 adds a discrete category once the
  consumer retry loop for read-concern exists.

## 3. Governance

- **Cardinal Rule 4 invariant:** any change to this table is a T3 (public
  surface) change because it alters the wire `(Code, Category)` that
  downstream retry policies and ProblemDetails mappers pivot on.
- **Adding a row:** requires ADR, ARCHITECT sign-off, and a bump of the
  metric schema version in `docs/Observability/OutcomeTelemetrySchema.md`.
- **Removing a row:** breaking change; only permitted at a major bump
  with a removal entry in `DEPRECATIONS.md`.
