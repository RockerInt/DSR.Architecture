# Macro Plan

## 1. Feature Decomposition
- **A. Shared registration invariant (provider-neutral)**
  - A new public sealed type, RepositoryRegistration<TId,TAggregate>, in Persistence.Abstractions. It is the single owner of each (TId, TAggregate) pair within one service collection.
  - The one-owner rule: registering the same pair a second time (from another context, provider or mode) fails at registration time, and the error names both contexts.
  - It exposes the closed service set of the registration and the read-repository descriptor, which is the hook that Caching (FS-REL-02b) chains onto later.
  - The ownership index is a documented non-contract implementation detail. It is not part of "every service the builder registered", and it is never a resolvable contract.
  - One new provider-neutral package dependency (the DI abstractions), pinned to the fixed version 10.0.3 that src already uses (Application, Dapper). No new project references and no InternalsVisibleTo.
- **B. Per-context persistence builders (one per provider, same PR, parity required)**
  - EF, Mongo and Dapper each get a per-context builder entry point.
  - Each builder offers three closed per-aggregate modes:
    - unified: IRepository, IReadRepository and IWriteRepository all resolve to the same scoped instance
    - read: IReadRepository only
    - write: IWriteRepository only
  - Every mode goes through the shared registration invariant, which closes REL-001 for the three builders. REL-001 stays open on the kept Mongo outbox path (see D and G).
  - Missing configuration (connection string, database) fails at host start with a message that names the option.
- **C. EF-specific composition**
  - Repositories are built through a factory that calls exactly one constructor. This removes the ambiguous equal-length constructor selection, so the REL-041 constructor part is closed "FIXED by construction".
  - The EF-only builder option to enlist in the multi-context unit of work registers the context accessor and the transactional EF unit of work. A two-context composition builds and resolves (REL-041 registration parts).
  - The REL-010 L1 fix: the EF auxiliary registration extensions keep their current signatures and stay on the service collection. They become compatible with ValidateOnBuild/ValidateScopes, and the validation-mode registration stops building a service provider internally.
- **D. Mongo-specific scoping**
  - The Mongo builder registers no index initializer (FS-REL-02d adds it together with the REL-042 captive-dependency fix).
  - The existing Mongo outbox registration method, AddMongoPersistenceWithOutbox, is kept unchanged, including its own index-initializer hosted service, until FS-REL-02d replaces it. It is not rewritten onto the new builder.
  - AddMongoPersistenceWithOutbox depends on AddUnifiedMongoPersistence, so that method is made internal: it leaves the public surface and its body stays unchanged. This keeps the outbox method working exactly as today. FS-REL-02d removes both methods.
- **E. Retiring the old registration surface**
  - EF methods published in 1.0.5 become obsolete-as-error. Their bodies stay unchanged, the message carries a migration snippet, and they get a deprecation-register entry (removal 3.0).
  - Mongo and Dapper registration methods that were never published are removed from the public surface at 2.0 and listed in the release notes. There are two Mongo exceptions:
    - AddMongoPersistenceWithOutbox stays public and unchanged.
    - AddUnifiedMongoPersistence leaves the public surface by being made internal rather than deleted, because the outbox method needs it.
  - The PublicAPI and ApiCompat deltas are recorded for every changed member, including the internalization of AddUnifiedMongoPersistence. The release-notes migration snippets match the obsolete messages.
- **F. Documentation as executable contract**
  - A README-snippet mechanism:
    - registration snippets are delimited by a documented marker
    - they are extracted and compiled verbatim
    - the registration runs against a fresh service collection, the container is validated, and every registered service is resolved, with no I/O
    - snippets may only use a small canonical sample set, for example AppDbContext, ReportingDbContext, Order and a connectionString value. The harness provides exactly that set and nothing more, and the Micro Plan fixes the final list.
    - the mechanism runs in a required CI job
  - It is applied here to the EF, Mongo and Dapper READMEs. Their snippets are renamed to the canonical sample set. Parts b, c and d reuse the mechanism and the set.
  - The EF multi-context README snippet is rewritten to use the new enlist option.
  - The EF README's claim of cross-context atomicity is removed until ADR-REL-007 decides it, and the removal is noted in the release notes.
  - The FS-REL-02a FeatureSpec's README criterion refers to itself by its own id ("the mechanism delivered by FS-REL-02a-PERSISTENCE"). This is fixed as a docs-only edit to the FS-REL-02a FeatureSpec document in the featurespecs folder, so that it says "delivered by this spec".
    - The edit is made in the same PR, after the pipeline run reaches done, together with the pipeline output files.
    - It is not made earlier, because the FeatureSpec is hash-bound to the run and editing it mid-run triggers FeatureSpecDrift.
    - The wording fix does not change the meaning of any criterion.
- **G. Recovery bookkeeping and evidence**
  - The REL-001 and REL-010 harness workarounds left by FS-REL-01a are removed, and their residual-risk entries are closed.
  - Quarantined repros that call removed or obsolete-as-error APIs are replaced by tests against the new builder API that fail first. The old-to-new mapping is recorded in the defect register.
  - The Mongo service-registration test suite is split by the API it uses:
    - Tests that call the removed Mongo methods are rewritten against the new Mongo builder.
    - Tests that use AddMongoPersistenceWithOutbox stay unchanged.
    - Every removed or replaced test is mapped to its replacement, and the mapping is given to the auditor. No assertion is weakened.
  - REL-001 closes partially. The defect register records the split explicitly and does not mark REL-001 fully FIXED:
    - FIXED for the EF, Mongo and Dapper builders.
    - Still open on the AddMongoPersistenceWithOutbox path until FS-REL-02d. The outbox repro stays quarantined with its KnownDefect trait.
  - The residual-risk register gains entries tied to FS-REL-02d:
    - the interim Mongo index-initializer gap (the builder registers none, the outbox method keeps its own). ADR-REL-013 is not edited.
    - the outbox method's bypass of the one-owner rule, which the maintainer accepts as a residual risk until FS-REL-02d.
  - In the governance phase, the WP-02a and WP-02d rows of the work-packages document are updated:
    - WP-02a records the outbox exception.
    - WP-02d records that it removes AddMongoPersistenceWithOutbox and AddUnifiedMongoPersistence.
  - The known-issues section of the 2.0 release notes says the following:
    - Mongo unified mode now exposes IRepository, so the known SaveChanges semantic mismatch (WP-08 / ADR-REL-007) is now reachable.
    - Mongo stays Preview.
  - An architecture-backlog item is added to unify the floating 10.0.* references to the DI-abstractions package in src (the EDA family and Observability) with the fixed version.
  - The defect register, the contract matrix, the residual-risk register, the work-packages document, the architecture backlog and the persistence section of the 2.0 release notes are all updated in the same PR.

## 2. Modules Involved
- Dsr.Architecture.Persistence.Abstractions hosts the new provider-neutral RepositoryRegistration type and the one-owner rule, with the ownership index as a documented non-contract detail. It gains the DI-abstractions package dependency, pinned to 10.0.3. It is the shared link between the provider builders and Caching (FS-REL-02b).
- Dsr.Architecture.Infrastructure.Persistence.EntityFramework gets:
  - the EF builder and modes
  - factory-based single-constructor repository creation
  - the multi-context unit-of-work enlist option
  - the REL-010 internal fix
  - obsolete-as-error on the 1.0.5 registration methods
  - README updates: removal of the atomicity claim, the rewrite of the multi-context snippet, and snippets renamed to the canonical sample set
- Dsr.Architecture.Infrastructure.Persistence.Mongo gets:
  - the Mongo builder and modes (unified mode now exposes IRepository)
  - removal of the unpublished old methods
  - AddUnifiedMongoPersistence made internal with its body unchanged
  - AddMongoPersistenceWithOutbox kept public and unchanged
  - no index initializer in the builder
  - a README update using the canonical sample set
- Dsr.Architecture.Infrastructure.Persistence.Dapper gets:
  - the Dapper builder and modes (today unified mode registers three unrelated instances)
  - removal of the unpublished old methods
  - registration parity on an alpha-quality provider
  - a README update using the canonical sample set
- Dsr.Architecture.Domain is used only. The registration constrains on the aggregate-root interface, not on the base class. Unchanged.
- Dsr.Architecture.Domain.Specifications is the transitive carrier of the known EF Core debt into Persistence.Abstractions. Unchanged, and not extended.
- Not touched (downstream consumers of this spec's output): Dsr.Architecture.Infrastructure.Caching, Dsr.Architecture.Application, the Dsr.Architecture.Infrastructure.EDA.* family. The backlog item about their floating DI-abstractions references is only a proposal; this spec does not change those modules.
- Outside src/:
  - The README-snippet mechanism and its canonical sample set live in test and CI infrastructure only, never in a src package.
  - These governance records are updated as documentation: the defect register, contract matrix, residual risks, deprecations, work packages, architecture backlog and 2.0 release notes, including known issues.
  - The FS-REL-02a FeatureSpec gets its post-run docs-only wording fix (F).

## 3. Data Flow
1. A consumer's composition root calls a provider builder entry point for a specific context type (EF, Mongo or Dapper) and gets back a builder for that context.
2. For each aggregate, the consumer chooses a mode (unified, read or write). The provider builder works out the closed service descriptors for that mode. These are scoped, and in unified mode they all forward to one scoped instance. For EF, the repository descriptor is a factory that calls one specific constructor, chosen by whether the context is enlisted in the multi-context unit of work.
3. The provider builder hands the context type and the descriptor list to the shared registration in Persistence.Abstractions. That registration checks its index in the service collection:
   - if the (TId, TAggregate) pair is already owned, it throws at registration and names both contexts
   - otherwise it records ownership and adds the descriptors
   - the index itself is a single non-contract descriptor in the collection. It sits outside the documented service set of every mode.
4. Optional EF steps add their services on the same collection, without changing it in place elsewhere:
   - the multi-context enlist option adds the context accessor and the transactional EF unit of work
   - the unchanged auxiliary extensions (compiled queries, validation mode, query resiliency, persistence verification, compiled-query warmup) add theirs
5. The container is built with ValidateOnBuild and ValidateScopes.
   - Every service in the documented set for each mode resolves, and unregistered repositories fail with the standard container error.
   - The composition tests also check that the builder added exactly one descriptor beyond that set: the ownership index.
6. At host start, hosted services start and provider options are validated. Missing connection string or database fails here with a message naming the option. At host stop, everything stops and is disposed.
7. The legacy Mongo outbox path runs alongside this flow, unchanged.
   - AddMongoPersistenceWithOutbox registers through the now-internal AddUnifiedMongoPersistence and its own index initializer, as today. It never reaches step 3, so the one-owner rule does not cover it (an accepted residual risk).
   - REL-001 stays open on this path until FS-REL-02d replaces both methods.
8. Later, outside this spec, Caching (FS-REL-02b) reads the read-repository descriptor from the shared registration to decorate it, and Application (FS-REL-02c) and EDA (FS-REL-02d) build on the same builders.
9. In parallel, on the documentation path, README registration snippets are extracted by marker, compiled verbatim against the canonical sample set, and taken through steps 1–5 without I/O in a required CI job.

## 4. Risks
### 4.1 Architecture Risks
- **The ownership index is observable.** It is stored as a container descriptor in the consumer's service collection, so consumers that enumerate descriptors will see it. Resolved by maintainer decision:
  - the index is documented as a non-contract detail and excluded from "every service the builder registered"
  - composition tests resolve the documented service set per mode, and assert that the builder added exactly one extra descriptor (the index) beyond it
  - the remaining risk is that consumers depend on it anyway. The documentation states that it is not a contract.
- **The legacy outbox method can bypass the one-owner rule.** The kept AddMongoPersistenceWithOutbox method does not take part in the one-owner rule. A consumer who combines it with the new Mongo builder for the same aggregate could get a duplicate registration that is not detected.
  - The maintainer accepts this as a residual risk until FS-REL-02d, and it is recorded in the residual-risk register.
  - This is also why REL-001 is only partially closed.
- **Mongo has a temporary parity gap.** The Mongo builder has no index initializer while the outbox method keeps one. The interim state must keep main buildable and keep the current outbox outcomes. The gap is recorded in the residual-risk register and tied to FS-REL-02d. ADR-REL-013 is not edited.
- **The internalized Mongo method must stay identical.** AddUnifiedMongoPersistence becomes internal only so that the outbox method keeps working. If its body changed, the outbox path would change behavior silently.
  - The body stays unchanged.
  - The visibility change is recorded in the PublicAPI and ApiCompat deltas and in the release notes as a removal from the public surface.
- **EF constructor selection changes in meaning.** EF constructor selection moves from container heuristics to an explicit factory, which is a semantic change. It must match ADR-REL-013 exactly in both the default and the enlisted mode.
- **Mongo's commit semantics become newly reachable.** Unified mode on Mongo now exposes IRepository, which brings the known Mongo SaveChanges semantic mismatch to a newly resolvable service. Behavior is unchanged here, but it becomes more reachable. The 2.0 release notes list it as a known issue (WP-08 / ADR-REL-007), and Mongo stays Preview.
- **Package versions can drift.** The new DI-abstractions package reference is pinned per project file to 10.0.3, the fixed version src already uses, because there is no central package management.
  - The other src projects still reference this package with floating 10.0.* versions, so they could drift from each other and from what EF Core and the providers bring in transitively.
  - An architecture-backlog item tracks unifying those references.
- **Dapper parity rests on an alpha-quality provider.** Dapper reaches registration parity, but its known behavioral gaps remain. Registration parity must not be read as behavioral parity.
- **The surface change is wide.** It spans four packages at once: additive types, obsolete-as-error, removals, one internalization and new builder types. Any omission in the PublicAPI or ApiCompat deltas is a stealth break.

### 4.2 Testing Risks
- **Container-level evidence is new.** REL-037, REL-041 and REL-042 reproduced at registration level only, because REL-001 masked container-level builds. Container-level failures in scope may only show up once REL-001 is fixed, so they need to be declared as expected interim failures and not discovered late.
- **Removing harness workarounds widens the impact.** Removing the REL-001 and REL-010 workarounds touches shared harnesses that the nine REL-008/REL-015 Dapper contract sibling cases also use. Those must keep passing without the workaround, and none may be weakened or skipped.
- **Replacing repros can lose the failing-first evidence.** Repros that call APIs which become obsolete-as-error or are removed will no longer compile. Replacing them must keep a traceable failing-first record and the old-to-new mapping, and must not simply drop the trait.
- **The Mongo service-registration rewrite can lose coverage.** Rewriting the tests that call removed Mongo methods against the new builder could quietly drop or weaken assertions.
  - Every removed or replaced test is mapped to its replacement for the auditor.
  - The outbox-based tests stay unchanged.
  - No assertion is weakened.
- **"Exactly one extra descriptor" needs a precise definition.**
  - The documented service set per mode has to include everything the builder legitimately adds, such as context and options registrations and, for EF enlist, the accessor and unit of work. Otherwise the assertion fails, or it gets loosened.
  - Because the index is shared per service collection, the Micro Plan must define the assertion's baseline, for example a fresh collection with one builder registration.
- **Outbox evidence must stay frozen.** The REL-042 outbox repros and the REL-001 outbox-path repro must stay quarantined with their trait, and the existing outbox registration tests must keep their current outcome. A change in the Mongo builder, or in the internalized AddUnifiedMongoPersistence, that accidentally affects the outbox path would show up as an unexpected pass or a regression.
- **The README mechanism has failure modes.**
  - The no-I/O requirement means snippets must validate the container and resolve services without opening database or broker connections, so resolution must not trigger eager connection behavior.
  - The canonical sample set must be enforced strictly, or the job could pass snippets that consumers cannot compile.
  - Because the set is small, the same sample names may need provider-specific definitions (for example a context per provider). The harness must provide them without exceeding the documented set.
- **Infrastructure dependence.** Verification needs real infrastructure (Testcontainers) and the real container across three providers, which raises the CI runtime and Docker dependency of required jobs.

### 4.3 Governance Risks
- **C.1 (PASS per the Architect, concurred):** Persistence.Abstractions gains only a provider-neutral package reference, pinned to 10.0.3, and no project reference. The risk is limited to someone adding a project reference later. The CI dependency-direction job is the guard.
- **C.2 (AT_RISK per the Architect, concurred):** Persistence.Abstractions carries EF Core transitively through the Domain.Specifications known debt, so an EF using inside the new type would compile unnoticed. Only the CI provider-leakage scan prevents it. The EF-only enlist option and its unit-of-work types must stay in the EF package, and the shared registration takes only a context Type.
- **C.3 (AT_RISK per the Architect, concurred):** this is a breaking change across four packages.
  - It is allowed only under §R.1 through the accepted ADR-REL-013 plus release notes, and needs complete PublicAPI and ApiCompat deltas, including the internalization of AddUnifiedMongoPersistence.
  - The obsolete messages and release-notes snippets must match word for word.
  - Because the spec implements an ADR, Gate 1 is manual by the maintainer and cannot be delegated (§R.2).
- **C.4 (AT_RISK per the Architect, concurred):** the three modes and the one-owner rule must land in EF, Mongo and Dapper in the same PR.
  - The temporary Mongo gaps are accepted interim states tied to FS-REL-02d: no index initializer in the builder, the outbox method kept with AddUnifiedMongoPersistence internalized behind it, and the outbox bypass of the one-owner rule.
  - They are recorded in the residual-risk register and in the WP-02a/WP-02d rows of the work-packages document, so they are not quietly made permanent.
  - F.4 is respected (no new IReadRepository members).
- **C.5 (PASS per the Architect, concurred):** the EF methods published in 1.0.5 follow the full pipeline (obsolete-as-error, removal version 3.0, deprecation-register entry, bodies unchanged). The unpublished Mongo and Dapper methods leave the public surface without an obsolete phase, as §R.1 and ADR-REL-013 allow. This includes AddUnifiedMongoPersistence through internalization.
- **Tier 1 surface growth:** one new public type and per-provider builder types. ADR-REL-013 justifies these as the only provider-neutral link Caching can chain onto. The justification must survive the §H Remove/Merge/Reuse evaluation at audit.
- **§R.2 classification mix:**
  - REL-010 is an L1 defect fix only while the auxiliary extensions keep their signatures. Any signature change or move onto the builder would turn it into an L3 contract change.
  - REL-001 is closed only for the builder paths. The defect register must state the split, so that a status of FIXED does not claim more than the evidence shows (§R.4).
- **§R.3:** no package or capability is removed. Removing never-published Mongo and Dapper methods is in scope as surface cleanup authorized by the ADR, not as a capability removal. The Mongo outbox capability is explicitly kept.
- **FeatureSpec integrity:** the FeatureSpec is hash-bound to this run. Its self-reference wording fix is deferred until the run reaches done, and lands in the same PR as a docs-only edit, so it causes no FeatureSpecDrift and does not change what was approved.

## 5. Strategic Options
- **Option 1: deliver everything in this one spec as written (the shared registration, all three provider builders, the EF retirements, the REL-010 fix and the README-snippet mechanism).**
  - Trade-offs: meets C.4 (same-PR parity) and gives parts b, c and d a single foundation to build on. On the other hand, the PR is large and spans four packages, so ApiCompat review is heavy. The README mechanism also adds CI infrastructure risk to a change whose surface is already wide.
- **Option 2: same scope, but the README-snippet mechanism is phased first conceptually inside the PR, so the READMEs serve as the acceptance spec for the builders.**
  - Trade-offs: the builder shape is checked against the documented consumer experience early, and README drift is caught before the surface freezes. This needs no change to scope or to the FeatureSpec. The cost is some rework if the mechanism's constraints (no I/O, canonical sample set) turn out to collide with the builder design.
- **Option 3: split the README-snippet mechanism into its own preceding spec.**
  - Trade-offs: the persistence PR gets smaller and the mechanism gets reviewed on its own. However, this contradicts the FeatureSpec, which assigns the mechanism to this spec, and parts b, c and d depend on it from here. It would need a new FeatureSpec and a WorkPackages change, which delays the critical path.
- **Option 4: store one-owner tracking as a scan of existing descriptors rather than as a private index in the service collection.**
  - Trade-offs: no new observable container content, and no conflict with "resolve every registered service". On the other hand, it cannot reliably name the owning context or tell modes apart from descriptors alone. It is also sensitive to consumer-added descriptors and drifts from the ADR-REL-013 design. It would need ADR clarification.
  - The maintainer's decision to exclude the index as a documented non-contract detail addresses the observability concern this option targeted.

## 6. Recommended Path
- **Primary:** Option 2. Deliver the full FeatureSpec scope in one PR (C.4 parity) and keep the private-index ownership model from ADR-REL-013. Phase it conceptually:
  1. Evidence first: the quarantined repros, and their replacements that fail first against the new API. This includes rewriting the Mongo service-registration tests that call removed methods, with the old-to-new mapping prepared for the auditor.
  2. The shared registration invariant, with the ownership index as a documented non-contract detail and the DI-abstractions reference pinned to 10.0.3.
  3. The three provider builders together, with composition tests that resolve the documented service set per mode and assert exactly one extra descriptor (the index).
  4. The EF-specific factory, the enlist option and the REL-010 fix.
  5. The retirement of the old surface: EF obsolete-as-error, Mongo/Dapper removals, and AddUnifiedMongoPersistence made internal with its body unchanged while AddMongoPersistenceWithOutbox stays unchanged. Record the PublicAPI, ApiCompat and deprecation changes.
  6. README rewrites using the canonical sample set, validated by the snippet mechanism.
  7. The governance records:
     - the defect register, with REL-001 recorded as a partial close: FIXED for the builders, open on the outbox path until FS-REL-02d
     - the contract matrix
     - residual risks: the Mongo index-initializer gap and the outbox bypass of the one-owner rule, both tied to FS-REL-02d. ADR-REL-013 is not edited.
     - the WP-02a/WP-02d rows of the work-packages document
     - the architecture-backlog item for the floating 10.0.* references
     - the 2.0 release notes, including the Mongo IRepository / SaveChanges known issue and Mongo's Preview status
  8. After the run reaches done, in the same PR and together with the pipeline output files, make the docs-only fix to the self-reference in the FS-REL-02a FeatureSpec's README criterion.

  The Micro Plan must define the baseline for the "exactly one extra descriptor" assertion and the documented service set per mode, including the context, options and enlist registrations.
- **Fallback (accepted by the maintainer):** if the README-snippet mechanism cannot meet the no-I/O and canonical-sample-set constraints without distorting the builder design:
  - keep the builders, retirements and REL fixes in this spec
  - escalate to the maintainer to move the mechanism into a dedicated preceding spec (Option 3), with a FeatureSpec and WorkPackages amendment
  - parts b, c and d stay blocked on that mechanism rather than shipping READMEs that cannot be executed

## Architecture

### 1. Domain Impact
- `IAggregateRoot<TId>` (Domain) — no change. The new `RepositoryRegistration<TId,TAggregate>` constraint (`where TAggregate : class, IAggregateRoot<TId>`) only uses it. It constrains on the interface, not on `AggregateRoot<TId>`, so the mandatory-inheritance debt does not grow.
- `ISpecification<TId,TAggregate>` / Domain.Specifications — no change.
- Persistence abstractions `IRepository<TId,TAggregate>`, `IReadRepository<TId,TAggregate>`, `IWriteRepository<TId,TAggregate>` — no member change. What changes is the registration contract: each mode registers closed, scoped services, and unified mode forwards all three to the same scoped instance. Today EF registers `IRepository` only, Mongo registers no `IRepository`, and Dapper registers three unrelated instances (REL-001; ADR-REL-013 "Repository registration per mode").
- `RepositoryRegistration<TId,TAggregate>` (new public sealed type, Persistence.Abstractions) — adds one owner per `(TId, TAggregate)` for each `IServiceCollection`. It is a cross-provider registration invariant, not a domain concept. Tier 1 surface growth (+1 type, 3 members), justified in ADR-REL-013 as the only provider-neutral link Caching (WP-02b) can chain onto.

### 2. Layer Boundaries
- Layers touched: Domain (used only, unchanged) → Persistence.Abstractions (new type plus PackageReference `Microsoft.Extensions.DependencyInjection.Abstractions`) → Infrastructure (Persistence.Dapper, Persistence.EntityFramework, Persistence.Mongo: builders, factory registration, removal or `[Obsolete(error: true)]` of old methods, the REL-010 internal fix). Application and Domain.Specifications: not touched.
- Direction of flow: inward only. Each provider builder depends on `RepositoryRegistration<TId,TAggregate>.Add` in Persistence.Abstractions, and Persistence.Abstractions depends only on Domain.Specifications (unchanged ProjectReference) plus a provider-neutral BCL-extension package. No ProjectReference is added (the CI `dependency-direction` job greps `<ProjectReference>` only). No InternalsVisibleTo is added between src packages, and the existing `EDA.Abstractions -> EDA` InternalsVisibleTo is not extended. Caching, Application and EDA consume this output later (WP-02b/c/d) and are not touched here.

### 3. Leakage Risks
- The EF-only builder member `.EnlistInMultiContextUnitOfWork()` and the types `IDbContextAccessor`/`ITransactionalEFUnitOfWork` must stay on `EfPersistenceBuilder<TContext>` in the EF package. If they surfaced in Persistence.Abstractions, that would be EF leakage (C.2). `RepositoryRegistration` must stay provider-agnostic and take only `Type contextType`, never `DbContext`/`MongoDbContext`/`DapperDbContext`.
- Persistence.Abstractions already depends on EF Core through Domain.Specifications (known debt). With the new type, a `Microsoft.EntityFrameworkCore` using could compile in Persistence.Abstractions unnoticed. The CI `provider-leakage` scan of `src/Dsr.Architecture.Persistence.Abstractions` is the only guard and must stay green.
- The one-owner index is a private nested type stored in the consumer's `IServiceCollection` as a singleton instance descriptor. This is new observable container content: consumers that enumerate descriptors, and the composition rule "resolve every service the builder registered", will see it. It must not become a resolvable contract or a de facto public type.
- The README-snippet harness's fixed sample consumer types (contexts, aggregates, ids) are test-only. They must not be placed in, or referenced from, any src package.

### 4. Cardinal Rule Review
- C.1: PASS — Persistence.Abstractions gains only a provider-neutral PackageReference, there is no new ProjectReference, and every new edge points from Infrastructure to Persistence.Abstractions to Domain.
- C.2: AT_RISK — `RepositoryRegistration` is provider-neutral as designed, but it sits in a package that carries EF Core transitively (Domain.Specifications debt), so only the CI leakage scan enforces C.2. EF-only members must stay in the EF package.
- C.3: AT_RISK — breaking across four packages (Persistence.Abstractions additive; EF obsolete-as-error; Mongo/Dapper removals; new builder types). This is allowed under §R.1 by accepted ADR-REL-013 plus release notes, but it needs complete ApiCompat/PublicAPI deltas, and the obsolete messages must match the release-notes snippets. `EnlistInMultiContextUnitOfWork` changes which EF repository constructor is used (a semantic change through a factory) and must stay within the ADR text.
- C.4: AT_RISK — the three modes and the one-owner rule are required in EF, Mongo and Dapper in the same PR. Two temporary gaps exist: the Mongo builder registers no `IndexInitializer`, while `AddMongoPersistenceWithOutbox` is kept with its own registrations until FS-REL-02d. Dapper is at alpha quality, so builder parity rests on a provider with known behavioral gaps. `IReadRepository` gets no new methods (F.4 respected).
- C.5: PASS — EF 1.0.5 methods become `[Obsolete(error: true)]` with migration message, `DEPRECATIONS.md` entry and removal 3.0, and their bodies are unchanged (no old name with new semantics). Removing the unpublished Mongo/Dapper methods without an obsolete phase is covered by §R.1 and ADR-REL-013.

### 5. Known-Debt Interaction
- Y — "Dapper provider at alpha quality (parity gap)": the Dapper builder must reach registration parity (three modes, one-owner rule, ValidateOnBuild/ValidateScopes, missing-configuration failure at host start), and the DapperHarness REL-001 workaround removal touches the 9 REL-008/REL-015 Contract sibling cases.
- Y — "`Domain.Specifications -> EF Core`": Persistence.Abstractions, which gets the new public type, carries this dependency transitively. Not extended, provided `RepositoryRegistration` adds no EF usage.
- Y — "MongoDB `SaveChangesAsync` semantic mismatch": the Mongo unified builder now registers `IRepository` on `MongoRepository`, which exposes the existing commit semantics through a newly resolvable service. Unchanged here (WP-08 / ADR-REL-007).
- Y — "Verified reliability defects: `docs/Refactors/Reliability/DefectRegister.md`": closes REL-001 and REL-041 (registration parts, including the constructor part as "FIXED by construction") and REL-010 (L1). REL-042 stays open and quarantined. REL-041's atomicity claim moves to ADR-REL-007.
- N — "`IReadRepository` at 8 methods": no member added.
- N — "Mandatory `AggregateRoot<TId>` inheritance": the new type constrains on `IAggregateRoot<TId>` only.
- N — "No centralized package versioning": the new PackageReference version is set per csproj. This continues the debt but does not extend it structurally.
- N — "Three coexisting analytics APIs": not touched.
- N — "`Utilities -> MongoDB.Bson`": not touched.

## Revision Log
- R1 — Applied the maintainer's v1 feedback: AddUnifiedMongoPersistence made internal behind the unchanged outbox method, REL-001 partial close, Mongo registration-test mapping, index-descriptor test rule, accepted residual risks and fallback, governance-document updates, canonical README sample set, DI-abstractions pinned to 10.0.3, post-run FeatureSpec self-reference fix, and a Mongo known issue in the release notes. The `## Architecture` section is unchanged.
  - Inconsistency 1 (AddUnifiedMongoPersistence internal, outbox not rewritten, 02d removes both): §1 D and E, §2 Mongo, §3 step 7, a new §4.1 risk about the internalized method staying identical, §4.3 C.3/C.4/C.5, §6 phase 5.
  - Inconsistency 2 (REL-001 partial close, outbox repro stays quarantined): §1 B and G, §3 step 7, the §4.1 outbox-bypass risk, §4.2 outbox evidence, §4.3 §R.2, §6 phase 7.
  - Inconsistency 3 (Mongo registration tests rewritten or kept, mapping for the auditor, no weakening): §1 G, a new §4.2 risk, §6 phase 1. Described as the "Mongo service-registration test suite" because contracts §2 forbids test names in the plan.
  - Open point 1 (index excluded as a non-contract detail; tests resolve the documented set and assert exactly one extra descriptor): §1 A, §3 steps 3 and 5, §4.1 first risk rewritten as resolved, a new §4.2 risk about the assertion baseline (a precision for the Micro Plan, not a change of decision), §6 phase 3 and the closing note. Option 4 is kept, with a note that this decision addresses its concern.
  - Open point 2 (outbox bypass accepted as a residual risk until 02d): §1 G, §4.1, §4.3 C.4.
  - Open point 3 (fallback accepted, escalation to the maintainer): §6 Fallback marked as accepted.
  - Inconsistency 4 (WP-02a/WP-02d rows updated in the governance phase): §1 G, §4.3 C.4, §6 phase 7.
  - Inconsistency 5 (ADR-REL-013 not edited; IndexInitializer gap recorded as a residual risk tied to 02d): §1 G, the §4.1 Mongo parity-gap risk, §6 phase 7.
  - Inconsistency 6 (canonical sample set; the harness provides exactly that set): §1 F, §3 step 9, §4.2 README risk, §5 Option 2 wording, §6 phase 6.
  - Inconsistency 7 (pin to 10.0.3; backlog item for the floating 10.0.* references): §1 A and G, §2, the §4.1 package-drift risk rewritten, §4.3 C.1, §6 phases 2 and 7.
  - Inconsistency 8 (self-reference in the README criterion): §1 F, §2 outside src/, the §4.3 FeatureSpec-integrity risk, §6 phase 8. Per the orchestrator note, this is a docs-only edit to the FS-REL-02a FeatureSpec document, made in the same PR after the run reaches done, together with the output files, to avoid FeatureSpecDrift.
  - Release-notes known issue (Mongo unified exposes IRepository, so the SaveChanges mismatch is reachable; Mongo stays Preview): §1 G, the §4.1 commit-semantics risk, §6 phase 7.
  - Nothing was removed. The `## Architecture` section is kept verbatim, so its Known-Debt line "closes REL-001" and its C.4 line, which does not mention the internalized method, are now refined by sections 1–6 rather than edited, because the feedback did not target that section.
