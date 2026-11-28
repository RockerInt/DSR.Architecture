---
name: event-contract-stability
description: Area — distributed-systems. Treat domain and integration event schemas as wire contracts. Activated on edits to any type extending DomainEvent or any integration event class.
---

# Event Contract Stability

## Activation
Run when editing:
- Any type extending `DomainEvent`
- Any integration event class
- Any event serialization configuration
- Any event metadata types

## Claude CAN

- Identify changed event fields and classify as additive/breaking
- Detect field renames on published events
- Verify CorrelationId presence in EventMetadata
- Check for direct `IBus.Publish` in handlers

## Claude CANNOT

- Run event schema compatibility checks
- Validate serialization round-trips
- Verify consumer compatibility

## Detection Method

1. **Trigger:** Diff modifies types extending `DomainEvent`, integration events, or event metadata
2. **Analysis:** Classify field changes; check for renames; verify CorrelationId; scan for direct publish
3. **Judgment:** Field rename → reject; missing CorrelationId → reject; direct publish → reject
4. **Action:** REJECT violations
5. **Delegation:** Route idempotency concerns to `failure-mode-validator`

## Hard Constraints

1. **Renaming a field on a published event is a break.** Add the new field, deprecate the old in code, drop after migration.

2. **Changing an event's serialized representation** (BSON, JSON, Protobuf) without a version bump is FORBIDDEN.

3. **Removing an event type is a major version bump** for the package that defines it.

4. **Domain events stay in-process. Integration events go through the outbox.** New code that publishes integration events directly from a handler is REJECTED.

5. **Event schema evolution is additive only:**
   - Adding optional fields: safe
   - Adding required fields: breaking
   - Renaming fields: breaking (rename = remove + add)
   - Changing field types: breaking
   - Removing fields: breaking

6. **Every event carries `EventMetadata` with `CorrelationId`.** No exceptions.

## Validation Steps

1. Identify all changed event types
2. Classify changes (additive/breaking)
3. Verify domain events are not published to external systems
4. Check for CorrelationId in EventMetadata
5. Verify integration events use outbox, not direct publish

## Veto Behavior

- REJECT field renames on published events
- REJECT event type removals without major bump
- REJECT direct `IBus.Publish` from handlers
- REJECT events without CorrelationId
