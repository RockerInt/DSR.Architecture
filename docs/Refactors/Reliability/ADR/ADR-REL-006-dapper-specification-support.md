# ADR-REL-006: Dapper specification support: full translation vs explicit subset

- **Status:** Proposed (Phase A draft). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
- **Date:** 2026-11-29
- **Recovery program:** docs/Refactors/Reliability/
- **Defects:** REL-004, REL-015, REL-016
- **Affected packages:** Infrastructure.Persistence.Dapper
- **Public-API impact:** Behavior change: unsupported expressions throw `NotSupportedException` translated to `dsr.spec.translation_failed`, instead of returning wrong rows.
- **ApiCompat classification:** Non-breaking signature; semantic change (wrong → explicit failure) = defect fix under §R.2.
- **Must land before 2.0:** Yes (unpublished package).

## Evidence (EXECUTED)
- `!x.Flag` returns the true rows on PostgreSQL and SQLite, and errors on SQL Server.
- `x.Discount != null` returns 0 rows.
- Captured variables throw `NotSupportedException` (REL-004/015).
- `CountAsync` rejects plain specs (REL-016).

## Options
1. **Full LINQ-to-SQL translation.** Large, and duplicates EF Core.
2. **Explicit, documented subset**, with everything else rejected up front:
   - Supported: member access; comparisons with constants or **evaluated** closures/members; `==`/`!=` null as `IS [NOT] NULL`;
     `&&`, `||`, `!`; bare boolean members as `col = TRUE`; `string.StartsWith/EndsWith/Contains`; `Enumerable.Contains` over
     captured collections as `IN`; nullable `.HasValue/.Value`; enums.
   - Anything else is rejected before any SQL runs, with `NotSupportedException` translated to `dsr.spec.translation_failed/Validation`.
3. **Delegate to a third-party translator.** Adds a dependency and its own semantics.

## Recommendation
- **Option 2.**
- Every supported construct is in the shared expression corpus and runs against SQL Server, PostgreSQL and SQLite.
- `CountAsync`/`AnyAsync` accept any spec (`SELECT COUNT(*) … WHERE`).
- MySQL/Oracle (enum values only, no implementation) are decided in ADR-REL-010.
