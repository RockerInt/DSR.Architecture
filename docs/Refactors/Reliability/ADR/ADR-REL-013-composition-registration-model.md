# ADR-REL-013: Repository registration model (open-generic arity)

- **Status:** Proposed (Phase A draft). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
- **Date:** 2026-11-29
- **Recovery program:** docs/Refactors/Reliability/
- **Defects:** REL-001, REL-038, REL-041 (partly)
- **Affected packages:** Persistence.EntityFramework, Persistence.Mongo, Persistence.Dapper, Infrastructure.Caching
- **Public-API impact:** **Breaking.** The `Add*Persistence<TContext>` extensions change what they register, and new per-aggregate registration methods are added.
- **ApiCompat classification:** Breaking (behavioral registration contract + new members). EF/Mongo published, so a 2.0 major is required.
- **Must land before 2.0:** Yes (blocks every other WP's composition tests).

## Why an ADR is needed (RootCauses H3)
REL-001 cannot be fixed by a one-line change. `IRepository<TId,TAggregate>` cannot be mapped to
`EFRepository<TContext,TId,TAggregate>` as an open generic, because `TContext` is not inferable. Every fix changes what consumers
call or what the container contains. That is an L3 change.

## Options
1. **Closed registration per aggregate:**
   `services.AddEfPersistence<AppDbContext>(o => …).AddRepository<Guid, Order>()` (and equivalents for Mongo and Dapper).
   - Explicit, ValidateOnBuild-friendly, works with the caching decorator (REL-038).
   - Cost: one line per aggregate.
2. **2-arity adapter types per context:** a generated or closed-generic `EfRepository<TId,TAggregate>` that resolves the single
   registered context through a context-locator service (e.g. `IDbContextResolver<TAggregate>`).
   - Open-generic friendly.
   - Hides which context owns an aggregate, and multi-context setups need a model-based lookup.
3. **Model-scanning registration:** inspect `DbContext.Model` (EF), configured collections (Mongo) or table attributes (Dapper)
   at startup, and register closed types for every mapped aggregate.
   - Zero per-aggregate lines.
   - Requires building a model at registration time (EF), and is opaque.

## Recommendation
- **Option 1 as the contract, with Option 3 as an opt-in convenience for EF only** (`.AddRepositoriesFromModel()`).
- The existing `AddUnified*/AddReadOnly*/AddWrite*` methods are rewritten to register the context and the UoW only. Calling them
  without `AddRepository` yields a container that **builds** (ValidateOnBuild) and fails fast with a clear message if an
  unregistered repository is requested.
- `AddCachedReadRepository<TId,T>` decorates the closed registration.
- Composition tests for every provider build with `ValidateOnBuild` and `ValidateScopes`, resolve every service, start and stop
  hosted services, and dispose.

## Consequences
- Breaking for 1.x consumers. Published EF 1.0.5 is already unusable through its registration (EXECUTED), so the practical break
  is small. Release notes carry the migration snippet.
