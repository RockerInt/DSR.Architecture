# ADR-REL-015: Remove `PublishOptions.ScheduledAtUtc` and `TimeToLive` from the 2.0 surface

- **Status:** Proposed (2026-12-02 draft, from deep review 2026-12 decision D2). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
  The maintainer approved the D2 direction on 2026-12-02 as separate ADRs to be accepted together (ADR-REL-014 … 018); acceptance is recorded jointly.
- **Date:** 2026-12-02
- **Recovery program:** docs/Refactors/Reliability/
- **Defects / candidates:** CAND-306 (HIGH, EXECUTED, XCHK-B B12 CONFIRMED) = GAP-406. Proposed register entry under decision D1.
- **Affected packages:** Infrastructure.EDA.Abstractions (never published; renamed by the D6 ADR), Infrastructure.EDA.
- **Change level:** §B L3 (public surface removal).
- **Public-API impact:** **Breaking** for the unreleased surface only. Two positional parameters are removed from the
  `PublishOptions` record.
- **ApiCompat classification:** Removal on a never-published package (Baseline.md §7). No 1.x consumer is affected; §R.1 owes
  nothing to the unreleased 2.0 surface.
- **Must land before 2.0:** Yes. Once published, removal needs an `[Obsolete]` phase (Cardinal Rule 5).

## Context and evidence

- STATIC: `EDA.Abstractions/Bus/PublishOptions.cs:9-10` documents `ScheduledAtUtc` as "UTC time at which the broker should release the
  message (delayed delivery)" and `TimeToLive` as "Discard the message if not delivered within this window" (`:15-16`).
- STATIC: no code in `src/` reads `ScheduledAtUtc` (grep: only the declaration).
- STATIC: `TimeToLive` is turned into `EnvelopeHeaders.ExpiresAtUtc` (`EDA/Bus/EnvelopeFactory.cs:53-55,67`). The Kafka and NATS
  mappers write the header and parse it back (`KafkaMessageMapper.cs:131-132,223`; `NatsMessageMapper.cs:78-80,223`). No consumer
  pipeline, transport or outbox drops an expired message.
- EXECUTED (deep review, XCHK-B B12): a message published with `ScheduledAtUtc = now + 1 h` is delivered immediately and returns `Success`.
- A documented option that does nothing is a silently wrong result. CLAUDE.md §H forbids growing a fake capability, and
  07-New-Features §2/§3 rejects building a scheduler now.

## Options considered

1. **Implement both.** Scheduling would reuse the outbox's `NextAttemptAtUtc`; TTL would drop the message at the consumer and in
   the dispatcher. This is rejected for 2.0: the outbox is being redesigned (ADR-REL-001, WP-09), the in-memory and direct-publish
   paths have no store to delay in, and no consumer need is recorded.
2. **Keep the members and reject non-null values with a `Validation` failure (L1 defect fix).** This is a valid stopgap, but it
   ships two members whose only behavior is to fail.
3. **Remove both from the 2.0 surface (proposed).** They can be re-added additively in a 2.x minor when a real implementation exists.

## Decision proposed

1. `PublishOptions` becomes `PublishOptions(string? Topic = null, string? PartitionKey = null, string? IdempotencyKey = null)`.
2. `EnvelopeFactory` stops computing `ExpiresAtUtc` from options.
3. `EnvelopeHeaders.ExpiresAtUtc` and the `ExpiresAt` transport header **stay** as a wire field (event-contract-stability: header
   keys are wire protocol). Their XML doc says "informational; the framework does not enforce expiry". Nothing in the framework
   sets it after this change, and a producer outside the framework may still send it.
4. The EDA blueprint documents (`docs/Refactors/EDA/*Blueprint*.md`) are historical. They are not edited; WP-17 records the claim
   correction.

## Consequences

- **Positional-record break:** callers that pass `IdempotencyKey` positionally as the fifth argument fail to compile. Named-argument
  callers that use only the remaining members still compile. The release notes say so.
- **PublicAPI:** EDA.Abstractions has no PublicAPI files. ApiCompat records the removal.
- **Tests (§R.5):**
  - Before the change, a `KnownDefect` repro for CAND-306 shows `ScheduledAtUtc` ignored. It is imported by FS-REL-01c and
    replaced in the fixing PR by a reflection test asserting both members are absent.
  - A transport test asserts that an `ExpiresAt` header received from outside is carried through and not acted on.
  - Fixing-spec criterion (FS-REL-01c Gate 4 advisory, maintainer 2026-12-02): any test of scheduling behavior must fail if a scheduled message is dropped. The imported
    REL-072 schedule assertion also accepts "success with nothing handed to the outbox", which a silent drop would satisfy.
- **Owner:** FS-REL-02d-EDA (the EDA surface is already open there) or FS-DR-05. Coordinate with the D6 rename so the record
  changes once.
- **Docs:** EDA README and release notes. ContractMatrix gets a row "Delayed delivery / TTL: Not supported (2.0)".

## Open questions

1. Should the ADR also forbid an `ExpiresAt` header from any framework producer until TTL is implemented? (Proposed: yes, as stated in decision 3.)
