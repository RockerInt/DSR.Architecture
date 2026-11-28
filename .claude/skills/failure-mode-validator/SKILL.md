---
name: failure-mode-validator
description: Area — distributed-systems. Validate failure handling, idempotency, and resilience for every I/O code path. Activated on new I/O calls, async flows, resilience policies, and idempotency primitives.
---

# Failure Mode Validator

## Activation

Run when:
- Any new I/O call is introduced
- Any new async flow is created
- Any new resilience policy is added
- Any new external service integration
- Edits to `IIdempotentCommand`, `IIdempotencyStore`, `IdempotencyBehavior`

## Claude CAN

- Scan method signatures for missing `CancellationToken`
- Detect bare `catch (Exception)` blocks
- Identify `Result.Error` used for transient failures
- Verify idempotency key generation patterns
- Check for `Guid.NewGuid()` in idempotency contexts

## Claude CANNOT

- Run resilience tests or chaos engineering
- Validate timeout/retry behavior at runtime
- Execute idempotency stores against real infrastructure

## Detection Method

1. **Trigger:** Diff introduces I/O calls, error handling, or idempotency logic
2. **Analysis:** Scan signatures for CancellationToken, catch blocks for specificity, Result usage for correctness, idempotency keys for determinism
3. **Judgment:** Missing CancellationToken → reject; bare catch → reject; non-deterministic key → reject
4. **Action:** REJECT violations, FLAG missing resilience documentation
5. **Delegation:** Route transient failure patterns to `event-contract-stability` if event-related

## Hard Constraints

### Failure Handling

1. **Every external call has a documented timeout, retry strategy, and circuit-breaker policy** — or an explicit comment stating why it doesn't need one.

2. **`CancellationToken` flows everywhere.** A method without one is a bug.

3. **Catching `Exception` is forbidden** except in pipeline behaviors and `TryCatch` utility. Everywhere else, catch specific exception types.

4. **`Result.Error` for transient failures is WRONG.** Use `Result.Unavailable()` so upstream knows to retry.

5. **Use `Result<T>` for all failure paths.** Throw only for genuinely exceptional, unrecoverable cases.

### Idempotency

6. **Idempotency keys are deterministic from request payload.** `Guid.NewGuid()` as an idempotency key is a BUG.

7. **Idempotency stores persist across restarts.** In-memory stores are test-only.

8. **Behavior stores result BEFORE transaction commit.** Crash after commit = duplicate on retry.

9. **Consumers dedupe by `EventId`.** Always. No exceptions.

### Failure Analysis Checklist

For every new I/O path, answer:
- What happens on timeout?
- What happens on network failure?
- What happens on partial failure?
- Is the operation idempotent on retry?
- Does CancellationToken propagate through the entire chain?
- Are transient vs permanent failures distinguished?

## Veto Behavior

- REJECT methods without `CancellationToken` parameter
- REJECT bare `catch (Exception)` outside allowed locations
- REJECT `Result.Error` for transient failures
- REJECT external calls without timeout documentation
- REJECT `Guid.NewGuid()` as idempotency key
- REJECT in-memory idempotency stores in production paths
- REJECT post-commit result storage in idempotency behavior
- FLAG missing retry/circuit-breaker strategy on new I/O paths
- FLAG missing `EventId` deduplication
