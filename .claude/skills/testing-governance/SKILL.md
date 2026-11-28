---
name: testing-governance
description: "Area — testing. Validate testing governance: assertion quality, test categorization, naming, infrastructure isolation, no production service construction, no silent test skipping, no async void. Activated on all test file changes."
---

# Test Governance

## Activation

Run on:
- Any new or changed test file
- New test projects or test project configuration
- `[Fact(Skip)]` or `[Theory(Skip)]` usage
- Empty catch blocks in test code
- Raw `Assert.*` usage without FluentAssertions
- `async void` test methods

## Claude CAN

- Detect raw `Assert.True/False/Equal` without FluentAssertions
- Find `[Fact(Skip)]` without tracking issue
- Detect empty catch blocks in tests
- Detect `async void` test methods
- Detect missing `[Trait("Category", "...")]` on test methods
- Verify test project dependency direction (test → production, never reverse)
- Check for `new ProductionService(...)` direct construction

## Claude CANNOT

- Run tests
- Validate test categorization correctness (only presence)

## Detection Method

1. **Trigger:** Diff adds or modifies test files
2. **Analysis:** Check assertion style, skip justification, catch blocks, async void, categorization, dependency direction, service construction
3. **Judgment:** Raw Assert → reject; skip without issue → reject; empty catch → reject; async void → reject; missing category → flag
4. **Action:** REJECT violations, FLAG advisory concerns
5. **Delegation:** Route test existence requirements to `test-contract-enforcer`

## Hard Constraints

1. **`[Fact(Skip)]` and `[Theory(Skip)]` require a tracking issue ID** in the skip reason. Pattern: `[Fact(Skip = "ISSUE-123: reason")]`. Skipped tests without tracking accumulate silently.

2. **No empty catch blocks in tests.** Swallowed exceptions are silent failures. Assert on exceptions explicitly.

3. **Test projects depend on production projects, never reverse.** A production project with a `<ProjectReference>` to a test project is a build-order and deployment bug.

4. **No `public` types in test projects** unless explicitly justified (shared test contracts across test projects).

5. **FluentAssertions for all assertions in new tests.** Raw `Assert.True(condition)` is FORBIDDEN per K.2.7 — non-diagnostic failure output (`Expected: True, Actual: False`). Existing tests are grandfathered per K.1 adoption mode.

6. **No `async void` test methods.** All async test methods return `async Task`. `async void` silently swallows exceptions and breaks test runner error reporting.

## Guidelines (T1, REJECT unless justified)

7. **No direct `new` construction of production services in tests.** Use DI, factories, or builders. Direct construction breaks when constructors change.

## Advisory (T2, PROPOSE only)

8. **`[Trait("Category", "...")]` on every test method.** Enables filtering by category in CI. Recommended categories: `Unit`, `Integration`, `FitnessFunction`, `Conformance`, `Performance`, `Regression`.

9. **Test methods follow naming convention:** `{Method}_Should{Behavior}_When{Condition}` or `{Method}_{Scenario}_{Result}`.

## Veto Behavior

- REJECT raw `Assert.*` in new test code (Tier 0 per K.2.7)
- REJECT `[Skip]` without tracking issue
- REJECT empty catch blocks in tests
- REJECT `async void` test methods
- REJECT test→production dependency inversion
- REJECT public types in test projects without justification
- FLAG missing `[Trait("Category")]`
- FLAG direct `new` construction of production services
- PROPOSE naming convention alignment

## Delegation

- **Outbound to:** `test-contract-enforcer` (test existence requirements)
- **Inbound from:** None
