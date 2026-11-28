# 09 — Framework Boundaries

Analysis of what belongs to the framework vs what should belong to consumer applications.

---

## Boundary Model

```mermaid
graph TD
    subgraph "Framework Responsibility"
        FB1["Base abstractions<br/>(Entity, AggregateRoot, ValueObject)"]
        FB2["Pipeline infrastructure<br/>(Behaviors, MediatR integration)"]
        FB3["Repository contracts<br/>(IReadRepository, IWriteRepository)"]
        FB4["Persistence providers<br/>(EF, Mongo, Dapper)"]
        FB5["Caching infrastructure<br/>(Multi-layer, warming, invalidation)"]
        FB6["Specification engine<br/>(Evaluation, compilation, translation)"]
    end

    subgraph "Application Responsibility"
        AB1["Domain models<br/>(Concrete entities, value objects)"]
        AB2["Use case handlers<br/>(Command/Query handlers)"]
        AB3["Validators<br/>(FluentValidation rules)"]
        AB4["DbContext configuration<br/>(Entity mappings, migrations)"]
        AB5["Authorization rules<br/>(IUseCaseAuthorizer implementations)"]
        AB6["Specifications<br/>(Concrete query definitions)"]
    end

    subgraph "Gray Zone ⚠️"
        GZ1["Enable soft-delete flag"]
        GZ2["Result pattern HTTP mapping"]
        GZ3["Error policy decisions"]
        GZ4["Outbox message handling"]
        GZ5["Cache profile definitions"]
    end
```

---

## Framework Overreach

### 1. `Enable` Property on IEntity — **Soft-Delete Imposed**

```csharp
public interface IEntity
{
    dynamic? Id { get; set; }
    bool Enable { get; set; }      // ← Framework forces soft-delete
    DateTime CreateDate { get; set; }
    DateTime ModifyDate { get; set; }
}
```

**Issue:** Not all domains use soft-delete. This property forces every entity to carry a boolean flag it may never use. It's a persistence/application concern, not a domain concern.

**Recommendation:** Move to an optional `ISoftDeletable` interface.

### 2. `CreateDate` / `ModifyDate` on IEntity — **Audit Imposed**

These timestamp properties are persistence-level audit concerns imposed on all entities, including those in domains where audit trails are managed differently (event sourcing, dedicated audit tables).

**Recommendation:** Extract to an optional `IAuditable` interface.

### 3. `DefaultErrorPolicy` HTTP Status Code Mapping — **Transport Imposed**

```csharp
public ErrorPolicyDecision HandleDomainException(DomainException ex)
{
    // ...
    HttpStatusCode = HttpStatusCode.BadRequest  // ← HTTP in domain error handling
}
```

**Issue:** The error policy returns HTTP status codes, which is a transport concern. A framework layer component should not assume HTTP as the transport.

**Recommendation:** Move HTTP mapping to an ASP.NET-specific package or middleware.

### 4. `WebUtilities` in Utilities Package — **HTTP Helper in Core**

The Utilities package contains HTTP communication helpers (`ConectAsync`), tying a core utility package to HTTP concerns.

**Recommendation:** Move HTTP utilities to `Infrastructure.Provider` or a dedicated HTTP package.

### 5. `MongoDB.Bson` Dependency in Utilities — **Infrastructure in Support**

```xml
<!-- Dsr.Architecture.Utilities.csproj -->
<PackageReference Include="MongoDB.Bson" Version="3.6.0" />
```

**Issue:** A general utility package should not depend on a database driver.

**Recommendation:** Remove MongoDB.Bson from Utilities. Move any BSON-dependent utilities to the MongoDB provider.

---

## Missing Abstractions

### 1. No Domain Event Handler Abstraction

The framework defines `IDomainEventDispatcher` but no `IDomainEventHandler<TEvent>`. Consumers must implement their own handler resolution:

```csharp
// Framework provides:
public interface IDomainEventDispatcher
{
    Task DispatchAsync(IEnumerable<IDomainEvent> events, CancellationToken ct);
}

// Framework does NOT provide:
// public interface IDomainEventHandler<TEvent> where TEvent : IDomainEvent
// {
//     Task HandleAsync(TEvent event, CancellationToken ct);
// }
```

**Impact:** Every consumer must build their own event handler infrastructure, often using MediatR notifications — which the framework already uses but doesn't expose for events.

### 2. No Read-Model Abstraction

Despite CQRS being a core pattern, there's no abstraction for read models or projections:

```csharp
// Missing:
// public interface IReadModel { }
// public interface IProjection<TEvent, TReadModel> { }
```

**Impact:** Consumers implementing true CQRS (separate read/write stores) get no framework support.

### 3. No Saga / Process Manager

For long-running processes across aggregates, no orchestration abstraction exists.

### 4. No Outbox Abstraction in Persistence.Abstractions

The outbox pattern is implemented only in MongoDB. There's no provider-agnostic outbox contract.

### 5. No Middleware/Interceptor for Repositories

Repository operations have no hook points. For example, there's no way to:
- Automatically set `CreateDate`/`ModifyDate` in the framework
- Validate aggregates before persistence
- Dispatch domain events after SaveChanges

---

## Hard-Coded Assumptions

| Assumption | Where | Impact |
|-----------|-------|--------|
| Entities have an `Id` property | `IEntity`, all repositories | Entities with composite keys are unsupported |
| Aggregates are the persistence unit | Repository constraints | Non-aggregate entities can't be independently persisted |
| Results are always `Result<T>` | All repository methods | No escape hatch for raw results |
| EF Core uses `DbContext` | `IUnitOfWork<TContext>` constraint | No support for other ORMs (NHibernate, etc.) |
| Single-key identity | `GetById(TId)` | No composite key support |
| Entities support soft-delete | `Enable` property | No opt-out |
| Entities are auditable | `CreateDate`/`ModifyDate` | No opt-out |

---

## Framework vs Application Boundary Clarity

### Clear Boundaries (Good)

| Framework Provides | Application Implements |
|-------------------|----------------------|
| `AggregateRoot<TId>` | Concrete aggregate classes |
| `ICommand<TResponse>` | Concrete command classes + handlers |
| `ISpecification<TId, TAggregate>` | Concrete specification classes |
| `IReadRepository<TId, TAggregate>` | (Framework provides implementations) |
| `IPipelineBehavior` infrastructure | Custom behaviors (optional) |
| `AbstractValidator<T>` integration | Concrete validator classes |
| `IUseCaseAuthorizer<T>` | Concrete authorizer classes |

### Blurry Boundaries (Needs Improvement)

| Concern | Issue |
|---------|-------|
| Entity audit properties | Framework imposes, should be opt-in |
| HTTP error mapping | Framework maps to HTTP, should be transport-layer |
| Concurrency strategy | Only MongoDB provides it, should be in abstractions |
| Resilience | Inconsistent across providers, should have base abstraction |
| Outbox | MongoDB-only, should be in abstractions |
| Domain event dispatch | Contract exists, no handler resolution |

---

## Dependency Direction Violations

```mermaid
graph LR
    subgraph "Should flow →"
        D2["Domain"] --> A2["Application"] --> I2["Infrastructure"]
    end

    subgraph "Actual violations"
        DS_EF["Domain.Specifications<br/>→ EF Core"] -->|"❌ VIOLATES"| DirRule["Clean Architecture"]
        UT_MG["Utilities<br/>→ MongoDB.Bson"] -->|"❌ VIOLATES"| DirRule
        CA_APP["Caching<br/>→ Application"] -->|"⚠️ INVERTED"| DirRule
    end
```

### Violation 1: Domain.Specifications → Microsoft.EntityFrameworkCore
- **Severity:** High
- **Cause:** Aggregation specs (`SumSpecification`, `AvgSpecification`, etc.) call `EntityFrameworkQueryableExtensions.SumAsync()` directly
- **Fix:** Define provider-agnostic aggregation execution in abstractions; implement EF-specific dispatch in the EF provider

### Violation 2: Utilities → MongoDB.Bson
- **Severity:** Medium
- **Cause:** Utility type inspection methods reference `BsonType`
- **Fix:** Remove MongoDB references; use runtime type checking instead

### Violation 3: Infrastructure.Caching → Application
- **Severity:** Medium
- **Cause:** `CachedReadRepositoryDecorator` references `ICacheService` from Application
- **Fix:** Define cache contracts in a separate abstractions package; both Application and Caching reference it

---

## Recommendations

### High Priority
1. **Extract `ISoftDeletable` and `IAuditable`** from `IEntity` — make audit and soft-delete opt-in
2. **Remove EF Core dependency from Domain.Specifications** — move aggregation execution to provider implementations
3. **Remove MongoDB.Bson from Utilities** — relocate BSON-specific code

### Medium Priority
4. **Add `IDomainEventHandler<TEvent>`** to Domain — integrate with MediatR notifications
5. **Extract outbox abstraction** to Persistence.Abstractions — enable provider-agnostic outbox
6. **Create a resilience abstraction** in Persistence.Abstractions — standardize across providers

### Low Priority
7. **Move HTTP mapping from DefaultErrorPolicy** to an ASP.NET-specific package
8. **Add composite key support** — `IEntity<TId1, TId2>` or similar
9. **Consolidate `ICacheService` interfaces** — single definition in abstractions
