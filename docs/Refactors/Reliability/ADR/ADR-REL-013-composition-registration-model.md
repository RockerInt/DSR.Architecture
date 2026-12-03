# ADR-REL-013: Composition registration model (per-context builders, closed repository registration)

- **Status:** Accepted (2026-11-30, RockerInt, maintainer). See "Acceptance".
- **Amendments accepted 2026-12-03 (RockerInt, maintainer), with ADR-REL-022:** amendment (5) (removes the default-on `Use*` flags;
  narrows `.EnlistInMultiContextUnitOfWork()`) and amendment (6) (one transactional context per command replaces one transactional unit
  of work per container). Where they conflict with the accepted text below, the amendments win. See "Acceptance of amendments (5) and (6)".
- **Date:** 2026-11-29. **Revised:** 2026-11-30 (see Revisions 2026-11-30, (2), (3) and (4)).
- **Recovery program:** docs/Refactors/Reliability/
- **Defects (contract-change parts, decided here):**
  - REL-001: all parts.
  - REL-038: all parts.
  - REL-041: registration parts (`IDbContextAccessor`, EF constructor ambiguity).
  - REL-036: the default `IEventContextAccessor`.
  - REL-037: registration parts (`ITransactionalUnitOfWork`; behaviors whose dependencies have no framework implementation).
  - REL-042: registration parts (captive `IndexInitializer`, `IOutboxMessageHandler`, the duplicate `OutboxDispatcherOptions`).
- **Defects fixed as L1 inside WP-02 (no public-surface change; not decided here):**
  - REL-010.
  - REL-031: DI part.
  - REL-036: the R1 error text and the Kafka validation message.
  - See "Defect classification".
- **Defect parts owned by other ADRs:**
  - REL-041: cross-context atomicity claim → ADR-REL-007.
  - REL-042: index-creation failure visibility → ADR-REL-011.
  - REL-037: error-category loss → ADR-REL-008.
- **Affected packages:**
  - Persistence.EntityFramework, Persistence.Mongo, Persistence.Dapper.
  - Infrastructure.Caching.
  - Infrastructure.EDA (the `IEventContextAccessor` default in `AddEda`).
  - Application (new entry point `AddApplicationPipeline` → `ApplicationPipelineBuilder`; `AddDsrApplication` removed;
    `AddApplicationServices` (published 1.0.5) restored as `[Obsolete(error: true)]` stubs; `ApplicationPipelineOptions` loses
    `UseTransaction`, `UseIdempotency` and `UseDomainEventDispatch`).
  - Persistence.Abstractions (one new public type, `RepositoryRegistration<TId,TAggregate>`, and a new package reference to
    `Microsoft.Extensions.DependencyInjection.Abstractions`).
- **Change level:** §B L3 (public surface change).
- **Public-API impact:** **Breaking.**
  - New per-context builder entry points and per-aggregate registration methods.
  - Old EF registration methods (published 1.0.5) become `[Obsolete(error: true)]`; old Mongo, Dapper and Caching
    registration methods (never published) are removed.
  - Public types change: `IndexInitializer<TContext>` constructor, Mongo `OutboxDispatcherOptions` name.
  - `AddDsrApplication` (never published) is removed. The published 1.0.5 `AddApplicationServices` overloads return as
    `[Obsolete(error: true)]` stubs. The new `AddApplicationPipeline` makes transactions, idempotency and domain-event dispatch opt-in.
  - `ApplicationPipelineOptions` loses `UseTransaction`, `UseIdempotency` and `UseDomainEventDispatch`. Its section is bound with
    `ErrorOnUnknownConfiguration = true`, so a 1.0.5 `appsettings` that still sets those keys fails at startup.
- **ApiCompat classification:** Breaking. See Versioning.
- **Must land before 2.0:** Yes (blocks every other WP's composition tests; §R.7).

## Acceptance
Accepted by the maintainer on 2026-11-30, per CLAUDE.md §R.2. The accepted text is this ADR as merged on `main` at `6ec853c`
(Revisions 2026-11-30 to (4) included). The revision sections below keep their "Status stays Proposed" lines as history.
Maintainer's message, verbatim:

> I, RockerInt (maintainer), accept ADR-REL-013 as merged on main at 6ec853c, per
> CLAUDE.md §R.2. Record it: branch docs/accept-adr-rel-013; set Status to "Accepted
> (2026-11-30, RockerInt, maintainer)"; add an "Acceptance" section quoting this message
> verbatim; update the ADR index/README status table; in WorkPackages.md mark
> ADR-REL-013 as satisfied for WP-02 (WP-01 is still a prerequisite); leave
> FS-REL-02-COMPOSITION a draft. Do not change any other ADR. Open a PR, wait for
> required checks, merge, report.

## Acceptance of amendments (5) and (6)
Accepted by the maintainer on 2026-12-03, per CLAUDE.md §R.2, in the PR that accepts ADR-REL-022. Neither amendment requires a CLAUDE.md
edit. Maintainer's words, verbatim (full messages in `docs/Reviews/2026-12-DeepReview/DECISIONS.md` §7):

> Accept ADR-REL-013 amendment (5) in the same PR (C5 + C6: Use* flags removed).

> Option 1. Add amendment (6) to ADR-REL-013 in the same PR, with my explicit OK:
> "one transactional unit of work per container" becomes "one transactional context per
> command":

(followed by the six points recorded in amendment (6) below). Amendment (6) supersedes accepted text that never shipped: the
"second forwarding throws" guard is built by FS-REL-02c and is not on `main` or in any published package, so no consumer is affected.

## Revision 2026-11-30
Status stays **Proposed**. Changes from the 2026-11-29 draft:
- **Defects and Affected packages** now match the classification of the defects WP-02 closes (section "Defect classification").
  - Infrastructure.EDA is **in**: REL-036's default `IEventContextAccessor` changes what `AddEda` registers. ADR-REL-012's table
    already listed EDA, so this ADR was the wrong one.
  - Application is **in** (REL-037). ADR-REL-012's table row is corrected to add it.
  - Persistence.Abstractions is **in** (one new type).
- **Decision:**
  - Option 1 only.
  - Option 3 (model scanning) is deferred to a possible additive minor after 2.0.
  - New entry points return a per-context builder.
- **Specified:**
  - Old methods are `[Obsolete(error: true)]` in 2.0 and removed in 3.0.
  - Per-mode registrations.
  - Duplicate-aggregate rule.
  - EF constructor ambiguity.
  - `IDbContextAccessor`.
  - Unregistered-repository behavior (standard container error).
  - Caching chained on the builder.
  - Composition-test rules.
- **Versioning:** the "EF/Mongo published" reasoning is removed. Published Mongo 1.0.7 is a different design that shares no API
  with this repository (DefectRegister REL-001, EXECUTED 2026-11-30), so the "practical break is small" claim is kept for EF 1.0.5 only.
- **Gate 1 and prerequisites** stated (section "Change level, Gate 1, prerequisites").

## Revision 2026-11-30 (2)
Status stays **Proposed**. Changes from Revision 2026-11-30:
- **Application:**
  - `AddDsrApplication` becomes `[Obsolete(error: true)]` instead of changing its defaults (superseded by Revision 2026-11-30 (3): removed).
  - A new entry point `AddApplicationPipeline(…)` returns `ApplicationPipelineBuilder`.
  - The decision cites the published Application 1.0.5 evidence (DefectRegister REL-037, EXECUTED 2026-11-30).
- **Old methods:**
  - `[Obsolete(error: true)]` applies to the **EF** methods only (published 1.0.5).
  - Mongo, Dapper and Caching old methods are **removed** at 2.0 (§R.1: never published).
- **`RepositoryRegistration<TId,TAggregate>`:**
  - Exact public members are listed.
  - The one-owner index moves into it, so no package needs `InternalsVisibleTo`.
- **Opt-in validation probes:** lifetimes are specified (scoped). Mongo + `.AddTransactions()` fails at build until WP-08, and
  a composition test asserts it.
- **Caching:** refers to "the accepted option of ADR-REL-004" instead of assuming option B. Option B's behavior stays the current
  proposal.

## Revision 2026-11-30 (3)
Status stays **Proposed**. Changes from Revision 2026-11-30 (2):
- **`AddDsrApplication`** (never published) is **removed** at 2.0, like the Mongo, Dapper and Caching methods (§R.1). The
  "obsolete by maintainer decision" text is withdrawn.
- **`AddApplicationServices`** (the published 1.0.5 name) returns as `[Obsolete(error: true)]` stubs, removed in 3.0.
  - `ApplicationPipelineOptions` still exists (`Application/Settings/ApplicationPipelineOptions.cs:7`, same namespace as 1.0.5),
    so **both** 1.0.5 overloads are shipped.
  - Their bodies throw `NotSupportedException` with the same message.
- **Message and release notes** state how the transaction source changed (1.0.5 `IUnitOfWork` → 2.0 forwarded
  `ITransactionalUnitOfWork`), citing DefectRegister REL-037 (EXECUTED 2026-11-30).
- **The name `ApplicationPipelineBuilder`** is accepted as written.
- **Consequences:** the open question about `AddApplicationServices` is replaced by this decision.

## Revision 2026-11-30 (4)
Status stays **Proposed**. Changes from Revision 2026-11-30 (3):
- **`ApplicationPipelineOptions` in 2.0** loses `UseTransaction`, `UseIdempotency` and `UseDomainEventDispatch`.
  - The builder opt-ins (`.AddTransactions()`, `.AddIdempotency()`, `.AddDomainEventDispatch()`) are the only source of truth
    (§F.7). A flag next to an opt-in would be a second switch for the same behavior.
  - The flags for default-on behaviors stay: `UseValidation`, `UseAuthorization`, `UseLogging`, `UseMetrics`, `UseExceptionHandling`.
- **`AddApplicationPipeline` binds `Application:Pipeline` with `BinderOptions.ErrorOnUnknownConfiguration = true`**, so an
  unknown key fails at startup.
  - If the unknown key is one of the three removed flags, the exception message names the replacing opt-in, for example
    `"UseTransaction was removed in 2.0; call .AddTransactions() on AddApplicationPipeline(...)"`.
  - **Reason:** the default binder ignores unknown keys. A 1.0.5 `appsettings` with `"UseTransaction": true` would otherwise be
    silently ignored, and since 2.0 registers `TransactionBehavior` only through `.AddTransactions()`, that is a silent loss of
    commits.
  - See "Options binding" under "`ITransactionalUnitOfWork` and Application behaviors".
- **The compiler message constant** for the `AddApplicationServices` stubs is replaced by a shorter one. The provider list
  (EF multi-context, Dapper, Mongo after WP-08) stays in the release notes.
- **The release-notes migration section** adds the `appsettings` change, with a before/after snippet.

## Amendment (5), 2026-12-02: accepted 2026-12-03
Drafted as a Proposed amendment; accepted on 2026-12-03 (see "Acceptance of amendments (5) and (6)"). Where it conflicts with the
accepted text above, it wins. Source: maintainer resolutions C5 and C6
(`docs/Reviews/2026-12-DeepReview/DECISIONS.md` §3 items 4 and 5, §4).
- **Amends Revision (4), `ApplicationPipelineOptions` (C6).** The flags for default-on behaviors are removed too: `UseValidation`,
  `UseAuthorization`, `UseLogging`, `UseMetrics` and `UseExceptionHandling` do not exist in 2.0.
  - Behaviors are enabled only through builder methods. `AddApplicationPipeline(...)` registers Validation, Authorization, Logging,
    Metrics and ExceptionHandling; `.AddTransactions()`, `.AddIdempotency()` and `.AddDomainEventDispatch()` add the opt-ins. No
    configuration key enables or disables a behavior.
  - Reason: the flags are bound and never read (REL-062, EXECUTED), and a flag beside a builder method is a second switch for the
    same behavior (§F.7), which Revision (4) already used as the reason for removing the other three.
  - The `ErrorOnUnknownConfiguration` binding from Revision (4) stays, so any of the eight removed `Use*` keys in
    `Application:Pipeline` fails at startup with a message that names the replacement (a builder method, or "always on in 2.0").
  - Whether `ApplicationPipelineOptions` keeps any member (and so whether the type and the `Application:Pipeline` section stay) is
    decided by FS-REL-02c; `LoggingRedactionOptions.PayloadLogging` must be read or removed (REL-062).
  - Open: 2.0 offers no way to switch a default-on behavior off. If a consumer need appears, it is an additive builder method.
- **Amends "Entry points" / `IDbContextAccessor` (C5).** The multi-context meaning of `.EnlistInMultiContextUnitOfWork()` is removed
  from the 2.0 surface (ADR-REL-022, D7). Its remaining purpose, designating a transactional context, is stated in ADR-REL-022, which
  also decides its final name. The routing "REL-041: cross-context atomicity claim → ADR-REL-007" is replaced by ADR-REL-022.
  - At acceptance (2026-12-03), "one transactional EF context per container" in this bullet's draft is replaced by amendment (6), and
    ADR-REL-022 decision 6 renames the method to `.UseAsTransactionalContext(...)` and `MultiContextUnitOfWork` to
    `EfTransactionalUnitOfWork<TContext>`.

## Amendment (6), 2026-12-03: accepted 2026-12-03
Source: the maintainer's explicit OK of 2026-12-03 (Option 1, `docs/Reviews/2026-12-DeepReview/DECISIONS.md` §7), after the
per-command rule of ADR-REL-022 was reported as conflicting with this ADR. Where it conflicts with the accepted text above, it wins.
- **Amends "`ITransactionalUnitOfWork` and Application behaviors": "one transactional unit of work per container" becomes "one
  transactional context per command".** The accepted sentence "If a second provider forwards it, registration throws (one
  transactional unit of work per container)" is withdrawn.
  - Each provider builder may register a transactional unit of work for its own context. Registering one twice for the same context
    stays idempotent. A second, different context (same or another provider) is allowed.
  - `TransactionBehavior` selects the unit of work per command through the command-to-context mapping of ADR-REL-022 (decision 2).
    It no longer depends on a single unkeyed `ITransactionalUnitOfWork`; how each provider exposes its per-context unit of work to
    Application (a mapping record in Persistence.Abstractions or keyed services) is fixed by FS-DR-08 at its Gate 1.
  - **Zero-config for S1:** if exactly one transactional context is registered, every command maps to it implicitly; no mapping
    configuration is required.
  - With two or more transactional contexts, the mapping is required. A command type with no mapped context, or mapped to more than one,
    fails at startup (composition-time validation over the registered handler assemblies), not on the first request.
  - A command that writes through a second context at runtime fails fast (ADR-REL-022 decision 4).
- **Consequential text in this ADR that the amendments supersede** (kept above as accepted history): "EF: on
  `.EnlistInMultiContextUnitOfWork()`" and "EF with `.EnlistInMultiContextUnitOfWork()`, or Dapper" read "EF with
  `.UseAsTransactionalContext(...)`, or Dapper"; "scoped `ITransactionalEFUnitOfWork` → `MultiContextUnitOfWork`" reads "the context's
  `EfTransactionalUnitOfWork<TContext>`"; the release-notes provider list "EF multi-context, Dapper, Mongo after WP-08" reads "EF or
  Dapper, one transactional context per command; Mongo after WP-08".
- **Owning work:** FS-REL-02c-APPLICATION (criterion 8, per-context registration and the S1 path) and FS-DR-08 (the mapping, its
  startup validation and the runtime guard; ADR-REL-022).
- **Amends ADR-REL-022 open question 2** (Dapper), now settled there: the rule is provider-neutral.

## Why an ADR is needed (RootCauses H3)
REL-001 cannot be fixed by a one-line change. `IRepository<TId,TAggregate>` cannot be mapped to
`EFRepository<TContext,TId,TAggregate>` as an open generic, because `TContext` is not inferable. Every fix changes what consumers
call or what the container contains. That is an L3 change.

## Options
1. **Closed registration per aggregate:**
   `services.AddEfPersistence<AppDbContext>(o => …).AddRepository<Guid, Order>()` (and equivalents for Mongo and Dapper).
   - Explicit, ValidateOnBuild-friendly, works with the caching decorator (REL-038).
   - Cost: one line per aggregate.
2. **2-arity adapter types per context:** a generated or closed-generic `EfRepository<TId,TAggregate>` that resolves the single
   registered context through a context-locator service (e.g. `IDbContextResolver<TAggregate>`).
   - Open-generic friendly.
   - Hides which context owns an aggregate, and multi-context setups need a model-based lookup.
3. **Model-scanning registration:** inspect `DbContext.Model` (EF), configured collections (Mongo) or table attributes (Dapper)
   at startup, and register closed types for every mapped aggregate.
   - Zero per-aggregate lines.
   - Requires building a model at registration time (EF), and is opaque.

## Decision proposed: Option 1 only

### Entry points and builders
- **Each provider gets one entry point** that registers the context and its unit of work and returns a per-context builder:
  - `services.AddEfPersistence<TContext>(Action<DbContextOptionsBuilder> options)` → `EfPersistenceBuilder<TContext>`
  - `services.AddMongoPersistence<TContext>(Action<MongoDbContextOptions> options)` → `MongoPersistenceBuilder<TContext>`
  - `services.AddDapperPersistence<TContext>(Action<DapperDbContextOptions> options)` → `DapperPersistenceBuilder<TContext>`
- **`TContext` is bound by the builder.** Every repository registered through a builder is a closed type over that builder's
  `TContext`, which removes the arity problem (REL-001).
- **Multi-context composition** is two or more builders, one per context:
  ```csharp
  services.AddEfPersistence<OrdersDb>(o => …).AddRepository<Guid, Order>();
  services.AddEfPersistence<BillingDb>(o => …).AddRepository<Guid, Invoice>();
  ```
- **Builder members are explicit methods, not flags** (§F.7):
  - Per-aggregate registration (below).
  - EF `.EnlistInMultiContextUnitOfWork()`.
  - Mongo `.WithOutbox<THandler>(Action<MongoOutboxDispatcherOptions>? configure = null)`.
  - Caching (below).

### Repository registration per mode (3d)
A **mode** is the per-aggregate method used. Each method registers **closed** scoped services only:

| Method on the builder | Registers | Implementation |
|---|---|---|
| `.AddRepository<TId,TAggregate>()` (unified) | `IRepository<TId,TAggregate>`, plus `IReadRepository<TId,TAggregate>` and `IWriteRepository<TId,TAggregate>` forwarding to the **same scoped instance** | EF `EFRepository<TContext,TId,TAggregate>`, Mongo `MongoRepository<…>`, Dapper `DapperRepository<…>` |
| `.AddReadRepository<TId,TAggregate>()` (read) | `IReadRepository<TId,TAggregate>` only | EF `ReadEFRepository<…>`, Mongo `MongoReadRepository<…>`, Dapper `DapperReadRepository<…>` |
| `.AddWriteRepository<TId,TAggregate>()` (write) | `IWriteRepository<TId,TAggregate>` only | EF `WriteEFRepository<…>`, Mongo `MongoWriteRepository<…>`, Dapper `DapperWriteRepository<…>` |

This replaces three different shapes in the current code:
- EF unified registers `IRepository` only (`EntityFramework/DependencyInjection.cs:176`).
- Mongo unified registers `IReadRepository` and `IWriteRepository` but no `IRepository` (`Mongo/DependencyInjection.cs:57-58`).
- Dapper registers all three, as unrelated instances (`Dapper/DependencyInjection.cs:43-45`).

### One owner per aggregate
- **Registering the same `(TId, TAggregate)` a second time throws `InvalidOperationException` at registration.** This applies
  whether the second registration is in another context, another provider, or another mode in the same context.
  - The message names both contexts.
  - The check runs inside `RepositoryRegistration<TId,TAggregate>.Add` (Persistence.Abstractions), which every provider builder
    calls. The registration index is a private type of that class, stored in the `IServiceCollection` as one singleton instance
    descriptor. Because the index is never touched from another package, no `InternalsVisibleTo` is needed.
  - The check does not depend on call order.
- Consequence: splitting one aggregate's reads and writes across two contexts (e.g. a read replica) is not supported by 2.0. If
  it is wanted later, it is an additive change with its own ADR.

### EF constructor ambiguity and `IDbContextAccessor` (REL-041, registration parts)
- **Constructors:** `EFRepository` (`EFRepository.cs:25,35`), `ReadEFRepository` (`ReadEFRepository.cs:25,35`) and
  `WriteEFRepository` (`WriteEFRepository.cs:24,31`) each have two constructors of equal length (`IUnitOfWork<TContext>` vs
  `ITransactionalEFUnitOfWork`).
  - The builder registers every EF repository through a **factory that calls exactly one constructor**. The container never
    chooses between them.
  - By default the factory uses the `IUnitOfWork<TContext>` constructor. On a context that called
    `.EnlistInMultiContextUnitOfWork()`, it uses the `ITransactionalEFUnitOfWork` constructor.
  - The public constructors are unchanged in 2.0.
- **`IDbContextAccessor`:** `.EnlistInMultiContextUnitOfWork()` registers, with `TryAdd` and once per container:
  - scoped `IDbContextAccessor` → `ScopedDbContextAccessor` (`ScopedDbContextAccessor.cs:10`, today never registered);
  - scoped `ITransactionalEFUnitOfWork` → `MultiContextUnitOfWork`;
  - the context's tracked registration.

  This replaces `AddTrackedDbContext` (`EntityFramework/DependencyInjection.cs:234`) and `AddMultiContextUnitOfWork` (`:252`), whose
  open-generic repository registrations (`:254-256`) have the REL-001 arity defect.
- **Out of scope here:** the README claim that the multi-context unit of work is atomic across contexts (`EF/README.md:33`). That
  is a write-semantics question for ADR-REL-007 (WP-06). Until it is decided, the claim is removed from the README.

### `ITransactionalUnitOfWork` and Application behaviors (REL-037, registration part)
- **`ITransactionalUnitOfWork`:** a builder that registers a transactional unit of work also forwards
  `Dsr.Architecture.Persistence.Abstractions.ITransactionalUnitOfWork` to it.
  - EF: on `.EnlistInMultiContextUnitOfWork()`.
  - Dapper: the builder's `UnitOfWork<TContext>`, which already implements `ITransactionalDapperUnitOfWork`
    (`Dapper/UnitOfWork.cs:11`).
  - Mongo: nothing until WP-08 defines a transactional unit of work. `ITransactionalMongoUnitOfWork` has no implementation today.
  - If a second provider forwards it, registration throws (one transactional unit of work per container).
- **Application behaviors (Revision 2026-11-30 (2)):**
  - Today `AddDsrApplication` (`Application/DependencyInjection.cs:68-70`) always registers `IdempotencyBehavior`,
    `TransactionBehavior` and `DomainEventDispatchBehavior`. Their dependencies are `IIdempotencyStore`, `ITransactionalUnitOfWork`,
    `IDomainEventCollector` and `IDomainEventDispatcher`, and some have no framework implementation.
  - MediatR registers behaviors as open generics, which `ValidateOnBuild` does not check, so a missing dependency surfaces on the
    first `Send`.
  - **Evidence that a silent default change is unsafe** (published Application 1.0.5, EXECUTED 2026-11-30; DefectRegister REL-037):
    - 1.0.5's `AddApplicationServices()` registers `TransactionBehavior` **by default**: `ApplicationPipelineOptions.UseTransaction`
      defaults to `true`.
    - With a consumer `IUnitOfWork`, one `Send` ran the handler and called `CompleteAsync` once, so the behavior committed.
    - A consumer moving to a same-named method whose default no longer registers the behavior would compile, build and run, and
      silently stop committing.
  - **Decision (Revision 2026-11-30 (3)):**
    - `AddDsrApplication` was never published (1.0.5's name is `AddApplicationServices`). It is **removed** at 2.0 (§R.1),
      like the unpublished Mongo, Dapper and Caching methods.
    - The published 1.0.5 overloads return as **`[Obsolete(error: true)]` stubs**, removed in 3.0 (`DEPRECATIONS.md` entry):
      ```csharp
      [Obsolete(Message, error: true)]
      public static IServiceCollection AddApplicationServices(this IServiceCollection services)
          => throw new NotSupportedException(Message);

      [Obsolete(Message, error: true)]
      public static IServiceCollection AddApplicationServices(
          this IServiceCollection services, Action<ApplicationPipelineOptions> configure)
          => throw new NotSupportedException(Message);
      ```
    - The second overload is possible because `ApplicationPipelineOptions` still exists in the same namespace
      (`Application/Settings/ApplicationPipelineOptions.cs:7`). In 2.0 it has `init`-only properties and no longer has the three
      opt-in flags (Revision 2026-11-30 (4)), but any 1.0.5 call site hits the obsolete error first.
    - The stubs never keep the old name with changed semantics: they cannot be called.
    - **`Message`** (one constant, kept short enough for a compiler error; replaced by Revision 2026-11-30 (4)):
      `"AddApplicationServices was removed in 2.0. Use services.AddApplicationPipeline(configuration, assemblies).AddTransactions(). Transactions now commit through a provider's ITransactionalUnitOfWork, not your Domain IUnitOfWork. See the 2.0 release notes (REL-037)."`
    - The provider list (EF multi-context or Dapper; Mongo after WP-08) is in the release notes, not in the message.
  - **Release-notes migration section (Application)** carries the detail:
    - **In 1.0.5:** `AddApplicationServices()` registered `TransactionBehavior` by default (`UseTransaction = true`), and it
      committed through the consumer-registered `Dsr.Architecture.Domain.Abstractions.Repositories.IUnitOfWork` (`CompleteAsync`).
      Without that registration, `Send` threw `InvalidOperationException` (DefectRegister REL-037, EXECUTED 2026-11-30).
    - **In 2.0:**
      - `TransactionBehavior` depends on `Dsr.Architecture.Persistence.Abstractions.ITransactionalUnitOfWork`, which a provider
        builder forwards. Domain's `IUnitOfWork` is no longer used.
      - Transactions run only after `services.AddApplicationPipeline(configuration, assemblies).AddTransactions()` **and** with
        a provider that registers one: EF with `.EnlistInMultiContextUnitOfWork()`, or Dapper. Mongo is supported after WP-08;
        until then `.AddTransactions()` with Mongo fails `ValidateOnBuild`.
      - A consumer-registered Domain `IUnitOfWork` no longer causes commits.
    - Idempotency and domain-event dispatch are likewise opt-in (`.AddIdempotency()`, `.AddDomainEventDispatch()`).
    - A migration snippet from `AddApplicationServices(o => …)` to `AddApplicationPipeline(…)` plus opt-ins.
    - **`appsettings` change (Revision 2026-11-30 (4)):** remove `UseTransaction`, `UseIdempotency` and `UseDomainEventDispatch`
      from `Application:Pipeline` and call the matching opt-ins instead. Startup fails while any of the three keys remains,
      whatever its value, with a message naming the opt-in. Any other unknown key in the section also fails startup.

      Before (1.0.5):
      ```json
      "Application": {
        "Pipeline": {
          "UseLogging": true,
          "UseTransaction": true,
          "UseIdempotency": true,
          "UseDomainEventDispatch": true
        }
      }
      ```
      After (2.0):
      ```json
      "Application": {
        "Pipeline": {
          "UseLogging": true
        }
      }
      ```
      ```csharp
      services.AddApplicationPipeline(configuration, assemblies)
          .AddTransactions()
          .AddIdempotency()
          .AddDomainEventDispatch();
      ```
  - **New entry point:** `services.AddApplicationPipeline(IConfiguration configuration, params Assembly[] scanAssemblies)` →
    `ApplicationPipelineBuilder`.
    - Naming follows the persistence builders: `Add<Area>` returns `<Area>Builder` (`AddEfPersistence` → `EfPersistenceBuilder`),
      so `AddApplicationPipeline` → `ApplicationPipelineBuilder`.
    - It also matches 1.0.5's `ApplicationPipelineOptions`.
    - The name `ApplicationBuilder` is **not** used: it collides with ASP.NET Core's `Microsoft.AspNetCore.Builder.ApplicationBuilder`,
      which the Api package's consumers have in scope. That is an AI-usability and ambiguity cost (§D priority 5).
  - **Default behaviors:** Validation, Authorization, Logging, Metrics and ExceptionHandling, whose dependencies are optional or
    registered.
  - **Opt-ins:** `.AddTransactions()` (`TransactionBehavior`), `.AddIdempotency()` (`IdempotencyBehavior`),
    `.AddDomainEventDispatch()` (`DomainEventDispatchBehavior`). Each one returns the builder.
  - **Options binding (Revision 2026-11-30 (4)):**
    - `ApplicationPipelineOptions` in 2.0 keeps `SectionName = "Application:Pipeline"` and the flags `UseValidation`,
      `UseAuthorization`, `UseLogging`, `UseMetrics` and `UseExceptionHandling` (default `true`). `UseTransaction`,
      `UseIdempotency` and `UseDomainEventDispatch` are removed; the opt-ins are the only source of truth (§F.7).
    - `AddApplicationPipeline` binds the section with `BinderOptions.ErrorOnUnknownConfiguration = true`.
    - **Removed keys first.** Before the binder runs, it checks the section's keys (case-insensitive, as configuration keys are)
      for the three removed flags and throws `InvalidOperationException` naming the replacing opt-in:

      | Key | Message |
      |---|---|
      | `UseTransaction` | `UseTransaction was removed in 2.0; call .AddTransactions() on AddApplicationPipeline(...)` |
      | `UseIdempotency` | `UseIdempotency was removed in 2.0; call .AddIdempotency() on AddApplicationPipeline(...)` |
      | `UseDomainEventDispatch` | `UseDomainEventDispatch was removed in 2.0; call .AddDomainEventDispatch() on AddApplicationPipeline(...)` |

      - The check is on presence, not value: `"UseTransaction": false` fails too, because the key shows unmigrated configuration.
      - If several removed keys are present, the message names each one.
      - This check exists because the binder's own unknown-key error does not name the replacement.
    - **Other unknown keys** fail with the binder's own `InvalidOperationException`, which names the key.
    - **When it fails:** `services.Configure<T>(section, …)` binds lazily, on the first `IOptions<T>` resolution, which would move
      the failure to the first `Send`. So `AddApplicationPipeline` binds eagerly when it is called, from the `IConfiguration` it
      receives, and registers the bound instance. The exception is thrown during host composition, before the container is built.
    - **Reason:** the default binder ignores unknown keys. A 1.0.5 `appsettings` with `"UseTransaction": true` would otherwise be
      silently ignored, and 2.0 registers `TransactionBehavior` only through `.AddTransactions()`: a silent loss of commits.
    - `ErrorOnUnknownConfiguration` applies to `Application:Pipeline` only.
  - **Validation probes (lifetimes):**
    - Each opt-in also registers one closed, **scoped**, internal probe type whose constructor takes that behavior's dependencies:
      - `TransactionProbe(ITransactionalUnitOfWork, IDomainEventCollector)`;
      - `IdempotencyProbe(IIdempotencyStore)`;
      - `DomainEventDispatchProbe(IDomainEventCollector, IDomainEventDispatcher)`.
    - `ValidateOnBuild` validates closed descriptors, so a missing dependency fails the build with the standard container error.
    - Scoped is required: a scoped probe may depend on singleton, scoped or transient services, so `ValidateScopes` passes
      whatever lifetime the dependency has (`ITransactionalUnitOfWork` and `IDomainEventCollector` are scoped). A singleton probe
      would fail `ValidateScopes` as a captive dependency.
    - Probes are never resolved at runtime. They are internal to Application, with no `InternalsVisibleTo`.
  - **Mongo + `.AddTransactions()`:**
    - Until WP-08 defines a Mongo transactional unit of work, the Mongo builder forwards no `ITransactionalUnitOfWork`.
    - So a container composed with `AddMongoPersistence<…>()` and `AddApplicationPipeline(…).AddTransactions()` **fails at build**
      (`ValidateOnBuild`) with the standard error naming `ITransactionalUnitOfWork`.
    - Without `ValidateOnBuild` it fails on the first command `Send`, as in 1.0.5.
    - A composition test asserts the build failure. WP-08 inverts it.
  - Error-category loss in `TransactionBehavior` (`TransactionBehavior.cs:86-97`) stays with ADR-REL-008.

### EDA default `IEventContextAccessor` (REL-036)
- `IEventBus` requires `Domain.Events.IEventContextAccessor` (`EDA/Configuration/EdaServiceCollectionExtensions.cs:106`). No
  implementation ships.
- `AddEda` registers an internal scoped default with `TryAdd`, so a consumer registration still wins.

### Mongo outbox composition (REL-042, registration parts)
- **Captive dependency:** `IndexInitializer<TContext>` is a public hosted service whose public constructor takes the scoped
  `TContext` (`Mongo/Indexing/IndexInitializer.cs:29,40`), and it is registered as a singleton (`Mongo/DependencyInjection.cs:161`).
  - In 2.0 it becomes `internal sealed` and takes `IServiceScopeFactory`.
  - It is registered by `MongoPersistenceBuilder` (indexes) and `.WithOutbox<THandler>()`.
- **`IOutboxMessageHandler`:** the public interface (`Mongo/Outbox/OutboxDispatcher.cs:156`) has no implementation, but the
  dispatcher requires it (`:59`).
  - `.WithOutbox<THandler>()` takes the handler type, so the requirement is part of the signature.
  - `THandler : class, IOutboxMessageHandler`; it is registered scoped.
- **Duplicate options type:** there are two public `OutboxDispatcherOptions`:
  - `Infrastructure.EDA/Dispatch/OutboxDispatcherOptions.cs:8`;
  - `Persistence.Mongo/Outbox/OutboxDispatcher.cs:137`.

  The Mongo one is renamed `MongoOutboxDispatcherOptions`. Unifying the Mongo outbox with the EDA outbox is ADR-REL-001's question.
- **Out of scope here:** index creation that fails only in the log (`IndexInitializer.cs:122-127`). Making it visible (startup
  failure or health check) is ADR-REL-011.

### Old registration methods (3c; Revision 2026-11-30 (2))
- **EF (published 1.0.5):** `AddUnifiedPersistence`, `AddReadOnlyPersistence`, `AddWritePersistence`, `AddTrackedDbContext` and
  `AddMultiContextUnitOfWork` are `[Obsolete(error: true)]` in 2.0.
  - Each message carries the migration snippet, for example:
    `"Use services.AddEfPersistence<TContext>(o => …).AddRepository<TId, TAggregate>(); see the 2.0 release notes."`
  - They are removed in 3.0, with a `DEPRECATIONS.md` entry (Cardinal Rule 5).
  - **An old name is never kept with changed semantics:** the bodies are not rewritten.
- **Mongo, Dapper and Caching (never published)** are **removed** at 2.0 (§R.1: nothing is owed to unpublished surface). Release
  notes list the replacements:

  | Package | Methods |
  |---|---|
  | Mongo | `AddUnifiedMongoPersistence`, `AddReadOnlyMongoPersistence`, `AddWriteMongoPersistence`, `AddMongoPersistenceWithOutbox` |
  | Dapper | `AddUnifiedDapperPersistence`, `AddReadOnlyDapperPersistence`, `AddWriteDapperPersistence`, `AddTransactionalDapperUnitOfWork` |
  | Caching | `AddCachedReadRepository<TId,TAggregate>` |

  Published Mongo 1.0.7 has none of these methods (DefectRegister REL-001, EXECUTED 2026-11-30).
- **Application:** `AddDsrApplication` (never published) is removed at 2.0. The published 1.0.5 `AddApplicationServices`
  overloads are `[Obsolete(error: true)]` stubs that throw `NotSupportedException`, removed in 3.0. See "`ITransactionalUnitOfWork`
  and Application behaviors".

### Unregistered repository (3e)
- Nothing custom.
- Requesting a repository that no builder registered produces the **standard container error**, `InvalidOperationException`
  ("No service for type …" or "Unable to resolve service for type … while attempting to activate …").
  - With `ValidateOnBuild`, this happens at build time whenever a registered service depends on it.
- A composition test asserts it. No custom mechanism is added, so nothing can interfere with `ValidateOnBuild`.

### Caching (REL-038; 3f)
- **Chained on the builder:** `.AddRepository<Guid, Order>().WithCaching()`, also after `.AddReadRepository<…>()`.
  - `WithCaching()` is an extension in Infrastructure.Caching on `RepositoryRegistration<TId,TAggregate>`.
  - It replaces exactly that registration's `IReadRepository<TId,TAggregate>` descriptor, at its index in the collection, with
    the decorator.
  - It never searches the collection by service type, so it does not depend on registration order. This replaces the descriptor
    search at `Caching/DependencyInjection.cs:166-169`.
  - It returns `IServiceCollection` (terminal).
  - It throws `InvalidOperationException` if the registration has no read descriptor (write mode), or if the descriptor is no
    longer in the collection (e.g. a second `WithCaching()`).
  - In unified mode only `IReadRepository<TId,TAggregate>` is decorated; reads through `IRepository<TId,TAggregate>` are not cached.
- **Serialization boundary:** follows **the accepted option of ADR-REL-004**. ADR-REL-004 is Proposed; its current proposal is
  option B:
  - the decorator caches only types with a serialization contract;
  - an aggregate without an `ICacheSerializer<T>` registration passes through uncached, with a one-time warning and a metric;
  - `WithCaching()` on such an aggregate is not a registration or build error.

  If ADR-REL-004 is accepted with another option, this section follows it.

### `RepositoryRegistration<TId,TAggregate>` (Persistence.Abstractions; Revision 2026-11-30 (2))
These are the minimum members needed by `WithCaching()` and by the one-owner rule:
```csharp
public sealed class RepositoryRegistration<TId, TAggregate>
    where TAggregate : class, IAggregateRoot<TId>
{
    // Claims (TId, TAggregate) for contextType in the collection's owner index (throws InvalidOperationException
    // naming both contexts on a second claim), adds the descriptors, and returns the registration.
    public static RepositoryRegistration<TId, TAggregate> Add(
        IServiceCollection services, Type contextType, IReadOnlyList<ServiceDescriptor> descriptors);

    public IServiceCollection Services { get; }

    // The IReadRepository<TId, TAggregate> descriptor added by Add; null in write mode.
    public ServiceDescriptor? ReadRepositoryDescriptor { get; }
}
```
- **No public constructor.** `Add` is the only way to create one, so every registration goes through the owner check.
- **`InternalsVisibleTo`:** none.
  - The owner index is a private nested type used only by `Add`.
  - EF, Mongo and Dapper call the public `Add`.
  - Caching uses the two public properties.
  - The existing production-to-production `InternalsVisibleTo` (`EDA.Abstractions` → `EDA`,
    `Dsr.Architecture.Infrastructure.EDA.Abstractions.csproj:26`) is not extended.
- **New package reference:** Persistence.Abstractions gains `Microsoft.Extensions.DependencyInjection.Abstractions`.
  - It is not a provider concept (Cardinal Rule 2; the CI leakage scan's patterns are unaffected).
  - Precedent: `Dsr.Architecture.Infrastructure.EDA.Abstractions.csproj:22`.
- **Consumers** may also call `Add` to register their own repository implementation and still use `WithCaching()`.
- **Cost (Tier 1, §D.1):** +1 public type with 3 members. It is the only provider-neutral way for Caching to chain onto three
  providers' builders without referencing them.

### Composition tests (3g)
- Every provider has tests that:
  - build with `ValidateOnBuild = true` and `ValidateScopes = true`;
  - resolve every service type the builder registered, closed and in a scope;
  - start and stop every registered `IHostedService` through a real `IHost`;
  - dispose the provider.
- Every registration snippet in package READMEs (EF, Mongo, Dapper, Caching, EDA, Application) is compiled and executed verbatim
  as a test. The snippet is extracted by marker from the README, so a README change that breaks composition fails CI.
- Composition tests register services only through public framework entry points. There are no hand-written `AddScoped`/
  `AddSingleton` registrations of framework types, which today mask REL-001 (`Mongo.Tests/…/ServiceRegistrationTests.cs:11-14,104-129`).
  - Only consumer-owned types (aggregates, contexts, handlers) are registered by hand.
- Required negative tests (Revision 2026-11-30 (2)):
  - `AddMongoPersistence<…>()` + `AddApplicationPipeline(…).AddTransactions()` fails `ValidateOnBuild` with the standard container
    error naming `ITransactionalUnitOfWork`. WP-08 inverts this test.
  - Each opt-in without its dependency fails `ValidateOnBuild`.
  - Each opt-in with its dependency registered as scoped passes `ValidateOnBuild` + `ValidateScopes`.
- Required options-binding tests (Revision 2026-11-30 (4)):
  - For each removed key (`UseTransaction`, `UseIdempotency`, `UseDomainEventDispatch`) in `Application:Pipeline`,
    `AddApplicationPipeline` throws `InvalidOperationException` whose message names the replacing opt-in.
  - An arbitrary unknown key in `Application:Pipeline` fails startup.

### Deferred: possible additive minor after 2.0
Option 3 (model scanning, e.g. EF `.AddRepositoriesFromModel()`) is not part of 2.0. If wanted, it can come later as an additive
builder method with its own ADR, because it only produces the same closed registrations as Option 1.

## Defect classification (WP-02 scope)
The test for each part: does the fix change a public signature, the registration contract, or documented behavior? Code
references are at commit `4c5ee6f`.

| Defect (part) | Fix changes public surface? | Evidence | Classification |
|---|---|---|---|
| REL-010 | No | `ValidationMode` is `internal` (`EF/Validation/ValidationMode.cs:10`). Its constructor already accepts a nullable `IValidationStrategy?` (`:19-22`), but `AddSingleton<ValidationMode>()` (`EF/DependencyInjection.cs:118`) cannot satisfy it. The fix is an internal factory registration, plus removing the registration-time `BuildServiceProvider()` (`:135`). Signatures of `AddCompiledQueriesPersistence`/`AddValidationMode` are unchanged. | **L1 defect fix in WP-02** (REPRODUCES, EXECUTED) |
| REL-031 (DI part) | No | The factories needing `ConsumerDelegate` are `internal` (`NATS/Configuration/NatsTransportBuilder.cs:240-296`; `ISubscriptionFactory` is `internal`, `Bindings/ISubscriptionFactory.cs:14`). The pipeline is per consumer (`ConsumerRegistration.PipelineFactory`, `EDA.Abstractions/Configuration/ConsumerRegistration.cs:27`), so it is passed per declaration instead of resolved from DI. `AddNats` is unchanged. | **L1 defect fix in WP-02** (REPRODUCES, EXECUTED). The other parts (connect, subscriptions, publisher registration) are WP-13. |
| REL-036: default `IEventContextAccessor` | Yes (registration contract: `AddEda` registers a new service) | `EdaServiceCollectionExtensions.cs:106` | **ADR-REL-013** |
| REL-036: R1 error text | No (wrong message → correct message) | `EdaCompositionValidator.cs:62-63` names `b.AddEfOutboxStore`, which does not exist; the real entry point is `services.AddEfOutboxStore<TContext>()` (`OutboxModelExtensions.cs:39`) before `AddEda` | **L1 defect fix in WP-02** (EXECUTED) |
| REL-036: Kafka validation message | No | `KafkaTransportBuilder.cs:42-43` discards the validator's message (`out _`); internal | **L1 defect fix in WP-02** (EXECUTED) |
| REL-036: two `OutboxDispatcherOptions` | Yes (public type rename) | `EDA/Dispatch/OutboxDispatcherOptions.cs:8`, `Mongo/Outbox/OutboxDispatcher.cs:137` | **ADR-REL-013** (rename), with unification left to ADR-REL-001 |
| REL-037 (registration) | Yes (registration contract of providers and `AddDsrApplication`) | `TransactionBehavior.cs:20-24`; `Application/DependencyInjection.cs:68-70`; `Persistence.Abstractions/ITransactionalUnitOfWork.cs:6` has no registered implementation | **ADR-REL-013** |
| REL-042: captive `IndexInitializer` | Yes (public constructor) | `Mongo/Indexing/IndexInitializer.cs:29,40` | **ADR-REL-013** |
| REL-042: missing `IOutboxMessageHandler` | Yes (registration signature) | `Mongo/Outbox/OutboxDispatcher.cs:59,156` | **ADR-REL-013** |
| REL-042: index failure log-only | Yes (documented behavior: startup outcome) | `IndexInitializer.cs:122-127` | **ADR-REL-011** |

REL-037 and REL-042 are STATIC. Their parts above are contract changes, not L1 fixes, but §R.5 still requires repros that fail
first (see prerequisites).

## Versioning (3h)
- **The 2.0 major is required because published signatures change.** That holds whether or not the old API worked.
- **EF:** `AddUnifiedPersistence` and the other methods published in 1.0.5 become compile errors. Published EF 1.0.5 is already
  unusable through that registration (REL-001, EXECUTED), so for EF the practical break is small.
- **Mongo:** 2.0.0 is required independently of this ADR. Published 1.0.7 is a different design (`MongoRepository<T>`,
  `MongoEntity`, `IPersistenceSettings`, on `Dsr.Architecture.Infrastructure.Persistence` 1.0.8) that shares no API with this
  repository (DefectRegister REL-001, EXECUTED 2026-11-30). No claim is made that the break is small for Mongo 1.0.7 consumers.
- **Dapper and Caching** are unpublished and follow ADR-REL-012's first-release rule (1.0.0 or 2.0.0, maintainer choice).
- **Infrastructure.EDA and Application** follow ADR-REL-012's version plan for their packages.

## Change level, Gate 1, prerequisites (3i)
- **Change level:** §B L3.
- **FS-REL-02-COMPOSITION** declares `constraints.public_surface_delta: "breaking"`. Gate 1 is **manual** (maintainer): it
  implements this ADR, so it is never delegated to `macro-approver` (§R.2).
- **Prerequisite (WP-01):** executed, quarantined (`KnownDefect=REL-NNN`) repros through the real container for REL-038 and
  REL-041, which are STATIC today.
  - The same is required for the STATIC parts of REL-037 and REL-042 in scope here (§R.5: regression test first).

## Consequences
- **Breaking for 1.x consumers:**
  - EF 1.0.5 consumers move to `AddEfPersistence<TContext>(…).AddRepository<…>()`.
  - Mongo 1.0.7 consumers move to a different design in any case.
  - Release notes carry the migration snippets, which match the `[Obsolete]` messages.
  - Application 1.0.5 consumers calling `AddApplicationServices` (either overload) get a compiler error carrying the migration
    message. The detail on the changed transaction source is in the release notes.
  - Application 1.0.5 `appsettings` that set `UseTransaction`, `UseIdempotency` or `UseDomainEventDispatch` fail at startup with a
    message naming the opt-in. Any other unknown key in `Application:Pipeline` also fails startup, where 1.0.5 ignored it.
- One explicit line per aggregate. Composition becomes checkable by `ValidateOnBuild`, and every README snippet runs in CI.
- `AddDsrApplication` is removed, and `AddApplicationServices` is a compile error with a migration message.
  `AddApplicationPipeline` registers transaction, idempotency and domain-event behaviors only on opt-in, so the change is a
  visible migration step and never a silent loss of commits.
- Never-published registration methods (Mongo, Dapper, Caching, `AddDsrApplication`) are gone at 2.0. Only published names
  keep an obsolete phase: the EF methods (1.0.5) and `AddApplicationServices` (Application 1.0.5).
