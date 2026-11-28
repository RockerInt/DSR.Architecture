---
name: testing-persistence
description: "Area — testing. Validate persistence test infrastructure: Testcontainers usage, provider parity, transaction coverage, unique databases, conformance suites. Activated on persistence test files across all three providers."
---

# Test Persistence

## Activation

Run on:
- New or changed files under `tests/*Persistence*Tests/`
- Test code referencing `IReadRepository`, `IWriteRepository`, `IUnitOfWork`
- Test code referencing Testcontainers, `DbContext`, `MongoClient`, `IDbConnection`
- New conformance test classes

## Claude CAN

- Verify Testcontainers usage (not EF InMemory for integration tests)
- Check unique database per test method
- Detect missing transaction rollback tests
- Verify conformance test parity across providers
- Check `SqlExpressionVisitor` coverage

## Claude CANNOT

- Run persistence tests
- Validate query results at runtime
- Execute Testcontainers

## Detection Method

1. **Trigger:** Diff modifies persistence tests or conformance suites
2. **Analysis:** Check Testcontainers vs InMemory, database uniqueness, transaction coverage, conformance parity
3. **Judgment:** InMemory for integration → reject (delegates to `test-contract-enforcer`); shared database without justification → reject; missing rollback test → require
4. **Action:** REJECT violations, REQUIRE transaction coverage
5. **Delegation:** Route Testcontainers mandate to `test-contract-enforcer`; route expression concerns to `expression-translation-safety`

## Hard Constraints

1. **Integration tests use Testcontainers.** Delegates to `test-contract-enforcer` for enforcement. This skill verifies the test is structurally correct beyond just using Testcontainers.

2. **Each test method gets a unique database.** MongoDB: `CreateUniqueDatabase()`. EF: unique `InMemoryDatabase` name (unit) or unique Testcontainers DB (integration). Dapper: unique schema/database.

3. **Transaction tests cover commit AND rollback.** A test that only asserts on happy-path commit is incomplete.

4. **Conformance tests exist for all providers for every abstraction method.** A method tested against EF but not Mongo is a parity violation. Per Cardinal Rule 4. Boundary: `test-contract-enforcer` verifies conformance tests *exist*; this skill verifies they are *structurally correct* (unique databases, proper assertions, provider-specific constraints).

5. **Repository tests use the `RepositoryFactory` pattern.** Direct construction of repository + UoW + context is fragile. Factories encapsulate wiring.

### Provider-Specific Rules

**EF Core:**
- EF `InMemoryDatabase` permitted ONLY for specification evaluator unit tests and fitness function structural tests.
- EF `InMemoryDatabase` FORBIDDEN for transaction tests, concurrency tests, query translation tests, and any test asserting on persistence behavior.
- Compiled query regression tests assert on cache stability (fingerprint version, thread safety).

**MongoDB:**
- Integration tests use Testcontainers with MongoDB 7+ in replica-set mode.
- Each test gets a unique database via `CreateUniqueDatabase()`.
- TOCTOU race condition tests use shared databases with concurrent scopes via `RepositoryFactory.CreateWithSharedDb()`.

**Dapper:**
- Integration tests use Testcontainers with SQL Server.
- SQL queries tested with parameterized inputs. No string concatenation in test SQL.
- `SqlExpressionVisitor` coverage tests exist for every supported expression type.

## Veto Behavior

- REJECT shared databases without concurrency justification
- REJECT transaction tests without rollback coverage
- REJECT new conformance tests missing any provider
- REQUIRE `RepositoryFactory` pattern for new persistence tests
- FLAG direct repository construction without factory

## Delegation

- **Outbound to:** `test-contract-enforcer` (Testcontainers mandate), `expression-translation-safety` (expression concerns)
- **Inbound from:** `test-contract-enforcer` (structural validation beyond existence)
