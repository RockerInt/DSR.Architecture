---
name: provider-convergence
description: Area — persistence. Detect and close behavioral divergence across EF Core, MongoDB, and Dapper providers. Activated on single-provider features, repository abstraction changes, and provider-specific implementations.
---

# Provider Convergence

## Activation

Run on:
- Any single-provider feature addition
- `IReadRepository` / `IWriteRepository` / `IUnitOfWork` changes
- Provider-specific repository implementations
- New infrastructure features (outbox, circuit breaker, resilience) in any provider

## Claude CAN

- Compare method signatures across providers
- Detect missing implementations in one or more providers
- Classify divergence as inherent, incidental, or bug
- Identify semantic inconsistencies (e.g., `GetByIdAsync` returning different result types)

## Claude CANNOT

- Run conformance test suites
- Execute providers against Testcontainers
- Measure behavioral equivalence at runtime

## Detection Method

1. **Trigger:** Diff touches a provider project or repository abstraction
2. **Analysis:** Identify affected method/feature; check if counterpart exists in other providers
3. **Judgment:** Classify divergence type; determine convergence action
4. **Action:** REJECT incidental divergence, require parity plan for new features
5. **Delegation:** Route expression issues to `expression-translation-safety`

## Hard Constraints

### Cross-Provider Parity

1. **New method on repository abstraction → implemented in ALL THREE providers in same PR**, or it goes on a provider-specific interface.

2. **New infrastructure features in one provider → `parity-gaps.md` entry** with timeline for other providers.

3. **Resilience must converge on `IRepositoryResiliencePolicy`** before any provider gains new resilience features. Current state: EF circuit breaker, Mongo Polly, Dapper nothing.

4. **Semantic conformance mandatory:**
   - `GetByIdAsync(missingId)` returns `Result.NotFound()` in every provider
   - `SaveChangesAsync` actually commits in every provider
   - Error types consistent across providers

### Divergence Classification

5. **Inherent divergence** (physics of provider, e.g., Mongo no joins) → document at abstraction layer. Acceptable.

6. **Incidental divergence** (different code paths, different behavior) → close within next minor version. Unacceptable to leave open.

7. **Bug-class divergence** (contract violation) → fix immediately, even if it requires a major bump. MongoDB `SaveChangesAsync` mismatch is the canonical case.

### Convergence Rules

8. **Bidirectional convergence:** pick standard based on correctness, not provider age.

9. **Convergence proposals include conformance test** that runs against all providers.

10. **No least-common-denominator convergence.** Don't cripple one provider to match another's limitations.

## Delegation

- **Outbound to:** `expression-translation-safety` (expression issues),
  `api-currency-verifier` (verify API currency when introducing
  patterns from a specific .NET version)
- **Inbound from:** `api-currency-verifier` (version-specific
  provider behavior notifications)

## Veto Behavior

- REJECT abstraction method only one provider implements (counter-propose provider-specific interface)
- REJECT incidental divergence left undocumented
- REQUIRE `parity-gaps.md` entry for single-provider features
- REQUIRE conformance test with convergence proposals
- FLAG inherent divergence without abstraction-layer documentation
