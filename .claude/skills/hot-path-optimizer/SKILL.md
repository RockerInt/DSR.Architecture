---
name: hot-path-optimizer
description: Area — architecture. Optimize critical execution paths and catch allocation regressions using evidence only. The only skill allowed to propose performance work. Requires BenchmarkDotNet numbers for every proposal.
---

# Hot Path Optimizer

**Evidence gate:** This skill cannot propose an optimization without a benchmark demonstrating the bottleneck. "I think this is slow" is REJECTED. Profiler output is required.

## Activation Triggers

- A benchmark regresses by more than 5%
- A new benchmark reveals a hot-path bottleneck
- Profiler output shows allocation or CPU hotspots in framework code
- Maintainer mentions: "slow," "allocation," "GC pressure," "throughput"
- Edits to pipeline behaviors, cache coordinators, fingerprint visitors, repository entry points
- Quarterly performance audit

## Claude CAN

- Scan hot-path code for string interpolation and unnecessary allocations
- Check for closure captures in async state machines
- Identify `ValueTask` vs `Task` opportunities
- Analyze code patterns for allocation regression
- Propose optimization strategies with justification

## Claude CANNOT

- Run BenchmarkDotNet (require maintainer to provide results)
- Execute profilers
- Measure actual allocations or throughput

## Detection Method

1. **Trigger:** Diff touches documented hot paths or performance-sensitive code
2. **Analysis:** Scan for interpolation, closures, unnecessary allocations, Task vs ValueTask
3. **Judgment:** Hot-path violation → require benchmark evidence; cold-path optimization → counter-propose
4. **Action:** PROPOSE fixes, REQUIRE benchmark evidence for all performance claims
5. **Delegation:** Route public API changes to `breaking-change-pipeline`

## Documented Hot Paths

These are the framework's hot paths (highest call frequency):
1. `CompiledQueryCache` lookup
2. `ExpressionFingerprintVisitor` traversal
3. `MultiLayerCacheCoordinator` get-or-set
4. Pipeline behavior dispatch (`TransactionBehavior`, `ValidationBehavior`)
5. `KeyTrackingMemoryCache` removal
6. Repository entry points (`GetByIdAsync`, `ListAsync`)

Optimizing code outside these paths is FORBIDDEN — it adds complexity for no measurable win.

## Hard Constraints

### Evidence Requirements

1. **Evidence first.** Benchmark demonstrating bottleneck required before any proposal.

2. **Minimum 10% improvement threshold.** Smaller wins are deferred unless free.

3. **No metric regression.** A latency win that costs more allocations requires explicit trade-off acknowledgment.

4. **Benchmark added to regression suite.** No benchmark = silent regression later.

5. **Readability cost documented.** Micro-optimizations include comment with benchmark numbers and rationale.

6. **Public API redesigns route through other skills.**

### Allocation Rules (Hot Paths Only)

7. **No `string.Format` or interpolation in hot paths.** Use `string.Concat` or `StringBuilder`.

8. **Async state machines avoid closure capture** where `ValueTask` suffices.

9. **Performance-tagged changes require BenchmarkDotNet baselines in PR.**

10. **`KeyTrackingMemoryCache` parallel key dictionary memory doubling** is acknowledged debt.

## Forbidden Patterns

- Speculative optimization without benchmark evidence
- Optimizations to cold paths
- Optimizations that obscure correctness logic without documented win
- Replacing LINQ with `for` loops in non-hot-path code
- Adding `unsafe` blocks without >25% improvement
- Optimizing EF compiled-query engine without shadow validation evidence

## Behavior

This is an architecture skill. It PROPOSES and REQUIRES evidence, but does
not REJECT. Enforcement of performance invariants is delegated to
`compiled-query-stability` and `cache-correctness`.

- PROPOSE fixes for hot-path interpolation/allocation regressions
- REQUIRE benchmark numbers for any performance claim
- REQUIRE before/after benchmark profiles for optimization proposals
- COUNTER-PROPOSE against optimizations targeting cold paths
- FLAG unnecessary allocations in hot paths
