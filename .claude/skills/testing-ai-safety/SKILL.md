---
name: testing-ai-safety
description: "Area — testing. Validate AI-safety testing coverage: property-based tests for domain invariants, specification fuzz tests, boundary value tests, malformed input handling. Activated on domain and specification test files."
---

# Test AI-Safety

## Activation

Run on:
- Test files for domain aggregates with >3 validation rules
- Test files for specifications with `And`/`Or` composition
- Test files for public API entry points with numeric or string parameters
- Test code using FsCheck, Hedgehog, or custom generators

## Claude CAN

- Count validation rules in domain aggregates and flag missing property-based tests
- Detect specification tests missing composition coverage
- Identify public APIs without boundary value tests
- Verify fuzz test seed logging

## Claude CANNOT

- Run fuzz tests or property-based tests
- Generate test inputs

## Detection Method

1. **Trigger:** Diff modifies domain aggregate tests, specification tests, or public API tests
2. **Analysis:** Count validation rules; check composition coverage; check boundary coverage; verify seed logging
3. **Judgment:** >3 rules without property-based tests → flag; composition without fuzz → flag; no boundary tests → flag
4. **Action:** FLAG missing coverage (advisory for T1 rules), REJECT if fuzz test lacks seed logging (T0)
5. **Delegation:** Route specification translation concerns to `expression-translation-safety`

## Hard Constraints

1. **Fuzz test randomness uses seeded source with seed logged on failure.** A failing fuzz test without a reproducible seed is useless.

2. **Specification fuzz tests execute against real providers** (Testcontainers), not in-memory. Translation bugs are the target.

## Guidelines (T1, REJECT unless justified)

3. **Domain aggregates with >3 validation rules SHOULD have property-based tests.** Complex validation has combinatorial edge cases that example-based tests miss.

4. **Specification composition tests SHOULD include randomly generated predicates.** Hand-crafted examples miss unexpected translation failures.

5. **Public API entry points SHOULD have boundary value tests:** min, max, zero, negative, empty, null, whitespace, max-length, Unicode.

## Veto Behavior

- REJECT fuzz tests without seed logging
- REJECT specification fuzz tests against in-memory only
- FLAG domain aggregates with >3 rules missing property-based tests
- FLAG public APIs missing boundary value tests
- FLAG specification tests missing composition depth coverage

## Delegation

- **Outbound to:** `expression-translation-safety` (spec translation concerns)
- **Inbound from:** `expression-translation-safety` (fuzz test requirements)
