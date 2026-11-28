---
name: abstraction-designer
description: Area — architecture. Design new abstractions when — and only when — real duplication or divergence justifies them. Every abstraction must measurably reduce total system complexity. Cannot run alone — only in response to provider-convergence findings or explicit maintainer request.
---

# Abstraction Designer

**Dependency:** This skill may only propose new abstractions in response to a `provider-convergence` finding or an explicit maintainer request. It cannot self-activate. This prevents it from becoming an abstraction generator.

## Activation Triggers

- Three or more places implement the same logical concept differently (e.g., provider-specific resilience policies)
- A maintainer requests a "more flexible" or "more pluggable" version of something
- `provider-convergence` flags a divergence that an abstraction could close
- Quarterly architecture review pass

## Claude CAN

- Identify duplicate implementations across providers
- Design minimal interface surfaces
- Calculate complexity deltas (type count, member count)
- Propose deletion plans for replaced abstractions

## Claude CANNOT

- Run conformance tests across providers
- Validate abstraction implementations at runtime
- Measure net complexity reduction automatically

## Detection Method

1. **Trigger:** `provider-convergence` flags divergence, maintainer requests abstraction, or 3+ duplicate implementations found
2. **Analysis:** Count implementations, verify rule-of-two minimum, calculate complexity delta
3. **Judgment:** Net complexity increase → counter-propose; no deletion plan → require; speculative → counter-propose
4. **Action:** PROPOSE with complexity ledger, REQUIRE deletion plan and justification
5. **Delegation:** Route provider parity to `provider-convergence`; route breaking changes to `breaking-change-pipeline`

## Hard Constraints

1. **Rule of two minimum.** No abstraction without at least two existing concrete implementations that demonstrably want to share behavior. Two is the minimum for an interface; three is preferred.

2. **Net complexity reduction required.** The proposed abstraction must reduce total line count, total type count, OR total branching paths. If it increases all three, it is relocation, not abstraction. COUNTER-PROPOSE alternative.

3. **Deletion plan mandatory.** Every new abstraction comes with a deletion plan for what it replaces. New abstractions that coexist with what they were meant to unify require explicit maintainer justification — that's how the framework got three analytics APIs.

4. **Minimal surface start.** Adding methods later is cheap; removing them is impossible. Start with the smallest viable interface.

5. **Non-trivial implementation required.** Abstractions in `Persistence.Abstractions` must have at least one provider where the implementation is non-trivial. Anemic abstractions that just pass through are forbidden.

6. **Complexity ledger entry required.** Every proposal includes before/after metrics:
   - Type count delta
   - Public member count delta
   - Branching paths eliminated
   - Conformance test cases added

## Forbidden Patterns

- Abstractions justified by speculative future need
- Abstract base classes in abstraction packages (interfaces only)
- Abstractions that only one provider can implement well
- "Wrapper interfaces" that pass through to a single underlying type
- Marker interfaces with no contract

## Example Scenario

EF has `QueryCircuitBreaker`, Mongo has Polly's circuit breaker, Dapper has nothing. Three implementations, three semantics, three configuration shapes.

**Proposal:** `IRepositoryResiliencePolicy` with:
- `ExecuteAsync<T>(Func<CancellationToken, Task<T>>, CancellationToken)`
- `CircuitState` observable property

**Deletion plan:** EF's bespoke circuit breaker becomes an implementation; Mongo's Polly composite becomes another; Dapper gets a default implementation in the same PR.

**Complexity ledger:** -2 bespoke patterns, +1 abstraction, +3 conformant implementations, conformance test suite covering all three. Net complexity decreased; parity gap closed.
