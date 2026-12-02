# ADR-REL-018: Typed aggregation as pure data, provider parity, EF Core out of Domain.Specifications

- **Status:** Proposed (2026-12-02 draft, from deep review 2026-12 decision D2). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
  The maintainer approved the D2 direction on 2026-12-02 as separate ADRs to be accepted together (ADR-REL-014 … 018); acceptance is recorded jointly.
- **Maintainer resolution C9 (2026-12-02, `docs/Reviews/2026-12-DeepReview/DECISIONS.md` §3 item 11):** the removal version of the obsolete analytics API is **3.0.0**. When this ADR is accepted, CLAUDE.md §E.6 and `DEPRECATIONS.md` are updated in the same PR (CLAUDE.md §R.2). Status stays Proposed.
- **Date:** 2026-12-02
- **Recovery program:** docs/Refactors/Reliability/
- **Defects / candidates:**
  - CAND-305 (HIGH, EXECUTED, XCHK-B B11) = DEBT-303 = AIX-607.
  - IMP-305.
  - CORRECTNESS-003 (Known Architectural Debt "`Domain.Specifications -> EF Core`").
  - Known Debt "Three coexisting analytics APIs" (SIMPLIFICATION-001).
  - Related: REL-050 (EF grouped analytics overload binding, WP-19), REL-006, ADR-REL-012 §"Open release questions".
- **Affected packages:** Domain.Specifications (published 1.0.5), Persistence.EntityFramework (published 1.0.5),
  Persistence.Mongo (published 1.0.7), Persistence.Dapper (never published).
- **Change level:** §B L3, in Cardinal Rule 2 and 4 territory: this ADR **removes** a violation of each.
- **Public-API impact:** **Breaking** for Domain.Specifications:
  - `IAggregationSpecification.ExecuteAsync(IQueryable<…>)` is removed;
  - the public `TypedAggregationDispatcher` is removed;
  - the package drops its `Microsoft.EntityFrameworkCore` dependency.

  **Behavioral** for Mongo and Dapper: typed aggregation specifications start working instead of failing.
- **ApiCompat classification:** Major version for Domain.Specifications (2.0 under §R.1). ADR-REL-012 left the choice open: "do it
  in 2.0 only if the ISP split of `IReadRepository` also lands there; otherwise carry it to 3.0". Decision D2 chooses **2.0**,
  independent of the ISP split (see Conflicts).
- **Must land before 2.0:** Yes. The `[Obsolete]` on `IAnalyticsSpecification` points to replacements that fail on two of three providers.

## Context and evidence

- STATIC: `Domain.Specifications.csproj:33` references `Microsoft.EntityFrameworkCore` 10.0.3. Seven files use it:
  - `Aggregations/{Any,Avg,Count,Max,Min,Sum}Specification.cs`;
  - `Aggregations/TypedAggregationDispatcher.cs:3`.
  
  For example, `SumSpecification.ExecuteAsync` (`SumSpecification.cs:26`) calls `EntityFrameworkQueryableExtensions.SumAsync`.
- STATIC: the contract is `IAggregationSpecification<TId,TAggregate,TResult>.ExecuteAsync(IQueryable<TAggregate>, CancellationToken)`
  (`Interfaces/IAggregationSpecification.cs:21`). Execution therefore lives in the spec, bound to EF's async `IQueryable` operators.
  EF calls it directly (`EF/CompiledQueries/AutoCompiledSpecificationExecutor.cs:172-182`).
- STATIC: the spec already carries pure data for most of what a provider needs: `protected abstract Selector`
  (`SumSpecification.cs:23`), and `AggregationDefinition` (`AggregationDefinition.cs:9-27`: `Type`, `Selector`, `Alias`) exists.
- EXECUTED (XCHK-B B11): `CountSpecification`/`SumSpecification` work on EF. On Mongo and Dapper they fail at runtime with a `Validation`
  error that asks for the obsolete interface:
  - `MongoReadRepository.cs:201-207` ("Scalar operation requires an analytics specification.");
  - `DapperReadRepository.cs:172-178` ("Specification must be IAnalyticsSpecification.").
- STATIC: `IAnalyticsSpecification` (`Interfaces/IAnalyticsSpecification.cs:12`) and `AnalyticsSpecification` (`AnalyticsSpecification.cs:13`)
  are `[Obsolete("… Will be removed in V15.")]`.
  - `DEPRECATIONS.md` has **no entry** for them (grep: 0 matches for "Analytics"). Cardinal Rule 5 requires one.
  - "V15" is an internal roadmap label, not a package version. CLAUDE.md §E.6 repeats "removal: V15".

## Options considered

1. **Keep execution in the spec and add Mongo and Dapper overloads beside the EF one.** This is rejected: it puts two more providers
   into Domain.Specifications (Cardinal Rule 2).
2. **Remove the typed specs and keep `IAnalyticsSpecification`.** This is rejected: it reverses a deprecation that consumers were told
   to follow, and §R.3 forbids removing the capability.
3. **Pure-data specs with provider evaluators (proposed).** It is the same shape as `ISpecification` itself: the spec describes and
   the provider executes.

## Decision proposed

1. **Pure data in Domain.Specifications:**
   - `IAggregationSpecification<TId,TAggregate,TResult>` exposes `AggregationDefinition Aggregation { get; }`, with `Type`, `Selector`
     (a `LambdaExpression`) and result type. It loses `ExecuteAsync`.
   - `{Count,Sum,Avg,Min,Max,Any}Specification` populate it from their `Selector`.
   - `TypedAggregationDispatcher` moves to the EF provider as an internal type.
   - The `Microsoft.EntityFrameworkCore` reference is removed from `Domain.Specifications.csproj`. The `Provider Leakage` CI job then
     asserts that no EF/Mongo/Dapper package is referenced (Cardinal Rule 2).
2. **Provider evaluators:**
   - EF translates the definition to `SumAsync`/`AverageAsync`/… with overloads bound by the selector's result type. This shares the
     fix for REL-050's binding bug.
   - Mongo translates it to `$match` + `$group` with `$sum`/`$avg`/`$min`/`$max`/`$count`.
   - Dapper translates it to `SELECT SUM(col)…` through its criteria translator, within the subset ADR-REL-006 allows.
   - Unsupported selectors fail with `Validation`, the same way on all three (Cardinal Rule 4).
   - Grouped aggregation (`IGroupedAnalyticsSpecification`) follows the same model. If Mongo/Dapper grouped parity cannot land in
     2.0, the grouped interface is tiered *Preview* on those providers in ContractMatrix, never silently failing.
3. **Deprecation pipeline (Cardinal Rule 5):**
   - Add a `DEPRECATIONS.md` entry for `IAnalyticsSpecification`/`AnalyticsSpecification`: phase plan, migration to the typed
     specs, **removal version 3.0.0** of Domain.Specifications.
   - Rewrite the `[Obsolete]` messages to say "removed in 3.0".
   - CLAUDE.md §E.6 "removal: V15" is updated by the maintainer to "removal: 3.0" (constitutional text; not changed by this ADR).
4. **Three analytics APIs → two in 2.0** (the typed and the grouped specs); the obsolete one is removed in 3.0. This closes the Known
   Debt line when 3.0 ships.

## Consequences

- **Tests (§R.5, Cardinal Rule 4):**
  - A three-provider conformance suite (Testcontainers: PostgreSQL/SQL Server for EF and Dapper, a Mongo replica set) runs every typed
    aggregation, including empty sets, nullable selectors and decimal precision, through the real container.
  - The CAND-305 repros (imported by FS-REL-01c with `KnownDefect`) fail first.
  - Fixing-spec criterion (FS-REL-01c Gate 4 advisory, maintainer 2026-12-02): the REL-071 Dapper repro runs on SQLite in-memory; the fix is verified on SQL Server
    (Testcontainers) as well as SQLite.
  - A dependency test asserts Domain.Specifications has no EF Core reference, transitive included.
- **Release notes:** Domain.Specifications 2.0 migration (a custom `IAggregationSpecification` implementer must move logic out of
  `ExecuteAsync`), the EF dependency drop (consumers that relied on it transitively must add it), and the `IAnalyticsSpecification`
  removal in 3.0.
- **Owner:** a new FS (deep review 08: FS-DR for IMP-305), sequenced after WP-03 (EF query path) and WP-04 (Dapper translation).
  REL-050 / WP-19 merges into it or lands first; the EF evaluator must not reintroduce the parameter-count overload selection.
- **Known Architectural Debt:** CLAUDE.md §J lines "`Domain.Specifications -> EF Core`" and "Three coexisting analytics APIs" are
  removed or updated by the maintainer when this lands.

## Conflicts and open questions

1. **ADR-REL-012 (Proposed)** ties removing EF from Domain.Specifications to the `IReadRepository` ISP split. D2 decides 2.0 without
   that condition. ADR-REL-012 needs a revision note; this ADR does not edit it.
2. **CLAUDE.md §E.6** states "removal: V15". The proposed real version is 3.0.0. That is a constitutional text change for the maintainer.
3. **CLAUDE.md §F.4 / Cardinal Rule 4:** no `IReadRepository` method is added (`GetScalarAsync`, `IReadRepository.cs:57`, already
   exists). The change is inside existing methods, so F.4 is not touched. To confirm at Gate 1.
4. Does Dapper (alpha, ADR-REL-006 subset) get full or subset aggregation parity in 2.0? Proposed: scalar parity required; grouped
   aggregation may be *Preview*.
