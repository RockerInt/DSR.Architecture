# DSR.Architecture

> A modular, enterprise-grade .NET architecture framework built on **Clean Architecture** and **Domain-Driven Design (DDD)** principles.

DSR.Architecture provides a production-ready foundation for building scalable, maintainable, and resilient enterprise systems. It standardizes architectural decisions across teams, reduces boilerplate, and accelerates development while preserving strict separation of concerns.

This framework is suitable for:

- Enterprise APIs
- Modular monoliths
- Microservices
- Event-driven systems
- Domain-centric applications

---

![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.Domain?style=flat-square&label=Nuget%20Domain)
![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.Application?style=flat-square&label=Nuget%20Application)
![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.Persistence.Abstractions?style=flat-square&label=Nuget%20Persistence.Abstractions)
![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.Domain.Specifications?style=flat-square&label=Nuget%20Domain.Specifications)
![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.EventSourcing?style=flat-square&label=Nuget%20EventSourcing)
![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.Infrastructure.Persistence.EntityFramework?style=flat-square&label=Nuget%20Persistence.EntityFramework)
![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.Infrastructure.Persistence.Dapper?style=flat-square&label=Nuget%20Persistence.Dapper)
![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.Infrastructure.Persistence.Mongo?style=flat-square&label=Nuget%20Persistence.Mongo)
![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.Infrastructure.Caching?style=flat-square&label=Nuget%20Infrastructure.Caching)
![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.Infrastructure.Provider?style=flat-square&label=Nuget%20Infrastructure.Provider)
![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.TryCatch?style=flat-square&label=Nuget%20TryCatch)
![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.Utilities?style=flat-square&label=Nuget%20Utilities)
![License](https://img.shields.io/github/license/RockerInt/DSR.Architecture?style=flat-square)

---

## Executive Summary

Modern enterprise systems demand:

- Clear architectural boundaries
- Long-term maintainability
- Technology flexibility
- Testability at every layer
- Reliable event handling
- Consistent cross-cutting behavior

DSR.Architecture delivers these capabilities through a modular, layered design that enforces architectural discipline without sacrificing developer productivity.

---

## Architectural Principles

DSR.Architecture is built around the following principles:

### 1. Clean Architecture

Strict dependency rule:

>Domain ↑ Application ↑ Infrastructure

- Domain has zero external dependencies.
- Application orchestrates use cases.
- Infrastructure implements technical concerns.

### 2. Domain-Driven Design (DDD)

- Entities
- Value Objects
- Aggregates
- Domain Events
- Repository Abstractions
- Specification Pattern
- Result Pattern

### 3. Technology-Agnostic Core

Business logic remains independent from:

- Databases
- ORMs
- Web frameworks
- Messaging systems
- External providers

### 4. Replaceable Infrastructure

Switch between:

- SQL Server
- SQLite
- MongoDB
- Event Store implementations

With minimal impact on core layers.

---

## Solution Structure

Build the solution:

```bash
dotnet build src/Dsr.Architecture.sln
```

## Projects Overview

| Layer                 | Project                                                        | Responsibility                                                                          |
| --------------------- | -------------------------------------------------------------- | --------------------------------------------------------------------------------------- |
| **Domain**            | `Dsr.Architecture.Domain`                                      | Core business model, aggregates, value objects, domain events, validation, result types |
| **Domain**            | `Dsr.Architecture.Domain.Specifications`                       | Specification pattern for composable queries and analytics                              |
| **Domain**            | `Dsr.Architecture.EventSourcing`                               | Event store abstractions and event-sourced repository support                           |
| **Application**       | `Dsr.Architecture.Application`                                 | Use cases, orchestration, pipeline behaviors, validation, logging                       |
| **Abstractions**      | `Dsr.Architecture.Persistence.Abstractions`                    | Repository interfaces, Unit of Work, and persistence contracts                          |
| **Infrastructure**    | `Dsr.Architecture.Infrastructure.Persistence.EntityFramework`  | EF Core integration with auto-compiled queries, feature-flag pipeline migration          |
| **Infrastructure**    | `Dsr.Architecture.Infrastructure.Persistence.Dapper`           | Lightweight, high-performance SQL repositories                                          |
| **Infrastructure**    | `Dsr.Architecture.Infrastructure.Persistence.Mongo`            | MongoDB implementation with specification support                                       |
| **Infrastructure**    | `Dsr.Architecture.Infrastructure.Caching`                       | Multi-layer (L1 Memory + L2 Redis) distributed caching platform                         |
| **Infrastructure**    | `Dsr.Architecture.Infrastructure.Provider`                     | REST client abstractions                                                                |
| **Utilities**         | `Dsr.Architecture.Utilities`                                   | HTTP, JSON, and general-purpose helpers                                                 |
| **Utilities**         | `Dsr.Architecture.TryCatch`                                    | Fluent error handling abstraction                                                       |

---

## Core Capabilities

### Domain Modeling

- Rich domain entities and aggregates
- Value objects with structural equality
- Encapsulated invariants
- Explicit result handling (`Result<T>`)
- Domain event dispatching
- Specification pattern for composable queries

### Persistence

- Repository pattern with specification support
- Unit of Work with transaction management
- **Entity Framework Core** — auto-compiled queries, multi-context UoW, analytics, feature-flag pipeline migration (shadow mode → canary → production)
- **Dapper** — high-performance SQL, provider-aware (SQL Server, PostgreSQL, SQLite, MySQL)
- **MongoDB** — native aggregation pipelines, BSON mapping
- **Persistence Abstractions** — replaceable interfaces decoupled from any ORM

### Caching

- Multi-layer: L1 (Memory) + L2 (Redis) with coordination
- Distributed invalidation via Redis Pub/Sub
- Cache versioning for deployment-safe invalidation
- Circuit breaker, retry, and fallback resilience
- Startup and scheduled cache warming
- OpenTelemetry metrics and distributed tracing
- Transparent repository decorator integration
- Named cache profiles (`ShortLived`, `Aggressive`, `Analytics`, etc.)

### Event-Driven

- Event sourcing abstractions (`IEventStore`, `IEventSourcedRepository`)
- Optimistic concurrency via aggregate version tracking
- Domain event publishing

### Cross-Cutting Concerns

- Centralized exception handling
- Validation pipelines (FluentValidation)
- Logging and performance behaviors
- HTTP utilities and JSON helpers
- Fluent try/catch abstraction

---

## Why DSR.Architecture?

### Consistency Across Teams

Enforces architectural standards across multiple projects.

### Reduced Boilerplate

Reusable abstractions eliminate repetitive setup.

### Long-Term Maintainability

Clear boundaries simplify onboarding and refactoring.

### Production-Ready Patterns

Includes battle-tested enterprise patterns:

- Specification
- Unit of Work
- Outbox
- Event Sourcing
- Result Pattern

---

## Getting Started

### Clone the Repository

```bash
git clone https://github.com/RockerInt/DSR.Architecture.git
cd DSR.Architecture
```

### Restore & Build

```bash
dotnet restore
dotnet build src/Dsr.Architecture.sln
```

### Run Tests

```bash
dotnet test
```

### EF Core Pipeline Tests

The EF Core specification pipeline has a dedicated test suite:

```bash
dotnet test tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj
```

10 tests covering: list queries, filtering, paging, cardinality enforcement, scalar aggregation, and canary pipeline.

### Install via NuGet (when published)

```bash
dotnet add package Dsr.Architecture.Domain
dotnet add package Dsr.Architecture.Application
dotnet add package Dsr.Architecture.Infrastructure.Persistence.EntityFramework
```

---

## Recommended Usage

DSR.Architecture is intended to serve as:

- A foundation for enterprise APIs
- A base template for microservices
- A shared architecture package across company solutions
- A domain-centric starting point for new systems

---

## Roadmap

- Additional messaging provider integrations
- Extended event sourcing adapters
- Improved observability integrations
- Advanced resilience behaviors

---

## Contributing

Contributions are welcome.

Please:

1. Open an issue to discuss significant changes.
2. Follow existing architectural patterns.
3. Include tests for new functionality.
4. Submit a pull request.

[GitHub](https://github.com/RockerInt/DSR.Architecture).

---

## License

Licensed under the MIT License.
See `LICENSE` for details.

---

## Author

Jonathan Jimenez

---

**DSR.Architecture**
Enterprise-ready foundations for serious .NET systems.
