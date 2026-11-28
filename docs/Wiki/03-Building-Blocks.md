# 03 — Framework Building Blocks

This document catalogs the reusable primitives exposed to consumer applications.

---

## Entity & Aggregate Hierarchy

### `IEntity` / `IEntity<TId>`

**Location:** `Domain/Entities/IEntity.cs`

```
IEntity (dynamic Id)
  └─ IEntity<TId> where TId : IEquatable<TId>, IComparable<TId>
       └─ IAggregateRoot<TId>
```

**Properties:** `Id`, `Enable`, `CreateDate`, `ModifyDate`

**Consumer usage:** All domain entities must implement `IEntity<TId>`. The framework repositories constrain on `IAggregateRoot<TId>`, so only aggregate roots are directly persistable.

**Risk:** The `dynamic` Id on the base `IEntity` exists for backward compatibility but bypasses type safety. The `Enable` soft-delete flag is a framework-imposed concern — not all domains need it.

### `Entity<TId>` / `AggregateRoot<TId>`

**Location:** `Domain/Entities/Entity.cs`, `Domain/Aggregates/AggregateRoot.cs`

**Entity<TId>** provides:
- Identity-based equality (Type + Id)
- `GetHashCode` using `HashCode.Combine`

**AggregateRoot<TId>** adds:
- `Version` property with `IncrementVersion()` for optimistic concurrency
- `DomainEvents` collection with `AddDomainEvent()` / `ClearDomainEvents()`
- `Validate()` method returning `Result` via `ValidationCollector`

**Consumer usage:** Extend `AggregateRoot<TId>` for aggregate roots. Override `Validate()` to add domain invariant checks.

**Risk:** `Validate()` uses the `Guard.For()` fluent API internally, but this is opt-in — nothing prevents an aggregate from being persisted without validation. The framework does not enforce validation at the repository level.

---

## Value Objects

### `ValueObject`

**Location:** `Domain/ValueObjects/ValueObject.cs`

Abstract base with structural equality via `GetEqualityComponents()`.

```csharp
public class Money : ValueObject
{
    public decimal Amount { get; }
    public string Currency { get; }
    protected override IEnumerable<object> GetEqualityComponents()
    {
        yield return Amount;
        yield return Currency;
    }
}
```

**Risk:** The `Aggregate` hash function with seed `1` can produce collisions for value objects with many components sharing the same values in different order.

---

## Domain Events

### `IDomainEvent` / `DomainEvent`

**Location:** `Domain/Events/IDomainEvent.cs`, `Domain/Events/DomainEvent.cs`

```
IDomainEvent
  ├─ EventId: Guid
  ├─ OccurredOnUtc: DateTime
  ├─ EventType: string
  ├─ Version: int
  └─ EventMetadata (CorrelationId, CausationId, UserId, Source)
```

`DomainEvent` is an abstract **record**, enabling structural equality and immutability.

**Consumer usage:** Define domain events as records extending `DomainEvent`. Raise via `AddDomainEvent()` on aggregate roots.

**Risk:** `EventMetadata` is required (throws `ArgumentNullException` if null), which adds ceremony. The framework does not provide an automatic dispatcher — consumers must implement `IDomainEventDispatcher`.

---

## Result Pattern

### `Result<T>` / `Result`

**Location:** `Domain/Result/Result.cs`, `Domain/Result/Result.Void.cs`

**11 status codes:** Ok, Created, Error, Forbidden, Unauthorized, Invalid, NotFound, NoContent, Conflict, CriticalError, Unavailable

**Factory methods:**
```csharp
Result<Order>.Success(order);
Result<Order>.NotFound();
Result<Order>.Invalid(new Error("price", "Must be positive"));
Result.Forbidden();
```

**Implicit conversions:** `Result<T>` ↔ `T` for ergonomic usage.

**Extension:** `ToPagedResult(PagedInfo)` for paginated responses.

**Consumer usage:** All repository and use case methods return `Result<T>`. Consumers must handle status codes — no exceptions thrown for expected failures.

**Risk:** The implicit conversion from `T` to `Result<T>` can mask the intent. `Result<Result>` as the void result type is an unusual choice that may confuse consumers.

---

## Validation

### `ValidationCollector` + Guard API

**Location:** `Domain/Validation/`

```csharp
Guard.For()
    .Against.Null(Name, "Name", "Name is required")
    .Against.MinLength(Name, 3, "Name", "Too short")
    .Against.Negative(Price, "Price", "Must be positive")
    .ToResult();
```

**Extension categories:**
- Basic: `Null()`, `EmptyGuid()`
- String: `MinLength()`, `MaxLength()`, `ExactLength()`, `Matches()`, `Email()`
- Numeric: `Negative<T>()`, `GreaterThan<T>()`, `Between<T>()`
- DateTime: `DefaultDate()`, `MustBeFuture()`, `MustBePast()`
- Collections: `NullOrEmpty<T>()`
- Technical: `Technical()` — critical severity

**Consumer usage:** Use in `AggregateRoot.Validate()` or standalone. The `DomainError` class supports `Code`, `Identifier`, `Message`, `Type`, `Severity`, and `Metadata`.

---

## Specification Pattern

### `ISpecification<TId, TAggregate>`

**Location:** `Domain.Specifications/Interfaces/ISpecification.cs`

The central query abstraction. Provider-agnostic query definition.

```csharp
public class ActiveOrdersSpec : Specification<Guid, Order>
{
    public ActiveOrdersSpec()
    {
        Where(o => o.Status == OrderStatus.Active);
        AddInclude(o => o.Items);
        OrderByDescending(o => o.CreateDate);
        Paging(0, 20);
        AsNoTracking();
    }
}
```

**Fluent API:**
- `Where(criteria)` — filter
- `AddInclude(expression)` / `AddInclude(string)` — navigation properties
- `OrderBy()` / `OrderByDescending()` — sorting
- `Paging(skip, take)` / `PagingPerPages(page, pageSize)` — pagination
- `AsNoTracking()` / `AsSplitQuery()` — EF-specific hints
- `Cardinality(SpecificationResultCardinality)` — result shape (List, First, Single, etc.)
- `And(otherSpec)` / `Or(otherSpec)` — composition via `ParameterRebinder`

**Consumer usage:** Define specifications as classes extending `Specification<TId, TAggregate>`. Pass to repository methods.

**Risk:** `AsNoTracking()` and `AsSplitQuery()` are EF-specific concerns leaking into the domain specification. MongoDB and Dapper ignore these flags.

### Aggregation Specifications (Modern, Type-Safe)

**Location:** `Domain.Specifications/Aggregations/`

```
IAggregationSpecification<TId, TAggregate, TResult>
  ├─ CountSpecification
  ├─ SumSpecification<TId, TAggregate, TValue>
  ├─ AvgSpecification<TId, TAggregate, TValue, TResult>
  ├─ MaxSpecification<TId, TAggregate, TResult>
  ├─ MinSpecification<TId, TAggregate, TResult>
  └─ AnySpecification
```

Zero-reflection dispatch via `TypedAggregationDispatcher`.

### Grouped Analytics (Modern)

```
IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult>
  ├─ GroupByExpression: Expression<Func<TAggregate, TKey>>
  └─ ResultProjection: Expression<Func<IGrouping<TKey, TAggregate>, TResult>>
```

### Legacy Analytics (Obsolete)

`IAnalyticsSpecification` / `AnalyticsSpecification` — uses `LambdaExpression` and `AggregationDefinition`. Marked `[Obsolete]`, scheduled for removal in V15.

---

## Repository Contracts

### `IReadRepository<TId, TAggregate>`

**Location:** `Persistence.Abstractions/IReadRepository.cs`

| Method | Return Type | Description |
|--------|------------|-------------|
| `ListAsync(spec)` | `Result<ICollection<TAggregate>>` | Filtered collection |
| `ListAsync<TProjected>(spec, projection)` | `Result<ICollection<TProjected>>` | Projected collection |
| `ListDynamicAsync(spec)` | `Result<ICollection<object>>` | Analytics results |
| `GetAsync(spec)` | `Result<TAggregate>` | Single entity |
| `GetByIdAsync(id)` | `Result<TAggregate>` | By primary key |
| `GetScalarAsync<T>(spec)` | `Result<T>` | Scalar aggregation |
| `AnyAsync(spec)` | `Result<bool>` | Existence check |
| `CountAsync(spec)` | `Result<int>` | Count |

All methods have synchronous counterparts (which internally call async — sync-over-async).

### `IWriteRepository<TId, TAggregate>`

**Location:** `Persistence.Abstractions/IWriteRepository.cs`

| Method | Return Type |
|--------|------------|
| `AddAsync(entity)` | `Result<TAggregate>` |
| `AddRangeAsync(entities)` | `Result<ICollection<TAggregate>>` |
| `UpdateAsync(entity)` | `Result<TAggregate>` |
| `RemoveAsync(spec)` | `Result` |
| `RemoveByIdAsync(id)` | `Result` |
| `RemoveRangeAsync(spec)` | `Result` |

### `IRepository<TId, TAggregate>`

Combines both interfaces for non-CQRS scenarios.

---

## Unit of Work

### `IUnitOfWork`

**Location:** `Persistence.Abstractions/IUnitOfWork.cs`

```csharp
Task<int> SaveChangesAsync(CancellationToken ct);
```

### `ITransactionalUnitOfWork`

**Location:** `Persistence.Abstractions/ITransactionalUnitOfWork.cs`

```csharp
Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken ct);
```

**Consumer usage:** Injected into MediatR pipeline. `TransactionBehavior` calls `SaveChangesAsync()` automatically after command handlers.

---

## Application Pipeline

### Use Case Hierarchy

```mermaid
classDiagram
    class IUseCase~TResponse~ {
        +dynamic? Request
    }
    class ICommand~TResponse~ {
        <<marker>>
    }
    class IQuery~TResponse~ {
        <<marker>>
    }

    IUseCase~TResponse~ <|-- ICommand~TResponse~
    IUseCase~TResponse~ <|-- IQuery~TResponse~

    class IIdempotentCommand {
        +string IdempotencyKey
    }

    ICommand~TResponse~ <|-- IIdempotentCommand
```

### Pipeline Behaviors (Execution Order)

```
┌─────────────────────────────────────────────┐
│ 1. ValidationBehavior       (FluentValidation) │
│ 2. AuthorizationBehavior    (IUseCaseAuthorizer) │
│ 3. LoggingBehavior          (ILogger)            │
│ 4. MetricsBehavior          (IUseCaseMetrics)    │
│ 5. ExceptionHandlingBehavior (IErrorPolicy)      │
│ 6. IdempotencyBehavior      (IIdempotencyStore)  │
│ 7. TransactionBehavior      (IUnitOfWork)        │
│                                                  │
│              ═══ Handler ═══                     │
└─────────────────────────────────────────────┘
```

All behaviors except `ExceptionHandlingBehavior` are opt-in via `ApplicationPipelineOptions`.

---

## Extension Points Summary

| Extension Point | Mechanism | What Consumers Implement |
|----------------|-----------|-------------------------|
| Domain entities | Inheritance | Extend `AggregateRoot<TId>` |
| Validation rules | FluentValidation | `AbstractValidator<TRequest>` |
| Authorization | Interface | `IUseCaseAuthorizer<TRequest>` |
| Error handling | Interface | `IErrorPolicy` (override `DefaultErrorPolicy`) |
| Idempotency | Interface | `IIdempotencyStore` |
| Metrics | Interface | `IUseCaseMetrics` |
| Correlation | Interface | `ICorrelationContext` |
| User context | Interface | `ICurrentUserService` |
| Time abstraction | Interface | `ITimeProviderService` |
| Cache service | Interface | `ICacheService` |
| Event dispatch | Interface | `IDomainEventDispatcher` |
| Domain services | Marker | `IDomainService` |
| Domain policies | Interface | `IDomainPolicy<TInput, TResult>` |
| Specifications | Inheritance | Extend `Specification<TId, TAggregate>` |
| Concurrency (Mongo) | Interface | `IConcurrencyStrategy` |
