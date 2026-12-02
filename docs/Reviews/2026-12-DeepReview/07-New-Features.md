# 07 — New Features (R9)

A capability is proposed here only when it closes a gap found in R1, R4 or R6–R7 against the stated purpose. Each one went
through **Remove → Merge → Reuse → Add** (CLAUDE.md §H). Under §R.3, removal of packages/capabilities is not proposed during
recovery; "Remove" below means surface that should not ship in 2.0, which still needs an ADR. All entries are **strategic
recommendations**.

## 1. Proposed

### FEAT-701 — Domain-event → outbox bridge with default seams · Priority P1 (before 2.0)
- **Problem / scenario:** S2, S3. An aggregate's `DomainEvents` reach no outbox or bus. Nothing in `src/` reads
  `AggregateRoot.DomainEvents`. `IDomainEventCollector`, the Application `IDomainEventDispatcher`, `IOutboxWriter` and
  `IEventContextAccessor` have **no implementation in any package** (GAP-404, STATIC). All 3 R7 agents hand-wrote them (EXECUTED).
- **Why existing components can't cover it:**
  - Remove: no; the pipeline behaviors depend on these seams.
  - Merge: yes, merge the duplicate `Domain.Events.IDomainEventDispatcher` into the Application one (DEBT-309).
  - Reuse: yes; the bridge only translates to the existing `IEventBus` → `IOutboxStore`.
  - Add: about 4 small internal types registered by the WP-02c/02d builders.
- **Packaging:** inside Application (collector) and Infrastructure.EDA (dispatcher → `IEventBus`). No new package.
- **Effort / risk:** M / medium. Dispatch timing relative to commit must be specified: today the behavior order is
  begin → handler → dispatch → commit (CAND-115). The bridge must enqueue inside the transaction and never publish before commit.
- **Recovery dependency:** after WP-02c/02d, before WP-09. Public seams change, so 2.0 needs an ADR.
- **Acceptance (executable):** a command that raises a domain event on an EF aggregate produces exactly one outbox row in the
  same transaction, through the real DI container, with no consumer-supplied seams.

### FEAT-702 — Durable idempotency, unified with the inbox · Priority P2
- **Problem / scenario:** S3, S6.
  - The only `IIdempotencyStore` is an in-process `ConcurrentDictionary` (GAP-410), so dedup is per-instance and lost on restart.
  - CAND-102/106/107: it stores failures, mis-handles in-flight duplicates, and keys are not scoped by request type.
- **Remove → Merge → Reuse → Add:** **Merge.** Request idempotency (Application) and message inbox (EDA, WP-11) are the same
  primitive: a key, a state machine, a stored outcome. Build one EF-backed store, used by both `IdempotencyBehavior` and
  `InboxIdempotencyMiddleware`, on the WP-11 inbox schema. Add a Redis variant only on demand.
- **Packaging:** EF store in `Infrastructure.EDA.Outbox.EntityFramework`; rename it to `…Messaging.EntityFramework` at 2.0 if
  the ADR agrees.
- **Effort / risk:** M / medium. **Dependency:** WP-11 (ADR-REL-002). Fold CAND-102/106/107 into WP-11's scope.

### FEAT-703 — Telemetry registration helper and health checks · Priority P2
- **Problem / scenario:** S3, S6.
  - Activity sources and meters are inconsistent and static.
  - There is no `AddDsrTelemetry()` that lists the names for `AddOpenTelemetry().WithTracing/WithMetrics`.
  - Only one `IHealthCheck` exists (`CacheHealthCheck`), and nothing registers it (DEBT-313, GAP S3).
- **Remove → Merge → Reuse → Add:** Reuse `Observability` (leaf package). Add one extension that returns the source and meter
  names, and register health checks from each builder (`.WithHealthCheck()`).
- **Effort / risk:** S–M / low. **Dependency:** WP-14 already lists health checks; extend WP-14's scope with the naming
  unification and the helper, rather than opening a new WP.

### FEAT-704 — Startup composition diagnostics · Priority P1 (before 2.0)
- **Problem / scenario:** all scenarios, AI consumption. These mistakes compile, pass `ValidateOnBuild` and fail on the first
  request:
  - a missing compiled-query registration;
  - `AddDsrApplication` without handler assemblies;
  - `TransactionBehavior` without a transactional unit of work;
  - `IEventBus` without `IEventContextAccessor`;
  - an inbox middleware with the inbox disabled.
  All are EXECUTED; see 05 §3.2.
- **Remove → Merge → Reuse → Add:** Reuse the existing `EdaStartupValidator` and the WP-02a builder validation pattern. Generalize
  it into one `IHostedService` that runs every builder's checks at start and throws one aggregated, actionable exception. This
  is not a new public abstraction: it is internal, registered by the builders.
- **Effort / risk:** S–M / low. **Dependency:** WP-02b/c/d (each builder contributes its checks). Add to their acceptance
  criteria.

### FEAT-705 — `dotnet new` templates generated from the verified recipes · Priority P3 (after 2.0)
- **Problem / scenario:** S1, S3, AI consumption. R7 needed 18–24 iterations to reach a working composition.
- **Remove → Merge → Reuse → Add:** Reuse the recipe snippets ([06](06-Consumer-Skill-Design.md) §2), generated rather than
  hand-written.
- **Packaging:** `Dsr.Architecture.Templates` (template package, no runtime surface).
- **Effort / risk:** M / low. **Dependency:** the recipes must be green first, i.e. after WP-03 and WP-09..11.

### FEAT-706 — Cache write-side invalidation · Priority P2
- **Problem / scenario:** S4. The decorator wraps only `IReadRepository`, so writes never invalidate the cache (GAP-411). Unified
  `IRepository` reads bypass the cache.
- **Remove → Merge → Reuse → Add:** Reuse the existing version-based invalidation (`InvalidationCoordinator`); add a write-side
  hook in the unit of work's commit.
- **Effort / risk:** M / medium. **Dependency:** WP-12 (ADR-REL-004/005). Add it to FS-REL-12's acceptance criteria instead of
  opening a separate feature.

## 2. Decide explicitly, do not build now

| Item | Recommendation |
|---|---|
| Mongo `IOutboxStore` (GAP-405): Mongo + EDA bus | Declare Mongo + EDA **Not supported** in 2.0 (WP-17), keeping the Mongo-native outbox. Revisit with a real consumer need. Building it is L |
| Event store implementation (S5, GAP-412) | Keep **Contracts-only** (ADR-REL-010). Fix the contracts before 2.0: Guid vs `TId`, the duplicate `IEventSourcedRepository`, rehydration hooks, snapshot version. Effort S. A real event store is XL; Marten already exists |
| `PublishOptions.ScheduledAtUtc` / `TimeToLive` (GAP-406) | **Remove from the 2.0 surface** (ADR), or implement on `NextAttemptAtUtc`. Never ship a documented option that does nothing |
| MediatR dependency (DEBT-306/GAP-408: RPL-1.5 / commercial license on 14.0.0) | **ADR before 2.0.** Options: (a) pin and disclose the license; (b) internal minimal dispatcher behind `IUseCase`, which removes the dependency from the public surface; (c) a source-generated mediator. Option (b) changes `IUseCase : IRequest` and is a 2.0-only window |

## 3. Considered and rejected

| Tempting feature | Why rejected |
|---|---|
| Sagas / process managers | No scenario evidence in this review that a consumer needs them from this framework. MassTransit, NServiceBus and Wolverine cover them maturely. Adding them before the outbox/inbox work (WP-09/11) would compound unverified complexity. Declare NSC for S6 |
| Message scheduler / delayed delivery | Same reasoning. The only scheduling surface today (GAP-406) is fake; remove it rather than grow it |
| Multi-tenancy | RootCauses H2 already established that tenancy is not a feature. Adding it touches every provider (Cardinal Rule 4) with no consumer need shown |
| Distributed locks / leader election | Only the outbox needs multi-instance safety, and ADR-REL-001 claiming (WP-09) addresses it without a lock abstraction |
| Built-in resilience abstraction (a framework-wide Polly wrapper) | Four resilience implementations already coexist (DEBT-309, REL-045). The problem is divergence, not a missing abstraction; unify in WP-14 |
| Source-generated repositories / AOT-first persistence | No evidence of demand. Expression trees and EF are inherently reflection-heavy; AOT would be a redesign. Track trimming warnings only (DEBT-316) |
| A second cache provider (e.g. HybridCache adapter) | The existing multi-layer cache does not work yet (REL-019..024, 044). Fix before adding |
| GraphQL / gRPC edge packages | `Api` is a thin ProblemDetails mapper; edges belong to consumers (§A) |
| A framework-owned mediator (as a feature) | Only as an option inside the MediatR ADR, not as a capability for its own sake |
