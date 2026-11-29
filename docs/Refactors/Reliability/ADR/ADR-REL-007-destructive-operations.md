# ADR-REL-007: Destructive operations and cross-provider write semantics

- **Status:** Proposed (Phase A draft). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
- **Date:** 2026-11-29
- **Recovery program:** docs/Refactors/Reliability/
- **Defects:** REL-006, REL-007, REL-017
- **Affected packages:** Persistence.Abstractions (documentation of contract), Persistence.EntityFramework, Persistence.Mongo, Persistence.Dapper
- **Public-API impact:** Semantic changes on `IWriteRepository.RemoveAsync(spec)` (one vs all), `RemoveRangeAsync`, `RemoveByIdAsync` (missing id), and Mongo `IUnitOfWork.SaveChangesAsync`. An optional explicit `RemoveAllAsync` is NOT proposed (YAGNI).
- **ApiCompat classification:** Signatures unchanged; semantic change, so a major version for Persistence.Abstractions (published 1.0.7) is required under E.1/E.3 via §R.1.
- **Must land before 2.0:** Yes.

## Evidence (EXECUTED)
- Null criteria: Dapper and Mongo `RemoveRangeAsync` empty the table/collection; Mongo `RemoveAsync` deletes an arbitrary document.
  EF rejects null criteria (REL-007).
- `RemoveAsync(spec)` matching two rows: EF removes 1 (deferred), Dapper removes 2 (immediately).
- Ordering when both OrderBy and OrderByDescending are set: EF DESC (STATIC), Dapper ASC (REL-006).
- Mongo `SaveChangesAsync` returns 1 and does not commit (REL-017).

## Decisions proposed
1. **Null or empty criteria** on any destructive operation → `Validation` failure on every provider. EF already does this.
   No unrestricted-delete API is added. Consumers who need truncation use their provider directly.
2. **`RemoveAsync(spec)`** removes **every** matching aggregate. **`RemoveRangeAsync`** becomes an alias with the same semantics, and
   one of the two is a candidate for the ISP split. `RemoveByIdAsync` on a missing id → `NotFound` everywhere.
3. **Deferred vs immediate:** writes participate in the unit of work on every provider. Dapper joins the UoW transaction instead of
   autocommitting. "Deferred until SaveChanges" is the contract.
4. **Mongo `SaveChangesAsync`** commits the active transaction (`CommitTransactionAsync`). Without a transaction it is a no-op that
   returns 0. The ISSUE-B6 test that asserts the old behavior is inverted.
5. **A spec with both OrderBy and OrderByDescending** is invalid. `Specification` throws on the second call, or providers reject it
   with a Validation failure. Recommended: provider-side rejection (no Domain change).

## Consequences
This is a Cardinal Rule 4 parity suite for every write operation. Existing consumer code that relies on EF's remove-first or
Mongo's no-commit behavior changes, so the release notes must call it out.
