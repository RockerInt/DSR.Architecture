# DSR.Architecture - Deep Wiki

> **A comprehensive .NET 10 architecture framework implementing Clean Architecture, Domain-Driven Design (DDD), and CQRS patterns for building modular, scalable enterprise applications.**
>
> Author: Jonathan Jimenez | License: MIT | [GitHub](https://github.com/RockerInt/DSR.Architecture)

---

## Table of Contents

1. [Overview & Philosophy](#1-overview--philosophy)
2. [Solution Structure](#2-solution-structure)
3. [Dependency Graph](#3-dependency-graph)
4. [Domain Layer](#4-domain-layer)
   - [Entities](#41-entities)
   - [Value Objects](#42-value-objects)
   - [Aggregate Roots](#43-aggregate-roots)
   - [Domain Events](#44-domain-events)
   - [Result Pattern](#45-result-pattern)
   - [Domain Errors](#46-domain-errors)
   - [Validation System](#47-validation-system)
   - [Domain Services & Policies](#48-domain-services--policies)
   - [Domain Exceptions](#49-domain-exceptions)
5. [Domain Specifications](#5-domain-specifications)
   - [Specification Pattern](#51-specification-pattern)
   - [Analytics Specifications](#52-analytics-specifications)
   - [Expression Composition](#53-expression-composition)
6. [Application Layer](#6-application-layer)
   - [Use Cases (CQRS)](#61-use-cases-cqrs)
   - [Commands & Queries](#62-commands--queries)
   - [Pipeline Behaviors](#63-pipeline-behaviors)
   - [Application Abstractions](#64-application-abstractions)
   - [Error Policy](#65-error-policy)
   - [Dependency Injection](#66-dependency-injection)
7. [Infrastructure - Persistence Abstractions](#7-infrastructure---persistence-abstractions)
   - [Repository Interfaces](#71-repository-interfaces)
   - [Unit of Work](#72-unit-of-work)
   - [Event-Sourced Repository](#73-event-sourced-repository)
8. [Infrastructure - Entity Framework](#8-infrastructure---entity-framework)
   - [Repository Implementations](#81-repository-implementations)
   - [Unit of Work Implementations](#82-unit-of-work-implementations)
   - [Multi-Context Transactions](#83-multi-context-transactions)
   - [Compiled Query Engine](#84-compiled-query-engine)
   - [Specification Evaluator](#85-specification-evaluator)
   - [Observability & Feature Flags](#86-observability--feature-flags)
   - [DI Registration](#87-di-registration)
9. [Infrastructure - MongoDB](#9-infrastructure---mongodb)
10. [TryCatch Utility](#10-trycatch-utility)
11. [Key Design Patterns](#11-key-design-patterns)
12. [Architecture Diagrams](#12-architecture-diagrams)
13. [Usage Examples](#13-usage-examples)

---

## 1. Overview & Philosophy

**DSR.Architecture** is a set of **11 NuGet packages** that provide the building blocks for enterprise .NET applications following Clean Architecture principles. The framework enforces a strict layered architecture where:

- **Domain** is the innermost layer with zero external dependencies
- **Application** orchestrates use cases via MediatR and CQRS
- **Infrastructure** provides concrete implementations for persistence, caching, etc.
- **Presentation** (consumer apps) depends on all layers but is not part of this framework

### Core Principles

| Principle | Implementation |
|---|---|
| **Clean Architecture** | Strict dependency inversion - domain has no external deps |
| **Domain-Driven Design** | Entities, Aggregates, Value Objects, Domain Events, Domain Services |
| **CQRS** | Separate `ICommand<T>` and `IQuery<T>` interfaces |
| **Result Pattern** | No exceptions for flow control; explicit `Result<T>` returns |
| **Specification Pattern** | Encapsulated query logic with composable expressions |
| **Pipeline Behaviors** | Cross-cutting concerns via MediatR pipeline |
| **Persistence Ignorance** | Domain knows nothing about databases |

### Technology Stack

- **.NET 10** (target framework)
- **MediatR 14.0** - Mediator/CQRS implementation
- **FluentValidation 12.1** - Request validation
- **Entity Framework Core 10.0** - ORM (SQL Server, SQLite)
- **MongoDB Driver** - NoSQL persistence
- **Microsoft.Extensions.Logging** - Structured logging

---

## 2. Solution Structure

```
DSR.Architecture/
  src/
    Dsr.Architecture.Domain/                           # Core domain (entities, events, results, validation)
    Dsr.Architecture.Domain.Specifications/            # Specification pattern for queries
    Dsr.Architecture.Application/                      # Use cases, behaviors, CQRS abstractions
    Dsr.Architecture.Persistence.Abstractions/         # Repository & UoW interfaces
    Dsr.Architecture.Infrastructure.Persistence.EntityFramework/  # EF Core implementation
    Dsr.Architecture.Infrastructure.Persistence.Provider.SqlServer/  # SQL Server provider
    Dsr.Architecture.Infrastructure.Persistence.Provider.SqlLite/    # SQLite provider
    Dsr.Architecture.Infrastructure.Persistence.Mongo/               # MongoDB implementation
    Dsr.Architecture.TryCatch/                         # Fluent try/catch utility
  tests/
    Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/
```

### Package Dependency Flow

```
Domain (no deps)
  |
  v
Domain.Specifications --> Domain
  |
  v
Application --> Domain, MediatR, FluentValidation
  |
  v
Persistence.Abstractions --> Domain, Domain.Specifications
  |
  v
Infrastructure.Persistence.EntityFramework --> Persistence.Abstractions, TryCatch, EF Core
  |
  v
Provider.SqlServer / Provider.SqlLite --> EntityFramework, EF Provider
```

---

## 3. Dependency Graph

```
                    +------------------+
                    |  Consumer App    |
                    +--------+---------+
                             |
              +--------------+--------------+
              |              |              |
     +--------v---+  +------v------+  +----v-----------+
     | Provider.   |  | Provider.   |  | Persistence.   |
     | SqlServer   |  | SqlLite     |  | Mongo          |
     +--------+---+  +------+------+  +----+-----------+
              |              |              |
     +--------v--------------v------+       |
     | Infrastructure.Persistence.  |       |
     | EntityFramework              |       |
     +--------+----+---------------+       |
              |    |                        |
     +--------v-+  v-----------+            |
     | TryCatch |  | Persist.  |            |
     +----------+  | Abstract. |            |
                   +-----+-----+            |
                         |                  |
              +----------v--+    +----------+
              | Domain.     |    |
              | Specificat. |    |
              +------+------+    |
                     |           |
              +------v-----------v--+
              |   Domain (Core)     |
              +---------------------+
```

---

## 4. Domain Layer

**Package:** `Dsr.Architecture.Domain` v1.0.6
**Dependencies:** None (pure .NET)

The Domain layer is the heart of the framework. It contains all business logic primitives with **zero external dependencies**.

### 4.1 Entities

The entity system provides a two-tier hierarchy:

#### `Entity` (Dynamic ID)

```csharp
public abstract class Entity(dynamic? id) : IEntity
{
    public dynamic? Id { get; set; } = id;
    public bool Enable { get; set; } = true;
    public DateTime CreateDate { get; set; } = DateTime.UtcNow;

    // Equality based on type + ID
    public override bool Equals(object? obj) { ... }
    public override int GetHashCode() => HashCode.Combine(GetType(), Id);
}
```

#### `Entity<TId>` (Strongly-Typed ID)

```csharp
public abstract class Entity<TId>(TId id) : Entity(id), IEntity<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    public new TId Id { get; set; } = id;
}
```

**Key Design Decisions:**
- **Dynamic base entity** allows heterogeneous ID types across the system
- **Strongly-typed generic** enforces compile-time safety for specific entities
- **Equality by ID and type** prevents cross-entity false equality
- **Enable flag** provides soft-delete capability out of the box
- **CreateDate** automatically timestamps entity creation in UTC

### 4.2 Value Objects

```csharp
public abstract class ValueObject
{
    protected abstract IEnumerable<object?> GetEqualityComponents();

    public override bool Equals(object? obj)
    {
        if (obj is null || GetType() != obj.GetType()) return false;
        var other = (ValueObject)obj;
        return GetEqualityComponents()
            .SequenceEqual(other.GetEqualityComponents());
    }

    public override int GetHashCode()
        => GetEqualityComponents()
            .Aggregate(0, (hash, component)
                => HashCode.Combine(hash, component?.GetHashCode() ?? 0));

    public static bool operator ==(ValueObject? left, ValueObject? right) => Equals(left, right);
    public static bool operator !=(ValueObject? left, ValueObject? right) => !Equals(left, right);
}
```

**Usage Pattern:**
```csharp
public class Money : ValueObject
{
    public decimal Amount { get; }
    public string Currency { get; }

    protected override IEnumerable<object?> GetEqualityComponents()
    {
        yield return Amount;
        yield return Currency;
    }
}
```

Value Objects are **immutable** and compared by structural equality (all components), not by reference or ID. This is the classic DDD Value Object implementation.

### 4.3 Aggregate Roots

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

**Key Features:**
- **Domain Events**: Aggregates collect domain events that are dispatched after persistence
- **Version Tracking**: `Version` property enables optimistic concurrency control
- **Built-in Validation**: Each aggregate carries a `ValidationCollector` for fluent self-validation
- **Event List Management**: `AddDomainEvent()` / `ClearDomainEvents()` lifecycle

**Aggregate Root is the transactional boundary** - repositories only operate on aggregates, never on child entities directly.

### 4.4 Domain Events

```csharp
public abstract record DomainEvent : IDomainEvent
{
    public Guid EventId { get; init; } = Guid.NewGuid();
    public DateTime OccurredOnUtc { get; init; } = DateTime.UtcNow;
    public string EventType { get; init; }
    public int Version { get; init; } = 1;
    public EventMetadata Metadata { get; init; }

    protected DomainEvent(EventMetadata metadata)
    {
        EventType = GetType().Name;
        Metadata = metadata;
    }
}
```

#### Event Metadata

```csharp
public record EventMetadata
{
    public required string CorrelationId { get; init; }
    public string? CausationId { get; init; }
    public string? UserId { get; init; }
    public string? Source { get; init; }

    public static EventMetadata Create(string correlationId, ...)
        => new() { CorrelationId = correlationId, ... };
}
```

**Event Tracing Model:**
- **CorrelationId** (required): Links all events in the same logical operation
- **CausationId** (optional): The event that caused this event (event chain)
- **UserId** (optional): Who triggered the event
- **Source** (optional): Which system/service produced the event
- Events are **records** (immutable by default in C#)
- Each event auto-generates a unique `EventId` and timestamps `OccurredOnUtc`

### 4.5 Result Pattern

The Result pattern is the **primary way operations communicate success or failure** in DSR.Architecture. Exceptions are reserved for truly exceptional situations.

#### `Result<T>` (Generic Result)

```csharp
public class Result<T> : IResult
{
    public T? Value { get; }
    public ResultStatus Status { get; }
    public bool IsSuccess => Status is ResultStatus.Ok or ResultStatus.Created or ResultStatus.NoContent;
    public IEnumerable<string> ErrorMessages { get; }
    public List<Error> Errors { get; }

    // Implicit conversion from T
    public static implicit operator Result<T>(T value) => new(value);

    // Factory methods
    public static Result<T> Success(T value) => new(value);
    public static Result<T> Created(T value) => new(value) { Status = ResultStatus.Created };
    public static Result<T> Error(params string[] messages) => new(ResultStatus.Error) { ... };
    public static Result<T> Invalid(params Error[] errors) => new(ResultStatus.Invalid) { ... };
    public static Result<T> NotFound(params string[] messages) => ...;
    public static Result<T> Forbidden(params string[] messages) => ...;
    public static Result<T> Unauthorized(params string[] messages) => ...;
    public static Result<T> Conflict(params string[] messages) => ...;
    public static Result<T> CriticalError(params string[] messages) => ...;
    public static Result<T> Unavailable(params string[] messages) => ...;
    public static Result<T> NoContent() => ...;
}
```

#### `Result` (Void Result)

```csharp
public class Result : Result<Result>
{
    // Same factory methods, for operations that don't return a value
    public static new Result Success() => new();
    public static new Result Error(params string[] messages) => ...;
    // ... all status factory methods
}
```

#### Result Statuses

```csharp
public enum ResultStatus
{
    Ok,             // 200
    Created,        // 201
    Error,          // 500
    Forbidden,      // 403
    Unauthorized,   // 401
    Invalid,        // 400
    NotFound,       // 404
    NoContent,      // 204
    Conflict,       // 409
    CriticalError,  // 500
    Unavailable     // 503
}
```

**Design Benefits:**
- **No exceptions for flow control** - explicit success/failure paths
- **Rich error information** - multiple error messages, typed errors with metadata
- **Implicit conversions** - `return myEntity;` automatically wraps in `Result<T>.Success`
- **HTTP-ready status mapping** - each status maps naturally to HTTP status codes

### 4.6 Domain Errors

```csharp
public class DomainError
{
    public string Code { get; init; }
    public string Identifier { get; init; }
    public string Message { get; init; }
    public ErrorType Type { get; init; }
    public ErrorSeverity Severity { get; init; }
    public Dictionary<string, object?>? Metadata { get; init; }
}

public enum ErrorType
{
    Validation = 1,
    BusinessRule = 2,
    Conflict = 3,
    NotFound = 4,
    Unauthorized = 5,
    Technical = 6
}

public enum ErrorSeverity
{
    Info = 1,
    Warning = 2,
    Error = 3,
    Critical = 4
}
```

DomainError provides **structured error information** with:
- **Code**: Machine-readable error code (e.g., `"invalid_email"`)
- **Identifier**: The property/field that caused the error
- **Type**: Classification for routing to appropriate handlers
- **Severity**: Determines logging level and user impact
- **Metadata**: Arbitrary key-value context (e.g., `{ "ActualValue": someValue }`)

### 4.7 Validation System

DSR.Architecture provides a **fluent validation collector** built into every aggregate root.

#### ValidationCollector

```csharp
public class ValidationCollector
{
    private readonly List<DomainError> _errors = [];
    public IReadOnlyList<DomainError> Errors => _errors.AsReadOnly();
    public bool HasErrors => _errors.Count > 0;
    public ValidationCollector Against => this;  // Fluent chaining

    public ValidationCollector Add(string identifier, string message, string code,
        ErrorType type = ErrorType.Validation,
        ErrorSeverity severity = ErrorSeverity.Error,
        Dictionary<string, object?>? metadata = null) { ... }

    public ValidationCollector AddIf(bool condition, string identifier, string message, string code,
        ErrorType type = ErrorType.Validation,
        ErrorSeverity severity = ErrorSeverity.Error,
        Dictionary<string, object?>? metadata = null) { ... }

    public Result.Result ToResult()
        => HasErrors ? Result.Result.Invalid(_errors.Select(e => new Error { ... })) : Result.Result.Success();
}
```

#### Validation Extensions

The framework provides extension methods organized by type:

**Basic Extensions:**
- `Null(value, paramName)` - validates not null
- `EmptyGuid(value, paramName)` - validates non-empty GUID

**String Extensions:**
- `MinLength(value, min, paramName)`
- `MaxLength(value, max, paramName)`
- `ExactLength(value, length, paramName)`
- `Matches(value, regex, paramName)` - regex validation
- `Email(value, paramName)` - email format validation

**Numeric Extensions:**
- `Negative<T>(value, paramName)` - validates non-negative
- `GreaterThan<T>(value, comparand, paramName)`
- `Between<T>(value, min, max, paramName)`

**DateTime Extensions:**
- `DefaultDate(value, paramName)` - validates not DateTime.MinValue
- `MustBeFuture(value, paramName)` - validates future date
- `MustBePast(value, paramName)` - validates past date

**Collection Extensions:**
- `NullOrEmpty<T>(collection, paramName)`

**Technical Extensions:**
- `Technical(identifier, message, code)` - adds critical technical errors

**Usage in Aggregate:**
```csharp
public class Order : AggregateRoot<Guid>
{
    public string CustomerName { get; private set; }
    public DateTime DueDate { get; private set; }

    public Order(Guid id, string customerName, DateTime dueDate) : base(id)
    {
        CustomerName = customerName;
        DueDate = dueDate;

        // Fluent validation
        Validator.Against
            .Null(customerName, nameof(CustomerName))
            .MinLength(customerName, 2, nameof(CustomerName))
            .MustBeFuture(dueDate, nameof(DueDate));
    }
}
```

### 4.8 Domain Services & Policies

```csharp
// Marker interface for domain services
public interface IDomainService { }

// Policy pattern for domain business rules
public interface IDomainPolicy<in TInput, TResult>
{
    TResult Evaluate(TInput input);
}
```

- **IDomainService**: Marker interface for operations that don't naturally belong to any entity
- **IDomainPolicy**: Encapsulates business rules that evaluate an input and produce a typed result

### 4.9 Domain Exceptions

```csharp
public abstract class DomainException : Exception
{
    public DomainError? DomainError { get; protected set; }

    protected DomainException(string message) : base(message) { }
    protected DomainException(string message, DomainError domainError)
        : base(message) => DomainError = domainError;
    protected DomainException(string message, Exception innerException)
        : base(message, innerException) { }
}
```

Domain exceptions carry an optional `DomainError` with structured error info. They are caught by the `ExceptionHandlingBehavior` in the pipeline and converted to `Result` objects via the `IErrorPolicy`.

---

## 5. Domain Specifications

**Package:** `Dsr.Architecture.Domain.Specifications` v1.0.6
**Dependencies:** `Dsr.Architecture.Domain`

### 5.1 Specification Pattern

The Specification pattern encapsulates query logic into reusable, composable objects.

```csharp
public class Specification<TId, TAggregate> : ISpecification<TId, TAggregate>
    where TAggregate : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    // Query shape
    public Expression<Func<TAggregate, bool>>? Criteria { get; }
    public List<Expression<Func<TAggregate, object>>> Includes { get; }
    public List<string> IncludeStrings { get; }
    public Expression<Func<TAggregate, object>>? OrderByExpression { get; }
    public Expression<Func<TAggregate, object>>? OrderByDescendingExpression { get; }
    public int? Take { get; }
    public int? Skip { get; }
    public bool NoTracking { get; } = true;  // Default: no tracking
    public bool SplitQuery { get; }
    public SpecificationResultCardinality SpecCardinality { get; } = List;

    // Methods
    bool IsSatisfiedBy(TAggregate aggregate);  // In-memory check
}
```

#### Fluent API

```csharp
var spec = new Specification<Guid, Order>()
    .Where(o => o.Status == OrderStatus.Active)
    .AddInclude(o => o.OrderItems)
    .OrderByDescending(o => o.CreateDate)
    .PagingPerPages(page: 2, pageSize: 10)
    .AsNoTracking()
    .AsSplitQuery()
    .Cardinality(SpecificationResultCardinality.List);
```

#### Result Cardinality

```csharp
public enum SpecificationResultCardinality
{
    List,               // Multiple results (default)
    Single,             // Exactly one (throws if not found)
    SingleOrDefault,    // Zero or one
    First,              // First match (throws if none)
    FirstOrDefault      // First match or null
}
```

#### Specification Composition

Specifications can be composed with **AND** and **OR** operators:

```csharp
var activeOrders = new Specification<Guid, Order>(o => o.Status == OrderStatus.Active);
var highValue = new Specification<Guid, Order>(o => o.Total > 1000);

var combined = activeOrders.And(highValue);  // Active AND high value
var either = activeOrders.Or(highValue);     // Active OR high value
```

### 5.2 Analytics Specifications

For complex analytical queries with grouping, aggregation, and HAVING:

```csharp
public class AnalyticsSpecification<TId, TAggregate>
    : Specification<TId, TAggregate>, IAnalyticsSpecification<TId, TAggregate>
{
    public LambdaExpression? GroupByExpression { get; }
    public List<AggregationDefinition> Aggregations { get; }
    public LambdaExpression? HavingExpression { get; }
    public LambdaExpression? Projection { get; }
}
```

**Aggregation Types:**
```csharp
public enum AggregationType { Sum, Count, Average, Min, Max }
```

**Usage:**
```csharp
var salesByRegion = new AnalyticsSpecification<Guid, Sale>()
    .Where(s => s.Year == 2025)
    .GroupBy<string>(s => s.Region)
    .AddAggregation(AggregationType.Sum, (Sale s) => s.Amount, "TotalSales")
    .AddAggregation(AggregationType.Count, (Sale s) => s.Id, "OrderCount");
```

### 5.3 Expression Composition

The `SpecificationExtensions` class enables combining LINQ expressions:

```csharp
public static class SpecificationExtensions
{
    // Combines two expressions with AND
    public static Expression<Func<T, bool>> And<T>(
        this Expression<Func<T, bool>> left,
        Expression<Func<T, bool>> right);

    // Combines two expressions with OR
    public static Expression<Func<T, bool>> Or<T>(
        this Expression<Func<T, bool>> left,
        Expression<Func<T, bool>> right);
}
```

---

## 6. Application Layer

**Package:** `Dsr.Architecture.Application` v1.0.6
**Dependencies:** `Dsr.Architecture.Domain`, MediatR 14.0, FluentValidation 12.1

### 6.1 Use Cases (CQRS)

The Application layer implements CQRS through a hierarchy of use case interfaces and base classes.

```
IUseCase<TResponse> : IRequest<TResponse>      (MediatR integration)
    |
    +-- ICommand<TResponse>                      (Write operations)
    |       +-- ICommand<TRequest, TResponse>    (With typed request)
    |
    +-- IQuery<TResponse>                        (Read operations)
            +-- IQuery<TRequest, TResponse>      (With typed request)
```

All use cases are constrained to return `IResult`, ensuring every operation communicates its outcome explicitly.

### 6.2 Commands & Queries

#### Command (Write Operation)

```csharp
public abstract class Command<TResponse> : UseCase<TResponse>, ICommand<TResponse>
    where TResponse : IResult { }

public abstract class Command<TRequest, TResponse>
    : UseCase<TRequest, TResponse>, ICommand<TRequest, TResponse>
    where TResponse : IResult { }
```

**Commands** represent write operations. The pipeline applies:
- Validation
- Authorization
- Transaction management (auto-commit on success)
- Idempotency checks (if `IIdempotentCommand` is implemented)

#### Query (Read Operation)

```csharp
public abstract class Query<TResponse> : UseCase<TResponse>, IQuery<TResponse>
    where TResponse : IResult { }

public abstract class Query<TRequest, TResponse>
    : UseCase<TRequest, TResponse>, IQuery<TRequest, TResponse>
    where TResponse : IResult { }
```

**Queries** represent read operations. The pipeline skips:
- Transaction behavior (queries don't modify data)
- Idempotency (reads are naturally idempotent)

#### Idempotent Commands

```csharp
public interface IIdempotentCommand
{
    string IdempotencyKey { get; }
}
```

Commands implementing `IIdempotentCommand` are automatically checked against an `IIdempotencyStore`. If the same key was already processed, the stored result is returned without re-executing.

### 6.3 Pipeline Behaviors

The MediatR pipeline applies **cross-cutting concerns** in a defined order:

```
Request
  |
  v
[1] ValidationBehavior        (FluentValidation)
  |
  v
[2] AuthorizationBehavior     (IUseCaseAuthorizer<T>)
  |
  v
[3] LoggingBehavior           (Structured logging + timing)
  |
  v
[4] MetricsBehavior           (IUseCaseMetrics recording)
  |
  v
[5] ExceptionHandlingBehavior (Always active - catches exceptions)
  |
  v
[6] IdempotencyBehavior       (IIdempotencyStore check - commands only)
  |
  v
[7] TransactionBehavior       (IUnitOfWork.CompleteAsync - commands only)
  |
  v
  Handler (your use case logic)
```

#### ValidationBehavior

```csharp
public class ValidationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IUseCase<TResponse>
    where TResponse : IResult
```

- Runs all registered `IValidator<TRequest>` (FluentValidation) in parallel
- Short-circuits with `Result.Invalid(errors)` if any validation fails
- Converts FluentValidation `ValidationResult` to DSR `Error` objects, preserving severity mapping

#### AuthorizationBehavior

```csharp
public class AuthorizationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
```

- Iterates all registered `IUseCaseAuthorizer<TRequest>` implementations
- Short-circuits with `Result.Forbidden()` or `Result.Unauthorized()` on failure
- No-op if no authorizers are registered for the request type

#### LoggingBehavior

```csharp
public class LoggingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
```

- Logs request start with structured data: `"Handling {RequestName} {@Request}"`
- Times execution with `Stopwatch`
- Logs as **Warning** for non-success statuses, **Information** for success
- Includes elapsed time in all log entries

#### MetricsBehavior

```csharp
public class MetricsBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
```

- Records execution metrics via `IUseCaseMetrics` implementations
- Captures: use case name, result status, elapsed milliseconds
- Swallows metric recording failures to avoid impacting business logic
- No-op if no `IUseCaseMetrics` implementations are registered

#### ExceptionHandlingBehavior (Always Active)

```csharp
public class ExceptionHandlingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
```

- **Always registered** in the pipeline (not configurable)
- Catches `DomainException` and general `Exception` separately
- Delegates to `IErrorPolicy` for error classification and result mapping
- Logs based on policy decision (error vs. warning)
- Converts all exceptions to `Result` objects (no exceptions leak to consumers)

#### IdempotencyBehavior (Commands Only)

```csharp
public class IdempotencyBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>, IIdempotentCommand
```

- Only applies to commands implementing `IIdempotentCommand`
- Checks `IIdempotencyStore` for existing result with same key
- Returns stored result on duplicate detection
- Stores successful results for future deduplication
- Gracefully handles store failures (doesn't break primary operation)

#### TransactionBehavior (Commands Only)

```csharp
public class TransactionBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>
```

- Only applies to `ICommand<T>` (not queries)
- Commits `IUnitOfWork.CompleteAsync()` only on success
- Returns `Result.CriticalError("Failed to persist changes.")` on commit failure
- Ensures commands are atomic

### 6.4 Application Abstractions

The Application layer defines interfaces that infrastructure must implement:

| Interface | Purpose |
|---|---|
| `ICurrentUserService` | Current user context (UserId, UserName, IsAuthenticated, claims) |
| `ITimeProviderService` | Testable UTC time provider |
| `ICorrelationContext` | Request correlation ID for distributed tracing |
| `ICacheService` | Generic cache abstraction (Get/Set/Remove) |
| `IIdempotencyStore` | Idempotent command result storage |
| `IUseCaseAuthorizer<T>` | Per-use-case authorization logic |
| `IUseCaseMetrics` | Metrics recording abstraction |
| `IErrorPolicy` | Centralized error classification and handling |

### 6.5 Error Policy

The `IErrorPolicy` and `DefaultErrorPolicy` provide centralized error handling:

```csharp
public interface IErrorPolicy
{
    ErrorPolicyDecision HandleDomainException(DomainException exception);
    ErrorPolicyDecision HandleDomainError(DomainError error);
    ErrorPolicyDecision HandleException(Exception exception);
    ErrorPolicyDecision FromResult(IResult result);
}

public sealed record ErrorPolicyDecision(
    Result Result,
    int HttpStatusCode,
    bool LogAsError,
    bool LogAsWarning,
    bool ShouldRetry,
    TimeSpan? RetryAfter,
    bool IsReplay);
```

**DefaultErrorPolicy Maps:**

| Error Type | Result Status | HTTP Code | Log Level |
|---|---|---|---|
| `Validation` | `Invalid` | 400 | Warning |
| `BusinessRule` | `Error` | 500 | Error |
| `Conflict` | `Conflict` | 409 | Warning |
| `NotFound` | `NotFound` | 404 | Warning |
| `Unauthorized` | `Unauthorized` | 401 | Warning |
| `Technical` | `Error` | 500 | Error |
| `TimeoutException` | `Unavailable` | 503 | Warning (retryable) |
| Generic `Exception` | `CriticalError` | 500 | Error |

**Replay/Duplicate Detection:** If a `Conflict` error code contains "Replay" or "Duplicate", it's marked as `IsReplay = true`.

**Retry Logic:** `Unavailable` results suggest `ShouldRetry = true` with `RetryAfter = 5 seconds`.

### 6.6 Dependency Injection

```csharp
services.AddApplicationServices(options =>
{
    options.UseValidation = true;       // Default: true
    options.UseAuthorization = true;    // Default: true
    options.UseLogging = true;          // Default: true
    options.UseMetrics = true;          // Default: true
    options.UseIdempotency = true;      // Default: true
    options.UseTransaction = true;      // Default: true
});
```

- Registers MediatR with all behaviors from the Application assembly
- Uses `TryAddSingleton` for `IErrorPolicy` so consumers can override the default
- `ExceptionHandlingBehavior` is always registered regardless of options
- All other behaviors are configurable via `ApplicationPipelineOptions`

---

## 7. Infrastructure - Persistence Abstractions

**Package:** `Dsr.Architecture.Persistence.Abstractions` v1.0.7
**Dependencies:** `Dsr.Architecture.Domain`, `Dsr.Architecture.Domain.Specifications`

### 7.1 Repository Interfaces

The repository system follows the **Interface Segregation Principle** with three interfaces:

#### IReadRepository

```csharp
public interface IReadRepository<TId, TAggregate>
    where TId : IEquatable<TId>, IComparable<TId>
    where TAggregate : IAggregateRoot<TId>
{
    // Sync
    Result<IEnumerable<TAggregate>> List(ISpecification<TId, TAggregate> specification);
    Result<IEnumerable<TProjected>> List<TProjected>(spec, projection);
    Result<IEnumerable<dynamic>> ListDynamic(ISpecification<TId, TAggregate> specification);
    Result<TAggregate> Get(ISpecification<TId, TAggregate> specification);
    Result<TAggregate> GetById(TId id);
    Result<T> GetScalar<T>(ISpecification<TId, TAggregate> specification);
    Result<bool> Any(ISpecification<TId, TAggregate> specification);
    Result<int> Count(ISpecification<TId, TAggregate> specification);

    // Async (mirrors all sync methods)
    Task<Result<IEnumerable<TAggregate>>> ListAsync(spec, cancellationToken);
    // ... etc.
}
```

#### IWriteRepository

```csharp
public interface IWriteRepository<TId, TAggregate>
{
    // Sync
    Result<TAggregate> Add(TAggregate aggregate);
    Result<ICollection<TAggregate>> AddRange(ICollection<TAggregate> aggregates);
    Result<TAggregate> Update(TAggregate aggregate);
    Result Remove(ISpecification<TId, TAggregate> specification);
    Result RemoveById(TId id);
    Result RemoveRange(ISpecification<TId, TAggregate> specification);

    // Async (mirrors all sync methods)
    Task<Result<TAggregate>> AddAsync(aggregate, cancellationToken);
    // ... etc.
}
```

#### IRepository (Combined)

```csharp
public interface IRepository<TId, TAggregate>
    : IReadRepository<TId, TAggregate>,
      IWriteRepository<TId, TAggregate>
{ }
```

**Design Benefits:**
- **CQRS-friendly**: Register `IReadRepository` for query handlers, `IWriteRepository` for command handlers
- **All operations return `Result<T>`**: No exceptions for expected scenarios
- **Specification-based querying**: All filtering is encapsulated in specifications
- **Both sync and async**: Complete API for both paradigms

### 7.2 Unit of Work

```csharp
public interface IUnitOfWork : IDisposable
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

public interface ITransactionalUnitOfWork : IUnitOfWork
{
    Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken = default);
}
```

### 7.3 Event-Sourced Repository

```csharp
public interface IEventSourcedRepository<T, TId>
    where T : AggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    Task<Result<T>> LoadAsync(TId aggregateId, CancellationToken cancellationToken);
    Task<Result> SaveAsync(T aggregate, int expectedVersion, CancellationToken cancellationToken);
}
```

The `expectedVersion` parameter enables **optimistic concurrency control** for event-sourced aggregates. If the version doesn't match, the save fails - preventing concurrent modification conflicts.

---

## 8. Infrastructure - Entity Framework

**Package:** `Dsr.Architecture.Infrastructure.Persistence.EntityFramework` v1.0.5
**Dependencies:** `Dsr.Architecture.Persistence.Abstractions`, `Dsr.Architecture.TryCatch`, `Microsoft.EntityFrameworkCore.Relational 10.0`

### 8.1 Repository Implementations

The EF implementation splits into three concrete classes:

#### ReadEFRepository

```csharp
public class ReadEFRepository<TContext, TId, TAggregate> : IReadRepository<TId, TAggregate>
    where TContext : DbContext
    where TAggregate : AggregateRoot<TId>
```

- Uses `ICompiledSpecificationExecutor` for query execution
- All operations wrapped in `TryCatch` for structured error handling
- Logs errors via `ILogger`
- Returns `Result.Error(message)` on failure instead of throwing

#### WriteEFRepository

```csharp
public class WriteEFRepository<TContext, TId, TAggregate> : IWriteRepository<TId, TAggregate>
    where TContext : DbContext
    where TAggregate : AggregateRoot<TId>
```

- Validates entities before operations (null checks, ID checks)
- Checks entity existence before updates
- Uses `EntityState.Modified` for updates
- All operations wrapped in `TryCatch`

#### EFRepository (Composite)

```csharp
public class EFRepository<TContext, TId, TAggregate>
    : IRepository<TId, TAggregate>
```

- **Composite pattern**: Delegates to `ReadEFRepository` and `WriteEFRepository`
- Supports both `IUnitOfWork<TContext>` and `ITransactionalEFUnitOfWork` constructors

### 8.2 Unit of Work Implementations

#### Single-Context UnitOfWork

```csharp
public class UnitOfWork<TContext> : IUnitOfWork<TContext>
    where TContext : DbContext
{
    public TContext Context { get; }

    public UnitOfWork(IServiceProvider serviceProvider, IDbContextFactory<TContext>? factory = null)
    {
        // If factory exists: create transient context
        // Otherwise: resolve from DI (scoped/singleton)
    }
}
```

#### Multi-Context UnitOfWork

```csharp
public class MultiContextUnitOfWork : ITransactionalEFUnitOfWork
```

- Manages transactions across **multiple DbContexts**
- Uses the **first context** to create the transaction
- All other contexts join via `UseTransactionAsync(dbTransaction)`
- Saves changes across all contexts before commit
- Rolls back all contexts on failure

### 8.3 Multi-Context Transactions

The multi-context architecture supports scenarios like **microservice databases** or **CQRS read/write stores**:

```csharp
// Register tracked contexts
services.AddTrackedDbContext<OrdersDbContext>(options => ...);
services.AddTrackedDbContext<InventoryDbContext>(options => ...);

// Enable multi-context unit of work
services.AddMultiContextUnitOfWork();
```

Transaction flow:
1. `IDbContextAccessor` tracks all registered DbContexts
2. `MultiContextUnitOfWork.ExecuteInTransactionAsync()` begins transaction on primary context
3. All secondary contexts join the same database transaction
4. All contexts save changes
5. Single commit/rollback for all contexts

### 8.4 Compiled Query Engine

The framework includes a sophisticated **compiled query system** for EF Core performance optimization:

```
Specification
    |
    v
SpecificationComplexityAnalyzer  --> SpecificationComplexityResult
    |
    v  (if complex enough)
CompiledQueryCache               --> Cached Delegate
    |
    v
AutoCompiledSpecificationExecutor --> Query Execution
```

#### Components

| Component | Purpose |
|---|---|
| `ICompiledSpecificationExecutor` | Executes specifications, auto-deciding compilation |
| `AutoCompiledSpecificationExecutor` | Default implementation with auto-compilation |
| `CompiledQueryCache` | Thread-safe cache (ConcurrentDictionary or IMemoryCache-backed) |
| `SpecificationAnalysisCache` | Caches complexity analysis results |
| `SpecificationComplexityAnalyzer` | Analyzes specification complexity to decide compilation |
| `ExpressionFingerprintVisitor` | Generates unique fingerprints for expression trees |
| `ExpressionStructuralHasher` | Structural hashing for cache keys |
| `SpecificationQueryBuilder` | Builds EF Core queries from specifications |
| `CompiledQueryFactory` | Creates compiled query delegates |
| `SpecificationFingerprintShapeKeyGenerator` | Cache key generation |

#### Analytics Query Builder

For `AnalyticsSpecification`, a dedicated pipeline handles:
- `DynamicTypeFactory` - Creates runtime types for GroupBy results
- `AggregationExpressionBuilder` - Builds Sum/Count/Avg/Min/Max expressions
- `AnalyticsQueryBuilder` - Assembles the complete analytics query

### 8.5 Specification Evaluator

A newer, cleaner specification evaluation pipeline (`ISpecificationEvaluator`) is being migrated via feature flags:

```csharp
public interface ISpecificationEvaluator
{
    // Applies specification to IQueryable<TAggregate>
    IQueryable<TAggregate> Evaluate<TId, TAggregate>(
        IQueryable<TAggregate> query,
        ISpecification<TId, TAggregate> specification);
}
```

### 8.6 Observability & Feature Flags

The persistence layer includes a **phased migration strategy** with observability:

```csharp
public sealed class PersistenceFeatureFlags
{
    public bool UseBoundedCache { get; set; } = false;
    public bool EnableCanonicalCacheKeys { get; set; } = false;
    public bool UseNewSpecificationEvaluator { get; set; } = false;
    public bool EnforceSpecCardinality { get; set; } = false;
    public bool ShadowModeEnabled { get; set; } = false;
    public double ShadowSampleRate { get; set; } = 1.0;
}
```

**Migration Phases:**

| Phase | Component | Description |
|---|---|---|
| Phase 1 | `LoggingSpecificationExecutor` | Wraps executor with logging |
| Phase 2 | `BoundedCompiledQueryCache` | IMemoryCache with size limits |
| Phase 3 | `CardinalityTelemetry` | Tracks cardinality enforcement impact |
| Phase 4 | `ShadowSpecificationExecutor` | Runs old + new pipeline, compares results |
| Phase 5 | `CanarySpecificationExecutor` | Uses new pipeline as primary |

The `ShadowSpecificationExecutor` enables **zero-risk migration** by running both old and new pipelines simultaneously, comparing results, and always returning the old pipeline's result. The `ShadowSampleRate` controls what percentage of requests are shadow-compared (useful for high-traffic systems).

**Environment Variable Overrides:**
```
PERSISTENCE_FF__USEBOUNDEDCACHE=true
PERSISTENCE_FF__SHADOWMODEENABLED=true
PERSISTENCE_FF__USENEWSPECIFICATIONEVALUATOR=true
```

### 8.7 DI Registration

```csharp
// Full CRUD repository
services.AddUnifiedPersistence<MyDbContext>(options =>
    options.UseSqlServer(connectionString));

// Read-only repository
services.AddReadOnlyPersistence<MyDbContext>(options =>
    options.UseSqlServer(connectionString));

// Write-only repository
services.AddWritePersistence<MyDbContext>(options =>
    options.UseSqlServer(connectionString));

// Compiled queries engine
services.AddCompiledQueriesPersistence(configuration);

// Multi-context with transactions
services.AddTrackedDbContext<Context1>(options => ...);
services.AddTrackedDbContext<Context2>(options => ...);
services.AddMultiContextUnitOfWork();
```

---

## 9. Infrastructure - MongoDB

**Package:** `Dsr.Architecture.Infrastructure.Persistence.Mongo`

The MongoDB implementation provides a separate persistence model:

### MongoEntity

```csharp
public abstract class MongoEntity(ObjectId? id = null) : Entity<ObjectId>(id ?? GetNewId())
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public new ObjectId Id { get; set; }
    public new DateTime CreateDate { get; set; } = id.CreationTime;
}
```

- Extends the domain `Entity<ObjectId>` with MongoDB-specific attributes
- Auto-generates `ObjectId` if not provided
- Derives `CreateDate` from the ObjectId's creation time (MongoDB feature)

### MongoRepository

```csharp
public abstract class MongoRepository<TDocument> : IRepository<ObjectId, TDocument>
    where TDocument : MongoEntity
{
    public MongoRepository(IPersistenceSettings settings) { ... }

    // Read operations
    IQueryable<TDocument> AsQueryable();
    Task<Result<IEnumerable<TDocument>>> GetAllAsync(CancellationToken);
    Task<Result<IEnumerable<TDocument>>> GetByAsync(Expression<Func<TDocument, bool>> filter);
    Task<Result<IEnumerable<TProjected>>> GetByAsync<TProjected>(filter, projection);
    Task<Result<TDocument>> FirstAsync(filter);
    Task<Result<TDocument>> GetByIdAsync(ObjectId id);

    // Write operations
    Task<ResultSimple> AddAsync(TDocument document);
    Task<ResultSimple> AddRangeAsync(ICollection<TDocument> documents);
    Task<ResultSimple> UpdateAsync(TDocument document);  // FindOneAndReplace
    Task<ResultSimple> RemoveAsync(Expression<Func<TDocument, bool>> filter);
    Task<ResultSimple> RemoveByIdAsync(ObjectId id);
    Task<ResultSimple> RemoveRangeAsync(Expression<Func<TDocument, bool>> filter);
}
```

### BsonCollectionAttribute

```csharp
[AttributeUsage(AttributeTargets.Class)]
public class BsonCollectionAttribute(string collectionName) : Attribute
{
    public string CollectionName { get; } = collectionName;
}
```

Usage:
```csharp
[BsonCollection("products")]
public class Product : MongoEntity { ... }
```

---

## 10. TryCatch Utility

**Package:** `Dsr.Architecture.TryCatch` v1.0.0

A fluent, functional-style try/catch/finally abstraction:

```csharp
// Void operations
await this.Try(async () => { ... })
    .Catch(async (error) => { _logger.LogError(error, "..."); })
    .Finally(async () => { ... })
    .Apply();

// Operations with return value
var result = await this.Try(async () =>
    {
        return new Result<Order>(await _dbSet.FindAsync(id));
    })
    .Catch(async (error) =>
    {
        _logger.LogError(error, "Failed to fetch order");
        return Result<Order>.Error(error.Message);
    })
    .Apply();
```

**Classes:**
- `TryCatch` - Void operations (no return value)
- `TryCatch<T>` - Operations returning `T?`
- `TryCatchExtensions` - Extension methods enabling the fluent `.Try().Catch().Finally().Apply()` chain on any object

This is used extensively in the EF repository implementations to provide consistent error handling.

---

## 11. Key Design Patterns

### Pattern Summary

| Pattern | Where Used | Purpose |
|---|---|---|
| **Clean Architecture** | Solution structure | Dependency inversion, testability |
| **Domain-Driven Design** | Domain layer | Business logic modeling |
| **CQRS** | Application layer | Separate read/write models |
| **Mediator** | Application layer (MediatR) | Decoupled use case dispatch |
| **Result/Railway** | All layers | Explicit success/failure propagation |
| **Specification** | Domain.Specifications | Encapsulated, composable query logic |
| **Repository** | Persistence layers | Aggregate persistence abstraction |
| **Unit of Work** | Infrastructure | Transactional consistency |
| **Pipeline/Chain of Responsibility** | Application behaviors | Cross-cutting concerns |
| **Composite** | EFRepository | Combines read + write repositories |
| **Strategy** | IErrorPolicy | Pluggable error handling |
| **Decorator** | Logging/Shadow executors | Transparent query observability |
| **Feature Flags** | PersistenceFeatureFlags | Safe incremental migration |
| **Value Object** | Domain layer | Immutable identity-less objects |
| **Domain Event** | Domain layer | Decoupled domain communication |
| **Aggregate Root** | Domain layer | Transactional/consistency boundary |
| **Idempotency** | Application layer | Duplicate command prevention |
| **Shadow Testing** | Infrastructure | Zero-risk pipeline migration |

---

## 12. Architecture Diagrams

### Request Flow (Command)

```
API Controller
  |
  v
MediatR.Send(CreateOrderCommand)
  |
  +--[1] ValidationBehavior
  |       |-- Runs FluentValidation validators
  |       |-- Short-circuits with Result.Invalid on failure
  |
  +--[2] AuthorizationBehavior
  |       |-- Runs IUseCaseAuthorizer<CreateOrderCommand>
  |       |-- Short-circuits with Result.Forbidden on failure
  |
  +--[3] LoggingBehavior
  |       |-- Logs "Handling CreateOrderCommand {@Request}"
  |       |-- Starts Stopwatch
  |
  +--[4] MetricsBehavior
  |       |-- Starts Stopwatch
  |
  +--[5] ExceptionHandlingBehavior
  |       |-- try { next() }
  |       |-- catch (DomainException) -> IErrorPolicy.HandleDomainException()
  |       |-- catch (Exception) -> IErrorPolicy.HandleException()
  |
  +--[6] IdempotencyBehavior (if IIdempotentCommand)
  |       |-- Check IIdempotencyStore for existing result
  |       |-- Return cached result if duplicate
  |
  +--[7] TransactionBehavior
  |       |-- Runs handler
  |       |-- On success: IUnitOfWork.CompleteAsync()
  |       |-- On failure: no commit
  |
  +--[H] CreateOrderCommandHandler.Handle()
          |-- Validate domain rules (AggregateRoot.Validate())
          |-- Create Order aggregate
          |-- Add domain events
          |-- Repository.AddAsync(order)
          |-- Return Result<OrderDto>.Created(dto)
```

### Request Flow (Query)

```
API Controller
  |
  v
MediatR.Send(GetOrdersQuery)
  |
  +--[1] ValidationBehavior
  +--[2] AuthorizationBehavior
  +--[3] LoggingBehavior
  +--[4] MetricsBehavior
  +--[5] ExceptionHandlingBehavior
  |
  +--[H] GetOrdersQueryHandler.Handle()
          |-- Build Specification
          |-- IReadRepository.ListAsync(specification)
          |-- Return Result<IEnumerable<OrderDto>>.Success(dtos)
```

*(No IdempotencyBehavior or TransactionBehavior for queries)*

### Layer Dependencies

```
  +---------------------------------------------------+
  |                    Consumer App                     |
  |  (API Controllers, gRPC, Background Services)     |
  +-------+-------------------+-------------------+---+
          |                   |                   |
          v                   v                   v
  +-------+-------+  +-------+-------+  +--------+------+
  | Provider.     |  | Provider.     |  | Persistence.  |
  | SqlServer     |  | SqlLite       |  | Mongo         |
  +-------+-------+  +-------+-------+  +--------+------+
          |                   |                   |
          v                   v                   |
  +-------+-------------------+-------+           |
  | Infrastructure.Persistence.EF     |           |
  | - EFRepository                    |           |
  | - UnitOfWork                      |           |
  | - MultiContextUnitOfWork          |           |
  | - CompiledQuery Engine            |           |
  | - Feature Flags / Observability   |           |
  +-------+---+-------------------+---+           |
          |   |                   |               |
          v   |                   v               |
  +-------+-+ |          +-------+--------+       |
  |TryCatch | |          |Persistence.    |       |
  +---------+ |          |Abstractions    |       |
              |          | - IRepository  |       |
              |          | - IUnitOfWork  |       |
              |          +-------+--------+       |
              |                  |                |
              |     +------------v------+         |
              |     |Domain.            |         |
              |     |Specifications     |         |
              |     +--------+----------+         |
              |              |                    |
              v              v                    v
  +-----------+--------------+--------------------+--+
  |                     Domain                       |
  |  Entities, Aggregates, Value Objects, Events     |
  |  Results, Errors, Validation, Services, Policies |
  +--------------------------------------------------+
```

---

## 13. Usage Examples

### Defining a Domain Entity

```csharp
// Value Object
public class Address : ValueObject
{
    public string Street { get; }
    public string City { get; }
    public string Country { get; }

    public Address(string street, string city, string country)
    {
        Street = street; City = city; Country = country;
    }

    protected override IEnumerable<object?> GetEqualityComponents()
    {
        yield return Street;
        yield return City;
        yield return Country;
    }
}

// Domain Event
public record OrderCreatedEvent : DomainEvent
{
    public Guid OrderId { get; init; }
    public string CustomerName { get; init; }

    public OrderCreatedEvent(Guid orderId, string customerName, EventMetadata metadata)
        : base(metadata)
    {
        OrderId = orderId;
        CustomerName = customerName;
    }
}

// Aggregate Root
public class Order : AggregateRoot<Guid>
{
    public string CustomerName { get; private set; }
    public Address ShippingAddress { get; private set; }
    public decimal Total { get; private set; }
    public OrderStatus Status { get; private set; }

    private Order(Guid id) : base(id) { }

    public static Order Create(string customerName, Address address, EventMetadata metadata)
    {
        var order = new Order(Guid.NewGuid())
        {
            CustomerName = customerName,
            ShippingAddress = address,
            Total = 0,
            Status = OrderStatus.Pending
        };

        // Self-validation
        order.Validator.Against
            .Null(customerName, nameof(CustomerName))
            .MinLength(customerName, 2, nameof(CustomerName));

        // Raise domain event
        order.AddDomainEvent(new OrderCreatedEvent(order.Id, customerName, metadata));

        return order;
    }
}
```

### Creating a Command (Write Use Case)

```csharp
// Command definition
public class CreateOrderCommand : Command<CreateOrderRequest, Result<OrderDto>>
{
    public CreateOrderCommand(CreateOrderRequest request) : base(request) { }
}

public record CreateOrderRequest(string CustomerName, string Street, string City, string Country);

// FluentValidation validator
public class CreateOrderCommandValidator : AbstractValidator<CreateOrderCommand>
{
    public CreateOrderCommandValidator()
    {
        RuleFor(x => x.Request!.CustomerName).NotEmpty().MinimumLength(2);
        RuleFor(x => x.Request!.Street).NotEmpty();
        RuleFor(x => x.Request!.City).NotEmpty();
    }
}

// Handler
public class CreateOrderHandler : IRequestHandler<CreateOrderCommand, Result<OrderDto>>
{
    private readonly IWriteRepository<Guid, Order> _repository;

    public CreateOrderHandler(IWriteRepository<Guid, Order> repository)
        => _repository = repository;

    public async Task<Result<OrderDto>> Handle(
        CreateOrderCommand command,
        CancellationToken cancellationToken)
    {
        var request = command.Request!;
        var address = new Address(request.Street, request.City, request.Country);
        var metadata = EventMetadata.Create(Guid.NewGuid().ToString());

        var order = Order.Create(request.CustomerName, address, metadata);

        // Check domain validation
        var validation = order.Validate();
        if (!validation.IsSuccess)
            return Result<OrderDto>.Invalid(validation.Errors.ToArray());

        var result = await _repository.AddAsync(order, cancellationToken);
        if (!result.IsSuccess)
            return Result<OrderDto>.Error(result.ErrorMessages.ToArray());

        return Result<OrderDto>.Created(OrderDto.FromDomain(order));
    }
}
```

### Creating a Query (Read Use Case)

```csharp
// Query definition
public class GetOrdersByStatusQuery : Query<OrderStatusFilter, Result<IEnumerable<OrderDto>>>
{
    public GetOrdersByStatusQuery(OrderStatusFilter filter) : base(filter) { }
}

// Handler using Specification
public class GetOrdersByStatusHandler
    : IRequestHandler<GetOrdersByStatusQuery, Result<IEnumerable<OrderDto>>>
{
    private readonly IReadRepository<Guid, Order> _repository;

    public async Task<Result<IEnumerable<OrderDto>>> Handle(
        GetOrdersByStatusQuery query,
        CancellationToken cancellationToken)
    {
        var spec = new Specification<Guid, Order>(o => o.Status == query.Request!.Status)
            .AddInclude(o => o.ShippingAddress)
            .OrderByDescending(o => o.CreateDate)
            .PagingPerPages(query.Request!.Page, query.Request!.PageSize)
            .AsNoTracking();

        var result = await _repository.ListAsync(spec, cancellationToken);

        return result.IsSuccess
            ? Result<IEnumerable<OrderDto>>.Success(result.Value!.Select(OrderDto.FromDomain))
            : Result<IEnumerable<OrderDto>>.Error(result.ErrorMessages.ToArray());
    }
}
```

### Registering Services

```csharp
// Program.cs / Startup.cs
var builder = WebApplication.CreateBuilder(args);

// Application layer
builder.Services.AddApplicationServices(options =>
{
    options.UseValidation = true;
    options.UseAuthorization = true;
    options.UseLogging = true;
    options.UseMetrics = true;
    options.UseIdempotency = true;
    options.UseTransaction = true;
});

// Persistence - EF Core with SQL Server
builder.Services.AddUnifiedPersistence<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("Default")));

// Compiled queries
builder.Services.AddCompiledQueriesPersistence(builder.Configuration);

// For multi-database scenarios:
builder.Services.AddTrackedDbContext<OrdersDbContext>(options =>
    options.UseSqlServer(connectionString1));
builder.Services.AddTrackedDbContext<InventoryDbContext>(options =>
    options.UseSqlServer(connectionString2));
builder.Services.AddMultiContextUnitOfWork();
```

### Idempotent Command

```csharp
public class ProcessPaymentCommand
    : Command<ProcessPaymentRequest, Result>,
      IIdempotentCommand
{
    public string IdempotencyKey => Request!.TransactionId;

    public ProcessPaymentCommand(ProcessPaymentRequest request) : base(request) { }
}
```

The `IdempotencyBehavior` will automatically check the `IIdempotencyStore` before executing. If the same `TransactionId` was already processed, the cached result is returned.

---

## Appendix: Package Versions & Targets

| Package | Version | Target |
|---|---|---|
| `Dsr.Architecture.Domain` | 1.0.6 | net10.0 |
| `Dsr.Architecture.Domain.Specifications` | 1.0.6 | net10.0 |
| `Dsr.Architecture.Application` | 1.0.6 | net10.0 |
| `Dsr.Architecture.Persistence.Abstractions` | 1.0.7 | net10.0 |
| `Dsr.Architecture.Infrastructure.Persistence.EntityFramework` | 1.0.5 | net10.0 |
| `Dsr.Architecture.TryCatch` | 1.0.0 | net10.0 |

### External Dependencies

| Dependency | Version | Used By |
|---|---|---|
| MediatR | 14.0.0 | Application |
| FluentValidation | 12.1.1 | Application |
| FluentValidation.DependencyInjectionExtensions | 12.1.1 | Application |
| Microsoft.Extensions.Logging.Abstractions | 10.0.3 | Application |
| Microsoft.EntityFrameworkCore.Relational | 10.0.3 | Infrastructure.EF |
| Newtonsoft.Json | - | TryCatch |

---

*Generated from source analysis of [DSR.Architecture](https://github.com/RockerInt/DSR.Architecture)*
