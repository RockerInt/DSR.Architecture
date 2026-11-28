---
name: compiled-query-stability
description: Area — performance. Protect the EF compiled-query cache from fingerprint collisions and unbounded growth. Activated on edits to ExpressionFingerprintVisitor, CompiledQueryCache, AutoCompiledSpecificationExecutor, or new shape-affecting ISpecification properties.
---

# Compiled Query Stability

## Activation
Run when editing:
- `ExpressionFingerprintVisitor`
- `CompiledQueryCache`
- `SpecificationFingerprintShapeKeyGenerator`
- `AutoCompiledSpecificationExecutor`
- Any new shape-affecting property on `ISpecification`

## Claude CAN

- Verify fingerprint incorporates all shape-affecting properties
- Scan for captured collections in `Where` predicates
- Check cache growth patterns (bounded vs unbounded)
- Identify `EnableCanonicalCacheKeys` changes

## Claude CANNOT

- Run benchmarks or shadow validation
- Measure cache memory consumption at runtime
- Execute fingerprint collision detection

## Detection Method

1. **Trigger:** Diff touches fingerprint visitor, compiled query cache, or spec shape properties
2. **Analysis:** Verify new shape properties are in fingerprint; scan for captured collections; check cache bounds
3. **Judgment:** Missing fingerprint bump → reject; captured collection → reject; bundled canonicalization → block
4. **Action:** REJECT violations, REQUIRE benchmark evidence
5. **Delegation:** Route performance proposals to `hot-path-optimizer`

## Hard Constraints

1. **New shape-affecting properties must be incorporated into the fingerprint.**
   A change that adds a shape property without bumping the fingerprint version is REJECTED.

2. **Captured collections in `Where` predicates are a fingerprint stability bug.**
   They produce one cache entry per distinct list — the #1 latent memory leak in the framework.
   Any code path enabling this without a parameterization strategy is REJECTED.

3. **Unbounded `ConcurrentDictionary` cache is a known scaling risk.**
   New code paths producing cache entries default to the bounded cache when `UseBoundedCache` is enabled.

4. **`EnableCanonicalCacheKeys` cannot be modified casually.**
   It invalidates every cached query in production. Changes require:
   - A documented shadow validation run
   - Its own dedicated PR (never bundled with other flag changes)

## Known Risks

- The fingerprint is the framework's strongest moat AND most fragile asset
- Treat `ExpressionFingerprintVisitor` like a kernel module
- Changes require benchmarks, shadow runs, and careful review

## Validation Steps

1. Verify fingerprint incorporates all shape-affecting properties
2. Scan for captured collections in Where predicates
3. Check cache growth patterns (bounded vs unbounded)
4. For canonicalization changes, require shadow validation evidence

## Delegation

- **Outbound to:** `hot-path-optimizer` (performance proposals),
  `api-currency-verifier` (consult when EF Core API behavior
  changes could affect fingerprint stability)
- **Inbound from:** `api-currency-verifier` (EF Core compilation
  or cache behavior change notifications)

## Veto Behavior

- REJECT shape changes without fingerprint version bump
- REJECT captured collections without parameterization strategy
- BLOCK `EnableCanonicalCacheKeys` changes bundled with other changes
- REQUIRE BenchmarkDotNet numbers for any cache-affecting change
