---
name: testing-harness
description: "Area — testing. Validate test infrastructure quality: fixtures, factories, builders, shared state management, connection string hygiene. Prevent test infrastructure from becoming a maintenance burden. Activated on test infrastructure files and base class changes."
---

# Test Harness

## Activation

Run on:
- New or changed files under `tests/*/Infrastructure/`
- New test base classes or shared fixtures
- New `IClassFixture<T>` or `ICollectionFixture<T>` implementations
- New test factory methods
- Test code containing hardcoded connection strings or URLs

## Claude CAN

- Verify fixture lifecycle (`IAsyncLifetime` implementation)
- Check factory completeness (produces valid aggregates)
- Detect public types in test infrastructure
- Verify unique database creation per test
- Detect God-fixtures serving too many test classes
- Detect hardcoded connection strings in test code

## Claude CANNOT

- Run test infrastructure
- Validate fixture cleanup at runtime

## Detection Method

1. **Trigger:** Diff modifies test infrastructure, fixtures, factories, or contains connection string patterns
2. **Analysis:** Check lifecycle interfaces, factory output validity, type visibility, database uniqueness, connection string hardcoding
3. **Judgment:** Missing lifecycle → reject; public test infrastructure types → reject; shared mutable state in fixtures → reject; hardcoded connection strings → reject
4. **Action:** REJECT violations, PROPOSE infrastructure improvements
5. **Delegation:** Route persistence fixture concerns to `testing-persistence`

## Hard Constraints

1. **Test fixtures implement `IAsyncLifetime`** for async setup/teardown. Constructor-based setup is insufficient for I/O-bound initialization (Testcontainers, database creation).

2. **Test factories produce complete, valid aggregates.** A factory that returns an aggregate in an invalid domain state is a bug factory.

3. **Test infrastructure types are `internal` or `private`.** Public test helpers leak outside the test project and become accidental contracts.

4. **Shared fixtures provide immutable infrastructure only.** Connection strings, container references, configuration. Never mutable domain state.

5. **No God-fixture.** A single fixture serving >5 test classes is a maintenance liability. Split by concern.

6. **No hardcoded connection strings in test code.** Connection strings come from fixtures or environment variables. Hardcoded strings break CI/CD portability and risk credential leakage.

## Veto Behavior

- REJECT test fixtures without `IAsyncLifetime` when I/O is involved
- REJECT public types in test infrastructure
- REJECT shared mutable state in fixtures
- REJECT hardcoded connection strings in test code
- FLAG factories producing invalid aggregates
- FLAG God-fixtures serving many test classes

## Delegation

- **Outbound to:** `testing-persistence` (persistence fixture concerns)
- **Inbound from:** None
