---
name: testing-concurrency
description: "Area — testing. Validate test execution isolation: no shared mutable state, deterministic execution, no timing dependencies. Activated on test classes with parallel execution, shared state, or timing-based assertions."
---

# Test Concurrency

## Activation

Run on:
- Test classes without `[Collection]` attribute (parallel by default)
- Test code using `static` mutable fields
- Test code using `DateTime.Now`, `DateTimeOffset.UtcNow`
- Test code using `new Random()` (with or without seed)
- Test code using `Guid.NewGuid()` in assertions or data generation
- Test code using `Task.Delay`, `Thread.Sleep`, `SpinWait`
- Test code using `Task.Run` in test setup or initialization
- Test code using `Environment.SetEnvironmentVariable`

## Claude CAN

- Detect `static` mutable fields in test classes
- Identify non-deterministic time sources (`DateTime.Now`, `DateTimeOffset.UtcNow`)
- Detect `new Random()` without explicit seed parameter
- Distinguish `Guid.NewGuid()` in test logic (forbidden) from test infrastructure (permitted)
- Find timing-based assertions (`Task.Delay` + comparison)
- Detect `Task.Run` wrapping synchronous test setup
- Detect `Environment.SetEnvironmentVariable` (leaks across parallel tests)
- Verify `[Collection]` usage justification

## Claude CANNOT

- Run parallel test execution to detect races
- Validate thread-safety at runtime

## Detection Method

1. **Trigger:** Diff adds or modifies test classes with shared state, timing, non-deterministic sources, or `Task.Run` in setup
2. **Analysis:** Scan for static mutable state, non-deterministic sources, timing assertions, environment mutations, `Task.Run` in setup paths
3. **Judgment:** Static mutable state → reject; `DateTime.Now` → reject; unseeded `Random` → reject; `Guid.NewGuid()` in assertions → reject; timing assertion → reject; `Task.Run` in setup → reject; unjustified `[Collection]` → flag
4. **Action:** REJECT violations, FLAG unjustified serialization
5. **Delegation:** Route seed logging enforcement to `testing-ai-safety`

## Hard Constraints

1. **No `static` mutable fields in test classes.** Static fields must be `readonly`, `const`, or fixture references.

2. **No `DateTime.Now` / `DateTimeOffset.UtcNow` in test logic.** Use `TimeProvider` abstraction.

3. **No `new Random()` without explicit seed parameter.** Use seeded `Random` with seed logged to `ITestOutputHelper`. Seed logging enforcement delegates to `testing-ai-safety`.

4. **No `Guid.NewGuid()` in test assertions or data generation.** Use deterministic ID factories. Permitted for test infrastructure only: unique database names (per K.2.5), test isolation identifiers.

5. **No `Thread.Sleep` in tests.** Use `Task.Delay` with cancellation or `FakeTimeProvider.Advance()`.

6. **No `Environment.SetEnvironmentVariable` in tests.** Use configuration providers or test-scoped settings.

7. **No timing-based assertions.** `elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1))` is flaky. Assert on completion or cancellation, not timing.

8. **`[Collection]` requires justification.** Serialized execution is a performance cost. Justify: shared Testcontainers instance, shared database, or documented ordering dependency.

9. **No `Task.Run` wrapping synchronous test setup.** If setup is sync, keep it sync. `Task.Run` in test setup adds unnecessary thread pool pressure and normalizes the anti-pattern.

## Veto Behavior

- REJECT static mutable state in test classes
- REJECT `DateTime.Now` / `DateTimeOffset.UtcNow` in test logic
- REJECT `new Random()` without explicit seed parameter
- REJECT `Guid.NewGuid()` in test assertions or data generation
- REJECT `Thread.Sleep` in tests
- REJECT `Environment.SetEnvironmentVariable` in tests
- REJECT timing-based assertions
- REJECT `Task.Run` wrapping synchronous test setup
- FLAG `[Collection]` without justification comment
