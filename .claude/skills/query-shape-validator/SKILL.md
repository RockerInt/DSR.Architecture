---
name: query-shape-validator
description: Area — persistence. Ensure specs don't produce Cartesian explosions, N+1s, or unbounded collection loads. Activated on specs with AddInclude, multiple includes, aggregation specs, OneToMany relationships.
---

# Query Shape Validator

## Activation

Run on:
- Specs using `AddInclude` (especially multiple includes)
- Aggregation specifications
- Specs touching OneToMany relationships
- Any spec with complexity score near threshold

## Claude CAN

- Count includes in a specification
- Check for `AsSplitQuery()` presence
- Identify OneToMany relationships without paging
- Estimate compiled query complexity score
- Scan for captured collections in predicates

## Claude CANNOT

- Run EXPLAIN/query plan analysis
- Execute queries against real databases
- Measure actual query performance

## Detection Method

1. **Trigger:** Diff adds or modifies spec include chains, aggregation logic, or collection predicates
2. **Analysis:** Count includes, check split query, verify paging on OneToMany, calculate complexity
3. **Judgment:** Apply thresholds below
4. **Action:** REJECT violations, FLAG near-threshold specs, require query plan for aggregation
5. **Delegation:** Route fingerprint concerns to `compiled-query-stability`

## Hard Constraints

1. **Specs with >2 includes require `AsSplitQuery()` or justifying comment.** Unbounded Cartesian explosions are the #1 silent perf killer.

2. **Aggregation specs require query plan inspection before merge** (EXPLAIN or EF plan analysis). Claude requires maintainer to provide this evidence.

3. **Any spec touching OneToMany without paging clause REJECTED.** Unbounded collection loads = latent OOM.

4. **Compiled query complexity score <=6.** Over score 6 specs are not compiled and fall back to dynamic evaluation.

5. **Captured collections in `Where` predicates FORBIDDEN.** They destroy fingerprint stability and blow the compiled-query cache.

## Veto Behavior

- REJECT specs >2 includes without split query
- REJECT unbounded OneToMany loads
- REJECT captured collections in compiled-spec predicates
- FLAG specs with complexity >6
- REQUIRE query plan evidence for aggregation specs
