---
name: testing-observability
description: "Area — testing. Validate that tests assert on observability outputs: span emission, metric values, log structure. Activated on tests for I/O-crossing code and observability infrastructure tests."
---

# Test Observability

## Activation

Run on:
- Test files for code that crosses I/O boundaries (repository implementations,
  cache coordinators, pipeline behaviors)
- Test files under `*Observability*` paths
- Test code referencing `Activity`, `ActivitySource`, `Meter`, `Counter`,
  `Histogram`

## Claude CAN

- Verify tests use `ActivityListener` for span capture
- Check span name assertions follow `dsr.{component}.{operation}` convention
- Verify error recording assertions (`RecordException`)
- Detect tests for I/O code without observability assertions

## Claude CANNOT

- Run OpenTelemetry collectors
- Validate metric export at runtime

## Detection Method

1. **Trigger:** Diff modifies tests for I/O-crossing code or observability tests
2. **Analysis:** Check for `ActivityListener` usage, span name assertions, error recording, metric assertions
3. **Judgment:** I/O test without span assertions → flag; wrong span naming → reject; missing error recording → reject
4. **Action:** REJECT naming violations, FLAG missing coverage
5. **Delegation:** Route production observability to `observability-standards`

## Hard Constraints

1. **Span name assertions follow `dsr.{component}.{operation}` convention.** Per `observability-standards` rule 2. Tests asserting on wrong names encode wrong contracts.

2. **Error path tests assert on `Activity.RecordException`.** Per `observability-standards` rule 4. A test that verifies failure behavior but not error recording is incomplete.

3. **Metric assertions use bounded tag sets.** Per `observability-standards` rule 5-6. Tests that assert on unbounded tags encode cardinality bombs.

## Guidelines (T1)

4. **I/O-crossing code SHOULD have observability assertions.** Tests verify behavior. Observability is behavior. Missing span assertions mean missing behavioral verification.

5. **Log template tests SHOULD verify templates, not interpolated output.** Per `observability-standards` rule 14.

## Veto Behavior

- REJECT span name assertions not following naming convention
- REJECT error path tests without `RecordException` assertion
- REJECT metric tests asserting on unbounded tag values
- FLAG I/O tests without observability assertions
- FLAG log tests checking interpolated output instead of templates

## Delegation

- **Outbound to:** `observability-standards` (production observability rules)
- **Inbound from:** None
