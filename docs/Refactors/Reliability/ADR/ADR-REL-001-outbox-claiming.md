# ADR-REL-001: Outbox claiming, delivery guarantee and retry policy

- **Status:** Proposed (Phase A draft). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
- **Date:** 2026-11-29
- **Recovery program:** docs/Refactors/Reliability/
- **Defects:** REL-027, REL-028, REL-035
- **Affected packages:** Infrastructure.EDA.Outbox.EntityFramework, Infrastructure.EDA (dispatcher), Infrastructure.Persistence.Mongo (outbox)
- **Public-API impact:** Additive. New `OutboxDispatcherOptions` members (retry budget); new outbox columns (`LeaseOwner`, `LeaseToken`) are a schema change for consumers that own migrations.
- **ApiCompat classification:** Additive (members). Schema: breaking for existing outbox tables, so release notes must include migration DDL.
- **Must land before 2.0:** Yes (schema and options shape).

## Context
`EfOutboxStore.LeasePendingAsync` (`EfOutboxStore.cs:92-159`) selects candidate rows with a plain query and updates each row
separately. Only the EF `RowVersion` guards it. On SQL Server the row version is server-generated, so the guard works.
On PostgreSQL the `byte[]` row version is never generated. The dispatcher also reuses the *consumer* retry policy
(`OutboxDispatcher.cs:63,147`, `DefaultConsumerRetryPolicy.cs:16-19`).

## Evidence (EXECUTED, `H/Harness.Eda/OutboxInboxReproTests.cs`)
- Two dispatchers, 1,000 messages, PostgreSQL 16: **every message published twice**.
- The same test on SQL Server 2022: 0 duplicates.
- A broker that is down from the start: **DeadLetter after 5 attempts in 8.1 s**.

## Options
1. **Claim in one statement per dialect.**
   - PostgreSQL: `UPDATE … WHERE id IN (SELECT id … FOR UPDATE SKIP LOCKED LIMIT n) RETURNING …`.
   - SQL Server: `UPDATE TOP(n) … WITH (UPDLOCK, READPAST, ROWLOCK) OUTPUT inserted.*`.
   - The claim sets `Status=InProgress, LeasedUntil, LeaseOwner, LeaseToken`. `MarkSent/MarkFailed` are conditional on `LeaseToken`.
2. **A lease with an owner column and optimistic update** (`UPDATE … SET LeaseOwner=@me WHERE Id=@id AND (Status=Pending OR LeasedUntil<now)`).
   This works everywhere with standard SQL, at the cost of one round trip per row.
3. **Keep the row version and map it to `xmin` on Npgsql.** This is provider-specific configuration, covers PostgreSQL only, and
   leaves the lease-expiry duplicate window.

## Recommendation
- **Option 1, with Option 2 as the fallback** for dialects without SKIP LOCKED.
- State the guarantee explicitly as **at-least-once with a stable `MessageId`**, never exactly-once. Consumers deduplicate
  through the inbox (ADR-REL-002).
- Give publish retries their own policy (`OutboxRetryOptions`). The proposed default is exponential backoff, base 1 s, capped at
  5 min, with a **time budget** of 24 h before dead-letter, not an attempt count.
- `Critical` publish failures dead-letter immediately. `Unavailable` failures never dead-letter inside the budget.
- Dispatcher iteration failures back off and surface a health signal (ADR-REL-011).

## Consequences
- Each dialect's claim statement needs a conformance test: two dispatchers, crash after claim, ack-write failure, restart.
- This is an outbox table schema change: new columns, which consumers must migrate.
- Mongo outbox: the same state machine via `findOneAndUpdate`.
