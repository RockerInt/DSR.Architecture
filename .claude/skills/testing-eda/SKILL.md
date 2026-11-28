---
name: testing-eda
description: "Area — testing. Validate event-driven architecture testing: idempotency, retry semantics, ordering assumptions, eventual consistency, outbox atomicity. Activated on event handler tests, outbox tests, and message consumer tests."
---

# Test EDA

## Activation

Run on:
- Test code referencing `DomainEvent`, integration events, or event handlers
- Test code under `*Outbox*` paths
- Test code referencing `IIdempotencyStore`, `IdempotencyBehavior`
- Test code with eventual consistency patterns (polling, timeout)
- Test code referencing message brokers (Kafka, RabbitMQ — future-ready)

## Claude CAN

- Verify idempotency tests deliver duplicate events
- Check retry tests use deterministic failure injection
- Detect `Task.Delay` used as eventual consistency mechanism
- Verify outbox atomicity tests cover save + publish
- Check ordering assumption documentation

## Claude CANNOT

- Run event handlers or message brokers
- Validate distributed system behavior at runtime

## Detection Method

1. **Trigger:** Diff modifies event tests, outbox tests, or idempotency tests
2. **Analysis:** Check duplicate delivery, deterministic injection, convergence polling, outbox atomicity, ordering docs
3. **Judgment:** Single-delivery idempotency test → reject; `Task.Delay`-only consistency → reject; missing outbox atomicity → reject
4. **Action:** REJECT violations, REQUIRE coverage
5. **Delegation:** Route event contract concerns to `event-contract-stability`; route failure handling to `failure-mode-validator`

## Hard Constraints

1. **Idempotency tests deliver identical events at least twice.** Single-delivery does not prove idempotency.

2. **Retry tests use deterministic failure injection.** `if (callCount < 3) throw;` — not random failure.

3. **Eventual consistency tests use bounded polling.** Poll interval + timeout + diagnostic message. No `Task.Delay(5000)`.

4. **Outbox tests verify atomic save + publish.** Aggregate state and outbox entry must be in the same transaction.

5. **Ordering tests document their assumption** in a comment: `// Assumes: partition-level ordering (Kafka)` or `// Assumes: no ordering guarantee (RabbitMQ)`.

### Canonical Test Patterns

**Idempotency:**
1. Create aggregate in known state
2. Publish event E with EventId=X
3. Process event E (state changes to S1)
4. Publish event E with same EventId=X (duplicate)
5. Process event E again
6. Assert state is still S1 (not S2 or error)
7. Assert no side-effects (no duplicate domain events, no duplicate outbox entries)

**Eventual Consistency:**
1. Publish event / trigger async operation
2. Poll with predicate: interval 100ms, timeout 10s (configurable)
3. Predicate: `() => readModel.State == Expected`
4. On timeout: fail with diagnostic message including current state, expected state, events processed count, last event timestamp

## Veto Behavior

- REJECT idempotency tests with single delivery
- REJECT retry tests with random/non-deterministic failure injection
- REJECT `Task.Delay`-only eventual consistency tests
- REJECT outbox tests without atomicity assertion
- FLAG ordering tests without documented assumption

## Delegation

- **Outbound to:** `event-contract-stability` (event contracts), `failure-mode-validator` (failure handling)
- **Inbound from:** None
