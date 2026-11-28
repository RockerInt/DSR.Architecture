---
name: testing-cache
description: "Area — testing. Validate testing patterns for cache components: fake clocks, controlled eviction, L1/L2 interaction testing, invalidation idempotency. Activated on cache test files and cache infrastructure test changes."
---

# Test Cache

## Activation

Run on:
- New or changed files under `tests/Dsr.Architecture.Infrastructure.Caching.Tests/`
- Test code referencing `MultiLayerCacheCoordinator`, `MemoryCacheService`,
  `RedisCacheService`, `CacheVersionProvider`, `InvalidationCoordinator`
- Test code with TTL assertions or cache expiration logic

## Claude CAN

- Detect real clock usage in TTL tests
- Verify invalidation idempotency assertions (duplicate message handling)
- Check L1/L2 sync assertions for atomicity
- Detect cache writes in command-side test paths

## Claude CANNOT

- Run cache tests
- Validate distributed cache behavior at runtime

## Detection Method

1. **Trigger:** Diff modifies cache tests or adds new cache test assertions
2. **Analysis:** Check for real clock usage, invalidation idempotency, L1/L2 atomicity, command-side cache writes
3. **Judgment:** Real clock in TTL test → reject; missing invalidation idempotency → reject; cache write in command path → reject
4. **Action:** REJECT violations, PROPOSE test improvements
5. **Delegation:** Route production cache correctness to `cache-correctness`

## Hard Constraints

1. **TTL tests use `FakeTimeProvider`.** No `Thread.Sleep`, no `Task.Delay`, no real clock.

2. **Invalidation tests deliver duplicate messages** and assert state is identical after both. Per `cache-correctness` rule 3.

3. **L1/L2 sync tests assert consumer-visible atomicity.** A test that checks L1 and L2 independently without checking the consumer view is incomplete.

4. **No cache writes in command-side test paths.** Cache is read-side only. Per `cache-correctness` rule 4.

5. **Cache profile tests use pre-defined profiles only.** No ad-hoc profile creation in tests. Per `cache-correctness` rule 5.

## Veto Behavior

- REJECT real clock usage in TTL tests
- REJECT invalidation tests without duplicate delivery
- REJECT L1/L2 sync tests without consumer-visible atomicity assertion
- REJECT cache writes in command-side test paths
- FLAG missing stampede testing (known gap, advisory)

## Delegation

- **Outbound to:** `cache-correctness` (production cache rules)
- **Inbound from:** `cache-correctness` (test harness validation)
