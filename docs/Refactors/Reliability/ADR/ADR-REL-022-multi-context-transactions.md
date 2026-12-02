# ADR-REL-022: Multi-context transactions are rejected in 2.0; cross-module consistency goes through domain events and the outbox

- **Status:** Proposed (2026-12-02 draft, from deep review 2026-12 decision D7). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
- **Maintainer resolution C5 (2026-12-02, `docs/Reviews/2026-12-DeepReview/DECISIONS.md` §3 item 4):** see "Relation to ADR-REL-013". Status stays Proposed.
- **Date:** 2026-12-02
- **Recovery program:** docs/Refactors/Reliability/
- **Defects / candidates:** CAND-301 (= GAP-401, CRITICAL), CAND-302 (= GAP-402, HIGH; its single-context fix is L1 and stays in
  FS-REL-02c), REL-041 (atomicity part). Review GAP-414, FEAT-701.
- **Supersedes:** the multi-context atomicity part of REL-041, and its routing to ADR-REL-007 recorded in ADR-REL-013 ("REL-041:
  cross-context atomicity claim → ADR-REL-007"). ADR-REL-007 never addresses multi-context; nothing else in it changes.
- **Affected packages:** Persistence.EntityFramework (`EfPersistenceBuilder`, `MultiContextUnitOfWork`); Application (`TransactionBehavior`
  documentation); EDA.Outbox.EntityFramework (documented as the cross-module path).
- **Public-API impact:** Behavioral: a configuration that registers today becomes a startup error. The multi-context meaning of
  `.EnlistInMultiContextUnitOfWork()` (ADR-REL-013) is removed; its single-context purpose stays (see "Relation to ADR-REL-013").
- **ApiCompat classification:** Semantic/breaking for EF (2.0 via §R.1). `MultiContextUnitOfWork` is public and existed in 1.0.5.
- **Must land before 2.0:** Yes.

## Context and evidence
- EXECUTED (CAND-301, PostgreSQL 16, cross-checked XCHK-A A10 b/c):
  - Two contexts enlisted, only one repository resolved before `Send`: the command reports success and the second context's write is
    lost. Cause: `MultiContextUnitOfWork.cs:34` snapshots `_accessor.DbContexts` at transaction start; a context joins
    `IDbContextAccessor` only when its repository is resolved (`EfPersistenceBuilder.cs:157-160`), which MediatR does after
    `TransactionBehavior` opened the transaction.
  - Both resolved: fails with "The specified transaction is not associated with the current connection", even with an identical
    connection string (`UseTransactionAsync` across contexts needs one shared `DbConnection`, which the builder never provides).
- EXECUTED (CAND-302): with one enlisted context and no repository resolved before `Send`, every command fails with
  "No DbContexts registered in scope." (`MultiContextUnitOfWork.cs:36-37`).
- STATIC: `EF/README.md` Scenario 4 presented cross-context atomicity as supported; FS-REL-02a removed the claim pending ADR-REL-007.

## Options
1. **Make it work:** eager enlistment of every enlisted context plus one shared per-scope `DbConnection`. Same database only, no
   distributed transactions, extra composition surface, and it encourages cross-module coupling. Effort M, risk medium.
2. **Reject at composition (2.0).** A transaction covers exactly one context. Cross-module consistency is eventual, through domain
   events written to the outbox in the same transaction (FEAT-701). **Recommended (maintainer decision D7).**
3. Keep and document "not atomic". Rejected: it is the CRITICAL silent partial commit.

## Decision proposed
1. **2.0 supports one transactional EF context per container.** The transactional unit of work (`ITransactionalEFUnitOfWork`, forwarded
   as `ITransactionalUnitOfWork`) tracks that one context. Multi-context code paths that commit more than one context are not offered.
2. **The check is at registration time**, in `EfPersistenceBuilder<TContext>`: the second call that enlists a *different* `TContext` in
   the transactional unit of work throws `InvalidOperationException` before the container is built. Calling it twice on the same
   context stays idempotent. Proposed message:
   > "Dsr.Architecture 2.0 commits one DbContext per transaction. '{EnlistedContext}' is already the transactional context, so
   > '{NewContext}' cannot be enlisted. Give each module its own transaction and propagate changes with domain events through the
   > outbox (see ADR-REL-022 and the 2.0 release notes)."
3. **Defense in depth at runtime:** `MultiContextUnitOfWork.ExecuteInTransactionAsync` fails with the same text if the accessor ever
   holds more than one context (covers hand-written registrations), and it enlists the registered context eagerly at transaction start
   (the CAND-302 L1 fix, owned by FS-REL-02c, not by this ADR).
4. Other EF contexts may still be registered (read models, other modules); their repositories use `IUnitOfWork<TContext>` and are not
   part of the command transaction. Whether writing through them inside a transactional command must also fail is open question 1.
5. A future version may add multi-context atomicity as an additive feature with its own ADR (Option 1).

## Relation to ADR-REL-013 (Accepted 2026-11-30): `.EnlistInMultiContextUnitOfWork()`
ADR-REL-013 defines the public builder method `.EnlistInMultiContextUnitOfWork()` (registers `IDbContextAccessor` and
`ITransactionalEFUnitOfWork → MultiContextUnitOfWork`), shows multi-context composition as "two or more builders", and routes
cross-context atomicity to ADR-REL-007. It is implemented on `main` (`EfPersistenceBuilder.cs:99-104`) and named by the
obsolete-as-error migration messages (`EntityFramework/DependencyInjection.cs:32,35`). It was never published.

**Maintainer resolution C5 (2026-12-02, `docs/Reviews/2026-12-DeepReview/DECISIONS.md` §3 item 4):** remove
`.EnlistInMultiContextUnitOfWork()` from the 2.0 surface and amend ADR-REL-013 accordingly; if the method has a remaining valid
purpose under D7, state it here instead.

**Remaining valid purpose (STATIC, verified 2026-12-02).** The method is the only live registration of the transactional unit of
work in the EF provider: `EfPersistenceBuilder.cs:103` is the one non-obsolete `ITransactionalEFUnitOfWork` registration in `src/`
(the other, `DependencyInjection.cs:317` `AddMultiContextUnitOfWork`, is `[Obsolete(error: true)]`). Without it, an EF consumer
cannot satisfy `.AddTransactions()` (FS-REL-02c forwards `ITransactionalUnitOfWork` to it). Under D7 that purpose survives in a
narrower form: **designating the one EF context per container whose repositories commit through the command transaction.** Other
contexts (read models, other modules) stay on `IUnitOfWork<TContext>` (decision 4), so the choice cannot be implicit when more than
one context is registered.

**What this ADR therefore proposes (Proposed; supersedes the earlier options A–C):**
- The multi-context *meaning* of `.EnlistInMultiContextUnitOfWork()` is removed from the 2.0 surface: decision 2 makes a second
  enlistment of a different context a registration error, and `MultiContextUnitOfWork`'s multi-context code paths are not offered.
- The single-context *purpose* stays and is documented on the method: "Designates this context as the transactional context of the
  container (one per container, ADR-REL-022)". Whether the method keeps its name or is renamed (never published, so a rename breaks
  no consumer; candidate `.UseAsTransactionalContext()`) is open question 3; the maintainer decides when accepting this ADR. If it is
  renamed, the two migration messages and the release notes change with it.
- ADR-REL-013 is amended by **Proposed amendment (5)** in ADR-REL-013 (not accepted; it is accepted together with this ADR, in the
  PR that applies any CLAUDE.md edits it requires, CLAUDE.md §R.2).

## Consequences
- Packages: EF (builder check, runtime guard, XML docs), Application and EF READMEs, release notes ("multi-context transactions are not
  supported in 2.0; one transaction = one context").
- Tests (§R.5): failing-first repro of CAND-301 (silent partial commit) in `Persistence.Conformance.Tests`, inverted by this ADR's FS into
  "second enlistment throws at registration with the message above"; a positive test that one enlisted context commits through
  `AddApplicationPipeline(...).AddTransactions()` end-to-end over PostgreSQL and SQL Server (shared with FS-REL-02c's CAND-302 criterion).
- Recipes (S2 modular monolith) document one context per module and events through the outbox (FEAT-701 is the prerequisite).
- Owning work: FS-REL-02c-APPLICATION (CAND-302 eager enlistment, L1) and FS-REL-06 or a dedicated EF FS for decisions 2–4 (contract change).

## Open questions
1. Should a transactional command that writes through a non-transactional context's repository fail (needs a scope marker), or is
   documentation enough? Recommended: fail, because it is the same silent-loss class.
2. Dapper: does the same one-transaction-one-context rule apply to Dapper contexts? (ADR-REL-013 already throws on a second
   `ITransactionalUnitOfWork` forwarding, which covers EF + Dapper together.)
3. Keep the name `.EnlistInMultiContextUnitOfWork()` with its single-context purpose documented, or rename it (for example
   `.UseAsTransactionalContext()`) and remove the old name from the 2.0 surface? Drafting view: rename, because the old name promises
   multi-context atomicity that 2.0 refuses.
