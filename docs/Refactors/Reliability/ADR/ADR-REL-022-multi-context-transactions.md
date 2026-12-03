# ADR-REL-022: One transactional context per command in 2.0; cross-context consistency goes through domain events and the outbox

- **Status:** Accepted (2026-12-03, RockerInt, maintainer): option 2, corrected to **one transactional context per command** (not per
  container). See "Acceptance" and "Decision (accepted)". Drafted 2026-12-02 from deep review 2026-12 decision D7 (the filename keeps the
  draft's wording).
- **Maintainer resolution C5 (2026-12-02, `docs/Reviews/2026-12-DeepReview/DECISIONS.md` §3 item 4):** see "Relation to ADR-REL-013".
- **Accepted with:** ADR-REL-013 amendments (5) and (6) (same PR, 2026-12-03).
- **Owning spec:** FS-DR-08 (draft, `docs/Claude/featurespecs/FS-DR-08.json`; L3, manual Gate 1).
- **Date:** 2026-12-02
- **Recovery program:** docs/Refactors/Reliability/
- **Defects / candidates:** CAND-301 (= GAP-401, CRITICAL; registered as REL-056), CAND-302 (= GAP-402, HIGH; its single-context fix is L1 and stays in
  FS-REL-02c), REL-041 (atomicity part). Review GAP-414, FEAT-701.
- **Supersedes:** the multi-context atomicity part of REL-041, and its routing to ADR-REL-007 recorded in ADR-REL-013 ("REL-041:
  cross-context atomicity claim → ADR-REL-007"). ADR-REL-007 never addresses multi-context; nothing else in it changes.
- **Affected packages:** Persistence.EntityFramework (`EfPersistenceBuilder`, `MultiContextUnitOfWork`); Application (`TransactionBehavior`
  documentation); EDA.Outbox.EntityFramework (documented as the cross-module path).
- **Public-API impact:** Behavioral and naming. A command whose transactional context is ambiguous fails at startup, and a command that
  writes through a second context fails at runtime. `MultiContextUnitOfWork` and `.EnlistInMultiContextUnitOfWork()` are renamed (decision 6).
  (Draft wording: "the multi-context meaning of `.EnlistInMultiContextUnitOfWork()` is removed; its single-context purpose stays".)
- **ApiCompat classification:** Semantic/breaking for EF (2.0 via §R.1). `MultiContextUnitOfWork` is public and existed in 1.0.5.
- **Must land before 2.0:** Yes.

## Acceptance
Accepted by the maintainer on 2026-12-03, per CLAUDE.md §R.2, together with ADR-REL-013 amendments (5) and (6). This ADR requires no
CLAUDE.md edit. Maintainer's messages, verbatim (the ADR-REL-022 parts; the full messages are in
`docs/Reviews/2026-12-DeepReview/DECISIONS.md` §7):

> ADR-REL-022: accept option 2 with this correction: the rule is one transactional context
> PER COMMAND, not per container. Each module's context can be transactional; a command
> commits atomically in exactly one context; a command that writes through a second
> context fails fast (this settles open question 1). The ADR proposes how a command is
> mapped to its context and must require an S2 test: two modules with their own contexts,
> each command atomic in its own context, a cross-context command failing at runtime with
> an actionable message. Rename MultiContextUnitOfWork and .EnlistInMultiContextUnitOfWork()
> together to names that match this rule (propose them). Accept ADR-REL-013 amendment (5)
> in the same PR (C5 + C6: Use* flags removed). Amend FS-REL-02c's two multi-context
> references. Draft FS-DR-08 as the spec that implements ADR-REL-022.
> If per-command contexts conflict with anything already accepted, stop and report
> instead of accepting.

The per-command rule conflicted with accepted ADR-REL-013 ("one transactional unit of work per container"); that was reported, and the
maintainer resolved it with ADR-REL-013 amendment (6):

> Option 1. Add amendment (6) to ADR-REL-013 in the same PR, with my explicit OK:
> "one transactional unit of work per container" becomes "one transactional context per
> command":
> - Each provider builder may register a transactional unit of work for its own context;
>   registering one twice for the same context stays idempotent.
> - TransactionBehavior selects the unit of work per command through the
>   command-to-context mapping ADR-REL-022 proposes.
> - Zero-config for S1: if exactly one transactional context is registered, every command
>   maps to it implicitly; no mapping configuration is required.
> - With two or more transactional contexts, the mapping is required. A command type with
>   no mapped context, or mapped to more than one, fails at startup (composition-time
>   validation over the registered handler assemblies), not on the first request.
> - A command that writes through a second context at runtime fails fast (ADR-REL-022).
> - Amend FS-REL-02c criterion 8 and ADR-REL-022 open question 2 to match.

"Decision (accepted)" below replaces "Decision proposed" and the proposal in "Relation to ADR-REL-013", which are kept as history.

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

## Decision proposed (2026-12-02 draft; superseded by "Decision (accepted)")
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

## Decision (accepted, 2026-12-03)
**Rule: one transactional context per command.** A container may hold several transactional contexts (for example one per module, EF or
Dapper). Each command commits atomically in exactly one of them. Consistency across contexts is eventual, through domain events written
to the outbox in the committing context's transaction (FEAT-701). Multi-context atomicity is not offered in 2.0 (a later version may add
it as an additive feature with its own ADR, Option 1).

1. **Transactional contexts.** Each provider builder may register a transactional unit of work for its own context (EF: decision 6's
   builder method; Dapper: the builder's `UnitOfWork<TContext>`; Mongo after WP-08). Registering it twice for the same context is
   idempotent. Registering it for a second, different context is allowed (ADR-REL-013 amendment (6)). The draft's "second enlistment of
   a different context throws" is withdrawn.
2. **Command-to-context mapping (proposed shape; FS-DR-08 fixes the final signatures at its Gate 1).**
   - **S1, zero-config:** if exactly one transactional context is registered, every command maps to it implicitly. In the
     single-context case no `.UseAsTransactionalContext(...)` call and no command mapping is required: registering one provider
     context (for example `services.AddEfPersistence<AppDbContext>(o => …).AddRepository<…>()`) plus
     `services.AddApplicationPipeline(configuration, assemblies).AddTransactions()` is enough, and that context is the transactional
     context. `.UseAsTransactionalContext(...)` is needed only to choose among two or more contexts.
   - **Two or more transactional contexts:** the mapping is required. It is declared on the provider builder that designates the
     context, by command assembly, with a per-type form for exceptions:
     ```csharp
     services.AddEfPersistence<OrdersDbContext>(o => …)
         .UseAsTransactionalContext(commands => commands.FromAssemblyContaining<PlaceOrder>());
     services.AddDapperPersistence<BillingDapperContext>(o => …)
         .UseAsTransactionalContext(commands => commands.FromAssemblyContaining<IssueInvoice>()
                                                        .Add<RecalculateInvoice>());
     ```
     Assembly granularity matches the S2 modular monolith (one module = one assembly = one context). The mapping is provider-neutral:
     each builder adds one registration record to the container, defined in Persistence.Abstractions (no EF, Dapper or Mongo type in it,
     Cardinal Rule 2), and Application reads the records. FS-DR-08 decides whether that record is a new public type or reuses keyed
     services; either way it is a public-surface item for Gate 1.
   - **Composition-time validation:** at startup, over the handler assemblies given to `AddApplicationPipeline(...)`, every command type
     that has a handler and runs through `.AddTransactions()` must map to exactly one transactional context. A command type with no
     mapped context, or mapped to more than one, fails startup with an aggregated `InvalidOperationException` that names each command,
     the contexts involved and the builder call that fixes it. Not on the first request.
3. **`TransactionBehavior` selects the unit of work per command** through that mapping, opens the transaction on that context only, and
   commits or rolls back that context only.
4. **A command that writes through a second context fails fast at runtime** (settles open question 1). While a command's transaction
   is open, a save through any other context's unit of work or repository in the same scope throws `InvalidOperationException` before
   anything is written, and the command's own transaction rolls back. Proposed message:
   > "Command '{Command}' commits in '{TransactionalContext}' (one transactional context per command, ADR-REL-022), but it wrote through
   > '{OtherContext}'. Move that write to a command handled by '{OtherContext}', or publish a domain event through the outbox and handle it
   > there (see the 2.0 release notes)."
   Reads through other contexts are allowed. The guard needs a scope marker for the active transactional context; FS-DR-08 defines it
   (internal unless Gate 1 decides otherwise).
5. **Runtime defense in depth:** the EF transactional unit of work tracks exactly its own context. It never snapshots "all contexts in
   the scope" (the CAND-301 cause), and it enlists its context eagerly at transaction start (the CAND-302 L1 fix, owned by FS-REL-02c).
6. **Names (renamed together; neither was published under these names in 2.0, and `MultiContextUnitOfWork` was public in EF 1.0.5):**
   - `MultiContextUnitOfWork` → **`EfTransactionalUnitOfWork<TContext>`**: one transactional unit of work per context, generic over the
     context so several can coexist in one container.
   - `.EnlistInMultiContextUnitOfWork()` → **`.UseAsTransactionalContext(...)`**: designates this context as a transactional context and,
     with two or more, declares which commands it commits (decision 2).
   - **`MultiContextUnitOfWork` keeps an `[Obsolete(error: true)]` stub** until 3.0, following the WP-02a pattern (FS-REL-02a-PERSISTENCE:
     one message constant, a `DEPRECATIONS.md` entry with removal in 3.0, a reflection test of `IsError` and `Message`). Its message
     names `EfTransactionalUnitOfWork<TContext>` and `.UseAsTransactionalContext(...)`. It shipped in EF 1.0.2 to 1.0.5 (EXECUTED
     2026-12-03: the type name is in the `lib/net10.0` assembly of each of those nuget.org packages).
   - **`.EnlistInMultiContextUnitOfWork()` is removed without a stub:** it never shipped (EXECUTED 2026-12-03: absent from every
     published EF assembly, 1.0.0 to 1.0.5).
   - The two obsolete-as-error migration messages in `EntityFramework/DependencyInjection.cs:32,35` change to the new method name, and the
     2.0 release notes list both renames.
7. **Required S2 test (Persistence.Conformance.Tests, real container, Testcontainers, §R.5):** two modules, each with its own context
   and its own command assembly. (a) Each module's command commits atomically in its own context (commit and rollback observed in the
   database). (b) A command that writes through the other module's context fails at runtime with the actionable message above, and
   neither context persists anything. (c) A command type with no mapped context, and one mapped to two contexts, fail at startup with the
   composition message. (d) S1 control: one transactional context, no mapping configured, commands commit. Runs over EF+EF, and over
   EF+Dapper where Dapper's transactional unit of work exists. Plus the CAND-301 repro inverted into (b).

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

**What this ADR proposed (2026-12-02 draft; superseded at acceptance by "Decision (accepted)" decisions 1, 2 and 6, and by ADR-REL-013
amendments (5) and (6)):**
- The multi-context *meaning* of `.EnlistInMultiContextUnitOfWork()` is removed from the 2.0 surface: decision 2 makes a second
  enlistment of a different context a registration error, and `MultiContextUnitOfWork`'s multi-context code paths are not offered.
- The single-context *purpose* stays and is documented on the method: "Designates this context as the transactional context of the
  container (one per container, ADR-REL-022)". Whether the method keeps its name or is renamed (never published, so a rename breaks
  no consumer; candidate `.UseAsTransactionalContext()`) is open question 3; the maintainer decides when accepting this ADR. If it is
  renamed, the two migration messages and the release notes change with it.
- ADR-REL-013 is amended by **Proposed amendment (5)** in ADR-REL-013 (not accepted; it is accepted together with this ADR, in the
  PR that applies any CLAUDE.md edits it requires, CLAUDE.md §R.2).

## Consequences
- Packages: EF and Dapper (transactional unit of work per context, `.UseAsTransactionalContext(...)`, runtime guard, XML docs),
  Persistence.Abstractions (the provider-neutral mapping record, decision 2), Application (`TransactionBehavior` selection and the
  composition-time validation), Application and EF/Dapper READMEs, release notes ("one transactional context per command; cross-context
  writes fail; use domain events through the outbox"; the two renames).
- Tests (§R.5): failing-first repro of CAND-301 (silent partial commit) in `Persistence.Conformance.Tests`, inverted by FS-DR-08 into
  decision 7 (b) (the cross-context write fails at runtime with the message above); the decision 7 S2 test; a positive test that one
  transactional context commits through `AddApplicationPipeline(...).AddTransactions()` end-to-end over PostgreSQL and SQL Server
  (shared with FS-REL-02c's CAND-302 criterion). (Draft wording: "second enlistment throws at registration".)
- Recipes (S2 modular monolith) document one context per module and events through the outbox (FEAT-701 is the prerequisite).
- Owning work: FS-REL-02c-APPLICATION (CAND-302 eager enlistment, L1) and **FS-DR-08** (this ADR's decisions 1–7, contract change, L3,
  manual Gate 1). (Draft wording: "FS-REL-06 or a dedicated EF FS for decisions 2–4".)

## Open questions (all settled at acceptance, 2026-12-03)
1. ~~Should a transactional command that writes through a non-transactional context's repository fail?~~ Yes: it fails fast at runtime
   (decision 4).
2. ~~Dapper: does the same rule apply?~~ Yes, provider-neutrally: a Dapper context can be a transactional context like an EF one, and
   each command commits in exactly one transactional context, whatever its provider (decisions 1–3). ADR-REL-013's "a second
   `ITransactionalUnitOfWork` forwarding throws" is replaced by amendment (6).
3. ~~Keep or rename `.EnlistInMultiContextUnitOfWork()`?~~ Renamed together with `MultiContextUnitOfWork` (decision 6).
