# Architectural Review: Dsr.Architecture.Domain

**Date:** 2026-04-15
**Reviewer:** Principal Architect (Claude, Framework Guardian mode)
**Scope:** `src/Dsr.Architecture.Domain/` (20 C# files, 28 public types)
**Adjacent scope:** `src/Dsr.Architecture.Result/` (dependency), `Dsr.Architecture.Domain.Specifications` (consumer), `Dsr.Architecture.Persistence.Abstractions` (consumer)

---

## 1. Executive Summary

**Overall Architectural Maturity: Mid-level**

The Domain layer provides a recognizable DDD skeleton (aggregates, entities, value objects, domain events, domain services) and demonstrates awareness of tactical patterns. However, the implementation undermines the very principles it sets out to enforce. The layer suffers from systematic encapsulation violations, infrastructure leakage, and a confused identity between "Domain kernel" and "Result/HTTP response framework."

### Key Strengths

1. **Domain events are well-structured.** `DomainEvent` as a record with `EventMetadata` (correlation/causation IDs) is a solid foundation for event-driven architectures.
2. **ValueObject implementation is correct.** Component-based equality with proper `GetHashCode`, operator overloads, and `IEquatable<T>` is textbook.
3. **ValidationCollector is fluent and extensible.** The extension method pattern for validation rules is clean and composable.
4. **IDomainPolicy<TInput, TResult> is well-designed.** Contravariant input, explicit evaluate contract. Good tactical pattern.
5. **Optimistic concurrency is baked in.** Version tracking on aggregates with protected setter is structurally sound.

### Top 5 Architectural Concerns

| #   | Concern                                                                               | Severity |
| --- | ------------------------------------------------------------------------------------- | -------- |
| 1   | **Entity base class has public setters on all properties including identity**         | Critical |
| 2   | **Result package introduces HTTP/infrastructure semantics into the Domain namespace** | Critical |
| 3   | **IEntity interface mandates audit fields on every entity**                           | High     |
| 4   | **AddDomainEvent is public — external code can inject events into aggregates**        | High     |
| 5   | **DateTime.UtcNow used directly — non-deterministic, untestable domain logic**        | High     |

---

## 2. Detailed Findings

### F-01: Entity Encapsulation Is Systematically Broken

**Severity: CRITICAL**

**Files:** `Entities/IEntity.cs`, `Entities/Entity.cs`

The `IEntity` interface defines public setters on every property:

```csharp
// IEntity.cs
public interface IEntity
{
    object? Id { get; set; }       // Identity is mutable
    bool Enable { get; set; }      // State is unprotected
    DateTime CreateDate { get; set; }  // Audit is mutable
    DateTime? ModifyDate { get; set; } // Audit is mutable
}
```

The `Entity` class faithfully implements these public setters:

```csharp
public object? Id { get; set; }
public bool Enable { get; set; } = true;
public DateTime CreateDate { get; set; }
public DateTime? ModifyDate { get; set; }
```

**Why this matters:**

In DDD, an entity IS its identity. A mutable identity is a conceptual impossibility. Public setters on all properties mean any code — inside or outside the aggregate boundary — can silently change an entity's identity, creation date, enabled status, or modification timestamp. This is not just a style issue; it defeats the entire purpose of having aggregates as consistency boundaries. The entity cannot protect any invariant because all its state is publicly writable.

**Concrete impact:** A developer consuming this framework can write `order.Id = newId;` or `order.CreateDate = DateTime.MinValue;` and the domain model provides zero resistance. Invariants are unenforceable when state is unprotected.

**Recommendation:**

- `Id` must be `{ get; }` (set-once via constructor). Remove the setter from both the interface and the class.
- `Enable`, `CreateDate`, `ModifyDate` must be `{ get; protected set; }` at most, or moved to a separate `IAuditable` interface (the TODO in `IEntity.cs:3` already identifies this).
- The `IEntity<TId>` generic variant should NOT use `new TId? Id { get; set; }` to shadow the base. It should be the only identity property.

---

### F-02: The Result Package Injects Infrastructure Semantics Into the Domain

**Severity: CRITICAL**

**Files:** `Dsr.Architecture.Result/Result/ResultStatus.cs`, `Result/Result.cs`, `Result/IResult.cs`, `Result/PagedInfo.cs`

The Domain project depends on `Dsr.Architecture.Result`, which lives in namespace `Dsr.Architecture.Result`. This package contains:

```csharp
public enum ResultStatus
{
    Ok, Created, Error, Forbidden, Unauthorized,
    Invalid, NotFound, NoContent, Conflict,
    CriticalError, Unavailable
}
```

`Forbidden`, `Unauthorized`, `NotFound`, `Unavailable`, `NoContent`, `Created` are HTTP status code concepts. They do not belong in a domain layer. The `Result<T>` class uses `[JsonInclude]` and `[JsonIgnore]` attributes — serialization is infrastructure.

`PagedInfo` uses `System.Text.Json.Serialization` and represents a pagination concern — this is a query/presentation concern, not domain.

**Why this matters:**

The Domain layer should be the innermost ring with zero knowledge of transport protocols, serialization formats, or API conventions. By depending on a Result package that models HTTP responses, every aggregate, every domain service, every validation rule is transitively coupled to HTTP semantics. A domain model should not know whether it's being served via REST, gRPC, GraphQL, or a CLI.

**The circular concern is particularly damaging:** `Error` (in Result) extends `DomainError` (in Domain.Validation). So Domain depends on Result, and Result depends back on Domain types. Even though there's no circular project reference (Result references Domain), the conceptual dependency flows both ways.

**Recommendation:**

- Extract `ResultStatus` HTTP-specific values into an Application/API-level mapping. The domain should use a simpler outcome: `Success | Failure(errors)`.
- Remove `[JsonInclude]`/`[JsonIgnore]` from Result types or move Result entirely out of the Domain namespace.
- `PagedInfo` and `PagedResult<T>` belong in the Application or Persistence.Abstractions layer.
- Eliminate the empty `Error : DomainError` subclass (see F-10).

---

### F-03: IEntity Mandates Audit Fields on Every Entity

**Severity: HIGH**

**Files:** `Entities/IEntity.cs:3` (TODO comment), `Entities/Entity.cs`

Every entity in the system is forced to carry `Enable`, `CreateDate`, and `ModifyDate`. The source code itself contains a TODO acknowledging this:

```
// IEntity.cs:3
/// TODO: Move a properties for audit to a interface IAuditable and make IEntity
/// inherit from it. This way we can have entities that are not auditable if needed...
```

**Why this matters:**

Not all domain entities require soft-delete (`Enable`) or timestamp tracking. A `Money` value-like entity, a `PolicyRule` entity, or a `Specification` entity may have no meaningful creation date. Forcing audit infrastructure onto the domain model violates the Interface Segregation Principle and pollutes the ubiquitous language. It also creates friction with persistence providers — MongoDB's `IMongoEntity<TId>` adds its own `CreatedAt`/`ModifiedAt`, creating a parallel audit system that must be synchronized.

**Recommendation:**

- Extract `IAuditable` with `CreateDate`, `ModifyDate`.
- Extract `ISoftDeletable` with a domain-appropriate property (not `Enable`).
- `IEntity<TId>` should contain only `TId Id { get; }`.
- This is a T3 change (public surface). Plan as a major version bump.

---

### F-04: AddDomainEvent Is Public

**Severity: HIGH**

**File:** `Aggregates/AggregateRoot.cs:63`

```csharp
public void AddDomainEvent(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);
```

**Why this matters:**

Domain events represent facts about what happened inside an aggregate. If external code can inject events into an aggregate, the event stream no longer truthfully represents the aggregate's state transitions. A command handler, a mapper, or even a test could add a `OrderShippedEvent` to an order that was never shipped. This breaks the fundamental guarantee of domain events as a reliable audit trail.

**Recommendation:**

Change to `protected void AddDomainEvent(...)`. Only the aggregate itself should raise its own events. This is the standard DDD convention.

---

### F-05: ClearDomainEvents on the Domain Interface

**Severity: HIGH**

**File:** `Aggregates/IAggregateRoot.cs:32`

```csharp
public interface IAggregateRoot<TId> : IEntity<TId>
{
    // ...
    void ClearDomainEvents();
}
```

**Why this matters:**

`ClearDomainEvents()` is an infrastructure operation — it's called by the persistence layer after dispatching events. It is NOT a domain operation. By putting it on `IAggregateRoot<TId>`, it becomes part of the domain contract visible to application-layer consumers. A command handler could call `aggregate.ClearDomainEvents()` before persistence, silently dropping events.

**Recommendation:**

Remove `ClearDomainEvents()` from `IAggregateRoot<TId>`. Expose it only through a separate infrastructure-facing interface (e.g., `IHasDomainEvents`) that the persistence layer consumes, or keep it only on the `AggregateRoot<TId>` concrete class (not on the interface).

---

### F-06: DateTime.UtcNow Used Directly Throughout Domain

**Severity: HIGH**

**Files:** `Entities/Entity.cs:19`, `Events/DomainEvent.cs:19`, `Validation/Extensions/ValidationCollector.DateTimeExtensions.cs:31,52`

```csharp
// Entity.cs:19
CreateDate = createDate ?? DateTime.UtcNow;

// DomainEvent.cs:19
public DateTime OccurredOnUtc { get; init; } = DateTime.UtcNow;

// DateTimeExtensions.cs:31
value <= DateTime.UtcNow  // MustBeFuture
value >= DateTime.UtcNow  // MustBePast
```

**Why this matters:**

`DateTime.UtcNow` is a hidden dependency on the system clock. This makes domain logic non-deterministic and violates testing rule K.2.2 in the project's own CLAUDE.md. You cannot write a deterministic test for `MustBeFuture` or `MustBePast` because the comparison target changes between assertion setup and execution. .NET provides `TimeProvider` (since .NET 8) specifically for this purpose.

**Recommendation:**

- Inject `TimeProvider` into `AggregateRoot<TId>` (or provide it via a static ambient context with a test seam).
- `DomainEvent` should accept a timestamp parameter rather than defaulting to `DateTime.UtcNow`.
- `MustBeFuture`/`MustBePast` validation extensions should accept a `TimeProvider` or a reference time parameter.

---

### F-07: Nullable Entity Identity

**Severity: HIGH**

**Files:** `Entities/IEntity.cs:12`, `Entities/Entity.cs:25,82`

```csharp
public interface IEntity<TId> : IEntity
{
    public new TId? Id { get; set; }  // Nullable identity
}
```

**Why this matters:**

In DDD, an entity without an identity is not an entity — it's a value object. By allowing `TId?`, the framework permits entities to exist in an identity-less state. This creates ambiguity: is a `null` ID a new entity? A transient entity? An error? Different persistence providers interpret this differently (EF Core assigns IDs on save, MongoDB requires them upfront). The dual-layer ID (`object? Id` on base, `TId? Id` on generic) compounds confusion.

**Recommendation:**

- `TId Id { get; }` (non-nullable, no setter). Identity is assigned at construction and never changes.
- If database-generated IDs are needed, use a creation pattern (factory, builder) that assigns a sentinel or default, not null.
- Remove the non-generic `object? Id` from `IEntity`. The dual-ID pattern where `Entity<TId>.Id` shadows `Entity.Id` via `new` keyword is a maintenance hazard.

---

### F-08: Validator Exposed as Public Property

**Severity: MEDIUM**

**File:** `Aggregates/AggregateRoot.cs:45`

```csharp
public ValidationCollector Validator { get; private set; } = new();
```

**Why this matters:**

External code can read `aggregate.Validator.Errors` or call `aggregate.Validator.Against.Null(...)` to add validation errors from outside the aggregate. This breaks encapsulation — validation rules should be defined and enforced exclusively within the aggregate. The `Validate()` method that returns `Result` is the correct public API; the `Validator` property should be `protected`.

**Recommendation:**

Change to `protected ValidationCollector Validator { get; }` (also remove `set` — there's no reason to replace the validator instance). Only the aggregate's own methods should interact with the validator.

---

### F-09: IDomainService Is an Empty Marker Interface

**Severity: MEDIUM**

**File:** `Services/IDomainServices.cs`

```csharp
public interface IDomainService { }
```

**Why this matters:**

An empty marker interface provides no behavioral contract and no compile-time guarantees. It exists solely for DI registration scanning, which is an infrastructure concern. In modern .NET, `[DomainService]` attribute or source-generated registration would serve the same purpose without polluting the domain model with meaningless interfaces.

Unlike `IDomainPolicy<TInput, TResult>` — which defines a clear behavioral contract (`Evaluate`) — `IDomainService` says nothing about what a domain service does or how it should be used. It adds a type to the public surface without adding value.

**Recommendation:**

Remove `IDomainService` entirely or replace with an attribute `[DomainService]` if DI scanning is needed. Domain services should be defined by their specific contracts, not by inheriting from a marker.

---

### F-10: DomainError / Error Duplication

**Severity: MEDIUM**

**Files:** `Validation/DomainError.cs`, `Dsr.Architecture.Result/Result/Error.cs`

```csharp
// Domain.Validation.DomainError
public class DomainError
{
    public string Code { get; init; }
    public string Identifier { get; init; }
    public string Message { get; init; }
    public ErrorType Type { get; init; }
    public ErrorSeverity Severity { get; init; }
    public Dictionary<string, object?>? Metadata { get; init; }
}

// Domain.Result.Error
public class Error : DomainError { }  // Adds nothing
```

`ValidationCollector.ToResult()` maps `DomainError` to `Error` field by field:

```csharp
var errors = _errors.Select(e => new Error
{
    Identifier = e.Identifier,
    Message = e.Message,
    Code = e.Code,
    Type = e.Type,
    Severity = e.Severity,
    Metadata = e.Metadata
}).ToList();
```

**Why this matters:**

`Error` is a subclass that adds zero behavior, zero properties, and zero semantic distinction to `DomainError`. The mapping in `ToResult()` manually copies every property from one to the other. This is pure accidental complexity — two types, one mapping function, zero added value. It also means every `DomainError` allocates a second `Error` object just to satisfy the `IResult.Errors` type constraint.

**Recommendation:**

Eliminate `Error`. Use `DomainError` directly in `IResult.Errors`. If a separate Result-level error type is truly needed, make it a distinct type with different semantics, not an empty subclass.

---

### F-11: ErrorType Contains Infrastructure Concepts

**Severity: MEDIUM**

**File:** `Validation/ErrorType.cs`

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

**Why this matters:**

`NotFound`, `Unauthorized`, and `Conflict` are application/infrastructure concepts, not domain validation categories. A domain model validates business rules — it does not know about HTTP 404, 401, or 409. `Technical` is similarly out of place; a domain error is by definition a business/domain concern, not a technical failure.

Only `Validation` and `BusinessRule` are genuine domain-level error types.

**Recommendation:**

Reduce `ErrorType` to domain-relevant values (`Validation`, `BusinessRule`, `Invariant`). Map to HTTP-level concepts in the Application or API layer (which `DefaultErrorPolicy.cs` already does — the mapping just needs to start from domain-native types).

---

### F-12: TId Constraint Requires IComparable

**Severity: MEDIUM**

**Files:** `Entities/Entity.cs:65`, `Aggregates/AggregateRoot.cs:16`

```csharp
where TId : IEquatable<TId>, IComparable<TId>
```

**Why this matters:**

`IComparable<TId>` implies a natural ordering of identities. This is meaningful for `int` or `long` IDs but semantically wrong for `Guid` or string-based IDs. A `Guid` has no meaningful "greater than" relationship. This constraint unnecessarily restricts the types that can serve as entity identities and forces implementors to provide ordering semantics that may not exist in their domain.

**Recommendation:**

Remove `IComparable<TId>`. If ordering is needed for specific use cases (sorted collections, database indices), it can be added at the consumer level, not mandated by the framework.

---

### F-13: Entity Equality Handles Null IDs Incorrectly

**Severity: MEDIUM**

**Files:** `Entities/Entity.cs:42-57, 91-109`

```csharp
public override bool Equals(object? obj)
{
    // ...
    return Id?.Equals(other.Id) ?? other.Id == null;
}
```

**Why this matters:**

Two entities with `null` IDs are considered equal if they are the same type. This means any two un-identified `Order` entities are "equal" — which is logically wrong. If entities don't have IDs yet, they should use reference equality, not type-based equality. This can cause subtle bugs in collections: adding two new (un-persisted) entities to a `HashSet<Entity>` would deduplicate them.

**Recommendation:**

If both IDs are null, fall back to `ReferenceEquals`. Two entities without identities are not the same entity.

---

### F-14: ValidationCollector.Technical Returns Void

**Severity: LOW**

**File:** `Validation/Extensions/ValidationCollector.TechnicalExtensions.cs:17`

```csharp
public static void Technical(this ValidationCollector validation, ...)
```

Every other validation extension returns `ValidationCollector` for fluent chaining. `Technical` returns `void`, breaking the chain. This is an inconsistency in the API surface that forces consumers to break their validation chain when adding a technical error.

**Recommendation:**

Return `ValidationCollector` for consistency.

---

### F-15: Validation Extensions Use String Parameter Names

**Severity: LOW**

**Files:** All files in `Validation/Extensions/`

```csharp
.Against.Null(someValue, "someValue")
.Against.MinLength(name, 3, "name")
```

**Why this matters:**

The `paramName` string must be manually kept in sync with the actual variable/property name. Renaming a property in the aggregate does not update the validation message. This is error-prone and not refactoring-safe. C# provides `nameof()` and `CallerArgumentExpression` (since C# 10) to solve this.

**Recommendation:**

Use `[CallerArgumentExpression]` to auto-capture the argument name:

```csharp
public static ValidationCollector Null(
    this ValidationCollector validation,
    object? input,
    [CallerArgumentExpression(nameof(input))] string paramName = "")
```

---

### F-16: DomainEvent Uses Guid.NewGuid() and DateTime.UtcNow as Default Init Values

**Severity: LOW**

**File:** `Events/DomainEvent.cs:11,19`

```csharp
public Guid EventId { get; init; } = Guid.NewGuid();
public DateTime OccurredOnUtc { get; init; } = DateTime.UtcNow;
```

While `init` allows overriding in tests, the default makes the happy path non-deterministic. Every event created in production generates a new GUID and captures the current time as side effects during construction. This makes event replay and testing harder than necessary.

**Recommendation:**

Accept `EventId` and `OccurredOnUtc` as constructor parameters with sensible defaults wired through a `TimeProvider` or clock abstraction.

---

## 3. Architectural Smells and Anti-patterns

| #    | Smell                           | Location                                        | Impact                                                                                                                                                                                                |
| ---- | ------------------------------- | ----------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| S-01 | **Anemic Entity**               | `Entity.cs`, `IEntity.cs`                       | Entities are property bags with no behavior. All state is publicly writable. The "entity" is indistinguishable from a DTO.                                                                            |
| S-02 | **God Base Class**              | `AggregateRoot<TId>`                            | Forces audit fields, soft-delete, validation, events, versioning onto every aggregate via single inheritance chain. Consumers cannot opt out of any concern.                                          |
| S-03 | **Dual Identity**               | `Entity.Id` (object?) + `Entity<TId>.Id` (TId?) | The `new` keyword shadows the base ID, creating two co-existing identity properties on every entity. Code that works with `Entity` (non-generic) sees `object?`; code with `Entity<TId>` sees `TId?`. |
| S-04 | **Primitive Obsession**         | `EventMetadata.UserId` as `string?`             | User identity, correlation IDs, and source identifiers are all untyped strings. Domain concepts deserve their own types.                                                                              |
| S-05 | **Leaky Abstraction**           | `ErrorType.NotFound`, `ErrorType.Unauthorized`  | Application-layer HTTP concepts in domain validation types.                                                                                                                                           |
| S-06 | **Empty Subclass**              | `Error : DomainError`                           | Adds no behavior, exists only to satisfy a type constraint. Accidental complexity.                                                                                                                    |
| S-07 | **Marker Interface**            | `IDomainService`                                | Zero behavioral contract. Exists for DI scanning, which is infrastructure.                                                                                                                            |
| S-08 | **Hidden Temporal Coupling**    | `Validate()` must be called manually            | State can be set to invalid values; `Validate()` discovers this after the fact. Invariants should be enforced at mutation time, not as an opt-in check.                                               |
| S-09 | **Mixed Concern Package**       | `Dsr.Architecture.Result`                       | Combines domain error modeling, HTTP status semantics, JSON serialization, and pagination into one package that the Domain depends on.                                                                |
| S-10 | **String-Based Error Identity** | `DomainError.Code`, `DomainError.Identifier`    | Error codes are untyped strings, inviting inconsistency and typos across the codebase. No compile-time checking.                                                                                      |

---

## 4. Violations of DDD Principles

### V-01: Violation of Entity Encapsulation (DDD Tactical: Entity)

**Principle:** Entities protect their internal state and expose behavior, not data.

**Violation:** Every property on `IEntity` and `Entity` has a public setter. Identity is mutable. Audit timestamps are mutable. State is fully exposed.

**Consequence:** Aggregates cannot enforce invariants because any collaborator can bypass business logic by directly setting properties.

---

### V-02: Violation of Aggregate as Consistency Boundary (DDD Tactical: Aggregate)

**Principle:** All modifications to an aggregate's state pass through the aggregate root, which enforces business rules.

**Violation:** Public setters allow state changes without going through aggregate methods. `AddDomainEvent` is public, allowing event injection. `Validator` is publicly accessible.

**Consequence:** The aggregate root is a consistency boundary in name only. In practice, it cannot prevent inconsistent state.

---

### V-03: Violation of Domain Isolation (DDD Strategic: Bounded Context)

**Principle:** The domain layer has no outward dependencies. It defines concepts purely in terms of the business.

**Violation:** The domain depends on a Result package that models HTTP response codes (`Forbidden`, `Unauthorized`, `NotFound`), uses JSON serialization attributes, and provides pagination types. `ErrorType` contains `Unauthorized`, `NotFound`, `Technical` — application/infrastructure concepts.

**Consequence:** The domain model is not portable across different delivery mechanisms. Changing the API protocol requires changes to domain types.

---

### V-04: Violation of Intention-Revealing Interface (DDD: Ubiquitous Language)

**Principle:** Domain model elements should be named after concepts in the business domain.

**Violation:** `Enable` (generic boolean), `CreateDate`/`ModifyDate` (audit infrastructure), `Guard.For()` (generic utility pattern), `object? Id` (untyped), `Technical` error type.

**Consequence:** The domain model reads like a CRUD framework, not a representation of business concepts. New developers cannot learn the domain by reading the code.

---

### V-05: Violation of Always-Valid Entity (DDD Best Practice)

**Principle:** An entity should never exist in an invalid state. Invariants are enforced at construction and mutation time.

**Violation:** The validation pattern is opt-in: set state via public setters, then call `Validate()` later. Nothing prevents an aggregate from having invalid state between mutation and validation.

**Consequence:** Invalid aggregates can be persisted if the developer forgets to call `Validate()`. The framework provides no compile-time or runtime guarantee of validity.

---

### V-06: Violation of Aggregate Root Controls Event Publication (DDD: Domain Events)

**Principle:** Only the aggregate root should decide when domain events are raised, as events represent state transitions that the aggregate has validated.

**Violation:** `AddDomainEvent` is public. `ClearDomainEvents()` is on the public interface.

**Consequence:** Event integrity is compromised. External code can add events that don't correspond to actual state changes, or clear events before they're dispatched.

---

## 5. Missed Opportunities

### M-01: No Factory Method Pattern

Aggregates should be created through factory methods that enforce invariants at construction time. Currently, the `protected` constructor allows subclasses but provides no guidance or enforcement of valid construction. A `Create()` static method pattern would ensure aggregates are born valid and raise appropriate creation events.

**Why it would improve the model:** Eliminates the window between construction and validation where invalid aggregates can exist.

---

### M-02: No Strongly-Typed IDs

The framework uses primitive `TId` (typically `Guid`, `int`, `string`) for entity identity. Strongly-typed IDs (`OrderId`, `CustomerId`) prevent passing the wrong ID type to the wrong method — a common bug source in large systems.

**Why it would improve the model:** Compile-time prevention of ID mix-ups. The generic constraint `where TId : IEquatable<TId>` is already close; a `StronglyTypedId<T>` base record would complete the pattern.

---

### M-03: No Domain Event Raising Pattern

There is no standard pattern for "when state changes, raise an event." Each aggregate must manually call `AddDomainEvent(new SomeEvent(...))` after each state change. A `RaiseEvent` + `Apply` pattern (as in event sourcing) would formalize the relationship between state changes and events.

**Why it would improve the model:** Ensures events are always raised alongside state changes and prevents forgotten events.

---

### M-04: No Specification for Aggregate Construction Rules

The framework provides `ISpecification<TId, TAggregate>` for querying but has no equivalent for construction/validation rules. A specification-like pattern for business rules (e.g., `IBusinessRule`) would standardize how aggregates evaluate complex conditions.

**Why it would improve the model:** Reusable, testable business rules that can be composed and evaluated independently of aggregates.

---

### M-05: No Enumeration / Smart Enum Base

The framework provides `ValueObject` but not a smart enum base class. Many domain models need enumeration types richer than C# enums (with behavior, display names, validation). This is a common DDD pattern that's missing.

**Why it would improve the model:** Eliminates magic strings and provides type-safe, behavior-rich alternatives to enums.

---

### M-06: No TimeProvider Integration

.NET 8+ provides `System.TimeProvider` for abstracting time. The domain layer uses `DateTime.UtcNow` in multiple locations. Integrating `TimeProvider` would make all time-dependent domain logic testable and deterministic.

**Why it would improve the model:** Enables deterministic testing of all time-sensitive business rules without workaround hacks.

---

## 6. Domain Evolution Risks

### R-01: Mandatory Inheritance Will Block Adoption

Every aggregate MUST inherit from `AggregateRoot<TId>`, which inherits from `Entity<TId>`, which inherits from `Entity`. This four-level inheritance chain (`Consumer Aggregate -> AggregateRoot<TId> -> Entity<TId> -> Entity`) consumes the single-inheritance slot in C#. Consumers who need to integrate with other base classes (e.g., `IdentityUser<TId>` from ASP.NET Identity) cannot use this framework without wrapper/adapter patterns.

**How it degrades:** As the framework adds more concerns to the base classes (audit, soft-delete, validation, versioning, events), the god-base-class grows. Each addition forces all consumers to accept the new concern, even if irrelevant to their domain.

**Likely breakpoint:** When a consumer needs an aggregate that doesn't support soft-delete, or needs a different validation mechanism, or needs to extend a third-party base class.

---

### R-02: Public Setter Culture Will Spread

Because the framework base types use public setters, consumer aggregates will follow the same pattern. This establishes an anti-pattern at the framework level that propagates to every consuming codebase. Over time, the entire ecosystem develops anemic models because the framework teaches that entities are data bags.

**How it degrades:** More and more business logic migrates to application services. Aggregates become validation-and-persistence containers rather than behavior-rich domain models. The domain layer loses its purpose.

**Likely breakpoint:** When complex business rules span multiple properties and cannot be enforced because each property can be set independently.

---

### R-03: Result Package Will Grow HTTP Concepts

The Result package already contains 11 status codes, JSON serialization, and pagination. As the API layer needs more response types (rate limiting, partial success, accepted-for-processing), pressure will build to add them to `ResultStatus`. Each addition further entangles the domain with infrastructure.

**How it degrades:** The Result package becomes a "domain-shaped HTTP response object." Business logic starts making decisions based on `ResultStatus.Forbidden` instead of domain concepts.

**Likely breakpoint:** When a non-HTTP consumer (message queue handler, batch processor, CLI tool) needs to use domain results but the status codes are meaningless outside HTTP context.

---

### R-04: Dual Error System Will Create Confusion

`DomainError` (Domain.Validation) and `Error` (Domain.Result) are almost identical types with a mechanical mapping between them. As the framework evolves, developers will be unsure which to use where. New error properties may be added to one but not the other. The `FluentValidationResultExtension` in the Application layer already creates a third path: FluentValidation -> Domain Error.

**How it degrades:** Three parallel error representations (FluentValidation failures, DomainError, Error) with subtly different field names and mapping logic. Bug surface area grows linearly with error type count.

**Likely breakpoint:** When a consumer needs to add custom metadata to errors and discovers it must be threaded through multiple mapping layers.

---

### R-05: Validation-After-Mutation Will Cause Data Corruption

The current pattern allows: (1) set invalid state via public setters, (2) optionally call `Validate()`, (3) persist. If step 2 is skipped or fails silently, invalid data reaches the database. As the system grows and more developers consume the framework, the probability of forgotten validation approaches certainty.

**How it degrades:** Invalid data accumulates in production. Downstream systems that trust domain invariants break. Debugging traces back to "someone forgot to call Validate()."

**Likely breakpoint:** When a complex command handler with multiple aggregate modifications skips validation on one path, and the invalid state is discovered months later in production data.

---

### R-06: IReadRepository Surface Closure Creates Workarounds

CLAUDE.md documents that `IReadRepository` is at 16 methods (ISP violation, surface closed). As consumers need new query patterns, they will create parallel query mechanisms outside the repository abstraction, fragmenting the data access strategy.

**How it degrades:** Ad-hoc query services emerge alongside the repository pattern. Some aggregates are queried through repositories, others through custom services. Consistency erodes.

**Likely breakpoint:** When a consumer needs a projection query that IReadRepository cannot express and creates a direct DbContext dependency, breaking the abstraction boundary.

---

_End of Review_
