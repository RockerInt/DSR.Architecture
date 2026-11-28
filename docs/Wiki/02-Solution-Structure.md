# 02 — Solution & Project Structure

## Project Inventory

The solution contains **12 source projects** and **3 test projects**, all targeting **.NET 10**.

| Project | Classification | Version | Role |
|---------|---------------|---------|------|
| `Dsr.Architecture.Domain` | **Core** | 1.0.6 | Entities, Aggregates, ValueObjects, Events, Result, Validation |
| `Dsr.Architecture.Domain.Specifications` | **Core** | 1.0.5 | Specification pattern, analytics, aggregation definitions |
| `Dsr.Architecture.Persistence.Abstractions` | **Abstractions** | 1.0.7 | Repository and UoW contracts |
| `Dsr.Architecture.Application` | **Application** | 1.0.6 | CQRS pipeline, behaviors, use case contracts |
| `Dsr.Architecture.EventSourcing` | **Abstractions** | 1.0.0 | Event sourcing contracts (no implementation) |
| `Dsr.Architecture.Infrastructure.Persistence.EntityFramework` | **Infrastructure** | 1.0.5 | EF Core provider with compiled queries and observability |
| `Dsr.Architecture.Infrastructure.Persistence.Mongo` | **Infrastructure** | 1.0.7 | MongoDB provider with resilience and outbox |
| `Dsr.Architecture.Infrastructure.Persistence.Dapper` | **Infrastructure** | 1.0.0 | Dapper provider with multi-DB SQL generation |
| `Dsr.Architecture.Infrastructure.Caching` | **Infrastructure** | 1.0.0 | Multi-layer caching with Redis and warming |
| `Dsr.Architecture.Infrastructure.Provider` | **Infrastructure** | 1.0.4 | REST client abstraction |
| `Dsr.Architecture.TryCatch` | **Support** | 1.0.0 | Fluent async exception handling |
| `Dsr.Architecture.Utilities` | **Support** | 1.0.5 | Type inspection, HTTP helpers, cloning |

## Dependency Graph

```mermaid
graph BT
    %% Layer 0 - Foundation (no internal deps)
    D["Domain<br/>v1.0.6"]
    TC["TryCatch<br/>v1.0.0"]
    UT["Utilities<br/>v1.0.5"]

    %% Layer 1
    DS["Domain.Specifications<br/>v1.0.5"] --> D
    ES["EventSourcing<br/>v1.0.0"] --> D
    PR["Infrastructure.Provider<br/>v1.0.4"] --> D
    PR --> UT

    %% Layer 2
    PA["Persistence.Abstractions<br/>v1.0.7"] --> DS

    %% Layer 3 - Application
    APP["Application<br/>v1.0.6"] --> D
    APP --> PA

    %% Layer 4 - Infrastructure
    EF["Persistence.EF<br/>v1.0.5"] --> PA
    EF --> TC
    EF -.->|project ref| DS
    MG["Persistence.Mongo<br/>v1.0.7"] --> PA
    MG --> TC
    DP["Persistence.Dapper<br/>v1.0.0"] --> PA
    DP --> TC
    CA["Infrastructure.Caching<br/>v1.0.0"] --> APP
    CA --> PA
    CA --> D
    CA --> DS

    %% Styling
    classDef core fill:#4a9eff,color:white
    classDef app fill:#ff9f43,color:white
    classDef infra fill:#26de81,color:white
    classDef support fill:#a55eea,color:white

    class D,DS,PA core
    class APP app
    class EF,MG,DP,CA,PR infra
    class TC,UT,ES support
```

## Layer Analysis

### Layer 0 — Foundation (Zero Internal Dependencies)

| Project | External Dependencies | Assessment |
|---------|----------------------|------------|
| `Domain` | None | Clean. Zero external packages. |
| `TryCatch` | Newtonsoft.Json 13.0.4 | Newtonsoft dependency for a try-catch utility is surprising — appears unused in core logic. |
| `Utilities` | MongoDB.Bson 3.6.0, Newtonsoft.Json 13.0.4 | **Layer violation**: MongoDB.Bson in a general utility package leaks infrastructure concerns. |

### Layer 1 — Core Abstractions

| Project | Assessment |
|---------|------------|
| `Domain.Specifications` | **Issue**: References `Microsoft.EntityFrameworkCore` 10.0.3 directly. This is a **layer violation** — a domain-level specification package should not depend on an ORM. The dependency exists because aggregation specs use `EntityFrameworkQueryableExtensions.SumAsync` etc. |
| `EventSourcing` | Clean. Only depends on Domain. |
| `Infrastructure.Provider` | Clean dependency chain (Domain + Utilities). |

### Layer 2 — Persistence Abstractions

`Persistence.Abstractions` depends only on `Domain.Specifications` — correct.

### Layer 3 — Application

`Application` depends on Domain and Persistence.Abstractions — correct dependency direction.

### Layer 4 — Infrastructure

| Project | Assessment |
|---------|------------|
| `Persistence.EF` | Has a **project reference** to `Domain.Specifications` alongside the NuGet reference via `Persistence.Abstractions`. This creates a dual-path dependency. |
| `Persistence.Mongo` | Clean. NuGet-only references. |
| `Persistence.Dapper` | Clean. NuGet-only references. |
| `Infrastructure.Caching` | Depends on `Application`, `Persistence.Abstractions`, `Domain`, and `Domain.Specifications`. The dependency on `Application` is noteworthy — it couples caching to the application layer. |

## Dependency Direction Correctness

```mermaid
graph LR
    subgraph "CORRECT flow"
        direction LR
        Core["Core/Domain"] --> Abs["Abstractions"] --> App["Application"] --> Infra["Infrastructure"]
    end
```

**Violations detected:**

1. **`Domain.Specifications` → EF Core**: Domain-level package depends on infrastructure ORM.
2. **`Utilities` → MongoDB.Bson**: Support package depends on database driver.
3. **`Infrastructure.Caching` → Application**: Infrastructure depends on application layer (inverted). Standard clean architecture has Application depend on Infrastructure abstractions, not the other way around.

## Cyclic Dependencies

No cyclic dependencies detected. The graph is a valid DAG.

## NuGet vs Project References

| Reference Type | From | To | Issue |
|---------------|------|-----|-------|
| NuGet | All infra projects | Core packages | Correct for framework distribution |
| **Project ref** | `Persistence.EF` | `Domain.Specifications` | Creates a dual-path dependency — same package reached via NuGet (through Abstractions) AND project reference. This can cause version conflicts at build time. |
| **Project ref** | `Infrastructure.Caching` | `Application`, `Domain`, etc. | Multiple project references while other packages use NuGet references — inconsistent distribution strategy. |

## Test Project Coverage

| Test Project | Covers | Frameworks Used |
|-------------|--------|-----------------|
| `Caching.Tests` | Caching infrastructure | xUnit, NSubstitute, FluentAssertions |
| `Persistence.EntityFramework.Tests` | EF Core provider | xUnit, NSubstitute, EF InMemory |
| `Persistence.Mongo.Tests` | MongoDB provider | xUnit, NSubstitute, FluentAssertions, Testcontainers |

**Missing test coverage:**
- Domain (no tests)
- Domain.Specifications (no tests)
- Application (no tests)
- Persistence.Abstractions (no tests)
- Dapper provider (no tests)
- TryCatch (no tests)
- Utilities (no tests)
- EventSourcing (no tests)
- Infrastructure.Provider (no tests)

Only **3 of 12** source projects have test coverage.

## Versioning Strategy

Packages are versioned independently (Domain at 1.0.6, Specifications at 1.0.5, etc.). This is appropriate for a multi-package framework but requires careful cross-version compatibility management. No `Directory.Build.props` or centralized version management was observed.
