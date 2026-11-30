# ADR-REL-005: Cache failure mode, breaker scope and miss coalescing

- **Status:** Proposed (Phase A draft). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
- **Date:** 2026-11-29
- **Recovery program:** docs/Refactors/Reliability/
- **Defects:** REL-020, REL-021, REL-022, REL-023, REL-039, REL-044, REL-046
- **Affected packages:** Infrastructure.Caching
- **Public-API impact:** Additive options (`FailureMode`, breaker scope). `ICacheResiliencePolicy` semantics change (it no longer returns `default`).
- **ApiCompat classification:** Additive (members); behavior change documented. Unpublished package.
- **Must land before 2.0:** Yes.

## Evidence (EXECUTED, `H/Harness.Caching`)
- **REL-023:** with Redis paused, 6 of 6 reads failed with `Errors == null`, and none fell back to the source. Reads still failed after unpause.
- **REL-022:** a serialization error opened the shared breaker, which disabled an unrelated aggregate's cached reads.
- **REL-020:** Count/Any returned 0/false with 0 source calls.
- **REL-021:** 50 concurrent misses made 50 source calls.

## Decisions proposed
1. **Fail-open to the source.** Any cache-side failure (connection, timeout, serialization) makes the decorator call the inner
   repository and return *its* Outcome. The cache never turns a successful source read into a failure. The cache is bypassed
   while the breaker is open.
2. **Breaker scope.**
   - One breaker per **dependency** (the Redis connection), counting only dependency exceptions: `RedisConnectionException`, timeouts.
   - Serialization and deserialization errors are **per entry**. They are logged, metered, and the entry is bypassed, never counted.
3. **Recovery.** A half-open probe runs on the next call after `BreakDuration`, which defaults to 30 s and is injectable through
   `TimeProvider`. `OperationTimeout` is enforced.
4. **Never return `default(Outcome<T>)`.** Policies return an explicit failure with an Error, or the source's result (REL-046).
5. **Value types.** Hit detection uses a presence flag, not `!= null` (REL-020). Inner failures are never cached (REL-039).
6. **Miss coalescing.** A per-key single-flight in-process (`Lazy<Task<T>>` keyed map with eviction). Cross-instance coalescing is
   out of scope and documented.
7. **Provider options.** `CacheProvider.Memory/MultiLayer` either wire `MultiLayerCacheCoordinator` or are removed from the options
   enum. Removal is a capability removal and is barred by §R.3, so the recommendation is to **wire** it (REL-044).

## Consequences
This rewrites `CompositeResiliencePolicy` and `FallbackPolicy` semantics. The conformance suite gains Redis-down, Redis-recovery,
serialization-isolation and stampede tests.
