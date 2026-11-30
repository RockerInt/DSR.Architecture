# ADR-REL-009: Outcome V1/V2: record of fact (not proposed)

- **Status:** Proposed (Phase A draft). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
- **Date:** 2026-11-29
- **Recovery program:** docs/Refactors/Reliability/
- **Defects:** none
- **Affected packages:** Result
- **Public-API impact:** None.
- **ApiCompat classification:** N/A.
- **Must land before 2.0:** N/A.

## Record
H5 is **REJECTED**:

- The V1 result surface no longer exists in `src/`.
- `BannedApis.txt:1-6` records its deletion.
- There is no `LegacyResultAdapter`, `DomainError` type or `DSR_RES_003`.
- Only Outcome V2 exists: `Outcome`, `Outcome<T>`, `Error`, `ErrorCatalog`, `PagedOutcome`.

Recovery therefore targets V2 only, and there is no flag or V1 path to retire. This ADR is **not proposed** for acceptance. It exists
only to close §A7's question.

Two follow-ups:
- Stale references to V1 in `src/Directory.Build.props:19-24` and `src/Dsr.Architecture.Domain/README.md:13-14` are L0 hygiene,
  handled in WP-17 (claims alignment).
- The V2 defect `default(Outcome<T>)` (REL-046) is handled in WP-15.
