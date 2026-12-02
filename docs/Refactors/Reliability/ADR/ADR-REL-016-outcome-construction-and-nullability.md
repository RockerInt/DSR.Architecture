# ADR-REL-016: Outcome construction, JSON round-trip and `Value` nullability

- **Status:** Proposed (2026-12-02 draft, from deep review 2026-12 decision D2). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
  The maintainer approved the D2 direction on 2026-12-02 as separate ADRs to be accepted together (ADR-REL-014 … 018); acceptance is recorded jointly.
- **Date:** 2026-12-02
- **Recovery program:** docs/Refactors/Reliability/
- **Defects / candidates:**
  - CAND-101 (CRITICAL, EXECUTED, XCHK-A A1): a failed `Outcome` deserializes as success.
  - CAND-118 (LOW as a defect, HIGH as an AI hazard AIX-605): `new Outcome<T>()` is a success.
  - Related: REL-046 (`default(Outcome<T>)` is a failure with `Errors == null`) and CAND-104 (`PagedOutcome<T>` lacks `Failure(IReadOnlyList<Error>)`).
- **Affected packages:** Result (**never published**, Baseline.md §7; repo version 1.0.0). Every package that serializes an Outcome
  (Caching, the EDA idempotency store, Api) is affected in behavior only.
- **Change level:** §B L3 (public surface change on the leaf package).
- **Public-API impact:** **Breaking** for the unreleased surface. Three public constructors are removed; one attribute and one
  converter are added; deserialization semantics change.
- **ApiCompat classification:** Removal plus behavior change on a never-published package. No 1.x obligation (§R.1). The removed
  members are in `PublicAPI.Unshipped.txt`, not `Shipped`.
- **Must land before 2.0:** Yes. Result is a leaf package that every consumer references; after 2.0 this becomes a 3.0 change.

## Context and evidence

- STATIC: public parameterless constructors that build a **success**:
  - `Outcome.cs:41-47` (`Outcome<T>()`);
  - `Outcome.NonGeneric.cs:33-38` (`Outcome()`);
  - `Paging/PagedOutcome.cs:44-51` (`PagedOutcome<T>()`).
  - The comment at `Outcome.cs:40` says they exist "for serializer round-trip".
- STATIC: they are declared in `PublicAPI.Unshipped.txt:90,107,172`. `PublicAPI.Shipped.txt` is empty. No code in `src/` calls them (grep).
- EXECUTED (XCHK-A A1): serialize `Outcome<T>.Failure(...)` with reflection-based System.Text.Json, then deserialize. The result is
  `IsSuccess=True` with `Errors=[]`. STJ calls the success constructor, and the get-only `[JsonInclude]` properties
  (`Outcome.cs:19-26`) are not written back. The shipped `OutcomeJsonSerializerContext` (`OutcomeJsonSerializerContext.cs:12-31`)
  throws on every Outcome deserialization: the private constructor and the `[JsonInclude]` members are not visible to the
  source generator.
- STATIC: `default(Outcome<T>)` has `_initialized = false`, `IsSuccess = false` and `Errors == null` (REL-046). Code that iterates
  `Errors` throws `NullReferenceException`.
- STATIC: `IsSuccess` (`Outcome.cs:29`) carries no nullability attribute, so `outcome.Value` after `if (outcome.IsSuccess)` still
  warns CS8602/CS8604. Agents and consumers add `!`, which hides real nulls (AIX-605).
- Language constraint (STATIC; confirm at implementation): a C# struct always has an accessible parameterless construction.
  Deleting the declared constructor makes `new Outcome<T>()` compile to `default(Outcome<T>)`. A declared parameterless struct
  constructor must be public (CS8958). So "removing" the constructor turns `new Outcome<T>()` from a success into REL-046's
  failure without errors. This ADR therefore has to fix REL-046 in the same change.

## Options considered

- **JSON:**
  - (a) Keep the constructor and add `[JsonConstructor]` on a non-public parameterized constructor. The source generator cannot use
    non-public constructors, so source-generated contexts still fail.
  - (b) **A `JsonConverterFactory` for the three Outcome shapes, attached with `[JsonConverter]` on each type (proposed).** It works
    for reflection and source-generated contexts alike, validates invariants on read, and keeps construction routed through
    `Success`/`Failure`.
  - (c) DTO types plus mapping. This adds public types and makes the caller do the work.
- **Parameterless construction:**
  - (a) Keep it as a success. This is the root cause of CAND-101 and CAND-118.
  - (b) **Delete it and define `default` as a well-formed failure (proposed).**
  - (c) Make the Outcomes classes instead of structs. That is a larger break, it allocates on every call, and it is out of proportion.

## Decision proposed

1. Delete the three public parameterless constructors. Remove their lines from `PublicAPI.Unshipped.txt` in the same PR (RS0017
   otherwise fails `result-surface-freeze.yml`).
2. **Uninitialized is a failure with one error.** When `_initialized` is false, `Errors` returns a single cached
   `Error(ErrorCatalog.CriticalUninitialized, ErrorCategory.Critical, "Outcome was not created through Success/Failure (default or new()).")`.
   This holds for `Outcome`, `Outcome<T>` and `PagedOutcome<T>`, and it closes REL-046 invariant I1: failure ⇒ at least one error.
   `CriticalUninitialized = new("dsr.critical", "uninitialized")` is a new catalog entry beside `CriticalUnknown`
   (`ErrorCatalog.cs:30`). Reusing `CriticalUnknown` is the fallback if no new code is wanted.
3. **JSON:** an internal `OutcomeJsonConverterFactory` is applied with `[JsonConverter(typeof(OutcomeJsonConverterFactory))]` on
   each type.
   - Wire shape: `{ "isSuccess": bool, "value"|"items"+"page": …, "errors": [...], "correlationId": "…" }`.
   - On read it calls `Success`/`Failure`.
   - `isSuccess=false` with an empty or missing `errors` list throws `JsonException`, and so does `isSuccess=true` with errors.
   - The `[JsonInclude]` attributes are removed.
   - `OutcomeJsonSerializerContext` keeps its `[JsonSerializable]` list, and a round-trip test covers each entry.
4. **Nullability:**
   - `Outcome<T>.IsSuccess` gets `[MemberNotNullWhen(true, nameof(Value))]`.
   - `PagedOutcome<T>.IsSuccess` gets `[MemberNotNullWhen(true, nameof(Value))]`; `Items` is already non-null.
   - `IsFailure` gets `[MemberNotNullWhen(false, nameof(Value))]` on `Outcome<T>`.
   - To make the annotation true, `Outcome<T>.Success(T value)` rejects `null` for reference-type `T` with
     `ArgumentNullException`, as `PagedOutcome<T>.Success` already does (`PagedOutcome.cs:63-64`). See open question 1.
5. **Analyzer:** `DSR_RES_004` (error) flags `new Outcome()`, `new Outcome<T>()`, `new PagedOutcome<T>()` and
   `default(Outcome…)` in consumer code (deep review 06 §6 row 3, FS-DR-03).

## Consequences

- **PublicAPI files:** `PublicAPI.Unshipped.txt` loses three constructor lines and gains the attribute-bearing members as RS0016
  requires. Shipped stays empty until the first Result release. The signed-off surface change goes through
  `result-surface-freeze.yml` in the same PR (CLAUDE.md, Commands).
- **Behavior:**
  - A deserialized failure stays a failure.
  - Malformed payloads fail loudly.
  - `default`/`new()` is a Critical failure with one error instead of a success or a null list.
  - Callers that relied on `new Outcome<T>()` as a success get a failure. There are none in `src/`; consumers learn it from the
    release notes and DSR_RES_004.
- **Tests (§R.5):**
  - The CAND-101 and CAND-118 repros (imported by FS-REL-01c with `KnownDefect`) fail first, then pass.
  - Round-trip tests for success and failure of each shape run in reflection mode and through `OutcomeJsonSerializerContext`.
  - A test pins the malformed-payload rejection.
  - A test asserts the I1 invariant for `default`.
  - A compile-time nullability test (a warning-as-error project) proves no CS8602 after `IsSuccess`.
- **Owner:** WP-15 (FS-REL-15-FAILURE-VISIBILITY), which already owns REL-046. CAND-104 (`PagedOutcome<T>.Failure(IReadOnlyList<Error>)`)
  is added in the same WP as an additive member.
- **Release notes:** the Result section (first release) states the wire shape as a contract (event-contract-stability: a cached or
  queued Outcome is wire data).

## Open questions

1. `Outcome<string?>.Success(null)`: reject it (proposed; it keeps `[MemberNotNullWhen]` honest), or allow it and annotate
   `Value` only for `T : notnull`?
2. Wire casing: camelCase (Web defaults, consistent with the Provider fix for CAND-201), or the property names as declared?
   Proposed: camelCase, with case-insensitive reading.
