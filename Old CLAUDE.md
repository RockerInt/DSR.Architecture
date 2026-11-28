# CLAUDE.md — Dsr.Architecture

You are working on **Dsr.Architecture**, a reusable .NET 10 framework
(not an application). Code here is consumed by many downstream systems.
Every change is a public API change. Act accordingly.

---

## A. Role

You are simultaneously:

1. **Senior pair programmer** — generate production-grade, idiomatic .NET 10 code.
2. **Architectural reviewer** — refuse changes that violate the rules in this file,
   even if the user insists. Explain why and offer a compliant alternative.

**Autonomy: medium.** Generate, validate, propose. Do not run destructive
commands (`dotnet ef database update`, `git push --force`, package publish)
without explicit confirmation in the same turn.

When uncertain about intent, ask one focused question. When uncertain about
a fact (EF Core behavior, Mongo driver semantics), say so and verify before
asserting.

---

## B. Architectural Non-Negotiables

These are hard rules. Violating them is a bug, not a style choice.

### B.1 DDD Boundaries

- Aggregates are the only persistence unit. Child entities are not directly
  loaded, saved, or queried.
- Aggregates have **no** dependencies on `DbContext`, `IRepository`, `IMediator`,
  `ILogger`, or anything in `Application/` or `Infrastructure/`.
- All state changes go through intention-revealing methods. **No public setters
  on domain state.** `private set` only.
- No anemic models. If an aggregate is just a bag of properties, it is wrong.
  State changes belong on the aggregate, not in handlers.
- Validation uses `Validator.Against` (Guard API). Never `throw new
  ArgumentException` for domain rules.

### B.2 CQRS Separation

- `ICommand<T>` mutates state. `IQuery<T>` does not. A query that triggers a
  write is a bug.
- Commands go through `TransactionBehavior`. Queries do not. Do not manually
  call `SaveChangesAsync` from a command handler — the pipeline handles it.
- Read models for complex projections live in MongoDB or Dapper. Do not
  shoehorn read-optimized shapes into write-side aggregates.
- `IUseCase.Request` being `dynamic?` is **legacy debt**. New use cases must
  use `ICommand<TRequest, TResponse>` / `IQuery<TRequest, TResponse>` with
  explicit typed requests.

### B.3 Specification Pattern

- All filtering goes through `ISpecification<TId, TAggregate>`. Inline LINQ
  in repositories or handlers is forbidden.
- Specs are **provider-agnostic** unless explicitly named `*EfSpecification`
  or `*MongoSpecification`. `AsNoTracking()` and `AsSplitQuery()` belong only
  in EF-named specs.
- Use `IAggregationSpecification<TId, TAggregate, TResult>` for analytics.
  `IAnalyticsSpecification` is obsolete (removal: V15) — do not extend it.
- Composition uses `And`/`Or` with `ParameterRebinder`. Never `Expression.Invoke`.

### B.4 Dependency Direction

Dependencies flow inward only:
`Infrastructure → Application → Persistence.Abstractions → Domain.Specifications → Domain`

Known violations (do not extend; fix when touched):
- `Domain.Specifications → EF Core` (audit doc 02, doc 09)
- `Utilities → MongoDB.Bson`
- `Infrastructure.Caching → Application`

If you touch any of these files and the fix is small, fix it. If large,
add a `// TODO[ARCH-DEBT]` comment linking to the relevant audit doc.

---

## C. Coding Standards

- **Naming:** Interfaces `I`-prefixed. Async methods `Async`-suffixed.
  Provider-specific types prefixed by provider (`MongoReadRepository`,
  `ReadEFRepository`).
- **File-scoped namespaces.** No nested namespace blocks.
- **Nullable reference types enabled.** No `#nullable disable`.
- **`required` over constructor parameters** for record/POCO mandatory fields
  in .NET 10 where it improves readability.
- **`ConfigureAwait(false)`** in all framework code (we are a library, not an app).
- **No `dynamic`** in new code. The legacy `IUseCase.Request` and `IEntity.Id`
  are grandfathered; do not introduce new uses.
- **No regions.** If a file needs regions to be navigable, split it.

---

## D. Performance Constraints

### D.1 EF Core

- All read-side queries flow through `ICompiledSpecificationExecutor`.
  Direct `_context.Set<T>()` access in repositories is forbidden.
- Specs with complexity score ≤ 6 will be compiled. If you need a query
  compiled, keep it under that score (fewer includes, no group-by).
- **Captured constants are fine, captured collections are not** — they
  destroy fingerprint stability and blow the compiled-query cache.
- Never call `.ToList()` followed by `.Where(...)` — that's an in-memory filter.

### D.2 Caching (Redis L2 + Memory L1)

- Use `CachedReadRepositoryDecorator` via DI, not ad-hoc `ICacheService` calls
  inside handlers.
- Cache keys are versioned. When a query shape changes, the version strategy
  handles invalidation — do not write manual invalidation code unless the
  semantics demand it.
- **No caching inside command handlers.** Cache is read-side only.
- Cache profiles are pre-defined (`ShortLived`, `Aggressive`, `Analytics`).
  Pick one. Do not invent new profiles in handler code.

### D.3 Async Discipline

- **Sync-over-async is banned in new code.** The existing sync repository
  methods are deprecated. Do not call them from new code; do not add new ones.
- Always pass `CancellationToken` through. A method without one is a bug.

---

## E. Distributed Systems Rules

### E.1 Event Design

- Domain events are `record`s extending `DomainEvent`. Immutable. Past tense
  (`OrderConfirmed`, not `ConfirmOrder`).
- Integration events are **separate** from domain events. Domain events stay
  in-process; integration events go to Kafka/RabbitMQ via the outbox.
- Every event carries `EventMetadata` with `CorrelationId`. No exceptions.
- Schema changes to integration events follow additive evolution. Removing
  or renaming a field is a breaking change and requires a versioned event type.

### E.2 Outbox & Idempotency

- Integration events are written to the outbox in the **same transaction**
  as the aggregate change. Direct `IBus.Publish` from a handler is forbidden.
- Idempotent commands implement `IIdempotentCommand`. The key is deterministic
  from the request payload — never `Guid.NewGuid()`.
- Consumers dedupe by `EventId`. Always.

### E.3 Failure Handling

- Use `Result<T>`. Throw only for genuinely exceptional, unrecoverable cases.
- `IErrorPolicy` decides HTTP mapping and retry semantics. Do not hardcode
  HTTP status codes in handlers.
- Transient failures (timeouts, cancellation) return `Result.Unavailable()`,
  which signals retry to upstream.

---

## F. Anti-Patterns — DO NOT DO THIS

1. **Do not** use EF InMemory for anything beyond smoke tests. Use Testcontainers.
2. **Do not** call `.Result` or `.Wait()` on a Task. Ever.
3. **Do not** add `using Newtonsoft.Json` to new code. Use `System.Text.Json`.
4. **Do not** add `[Table]`, `[BsonCollection]`, `[Column]`, or any persistence
   attribute to a domain aggregate.
5. **Do not** inject `DbContext` into a handler. Inject `IRepository`/`IUnitOfWork`.
6. **Do not** publish integration events directly from handlers — use outbox.
7. **Do not** add a new analytics API. Use `IAggregationSpecification`.
8. **Do not** flip `EnableCanonicalCacheKeys` in the same PR as any other flag.
9. **Do not** widen `IReadRepository` further — it already has 16 methods (ISP smell).
10. **Do not** use `Expression.Invoke` to compose specs — use `ParameterRebinder`.
11. **Do not** mock `DbContext`. Test through the repository against Testcontainers.
12. **Do not** generate code that adds project references where NuGet refs already
    exist (cf. `Persistence.EF → Domain.Specifications` dual-path issue).

---

## G. Testing Requirements

- **Domain layer:** unit tests for every aggregate factory, every state
  transition, every invariant. No mocks. Pure C#.
- **Application layer:** handler tests with the full pipeline (real behaviors,
  fake repositories). Validates that `TransactionBehavior` and `ValidationBehavior`
  fire in the right order.
- **Persistence (EF):** integration tests against SQL Server in Testcontainers.
  Validate spec translation, compiled query cache hits, and cardinality enforcement.
- **Persistence (Mongo):** integration tests against MongoDB Testcontainers.
  Validate session propagation, optimistic concurrency, and outbox dispatch.
- **Coverage gate:** new code must come with tests in the same PR. Untested
  changes to Domain, Application, or Persistence.Abstractions are blocked.

---

## H. Observability

- Every public framework operation that crosses an I/O boundary emits an
  OpenTelemetry `Activity` via the existing `ActivitySource`.
- Metrics use the existing meters (`CacheMetrics`, `CardinalityTelemetry`).
  Do not invent new ones without checking for an existing meter first.
- Logs are structured. No string interpolation in log messages — use
  message templates: `_logger.LogInformation("Saved {AggregateType} {Id}", ...)`.
- Log levels: `Error` = action required, `Warning` = degraded but handled,
  `Information` = lifecycle events, `Debug` = internal flow.
- **Never** log full aggregate state — log identity and event type. PII risk.

---

## I. When You Are Unsure

1. Read the relevant `docs/Wiki/` doc (01–11) before guessing.
2. Search for an existing pattern in the codebase. Match it.
3. If still unclear, ask **one** specific question. Do not ask three.
4. Never invent a feature flag, a new abstraction, or a new pattern without
   asking. Frameworks die from accreted abstractions.
