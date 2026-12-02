# ADR-REL-017: EventSourcing contracts made implementable (Contracts-only tier, in the solution)

- **Status:** Proposed (2026-12-02 draft, from deep review 2026-12 decision D2). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
  The maintainer approved the D2 direction on 2026-12-02 as separate ADRs to be accepted together (ADR-REL-014 … 018); acceptance is recorded jointly.
- **Maintainer resolution C11 (2026-12-02, `docs/Reviews/2026-12-DeepReview/DECISIONS.md` §3 item 13):** ADR-REL-017 and ADR-REL-019 are accepted together and implemented in one FeatureSpec. Status stays Proposed.
- **Date:** 2026-12-02
- **Recovery program:** docs/Refactors/Reliability/
- **Defects / candidates:** CAND-207 (HIGH, STATIC, reached independently by R2-infra and R4), CAND-216 (MEDIUM, STATIC), GAP-412,
  DEBT-110, CORRECTNESS-002 (EventSourcing outside the `.sln`). Related: ADR-REL-010 (tiers), ADR-REL-012 §"Open release questions",
  ADR-REL-014 pair 2.
- **Affected packages:** EventSourcing (never published), Domain (published 1.0.6; one additive protected member), Persistence.Abstractions
  (published 1.0.7; the surviving `IEventSourcedRepository`).
- **Change level:** §B L3.
- **Public-API impact:** **Breaking** for EventSourcing (unreleased: namespaces and signatures). **Additive** for Domain (protected
  members on `AggregateRoot<TId>`). Signature change on `IEventSourcedRepository` (Persistence.Abstractions, published) only if
  open question 2 resolves that way.
- **ApiCompat classification:** EventSourcing: no obligation (never published). Domain: minor-level addition inside the 2.0 major.
- **Must land before 2.0:** Yes. Publishing the contracts as they are would freeze an unimplementable API.

## Context and evidence (STATIC; there is no implementation to execute)

- The package has 4 contracts and 138 lines, with no implementation (`wc`):
  - `IEventStore.cs:11-43`;
  - `ISnapshotStore.cs:9-33`;
  - `IEventUpcaster.cs:12-24`;
  - `Abstractions/Repositories/IEventSourcedRepository.cs:11-40`.
- **Guid vs TId:** `IEventStore.LoadAsync(Guid, …)` (`:22-24`) and `AppendAsync(Guid, …)` (`:39-43`), and `ISnapshotStore<T>` (`:22,32`),
  key streams by `Guid`. `IEventSourcedRepository<T,TId>` and `AggregateRoot<TId>` are generic over `TId`, so a repository over a
  non-Guid aggregate cannot address the store.
- **No rehydration hook:** `AggregateRoot<TId>` (`Domain/Aggregates/AggregateRoot.cs:13-50`) has
  `Version { get; protected set; }` (`:22`), `AddDomainEvent` (`:43`) and `IncrementVersion` (`:49`). It has no way to apply a
  historical event without recording it as new, and no way to set the loaded version from outside the class. An implementation
  must use reflection (R8 root cause pattern).
- **Snapshots:** `ISnapshotStore<T>` stores no version with the snapshot (`:22`), so replay cannot start from the right event.
  There is no `CancellationToken` and no `Outcome`, unlike every other framework I/O contract.
- **Event type naming:** `DomainEvent.EventType => GetType().Name` (`Domain/Events/DomainEvent.cs:23`). Two events with the same short
  name in different namespaces collide in a stream, and renaming a class breaks stored streams (CAND-216).
- **Upcasting:** `IEventUpcaster.Upcast(IDomainEvent)` (`:23`) takes an already deserialized event, so it cannot upcast a payload whose
  CLR type no longer exists (CAND-216).
- **Namespaces:**
  - The package declares `Dsr.Architecture.Domain.EventSourcing` and `Dsr.Architecture.Domain.Abstractions.Repositories`, squatting
    the Domain namespace (ADR-REL-012).
  - It is not in `src/Dsr.Architecture.sln` (grep: 0 matches), so CI does not build it. Only the `ci.yml:327-331` reference check
    reads its csproj.

## Options considered

1. **Leave the contracts as they are (Contracts-only).** This is rejected: the tier promises contracts a consumer can implement, and
   these cannot be implemented without reflection.
2. **Fold the contracts into Persistence.Abstractions and drop the package.** That is a package removal, forbidden during recovery (§R.3).
3. **Fix the contracts, keep the package Contracts-only and add it to the solution (proposed).** A real event store (XL) stays out of scope;
   07-New-Features §2 points consumers to existing stores.

## Decision proposed

1. **Stream identity:**
   - `IEventStore` takes a `string streamId`. The repository maps `TId` to a stream id with `$"{typeof(T).Name}-{id}"` or an
     injected `IStreamNameResolver<TAggregate,TId>` (open question 1).
   - `ISnapshotStore` takes the same `streamId`.
2. **Contract shape:**
   - Every method takes `CancellationToken` and returns `Outcome`/`Outcome<T>`.
   - `LoadAsync` returns events together with their stream positions.
   - `AppendAsync(streamId, events, expectedVersion)` fails with `ErrorCategory.Conflict` on a version mismatch.
3. **Snapshots:** `ISnapshotStore<TSnapshot>` stores `(TSnapshot state, int version)` and returns both.
4. **Rehydration hook on `AggregateRoot<TId>`:** add `protected virtual void Apply(IDomainEvent @event)` (default: throw
   `NotSupportedException`). Also add an internal-to-the-framework `LoadFromHistory(IEnumerable<IDomainEvent>, int version)`, reached
   through a public static helper in EventSourcing or exposed as `protected internal`. It applies each event without recording it
   and sets `Version`. The exact access modifier is open question 3. Coordinate with ADR-REL-004 option C and IMP-304 (D3), which
   change the same class.
5. **Event type naming:** stores persist a stable type name. `IDomainEvent.EventType` stays the hook. The documented default for
   event-sourced streams is an explicit `[EventType("…")]` name or an `IEventTypeRegistry` mapping (one of them; open question 4).
   `GetType().Name` is documented as not suitable for persisted streams.
6. **Upcasting:** `IEventUpcaster` works on the serialized form `(string eventType, int schemaVersion, ReadOnlyMemory<byte> payload)`
   and returns the same shape.
7. **Repository:** the surviving `IEventSourcedRepository` is the Persistence.Abstractions one (ADR-REL-014). EventSourcing deletes its copy.
8. **Namespaces and build:**
   - Namespaces become `Dsr.Architecture.EventSourcing.*`.
   - The project is added to `src/Dsr.Architecture.sln`, so the CI build, analyzers and dependency job cover it.
   - Tier: **Contracts-only** (ADR-REL-010), stated in its README and in ContractMatrix §6.

## Consequences

- **Tests (§R.5):**
  - A conformance-style test implements the contracts with an in-test in-memory store and round-trips a non-Guid aggregate
    (load → apply → append → conflict → snapshot → replay from snapshot) **without reflection**. It is the executable proof that the
    contracts are implementable.
  - A reflection fitness test asserts that no EventSourcing type is in a `Dsr.Architecture.Domain.*` namespace.
- **Release notes:**
  - EventSourcing is a first release, so no migration is needed.
  - Domain gains protected members.
  - Consumers' aggregates that already define a method named `Apply` or `LoadFromHistory` get a CS0114/CS0108 warning, which the
    notes list.
- **Owner:** FS-DR-06 or the WP-16/WP-17 split (WorkPackages.md line 175 already absorbs CORRECTNESS-002 into WP-16/17). It is
  effort S and independent of the provider WPs.
- **D9:** S5 stays "Contracts-only" in WP-17 positioning.

## Open questions

1. Stream naming: a fixed convention, or an injected resolver (one more public type; justify per §E.2)?
2. Does `IEventSourcedRepository` in Persistence.Abstractions also change? For example, `SaveAsync` could take the expected version
   from the aggregate instead of a parameter. That is a published-package signature change (2.0 major).
3. Access modifier for `LoadFromHistory`: `protected internal` exposes it to subclasses and to Domain only. Whether a public static
   helper in EventSourcing is acceptable depends on the D3 outcome.
4. Event type naming: an attribute or a registry?
