---
name: cache-correctness
description: Area — performance. Catch correctness bugs in MultiLayerCacheCoordinator (L1/L2 sync, version invalidation, distributed pub/sub). Activated on edits to caching infrastructure.
---

# Cache Correctness

## Activation
Run when editing:
- `MultiLayerCacheCoordinator`
- `MemoryCacheService` / `RedisCacheService`
- `CacheVersionProvider`
- `InvalidationCoordinator`
- `RedisInvalidationBus`
- `CachedReadRepositoryDecorator`
- Any cache key generation or versioning code

## Claude CAN

- Analyze cache key generation for determinism
- Detect cache writes in command handler code paths
- Verify invalidation message idempotency patterns
- Check for new cache profile definitions

## Claude CANNOT

- Run cache integration tests
- Measure L1/L2 sync behavior at runtime
- Validate distributed invalidation across nodes

## Detection Method

1. **Trigger:** Diff touches cache coordinators, key generation, invalidation, or cache profiles
2. **Analysis:** Check version determinism; scan for cache in command paths; verify idempotency
3. **Judgment:** Non-deterministic versioning → reject; cache in command → reject; non-idempotent → reject
4. **Action:** REJECT violations, FLAG atomicity concerns
5. **Delegation:** None

## Hard Constraints

1. **L1 repopulation on L2 hit must remain atomic** from the consumer's perspective. A consumer must never observe a partial cache state.

2. **Cache key versioning must remain deterministic.** No clock-based version components. Versioning derives from the query shape, not from wall time.

3. **Distributed invalidation messages must be idempotent.** Consumer may receive duplicates. Processing the same invalidation message twice must produce the same result.

4. **No caching inside command handlers.** Cache is read-side only. Any cache write triggered from a command path is a correctness bug.

5. **Cache profiles are pre-defined** (`ShortLived`, `Aggressive`, `Analytics`). Do not invent new profiles in handler code.

## Known Gaps

- No stampede protection: concurrent cache misses execute the factory N times
  - Flag as next correctness improvement on the roadmap
- `KeyTrackingMemoryCache` parallel key dictionary doubles memory (acknowledged debt)

## Validation Steps

1. Verify L1/L2 atomicity on repopulation paths
2. Check version determinism (no time-based components)
3. Verify invalidation idempotency
4. Scan for cache writes in command handlers
5. Check for new cache profile definitions outside allowed set

## Veto Behavior

- REJECT non-deterministic cache versioning
- REJECT cache writes in command handlers
- REJECT non-idempotent invalidation handlers
- FLAG atomicity concerns on L1/L2 sync changes
