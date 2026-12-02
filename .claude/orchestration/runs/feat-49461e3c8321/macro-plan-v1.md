# Macro Plan

## 1. Feature Decomposition
- **A. Shared registration invariant (provider-neutral)**
  - A new public sealed type, RepositoryRegistration<TId,TAggregate>, in Persistence.Abstractions. It is the single owner of each (TId, TAggregate) pair within one service collection.
  - The one-owner rule: registering the same pair a second time (from another context, provider or mode) fails at registration time, and the error names both contexts.
  - It exposes the closed service set of the registration and the read-repository descriptor, which is the hook that Caching (FS-REL-02b) chains onto later.
  - One new provider-neutral package dependency (the DI abstractions). No new project references and no InternalsVisibleTo.
- **B. Per-context persistence builders (one per provider, same PR, parity required)**
  - EF, Mongo and Dapper each get a per-context builder entry point.
  - Each builder offers three closed per-aggregate modes:
    - unified: IRepository, IReadRepository and IWriteRepository all resolve to the same scoped instance
    - read: IReadRepository only
    - write: IWriteRepository only
  - Every mode goes through the shared registration invariant, which closes REL-001.
  - Missing configuration (connection string, database) fails at host start with a message that names the option.
- **C. EF-specific composition**
  - Repositories are built through a factory that calls exactly one constructor. This removes the ambiguous equal-length constructor selection, so the REL-041 constructor part is closed "FIXED by construction".
  - The EF-only builder option to enlist in the multi-context unit of work registers the context accessor and the transactional EF unit of work. A two-context composition builds and resolves (REL-041 registration parts).
  - The REL-010 L1 fix: the EF auxiliary registration extensions keep their current signatures and stay on the service collection. They become compatible with ValidateOnBuild/ValidateScopes, and the validation-mode registration stops building a service provider internally.
- **D. Mongo-specific scoping**
  - The Mongo builder registers no index initializer (FS-REL-02d adds it together with the REL-042 captive-dependency fix).
  - The existing Mongo outbox registration method is kept unchanged, including its own index-initializer hosted service, until FS-REL-02d replaces it.
- **E. Retiring the old registration surface**
  - EF methods published in 1.0.5 become obsolete-as-error. Their bodies stay unchanged, the message carries a migration snippet, and they get a deprecation-register entry (removal 3.0).
  - Mongo and Dapper registration methods that were never published are removed at 2.0 and listed in the release notes. The Mongo outbox method is the exception and stays.
  - The PublicAPI and ApiCompat deltas are recorded for every changed member, and the release-notes migration snippets match the obsolete messages.
- **F. Documentation as executable contract**
  - A README-snippet mechanism:
    - registration snippets are delimited by a documented marker
    - they are extracted and compiled verbatim
    - the registration runs against a fresh service collection, the container is validated, and every registered service is resolved, with no I/O
    - snippets may only use a fixed set of sample consumer types
    - the mechanism runs in a required CI job
  - It is applied here to the EF, Mongo and Dapper READMEs. Parts b, c and d reuse it.
  - The EF multi-context README snippet is rewritten to use the new enlist option.
  - The EF README's claim of cross-context atomicity is removed until ADR-REL-007 decides it, and the removal is noted in the release notes.
- **G. Recovery bookkeeping and evidence**
  - The REL-001 and REL-010 harness workarounds left by FS-REL-01a are removed, and their residual-risk entries are closed.
  - Quarantined repros that call removed or obsolete-as-error APIs are replaced by tests against the new builder API that fail first. The old-to-new mapping is recorded in the defect register.
  - The defect register, the contract matrix, the residual-risk register and the persistence section of the 2.0 release notes are all updated in the same PR.

## 2. Modules Involved
- Dsr.Architecture.Persistence.Abstractions — hosts the new provider-neutral RepositoryRegistration type and the one-owner rule, and gains the DI-abstractions package dependency. It is the shared link between the provider builders and Caching (FS-REL-02b).
- Dsr.Architecture.Infrastructure.Persistence.EntityFramework — EF builder and modes, factory-based single-constructor repository creation, the multi-context unit-of-work enlist option, the REL-010 internal fix, obsolete-as-error on the 1.0.5 registration methods, and README updates (removal of the atomicity claim, rewrite of the multi-context snippet).
- Dsr.Architecture.Infrastructure.Persistence.Mongo — Mongo builder and modes (unified mode now exposes IRepository), removal of the unpublished old methods while the outbox registration method is kept, no index initializer in the builder, and README update.
- Dsr.Architecture.Infrastructure.Persistence.Dapper — Dapper builder and modes (today unified mode registers three unrelated instances), removal of the unpublished old methods, registration parity on an alpha-quality provider, and README update.
- Dsr.Architecture.Domain — used only. The registration constrains on the aggregate-root interface, not on the base class. Unchanged.
- Dsr.Architecture.Domain.Specifications — transitive carrier of the known EF Core debt into Persistence.Abstractions. Unchanged, and not extended.
- Not touched (downstream consumers of this spec's output): Dsr.Architecture.Infrastructure.Caching, Dsr.Architecture.Application, the Dsr.Architecture.Infrastructure.EDA.* family.
- Outside src/: the README-snippet mechanism and its sample consumer types live in test and CI infrastructure only, never in a src package. The governance records (defect register, contract matrix, residual risks, deprecations, 2.0 release notes) are updated as documentation.

## 3. Data Flow
1. A consumer's composition root calls a provider builder entry point for a specific context type (EF, Mongo or Dapper) and gets back a builder for that context.
2. For each aggregate, the consumer chooses a mode (unified, read or write). The provider builder works out the closed service descriptors for that mode. These are scoped, and in unified mode they all forward to one scoped instance. For EF, the repository descriptor is a factory that calls one specific constructor, chosen by whether the context is enlisted in the multi-context unit of work.
3. The provider builder hands the context type and the descriptor list to the shared registration in Persistence.Abstractions. That registration checks its index in the service collection:
   - if the (TId, TAggregate) pair is already owned, it throws at registration and names both contexts
   - otherwise it records ownership and adds the descriptors
4. Optional EF steps add their services on the same collection, without changing it in place elsewhere:
   - the multi-context enlist option adds the context accessor and the transactional EF unit of work
   - the unchanged auxiliary extensions (compiled queries, validation mode, query resiliency, persistence verification, compiled-query warmup) add theirs
5. The container is built with ValidateOnBuild and ValidateScopes. Every closed repository service resolves, and unregistered repositories fail with the standard container error.
6. At host start, hosted services start and provider options are validated. Missing connection string or database fails here with a message naming the option. At host stop, everything stops and is disposed.
7. Later, outside this spec, Caching (FS-REL-02b) reads the read-repository descriptor from the shared registration to decorate it, and Application (FS-REL-02c) and EDA (FS-REL-02d) build on the same builders.
8. In parallel, on the documentation path, README registration snippets are extracted by marker, compiled verbatim against the fixed sample consumer types, and taken through steps 1–5 without I/O in a required CI job.

## 4. Risks
### 4.1 Architecture Risks
- **The ownership index is observable.** It is stored as a container descriptor in the consumer's service collection. Consumers that enumerate descriptors will see it, and it could become a de facto contract or collide with the composition rule "resolve every service the builder registered". The index must stay a private, non-contract implementation detail, and the meaning of "every service the builder registered" has to be settled so it neither excludes the index arbitrarily nor exposes it as a contract.
- **The legacy outbox method can bypass the one-owner rule.** The kept Mongo outbox registration method does not take part in the one-owner rule. A consumer who combines it with the new Mongo builder for the same aggregate could get a duplicate registration that is not detected. The rule protects only the new entry points until FS-REL-02d.
- **Mongo has a temporary parity gap.** The Mongo builder has no index initializer while the outbox method keeps one. The interim state must keep main buildable and keep the current outbox outcomes.
- **EF constructor selection changes in meaning.** EF constructor selection moves from container heuristics to an explicit factory, which is a semantic change. It must match ADR-REL-013 exactly in both the default and the enlisted mode.
- **Mongo's commit semantics become newly reachable.** Unified mode on Mongo now exposes IRepository, which brings the known Mongo SaveChanges semantic mismatch to a newly resolvable service. Behavior is unchanged here, but it becomes more reachable.
- **Package versions can drift.** The new DI-abstractions package version is set per project file because there is no central package management. It can drift from the version that EF Core and the provider packages bring in transitively.
- **Dapper parity rests on an alpha-quality provider.** Dapper reaches registration parity, but its known behavioral gaps remain. Registration parity must not be read as behavioral parity.
- **The surface change is wide.** It spans four packages at once (additive, obsolete-as-error, removals, new builder types). Any omission in the PublicAPI or ApiCompat deltas is a stealth break.

### 4.2 Testing Risks
- **Container-level evidence is new.** REL-037, REL-041 and REL-042 reproduced at registration level only, because REL-001 masked container-level builds. Container-level failures in scope may only show up once REL-001 is fixed, so they need to be declared as expected interim failures and not discovered late.
- **Removing harness workarounds widens the impact.** Removing the REL-001 and REL-010 workarounds touches shared harnesses that the nine REL-008/REL-015 Dapper contract sibling cases also use. Those must keep passing without the workaround, and none may be weakened or skipped.
- **Replacing repros can lose the failing-first evidence.** Repros that call APIs which become obsolete-as-error or are removed will no longer compile. Replacing them must keep a traceable failing-first record and the old-to-new mapping, and must not simply drop the trait.
- **Outbox evidence must stay frozen.** The REL-042 outbox repros must stay quarantined with their trait, and the existing outbox registration tests must keep their current outcome. A change in the Mongo builder that accidentally affects the outbox path would show up as an unexpected pass or a regression.
- **The README mechanism has failure modes.** The no-I/O requirement means snippets must validate the container and resolve services without opening database or broker connections, so resolution must not trigger eager connection behavior. The fixed sample-type set must be enforced strictly, or the job could pass snippets that consumers cannot compile.
- **Infrastructure dependence.** Verification needs real infrastructure (Testcontainers) and the real container across three providers, which raises the CI runtime and Docker dependency of required jobs.

### 4.3 Governance Risks
- **C.1 (PASS per the Architect, concurred):** Persistence.Abstractions gains only a provider-neutral package reference and no project reference. The risk is limited to someone adding a project reference later. The CI dependency-direction job is the guard.
- **C.2 (AT_RISK per the Architect, concurred):** Persistence.Abstractions carries EF Core transitively through the Domain.Specifications known debt, so an EF using inside the new type would compile unnoticed. Only the CI provider-leakage scan prevents it. The EF-only enlist option and its unit-of-work types must stay in the EF package, and the shared registration takes only a context Type.
- **C.3 (AT_RISK per the Architect, concurred):** this is a breaking change across four packages. It is allowed only under §R.1 through the accepted ADR-REL-013 plus release notes, and needs complete PublicAPI and ApiCompat deltas. The obsolete messages and release-notes snippets must match word for word. Because the spec implements an ADR, Gate 1 is manual by the maintainer and cannot be delegated (§R.2).
- **C.4 (AT_RISK per the Architect, concurred):** the three modes and the one-owner rule must land in EF, Mongo and Dapper in the same PR. The two temporary Mongo gaps (no index initializer in the builder, outbox method kept) are accepted interim states tied to FS-REL-02d. They need to be tracked as residual risks so they are not quietly made permanent. F.4 is respected (no new IReadRepository members).
- **C.5 (PASS per the Architect, concurred):** the EF methods published in 1.0.5 follow the full pipeline (obsolete-as-error, removal version 3.0, deprecation-register entry, bodies unchanged). The unpublished Mongo and Dapper methods are removed without an obsolete phase, as §R.1 and ADR-REL-013 allow.
- **Tier 1 surface growth:** one new public type and per-provider builder types. ADR-REL-013 justifies these as the only provider-neutral link Caching can chain onto. The justification must survive the §H Remove/Merge/Reuse evaluation at audit.
- **§R.2 classification mix:** REL-010 is an L1 defect fix only while the auxiliary extensions keep their signatures. Any signature change or move onto the builder would turn it into an L3 contract change.
- **§R.3:** no package or capability is removed. Removing never-published Mongo and Dapper methods is in scope as surface cleanup authorized by the ADR, not as a capability removal. The Mongo outbox capability is explicitly kept.

## 5. Strategic Options
- **Option 1 — Deliver everything in this one spec as written: the shared registration, all three provider builders, the EF retirements, the REL-010 fix and the README-snippet mechanism.**
  - Trade-offs: meets C.4 (same-PR parity) and gives parts b, c and d a single foundation to build on. On the other hand, the PR is large and spans four packages, so ApiCompat review is heavy. The README mechanism also adds CI infrastructure risk to a change whose surface is already wide.
- **Option 2 — Same scope, but the README-snippet mechanism is phased first conceptually inside the PR, so the READMEs serve as the acceptance spec for the builders.**
  - Trade-offs: the builder shape is checked against the documented consumer experience early, and README drift is caught before the surface freezes. This needs no change to scope or to the FeatureSpec. The cost is some rework if the mechanism's constraints (no I/O, fixed sample types) turn out to collide with the builder design.
- **Option 3 — Split the README-snippet mechanism into its own preceding spec.**
  - Trade-offs: the persistence PR gets smaller and the mechanism gets reviewed on its own. However, this contradicts the FeatureSpec, which assigns the mechanism to this spec, and parts b, c and d depend on it from here. It would need a new FeatureSpec and a WorkPackages change, which delays the critical path.
- **Option 4 — Store one-owner tracking as a scan of existing descriptors rather than as a private index in the service collection.**
  - Trade-offs: no new observable container content, and no conflict with "resolve every registered service". On the other hand, it cannot reliably name the owning context or tell modes apart from descriptors alone. It is also sensitive to consumer-added descriptors and drifts from the ADR-REL-013 design. It would need ADR clarification.

## 6. Recommended Path
- **Primary:** Option 2. Deliver the full FeatureSpec scope in one PR (C.4 parity) and keep the private-index ownership model from ADR-REL-013. Phase it conceptually:
  1. Evidence first: the quarantined repros, and their replacements that fail first against the new API.
  2. The shared registration invariant.
  3. The three provider builders together.
  4. The EF-specific factory, the enlist option and the REL-010 fix.
  5. The retirement of the old surface, with the PublicAPI, ApiCompat and deprecation records.
  6. README rewrites validated by the snippet mechanism.
  7. The governance records (defect register, contract matrix, residual risks, release notes).

  The Micro Plan must settle explicitly that the ownership index is excluded from "every service the builder registered" as a documented non-contract detail. It must also record the Mongo interim gaps (index initializer, kept outbox method and its bypass of the one-owner rule) as residual risks tied to FS-REL-02d.
- **Fallback:** if the README-snippet mechanism cannot meet the no-I/O and fixed-sample-type constraints without distorting the builder design, keep the builders, retirements and REL fixes in this spec. Escalate to the maintainer to move the mechanism into a dedicated preceding spec (Option 3), with a FeatureSpec and WorkPackages amendment. Parts b, c and d stay blocked on that mechanism rather than shipping READMEs that cannot be executed.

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
