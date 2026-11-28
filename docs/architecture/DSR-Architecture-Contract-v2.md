# DSR Architecture Contract v2

### Official Architectural Specification

**Status:** Draft – Proposed for v2  
**Applies to:** All Dsr.Architecture packages  

---

# 1. Purpose

This document defines the official architectural contract of DSR.Architecture.

It establishes:

- Core architectural principles
- Layer responsibilities
- Dependency rules
- Optional feature boundaries
- Evolution and versioning strategy
- Enterprise scalability model

This contract governs how DSR must evolve moving forward.

---

# 2. Vision

DSR.Architecture is a modular architectural framework designed to:

- Start simple (CRUD, monolith)
- Scale progressively (Modular Monolith, Microservices)
- Support Event-Driven Architecture (EDA)
- Optionally support Event Sourcing
- Maintain clean architecture principles
- Preserve domain purity
- Avoid unnecessary complexity for small projects

It must allow growth **without rewriting the domain**.

---

# 3. Core Architectural Principles

---

## 3.1 Domain First

The Domain layer is the heart of the system.

Rules:

- Domain must not depend on:
  - MediatR
  - EF Core
  - MongoDB
  - ASP.NET
  - Logging frameworks
  - Message brokers
  - Hosting environments
- Domain must contain:
  - Entities
  - Aggregate Roots
  - Value Objects
  - Domain Services
  - Domain Events
  - Specifications
  - Domain Exceptions
  - Invariant protection logic

---

## 3.2 Explicit Dependency Rule

Allowed dependency direction:

Application → Domain
Infrastructure → Application + Domain
Domain → (nothing external)

No other direction is permitted.

---

## 3.3 Opt-In Complexity

Advanced features must be optional and modular:

- Outbox
- Event Sourcing
- Distributed concerns
- Observability
- Advanced Specifications

Simple CRUD applications must not be forced to use them.

---

## 3.4 Evolution Without Rewrites

DSR must allow architectural growth without:

- Rewriting domain models
- Changing aggregate logic
- Refactoring core business rules

Architecture evolves. Domain remains stable.

---

## 3.5 Performance First

DSR must:

- Avoid heavy reflection
- Avoid runtime dynamic behavior
- Avoid unnecessary serialization
- Keep domain lightweight
- Ensure advanced features activate only when referenced

---

# 4. Layer Contracts

---

# 4.1 Domain Layer Contract  

**Package:** Dsr.Architecture.Domain

## Responsibilities

- Model business rules
- Enforce invariants
- Emit domain events
- Remain persistence-agnostic

---

## 4.1.1 Entities

Entities:

- Must have identity
- Must encapsulate state
- Must protect internal collections
- Must not expose setters unnecessarily

---

## 4.1.2 AggregateRoot

AggregateRoot must:

- Enforce invariants
- Control all state mutations
- Maintain a Version property (optimistic concurrency)
- Store DomainEvents internally
- Provide method to clear DomainEvents
- Prevent invalid transitions

AggregateRoot must NOT:

- Access repositories
- Access infrastructure services
- Dispatch events directly

---

## 4.1.3 Value Objects

Value Objects:

- Must be immutable
- Must implement structural equality
- Must encapsulate validation
- Must not expose mutable state

---

## 4.1.4 Domain Events

Each DomainEvent must include:

- EventId
- OccurredOnUtc
- EventVersion
- Metadata

Metadata must support:

- CorrelationId
- CausationId
- TraceId
- UserId (optional)
- TenantId (optional)

Domain events must remain infrastructure-agnostic.

---

## 4.1.5 Domain Services

Domain Services are used when:

- Logic does not belong to a specific aggregate
- Coordinating multiple aggregates
- Encapsulating domain policies

They must live in the Domain layer.

---

## 4.1.6 Specifications

Specifications represent reusable domain rules.

They must:

- Provide `Expression<Func<T, bool>>`
- Support `IsSatisfiedBy`
- Support AND / OR / NOT composition
- Not depend on EF Core or any ORM

Infrastructure may translate expressions for persistence.

---

## 4.1.7 Domain Exceptions

Domain exceptions are allowed only when:

- An invariant is broken internally
- An unexpected domain state occurs

Business validation errors should prefer Result-based patterns.

---

# 4.2 Application Layer Contract  

**Package:** Dsr.Architecture.Application

## Responsibilities

- Implement use cases
- Orchestrate domain operations
- Coordinate repositories
- Apply input validation
- Handle cross-cutting policies

Application must not contain business rules.

---

## 4.2.1 MediatR

MediatR usage is allowed but must not leak into the Domain layer.

Handlers represent use cases.

---

## 4.2.2 Validation

Use FluentValidation for:

- Input validation
- Command preconditions

Domain invariants remain inside Domain.

---

## 4.2.3 Error Handling

Application may use:

- TryCatch module
- Result pattern
- Centralized error policies

---

# 4.3 Infrastructure Layer Contract

Infrastructure must:

- Implement repository abstractions
- Translate domain constructs to persistence
- Manage transactions
- Adapt domain events for storage or messaging

Infrastructure must not:

- Contain business rules
- Modify domain logic
- Enforce domain invariants

---

## 4.3.1 Persistence

Supported implementations may include:

- SQL Server
- MongoDB
- SQLite

Each must comply with shared repository contracts.

---

# 5. Optional Modules

---

# 5.1 Outbox Module  

**Package:** Dsr.Architecture.Outbox

Purpose:

- Reliable event publication
- Eventual consistency
- Safe integration with external systems

Must:

- Store domain events transactionally
- Allow background dispatch
- Support batching and cleanup
- Remain optional

---

# 5.2 Event Sourcing Module  

**Package:** Dsr.Architecture.EventSourcing

Must provide:

- IEventStore
- ISnapshotStore
- IEventUpcaster
- Deterministic aggregate rehydration

Must not be required for CRUD-based systems.

---

# 5.3 Distributed Module  

**Package:** Dsr.Architecture.Distributed

Must provide abstractions for:

- Correlation propagation
- Idempotency
- Retry strategies
- Message metadata

Must not force a specific broker.

---

# 5.4 Observability Module  

**Package:** Dsr.Architecture.Observability

Must provide:

- Logging abstraction
- Metrics abstraction
- Tracing abstraction

Concrete providers must remain replaceable.

---

# 6. Growth Model

DSR supports progressive architectural maturity:

### Phase 0 – CRUD

Domain + Application + Persistence

### Phase 1 – Clean Monolith

Add Specifications + Domain Events

### Phase 2 – Consistency

Add Outbox

### Phase 3 – Modular Monolith

Add internal event bus

### Phase 4 – Distributed

Add Distributed module

### Phase 5 – Event Sourcing

Add EventSourcing module

Each phase must not break the previous one.

---

# 7. Versioning Policy

DSR follows Semantic Versioning:

- Patch → Bug fixes
- Minor → Backward-compatible features
- Major → Breaking changes

Breaking changes require:

- Migration documentation
- Clear deprecation policy
- Versioned release notes

---

# 8. Naming & Namespaces

All namespaces must follow:

Dsr.Architecture.<Layer>.<Concern>

Examples:

Dsr.Architecture.Domain.Aggregates
Dsr.Architecture.Domain.Specifications
Dsr.Architecture.Outbox
Dsr.Architecture.EventSourcing

---

# 9. Governance

All future features must comply with this contract.

No feature may:

- Violate dependency direction
- Pollute domain with infrastructure concerns
- Force complexity on simple projects
- Introduce hidden coupling

---

# 10. Summary

DSR.Architecture v2 is defined as:

A modular, enterprise-ready, domain-first architectural framework  
that scales from simple CRUD systems to distributed event-driven systems  
without rewriting the core domain.

---

**End of Document**
