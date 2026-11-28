# Domain V2 Refactoring Plan

**Date:** 2026-04-15
**Author:** Principal Architect (Claude, Framework Guardian mode)
**Input:** `docs/Refactors/Domain/ReviewReport.md` (16 findings, 6 DDD violations, 6 evolution risks)
**Scope:** `Dsr.Architecture.Domain`, `Dsr.Architecture.Result` (adjustments only), downstream persistence providers (coordinated)

---

## 1. Root Cause Analysis

The 16 audit findings, 10 architectural smells, and 6 DDD violations trace back to **three systemic root causes**:

### RC-1: The Domain was designed as a persistence framework, not a domain model

The `Entity` base class carries `Id`, `Enable`, `CreateDate`, `ModifyDate` with public setters — these are database row concerns. The type hierarchy (`Entity → Entity<TId> → AggregateRoot<TId>`) models "a thing we persist" rather than "a thing that enforces business rules." The non-generic `Entity` with `object? Id` exists solely to support untyped persistence operations.

**Evidence:** Every entity property has a public setter. There are zero behavioral methods on `Entity`. The `Enable` flag is a soft-delete concern. `CreateDate`/`ModifyDate` are audit columns. The TODO in `IEntity.cs:3` acknowledges this.

**This single root cause produces:** F-01, F-03, F-07, F-13, S-01, S-02, S-03, V-01, V-04, V-05, R-01, R-02.

### RC-2: The Result package conflates domain outcomes with HTTP responses

`ResultStatus` contains 11 values, 7 of which are HTTP status codes (`Created`, `Forbidden`, `Unauthorized`, `NotFound`, `NoContent`, `Conflict`, `Unavailable`). `ErrorType` in the Domain layer mirrors this with `NotFound`, `Unauthorized`, `Conflict`, `Technical`. The `Error : DomainError` empty subclass exists only to bridge these two worlds.

**Evidence:** `ResultStatus.Forbidden`, `[JsonInclude]` on `Result<T>`, `PagedInfo` with `System.Text.Json.Serialization`, `ErrorType.Unauthorized`.

**This single root cause produces:** F-02, F-10, F-11, S-05, S-06, S-09, V-03, R-03, R-04.

### RC-3: Aggregate boundaries are advisory, not enforced

`AddDomainEvent` is public. `ClearDomainEvents()` is on the interface. `Validator` is public. Validation is opt-in via `Validate()` after mutation. Nothing in the type system prevents external code from bypassing the aggregate root.

**Evidence:** `public void AddDomainEvent(...)`, `public ValidationCollector Validator { get; }`, `void ClearDomainEvents()` on `IAggregateRoot<TId>`, no constructor validation.

**This single root cause produces:** F-04, F-05, F-06, F-08, S-08, V-02, V-05, V-06, R-05.

---

## 2. Target Architecture (V2)

### 2.1 Directory Structure

```
src/Dsr.Architecture.Domain/
├── Aggregates/
│   ├── AggregateRoot.cs          # Single generic class
│   └── IAggregateRoot.cs         # Domain-facing interface (no ClearDomainEvents)
├── Entities/
│   ├── Entity.cs                 # Single generic class (no non-generic base)
│   └── IEntity.cs                # Single generic interface (Id only)
├── Auditing/
│   ├── IAuditable.cs             # Opt-in: CreatedAt, ModifiedAt
│   └── ISoftDeletable.cs         # Opt-in: IsDeleted, DeletedAt
├── Events/
│   ├── DomainEvent.cs            # Record, constructor params for determinism
│   ├── EventMetadata.cs          # Unchanged (already correct)
│   ├── IDomainEvent.cs           # Unchanged
│   ├── IDomainEventDispatcher.cs # Unchanged
│   ├── IEventContextAccessor.cs  # Unchanged
│   └── IHasDomainEvents.cs       # Infrastructure-facing interface
├── Exceptions/
│   └── DomainException.cs        # Unchanged
├── Services/
│   └── IDomainPolicy.cs          # Unchanged (IDomainService removed)
├── Validation/
│   ├── ValidationCollector.cs    # Uses DomainError directly in ToResult()
│   ├── Guard.cs                  # Unchanged
│   ├── DomainError.cs            # Unchanged
│   ├── ErrorType.cs              # Reduced to domain-only values
│   ├── ErrorSeverity.cs          # Unchanged
│   └── Extensions/
│       ├── ValidationCollector.BasicExtensions.cs
│       ├── ValidationCollector.StringExtensions.cs
│       ├── ValidationCollector.NumericExtensions.cs
│       ├── ValidationCollector.DateTimeExtensions.cs   # TimeProvider param
│       ├── ValidationCollector.CollectionsExtensions.cs
│       └── ValidationCollector.TechnicalExtensions.cs  # Returns ValidationCollector
├── ValueObjects/
│   └── ValueObject.cs            # Unchanged (already correct)
└── Dsr.Architecture.Domain.csproj
```

**Removed:**
- `Common/` directory (empty)
- `Services/IDomainServices.cs` (empty marker interface)
- Non-generic `IEntity`, non-generic `Entity` (merged into generic-only)

**Added:**
- `Auditing/IAuditable.cs` (opt-in concern)
- `Auditing/ISoftDeletable.cs` (opt-in concern)
- `Events/IHasDomainEvents.cs` (infrastructure-facing)

### 2.2 Type Inventory (V2 vs V1)

| V1 Type | V2 Disposition |
|---------|---------------|
| `IEntity` (non-generic) | **REMOVED** — merged into `IEntity<TId>` |
| `IEntity<TId>` | **REDESIGNED** — `TId Id { get; }` only |
| `Entity` (non-generic) | **REMOVED** — merged into `Entity<TId>` |
| `Entity<TId>` | **REDESIGNED** — immutable Id, no audit fields |
| `IAggregateRoot<TId>` | **REDESIGNED** — no `ClearDomainEvents`, inherits `IEntity<TId>` directly |
| `AggregateRoot<TId>` | **REDESIGNED** — protected AddDomainEvent/Validator |
| `IHasDomainEvents` | **NEW** — infrastructure-facing event clearing |
| `IAuditable` | **NEW** — opt-in audit timestamps |
| `ISoftDeletable` | **NEW** — opt-in soft-delete |
| `IDomainService` | **REMOVED** — empty marker |
| `IDomainPolicy<T,R>` | **KEPT** — unchanged |
| `DomainEvent` | **ADJUSTED** — explicit constructor params |
| `EventMetadata` | **KEPT** — unchanged |
| `IDomainEvent` | **KEPT** — unchanged |
| `IDomainEventDispatcher` | **KEPT** — unchanged |
| `IEventContextAccessor` | **KEPT** — unchanged |
| `DomainException` | **KEPT** — unchanged |
| `ValueObject` | **KEPT** — unchanged |
| `ValidationCollector` | **ADJUSTED** — uses DomainError directly |
| `DomainError` | **KEPT** — unchanged |
| `ErrorType` | **REDUCED** — domain-only values |
| `ErrorSeverity` | **KEPT** — unchanged |
| `Guard` | **KEPT** — unchanged |
| Extensions (6 files) | **ADJUSTED** — CallerArgumentExpression, Technical returns self |

**Result package (adjustments only — not moving):**

| Type | Disposition |
|------|------------|
| `ResultStatus` | **REDUCED** — remove HTTP-specific values |
| `Result<T>` | **ADJUSTED** — remove `[JsonInclude]`/`[JsonIgnore]`, use `DomainError` |
| `Result` | **ADJUSTED** — same |
| `IResult` | **ADJUSTED** — `IEnumerable<DomainError>` instead of `IEnumerable<Error>` |
| `Error` | **REMOVED** — empty subclass |
| `ErrorList` | **KEPT** — unchanged |
| `PagedInfo` | **KEPT for now** — will move later |
| `PagedResult<T>` | **KEPT for now** — will move later |

---

## 3. Design Principles (Non-Negotiable)

These rules govern every line of Domain V2. They are not guidelines — they are constraints.

1. **No public setters on Entity or AggregateRoot properties.** State is mutated through behavioral methods that enforce invariants.

2. **Identity is immutable and non-nullable.** `TId Id { get; }` — set once at construction, never changed.

3. **Only the aggregate raises its own events.** `AddDomainEvent` is `protected`. No external event injection.

4. **Validation is internal to the aggregate.** `ValidationCollector` is `protected`. External code sees only the `Result` from `Validate()`.

5. **Audit and soft-delete are opt-in.** `IAuditable` and `ISoftDeletable` are separate interfaces, not baked into the entity base.

6. **The Domain layer has zero knowledge of HTTP, JSON, or pagination.** `ErrorType` contains only domain concepts. No serialization attributes.

7. **Time is explicit.** No `DateTime.UtcNow` in domain code. All time-dependent logic accepts a `DateTime` parameter or uses `TimeProvider`.

8. **The `TId` constraint is `IEquatable<TId>` only.** No `IComparable<TId>` — identity ordering is not a domain concern.

9. **Single inheritance depth for entities.** No non-generic `Entity` base. The chain is `ConcreteAggregate → AggregateRoot<TId> → Entity<TId>` (two levels, not three).

10. **Infrastructure operations are on separate interfaces.** `ClearDomainEvents()` lives on `IHasDomainEvents`, not on `IAggregateRoot<TId>`.

---

## 4. Refactoring Plan

### Phase 1 — Access Control and Constraints (Low Risk / High Impact)

These changes fix the critical DDD violations without altering the type hierarchy. They tighten access modifiers and remove unnecessary constraints. No files outside `Dsr.Architecture.Domain` need to change.

#### Step 1.1: Make AddDomainEvent protected

**What:** Change `public void AddDomainEvent(...)` to `protected void AddDomainEvent(...)` in `AggregateRoot.cs:63`.

**Why:** Fixes F-04 and V-06. Only the aggregate itself should raise events. This is the single highest-leverage one-line fix in the entire plan.

**Impact:** Any code outside an aggregate that calls `aggregate.AddDomainEvent(...)` will fail to compile. Since there are zero production consumers and grep confirms no persistence layer calls this method, the blast radius is zero.

**Risk:** None. This is a strictness increase with no downstream callers.

#### Step 1.2: Make Validator protected

**What:** Change `public ValidationCollector Validator { get; private set; } = new();` to `protected ValidationCollector Validator { get; } = new();` in `AggregateRoot.cs:45`. Also remove the `private set` — the instance never needs replacement.

**Why:** Fixes F-08. Validation rules are an internal concern of the aggregate.

**Impact:** External code that reads `aggregate.Validator.Errors` or chains `aggregate.Validator.Against.Null(...)` will fail to compile. The correct external API is `aggregate.Validate()`.

**Risk:** None. Same reasoning as 1.1.

#### Step 1.3: Make Entity property setters protected

**What:** In `Entity.cs`, change all property setters from `public` to `protected`:

```csharp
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
```

Do the same for `Entity<TId>.Id`:

```csharp
// BEFORE
public new TId? Id { get; set; }   → get => (TId?)base.Id; set => base.Id = value;

// AFTER
public new TId? Id { get; protected set; }   → get => (TId?)base.Id; protected set => base.Id = value;
```

**Why:** Fixes F-01 (Critical) and V-01. This is the interim fix before Phase 2 removes the non-generic base entirely. Making setters `protected` allows subclasses (aggregates) to set state while preventing external mutation.

**Impact on interfaces:** `IEntity` and `IEntity<TId>` must also change their setters. Since interfaces cannot have `protected set`, the property signatures change to `{ get; }` on the interface, with `protected set` on the implementation. This is a **breaking interface change** — but with zero production consumers, it's free.

**Risk:** Low. Persistence providers that write to `Id`, `CreateDate`, etc., will need adjustment. Grep shows MongoDB's `MongoWriteRepository` sets `CreatedAt`/`ModifiedAt` on `IMongoEntity<TId>` (not on `IEntity`), and Dapper uses reflection on `Id`. EF Core uses the `Id` property via `EntityIdAccessorCache` reflection. These will be addressed in Phase 2 when we remove the non-generic base.

**Interim approach:** For this step, update `IEntity`/`IEntity<TId>` to `{ get; }` (read-only interface), keep `protected set` on the class. Persistence providers can still set via the concrete type.

#### Step 1.4: Remove ClearDomainEvents from IAggregateRoot interface

**What:** Remove `void ClearDomainEvents();` from `IAggregateRoot<TId>`. Keep the method on `AggregateRoot<TId>` as `public` (persistence needs it via the concrete type). Create `IHasDomainEvents` for infrastructure use.

**New file: `Events/IHasDomainEvents.cs`**

```csharp
namespace Dsr.Architecture.Domain.Events;

public interface IHasDomainEvents
{
    IReadOnlyCollection<IDomainEvent> DomainEvents { get; }
    void ClearDomainEvents();
}
```

Make `AggregateRoot<TId>` implement `IHasDomainEvents`.

**Why:** Fixes F-05 and V-06. Application-layer code working with `IAggregateRoot<TId>` cannot accidentally clear events. Persistence code that needs to clear events casts to `IHasDomainEvents` or works with the concrete `AggregateRoot<TId>`.

**Impact:** Any code calling `ClearDomainEvents()` via the `IAggregateRoot<TId>` interface will fail to compile. Grep shows no persistence layer calls this via the interface — they all use the concrete type.

**Risk:** Low.

#### Step 1.5: Remove IComparable<TId> constraint

**What:** Change `where TId : IEquatable<TId>, IComparable<TId>` to `where TId : IEquatable<TId>` in:
- `Entity<TId>` (Entity.cs:65)
- `AggregateRoot<TId>` (AggregateRoot.cs:17)

**Why:** Fixes F-12. Identity ordering is not a domain concept. `Guid` has no meaningful ordering.

**Impact:** This is a constraint **relaxation** — existing code compiles without changes. No downstream breakage.

**Downstream:** Persistence providers and specifications all use `where TId : IEquatable<TId>, IComparable<TId>`. These constraints must also be relaxed to match. This is mechanical: search-and-replace across 48+ constraint declarations. No logic changes.

**Risk:** Low. Constraint relaxation is always backward-compatible for callers.

---

### Phase 2 — Structural Redesign (Medium Risk / High Impact)

These changes reshape the type hierarchy. They must be executed as a single coordinated change across Domain, Result, and all persistence providers.

#### Step 2.1: Eliminate the non-generic Entity and IEntity

**What:**
- Delete the non-generic `IEntity` interface entirely.
- Delete the non-generic `Entity` class entirely.
- `IEntity<TId>` becomes the sole entity interface, inheriting from nothing.
- `Entity<TId>` becomes the sole entity class, inheriting from nothing (except `object`).

**Why:** Fixes S-03 (dual identity) and eliminates the `object? Id` / `new TId? Id` shadowing pattern. This is the prerequisite for making Id non-nullable.

**Impact on persistence:** The `IAggregateRoot<TId>` interface currently extends `IEntity<TId>` which extends `IEntity`. After this change, `IAggregateRoot<TId>` extends `IEntity<TId>` directly (which no longer has a parent). All downstream constraints use `IAggregateRoot<TId>` — they don't reference `IEntity` directly (grep confirms this). The only exception is EF Core's `EntityIdAccessorCache.cs` which uses `typeof(IEntity<>)` reflection — this needs a targeted fix to search for `IEntity<TId>` instead of `IEntity<>`.

**Risk:** Medium. Requires coordinated changes. No logic changes, but many files touched.

#### Step 2.2: Make Id non-nullable and immutable

**What:** Change `IEntity<TId>` from `TId? Id { get; set; }` to `TId Id { get; }`:

```csharp
public interface IEntity<TId>
    where TId : IEquatable<TId>
{
    TId Id { get; }
}
```

`Entity<TId>` constructor takes a required `TId id`:

```csharp
public abstract class Entity<TId>(TId id) : IEntity<TId>
    where TId : IEquatable<TId>
{
    public TId Id { get; } = id;
    // ... equality ...
}
```

**Why:** Fixes F-07 and V-01. An entity without an identity is not an entity. Persistence providers that need database-generated IDs use `default(TId)` (e.g., `Guid.Empty`, `0`) as a sentinel — never `null`.

**Impact:** All code that sets `entity.Id = ...` after construction will fail to compile. Persistence providers that set Id after insert (Dapper via reflection on `Id` property) need to use a different mechanism (EF Core handles this via change tracker, MongoDB sets before insert, Dapper uses reflection which bypasses the property setter).

**Risk:** Medium. Dapper's `DapperWriteRepository.cs:60` uses reflection to set `Id` after insert. This reflection path bypasses compile-time checks and will continue to work against the backing field. Document this as a known accommodation.

#### Step 2.3: Extract audit and soft-delete into opt-in interfaces

**What:** Create two new interfaces:

```csharp
// Auditing/IAuditable.cs
namespace Dsr.Architecture.Domain.Auditing;

public interface IAuditable
{
    DateTime CreatedAt { get; }
    DateTime? ModifiedAt { get; }
}
```

```csharp
// Auditing/ISoftDeletable.cs
namespace Dsr.Architecture.Domain.Auditing;

public interface ISoftDeletable
{
    bool IsDeleted { get; }
    DateTime? DeletedAt { get; }
}
```

Remove `Enable`, `CreateDate`, `ModifyDate` from `Entity<TId>`. Consumer aggregates that need audit opt in by implementing `IAuditable`. Persistence providers check `is IAuditable` to apply timestamps.

**Naming changes:** `Enable` → `IsDeleted` (inverted semantics, clearer domain language). `CreateDate` → `CreatedAt` (consistent with .NET conventions). `ModifyDate` → `ModifiedAt`.

**Why:** Fixes F-03, S-02, V-04. Audit and soft-delete are infrastructure concerns, not domain identity concerns.

**Impact on MongoDB:** `IMongoEntity<TId>` already defines its own `CreatedAt`/`ModifiedAt`. After this change, `IMongoEntity<TId>` can implement `IAuditable`, and MongoDB persistence code works unchanged. The parallel audit system disappears.

**Impact on Dapper:** `SqlStatementBuilder.cs:141` explicitly filters `.Where(p => p.Name != "CreateDate")`. This filter becomes unnecessary — `Entity<TId>` no longer has `CreateDate`. Dapper's SQL generation should be updated to filter on `IAuditable`/`ISoftDeletable` presence instead.

**Impact on EF Core:** EF Core uses shadow properties or `IEntityTypeConfiguration` for audit columns. No impact on the repository layer. The `EntityIdAccessorCache` only cares about `Id`.

**Risk:** Medium. Requires coordination across persistence providers, but changes are straightforward and mechanical.

#### Step 2.4: Integrate TimeProvider

**What:**
- Remove `DateTime.UtcNow` from `Entity<TId>` constructor. If consumers need `CreatedAt` (via `IAuditable`), they pass a `DateTime` from the aggregate's construction context.
- `DomainEvent` constructor takes an explicit `DateTime occurredOnUtc` parameter.
- `MustBeFuture`/`MustBePast` extensions take a `DateTime referenceTime` parameter (overload with `TimeProvider` that calls `GetUtcNow()`).

**Why:** Fixes F-06 and F-16. Makes all domain logic deterministic and testable.

**Changes to DomainEvent:**

```csharp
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

**Changes to DateTimeExtensions:**

```csharp
public static ValidationCollector MustBeFuture(
    this ValidationCollector validation,
    DateTime value,
    DateTime referenceTime,    // explicit reference
    [CallerArgumentExpression(nameof(value))] string paramName = "")
    => validation.AddIf(
        value <= referenceTime,
        paramName,
        $"{paramName} must be in the future.",
        "invalid_future_date");

// Convenience overload for production code with TimeProvider
public static ValidationCollector MustBeFuture(
    this ValidationCollector validation,
    DateTime value,
    TimeProvider timeProvider,
    [CallerArgumentExpression(nameof(value))] string paramName = "")
    => validation.MustBeFuture(value, timeProvider.GetUtcNow().UtcDateTime, paramName);
```

**Risk:** Low-Medium. `DomainEvent` is a record with `init` properties — this change requires all event construction sites to pass `OccurredOnUtc`. Since events are created inside aggregates (which have access to `TimeProvider`), this is natural.

#### Step 2.5: Clean up ErrorType

**What:** Reduce `ErrorType` to domain-only values:

```csharp
public enum ErrorType
{
    Validation = 1,
    BusinessRule = 2,
    Invariant = 3
}
```

Remove `Conflict`, `NotFound`, `Unauthorized`, `Technical`. These become Application-layer concerns handled by `DefaultErrorPolicy.cs` mapping.

**Why:** Fixes F-11 and S-05. The domain does not know about HTTP 404 or 401.

**Impact on Result package:** `ResultStatus` retains its full set (constraint: do not move Result yet). The mapping from `ErrorType` → `ResultStatus` in `DefaultErrorPolicy.cs` simplifies: `Validation`/`Invariant` → `Invalid`, `BusinessRule` → `Error`. The remaining `ResultStatus` values (`NotFound`, `Forbidden`, etc.) are set by Application-layer logic, not Domain validation.

**Impact on ValidationCollector.TechnicalExtensions:** The `Technical` extension currently uses `ErrorType.Technical`. This extension is removed — technical errors are not domain errors. If needed, the Application layer can add technical errors to Results directly.

**Risk:** Low. The `DefaultErrorPolicy.cs` switch statement needs updating, but the mapping is straightforward.

#### Step 2.6: Eliminate Error : DomainError

**What:** Delete `Dsr.Architecture.Result/Result/Error.cs`. Change `IResult.Errors` from `IEnumerable<Error>` to `IEnumerable<DomainError>`. Update `Result<T>.Errors` to `IEnumerable<DomainError>`. Remove the mapping in `ValidationCollector.ToResult()`.

**Why:** Fixes F-10 and S-06. `Error` adds nothing to `DomainError`. The mapping is pure accidental complexity.

**Impact on ValidationCollector.ToResult():**

```csharp
// BEFORE — allocates new Error objects for no reason
public Result.Result ToResult()
{
    if (!HasErrors) return Result.Result.Success();
    var errors = _errors.Select(e => new Error { ... }).ToList();
    return Result.Result.Invalid(errors);
}

// AFTER — uses DomainError directly
public Result.Result ToResult()
{
    if (!HasErrors) return Result.Result.Success();
    return Result.Result.Invalid(_errors);
}
```

**Impact on Application layer:** `FluentValidationResultExtension.cs` creates `Error` objects. Change to create `DomainError` objects. Mechanical rename.

**Risk:** Low. Downstream code that uses `IResult.Errors` gets `DomainError` instead of `Error`. Since `Error : DomainError` with no additions, all property access is identical.

#### Step 2.7: Fix entity equality

**What:** When both IDs are default/sentinel, fall back to reference equality:

```csharp
public override bool Equals(object? obj)
{
    if (obj is not Entity<TId> other) return false;
    if (ReferenceEquals(this, other)) return true;
    if (GetType() != other.GetType()) return false;
    if (EqualityComparer<TId>.Default.Equals(Id, default!))
        return false; // Unsaved entities are never equal by value
    return Id.Equals(other.Id);
}
```

**Why:** Fixes F-13. Two unsaved entities (with default IDs) should not be considered equal.

**Risk:** None. Correctness improvement.

---

### Phase 3 — Cleanup and Consistency (Low Risk / Medium Impact)

These changes polish the API surface. Each is independent and can be applied individually.

#### Step 3.1: Add CallerArgumentExpression to validation extensions

**What:** Add `[CallerArgumentExpression]` to all validation extension methods so the parameter name is captured automatically:

```csharp
public static ValidationCollector Null(
    this ValidationCollector validation,
    object? input,
    [CallerArgumentExpression(nameof(input))] string paramName = "")
```

Maintain the explicit `string paramName` overload for cases where the caller wants a custom name.

**Why:** Fixes F-15. Refactoring-safe parameter names without manual strings.

**Risk:** None. Additive overloads.

#### Step 3.2: Fix Technical extension return type

**What:** Change `public static void Technical(...)` to `public static ValidationCollector Technical(...)`.

**Why:** Fixes F-14. API consistency.

**Note:** If `ErrorType.Technical` is removed in Step 2.5, this extension is deleted instead. Decision: **delete it**. Technical errors are not domain concerns.

**Risk:** None.

#### Step 3.3: Remove IDomainService

**What:** Delete `Services/IDomainServices.cs`.

**Why:** Fixes F-09 and S-07. Empty marker interface adds no value.

**Risk:** None. If any consumer uses it for DI scanning, they switch to `IDomainPolicy<,>` or a custom attribute.

#### Step 3.4: Reduce ResultStatus (adjustments only)

**What:** Reduce `ResultStatus` to domain-agnostic values:

```csharp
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

Remove: `Created`, `Forbidden`, `Unauthorized`, `NoContent`, `Unavailable`.

**Why:** Partially addresses F-02. `NotFound` and `Conflict` are retained because they have domain meaning (an aggregate wasn't found, a version conflict occurred). `Forbidden`/`Unauthorized`/`Created`/`NoContent`/`Unavailable` are pure HTTP.

**Impact on Result.cs:** Remove the corresponding static factory methods (`Forbidden()`, `Unauthorized()`, `Created()`, `NoContent()`, `Unavailable()`). The Application layer creates these results using `Result.Error(...)` with appropriate error messages and handles HTTP mapping in the API layer.

**Impact on Application layer:** `DefaultErrorPolicy.cs` switch on `ErrorType` simplifies. `AuthorizationBehavior` returns `Result.Error("Unauthorized")` instead of `Result.Unauthorized()`. The HTTP mapping moves to a response-building layer.

**Risk:** Medium. Requires Application-layer changes and API-layer mapping. But this is correctness — these concepts never belonged in the domain.

#### Step 3.5: Remove JSON serialization attributes from Result

**What:** Remove all `[JsonInclude]` and `[JsonIgnore]` attributes from `Result<T>`, `PagedInfo`, `PagedResult<T>`.

**Why:** Partially addresses F-02. Serialization is an API-layer concern. The Result types should be POCOs that any serializer can handle.

**Impact:** API layers that serialize Result objects directly will need to configure their serializer to include public properties (which is the default behavior for both `System.Text.Json` and `Newtonsoft.Json`). The `[JsonInclude]` was only needed for properties with `protected set` — but public getters are sufficient for serialization.

**Risk:** Low. Default serializer behavior covers this.

---

## 5. Code-Level Transformations

### 5.1 IEntity (BEFORE → AFTER)

**BEFORE:** `Entities/IEntity.cs`
```csharp
public interface IEntity
{
    public object? Id { get; set; }
    public bool Enable { get; set; }
    public DateTime CreateDate { get; set; }
    public DateTime? ModifyDate { get; set; }
}

public interface IEntity<TId> : IEntity
{
    public new TId? Id { get; set; }
}
```

**AFTER:** `Entities/IEntity.cs`
```csharp
namespace Dsr.Architecture.Domain.Entities;

public interface IEntity<TId>
    where TId : IEquatable<TId>
{
    TId Id { get; }
}
```

**Changes:**
- Non-generic `IEntity` deleted
- `IEntity<TId>` is the sole interface
- `Id` is non-nullable, read-only, strongly-typed
- `Enable`, `CreateDate`, `ModifyDate` removed (moved to opt-in interfaces)
- `IComparable<TId>` constraint removed
- `new` keyword gone (no base to shadow)

---

### 5.2 Entity (BEFORE → AFTER)

**BEFORE:** `Entities/Entity.cs`
```csharp
public abstract class Entity : IEntity
{
    protected Entity(object? id, DateTime? createDate = null)
    {
        Id = id;
        CreateDate = createDate ?? DateTime.UtcNow;
    }

    public object? Id { get; set; }
    public bool Enable { get; set; } = true;
    public DateTime CreateDate { get; set; }
    public DateTime? ModifyDate { get; set; }

    public override bool Equals(object? obj) { ... }
    public override int GetHashCode() => HashCode.Combine(GetType(), Id);
}

public abstract class Entity<TId> : Entity, IEntity<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    protected Entity(TId? id, DateTime? createDate = null)
        : base(id, createDate) => Id = id;

    public new TId? Id
    {
        get => (TId?)base.Id;
        set => base.Id = value;
    }

    public override bool Equals(object? obj) { ... }
    public override int GetHashCode() => HashCode.Combine(GetType(), Id);
}
```

**AFTER:** `Entities/Entity.cs`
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

**Changes:**
- Non-generic `Entity` base class deleted
- Single `Entity<TId>` inheriting from `object`
- `Id` is non-nullable, constructor-set, `{ get; }` only
- `Enable`, `CreateDate`, `ModifyDate` removed
- `IComparable<TId>` constraint removed
- `IEquatable<Entity<TId>>` implemented (like `ValueObject`)
- Operators `==` and `!=` added
- Equality rejects default-ID entities

---

### 5.3 AggregateRoot (BEFORE → AFTER)

**BEFORE:** `Aggregates/AggregateRoot.cs`
```csharp
public abstract class AggregateRoot<TId>(TId id) : Entity<TId>(id), IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    private readonly List<IDomainEvent> _domainEvents = [];

    public int Version { get; protected set; }
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();
    public ValidationCollector Validator { get; private set; } = new();
    public Result.Result Validate() => Validator.ToResult();
    public void AddDomainEvent(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);
    public void ClearDomainEvents() => _domainEvents.Clear();
    protected void IncrementVersion() => Version++;
}
```

**AFTER:** `Aggregates/AggregateRoot.cs`
```csharp
namespace Dsr.Architecture.Domain.Aggregates;

using Dsr.Architecture.Domain.Entities;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Result.Validation;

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

**Changes:**
- `IComparable<TId>` constraint removed
- `AddDomainEvent` → `RaiseDomainEvent` (renamed for clarity + made `protected`)
- `Validator` changed from `public` to `protected`, setter removed
- Implements `IHasDomainEvents` (infrastructure-facing)
- `ClearDomainEvents` remains `public` on the class but is NOT on `IAggregateRoot<TId>` — it is on `IHasDomainEvents`
- `RaiseDomainEvent` includes null guard

---

### 5.4 IAggregateRoot (BEFORE → AFTER)

**BEFORE:** `Aggregates/IAggregateRoot.cs`
```csharp
public interface IAggregateRoot<TId> : IEntity<TId>
{
    int Version { get; }
    IReadOnlyCollection<IDomainEvent> DomainEvents { get; }
    void ClearDomainEvents();
}
```

**AFTER:** `Aggregates/IAggregateRoot.cs`
```csharp
namespace Dsr.Architecture.Domain.Aggregates;

using Dsr.Architecture.Domain.Entities;
using Dsr.Architecture.Domain.Events;

public interface IAggregateRoot<TId> : IEntity<TId>
    where TId : IEquatable<TId>
{
    int Version { get; }
    IReadOnlyCollection<IDomainEvent> DomainEvents { get; }
}
```

**Changes:**
- `ClearDomainEvents()` removed (moved to `IHasDomainEvents`)
- `TId` constraint added on the interface (required now that `IEntity<TId>` has the constraint)

---

### 5.5 IHasDomainEvents (NEW)

```csharp
namespace Dsr.Architecture.Domain.Events;

public interface IHasDomainEvents
{
    IReadOnlyCollection<IDomainEvent> DomainEvents { get; }
    void ClearDomainEvents();
}
```

Persistence layers that dispatch and clear events cast to `IHasDomainEvents` or use the concrete `AggregateRoot<TId>` type (which they already do — grep confirms all providers constrain on `AggregateRoot<TId>`, not just `IAggregateRoot<TId>`).

---

### 5.6 IAuditable and ISoftDeletable (NEW)

```csharp
// Auditing/IAuditable.cs
namespace Dsr.Architecture.Domain.Auditing;

public interface IAuditable
{
    DateTime CreatedAt { get; }
    DateTime? ModifiedAt { get; }
}
```

```csharp
// Auditing/ISoftDeletable.cs
namespace Dsr.Architecture.Domain.Auditing;

public interface ISoftDeletable
{
    bool IsDeleted { get; }
    DateTime? DeletedAt { get; }
}
```

These are consumed by persistence providers via `is IAuditable` checks. They are NOT inherited by `Entity<TId>` or `AggregateRoot<TId>`.

---

### 5.7 DomainEvent (BEFORE → AFTER)

**BEFORE:** `Events/DomainEvent.cs`
```csharp
public abstract record DomainEvent(EventMetadata Metadata) : IDomainEvent
{
    public Guid EventId { get; init; } = Guid.NewGuid();
    public DateTime OccurredOnUtc { get; init; } = DateTime.UtcNow;
    public virtual string EventType => GetType().Name;
    public virtual int Version => 1;
    public EventMetadata Metadata { get; } = Metadata
        ?? throw new ArgumentNullException(nameof(Metadata));
}
```

**AFTER:** `Events/DomainEvent.cs`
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

**Changes:**
- `OccurredOnUtc` is now a required constructor parameter — no hidden `DateTime.UtcNow`
- `EventId` is an optional constructor parameter — defaults to `Guid.NewGuid()` but can be overridden for deterministic tests
- `init` setters removed — record immutability via constructor only
- Aggregates pass `timeProvider.GetUtcNow().UtcDateTime` when raising events

---

### 5.8 ErrorType (BEFORE → AFTER)

**BEFORE:** `Validation/ErrorType.cs`
```csharp
public enum ErrorType
{
    Validation = 1,
    BusinessRule = 2,
    Conflict = 3,
    NotFound = 4,
    Unauthorized = 5,
    Technical = 6
}
```

**AFTER:** `Validation/ErrorType.cs`
```csharp
namespace Dsr.Architecture.Result.Validation;

public enum ErrorType
{
    Validation = 1,
    BusinessRule = 2,
    Invariant = 3
}
```

**Changes:**
- `Conflict`, `NotFound`, `Unauthorized`, `Technical` removed (not domain concepts)
- `Invariant` added (for aggregate-level consistency violations distinct from field validation)

---

### 5.9 ValidationCollector.ToResult() (BEFORE → AFTER)

**BEFORE:**
```csharp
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
```

**AFTER:**
```csharp
public Result.Result ToResult()
{
    if (!HasErrors)
        return Result.Result.Success();

    return Result.Result.Invalid(_errors);
}
```

**Changes:**
- No `DomainError` → `Error` mapping (Error class deleted)
- `_errors` (which are `DomainError` instances) passed directly
- Zero allocation overhead

---

## 6. Anti-Patterns to Eliminate

### AP-1: Anemic Entity

**Current:** `Entity<TId>` is a property bag with public setters and zero behavior.

**Elimination:** `Entity<TId>` has `TId Id { get; }` as its only property. No audit fields, no soft-delete. State is added by consumer aggregates through protected setters and behavioral methods. The framework cannot produce an anemic entity because it provides no settable state to be anemic about.

**Enforcement:** The compiler prevents external mutation. No `set` accessor exists.

---

### AP-2: Public Mutation

**Current:** Any code can write `entity.Id = ...`, `entity.Enable = ...`, `aggregate.Validator.Against.Null(...)`.

**Elimination:** `Id` has no setter. `Validator` is `protected`. `RaiseDomainEvent` is `protected`. The only public mutation surface on an aggregate is its own domain methods (defined by the consumer).

**Enforcement:** Access modifiers are compiler-enforced. There is no mechanism to bypass `protected` from outside the inheritance hierarchy.

---

### AP-3: Infrastructure Leakage

**Current:** `ErrorType.Unauthorized`, `ResultStatus.Forbidden`, `[JsonInclude]`, `DateTime.UtcNow`.

**Elimination:** `ErrorType` reduced to domain values. `ResultStatus` reduced. JSON attributes removed. Time is explicit.

**Enforcement:** Code review via CLAUDE.md skills. There's no compiler enforcement for "no infrastructure concepts" — this is a design discipline, enforced by architectural review.

---

### AP-4: Optional Validation (Validate-After-Mutate)

**Current:** Set state via public setters, then optionally call `Validate()`.

**Elimination:** There are no public setters. Consumer aggregates define behavioral methods (e.g., `Ship()`, `Cancel()`, `UpdatePrice()`) that validate internally before mutating state. The `Validate()` method on `AggregateRoot<TId>` remains as a secondary checkpoint, but it is no longer the primary enforcement mechanism.

**Enforcement pattern for consumers:**
```csharp
public class Order : AggregateRoot<Guid>
{
    private Order(Guid id, string customerName, decimal total) : base(id)
    {
        Validator.Against.Null(customerName, nameof(customerName));
        Validator.Against.Negative(total, nameof(total));

        if (Validator.HasErrors)
            throw new OrderValidationException(Validator.Errors);

        CustomerName = customerName;
        Total = total;

        RaiseDomainEvent(new OrderCreatedEvent(...));
    }

    public string CustomerName { get; private set; }
    public decimal Total { get; private set; }

    public static Order Create(Guid id, string customerName, decimal total)
        => new(id, customerName, total);

    public void UpdateTotal(decimal newTotal)
    {
        Validator.Against.Negative(newTotal, nameof(newTotal));
        if (Validator.HasErrors)
            throw new OrderValidationException(Validator.Errors);

        Total = newTotal;
        IncrementVersion();
        RaiseDomainEvent(new OrderTotalUpdatedEvent(...));
    }
}
```

**Enforcement:** The constructor is `private` (consumer choice). The factory method is the only creation path. Behavioral methods validate before mutation. The framework enables this but cannot enforce it at the base class level — it's a pattern, not a compile-time constraint. The framework's contribution is removing the mechanisms that make the wrong thing easy (public setters).

---

## 7. Enforcement Strategy

### 7.1 Compile-Time Enforcement (strongest)

| Rule | Mechanism |
|------|-----------|
| Id is immutable | `TId Id { get; }` — no setter exists |
| External code cannot inject events | `protected void RaiseDomainEvent(...)` |
| External code cannot read Validator | `protected ValidationCollector Validator { get; }` |
| External code cannot clear events via IAggregateRoot | Method removed from interface |
| No audit fields forced onto entities | `IAuditable` is opt-in, not inherited |
| No IComparable requirement for IDs | Constraint removed |

### 7.2 Runtime Enforcement (medium)

| Rule | Mechanism |
|------|-----------|
| Id cannot be null | `ArgumentNullException.ThrowIfNull(id)` in Entity constructor |
| Events cannot be null | `ArgumentNullException.ThrowIfNull(domainEvent)` in RaiseDomainEvent |
| Metadata cannot be null | `?? throw new ArgumentNullException(nameof(Metadata))` in DomainEvent |

### 7.3 Architectural Enforcement (review-time)

| Rule | Mechanism |
|------|-----------|
| No infrastructure concepts in ErrorType | CLAUDE.md skill: `governance/abstraction-leakage-detector` |
| No DateTime.UtcNow in domain code | CLAUDE.md skill: `testing/concurrency` (K.2.2) |
| Consumer aggregates use factory methods | CLAUDE.md: documented pattern, not enforced |
| Consumer aggregates validate in methods | CLAUDE.md: documented pattern, not enforced |

### 7.4 What the Framework CANNOT Enforce

- That consumer aggregates use factory methods (private constructors are a consumer choice)
- That consumer aggregates validate before mutation (behavioral methods are consumer code)
- That consumer aggregates raise events alongside state changes

These are patterns, not constraints. The framework's job is to **make the right thing easy and the wrong thing hard**. With no public setters and protected event/validation APIs, the wrong thing is genuinely hard.

---

## 8. Final Domain Model (V2)

### 8.1 Component Diagram

```
┌─────────────────────────────────────────────────────────────────┐
│  Dsr.Architecture.Domain                                        │
│                                                                 │
│  ┌─────────────┐    ┌─────────────────────┐                     │
│  │ IEntity<TId>│◄───│  IAggregateRoot<TId>│                     │
│  │  + Id: TId  │    │  + Version          │                     │
│  └──────▲──────┘    │  + DomainEvents     │                     │
│         │           └──────────▲──────────┘                     │
│  ┌──────┴──────┐         ┌─────┴─────────┐                      │
│  │ Entity<TId> │◄────────│AggregateRoot  │                      │
│  │  # ctor(id) │         │<TId>          │                      │
│  │  + Equals() │         │ # Validator   │                      │
│  └─────────────┘         │ # RaiseDomain │                      │
│                          │   Event()     │                      │
│  ┌─────────────┐         │ # Increment   │                      │
│  │ ValueObject │         │   Version()   │                      │
│  │  # GetEq    │         │ + Validate()  │                      │
│  │   Components│         │ + ClearDomain │──── IHasDomainEvents │
│  └─────────────┘         │   Events()   │     (infra-facing)   │
│                          └──────────────┘                       │
│  ┌──────────────┐  ┌─────────────┐  ┌───────────────┐          │
│  │  IAuditable  │  │ISoftDeletable│  │IDomainPolicy  │          │
│  │  (opt-in)    │  │  (opt-in)   │  │<TIn, TResult> │          │
│  └──────────────┘  └─────────────┘  └───────────────┘          │
│                                                                 │
│  ┌────────────────────────────────────────────────────────┐     │
│  │ Events                                                  │     │
│  │  IDomainEvent, DomainEvent(record), EventMetadata       │     │
│  │  IDomainEventDispatcher, IEventContextAccessor          │     │
│  └────────────────────────────────────────────────────────┘     │
│                                                                 │
│  ┌────────────────────────────────────────────────────────┐     │
│  │ Validation                                              │     │
│  │  ValidationCollector, Guard, DomainError                │     │
│  │  ErrorType(Validation|BusinessRule|Invariant)            │     │
│  │  ErrorSeverity(Info|Warning|Error|Critical)              │     │
│  │  Extensions: Basic, String, Numeric, DateTime, Coll.    │     │
│  └────────────────────────────────────────────────────────┘     │
│                                                                 │
│  ┌──────────────────┐                                           │
│  │ DomainException   │                                           │
│  └──────────────────┘                                           │
└─────────────────────────────────────────────────────────────────┘
```

### 8.2 What Exists

| Type | Purpose |
|------|---------|
| `IEntity<TId>` | Identity contract: `TId Id { get; }` |
| `Entity<TId>` | Base class: immutable Id, equality by identity |
| `IAggregateRoot<TId>` | Domain contract: Version, DomainEvents |
| `AggregateRoot<TId>` | Base class: events, validation, versioning |
| `IHasDomainEvents` | Infrastructure contract: ClearDomainEvents |
| `IAuditable` | Opt-in: CreatedAt, ModifiedAt |
| `ISoftDeletable` | Opt-in: IsDeleted, DeletedAt |
| `ValueObject` | Equality by components |
| `IDomainPolicy<T,R>` | Policy evaluation contract |
| `IDomainEvent` | Event contract |
| `DomainEvent` | Event base record (deterministic) |
| `EventMetadata` | Correlation/causation |
| `IDomainEventDispatcher` | Event dispatch contract |
| `IEventContextAccessor` | Current event context |
| `DomainException` | Domain exception base |
| `ValidationCollector` | Fluent validation with DomainError |
| `Guard` | Factory for ValidationCollector |
| `DomainError` | Structured domain error |
| `ErrorType` | Validation, BusinessRule, Invariant |
| `ErrorSeverity` | Info, Warning, Error, Critical |
| Extensions (5 files) | Basic, String, Numeric, DateTime, Collections |

### 8.3 What Is Removed

| Type | Reason |
|------|--------|
| `IEntity` (non-generic) | Dual-identity anti-pattern |
| `Entity` (non-generic) | Dual-identity anti-pattern |
| `IDomainService` | Empty marker interface |
| `Error : DomainError` (in Result) | Empty subclass |
| `ErrorType.Conflict/NotFound/Unauthorized/Technical` | Infrastructure concepts |
| `ResultStatus.Created/Forbidden/Unauthorized/NoContent/Unavailable` | HTTP concepts |
| `TechnicalExtensions.cs` | No `ErrorType.Technical` to use |
| `[JsonInclude]`/`[JsonIgnore]` on Result | Serialization concern |

### 8.4 How Components Interact

**Consumer aggregate → Framework:**
```
Order : AggregateRoot<Guid>, IAuditable
  │
  ├── Construction: Order(id) calls base(id), validates, raises event
  ├── Mutation: behavioral methods validate via protected Validator, then set state
  ├── Events: raised via protected RaiseDomainEvent(event)
  ├── Versioning: IncrementVersion() in mutation methods
  └── Validation: Validate() returns Result with DomainError list
```

**Persistence → Framework:**
```
Repository<TId, TAggregate> where TAggregate : AggregateRoot<TId>
  │
  ├── Read: works with IAggregateRoot<TId> (Version, DomainEvents)
  ├── Write: sets audit fields via IAuditable check
  ├── Events: clears via IHasDomainEvents.ClearDomainEvents()
  └── Concurrency: reads Version from IAggregateRoot<TId>
```

**Application → Framework:**
```
CommandHandler
  │
  ├── Loads aggregate via repository (gets IAggregateRoot<TId>)
  ├── Calls behavioral methods (domain logic)
  ├── Calls Validate() if needed (returns Result)
  └── Saves via UnitOfWork (persistence handles events + version)
```

---

## 9. Execution Checklist

### Phase 1 Checklist

- [ ] `AggregateRoot.cs`: `public void AddDomainEvent` → `protected void RaiseDomainEvent`
- [ ] `AggregateRoot.cs`: `public ValidationCollector Validator { get; private set; }` → `protected ValidationCollector Validator { get; }`
- [ ] `IEntity.cs`: All property setters → `{ get; }`
- [ ] `Entity.cs`: All property setters → `{ get; protected set; }`
- [ ] `IAggregateRoot.cs`: Remove `void ClearDomainEvents()`
- [ ] Create `Events/IHasDomainEvents.cs`
- [ ] `AggregateRoot.cs`: Add `: IHasDomainEvents`
- [ ] `Entity.cs:65`: Remove `IComparable<TId>` from constraint
- [ ] `AggregateRoot.cs:17`: Remove `IComparable<TId>` from constraint
- [ ] All downstream constraint declarations: Remove `IComparable<TId>` (48+ sites)

### Phase 2 Checklist

- [ ] Delete non-generic `IEntity` interface
- [ ] Delete non-generic `Entity` class
- [ ] Redesign `Entity<TId>`: non-nullable Id, constructor-only set
- [ ] Redesign `IEntity<TId>`: `TId Id { get; }`, add `where TId : IEquatable<TId>`
- [ ] Add `where TId : IEquatable<TId>` constraint to `IAggregateRoot<TId>`
- [ ] Create `Auditing/IAuditable.cs`
- [ ] Create `Auditing/ISoftDeletable.cs`
- [ ] Update `IMongoEntity<TId>` to implement `IAuditable`
- [ ] Update `MongoEntity<TId>` to implement `IAuditable`
- [ ] Update `DapperEntity<TId>` (remove `CreateDate` dependency)
- [ ] Update `SqlStatementBuilder.cs` (remove `CreateDate` filter)
- [ ] Update `EntityIdAccessorCache.cs` (use `IEntity<TId>` instead of `IEntity<>`)
- [ ] Update `DomainEvent` constructor (explicit `OccurredOnUtc`, optional `EventId`)
- [ ] Update `DateTimeExtensions`: add `referenceTime`/`TimeProvider` overloads
- [ ] Reduce `ErrorType` to `Validation, BusinessRule, Invariant`
- [ ] Delete `TechnicalExtensions.cs`
- [ ] Delete `Dsr.Architecture.Result/Result/Error.cs`
- [ ] Update `IResult.Errors` type from `IEnumerable<Error>` to `IEnumerable<DomainError>`
- [ ] Update `Result<T>.Errors` type
- [ ] Update `ValidationCollector.ToResult()` (pass `_errors` directly)
- [ ] Update `FluentValidationResultExtension.cs` (create `DomainError` instead of `Error`)
- [ ] Update `DefaultErrorPolicy.cs` switch on `ErrorType`
- [ ] Fix entity equality (reject default-ID value equality)

### Phase 3 Checklist

- [ ] Add `[CallerArgumentExpression]` to all validation extensions
- [ ] Delete `Services/IDomainServices.cs`
- [ ] Reduce `ResultStatus` (remove HTTP-specific values)
- [ ] Remove corresponding factory methods from `Result<T>` and `Result`
- [ ] Update `AuthorizationBehavior` (use `Result.Error` instead of `Result.Unauthorized`)
- [ ] Remove `[JsonInclude]`/`[JsonIgnore]` from `Result<T>`, `PagedInfo`, `PagedResult<T>`
- [ ] Delete `Common/` directory (empty)

---

*End of Plan*
