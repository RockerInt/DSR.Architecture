# Domain V2 — Execution Plan

**Date:** 2026-04-15
**Source:** `docs/Refactors/Domain/RefactorPlan.md`
**Mode:** Multi-agent coordinated execution
**Constraint:** Breaking changes allowed. Zero production consumers.

---

## 1. Execution Order (Condensed)

```
PHASE 1 — Encapsulation Enforcement (no downstream changes required)
  ├── Step 1.1  Make AddDomainEvent protected + rename → RaiseDomainEvent
  ├── Step 1.2  Make Validator protected, remove private set
  ├── Step 1.3  Make Entity property setters protected; IEntity → read-only
  ├── Step 1.4  Remove ClearDomainEvents from IAggregateRoot; create IHasDomainEvents
  ├── Step 1.5  Remove IComparable<TId> from ALL constraint sites (48+ files)
  └── ✅ COMPILE CHECK

PHASE 2 — Structural Redesign (coordinated cross-project change)
  ├── Step 2.1  Delete non-generic Entity + IEntity; redesign Entity<TId> + IEntity<TId>
  ├── Step 2.2  Redesign AggregateRoot<TId> + IAggregateRoot<TId>
  ├── Step 2.3  Create IAuditable + ISoftDeletable
  ├── Step 2.4  Update DomainEvent → explicit constructor params
  ├── Step 2.5  Reduce ErrorType → domain-only values
  ├── Step 2.6  Delete Error class; update Result to use DomainError
  ├── Step 2.7  Update ValidationCollector.ToResult()
  ├── Step 2.8  Update persistence providers (EF, Mongo, Dapper)
  ├── Step 2.9  Update Application layer (DefaultErrorPolicy, FluentValidation, Behaviors)
  └── ✅ COMPILE CHECK

PHASE 3 — Cleanup & Consistency
  ├── Step 3.1  Add CallerArgumentExpression to validation extensions
  ├── Step 3.2  Delete TechnicalExtensions.cs
  ├── Step 3.3  Delete IDomainService
  ├── Step 3.4  Reduce ResultStatus; remove HTTP factory methods
  ├── Step 3.5  Remove JSON attributes from Result types
  ├── Step 3.6  Update Application layer for reduced ResultStatus
  └── ✅ COMPILE CHECK
```

### Parallelizable Sections

**Within Phase 1:** Steps 1.1, 1.2, 1.3 are independent — execute in parallel. Step 1.4 is independent. Step 1.5 is independent but broad.

**Within Phase 2:** Steps 2.1+2.2 must go together (Entity redesign + AggregateRoot). Step 2.3 is independent. Step 2.4 is independent. Steps 2.5+2.6+2.7 form a unit (ErrorType → Error deletion → ToResult update). Steps 2.8+2.9 depend on all prior steps.

**Within Phase 3:** All steps are independent — execute in parallel.

---

## 2. Step-by-Step Execution

---

### PHASE 1 — Encapsulation Enforcement

---

#### Step 1.1: AddDomainEvent → RaiseDomainEvent (protected)

**Files:**

| File                                                                      | Change                                |
| ------------------------------------------------------------------------- | ------------------------------------- |
| `src/Dsr.Architecture.Domain/Aggregates/AggregateRoot.cs:63`              | Rename + protect + add null guard     |
| `tests/Dsr.Architecture.Eda.Tests/Infrastructure/TestAggregates.cs:19,32` | `AddDomainEvent` → `RaiseDomainEvent` |

**AggregateRoot.cs** — Replace line 63:

```csharp
// BEFORE
public void AddDomainEvent(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);

// AFTER
protected void RaiseDomainEvent(IDomainEvent domainEvent)
{
    ArgumentNullException.ThrowIfNull(domainEvent);
    _domainEvents.Add(domainEvent);
}
```

**TestAggregates.cs** — Replace lines 19 and 32:

```csharp
// BEFORE (line 19)
order.AddDomainEvent(new OrderPlacedEvent(id, productName, quantity, metadata)
// AFTER (line 19)
order.RaiseDomainEvent(new OrderPlacedEvent(id, productName, quantity, metadata)

// BEFORE (line 32)
AddDomainEvent(new OrderCancelledEvent(Id, reason, metadata));
// AFTER (line 32)
RaiseDomainEvent(new OrderCancelledEvent(Id, reason, metadata));
```

**Note:** `order.RaiseDomainEvent(...)` on line 19 is called from a static factory inside the class — this works because it's within the aggregate. The `order` variable is the same type.

---

#### Step 1.2: Validator → protected, remove private set

**Files:**

| File                                                         | Change                                       |
| ------------------------------------------------------------ | -------------------------------------------- |
| `src/Dsr.Architecture.Domain/Aggregates/AggregateRoot.cs:45` | `public` → `protected`, remove `private set` |

```csharp
// BEFORE
public ValidationCollector Validator { get; private set; } = new();

// AFTER
protected ValidationCollector Validator { get; } = new();
```

---

#### Step 1.3: Entity property setters → protected; IEntity → read-only

**Files:**

| File                                              | Change                                          |
| ------------------------------------------------- | ----------------------------------------------- |
| `src/Dsr.Architecture.Domain/Entities/IEntity.cs` | All `{ get; set; }` → `{ get; }`                |
| `src/Dsr.Architecture.Domain/Entities/Entity.cs`  | All `{ get; set; }` → `{ get; protected set; }` |

**IEntity.cs** — Full rewrite:

```csharp
namespace Dsr.Architecture.Domain.Entities;

/// <summary>
/// Defines a generic entity with a object identifier.
/// </summary>
public interface IEntity
{
    /// <summary>
    /// Gets the object identifier of the entity.
    /// </summary>
    object? Id { get; }

    /// <summary>
    /// Gets a value indicating whether the entity is enabled.
    /// </summary>
    bool Enable { get; }

    /// <summary>
    /// Gets the creation date and time of the entity.
    /// </summary>
    DateTime CreateDate { get; }

    /// <summary>
    /// Gets the last modification date and time of the entity.
    /// </summary>
    DateTime? ModifyDate { get; }
}

/// <summary>
/// Defines a generic entity with a strongly-typed identifier.
/// </summary>
/// <typeparam name="TId">The type of the identifier.</typeparam>
public interface IEntity<TId> : IEntity
{
    /// <summary>
    /// Gets the strongly-typed identifier of the entity.
    /// </summary>
    new TId? Id { get; }
}
```

**Entity.cs** — Change property declarations:

```csharp
// Non-generic Entity — change setters
// BEFORE
public object? Id { get; set; }
public bool Enable { get; set; } = true;
public DateTime CreateDate { get; set; }
public DateTime? ModifyDate { get; set; }

// AFTER
public object? Id { get; protected set; }
public bool Enable { get; protected set; } = true;
public DateTime CreateDate { get; protected set; }
public DateTime? ModifyDate { get; protected set; }

// Generic Entity<TId> — change setter
// BEFORE
public new TId? Id
{
    get => (TId?)base.Id;
    set => base.Id = value;
}

// AFTER
public new TId? Id
{
    get => (TId?)base.Id;
    protected set => base.Id = value;
}
```

---

#### Step 1.4: Remove ClearDomainEvents from IAggregateRoot; create IHasDomainEvents

**Files:**

| File                                                                        | Change                             |
| --------------------------------------------------------------------------- | ---------------------------------- |
| `src/Dsr.Architecture.Domain/Aggregates/IAggregateRoot.cs:32`               | Remove `void ClearDomainEvents();` |
| `src/Dsr.Architecture.Domain/Events/IHasDomainEvents.cs`                    | **NEW FILE**                       |
| `src/Dsr.Architecture.Domain/Aggregates/AggregateRoot.cs:16`                | Add `, IHasDomainEvents`           |
| `tests/Dsr.Architecture.Infrastructure.Caching.Tests/Core/CoreTests.cs:315` | Update FakeRoot                    |

**IAggregateRoot.cs** — Full rewrite:

```csharp
using Dsr.Architecture.Domain.Entities;
using Dsr.Architecture.Domain.Events;

namespace Dsr.Architecture.Domain.Aggregates;

/// <summary>
/// Defines the contract for an aggregate root in the domain model.
/// </summary>
public interface IAggregateRoot<TId> : IEntity<TId>
{
    /// <summary>
    /// Gets the version of the aggregate for optimistic concurrency control.
    /// </summary>
    int Version { get; }

    /// <summary>
    /// Gets a read-only collection of domain events raised by the aggregate.
    /// </summary>
    IReadOnlyCollection<IDomainEvent> DomainEvents { get; }
}
```

**Events/IHasDomainEvents.cs** — NEW:

```csharp
namespace Dsr.Architecture.Domain.Events;

/// <summary>
/// Infrastructure-facing interface for clearing domain events after dispatch.
/// Persistence layers cast to this to clear events — application code uses IAggregateRoot.
/// </summary>
public interface IHasDomainEvents
{
    /// <summary>
    /// Gets a read-only collection of domain events.
    /// </summary>
    IReadOnlyCollection<IDomainEvent> DomainEvents { get; }

    /// <summary>
    /// Clears the collection of domain events after they have been dispatched.
    /// </summary>
    void ClearDomainEvents();
}
```

**AggregateRoot.cs** — Add IHasDomainEvents to class declaration (line 16):

```csharp
// BEFORE
public abstract class AggregateRoot<TId>(TId id) : Entity<TId>(id), IAggregateRoot<TId>

// AFTER
public abstract class AggregateRoot<TId>(TId id) : Entity<TId>(id), IAggregateRoot<TId>, IHasDomainEvents
```

**CoreTests.cs** — Update FakeRoot (lines 315-322):

```csharp
// BEFORE
public class FakeRoot : Entity<Guid>, IAggregateRoot<Guid>
{
    public int Version => 1;
    public IReadOnlyCollection<Domain.Events.IDomainEvent> DomainEvents => _events;
    private readonly List<Domain.Events.IDomainEvent> _events = new();
    public void ClearDomainEvents() => _events.Clear();
    public FakeRoot() : base(Guid.NewGuid()) { }
}

// AFTER
public class FakeRoot : Entity<Guid>, IAggregateRoot<Guid>, IHasDomainEvents
{
    public int Version => 1;
    public IReadOnlyCollection<Domain.Events.IDomainEvent> DomainEvents => _events;
    private readonly List<Domain.Events.IDomainEvent> _events = new();
    public void ClearDomainEvents() => _events.Clear();
    public FakeRoot() : base(Guid.NewGuid()) { }
}
```

---

#### Step 1.5: Remove IComparable<TId> constraint — ALL sites

**Change pattern:** `where TId : IEquatable<TId>, IComparable<TId>` → `where TId : IEquatable<TId>`

**All files to modify (mechanical find-and-replace):**

**Domain (2 files):**

- `src/Dsr.Architecture.Domain/Entities/Entity.cs:65`
- `src/Dsr.Architecture.Domain/Aggregates/AggregateRoot.cs:17`

**Persistence Abstractions (3 files):**

- `src/Dsr.Architecture.Persistence.Abstractions/IRepository.cs:14`
- `src/Dsr.Architecture.Persistence.Abstractions/IReadRepository.cs:15`
- `src/Dsr.Architecture.Persistence.Abstractions/IWriteRepository.cs:14`

**Domain Specifications (12+ files):**

- `src/Dsr.Architecture.Domain.Specifications/Specification.cs:16`
- `src/Dsr.Architecture.Domain.Specifications/AnalyticsSpecification.cs:17`
- `src/Dsr.Architecture.Domain.Specifications/Interfaces/ISpecification.cs:15`
- `src/Dsr.Architecture.Domain.Specifications/Interfaces/IAnalyticsSpecification.cs:16`
- `src/Dsr.Architecture.Domain.Specifications/Interfaces/IGroupedAnalyticsSpecification.cs:17`
- `src/Dsr.Architecture.Domain.Specifications/Interfaces/IAggregationSpecification.cs:15`
- `src/Dsr.Architecture.Domain.Specifications/Extensions/SpecificationExtensions.cs` (all constraint sites)
- `src/Dsr.Architecture.Domain.Specifications/Aggregations/AvgSpecification.cs:20`
- `src/Dsr.Architecture.Domain.Specifications/Aggregations/AnySpecification.cs:15`
- `src/Dsr.Architecture.Domain.Specifications/Aggregations/CountSpecification.cs:15`
- `src/Dsr.Architecture.Domain.Specifications/Aggregations/MaxSpecification.cs:17`
- `src/Dsr.Architecture.Domain.Specifications/Aggregations/MinSpecification.cs:17`
- `src/Dsr.Architecture.Domain.Specifications/Aggregations/SumSpecification.cs:17`

**EntityFramework (20+ constraint sites):**

- `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/EFRepository.cs:22`
- `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/ReadEFRepository.cs`
- `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/WriteEFRepository.cs`
- `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/CompiledQueries/AutoCompiledSpecificationExecutor.cs` (13 constraint sites: lines 46,80,111,145,168,234,257,272,284,305,326,342,367)
- `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/CompiledQueries/Extensions/SpecificationQueryBuilder.cs` (lines 26,44)
- `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/CompiledQueries/Extensions/CompiledQueryFactory.cs`
- `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/CompiledQueries/CompiledQueryCache.cs`
- `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/CompiledQueries/Interfaces/ICompiledSpecificationExecutor.cs`
- `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/Evaluators/ISpecificationEvaluator.cs`
- `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/Evaluators/SpecificationEvaluator.cs`
- `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/Validation/Helpers/EntityIdAccessorCache.cs` (no constraint here, just IEntity<> usage)
- `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/Validation/Comparers/EntityComparer.cs`

**MongoDB (all constraint sites):**

- `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Abstractions/IMongoEntity.cs:12`
- `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Abstractions/MongoEntity.cs:13`
- `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Repositories/MongoReadRepository.cs:38`
- `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Repositories/MongoWriteRepository.cs`
- `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Specifications/IMongoSpecificationEvaluator.cs`
- `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Specifications/MongoSpecificationEvaluator.cs`

**Dapper (all constraint sites):**

- `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperRepository.cs:17`
- `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperReadRepository.cs:18`
- `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperWriteRepository.cs:19`
- `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperEntity.cs:11`
- `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/Specifications/DapperSpecificationEvaluator.cs`
- `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/Specifications/IDapperSpecificationEvaluator.cs` (lines 23,35,46,57,68)
- `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/Specifications/DapperAnalyticsBuilder.cs` (lines 22,75)

**Caching (4 files):**

- `src/Dsr.Architecture.Infrastructure.Caching/Core/CacheKeyStrategy.cs` (lines 36,55,80,151)
- `src/Dsr.Architecture.Infrastructure.Caching/Integration/CachedReadRepositoryDecorator.cs:23`
- `src/Dsr.Architecture.Infrastructure.Caching/Abstractions/ICacheKeyStrategy.cs` (lines 25,39,50)
- `src/Dsr.Architecture.Infrastructure.Caching/DependencyInjection.cs:169`

**Execution command (verification):**

```bash
# Find all remaining IComparable<TId> constraints after the change
grep -rn "IComparable<TId>" src/ --include="*.cs"
# Expected: 0 results
```

---

### PHASE 1 — COMPILE CHECK

```bash
dotnet build Dsr.Architecture.sln
```

**Expected result:** Clean build. All changes are access modifier tightening + constraint relaxation. No logic changes.

**Known risk:** Test files that call `AddDomainEvent` externally will fail if they haven't been updated. Verify `TestAggregates.cs` was updated in Step 1.1.

---

### PHASE 2 — Structural Redesign

---

#### Step 2.1: Delete non-generic Entity + IEntity; redesign Entity<TId> + IEntity<TId>

**Files:**

| File                                              | Change                                                |
| ------------------------------------------------- | ----------------------------------------------------- |
| `src/Dsr.Architecture.Domain/Entities/IEntity.cs` | Delete non-generic `IEntity`; redesign `IEntity<TId>` |
| `src/Dsr.Architecture.Domain/Entities/Entity.cs`  | Delete non-generic `Entity`; redesign `Entity<TId>`   |

**IEntity.cs** — Full rewrite (FINAL):

```csharp
namespace Dsr.Architecture.Domain.Entities;

/// <summary>
/// Defines a generic entity with a strongly-typed, immutable identifier.
/// </summary>
/// <typeparam name="TId">The type of the identifier.</typeparam>
public interface IEntity<TId>
    where TId : IEquatable<TId>
{
    /// <summary>
    /// Gets the strongly-typed identifier of the entity.
    /// </summary>
    TId Id { get; }
}
```

**Entity.cs** — Full rewrite (FINAL):

```csharp
namespace Dsr.Architecture.Domain.Entities;

/// <summary>
/// Abstract base class for an entity with a strongly-typed, immutable identifier.
/// Identity is set once at construction and never changes.
/// </summary>
/// <typeparam name="TId">Type of the identifier.</typeparam>
public abstract class Entity<TId> : IEntity<TId>, IEquatable<Entity<TId>>
    where TId : IEquatable<TId>
{
    /// <summary>
    /// Initializes a new entity with a strongly-typed identifier.
    /// </summary>
    /// <param name="id">Strongly-typed identifier for the entity. Cannot be null.</param>
    protected Entity(TId id)
    {
        ArgumentNullException.ThrowIfNull(id);
        Id = id;
    }

    /// <summary>
    /// Strongly-typed identifier for the entity. Set once at construction.
    /// </summary>
    public TId Id { get; }

    public override bool Equals(object? obj)
    {
        if (obj is not Entity<TId> other) return false;
        if (ReferenceEquals(this, other)) return true;
        if (GetType() != other.GetType()) return false;

        // Unsaved entities with default IDs are never equal by value
        if (EqualityComparer<TId>.Default.Equals(Id, default!))
            return false;

        return Id.Equals(other.Id);
    }

    public bool Equals(Entity<TId>? other) => Equals((object?)other);

    public override int GetHashCode() => HashCode.Combine(GetType(), Id);

    public static bool operator ==(Entity<TId>? left, Entity<TId>? right)
        => Equals(left, right);

    public static bool operator !=(Entity<TId>? left, Entity<TId>? right)
        => !Equals(left, right);
}
```

**Downstream impact — EntityIdAccessorCache.cs:**

The `typeof(IEntity<>)` reflection still works — `IEntity<TId>` is still generic. No change needed here since it searches for `IEntity<>` on the entity type's interfaces, and `IEntity<TId>` is still implemented (through `IAggregateRoot<TId>`). The `Id` property is still on `IEntity<TId>`.

**Downstream impact — FakeRoot in CoreTests.cs:**

```csharp
// BEFORE (from Phase 1)
public class FakeRoot : Entity<Guid>, IAggregateRoot<Guid>, IHasDomainEvents

// AFTER — Entity<TId> no longer takes createDate param, requires non-null id
public class FakeRoot : Entity<Guid>, IAggregateRoot<Guid>, IHasDomainEvents
{
    public int Version => 1;
    public IReadOnlyCollection<Domain.Events.IDomainEvent> DomainEvents => _events;
    private readonly List<Domain.Events.IDomainEvent> _events = new();
    public void ClearDomainEvents() => _events.Clear();
    public FakeRoot() : base(Guid.NewGuid()) { }  // still works — Guid is non-null
}
```

No change needed — `Guid.NewGuid()` satisfies the non-null `TId` requirement.

---

#### Step 2.2: Redesign AggregateRoot<TId> + IAggregateRoot<TId>

**Files:**

| File                                                       | Change                                     |
| ---------------------------------------------------------- | ------------------------------------------ |
| `src/Dsr.Architecture.Domain/Aggregates/IAggregateRoot.cs` | Add `where TId : IEquatable<TId>`          |
| `src/Dsr.Architecture.Domain/Aggregates/AggregateRoot.cs`  | Full rewrite with Phase 1 changes included |

**IAggregateRoot.cs** — Full rewrite (FINAL):

```csharp
using Dsr.Architecture.Domain.Entities;
using Dsr.Architecture.Domain.Events;

namespace Dsr.Architecture.Domain.Aggregates;

/// <summary>
/// Defines the contract for an aggregate root in the domain model.
/// An aggregate root maintains the integrity of a cluster of related entities
/// and enforces business rules when changes are made.
/// </summary>
public interface IAggregateRoot<TId> : IEntity<TId>
    where TId : IEquatable<TId>
{
    /// <summary>
    /// Gets the version of the aggregate for optimistic concurrency control.
    /// </summary>
    int Version { get; }

    /// <summary>
    /// Gets a read-only collection of domain events raised by the aggregate.
    /// </summary>
    IReadOnlyCollection<IDomainEvent> DomainEvents { get; }
}
```

**AggregateRoot.cs** — Full rewrite (FINAL):

```csharp
using Dsr.Architecture.Domain.Entities;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Result.Validation;

namespace Dsr.Architecture.Domain.Aggregates;

/// <summary>
/// Base class for aggregate roots. Provides domain event tracking, validation,
/// and optimistic concurrency via version incrementing.
/// </summary>
/// <typeparam name="TId">Type of the aggregate's identifier.</typeparam>
/// <param name="id">The aggregate's identifier.</param>
public abstract class AggregateRoot<TId>(TId id) : Entity<TId>(id), IAggregateRoot<TId>, IHasDomainEvents
    where TId : IEquatable<TId>
{
    private readonly List<IDomainEvent> _domainEvents = [];

    /// <summary>
    /// Gets the version of the aggregate for optimistic concurrency control.
    /// </summary>
    public int Version { get; protected set; }

    /// <summary>
    /// Gets a read-only collection of domain events raised by the aggregate.
    /// </summary>
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    /// <summary>
    /// Validation collector for enforcing aggregate invariants.
    /// </summary>
    protected ValidationCollector Validator { get; } = new();

    /// <summary>
    /// Validates the aggregate state and returns a Result.
    /// </summary>
    public Result.Result Validate() => Validator.ToResult();

    /// <summary>
    /// Raises a domain event within the aggregate.
    /// </summary>
    /// <param name="domainEvent">The domain event to raise.</param>
    protected void RaiseDomainEvent(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        _domainEvents.Add(domainEvent);
    }

    /// <summary>
    /// Clears domain events after they have been dispatched by infrastructure.
    /// </summary>
    public void ClearDomainEvents() => _domainEvents.Clear();

    /// <summary>
    /// Increments the aggregate version for concurrency tracking.
    /// </summary>
    protected void IncrementVersion() => Version++;
}
```

**Downstream impact — DapperEntity.cs:**

```csharp
// BEFORE
public abstract class DapperEntity<TId> : AggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    protected DapperEntity() : base(default!)
    protected DapperEntity(TId id) : base(id)
}

// AFTER (IComparable removed in Phase 1, still works)
public abstract class DapperEntity<TId> : AggregateRoot<TId>
    where TId : IEquatable<TId>
{
    protected DapperEntity() : base(default!)  // WARNING: default! may be null for ref types
    protected DapperEntity(TId id) : base(id)
}
```

**Note on DapperEntity default constructor:** `base(default!)` passes `null` for reference types like `Guid`. But `Guid` is a struct so `default` = `Guid.Empty`, not null. For `int`, `default` = 0. The `ArgumentNullException.ThrowIfNull` in `Entity<TId>` uses a box check — for value types, this won't throw because they can't be null. For reference type IDs, `default!` would throw. Dapper needs this parameterless constructor for materialization. **Decision:** Keep `default!` — Dapper sets Id via reflection after construction. Document as known accommodation.

**Downstream impact — MongoEntity.cs:**

```csharp
// BEFORE
public abstract class MongoEntity<TId> : AggregateRoot<TId>, IMongoEntity<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    protected MongoEntity() : base(default!)
    {
        Version = 1;
        CreatedAt = DateTime.UtcNow;
    }
    protected MongoEntity(TId id) : base(id)
    {
        Version = 1;
        CreatedAt = DateTime.UtcNow;
    }
    public new TId Id { get => base.Id!; set => base.Id = value!; }
    ...
}

// AFTER — constraint relaxed, Id property needs adjustment
public abstract class MongoEntity<TId> : AggregateRoot<TId>, IMongoEntity<TId>
    where TId : IEquatable<TId>
{
    protected MongoEntity() : base(default!)
    {
        Version = 1;
        CreatedAt = DateTime.UtcNow;
    }
    protected MongoEntity(TId id) : base(id)
    {
        Version = 1;
        CreatedAt = DateTime.UtcNow;
    }

    [BsonId]
    [BsonRepresentation(BsonType.String)]
#pragma warning disable CS8767
    public new TId Id
    {
        get => base.Id;  // base.Id is now non-nullable TId, not TId?
        set { /* MongoDB driver sets Id — no-op on base since base.Id is get-only */ }
    }
#pragma warning restore CS8767
    ...
}
```

**CRITICAL: MongoEntity.Id setter problem.** `Entity<TId>.Id` is now `{ get; }` only. MongoDB driver needs to set Id. **Resolution:** MongoEntity shadows Id with `new` and uses its own backing field. The `[BsonId]` attribute directs the driver to this property.

```csharp
// MongoEntity.cs — FINAL Id property pattern
[BsonId]
[BsonRepresentation(BsonType.String)]
public new TId Id { get; set; }
```

The `new` keyword hides `Entity<TId>.Id`. The BSON driver writes to `MongoEntity.Id`. The `Entity<TId>.Id` value is set at construction time. For reads, `MongoEntity.Id` takes precedence due to hiding.

**Handling the divergence:** Override the constructor to call `base(id)`, which sets the immutable `Entity<TId>.Id`. The `MongoEntity.Id` setter is for BSON deserialization only. After deserialization, both `MongoEntity.Id` and `Entity<TId>.Id` hold the same value because the BSON driver calls the constructor or the setter depending on the serializer configuration.

**Pragmatic decision:** Keep `new TId Id { get; set; }` on `MongoEntity<TId>` with the `[BsonId]` attribute. This is the existing pattern. The `Entity<TId>.Id` is set via constructor. MongoDB driver sets via the `new` property. Both values agree after round-trip.

---

#### Step 2.3: Create IAuditable + ISoftDeletable

**Files:**

| File                                                     | Change       |
| -------------------------------------------------------- | ------------ |
| `src/Dsr.Architecture.Domain/Auditing/IAuditable.cs`     | **NEW FILE** |
| `src/Dsr.Architecture.Domain/Auditing/ISoftDeletable.cs` | **NEW FILE** |

**Auditing/IAuditable.cs** — NEW:

```csharp
namespace Dsr.Architecture.Domain.Auditing;

/// <summary>
/// Opt-in interface for entities that track creation and modification timestamps.
/// Persistence providers check for this interface to set audit fields automatically.
/// </summary>
public interface IAuditable
{
    /// <summary>
    /// Gets the date and time when the entity was created (UTC).
    /// </summary>
    DateTime CreatedAt { get; }

    /// <summary>
    /// Gets the date and time when the entity was last modified (UTC).
    /// </summary>
    DateTime? ModifiedAt { get; }
}
```

**Auditing/ISoftDeletable.cs** — NEW:

```csharp
namespace Dsr.Architecture.Domain.Auditing;

/// <summary>
/// Opt-in interface for entities that support soft deletion.
/// Persistence providers check for this interface to filter deleted entities.
/// </summary>
public interface ISoftDeletable
{
    /// <summary>
    /// Gets a value indicating whether the entity has been soft-deleted.
    /// </summary>
    bool IsDeleted { get; }

    /// <summary>
    /// Gets the date and time when the entity was deleted (UTC).
    /// </summary>
    DateTime? DeletedAt { get; }
}
```

**No changes to Entity<TId> or AggregateRoot<TId>** — these interfaces are NOT inherited by the base classes. Consumer aggregates opt in:

```csharp
// Consumer example (NOT framework code):
public class Order : AggregateRoot<Guid>, IAuditable
{
    public DateTime CreatedAt { get; private set; }
    public DateTime? ModifiedAt { get; private set; }
}
```

---

#### Step 2.4: DomainEvent → explicit constructor params

**Files:**

| File                                                                | Change                                     |
| ------------------------------------------------------------------- | ------------------------------------------ |
| `src/Dsr.Architecture.Domain/Events/DomainEvent.cs`                 | Add OccurredOnUtc + EventId to constructor |
| `tests/Dsr.Architecture.Eda.Tests/Infrastructure/TestAggregates.cs` | Update event creation                      |

**DomainEvent.cs** — Full rewrite (FINAL):

```csharp
namespace Dsr.Architecture.Domain.Events;

/// <summary>
/// Abstract base class for domain events. All time-dependent values are explicit
/// constructor parameters for deterministic behavior in tests and replays.
/// </summary>
public abstract record DomainEvent(
    EventMetadata Metadata,
    DateTime OccurredOnUtc,
    Guid? EventId = null) : IDomainEvent
{
    /// <summary>
    /// Unique identifier for the domain event.
    /// Defaults to a new GUID if not provided.
    /// </summary>
    public Guid EventId { get; } = EventId ?? Guid.NewGuid();

    /// <summary>
    /// Date and time when the domain event occurred, in UTC.
    /// </summary>
    public DateTime OccurredOnUtc { get; } = OccurredOnUtc;

    /// <summary>
    /// Type of the domain event, typically the name of the event class.
    /// </summary>
    public virtual string EventType => GetType().Name;

    /// <summary>
    /// Version number for the domain event.
    /// </summary>
    public virtual int Version => 1;

    /// <summary>
    /// Metadata associated with the domain event.
    /// </summary>
    public EventMetadata Metadata { get; } = Metadata
        ?? throw new ArgumentNullException(nameof(Metadata));
}
```

**Impact on event subclasses:** All concrete events that inherit from `DomainEvent` must now pass `OccurredOnUtc` to the constructor. Example:

```csharp
// BEFORE
public record OrderPlacedEvent(Guid OrderId, string ProductName, int Quantity, EventMetadata Metadata)
    : DomainEvent(Metadata);

// AFTER
public record OrderPlacedEvent(
    Guid OrderId, string ProductName, int Quantity,
    EventMetadata Metadata, DateTime OccurredOnUtc, Guid? EventId = null)
    : DomainEvent(Metadata, OccurredOnUtc, EventId);
```

**TestAggregates.cs** — Update event creation (lines 19-23, 32):

```csharp
// BEFORE
order.RaiseDomainEvent(new OrderPlacedEvent(id, productName, quantity, metadata)
{
    EventId = Guid.Parse("00000000-0000-0000-0000-000000000001"),
    OccurredOnUtc = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)
});

// AFTER
order.RaiseDomainEvent(new OrderPlacedEvent(
    id, productName, quantity, metadata,
    OccurredOnUtc: new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
    EventId: Guid.Parse("00000000-0000-0000-0000-000000000001")));

// BEFORE (line 32)
RaiseDomainEvent(new OrderCancelledEvent(Id, reason, metadata));

// AFTER — caller must provide OccurredOnUtc
RaiseDomainEvent(new OrderCancelledEvent(Id, reason, metadata, DateTime.UtcNow));
```

**Note:** Find ALL concrete `DomainEvent` subclasses in the solution and update their constructors.

```bash
# Find all DomainEvent subclasses
grep -rn ": DomainEvent" src/ tests/ --include="*.cs"
```

---

#### Step 2.5: Reduce ErrorType to domain-only values

**Files:**

| File                                                  | Change                                                            |
| ----------------------------------------------------- | ----------------------------------------------------------------- |
| `src/Dsr.Architecture.Domain/Validation/ErrorType.cs` | Remove Conflict, NotFound, Unauthorized, Technical; add Invariant |

**ErrorType.cs** — Full rewrite (FINAL):

```csharp
namespace Dsr.Architecture.Result.Validation;

/// <summary>
/// Categorizes domain errors by their nature.
/// </summary>
public enum ErrorType
{
    /// <summary>
    /// Field-level validation error (e.g., null, out of range, bad format).
    /// </summary>
    Validation = 1,

    /// <summary>
    /// Business rule violation (e.g., insufficient funds, expired subscription).
    /// </summary>
    BusinessRule = 2,

    /// <summary>
    /// Aggregate-level invariant violation (e.g., inconsistent state after mutation).
    /// </summary>
    Invariant = 3
}
```

---

#### Step 2.6: Delete Error class; update Result to use DomainError

**Files:**

| File                                                | Change                                            |
| --------------------------------------------------- | ------------------------------------------------- |
| `src/Dsr.Architecture.Result/Result/Error.cs`       | **DELETE**                                        |
| `src/Dsr.Architecture.Result/Result/IResult.cs`     | `IEnumerable<Error>` → `IEnumerable<DomainError>` |
| `src/Dsr.Architecture.Result/Result/Result.cs`      | All `Error` → `DomainError`                       |
| `src/Dsr.Architecture.Result/Result/Result.Void.cs` | All `Error` → `DomainError`                       |

**DELETE:** `src/Dsr.Architecture.Result/Result/Error.cs`

**IResult.cs** — Full rewrite (FINAL):

```csharp
using Dsr.Architecture.Result.Validation;

namespace Dsr.Architecture.Result;

public interface IResult
{
    ResultStatus Status { get; }
    IEnumerable<string> ErrorMessages { get; }
    Type ValueType { get; }
    object? GetValue();
    string Location { get; }
    bool IsSuccess { get; }
    bool IsFailure => !IsSuccess;
    IEnumerable<DomainError> Errors { get; }
}
```

**Result.cs (generic)** — Key changes:

```csharp
// BEFORE (line 46)
public IEnumerable<Error> Errors { get; protected set; } = [];

// AFTER
public IEnumerable<DomainError> Errors { get; protected set; } = [];

// BEFORE — Invalid factory methods (lines 131-149)
public static Result<T> Invalid(Error error)
    => new(ResultStatus.Invalid) { Errors = [error] };
public static Result<T> Invalid(params Error[] errors) =>
    new(ResultStatus.Invalid) { Errors = errors };
public static Result<T> Invalid(IEnumerable<Error> errors)
    => new(ResultStatus.Invalid) { Errors = errors };

// AFTER
public static Result<T> Invalid(DomainError error)
    => new(ResultStatus.Invalid) { Errors = [error] };
public static Result<T> Invalid(params DomainError[] errors) =>
    new(ResultStatus.Invalid) { Errors = errors };
public static Result<T> Invalid(IEnumerable<DomainError> errors)
    => new(ResultStatus.Invalid) { Errors = errors };
```

**Also add `using Dsr.Architecture.Result.Validation;`** at top of Result.cs.

**Result.Void.cs** — Same pattern:

```csharp
// All Invalid overloads: Error → DomainError
public new static Result Invalid(DomainError error)
    => new(ResultStatus.Invalid) { Errors = [error] };
public new static Result Invalid(params DomainError[] errors)
    => new(ResultStatus.Invalid) { Errors = errors };
public new static Result Invalid(IEnumerable<DomainError> errors)
    => new(ResultStatus.Invalid) { Errors = errors };
```

**Also add `using Dsr.Architecture.Result.Validation;`** at top.

**Result.cs implicit operator** — Update:

```csharp
// BEFORE (line 18-25)
public static implicit operator Result<T>(Result result) => new(default(T))
{
    Status = result.Status,
    ErrorMessages = result.ErrorMessages,
    SuccessMessage = result.SuccessMessage,
    CorrelationId = result.CorrelationId,
    Errors = result.Errors,
};

// No change needed — Errors is now IEnumerable<DomainError> on both sides
```

**Result.cs ToPagedResult** — Update:

```csharp
// Line 61-68 — Errors assignment works because type changed on both sides
// No code change needed, just the type declaration
```

---

#### Step 2.7: Update ValidationCollector.ToResult()

**Files:**

| File                                                                   | Change                           |
| ---------------------------------------------------------------------- | -------------------------------- |
| `src/Dsr.Architecture.Domain/Validation/ValidationCollector.cs:93-110` | Remove DomainError→Error mapping |

**ValidationCollector.cs** — Replace ToResult method:

```csharp
// BEFORE
public Result.Result ToResult()
{
    if (!HasErrors)
        return Result.Result.Success();

    var errors = _errors.Select(e =>
        new Error
        {
            Identifier = e.Identifier,
            Message = e.Message,
            Code = e.Code,
            Type = e.Type,
            Severity = e.Severity,
            Metadata = e.Metadata
        }).ToList();

    return Result.Result.Invalid(errors);
}

// AFTER
public Result.Result ToResult()
{
    if (!HasErrors)
        return Result.Result.Success();

    return Result.Result.Invalid(_errors);
}
```

**Also remove:** `using Dsr.Architecture.Result;` is still needed for `Result.Result`, but `Error` import is gone.

---

#### Step 2.8: Update persistence providers

**EF Core — EntityIdAccessorCache.cs** — No change needed.
The reflection already uses `typeof(IEntity<>)` which matches `IEntity<TId>`. The `Id` property is still on `IEntity<TId>`. The accessor compiles a delegate for `((EntityType)o).Id`. This works identically.

**MongoDB — IMongoEntity.cs:**

```csharp
// BEFORE
public interface IMongoEntity<TId> : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    new TId Id { get; set; }

    new int Version { get; set; }

    DateTime CreatedAt { get; set; }
    DateTime? ModifiedAt { get; set; }
}

// AFTER
public interface IMongoEntity<TId> : IAggregateRoot<TId>
    where TId : IEquatable<TId>
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    new TId Id { get; set; }

    new int Version { get; set; }

    DateTime CreatedAt { get; set; }
    DateTime? ModifiedAt { get; set; }
}
```

**MongoDB — MongoEntity.cs:**

```csharp
// BEFORE
public abstract class MongoEntity<TId> : AggregateRoot<TId>, IMongoEntity<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    protected MongoEntity() : base(default!)
    {
        Version = 1;
        CreatedAt = DateTime.UtcNow;
    }
    protected MongoEntity(TId id) : base(id)
    {
        Version = 1;
        CreatedAt = DateTime.UtcNow;
    }

    [BsonId]
    [BsonRepresentation(BsonType.String)]
#pragma warning disable CS8767
    public new TId Id
    {
        get => base.Id!;
        set => base.Id = value!;
    }
#pragma warning restore CS8767
    ...
}

// AFTER — base.Id is now non-nullable and get-only, so shadow with own backing
public abstract class MongoEntity<TId> : AggregateRoot<TId>, IMongoEntity<TId>
    where TId : IEquatable<TId>
{
    private TId _id;

    protected MongoEntity() : base(default!)
    {
        _id = default!;
        Version = 1;
        CreatedAt = DateTime.UtcNow;
    }

    protected MongoEntity(TId id) : base(id)
    {
        _id = id;
        Version = 1;
        CreatedAt = DateTime.UtcNow;
    }

    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public new TId Id
    {
        get => _id;
        set => _id = value;
    }

    [BsonElement("version")]
    public new int Version { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; }

    [BsonElement("modifiedAt")]
    public DateTime? ModifiedAt { get; set; }
}
```

**Dapper — DapperEntity.cs:**

```csharp
// BEFORE
public abstract class DapperEntity<TId> : AggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    protected DapperEntity() : base(default!)
    {
    }
    protected DapperEntity(TId id) : base(id)
    {
    }
}

// AFTER
public abstract class DapperEntity<TId> : AggregateRoot<TId>
    where TId : IEquatable<TId>
{
    protected DapperEntity() : base(default!)
    {
    }
    protected DapperEntity(TId id) : base(id)
    {
    }
}
```

**Note:** Dapper uses reflection to set `Id` after `INSERT`. Since `Entity<TId>.Id` is now `{ get; }` only (no setter), the reflection sets the backing field directly (compiled field info). This is standard Dapper behavior — it bypasses property setters when needed. **Verify with test** after Phase 2.

---

#### Step 2.9: Update Application layer

**DefaultErrorPolicy.cs** — Update ErrorType switch:

```csharp
// BEFORE (lines 31-39)
var result = error.Type switch
{
    ErrorType.Validation => Result.Invalid(new Error { ... }),
    ErrorType.BusinessRule => Result.Error(error.Message),
    ErrorType.Conflict => Result.Conflict(error.Message),
    ErrorType.NotFound => Result.NotFound(error.Message),
    ErrorType.Unauthorized => Result.Unauthorized(error.Message),
    ErrorType.Technical => Result.Error(error.Message),
    _ => Result.Error(error.Message)
};

return BuildFromResult(result, error, isTechnical: error.Type is ErrorType.Technical);

// AFTER
var result = error.Type switch
{
    ErrorType.Validation or ErrorType.Invariant =>
        Result.Invalid(new DomainError
        {
            Code = error.Code,
            Identifier = error.Identifier,
            Message = error.Message,
            Type = error.Type,
            Severity = error.Severity,
            Metadata = error.Metadata
        }),
    ErrorType.BusinessRule => Result.Error(error.Message),
    _ => Result.Error(error.Message)
};

return BuildFromResult(result, error, isTechnical: false);
```

**Also update line 94:** Remove `ErrorType.Conflict` reference:

```csharp
// BEFORE
var isReplay = error is not null &&
               error.Type is ErrorType.Conflict &&
               (error.Code.Contains("Replay", ...));

// AFTER — Conflict is no longer an ErrorType, so replay detection moves to ResultStatus
var isReplay = error is not null &&
               error.Code is not null &&
               (error.Code.Contains("Replay", StringComparison.OrdinalIgnoreCase)
                || error.Code.Contains("Duplicate", StringComparison.OrdinalIgnoreCase));
```

**FluentValidationResultExtension.cs:**

```csharp
// BEFORE
public static List<Error> AsErrors(this ValidationResult valResult)
{
    var resultErrors = new List<Error>();
    foreach (var valFailure in valResult.Errors)
    {
        resultErrors.Add(new()
        {
            Severity = FromSeverity(valFailure.Severity),
            Message = valFailure.ErrorMessage,
            Code = valFailure.ErrorCode,
            Identifier = valFailure.PropertyName
        });
    }
    return resultErrors;
}

// AFTER
public static List<DomainError> AsErrors(this ValidationResult valResult)
{
    var resultErrors = new List<DomainError>();
    foreach (var valFailure in valResult.Errors)
    {
        resultErrors.Add(new()
        {
            Severity = FromSeverity(valFailure.Severity),
            Message = valFailure.ErrorMessage,
            Code = valFailure.ErrorCode,
            Identifier = valFailure.PropertyName
        });
    }
    return resultErrors;
}
```

**Also update:** `using Dsr.Architecture.Result;` may need to be supplemented with `using Dsr.Architecture.Result.Validation;` if `DomainError` is not in scope.

**ValidationBehavior.cs (line 60):**

```csharp
// BEFORE
return (TResponse)(object)Result.Invalid(errors);
// errors is List<Error>

// AFTER — errors is now List<DomainError>, and Invalid accepts IEnumerable<DomainError>
return (TResponse)(object)Result.Invalid(errors);
// No code change needed — type flows through
```

---

### PHASE 2 — COMPILE CHECK

```bash
dotnet build Dsr.Architecture.sln
```

**Expected issues and resolution:**

1. **Any remaining `Error` type references** → Replace with `DomainError`
2. **Any remaining `ErrorType.Conflict/NotFound/Unauthorized/Technical`** → Replace per context
3. **DomainEvent subclass constructors** → Must pass `OccurredOnUtc`
4. **MongoEntity.Id setter** → Verify BSON serialization works with shadowed property

```bash
# Verify no remaining Error class references (excluding ErrorType, ErrorSeverity, etc.)
grep -rn "\bError\b" src/ --include="*.cs" | grep -v ErrorType | grep -v ErrorSeverity | grep -v ErrorMessages | grep -v ErrorPolicy | grep -v ErrorList | grep -v DomainError | grep -v "Error(" | grep -v "//\|///\|ErrorPolicyDecision"
```

---

### PHASE 3 — Cleanup & Consistency

---

#### Step 3.1: Add CallerArgumentExpression to validation extensions

**Files to modify (all in `src/Dsr.Architecture.Domain/Validation/Extensions/`):**

**Add `using System.Runtime.CompilerServices;`** to each file.

**Pattern for each method — add attribute, keep backward-compatible overload:**

**BasicExtensions.cs:**

```csharp
// BEFORE
public static ValidationCollector Null(this ValidationCollector validation, object? input, string paramName)

// AFTER
public static ValidationCollector Null(
    this ValidationCollector validation,
    object? input,
    [CallerArgumentExpression(nameof(input))] string paramName = "")

// BEFORE
public static ValidationCollector EmptyGuid(this ValidationCollector validation, Guid value, string paramName)

// AFTER
public static ValidationCollector EmptyGuid(
    this ValidationCollector validation,
    Guid value,
    [CallerArgumentExpression(nameof(value))] string paramName = "")
```

**StringExtensions.cs:**

```csharp
// MinLength — paramName is 3rd param after minLength, CallerArgumentExpression works
public static ValidationCollector MinLength(
    this ValidationCollector validation, string input, int minLength,
    [CallerArgumentExpression(nameof(input))] string paramName = "")

// MaxLength
public static ValidationCollector MaxLength(
    this ValidationCollector validation, string input, int maxLength,
    [CallerArgumentExpression(nameof(input))] string paramName = "")

// ExactLength
public static ValidationCollector ExactLength(
    this ValidationCollector validation, string input, int length,
    [CallerArgumentExpression(nameof(input))] string paramName = "")

// Matches
public static ValidationCollector Matches(
    this ValidationCollector validation, string input, string pattern,
    [CallerArgumentExpression(nameof(input))] string paramName = "")

// Email
public static ValidationCollector Email(
    this ValidationCollector validation, string input,
    [CallerArgumentExpression(nameof(input))] string paramName = "")
```

**NumericExtensions.cs:**

```csharp
public static ValidationCollector Negative<T>(
    this ValidationCollector validation, T value,
    [CallerArgumentExpression(nameof(value))] string paramName = "")
    where T : struct, IComparable<T>

public static ValidationCollector GreaterThan<T>(
    this ValidationCollector validation, T value, T min,
    [CallerArgumentExpression(nameof(value))] string paramName = "")
    where T : struct, IComparable<T>

public static ValidationCollector Between<T>(
    this ValidationCollector validation, T value, T min, T max,
    [CallerArgumentExpression(nameof(value))] string paramName = "")
    where T : IComparable<T>
```

**DateTimeExtensions.cs** — Update signatures AND add TimeProvider overloads:

```csharp
using System.Runtime.CompilerServices;

namespace Dsr.Architecture.Result.Validation.Extensions;

public static class ValidationCollectorDateTimeExtensions
{
    public static ValidationCollector DefaultDate(
        this ValidationCollector validation, DateTime value,
        [CallerArgumentExpression(nameof(value))] string paramName = "")
        => validation.AddIf(value == default, paramName,
            $"{paramName} cannot be default date.", "default_date");

    public static ValidationCollector MustBeFuture(
        this ValidationCollector validation, DateTime value, DateTime referenceTime,
        [CallerArgumentExpression(nameof(value))] string paramName = "")
        => validation.AddIf(
            value <= referenceTime,
            paramName,
            $"{paramName} must be in the future.",
            "invalid_future_date",
            ErrorType.Validation,
            ErrorSeverity.Error,
            new Dictionary<string, object?> { { "ActualValue", value } });

    public static ValidationCollector MustBeFuture(
        this ValidationCollector validation, DateTime value, TimeProvider timeProvider,
        [CallerArgumentExpression(nameof(value))] string paramName = "")
        => validation.MustBeFuture(value, timeProvider.GetUtcNow().UtcDateTime, paramName);

    public static ValidationCollector MustBePast(
        this ValidationCollector validation, DateTime value, DateTime referenceTime,
        [CallerArgumentExpression(nameof(value))] string paramName = "")
        => validation.AddIf(
            value >= referenceTime,
            paramName,
            $"{paramName} must be in the past.",
            "invalid_past_date",
            ErrorType.Validation,
            ErrorSeverity.Error,
            new Dictionary<string, object?> { { "ActualValue", value } });

    public static ValidationCollector MustBePast(
        this ValidationCollector validation, DateTime value, TimeProvider timeProvider,
        [CallerArgumentExpression(nameof(value))] string paramName = "")
        => validation.MustBePast(value, timeProvider.GetUtcNow().UtcDateTime, paramName);
}
```

**CollectionsExtensions.cs:**

```csharp
public static ValidationCollector NullOrEmpty<T>(
    this ValidationCollector validation, IEnumerable<T>? collection,
    [CallerArgumentExpression(nameof(collection))] string paramName = "")
```

---

#### Step 3.2: Delete TechnicalExtensions.cs

**DELETE:** `src/Dsr.Architecture.Domain/Validation/Extensions/ValidationCollector.TechnicalExtensions.cs`

`ErrorType.Technical` no longer exists. Technical errors are not domain concerns.

---

#### Step 3.3: Delete IDomainService

**DELETE:** `src/Dsr.Architecture.Domain/Services/IDomainServices.cs`

Empty marker interface. `IDomainPolicy<TInput, TResult>` remains.

**Verify no references:**

```bash
grep -rn "IDomainService" src/ --include="*.cs"
# Expected: only the file being deleted
```

---

#### Step 3.4: Reduce ResultStatus; remove HTTP factory methods

**ResultStatus.cs** — Full rewrite (FINAL):

```csharp
namespace Dsr.Architecture.Result;

/// <summary>
/// Represents the outcome status of an operation.
/// </summary>
public enum ResultStatus
{
    Ok,
    Error,
    Invalid,
    NotFound,
    Conflict,
    CriticalError
}
```

**Removed:** `Created`, `Forbidden`, `Unauthorized`, `NoContent`, `Unavailable`

**Result.cs (generic)** — Remove factory methods:

Delete these methods entirely from `Result<T>`:

- `Created(T value)` (line 94)
- `Created(T value, string location)` (line 104)
- `Forbidden()` (line 170)
- `Forbidden(params string[])` (line 178)
- `Unauthorized()` (line 185)
- `Unauthorized(params string[])` (line 193)
- `Unavailable(params string[])` (line 229)
- `NoContent()` (line 236)

**Update `IsSuccess`:**

```csharp
// BEFORE
public bool IsSuccess => Status is ResultStatus.Ok or ResultStatus.NoContent or ResultStatus.Created;

// AFTER
public bool IsSuccess => Status is ResultStatus.Ok;
```

**Remove `Location` property** (only used by `Created`):

```csharp
// DELETE this line
public string Location { get; protected set; } = string.Empty;
```

**Also remove from IResult.cs:**

```csharp
// DELETE
string Location { get; }
```

**Result.Void.cs** — Remove same factory methods:

Delete: `Created`, `Forbidden`, `Unauthorized`, `Unavailable`, `NoContent`

**Update `IsSuccess` if overridden.**

---

#### Step 3.5: Remove JSON attributes from Result types

**Result.cs** — Remove all `[JsonInclude]` and `[JsonIgnore]` attributes. Remove `using System.Text.Json.Serialization;`.

```csharp
// BEFORE
[JsonInclude]
public T? Value { get; init; }
[JsonIgnore]
public Type ValueType => typeof(T);
[JsonInclude]
public ResultStatus Status { get; protected set; } = ResultStatus.Ok;
// ...etc

// AFTER — remove all attributes, keep properties
public T? Value { get; init; }
public Type ValueType => typeof(T);
public ResultStatus Status { get; protected set; } = ResultStatus.Ok;
// ...etc
```

**PagedInfo.cs** — Remove `[JsonInclude]` and `using`:

```csharp
// BEFORE
using System.Text.Json.Serialization;

namespace Dsr.Architecture.Result;

public class PagedInfo(long pageNumber, long pageSize, long totalPages, long totalRecords)
{
    [JsonInclude]
    public long PageNumber { get; private set; } = pageNumber;
    [JsonInclude]
    public long PageSize { get; private set; } = pageSize;
    ...

// AFTER
namespace Dsr.Architecture.Result;

public class PagedInfo(long pageNumber, long pageSize, long totalPages, long totalRecords)
{
    public long PageNumber { get; private set; } = pageNumber;
    public long PageSize { get; private set; } = pageSize;
    ...
```

**PagedResult.cs** — Remove `[JsonInclude]` and `using`:

```csharp
// BEFORE
using System.Text.Json.Serialization;
...
[JsonInclude]
public PagedInfo PagedInfo { get; init; } = pagedInfo;

// AFTER
public PagedInfo PagedInfo { get; init; } = pagedInfo;
```

---

#### Step 3.6: Update Application layer for reduced ResultStatus

**LoggingBehavior.cs (line 46):**

```csharp
// BEFORE
if (response is IResult result && !(response.Status is ResultStatus.Ok or ResultStatus.NoContent or ResultStatus.Created))

// AFTER
if (response is IResult result && response.Status is not ResultStatus.Ok)
```

**DefaultErrorPolicy.cs — BuildFromResult (lines 79-101):**

```csharp
// BEFORE
var httpStatus = status switch
{
    ResultStatus.Ok or ResultStatus.Created or ResultStatus.NoContent => (int)HttpStatusCode.OK,
    ResultStatus.Invalid => (int)HttpStatusCode.BadRequest,
    ResultStatus.NotFound => (int)HttpStatusCode.NotFound,
    ResultStatus.Forbidden => (int)HttpStatusCode.Forbidden,
    ResultStatus.Unauthorized => (int)HttpStatusCode.Unauthorized,
    ResultStatus.Conflict => (int)HttpStatusCode.Conflict,
    ResultStatus.Unavailable => (int)HttpStatusCode.ServiceUnavailable,
    ResultStatus.CriticalError => (int)HttpStatusCode.InternalServerError,
    ResultStatus.Error => (int)HttpStatusCode.InternalServerError,
    _ => (int)HttpStatusCode.InternalServerError
};

// AFTER
var httpStatus = status switch
{
    ResultStatus.Ok => (int)HttpStatusCode.OK,
    ResultStatus.Invalid => (int)HttpStatusCode.BadRequest,
    ResultStatus.NotFound => (int)HttpStatusCode.NotFound,
    ResultStatus.Conflict => (int)HttpStatusCode.Conflict,
    ResultStatus.CriticalError => (int)HttpStatusCode.InternalServerError,
    ResultStatus.Error => (int)HttpStatusCode.InternalServerError,
    _ => (int)HttpStatusCode.InternalServerError
};
```

```csharp
// BEFORE (line 98)
var shouldRetry = status is ResultStatus.Unavailable && !isReplay;

// AFTER
var shouldRetry = false; // Unavailable removed — retry is an infrastructure concern

// BEFORE (line 100-101)
var logAsError = status is ResultStatus.Error or ResultStatus.CriticalError;
var logAsWarning = !logAsError && status is not ResultStatus.Ok and not ResultStatus.Created and not ResultStatus.NoContent;

// AFTER
var logAsError = status is ResultStatus.Error or ResultStatus.CriticalError;
var logAsWarning = !logAsError && status is not ResultStatus.Ok;
```

**DefaultErrorPolicy.cs — HandleException:**

```csharp
// BEFORE
var result = Result.Unavailable("The operation timed out. Please retry.");

// AFTER
var result = Result.Error("The operation timed out. Please retry.");

// And update the return:
return new ErrorPolicyDecision(
    result,
    (int)HttpStatusCode.ServiceUnavailable, // HTTP code stays — it's Application layer
    ...);
```

**IUseCaseMetrics.cs** — No change needed. `ResultStatus` is still a valid enum, just with fewer values.

**MetricsBehavior.cs** — No change needed. Uses `response.Status` which is still `ResultStatus`.

---

### PHASE 3 — COMPILE CHECK

```bash
dotnet build Dsr.Architecture.sln
```

---

## 3. Final Code Artifacts

### Entity<TId> (FINAL)

```csharp
namespace Dsr.Architecture.Domain.Entities;

public abstract class Entity<TId> : IEntity<TId>, IEquatable<Entity<TId>>
    where TId : IEquatable<TId>
{
    protected Entity(TId id)
    {
        ArgumentNullException.ThrowIfNull(id);
        Id = id;
    }

    public TId Id { get; }

    public override bool Equals(object? obj)
    {
        if (obj is not Entity<TId> other) return false;
        if (ReferenceEquals(this, other)) return true;
        if (GetType() != other.GetType()) return false;
        if (EqualityComparer<TId>.Default.Equals(Id, default!))
            return false;
        return Id.Equals(other.Id);
    }

    public bool Equals(Entity<TId>? other) => Equals((object?)other);
    public override int GetHashCode() => HashCode.Combine(GetType(), Id);
    public static bool operator ==(Entity<TId>? left, Entity<TId>? right) => Equals(left, right);
    public static bool operator !=(Entity<TId>? left, Entity<TId>? right) => !Equals(left, right);
}
```

### IEntity<TId> (FINAL)

```csharp
namespace Dsr.Architecture.Domain.Entities;

public interface IEntity<TId>
    where TId : IEquatable<TId>
{
    TId Id { get; }
}
```

### AggregateRoot<TId> (FINAL)

```csharp
using Dsr.Architecture.Domain.Entities;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Result.Validation;

namespace Dsr.Architecture.Domain.Aggregates;

public abstract class AggregateRoot<TId>(TId id) : Entity<TId>(id), IAggregateRoot<TId>, IHasDomainEvents
    where TId : IEquatable<TId>
{
    private readonly List<IDomainEvent> _domainEvents = [];

    public int Version { get; protected set; }
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();
    protected ValidationCollector Validator { get; } = new();

    public Result.Result Validate() => Validator.ToResult();

    protected void RaiseDomainEvent(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        _domainEvents.Add(domainEvent);
    }

    public void ClearDomainEvents() => _domainEvents.Clear();
    protected void IncrementVersion() => Version++;
}
```

### IAggregateRoot<TId> (FINAL)

```csharp
using Dsr.Architecture.Domain.Entities;
using Dsr.Architecture.Domain.Events;

namespace Dsr.Architecture.Domain.Aggregates;

public interface IAggregateRoot<TId> : IEntity<TId>
    where TId : IEquatable<TId>
{
    int Version { get; }
    IReadOnlyCollection<IDomainEvent> DomainEvents { get; }
}
```

### IHasDomainEvents (NEW)

```csharp
namespace Dsr.Architecture.Domain.Events;

public interface IHasDomainEvents
{
    IReadOnlyCollection<IDomainEvent> DomainEvents { get; }
    void ClearDomainEvents();
}
```

### DomainEvent (FINAL)

```csharp
namespace Dsr.Architecture.Domain.Events;

public abstract record DomainEvent(
    EventMetadata Metadata,
    DateTime OccurredOnUtc,
    Guid? EventId = null) : IDomainEvent
{
    public Guid EventId { get; } = EventId ?? Guid.NewGuid();
    public DateTime OccurredOnUtc { get; } = OccurredOnUtc;
    public virtual string EventType => GetType().Name;
    public virtual int Version => 1;
    public EventMetadata Metadata { get; } = Metadata
        ?? throw new ArgumentNullException(nameof(Metadata));
}
```

### ErrorType (FINAL)

```csharp
namespace Dsr.Architecture.Result.Validation;

public enum ErrorType
{
    Validation = 1,
    BusinessRule = 2,
    Invariant = 3
}
```

### ValidationCollector.ToResult() (FINAL)

```csharp
public Result.Result ToResult()
{
    if (!HasErrors)
        return Result.Result.Success();

    return Result.Result.Invalid(_errors);
}
```

### ResultStatus (FINAL)

```csharp
namespace Dsr.Architecture.Result;

public enum ResultStatus
{
    Ok,
    Error,
    Invalid,
    NotFound,
    Conflict,
    CriticalError
}
```

---

## 4. Persistence Adjustments Summary

### EF Core

| File                       | Change                                                 |
| -------------------------- | ------------------------------------------------------ |
| `EntityIdAccessorCache.cs` | No change — `IEntity<>` reflection still works         |
| `EFRepository.cs`          | Remove `IComparable<TId>` from constraint              |
| `ReadEFRepository.cs`      | Remove `IComparable<TId>` from constraint              |
| `WriteEFRepository.cs`     | Remove `IComparable<TId>` from constraint              |
| All CompiledQuery files    | Remove `IComparable<TId>` from constraints (13+ sites) |
| All Evaluator files        | Remove `IComparable<TId>` from constraints             |
| `EntityComparer.cs`        | Remove `IComparable<TId>` from constraints             |

### MongoDB

| File                      | Change                                                        |
| ------------------------- | ------------------------------------------------------------- |
| `IMongoEntity.cs`         | Remove `IComparable<TId>`                                     |
| `MongoEntity.cs`          | Remove `IComparable<TId>`, shadow `Id` with own backing field |
| `MongoReadRepository.cs`  | Remove `IComparable<TId>`                                     |
| `MongoWriteRepository.cs` | Remove `IComparable<TId>`                                     |
| All Specification files   | Remove `IComparable<TId>`                                     |

### Dapper

| File                               | Change                              |
| ---------------------------------- | ----------------------------------- |
| `DapperEntity.cs`                  | Remove `IComparable<TId>`           |
| `DapperRepository.cs`              | Remove `IComparable<TId>`           |
| `DapperReadRepository.cs`          | Remove `IComparable<TId>`           |
| `DapperWriteRepository.cs`         | Remove `IComparable<TId>`           |
| `DapperAnalyticsBuilder.cs`        | Remove `IComparable<TId>`           |
| `IDapperSpecificationEvaluator.cs` | Remove `IComparable<TId>` (5 sites) |
| `DapperSpecificationEvaluator.cs`  | Remove `IComparable<TId>`           |

---

## 5. Result Package Changes Summary

| File              | Change                                                                                               |
| ----------------- | ---------------------------------------------------------------------------------------------------- |
| `Error.cs`        | **DELETE**                                                                                           |
| `ErrorList.cs`    | No change                                                                                            |
| `IResult.cs`      | `Error` → `DomainError`; add `using`; remove `Location`                                              |
| `Result.cs`       | Remove `[JsonInclude/JsonIgnore]`; `Error` → `DomainError`; remove HTTP factories; remove `Location` |
| `Result.Void.cs`  | Same as Result.cs                                                                                    |
| `ResultStatus.cs` | Remove `Created, Forbidden, Unauthorized, NoContent, Unavailable`                                    |
| `PagedInfo.cs`    | Remove `[JsonInclude]` and `using`                                                                   |
| `PagedResult.cs`  | Remove `[JsonInclude]` and `using`                                                                   |

---

## 6. Validation Scripts

### Detect public setters in Domain

```bash
#!/bin/bash
# detect-public-setters.sh
echo "=== Public setters in Domain ==="
grep -rn "{ get; set; }" src/Dsr.Architecture.Domain/ --include="*.cs" \
  | grep -v "// " | grep -v "/// "
echo ""
echo "Expected: 0 results after refactoring"
```

### Detect DateTime.UtcNow in Domain

```bash
#!/bin/bash
# detect-datetime-utcnow.sh
echo "=== DateTime.UtcNow in Domain ==="
grep -rn "DateTime\.UtcNow" src/Dsr.Architecture.Domain/ --include="*.cs" \
  | grep -v "// " | grep -v "/// "
echo ""
echo "Expected: 0 results after refactoring"
```

### Detect remaining IComparable<TId>

```bash
#!/bin/bash
# detect-icomparable.sh
echo "=== IComparable<TId> constraints ==="
grep -rn "IComparable<TId>" src/ --include="*.cs"
echo ""
echo "Expected: 0 results after refactoring"
```

### Detect remaining Error class usage

```bash
#!/bin/bash
# detect-error-class.sh
echo "=== Error class references (not DomainError) ==="
grep -rn "\bError\b" src/ --include="*.cs" \
  | grep -v "DomainError" | grep -v "ErrorType" | grep -v "ErrorSeverity" \
  | grep -v "ErrorMessages" | grep -v "ErrorList" | grep -v "ErrorPolicy" \
  | grep -v "ErrorPolicyDecision" | grep -v "//" | grep -v "///" \
  | grep -v "Error(" | grep -v "LogError" | grep -v "LogAsError" \
  | grep -v "resultErrors" | grep -v "errorMessage" | grep -v "AsErrors"
echo ""
echo "Review manually — some may be legitimate (e.g., Result.Error factory method)"
```

---

## 7. Integration Notes

### Order of Execution

1. **Phase 1 first** — each step is independently safe. Build after all 5 steps.
2. **Phase 2 as a single commit** — Steps 2.1-2.9 must go together. The intermediate states between steps may not compile. Execute all, then build.
3. **Phase 3 each step independently** — each is a separate compilable commit.

### Common Failure Points

| Risk                                         | Symptom                                                          | Resolution                                                             |
| -------------------------------------------- | ---------------------------------------------------------------- | ---------------------------------------------------------------------- |
| Test calls `AddDomainEvent`                  | CS0122: inaccessible due to protection level                     | Replace with `RaiseDomainEvent`                                        |
| Test sets `entity.Id = ...`                  | CS0200: property cannot be assigned                              | Construct with Id in constructor                                       |
| DomainEvent subclass missing `OccurredOnUtc` | CS7036: no argument given that corresponds to required parameter | Add `OccurredOnUtc` to record constructor                              |
| `Error` type not found                       | CS0246: type or namespace could not be found                     | Replace with `DomainError`                                             |
| `Result.Forbidden()` not found               | CS0117: does not contain a definition                            | Replace with `Result.Error("Forbidden")`                               |
| `Result.Created()` not found                 | CS0117: does not contain a definition                            | Replace with `Result.Success(value)`                                   |
| `MongoEntity.Id` setter fails                | Runtime: property has no setter                                  | Verify `new TId Id { get; set; }` shadow                               |
| `DapperEntity` default constructor throws    | `ArgumentNullException` for value type `default!`                | Value types: `default!` is non-null. Ref types: verify reflection path |

### How to Verify Correctness After Each Phase

**Phase 1:**

```bash
dotnet build Dsr.Architecture.sln                    # Must pass
grep -rn "public.*set;" src/Dsr.Architecture.Domain/Entities/ --include="*.cs"  # Must be empty
grep -rn "public void AddDomainEvent" src/           # Must be empty
grep -rn "IComparable<TId>" src/ --include="*.cs"    # Must be empty
```

**Phase 2:**

```bash
dotnet build Dsr.Architecture.sln                    # Must pass
grep -rn "class Entity[^<]" src/Dsr.Architecture.Domain/ --include="*.cs"  # Must be empty (no non-generic Entity)
grep -rn "interface IEntity[^<]" src/Dsr.Architecture.Domain/ --include="*.cs"  # Must be empty
grep -rn "class Error " src/ --include="*.cs"        # Must be empty
grep -rn "DateTime\.UtcNow" src/Dsr.Architecture.Domain/ --include="*.cs" | grep -v "//"  # Must be empty
```

**Phase 3:**

```bash
dotnet build Dsr.Architecture.sln                    # Must pass
grep -rn "ResultStatus\.Created\|ResultStatus\.Forbidden\|ResultStatus\.Unauthorized\|ResultStatus\.NoContent\|ResultStatus\.Unavailable" src/ --include="*.cs"  # Must be empty
grep -rn "JsonInclude\|JsonIgnore" src/Dsr.Architecture.Result/ --include="*.cs"  # Must be empty
grep -rn "IDomainService" src/ --include="*.cs"      # Must be empty
```

---

## 8. Files Deleted (Complete List)

| File                                                                                           | Phase   |
| ---------------------------------------------------------------------------------------------- | ------- |
| `src/Dsr.Architecture.Result/Result/Error.cs`                                                  | Phase 2 |
| `src/Dsr.Architecture.Domain/Validation/Extensions/ValidationCollector.TechnicalExtensions.cs` | Phase 3 |
| `src/Dsr.Architecture.Domain/Services/IDomainServices.cs`                                      | Phase 3 |

## 9. Files Created (Complete List)

| File                                                     | Phase   |
| -------------------------------------------------------- | ------- |
| `src/Dsr.Architecture.Domain/Events/IHasDomainEvents.cs` | Phase 1 |
| `src/Dsr.Architecture.Domain/Auditing/IAuditable.cs`     | Phase 2 |
| `src/Dsr.Architecture.Domain/Auditing/ISoftDeletable.cs` | Phase 2 |

---

_End of Execution Plan_
