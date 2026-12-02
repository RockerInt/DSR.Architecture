# ADR-REL-014: One public type per concept (duplicate interfaces and parallel types removed before 2.0)

- **Status:** Proposed (2026-12-02 draft, from deep review 2026-12 decision D2). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
  The maintainer approved the D2 direction on 2026-12-02 as separate ADRs to be accepted together (ADR-REL-014 … 018); acceptance is recorded jointly.
- **Date:** 2026-12-02
- **Recovery program:** docs/Refactors/Reliability/
- **Defects / candidates:** DEBT-309 (= R1 DEBT-110), AIX-614, CAND-115 (CS0104 on the two dispatchers), CAND-207 (duplicate `IEventSourcedRepository`). Review: docs/Reviews/2026-12-DeepReview/03 §2, 05 §3.1.
- **Affected packages:** Domain (published 1.0.6), Application (published 1.0.5; repo 2.0.0), Persistence.Abstractions (published 1.0.7), EventSourcing (never published), Infrastructure.EDA.Abstractions (never published), Persistence.Mongo (published 1.0.7), Analyzers (never published).
- **Change level:** §B L3 (public surface removal).
- **Public-API impact:** **Breaking.** Five public types are removed, one per duplicated pair.
- **ApiCompat classification:** Removals. Major version for Domain, Persistence.Abstractions and Persistence.Mongo (2.0 under §R.1). No compatibility obligation for the never-published packages.
- **Must land before 2.0:** Yes. After 2.0, removal would need an `[Obsolete]` phase and a 3.0 (Cardinal Rule 5).

## Context and evidence (STATIC, working tree at `d3f72b9`)

Each pair below has the same simple name, and both members are public. A consumer that imports both namespaces gets CS0104. An agent
picks one at random (AIX-614); the R7 experiments hit this.

| # | Concept | Type A | Type B | Who uses which |
|---|---|---|---|---|
| 1 | Domain-event dispatcher | `Domain/Events/IDomainEventDispatcher.cs:10` (`IEnumerable<IDomainEvent>`, no contract text on outbox) | `Application/Abstractions/IDomainEventDispatcher.cs:9` (`IReadOnlyCollection<IDomainEvent>`, "into the transactional outbox ONLY") | `Application/Behaviors/DomainEventDispatchBehavior.cs:3,17` and the DSR0007 analyzer use B; nothing in `src/` uses A |
| 2 | Event-sourced repository | `Persistence.Abstractions/IEventSourcedRepository.cs:11` (namespace `Dsr.Architecture.Persistence.Abstractions`) | `EventSourcing/Abstractions/Repositories/IEventSourcedRepository.cs:11` (namespace `Dsr.Architecture.Domain.Abstractions.Repositories`) | identical members; no implementation of either |
| 3 | Event publisher | `Application/Abstractions/IEventPublisher.cs:16` (`PublishAsync(IIntegrationEvent)` → `Task`) | `Infrastructure.EDA.Abstractions/Bus/IEventPublisher.cs:10` (`PublishAsync(EventEnvelope)` → `Task<Outcome>`, plus batch) | InMemory implements B (`EDA.InMemory/InMemoryPublisher.cs:14`); nothing implements A; DSR0005 names A (`DSR0005_…Analyzer.cs:18`) |
| 4 | Concurrency conflict | `Persistence.Abstractions/Exceptions/ConcurrencyConflictException.cs:4` (sealed) | `Persistence.Mongo/Concurrency/ConcurrencyConflictException.cs:7` | `TransactionBehavior.cs:9,69,81` catches A; Mongo throws B (`FailFastConcurrencyStrategy.cs:30`), so a Mongo conflict is not recognized as a conflict by the Application pipeline |
| 5 | Mongo collection attribute | `Persistence.Mongo/BsonCollectionAttribute.cs:11` (`CollectionName`) | `Persistence.Mongo/Abstractions/BsonCollectionAttribute.cs:13` (`Name`, alias `CollectionName`) | `MongoDbContext.cs:130-146` finds either one by reflection on the property name |

Published state (STATIC, local NuGet cache copy; provenance not verified against nuget.org, see REL-043): `Domain 1.0.6` contains
`IDomainEventDispatcher` and `Persistence.Abstractions 1.0.7` contains ``IEventSourcedRepository`2``.

`IUnitOfWork` (4 declarations) is **out of scope**. The three `IUnitOfWork<TContext>` interfaces are generic per-provider
specializations of one base `Persistence.Abstractions/IUnitOfWork.cs:11`, not duplicates. Their naming is left to the ISP split.

## Options considered

1. **Keep both and document which one to use.** This is rejected: CS0104 and the agent confusion remain.
2. **Mark one `[Obsolete]` and keep it through 2.x.** This is rejected: it would freeze a duplicate into the 2.0 surface for a whole major version.
3. **Remove one of each pair in 2.0 (proposed).**

## Decision proposed

| # | Survives | Removed | Reason |
|---|---|---|---|
| 1 | `Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher` | `Dsr.Architecture.Domain.Events.IDomainEventDispatcher` | B carries the outbox-only contract and is the one the pipeline, the ADR-REL-013 `DomainEventDispatchProbe` and DSR0007 use. Dispatching is an application concern, not a domain one. |
| 2 | `Dsr.Architecture.Persistence.Abstractions.IEventSourcedRepository<T,TId>` | the EventSourcing copy | It is a repository contract and belongs with the other repositories. EventSourcing keeps store, snapshot and upcaster contracts (ADR-REL-017). |
| 3 | `Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus.IEventPublisher` (renamed with its package by the D6 ADR) | `Dsr.Architecture.Application.Abstractions.IEventPublisher` | B is implemented and returns `Outcome`. A has no implementation. DSR0005 is retargeted to B. |
| 4 | `Dsr.Architecture.Persistence.Abstractions.Exceptions.ConcurrencyConflictException` | the Mongo copy | The pipeline catches it already. Mongo throws it, and its `EntityId`/`EntityType` data goes into the message or `Data`. This closes the Mongo conflict misclassification (a defect fix that rides on this ADR). |
| 5 | `Persistence.Mongo.Abstractions.BsonCollectionAttribute` (`Name`) | the root-namespace copy | One attribute, read by type and not by reflecting on a property name. `CollectionName` stays an alias only if the ADR-REL-013 Mongo builder needs it. |

Rule for the future: a new public type whose simple name already exists elsewhere in `src/` needs an explicit justification in
its FeatureSpec. The rule is checked by a fitness function (proposal; owner WP-17 or FS-DR-05).

## Consequences

- **Release notes:** one migration line per removed type ("replace `using X` with `using Y`"). Pair 3 also changes the signature.
  A consumer of the Application `IEventPublisher` (none exists in the framework) moves to `IEventBus` or `IEventPublisher` (EDA).
- **PublicAPI files:** none of the five types are in `Result`, so `result-surface-freeze.yml` is not involved. Domain and
  Persistence.Abstractions have no PublicAPI files today; ApiCompat records the removals.
- **Analyzers:** DSR0005 retargets to the surviving `IEventPublisher`. DSR0007 already names the Application dispatcher; CAND-203
  is fixed separately.
- **Tests (§R.5):**
  - A reflection test asserts each removed full name is absent from the shipped assemblies.
  - A composition test resolves the surviving dispatcher through `.AddDomainEventDispatch()`.
  - A Mongo Testcontainers test asserts that a version conflict surfaces as `ErrorCategory.Conflict` through `TransactionBehavior`.
- **Owner:** FS-DR-05 (2.0 surface coherence, deep review 08 §3). Pairs 1 and 3 are coordinated with FS-REL-02c and FS-REL-02d.
  Pair 2 is coordinated with ADR-REL-017. Pair 4 is coordinated with WP-08.

## Open questions

1. Pair 4: does the Mongo conflict data (`EntityId`, `EntityType`) need public properties on the surviving sealed exception?
   That would be an additive change to Persistence.Abstractions.
2. Should the D6 rename of EDA.Abstractions and pair 3 land in the same PR? That avoids touching `IEventPublisher` twice.
