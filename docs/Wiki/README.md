# Dsr.Architecture — Deep Wiki & Framework Architecture Audit

> **Version:** 1.0 | **Date:** 2026-04-11 | **Audience:** Senior / Principal Engineers

Dsr.Architecture is an enterprise-grade .NET architectural framework implementing DDD, CQRS, Specification Pattern, multi-persistence strategies, distributed caching, and event sourcing. It is designed as a **reusable foundation** for building multiple systems — not a single application.

---

## Document Index

| # | Document | Summary |
|---|----------|---------|
| 01 | [Framework Overview](01-Framework-Overview.md) | Purpose, positioning, capabilities, and architectural styles |
| 02 | [Solution Structure](02-Solution-Structure.md) | Project graph, dependency analysis, layer classification |
| 03 | [Building Blocks](03-Building-Blocks.md) | Core abstractions, extension points, and consumer contracts |
| 04 | [Patterns Analysis](04-Patterns-Analysis.md) | DDD, CQRS, Specification, UoW, Repository — quality & consistency |
| 05 | [Execution Model](05-Execution-Model.md) | Command/Query pipelines, behaviors, end-to-end flows |
| 06 | [Data & Persistence](06-Data-Persistence.md) | EF Core, MongoDB, Dapper — abstraction quality & query optimization |
| 07 | [Cross-Cutting Concerns](07-Cross-Cutting.md) | Caching, observability, resilience, error handling |
| 08 | [Configuration & Feature Flags](08-Configuration.md) | Runtime toggles, pipeline options, safe migration flags |
| 09 | [Framework Boundaries](09-Boundaries.md) | Framework vs application boundary analysis |
| 10 | [Maturity Assessment](10-Maturity.md) | Stability classification, technical debt, incomplete features |
| 11 | [Architecture Audit](11-Architecture-Audit.md) | Strengths, weaknesses, anti-patterns, risk analysis, scoring |

---

## Quick Reference

```
Target Framework:  .NET 10
Core Packages:     12 NuGet packages
Persistence:       EF Core, MongoDB, Dapper
Caching:           Memory (L1) + Redis (L2) multi-layer
Pipeline:          MediatR with 7 configurable behaviors
Patterns:          DDD, CQRS, Specification, UoW, Result, Event Sourcing
```

---

## Architecture at a Glance

```mermaid
C4Context
    title Dsr.Architecture — System Context

    Person(consumer, "Consumer Application", "Any .NET application built on the framework")

    System_Boundary(framework, "Dsr.Architecture Framework") {
        System(domain, "Domain Layer", "Entities, Aggregates, Value Objects, Events, Result")
        System(specs, "Specifications", "Composable query definitions")
        System(app, "Application Layer", "CQRS pipeline, behaviors, use cases")
        System(abstractions, "Persistence Abstractions", "Repository & UoW contracts")
        System(ef, "EF Core Provider", "Compiled queries, shadow mode, circuit breaker")
        System(mongo, "MongoDB Provider", "Resilience, concurrency, outbox")
        System(dapper, "Dapper Provider", "SQL generation, multi-provider")
        System(caching, "Caching Infrastructure", "Multi-layer, Redis, warming")
        System(eventsourcing, "Event Sourcing", "Event store, snapshots, upcasting")
    }

    Rel(consumer, domain, "Extends")
    Rel(consumer, app, "Implements handlers")
    Rel(consumer, ef, "Registers")
    Rel(consumer, mongo, "Registers")
    Rel(consumer, dapper, "Registers")
    Rel(consumer, caching, "Configures")
```
