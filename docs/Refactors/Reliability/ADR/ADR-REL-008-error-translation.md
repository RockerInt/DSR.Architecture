# ADR-REL-008: Per-dialect error translation and transient classification

- **Status:** Proposed (Phase A draft). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
- **Date:** 2026-11-29
- **Recovery program:** docs/Refactors/Reliability/
- **Defects:** REL-008, REL-009, REL-037 (category loss); resolves FS-ARCH-C-02 (reflection)
- **Affected packages:** Persistence.EntityFramework, Persistence.Dapper, Application (`TransactionBehavior`)
- **Public-API impact:** None for signatures. Translated categories change (wrong → correct): defect fix.
- **ApiCompat classification:** Non-breaking.
- **Must land before 2.0:** Yes (FS-ARCH-C-02 expiry 2027-02-28).

## Evidence (EXECUTED)
- A PostgreSQL unique violation becomes `unknown/Critical` in both EF and Dapper. SQL Server is correct.
- Connection refused becomes `unknown/Critical` on SQL Server and PostgreSQL, in both EF and Dapper.

## Options
1. **Per-dialect translator strategies** behind an internal `IDbErrorClassifier`.
   - SQL Server: `SqlException.Number` via a typed reference to Microsoft.Data.SqlClient, which removes the FS-ARCH-C-02 reflection.
   - PostgreSQL: `PostgresException.SqlState` (23505 unique, 23503 FK, 40001/40P01 serialization/deadlock, 57014 cancel).
   - Generic fallback: `DbException.IsTransient`.
   - Each is selected by exception type, with `DbUpdateException.InnerException` unwrapped.
2. **One translator using `DbException.SqlState` everywhere.** SqlClient does not populate SqlState reliably.

## Recommendation
- Option 1, shared by EF and Dapper (internal helper, one implementation per dialect, no new public type).
- Transient set: connection failures (SQL 53, 233, 10053/10054/10060, 18456 excluded; Npgsql `NpgsqlException.IsTransient`),
  timeouts (`-2`, 57014 excluded as cancel), deadlocks (1205, 40P01), serialization failures (40001).
- `TransactionBehavior` keeps the translated `Error` instead of mapping it to `CriticalUnknown`.
- Per-dialect conformance tests: unique, FK, concurrency, connection failure, timeout, deadlock, cancellation.
  The provider half of FS-CONF-D is absorbed here.
