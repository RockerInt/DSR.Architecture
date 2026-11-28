# 01 — Framework Overview

## Purpose and Positioning

Dsr.Architecture is a **reusable architectural framework** for .NET 10 that provides opinionated building blocks for enterprise systems. It is not an application template or a starter kit — it is a set of NuGet packages that impose architectural constraints while remaining extensible.

The framework targets teams building **multiple systems** that need consistency across:
- Domain modeling (DDD)
- Command/Query separation (CQRS)
- Data access across heterogeneous stores
- Cross-cutting concerns (caching, resilience, observability)

## Supported Architectural Styles

| Style | Support Level | Implementation |
|-------|--------------|----------------|
| Domain-Driven Design | Full | Entity, AggregateRoot, ValueObject, DomainEvent, DomainService, DomainPolicy |
| CQRS | Full | ICommand / IQuery separation with distinct pipeline behaviors |
| Specification Pattern | Full | Composable, provider-agnostic query definitions with analytics |
| Event Sourcing | Contracts only | IEventStore, ISnapshotStore, IEventUpcaster — no concrete implementation |
| Repository + Unit of Work | Full | Three concrete providers (EF Core, MongoDB, Dapper) |
| Result Pattern | Full | Railway-oriented error handling across all layers |
| Multi-Persistence | Full | Single abstraction, three providers, swappable at DI level |

## Key Capabilities

### Domain Layer
- **Entity/Aggregate hierarchy** with dynamic and strongly-typed ID support
- **Value Objects** with component-based structural equality
- **Domain Events** as records with correlation/causation metadata
- **Fluent validation** with six extension categories (strings, numerics, dates, collections, etc.)
- **Result pattern** with 11 status codes, error lists, and pagination support

### Application Layer
- **MediatR-based pipeline** with 7 configurable behaviors
- **CQRS enforcement** — transactions apply only to commands
- **Pluggable concerns** — authorization, validation, idempotency, metrics, logging, error policy
- **Zero mandatory dependencies** — all behaviors are opt-in via `ApplicationPipelineOptions`

### Persistence Layer
- **Provider-agnostic repository contracts** (`IReadRepository`, `IWriteRepository`)
- **EF Core**: Compiled query engine with shape-based caching, complexity analysis, shadow migration mode, circuit breaker, validation mode
- **MongoDB**: Session-based transactions, Polly resilience, optimistic concurrency, outbox pattern, index initialization
- **Dapper**: Multi-provider SQL generation (SQL Server, PostgreSQL, SQLite), expression-to-SQL conversion

### Cross-Cutting
- **Multi-layer caching** (Memory L1 + Redis L2) with warming, versioning, distributed invalidation
- **Resilience** — circuit breakers, retries with backoff, fallbacks
- **Observability** — OpenTelemetry metrics, activity tracing, health checks
- **REST client abstraction** with Result-wrapped responses

## Differentiators

1. **Specification-driven persistence** — queries are defined once and translated to EF LINQ, MongoDB BSON, or Dapper SQL
2. **Safe migration infrastructure** — shadow mode allows running old and new query pipelines simultaneously with result comparison
3. **Production-grade EF Core engine** — compiled query caching, expression fingerprinting, complexity analysis, circuit breaking
4. **Multi-layer cache with resilience** — not just get/set, but versioning, warming, distributed invalidation, and circuit breakers
5. **Framework-level observability** — metrics and tracing built into persistence and caching, not bolted on

## Package Map

```mermaid
graph TD
    subgraph "Core"
        D[Dsr.Architecture.Domain]
        DS[Dsr.Architecture.Domain.Specifications]
        PA[Dsr.Architecture.Persistence.Abstractions]
    end

    subgraph "Application"
        APP[Dsr.Architecture.Application]
    end

    subgraph "Infrastructure"
        EF[Persistence.EntityFramework]
        MG[Persistence.Mongo]
        DP[Persistence.Dapper]
        CA[Infrastructure.Caching]
        PR[Infrastructure.Provider]
    end

    subgraph "Support"
        TC[TryCatch]
        UT[Utilities]
        ES[EventSourcing]
    end

    DS --> D
    PA --> DS
    APP --> D
    APP --> PA
    EF --> PA
    EF --> TC
    EF --> DS
    MG --> PA
    MG --> TC
    DP --> PA
    DP --> TC
    CA --> APP
    CA --> PA
    CA --> D
    CA --> DS
    PR --> D
    PR --> UT
    ES --> D
```

## Target Audience

- **Framework consumers**: Teams building .NET applications who want opinionated architecture out of the box
- **Framework contributors**: Engineers extending or maintaining Dsr.Architecture itself
- **Architects**: Technical leaders evaluating the framework for enterprise adoption
