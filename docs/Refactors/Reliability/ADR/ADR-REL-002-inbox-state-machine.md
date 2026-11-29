# ADR-REL-002: Inbox state machine

- **Status:** Proposed (Phase A draft). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
- **Date:** 2026-11-29
- **Recovery program:** docs/Refactors/Reliability/
- **Defects:** REL-029, REL-030
- **Affected packages:** Infrastructure.EDA.Abstractions (`IInboxStore`), Infrastructure.EDA (`InboxIdempotencyMiddleware`), EDA.InMemory
- **Public-API impact:** Breaking for `IInboxStore` implementers. Its methods change from `TryRecordProcessedAsync` to Begin/Complete/Release.
- **ApiCompat classification:** Breaking (interface members changed). Allowed in 2.0 (unpublished package) with this ADR plus release notes.
- **Must land before 2.0:** Yes.

## Context
`InboxIdempotencyMiddleware.cs:32-34` records the message as processed **before** calling the handler, and never compensates.
`IInboxStore` has no way to release a record (`IInboxStore.cs:10-20`). A redelivered message is then deduplicated as Success.

## Evidence (EXECUTED)
`Inbox_FailedHandler_IsNotRecordedAsProcessed`: the handler fails with `Unavailable`, and the store says processed = **True**.

## Options
1. **Two-phase inbox: `TryBeginAsync(id, consumer, leaseUntil)` → `CompleteAsync` / `ReleaseAsync`.**
   - The states are *Processing* (leased) and *Completed*.
   - A duplicate that arrives while *Processing* gets a Retry disposition.
   - A stale *Processing* lease can be taken over after it expires.
2. **Transactional inbox:** record "processed" in the handler's own transaction (same DbContext) and commit together. This is the
   strongest option, but it couples the inbox to a persistence provider and to the handler's unit of work.
3. **Record after the handler succeeds.** The simplest option. It leaves a window in which concurrent duplicates both run the handler.

## Recommendation
- Option 1 is the contract.
- Option 2 is an opt-in EF implementation (`EfInboxStore`) that enlists in the ambient `DbContext` transaction when there is one.
- The guarantee is "a failed handler never yields Completed; a Completed message is never reprocessed; duplicates may run
  concurrently only after a lease expires".
- Ship one EF reference implementation, so the capability is testable. Today no `IInboxStore` ships.
- The InMemory transport must honor Retry/DeadLetter (REL-030), otherwise inbox semantics cannot be tested in-process.

## Consequences
The middleware is rewritten. Conformance covers a failing handler, concurrent duplicates, a crash mid-handler and lease takeover.
The interface break is confined to EDA.Abstractions, which was never published.
