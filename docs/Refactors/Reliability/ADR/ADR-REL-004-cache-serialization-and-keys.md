# ADR-REL-004: Cache serialization boundary and key derivation

- **Status:** Proposed (Phase A draft). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
- **Date:** 2026-11-29
- **Recovery program:** docs/Refactors/Reliability/
- **Defects:** REL-019, REL-022, REL-046 (partly)
- **Affected packages:** Infrastructure.Caching; possibly Domain (`AggregateRoot.Validator`, §R.6 rule under review)
- **Public-API impact:** Option B (recommended) is additive in Caching. Option C changes `AggregateRoot` (breaking, Domain, published).
- **ApiCompat classification:** Option B: additive. Option C: breaking for Domain (published 1.0.6), so it needs a 2.0 bump.
- **Must land before 2.0:** Yes for the key format (cache keys are an operational contract).

## Context and evidence (EXECUTED)
- **Keys:** `CacheKeyStrategy.cs:155` hashes only the aggregate and spec type, so customer B received customer A's rows (REL-019).
- **Serialization:** `AggregateRoot<TId>.Validator` exposes `ValidationCollector`, whose `Against => this` is a self-cycle.
  System.Text.Json fails, the decorator returns `Failure(Errors=null)`, and the shared breaker opens for every aggregate (REL-022).

## Key derivation: decision proposed (defect fix, L1)
The key includes a canonical fingerprint of `Criteria`, evaluating closure and member-access values to constants. It also includes
`Skip`, `Take`, ordering, includes, the projection *expression* (not just its type), `CacheKeyPrefix` and the operation.
Specs that the canonicalizer cannot fingerprint (method calls on captured objects, `Contains` over large captured collections)
bypass the cache. They are counted, never collided. The canonicalizer is the cross-provider expression corpus from RootCauses.md H1.

## Serialization boundary: options
- **A. Cache aggregates as-is** with `ReferenceHandler.IgnoreCycles`. Rejected: it caches `Validator` state, domain events and
  version, and it silently changes the aggregate after a round-trip.
- **B. Cacheable types are read models.** The decorator caches only types with a serialization contract. Aggregates are cached
  through an explicit `ICacheSerializer<T>`, or a projection (`ListAsync<TProjected>`). Entities without one are passed through
  uncached, with a one-time warning and a metric, never a failure. **Recommended.**
  - *Cross-reference (2026-11-30):* ADR-REL-013 registers caching as `.AddRepository<TId,T>().WithCaching()` on the provider
    builder and follows whichever option of this ADR is accepted. With option B (current proposal), an aggregate without
    `ICacheSerializer<T>` passes through uncached (warning + metric), and `WithCaching()` on it is not a registration or build error.
- **C. Stop exposing `Validator` as public state on `AggregateRoot`** (`[JsonIgnore]` or a non-public property). This touches the
  §R.6 rule "Validator.Against / Validator exposed on AggregateRoot" and a published Domain type.

## Recommendation
- Adopt **B** now.
- Track **C** as the §R.6 decision. Option B does not require C.
- A serialization error must never be counted by the dependency breaker (ADR-REL-005).
