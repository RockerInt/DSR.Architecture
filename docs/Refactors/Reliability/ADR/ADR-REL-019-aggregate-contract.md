# ADR-REL-019: Aggregate contract (Validator is not public state; provider constraints, Version, audit, conventions)

- **Status:** Proposed (2026-12-02 draft, from deep review 2026-12 decision D3). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
- **Maintainer resolution C11 (2026-12-02, `docs/Reviews/2026-12-DeepReview/DECISIONS.md` §3 item 13):** ADR-REL-017 and ADR-REL-019 are accepted together and implemented in one FeatureSpec. Status stays Proposed.
- **Date:** 2026-12-02
- **Recovery program:** docs/Refactors/Reliability/
- **Defects / candidates:** REL-022 (serialization part), CAND-212, CAND-308, CAND-217; review IMP-304, AIX-601, DEBT-304.
- **Affected packages:** Domain (published 1.0.6), Result (`ValidationCollector`, never published), Persistence.EntityFramework,
  Persistence.Mongo, Persistence.Dapper, Infrastructure.Caching (constraints only).
- **Public-API impact:** Breaking for Domain (`AggregateRoot<TId>.Validator` visibility; `IEntity` audit setters). Generic
  constraints change in the three providers (CLAUDE.md §E.1: constraints are part of the surface).
- **ApiCompat classification:** Breaking (Domain major, 2.0 via §R.1). Provider constraint relaxation is source-compatible for
  callers but is a signature change on public generic types: breaking under ApiCompat.
- **Must land before 2.0:** Yes. After 2.0 it would force a 3.0 (§R.7).

## Relation to ADR-REL-004 and CLAUDE.md §R.6
- ADR-REL-004 lists option C ("stop exposing `Validator` as public state on `AggregateRoot`") and recommends B now with C as a
  separate §R.6 decision. **This ADR is that decision.** It supersedes only ADR-REL-004's "Track C as the §R.6 decision" line.
  ADR-REL-004's key-derivation decision and option B (cacheable types have a serialization contract) are unchanged and still needed:
  option C removes the self-cycle, but caching aggregates still requires an explicit contract.
- §R.6 lists two rules under review. This ADR changes the first (`Validator` exposed on `AggregateRoot`) and narrows the second
  (mandatory `AggregateRoot<TId>` inheritance) for providers only: see decision 2. On acceptance, CLAUDE.md §R.6, §E.4 and the
  Known Architectural Debt line "Mandatory `AggregateRoot<TId>` inheritance" need a maintainer edit. This ADR does not edit them.
- §E.4 "Validation uses `Validator.Against`" stays true: aggregates still validate through `Validator.Against`, from inside the type.

## Evidence
- STATIC: `Domain/Aggregates/AggregateRoot.cs:34` `public ValidationCollector Validator { get; private set; }`;
  `Result/Validation/ValidationCollector.cs:17` `public ValidationCollector Against => this` (self-cycle).
- EXECUTED (REL-022): System.Text.Json fails on any aggregate because of that cycle; the cache decorator returns
  `Failure(Errors=null)` and the shared breaker opens for every aggregate.
- EXECUTED (CAND-212): `ValidationCollector` never resets; one failed validation poisons every later `Validate()` on that instance.
- EXECUTED (AIX-601, E1–E3): every R7 agent had to `Ignore(x => x.Validator)` / `Ignore(x => x.DomainEvents)` in EF model building.
- STATIC (IMP-304 a, counted 2026-12-02 with `grep -E '^\s*where .*[^I]AggregateRoot<'`): `where` clauses constraining on the
  concrete `AggregateRoot<…>` in providers: EF 97 (17 files), Mongo 6 (4 files), Dapper 6 (4 files); 109 in total (the review's
  103 used a different pattern). `Persistence.Abstractions` already constrains on `IAggregateRoot<TId>`.
- EXECUTED (CAND-308): `Mongo/Abstractions/MongoEntity.cs:52` `public new int Version { get; set; }` and `IMongoEntity.cs:24` hide
  `AggregateRoot.Version` (`AggregateRoot.cs:22`); `IncrementVersion()` (`:49`) is ignored on Mongo, unlike EF.
- STATIC (IMP-304 c): `Domain/Entities/IEntity.cs:12-27` public `{ get; set; }` on `Id`, `Enable`, `CreateDate`, `ModifyDate`; the
  TODO at `:3` already asks for an `IAuditable` split. CAND-217: writing `IEntity.Id` makes the `Entity<TId>.Id` getter throw.

## Options
- **A. Keep `Validator` public; add `[JsonIgnore]`.** Fixes STJ only; Mongo/EF/Newtonsoft-style serializers and agents still see it
  as state. Rejected.
- **B. Keep public; ship conventions only (IMP-304 d).** Every consumer must remember to apply them. Rejected as the only measure.
- **C. `Validator` becomes `protected`; validation outcome is reached through `Validate()`.** Recommended.

## Decision proposed
1. **`AggregateRoot<TId>.Validator` becomes `protected`** (still `ValidationCollector`, still `Validator.Against…` inside the
   aggregate). `public Outcome Validate()` stays. `Validate()` returns the accumulated outcome **and resets the collector** (fixes
   CAND-212; the reset semantic is the behavioral change named in the release notes).
2. **Providers constrain on `IAggregateRoot<TId>`** wherever the implementation needs only the interface (IMP-304 a). Where a
   provider needs `Version` or domain events, the members move to `IAggregateRoot<TId>` (read-only) rather than keeping the concrete
   constraint. Inheriting `AggregateRoot<TId>` stays the documented default; it stops being a compile-time requirement of providers.
3. **One `Version`:** delete Mongo's `new Version` (`MongoEntity.cs:52`, `IMongoEntity.cs:24`); every provider reads and increments
   the base `Version` (CAND-308, Cardinal Rule 4).
4. **Audit properties move to `IAuditable`** with non-public setters, set by the providers' unit of work; `IEntity.Id` loses its
   public setter (CAND-217).
5. **Conventions ship with the providers:** EF `modelBuilder.ApplyDsrAggregateConventions()` and a Mongo class-map convention that
   unmap `Validator` (redundant after 1, kept for defense) and `DomainEvents` for every key type. The builders apply them by default.

## Consequences
- Packages: Domain 2.0.0 (major), Result (collector reset), EF/Mongo/Dapper (constraints, conventions), Caching (constraints if any).
- Release notes: `Validator` no longer public; `Validate()` resets; audit setters removed; Mongo `Version` unified.
- Tests (§R.5): failing-first STJ round-trip of an aggregate (REL-022 part) and the CAND-212 repro; a Cardinal Rule 4 conformance
  row "Version increments on update" for EF, Mongo and Dapper through the real container and Testcontainers; a reflection test that
  no provider public type constrains on the concrete `AggregateRoot<>`.
- Owning work: a new Domain-level FeatureSpec (review FS-DR-07 scope) plus WP-08 (Mongo Version) and WP-12 (cache, with ADR-REL-004 B).
- §R.3 is respected: nothing is removed; a member's visibility changes.

## Open questions
1. Does any shipped framework code read `aggregate.Validator` from outside the type? (STATIC grep on 2026-12-02 found none in `src/`
   outside `AggregateRoot.cs`.)
2. `IAuditable` setters: `internal` + `InternalsVisibleTo` providers, or `protected internal` methods? The former couples packages.
3. Should `Validate()` reset, or should a new `ValidateAndReset()` be added (surface growth, Tier 1)? Recommended: reset in `Validate()`.
