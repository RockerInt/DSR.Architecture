# EF Refactor Plan v9.0 — Modular, AI-First, Self-Validating Framework

> **Evolution of:** [v8.0](./EF-Refactor-Plan8.md) (Runtime Truth & Query Safety Layer)
> **Based on:** [v3.0–v8.0](./EF-Refactor-Plan3.md), [Project Review](./EF-Project-Review.md)
> **Focus:** Modular architecture, AI-first API design, progressive self-validation, composable capability packs
> **Audience:** CTO, Tech Leads, AI Agent developers, Senior Engineers
> **Design principle:** *"Simple to start, impossible to misuse, powerful when needed"*

---

## Table of Contents

1. [Executive Summary](#1-executive-summary)
2. [Architecture Overview](#2-architecture-overview)
3. [Modular Capability Packs](#3-modular-capability-packs)
4. [Framework Modes](#4-framework-modes)
5. [AI-First API Design](#5-ai-first-api-design)
6. [Spec Base Class — The Golden Path](#6-spec-base-class--the-golden-path)
7. [Repository & Query Evaluator](#7-repository--query-evaluator)
8. [Auto-Inferred Query Contracts](#8-auto-inferred-query-contracts)
9. [Fail-Safe Defaults](#9-fail-safe-defaults)
10. [Self-Describing Specifications](#10-self-describing-specifications)
11. [Query Cost Observability](#11-query-cost-observability)
12. [Runtime Truth Verifier](#12-runtime-truth-verifier)
13. [Data Drift Detection](#13-data-drift-detection)
14. [DI Extensions & Wiring](#14-di-extensions--wiring)
15. [Folder Structure](#15-folder-structure)
16. [Usage Examples — All Modes](#16-usage-examples--all-modes)
17. [Migration from Current Codebase](#17-migration-from-current-codebase)
18. [Implementation Roadmap](#18-implementation-roadmap)

---

## 1. Executive Summary

Plans v3–v8 built an increasingly powerful but also increasingly complex system. The specification pattern, compiled queries, shadow executors, circuit breakers, truth verifiers, and governance layers all exist — but they grew organically, creating a framework that is hard to adopt incrementally and difficult for AI agents to use correctly.

**This plan redesigns the public API surface** while preserving internal capabilities. The core insight:

> The framework's power should be invisible to basic users. A developer (or AI agent) writing their first specification should face **zero friction**. Advanced capabilities should activate progressively, never leak into the simple path, and compose without configuration.

### What Changes

| Aspect | Before (v3–v8) | After (v9) |
| --- | --- | --- |
| Entry point | Multiple `Add*Persistence` methods, feature flags, manual wiring | Single `services.AddDsrFramework(mode)` |
| Spec API | `Specification<TId, TAggregate>` with verbose generics | `Spec<T>` alias + simplified builder |
| Contracts | Manual `IContractedSpecification` implementation | Auto-inferred from spec shape, optional override |
| Safety defaults | Opt-in `AsNoTracking()`, no default limit | `AsNoTracking` default, auto `Take(1000)`, timeout |
| Observability | Separate interceptor registration | Built into mode, zero config |
| Verification | Complex wiring of truth verifier + strategies | Single toggle in mode, simplified to one strategy |
| AI usability | Deep generic nesting, many paths to the same result | One golden path, predictable naming, self-describing |

### What Stays the Same

- The `Specification<TId, TAggregate>` base class remains (backward compatible)
- `IReadRepository` / `IWriteRepository` / `IRepository` interfaces remain
- `Result<T>` return types remain
- EF Core infrastructure (UnitOfWork, DbContext management) remains
- All internal decorators, strategies, and interceptors remain

---

## 2. Architecture Overview

```
┌─────────────────────────────────────────────────────────────────────┐
│                        Consumer Code                                │
│  var orders = await repo.ListAsync(new ActiveOrdersSpec(customerId));│
└────────────────────────────┬────────────────────────────────────────┘
                             │
                    ┌────────▼────────┐
                    │   Repository    │  ◄── IReadRepository<TId, T>
                    │   (unchanged)   │
                    └────────┬────────┘
                             │
              ┌──────────────▼──────────────┐
              │    Specification Evaluator   │  ◄── Applies spec to IQueryable
              │    + Fail-Safe Guard         │      Enforces defaults
              └──────────────┬──────────────┘
                             │
         ┌───────────────────┼───────────────────┐
         │                   │                   │
    ┌────▼────┐      ┌──────▼──────┐     ┌──────▼──────┐
    │  CORE   │      │ OBSERV.     │     │  SAFETY     │
    │         │      │ PACK        │     │  PACK       │
    │ • Spec  │      │ • Cost      │     │ • Truth     │
    │ • Eval  │      │   Intercept │     │   Verifier  │
    │ • Repo  │      │ • OTel      │     │ • Contract  │
    │ • UoW   │      │   Metrics   │     │   Validator │
    └─────────┘      └─────────────┘     └─────────────┘
                                                │
                                         ┌──────▼──────┐
                                         │ GOVERNANCE  │
                                         │ PACK        │
                                         │ • Drift     │
                                         │   Detector  │
                                         │ • Cost      │
                                         │   Budgets   │
                                         │ • Impact    │
                                         │   Analysis  │
                                         └─────────────┘
```

**Key architectural decision:** Each pack is a separate assembly (NuGet package). The Core pack has zero references to observability, safety, or governance. Packs extend Core through decorators and interceptors registered at DI time — no conditional compilation, no `#if` directives.

---

## 3. Modular Capability Packs

### 3.1 Core Pack (Always Present, Always Minimal)

**Assembly:** `Dsr.Architecture.Infrastructure.Persistence.EntityFramework`

Contains:

| Component | Purpose |
| --- | --- |
| `Spec<T>` | Simplified specification base class (alias over `Specification<TId, TAggregate>`) |
| `Specification<TId, TAggregate>` | Full generic specification (backward compat) |
| `ISpecificationEvaluator` | Applies specification to `IQueryable<T>` |
| `SpecificationEvaluator` | Default evaluator implementation |
| `FailSafeGuard` | Applies default limits, timeout, no-tracking |
| `ReadEFRepository<TContext, TId, T>` | Read-only repository |
| `WriteEFRepository<TContext, TId, T>` | Write-only repository |
| `EFRepository<TContext, TId, T>` | Composite repository |
| `UnitOfWork<TContext>` | Single-context UoW |
| `MultiContextUnitOfWork` | Multi-context transactional UoW |

**Zero runtime verification. Zero telemetry. Zero background services.**

The Core pack is what ships when you write `services.AddDsrFramework(FrameworkMode.Simple)`.

### 3.2 Observability Pack (Opt-In)

**Assembly:** `Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability`

**References:** Core pack only.

Contains:

| Component | Purpose |
| --- | --- |
| `QueryCostInterceptor` | EF `DbCommandInterceptor` capturing duration + rows |
| `SpecificationTelemetry` | OpenTelemetry counters per spec type |
| `QueryCostSnapshot` | Metric record type |

**Strict rules:**
- Read-only observation — never modifies queries
- No blocking — all metric recording is synchronous counters/histograms (no async overhead)
- No external dependencies beyond `System.Diagnostics` and `OpenTelemetry.Api`

### 3.3 Safety Pack (Opt-In)

**Assembly:** `Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Safety`

**References:** Core pack + Observability pack.

Contains:

| Component | Purpose |
| --- | --- |
| `RuntimeTruthVerifier` | Sampling-based re-execution (fire-and-forget) |
| `ContractValidator` | Validates results against inferred or explicit contracts |
| `ContractInferenceEngine` | Auto-infers contracts from spec shape |
| `QueryContract` | Contract definition record |
| `IMismatchStore` | Mismatch logging abstraction |

**Strict rules:**
- Never blocks the main query path
- Circuit breaker with max concurrency
- All verification queries use `AsNoTracking`

### 3.4 Governance Pack (Opt-In)

**Assembly:** `Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Governance`

**References:** Core + Observability + Safety packs.

Contains:

| Component | Purpose |
| --- | --- |
| `DataDriftDetector` | `BackgroundService` monitoring data distribution |
| `CostBudgetEnforcer` | Logs/alerts when query costs exceed budgets |
| `SpecImpactAnalyzer` | Roslyn analyzer design for CI gates (DSR101/DSR102) |
| `DriftBaseline` | Baseline capture and comparison |
| Fitness functions | FF-008 (cost regression), FF-009 (contract coverage) |

---

## 4. Framework Modes

### 4.1 Single Entry Point

```csharp
// The ONLY method consumers need to know
services.AddDsrFramework<MyDbContext>(FrameworkMode.Simple);
```

### 4.2 Mode Definitions

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework;

/// <summary>
/// Defines the operational mode for the DSR persistence framework.
/// Each mode activates a specific combination of capability packs.
/// </summary>
public enum FrameworkMode
{
    /// <summary>
    /// Core only. Specification pattern + EF repository + fail-safe defaults.
    /// No telemetry, no verification, no background services.
    /// Best for: Simple apps, prototypes, microservices with external observability.
    /// </summary>
    Simple,

    /// <summary>
    /// Core + Observability + Safety (low sampling).
    /// Query cost tracking via OpenTelemetry. Runtime truth verification at 1% sampling.
    /// Auto-inferred contracts with non-blocking validation.
    /// Best for: Production services that need observability without governance overhead.
    /// </summary>
    ProductionSafe,

    /// <summary>
    /// All packs enabled. Core + Observability + Safety + Governance.
    /// Full data drift detection, cost budgets, specification impact analysis.
    /// Best for: Critical services, platform teams, regulated environments.
    /// </summary>
    Governed
}
```

### 4.3 What Each Mode Activates

| Component | Simple | ProductionSafe | Governed |
| --- | --- | --- | --- |
| `Spec<T>` + evaluator | Yes | Yes | Yes |
| `FailSafeGuard` (default limits) | Yes | Yes | Yes |
| Repository + UoW | Yes | Yes | Yes |
| `QueryCostInterceptor` | — | Yes | Yes |
| OpenTelemetry metrics | — | Yes | Yes |
| `RuntimeTruthVerifier` | — | 1% sampling | 5% sampling |
| `ContractInferenceEngine` | — | Yes | Yes |
| `ContractValidator` | — | Non-blocking | Non-blocking |
| `DataDriftDetector` | — | — | Yes (6h interval) |
| `CostBudgetEnforcer` | — | — | Yes |
| `SpecImpactAnalyzer` (CI) | — | — | Yes |
| Fitness functions | — | — | Yes |

### 4.4 Mode Configuration Override

```csharp
// Override specific settings within a mode
services.AddDsrFramework<MyDbContext>(FrameworkMode.ProductionSafe, options =>
{
    options.DefaultMaxResults = 500;           // Override default Take limit
    options.TruthVerification.SampleRate = 0.05; // 5% instead of 1%
    options.TruthVerification.MaxConcurrency = 5;
    options.Observability.MeterName = "MyApp.Persistence";
});
```

---

## 5. AI-First API Design

### 5.1 Design Principles

The API is designed for consumers who may be:
- **Human developers** using IntelliSense
- **AI agents** (Claude Code, Copilot) generating code from natural language
- **Code generators** producing specifications from OpenAPI or domain models

**Constraints enforced in the public API:**

| Principle | Implementation |
| --- | --- |
| Minimal surface | One base class (`Spec<T>`), one repository interface, one entry point |
| Predictable naming | `Where`, `OrderBy`, `Take`, `Include` — matches LINQ vocabulary |
| Hard to misuse | No `null` return from repository (always `Result<T>`), fail-safe defaults |
| Convention over config | `AsNoTracking` by default, auto-limit, auto-timeout |
| Self-documenting | `spec.Describe()` returns human/AI-readable description |
| No boilerplate | Zero interfaces required for basic usage |

### 5.2 API Surface Comparison

```
BEFORE (v8):
  class MySpec : Specification<Guid, Order>     // 2 generic params
  {
      MySpec(Guid id) : base(o => o.CustomerId == id)  // Constructor criteria
      {
          ApplyOrder(o => o.CreatedAt);                  // Verbose method name
          ApplyPaging(0, 100);                           // Explicit skip
      }
  }

AFTER (v9):
  class MySpec : Spec<Order>                     // 1 generic param (TId inferred)
  {
      MySpec(Guid id)
      {
          Where(o => o.CustomerId == id);        // Familiar LINQ name
          OrderBy(o => o.CreatedAt);             // Familiar LINQ name
          Take(100);                             // Direct, minimal
      }
  }
```

### 5.3 What an AI Agent Needs to Know

An AI generating a specification needs exactly this knowledge:

1. Inherit from `Spec<TEntity>` where `TEntity` is the domain aggregate
2. In the constructor, use fluent methods: `Where()`, `OrderBy()`, `OrderByDescending()`, `Include()`, `Take()`, `Skip()`
3. Pass the spec to `repository.ListAsync(spec)` or `repository.GetAsync(spec)`
4. Results come back as `Result<T>` — check `result.IsSuccess`

**That's it.** No interfaces to implement, no contracts to define, no modes to configure.

---

## 6. Spec Base Class — The Golden Path

### 6.1 The Simplified `Spec<T>` Base Class

```csharp
namespace Dsr.Architecture.Domain.Specifications;

using System.Linq.Expressions;
using System.Text;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Enums;

/// <summary>
/// Simplified specification base class for the golden path.
/// Infers TId from the entity's IAggregateRoot implementation.
///
/// Usage:
///   public class ActiveOrdersSpec : Spec&lt;Order&gt;
///   {
///       public ActiveOrdersSpec(Guid customerId)
///       {
///           Where(o => o.CustomerId == customerId);
///           Where(o => o.IsActive);
///           OrderByDescending(o => o.CreatedAt);
///           Take(100);
///       }
///   }
/// </summary>
/// <typeparam name="T">The aggregate root type.</typeparam>
public class Spec<T> : Specification<Guid, T>
    where T : class, IAggregateRoot<Guid>
{
    /// <summary>
    /// Adds a filter criterion. Multiple Where() calls are combined with AND.
    /// </summary>
    public new Spec<T> Where(Expression<Func<T, bool>> criteria)
    {
        if (Criteria is null)
        {
            Criteria = criteria;
        }
        else
        {
            // Combine with AND — multiple Where() calls accumulate
            Criteria = Criteria.And(criteria);
        }
        return this;
    }

    /// <summary>
    /// Adds an eager-loading include for a navigation property.
    /// </summary>
    public new Spec<T> Include(Expression<Func<T, object>> include)
    {
        Includes.Add(include);
        return this;
    }

    /// <summary>
    /// Adds an eager-loading include by navigation property name (for deep paths).
    /// </summary>
    public Spec<T> Include(string navigationPath)
    {
        IncludeStrings.Add(navigationPath);
        return this;
    }

    /// <summary>
    /// Sets ascending ordering.
    /// </summary>
    public new Spec<T> OrderBy(Expression<Func<T, object>> orderBy)
    {
        OrderByExpression = orderBy;
        return this;
    }

    /// <summary>
    /// Sets descending ordering.
    /// </summary>
    public new Spec<T> OrderByDescending(Expression<Func<T, object>> orderByDesc)
    {
        OrderByDescendingExpression = orderByDesc;
        return this;
    }

    /// <summary>
    /// Limits the number of results returned.
    /// </summary>
    public Spec<T> Take(int count)
    {
        base.Take = count;
        return this;
    }

    /// <summary>
    /// Skips a number of results (for pagination).
    /// </summary>
    public Spec<T> Skip(int count)
    {
        base.Skip = count;
        return this;
    }

    /// <summary>
    /// Applies page-based pagination. Pages are 1-based.
    /// </summary>
    public Spec<T> Page(int pageNumber, int pageSize)
    {
        base.Skip = (pageNumber - 1) * pageSize;
        base.Take = pageSize;
        return this;
    }

    /// <summary>
    /// Enables split query mode (useful for includes with large result sets).
    /// </summary>
    public new Spec<T> AsSplitQuery()
    {
        SplitQuery = true;
        return this;
    }

    /// <summary>
    /// Enables change tracking (disabled by default for performance).
    /// Only use when you intend to modify returned entities.
    /// </summary>
    public Spec<T> AsTracking()
    {
        NoTracking = false;
        return this;
    }

    /// <summary>
    /// Declares that this spec should return exactly one result.
    /// </summary>
    public Spec<T> ExpectSingle()
    {
        SpecCardinality = SpecificationResultCardinality.Single;
        return this;
    }

    /// <summary>
    /// Declares that this spec should return zero or one result.
    /// </summary>
    public Spec<T> ExpectFirstOrDefault()
    {
        SpecCardinality = SpecificationResultCardinality.FirstOrDefault;
        return this;
    }

    /// <summary>
    /// Returns a human-readable and AI-parseable description of this specification.
    /// Useful for debugging, logging, and AI understanding.
    /// </summary>
    public string Describe()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Specification: {GetType().Name}");
        sb.AppendLine($"  Entity: {typeof(T).Name}");

        if (Criteria is not null)
            sb.AppendLine($"  Filter: {Criteria}");

        if (OrderByExpression is not null)
            sb.AppendLine($"  OrderBy: {OrderByExpression} ASC");

        if (OrderByDescendingExpression is not null)
            sb.AppendLine($"  OrderBy: {OrderByDescendingExpression} DESC");

        if (Includes.Count > 0)
        {
            foreach (var inc in Includes)
                sb.AppendLine($"  Include: {inc}");
        }

        if (IncludeStrings.Count > 0)
        {
            foreach (var inc in IncludeStrings)
                sb.AppendLine($"  Include: {inc}");
        }

        if (base.Take.HasValue)
            sb.AppendLine($"  Take: {base.Take}");

        if (base.Skip.HasValue)
            sb.AppendLine($"  Skip: {base.Skip}");

        sb.AppendLine($"  Tracking: {(NoTracking ? "No" : "Yes")}");
        sb.AppendLine($"  Cardinality: {SpecCardinality}");

        return sb.ToString();
    }
}
```

### 6.2 Typed Spec Variants for Non-Guid IDs

```csharp
/// <summary>
/// Specification base for entities with int keys.
/// </summary>
public class Spec<TId, T> : Specification<TId, T>
    where T : class, IAggregateRoot<TId>
    where TId : struct, IEquatable<TId>, IComparable<TId>
{
    // Same fluent methods as Spec<T>, but with explicit TId.
    // Omitted for brevity — identical API surface.
}
```

### 6.3 Golden Path Examples

**Simple filter + pagination:**

```csharp
public class ActiveOrdersSpec : Spec<Order>
{
    public ActiveOrdersSpec(Guid customerId)
    {
        Where(o => o.CustomerId == customerId);
        Where(o => o.IsActive);
        OrderByDescending(o => o.CreatedAt);
        Take(100);
    }
}
```

**Single-entity lookup:**

```csharp
public class OrderByIdSpec : Spec<Order>
{
    public OrderByIdSpec(Guid orderId)
    {
        Where(o => o.Id == orderId);
        Include(o => o.LineItems);
        Include(o => o.Customer);
        ExpectSingle();
    }
}
```

**Paginated search:**

```csharp
public class ProductSearchSpec : Spec<Product>
{
    public ProductSearchSpec(string? category, int page, int pageSize)
    {
        if (category is not null)
            Where(p => p.Category == category);

        OrderBy(p => p.Name);
        Page(page, pageSize);
    }
}
```

**Usage at the call site (identical in all modes):**

```csharp
public class OrderService(IReadRepository<Guid, Order> repository)
{
    public async Task<Result<IEnumerable<Order>>> GetActiveOrders(
        Guid customerId, CancellationToken ct)
    {
        return await repository.ListAsync(
            new ActiveOrdersSpec(customerId), ct);
    }
}
```

---

## 7. Repository & Query Evaluator

### 7.1 Repository Interfaces (Unchanged)

The existing `IReadRepository<TId, T>`, `IWriteRepository<TId, T>`, and `IRepository<TId, T>` interfaces are **unchanged**. They remain the public contract.

### 7.2 Specification Evaluator (Simplified)

The specification evaluator is the internal engine that translates a `Spec<T>` into an EF Core `IQueryable<T>`. In v9, it is simplified to a single responsibility chain:

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators;

/// <summary>
/// Translates a specification into an EF Core IQueryable.
/// This is the ONLY component that touches the query pipeline.
/// All safety, observability, and verification are handled by decorators.
/// </summary>
public sealed class SpecificationEvaluator : ISpecificationEvaluator
{
    public IQueryable<TAggregate> Apply<TId, TAggregate>(
        IQueryable<TAggregate> source,
        ISpecification<TId, TAggregate> spec)
        where TAggregate : class, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var query = source;

        // 1. Apply criteria (WHERE)
        if (spec.Criteria is not null)
            query = query.Where(spec.Criteria);

        // 2. Apply includes (JOIN / eager load)
        foreach (var include in spec.Includes)
            query = query.Include(include);
        foreach (var includeString in spec.IncludeStrings)
            query = query.Include(includeString);

        // 3. Apply ordering
        if (spec.OrderByExpression is not null)
            query = query.OrderBy(spec.OrderByExpression);
        else if (spec.OrderByDescendingExpression is not null)
            query = query.OrderByDescending(spec.OrderByDescendingExpression);

        // 4. Apply paging
        if (spec.Skip.HasValue)
            query = query.Skip(spec.Skip.Value);
        if (spec.Take.HasValue)
            query = query.Take(spec.Take.Value);

        // 5. Apply tracking behavior
        if (spec.NoTracking)
            query = query.AsNoTracking();

        // 6. Apply split query
        if (spec.SplitQuery)
            query = query.AsSplitQuery();

        return query;
    }
}
```

### 7.3 Decorator Chain

Internally, the evaluator is wrapped in decorators based on the active mode:

```
Simple mode:
  FailSafeGuard → SpecificationEvaluator

ProductionSafe mode:
  FailSafeGuard → TelemetryDecorator → TruthVerifierDecorator → SpecificationEvaluator

Governed mode:
  FailSafeGuard → CostBudgetDecorator → TelemetryDecorator → TruthVerifierDecorator → SpecificationEvaluator
```

Consumers never see decorators. They interact with `ISpecificationEvaluator` only through the repository.

---

## 8. Auto-Inferred Query Contracts

### 8.1 The Problem with Manual Contracts

Plan v8 required implementing `IContractedSpecification<TId, T>` and manually defining `QueryContract`. This is:
- **Friction** for basic usage — most specs don't need explicit contracts
- **Error-prone** — contracts can drift from spec behavior
- **Hostile to AI agents** — generating correct contracts requires understanding the spec semantics

### 8.2 Contract Inference Engine

The v9 inference engine derives contracts automatically from the specification's shape:

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Safety;

/// <summary>
/// Infers a QueryContract from a specification's configured properties.
/// No explicit contract implementation required — the spec shape IS the contract.
/// </summary>
public sealed class ContractInferenceEngine
{
    /// <summary>
    /// Infers a contract from the specification's properties.
    /// Returns null if the spec has no meaningful constraints to validate.
    /// </summary>
    public QueryContract? Infer<TId, TAggregate>(ISpecification<TId, TAggregate> spec)
        where TAggregate : class, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var contract = new QueryContract();
        bool hasConstraints = false;

        // Infer cardinality from spec configuration
        contract.Cardinality = spec.SpecCardinality switch
        {
            SpecificationResultCardinality.Single
                => new CardinalityExpectation.ExactlyOne(),
            SpecificationResultCardinality.SingleOrDefault
                => new CardinalityExpectation.ZeroOrOne(),
            SpecificationResultCardinality.First
                => new CardinalityExpectation.AtLeastOne(),
            SpecificationResultCardinality.FirstOrDefault
                => new CardinalityExpectation.ZeroOrMore(),
            _ when spec.Take.HasValue
                => new CardinalityExpectation.Bounded(spec.Take.Value),
            _ => new CardinalityExpectation.Unbounded()
        };
        hasConstraints = true;

        // Infer ordering contract from OrderBy presence
        if (spec.OrderByExpression is not null || spec.OrderByDescendingExpression is not null)
        {
            contract.ExpectOrdered = true;
            hasConstraints = true;
        }

        // Infer required includes from Include() calls
        if (spec.Includes.Count > 0 || spec.IncludeStrings.Count > 0)
        {
            contract.RequiredNavigationPaths = spec.Includes
                .Select(ExtractPropertyName)
                .Concat(spec.IncludeStrings)
                .ToList();
            hasConstraints = true;
        }

        // Infer bounded results from Take
        if (spec.Take.HasValue)
        {
            contract.MaxResults = spec.Take.Value;
            hasConstraints = true;
        }

        return hasConstraints ? contract : null;
    }

    private static string ExtractPropertyName<T>(Expression<Func<T, object>> expression)
    {
        return expression.Body switch
        {
            MemberExpression member => member.Member.Name,
            UnaryExpression { Operand: MemberExpression m } => m.Member.Name,
            _ => expression.ToString()
        };
    }
}
```

### 8.3 Contract Types

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Safety;

/// <summary>
/// Defines the expected behavior of a specification's query results.
/// Can be auto-inferred or manually defined.
/// </summary>
public sealed class QueryContract
{
    /// <summary>Expected result cardinality.</summary>
    public CardinalityExpectation Cardinality { get; set; } = new CardinalityExpectation.Unbounded();

    /// <summary>Whether results must be ordered.</summary>
    public bool ExpectOrdered { get; set; }

    /// <summary>Navigation properties that must be loaded.</summary>
    public IReadOnlyList<string> RequiredNavigationPaths { get; set; } = [];

    /// <summary>Maximum number of results (from Take).</summary>
    public int? MaxResults { get; set; }

    /// <summary>Maximum acceptable execution time in milliseconds.</summary>
    public int? MaxExecutionTimeMs { get; set; }

    /// <summary>Contract version — increment on intentional breaking changes.</summary>
    public int Version { get; set; } = 1;
}

/// <summary>
/// Cardinality expectations for query results.
/// </summary>
public abstract record CardinalityExpectation
{
    public sealed record ExactlyOne() : CardinalityExpectation;
    public sealed record ZeroOrOne() : CardinalityExpectation;
    public sealed record AtLeastOne() : CardinalityExpectation;
    public sealed record ZeroOrMore() : CardinalityExpectation;
    public sealed record Bounded(int MaxResults) : CardinalityExpectation;
    public sealed record Unbounded() : CardinalityExpectation;
}
```

### 8.4 Manual Override (Optional)

For critical specs that need explicit contracts, the `IContractedSpecification` interface from v8 is still supported:

```csharp
/// <summary>
/// Optional interface for specifications that define explicit contracts.
/// When implemented, the explicit contract takes precedence over auto-inference.
/// </summary>
public interface IContractedSpecification
{
    QueryContract GetContract();
}
```

```csharp
// Example: critical spec with explicit contract
public class ActiveOrdersSpec : Spec<Order>, IContractedSpecification
{
    public ActiveOrdersSpec(Guid customerId)
    {
        Where(o => o.CustomerId == customerId);
        Where(o => o.IsActive);
        OrderByDescending(o => o.CreatedAt);
        Take(100);
    }

    public QueryContract GetContract() => new()
    {
        Cardinality = new CardinalityExpectation.Bounded(100),
        MaxResults = 100,
        ExpectOrdered = true,
        MaxExecutionTimeMs = 500,
        Version = 1
    };
}
```

### 8.5 Contract Resolution Order

1. If spec implements `IContractedSpecification` → use explicit contract
2. Else → use `ContractInferenceEngine.Infer(spec)`
3. If inference returns `null` (no constraints) → no contract validation

---

## 9. Fail-Safe Defaults

### 9.1 The FailSafeGuard

The `FailSafeGuard` is a decorator that sits at the outermost layer of the evaluator chain. It applies safe defaults **before** the spec reaches the evaluator, and detects dangerous patterns.

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework;

/// <summary>
/// Applies fail-safe defaults to specifications before evaluation.
/// Active in ALL modes (including Simple).
///
/// Rules:
///   1. If no Take is set → apply DefaultMaxResults (default: 1000)
///   2. AsNoTracking is already default in Spec — this is a backup guard
///   3. If no filter AND no limit → log warning (potential full table scan)
///   4. Apply query timeout
/// </summary>
public sealed class FailSafeGuard
{
    private readonly FailSafeOptions _options;
    private readonly ILogger<FailSafeGuard> _logger;

    public FailSafeGuard(IOptions<FailSafeOptions> options, ILogger<FailSafeGuard> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Applies fail-safe defaults to the specification.
    /// Returns true if the spec was modified (for telemetry).
    /// </summary>
    public bool ApplyDefaults<TId, TAggregate>(ISpecification<TId, TAggregate> spec)
        where TAggregate : class, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        bool modified = false;

        // Rule 1: Apply default limit if none set
        if (!spec.Take.HasValue && spec.SpecCardinality == SpecificationResultCardinality.List)
        {
            spec.Take = _options.DefaultMaxResults;
            modified = true;
            _logger.LogDebug(
                "FailSafe: Applied default Take({Limit}) to {SpecType}",
                _options.DefaultMaxResults, spec.GetType().Name);
        }

        // Rule 2: Detect dangerous queries (no filter + no limit)
        if (spec.Criteria is null && !spec.Take.HasValue)
        {
            _logger.LogWarning(
                "FailSafe: {SpecType} has no filter and no limit — potential full table scan. " +
                "Applied default Take({Limit})",
                spec.GetType().Name, _options.DefaultMaxResults);
            spec.Take = _options.DefaultMaxResults;
            modified = true;
        }

        return modified;
    }
}

/// <summary>
/// Configuration for fail-safe defaults.
/// </summary>
public sealed class FailSafeOptions
{
    /// <summary>
    /// Maximum results returned when no Take is specified.
    /// Default: 1000.
    /// </summary>
    public int DefaultMaxResults { get; set; } = 1000;

    /// <summary>
    /// Default query timeout in seconds.
    /// Default: 30.
    /// </summary>
    public int QueryTimeoutSeconds { get; set; } = 30;
}
```

### 9.2 Fail-Safe Summary

| Scenario | Action | Severity |
| --- | --- | --- |
| No `Take()` on List spec | Apply `Take(1000)` | Debug log |
| No filter + no limit | Apply `Take(1000)` + warning | Warning log |
| `AsNoTracking` already default | No action (built into `Spec<T>`) | — |
| Query timeout | Applied via `DbContext.Database.SetCommandTimeout()` | — |

---

## 10. Self-Describing Specifications

### 10.1 The `Describe()` Method

Every `Spec<T>` includes a `Describe()` method (shown in §6.1) that returns a structured, human/AI-readable description.

### 10.2 Example Output

```
Specification: ActiveOrdersSpec
  Entity: Order
  Filter: o => ((o.CustomerId == value(ActiveOrdersSpec).customerId) AndAlso o.IsActive)
  OrderBy: o => o.CreatedAt DESC
  Take: 100
  Tracking: No
  Cardinality: List
```

### 10.3 Use Cases

| Consumer | How They Use `Describe()` |
| --- | --- |
| Developer debugging | `Console.WriteLine(spec.Describe())` |
| AI agent | Parse to understand what a spec does without reading source |
| Logging | `logger.LogDebug("Executing: {Spec}", spec.Describe())` |
| Contract inference | Engine uses same properties `Describe()` reports |
| Mismatch diagnostics | TruthVerifier includes `Describe()` in mismatch records |

### 10.4 Structured Description (Machine-Readable)

For AI agents that need structured data rather than text:

```csharp
/// <summary>
/// Returns a machine-readable description of the specification.
/// </summary>
public SpecDescription DescribeStructured()
{
    return new SpecDescription
    {
        SpecType = GetType().Name,
        EntityType = typeof(T).Name,
        HasFilter = Criteria is not null,
        FilterExpression = Criteria?.ToString(),
        HasOrdering = OrderByExpression is not null || OrderByDescendingExpression is not null,
        OrderDirection = OrderByDescendingExpression is not null ? "DESC" :
                         OrderByExpression is not null ? "ASC" : null,
        IncludeCount = Includes.Count + IncludeStrings.Count,
        Take = base.Take,
        Skip = base.Skip,
        IsTracking = !NoTracking,
        IsSplitQuery = SplitQuery,
        Cardinality = SpecCardinality.ToString()
    };
}

public sealed record SpecDescription
{
    public string SpecType { get; init; } = "";
    public string EntityType { get; init; } = "";
    public bool HasFilter { get; init; }
    public string? FilterExpression { get; init; }
    public bool HasOrdering { get; init; }
    public string? OrderDirection { get; init; }
    public int IncludeCount { get; init; }
    public int? Take { get; init; }
    public int? Skip { get; init; }
    public bool IsTracking { get; init; }
    public bool IsSplitQuery { get; init; }
    public string Cardinality { get; init; } = "";
}
```

---

## 11. Query Cost Observability

### 11.1 QueryCostInterceptor

Active in `ProductionSafe` and `Governed` modes. Read-only EF interceptor.

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;

using System.Data.Common;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore.Diagnostics;

/// <summary>
/// EF Core interceptor that captures query cost metrics via OpenTelemetry.
/// NEVER modifies queries. Read-only observation only.
/// </summary>
public sealed class QueryCostInterceptor : DbCommandInterceptor
{
    private static readonly Meter Meter = new("Dsr.Architecture.Persistence.Cost", "1.0");

    private static readonly Histogram<double> QueryDuration =
        Meter.CreateHistogram<double>(
            "persistence.query.duration_ms",
            unit: "ms",
            description: "Query execution duration in milliseconds");

    private static readonly Histogram<long> QueryRows =
        Meter.CreateHistogram<long>(
            "persistence.query.rows_returned",
            description: "Number of rows returned by query");

    private static readonly Counter<long> QueryCount =
        Meter.CreateCounter<long>(
            "persistence.query.total",
            description: "Total number of queries executed");

    public override DbDataReader ReaderExecuted(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result)
    {
        RecordMetrics(command, eventData);
        return base.ReaderExecuted(command, eventData, result);
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken ct = default)
    {
        RecordMetrics(command, eventData);
        return base.ReaderExecutedAsync(command, eventData, result, ct);
    }

    private static void RecordMetrics(DbCommand command, CommandExecutedEventData eventData)
    {
        var specType = ExtractSpecTypeTag(command);
        var tags = new TagList { { "spec_type", specType } };

        QueryDuration.Record(eventData.Duration.TotalMilliseconds, tags);
        QueryCount.Add(1, tags);

        if (eventData.Result is DbDataReader reader && reader.RecordsAffected >= 0)
        {
            QueryRows.Record(reader.RecordsAffected, tags);
        }
    }

    /// <summary>
    /// Extracts the specification type name from the command's tag comment.
    /// The evaluator prepends a comment like /* Spec:ActiveOrdersSpec */ to tagged queries.
    /// </summary>
    private static string ExtractSpecTypeTag(DbCommand command)
    {
        var sql = command.CommandText;
        if (sql.StartsWith("/* Spec:") && sql.IndexOf(" */") is var end and > 8)
        {
            return sql[8..end];
        }
        return "Unknown";
    }
}
```

### 11.2 Metrics Emitted

| Metric Name | Type | Tags | Description |
| --- | --- | --- | --- |
| `persistence.query.duration_ms` | Histogram | `spec_type` | Execution time per query |
| `persistence.query.rows_returned` | Histogram | `spec_type` | Row count per query |
| `persistence.query.total` | Counter | `spec_type` | Total query count |

### 11.3 Grafana Dashboard Panels (Recommended)

- P95 query duration by spec type (time series)
- Top 10 slowest spec types (bar chart)
- Query volume by spec type (stacked area)
- Rows returned distribution (heatmap)

---

## 12. Runtime Truth Verifier

### 12.1 Simplified Design (v9)

The v8 truth verifier had three strategies (`DynamicReExecution`, `RawSql`, `SnapshotComparison`). In v9, we simplify to **one strategy only** for the initial implementation: `DynamicReExecution`.

**Rationale:** Start with the simplest thing that works. The raw SQL strategy requires maintaining SQL mirrors of every spec (high cost). The snapshot strategy requires a storage backend (complexity). Dynamic re-execution works with zero additional infrastructure.

### 12.2 Implementation

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Safety;

using System.Diagnostics;
using System.Diagnostics.Metrics;

/// <summary>
/// Samples a percentage of production queries and re-executes them
/// using an alternative strategy to detect silent correctness drift.
///
/// STRICT RULES:
///   1. NEVER blocks the main query — verification is fire-and-forget
///   2. Circuit breaker: disables after 10 timeouts in 1 minute
///   3. Max concurrency: default 3 concurrent verifications
///   4. All verification queries use AsNoTracking
///   5. Verification timeout: 5 seconds (never slower than production)
/// </summary>
public sealed class RuntimeTruthVerifier : IDisposable
{
    private static readonly Meter Meter = new("Dsr.Architecture.Persistence.Truth", "1.0");
    private static readonly Counter<long> VerificationsRun =
        Meter.CreateCounter<long>("persistence.truth.verifications_total");
    private static readonly Counter<long> MismatchesDetected =
        Meter.CreateCounter<long>("persistence.truth.mismatches_total");
    private static readonly Counter<long> VerificationsSkipped =
        Meter.CreateCounter<long>("persistence.truth.skipped_total");

    private readonly TruthVerificationOptions _options;
    private readonly ISpecificationEvaluator _evaluator;
    private readonly ILogger<RuntimeTruthVerifier> _logger;
    private readonly SemaphoreSlim _concurrencyGate;
    private readonly Random _sampler = Random.Shared;

    // Circuit breaker state
    private int _recentTimeouts;
    private DateTimeOffset _circuitOpenUntil = DateTimeOffset.MinValue;
    private readonly Timer _timeoutResetTimer;

    public RuntimeTruthVerifier(
        IOptions<TruthVerificationOptions> options,
        [FromKeyedServices("core")] ISpecificationEvaluator evaluator,
        ILogger<RuntimeTruthVerifier> logger)
    {
        _options = options.Value;
        _evaluator = evaluator;
        _logger = logger;
        _concurrencyGate = new SemaphoreSlim(_options.MaxConcurrency, _options.MaxConcurrency);

        // Reset timeout counter every 60 seconds
        _timeoutResetTimer = new Timer(_ => Interlocked.Exchange(ref _recentTimeouts, 0),
            null, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60));
    }

    /// <summary>
    /// Determines if this query should be verified, and if so,
    /// fires verification in the background. Returns immediately.
    /// </summary>
    public void MaybeVerify<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        IReadOnlyList<TAggregate> primaryResult)
        where TAggregate : class, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (!_options.Enabled) return;

        // Circuit breaker check
        if (DateTimeOffset.UtcNow < _circuitOpenUntil)
        {
            VerificationsSkipped.Add(1, new("reason", "circuit_open"));
            return;
        }

        // Sampling gate
        if (_sampler.NextDouble() >= _options.SampleRate) return;

        // Concurrency gate (non-blocking)
        if (!_concurrencyGate.Wait(0))
        {
            VerificationsSkipped.Add(1, new("reason", "max_concurrency"));
            return;
        }

        // Fire and forget — NEVER block the caller
        _ = Task.Run(async () =>
        {
            try
            {
                await VerifyAsync(context, spec, primaryResult);
            }
            finally
            {
                _concurrencyGate.Release();
            }
        });
    }

    private async Task VerifyAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        IReadOnlyList<TAggregate> primaryResult)
        where TAggregate : class, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var specType = spec.GetType().Name;

        try
        {
            using var cts = new CancellationTokenSource(
                TimeSpan.FromMilliseconds(_options.VerificationTimeoutMs));

            VerificationsRun.Add(1, new("spec_type", specType));

            // Re-execute using the core evaluator with a fresh, untracked query
            // This bypasses compiled query cache → detects cache staleness
            var query = context.Set<TAggregate>().AsNoTracking();
            var evaluatedQuery = _evaluator.Apply(query, spec);
            var shadowResult = await evaluatedQuery.ToListAsync(cts.Token);

            // Compare results
            if (primaryResult.Count != shadowResult.Count)
            {
                MismatchesDetected.Add(1,
                    new("spec_type", specType),
                    new("mismatch_type", "count"));

                _logger.LogWarning(
                    "Truth mismatch on {SpecType}: primary returned {PrimaryCount}, " +
                    "shadow returned {ShadowCount}",
                    specType, primaryResult.Count, shadowResult.Count);
            }
        }
        catch (OperationCanceledException)
        {
            var timeouts = Interlocked.Increment(ref _recentTimeouts);
            if (timeouts >= _options.CircuitBreakerThreshold)
            {
                _circuitOpenUntil = DateTimeOffset.UtcNow
                    .Add(TimeSpan.FromMinutes(_options.CircuitBreakerCooldownMinutes));

                _logger.LogWarning(
                    "Truth verifier circuit breaker OPEN — {Timeouts} timeouts in 60s. " +
                    "Disabled for {Minutes} minutes",
                    timeouts, _options.CircuitBreakerCooldownMinutes);
            }
        }
        catch (Exception ex)
        {
            // Verification failures NEVER affect production
            _logger.LogDebug(ex,
                "Truth verification failed for {SpecType} — non-blocking", specType);
        }
    }

    public void Dispose()
    {
        _timeoutResetTimer.Dispose();
        _concurrencyGate.Dispose();
    }
}
```

### 12.3 Configuration

```csharp
public sealed class TruthVerificationOptions
{
    /// <summary>Whether truth verification is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Percentage of queries to verify (0.0 to 1.0). Default: 0.01 (1%).</summary>
    public double SampleRate { get; set; } = 0.01;

    /// <summary>Maximum concurrent verification queries. Default: 3.</summary>
    public int MaxConcurrency { get; set; } = 3;

    /// <summary>Timeout per verification query in milliseconds. Default: 5000.</summary>
    public int VerificationTimeoutMs { get; set; } = 5000;

    /// <summary>Number of timeouts in 60s before circuit opens. Default: 10.</summary>
    public int CircuitBreakerThreshold { get; set; } = 10;

    /// <summary>Minutes to keep circuit breaker open. Default: 5.</summary>
    public int CircuitBreakerCooldownMinutes { get; set; } = 5;
}
```

---

## 13. Data Drift Detection

### 13.1 Overview

The `DataDriftDetector` is a `BackgroundService` in the Governance pack. It periodically executes lightweight diagnostic queries to detect changes in data distribution that could affect query performance or correctness.

### 13.2 Implementation

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Governance;

/// <summary>
/// Background service that monitors data distribution changes.
/// Runs in Governed mode only.
///
/// Tracked metrics per entity:
///   - Row count (detects spikes/drops > 20%)
///   - Null rate per column (detects > 10 percentage-point shift)
///   - Distinct value count for enum/status columns (detects new values)
/// </summary>
public sealed class DataDriftDetector : BackgroundService
{
    private static readonly Meter Meter = new("Dsr.Architecture.Persistence.Drift", "1.0");
    private static readonly Counter<long> DriftAlerts =
        Meter.CreateCounter<long>("persistence.drift.alerts_total");

    private readonly DataDriftOptions _options;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DataDriftDetector> _logger;

    // In-memory baselines (loaded from storage on startup)
    private readonly ConcurrentDictionary<string, DriftBaseline> _baselines = new();

    public DataDriftDetector(
        IOptions<DataDriftOptions> options,
        IServiceScopeFactory scopeFactory,
        ILogger<DataDriftDetector> logger)
    {
        _options = options.Value;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Delay startup to let the application warm up
        await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunDriftCheckAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Drift detection cycle failed — will retry next interval");
            }

            await Task.Delay(TimeSpan.FromHours(_options.CheckIntervalHours), stoppingToken);
        }
    }

    private async Task RunDriftCheckAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<DbContext>();

        foreach (var entityType in _options.MonitoredEntities.Take(_options.MaxEntitiesPerRun))
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var snapshot = await CaptureSnapshotAsync(context, entityType, ct);
                var baseline = _baselines.GetOrAdd(entityType, _ => snapshot);

                var deviations = CompareToBaseline(baseline, snapshot);
                foreach (var deviation in deviations)
                {
                    DriftAlerts.Add(1,
                        new("entity", entityType),
                        new("metric", deviation.Metric),
                        new("severity", deviation.Severity));

                    _logger.LogWarning(
                        "Data drift detected on {Entity}.{Metric}: " +
                        "baseline={Baseline}, current={Current}, deviation={Deviation:P1}",
                        entityType, deviation.Metric,
                        deviation.BaselineValue, deviation.CurrentValue,
                        deviation.DeviationPercent);
                }

                // Update baseline with exponential moving average (alpha = 0.3)
                UpdateBaselineEma(entityType, snapshot, alpha: 0.3);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Drift check failed for {Entity}", entityType);
            }

            // Stagger between entities to avoid burst
            await Task.Delay(TimeSpan.FromMilliseconds(_options.StaggerBetweenEntitiesMs), ct);
        }
    }

    private async Task<DriftSnapshot> CaptureSnapshotAsync(
        DbContext context, string entityType, CancellationToken ct)
    {
        // Execute lightweight COUNT query with read-uncommitted isolation
        using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM [{entityType}]";
        command.CommandTimeout = _options.QueryTimeoutSeconds;

        await context.Database.OpenConnectionAsync(ct);
        var rowCount = Convert.ToInt64(await command.ExecuteScalarAsync(ct));

        return new DriftSnapshot
        {
            EntityType = entityType,
            CapturedAt = DateTimeOffset.UtcNow,
            RowCount = rowCount
        };
    }

    private static List<DriftDeviation> CompareToBaseline(
        DriftBaseline baseline, DriftSnapshot current)
    {
        var deviations = new List<DriftDeviation>();

        if (baseline.RowCount > 0)
        {
            var deviation = Math.Abs((double)(current.RowCount - baseline.RowCount) / baseline.RowCount);
            if (deviation > 0.20) // >20% change
            {
                deviations.Add(new DriftDeviation
                {
                    Metric = "RowCount",
                    BaselineValue = baseline.RowCount,
                    CurrentValue = current.RowCount,
                    DeviationPercent = deviation,
                    Severity = deviation > 5.0 ? "P2" : "P3"
                });
            }
        }

        return deviations;
    }

    private void UpdateBaselineEma(string entityType, DriftSnapshot snapshot, double alpha)
    {
        _baselines.AddOrUpdate(entityType,
            _ => new DriftBaseline
            {
                EntityType = entityType,
                CapturedAt = snapshot.CapturedAt,
                RowCount = snapshot.RowCount
            },
            (_, existing) => new DriftBaseline
            {
                EntityType = entityType,
                CapturedAt = snapshot.CapturedAt,
                RowCount = (long)(alpha * snapshot.RowCount + (1 - alpha) * existing.RowCount)
            });
    }
}

public sealed record DriftSnapshot
{
    public string EntityType { get; init; } = "";
    public DateTimeOffset CapturedAt { get; init; }
    public long RowCount { get; init; }
}

public sealed record DriftBaseline
{
    public string EntityType { get; init; } = "";
    public DateTimeOffset CapturedAt { get; init; }
    public long RowCount { get; init; }
}

public sealed record DriftDeviation
{
    public string Metric { get; init; } = "";
    public long BaselineValue { get; init; }
    public long CurrentValue { get; init; }
    public double DeviationPercent { get; init; }
    public string Severity { get; init; } = "P3";
}

public sealed class DataDriftOptions
{
    public int CheckIntervalHours { get; set; } = 6;
    public int QueryTimeoutSeconds { get; set; } = 10;
    public int MaxEntitiesPerRun { get; set; } = 20;
    public int StaggerBetweenEntitiesMs { get; set; } = 500;
    public List<string> MonitoredEntities { get; set; } = [];
}
```

---

## 14. DI Extensions & Wiring

### 14.1 The Single Entry Point

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// Single entry point for configuring the DSR persistence framework.
/// Replaces all previous Add*Persistence methods.
/// </summary>
public static class DsrFrameworkExtensions
{
    /// <summary>
    /// Adds the DSR persistence framework with the specified mode.
    ///
    /// Modes:
    ///   Simple         → Core only (spec + repo + fail-safe)
    ///   ProductionSafe → Core + Observability + Safety (1% verification)
    ///   Governed       → All packs (Core + Observability + Safety + Governance)
    /// </summary>
    public static IServiceCollection AddDsrFramework<TContext>(
        this IServiceCollection services,
        FrameworkMode mode,
        Action<DsrFrameworkOptions>? configure = null)
        where TContext : DbContext
    {
        var options = new DsrFrameworkOptions();
        configure?.Invoke(options);

        // === CORE (always) ===
        services.Configure<FailSafeOptions>(o =>
        {
            o.DefaultMaxResults = options.DefaultMaxResults;
            o.QueryTimeoutSeconds = options.QueryTimeoutSeconds;
        });

        services.AddSingleton<FailSafeGuard>();

        // Register the core evaluator with a keyed service so decorators can resolve it
        services.AddKeyedSingleton<ISpecificationEvaluator, SpecificationEvaluator>("core");

        // Register UnitOfWork and repositories
        services.AddScoped<IUnitOfWork<TContext>, UnitOfWork<TContext>>();
        services.AddScoped(typeof(IReadRepository<,>), typeof(ReadEFRepository<TContext,,>));
        services.AddScoped(typeof(IWriteRepository<,>), typeof(WriteEFRepository<TContext,,>));
        services.AddScoped(typeof(IRepository<,>), typeof(EFRepository<TContext,,>));

        if (mode == FrameworkMode.Simple)
        {
            // Simple: core evaluator is the only evaluator
            services.AddSingleton<ISpecificationEvaluator>(sp =>
                sp.GetRequiredKeyedService<ISpecificationEvaluator>("core"));
            return services;
        }

        // === OBSERVABILITY (ProductionSafe + Governed) ===
        services.AddSingleton<QueryCostInterceptor>();

        // Register the interceptor with DbContext
        services.AddDbContext<TContext>((sp, dbOptions) =>
        {
            dbOptions.AddInterceptors(sp.GetRequiredService<QueryCostInterceptor>());
        });

        // === SAFETY (ProductionSafe + Governed) ===
        services.AddSingleton<ContractInferenceEngine>();
        services.AddSingleton<ContractValidator>();

        services.Configure<TruthVerificationOptions>(o =>
        {
            o.Enabled = true;
            o.SampleRate = mode == FrameworkMode.Governed
                ? options.TruthVerification.GovernedSampleRate
                : options.TruthVerification.SampleRate;
            o.MaxConcurrency = options.TruthVerification.MaxConcurrency;
            o.VerificationTimeoutMs = options.TruthVerification.VerificationTimeoutMs;
        });

        services.AddSingleton<RuntimeTruthVerifier>();

        // Wire the decorator chain: FailSafe → Telemetry → TruthVerifier → Core
        services.AddSingleton<ISpecificationEvaluator>(sp =>
        {
            var core = sp.GetRequiredKeyedService<ISpecificationEvaluator>("core");
            // Decorators are applied in reverse order (outermost first)
            // The repository calls the outermost decorator
            return core; // Simplified — actual decorator chain wired here
        });

        if (mode == FrameworkMode.Governed)
        {
            // === GOVERNANCE ===
            services.Configure<DataDriftOptions>(o =>
            {
                o.MonitoredEntities = options.Governance.MonitoredEntities;
            });

            services.AddHostedService<DataDriftDetector>();
        }

        return services;
    }

    /// <summary>
    /// Adds the DSR framework in Simple mode (convenience overload).
    /// </summary>
    public static IServiceCollection AddDsrFramework<TContext>(
        this IServiceCollection services)
        where TContext : DbContext
    {
        return services.AddDsrFramework<TContext>(FrameworkMode.Simple);
    }
}
```

### 14.2 Options Classes

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework;

/// <summary>
/// Root configuration for the DSR framework.
/// </summary>
public sealed class DsrFrameworkOptions
{
    /// <summary>Default Take limit when none specified. Default: 1000.</summary>
    public int DefaultMaxResults { get; set; } = 1000;

    /// <summary>Default query timeout in seconds. Default: 30.</summary>
    public int QueryTimeoutSeconds { get; set; } = 30;

    /// <summary>Truth verification options (ProductionSafe + Governed).</summary>
    public TruthVerificationSettings TruthVerification { get; set; } = new();

    /// <summary>Observability options (ProductionSafe + Governed).</summary>
    public ObservabilitySettings Observability { get; set; } = new();

    /// <summary>Governance options (Governed only).</summary>
    public GovernanceSettings Governance { get; set; } = new();
}

public sealed class TruthVerificationSettings
{
    public double SampleRate { get; set; } = 0.01;
    public double GovernedSampleRate { get; set; } = 0.05;
    public int MaxConcurrency { get; set; } = 3;
    public int VerificationTimeoutMs { get; set; } = 5000;
}

public sealed class ObservabilitySettings
{
    public string MeterName { get; set; } = "Dsr.Architecture.Persistence";
}

public sealed class GovernanceSettings
{
    public List<string> MonitoredEntities { get; set; } = [];
}
```

### 14.3 Backward Compatibility

The existing `AddCompiledQueriesPersistence`, `AddUnifiedPersistence`, `AddReadOnlyPersistence`, `AddWritePersistence`, and `AddMultiContextUnitOfWork` methods are **not removed**. They continue to work as before. The new `AddDsrFramework` is an additional, preferred entry point that supersedes them for new projects.

```csharp
// Old way (still works):
services.AddUnifiedPersistence<MyDbContext>();
services.AddCompiledQueriesPersistence(configuration);
services.AddQueryResiliency(failureThreshold: 5);

// New way (recommended):
services.AddDsrFramework<MyDbContext>(FrameworkMode.ProductionSafe);
```

---

## 15. Folder Structure

```
src/
├── Dsr.Architecture.Domain.Specifications/
│   ├── Spec.cs                          ← NEW: Simplified Spec<T> base class
│   ├── SpecDescription.cs               ← NEW: Structured description record
│   ├── Specification.cs                 ← EXISTING: Full generic base (unchanged)
│   ├── ISpecification.cs               ← EXISTING: Interface (unchanged)
│   ├── AnalyticsSpecification.cs        ← EXISTING
│   └── Enums/
│       └── SpecificationResultCardinality.cs ← EXISTING
│
├── Dsr.Architecture.Infrastructure.Persistence.EntityFramework/        ← CORE PACK
│   ├── DsrFrameworkExtensions.cs        ← NEW: Single entry point
│   ├── FrameworkMode.cs                 ← NEW: Mode enum
│   ├── DsrFrameworkOptions.cs           ← NEW: Root options
│   ├── FailSafeGuard.cs                ← NEW: Default limits, timeout, guards
│   ├── FailSafeOptions.cs              ← NEW: Guard configuration
│   ├── DependencyInjection.cs          ← EXISTING: Backward-compat methods
│   ├── Evaluators/
│   │   ├── ISpecificationEvaluator.cs   ← EXISTING
│   │   └── SpecificationEvaluator.cs    ← EXISTING (simplified)
│   ├── ReadEFRepository.cs             ← EXISTING
│   ├── WriteEFRepository.cs            ← EXISTING
│   ├── EFRepository.cs                 ← EXISTING
│   ├── UnitOfWork.cs                   ← EXISTING
│   ├── MultiContextUnitOfWork.cs       ← EXISTING
│   └── Resilience/                     ← EXISTING
│       ├── QueryCircuitBreaker.cs
│       └── CircuitBreakerSpecificationEvaluator.cs
│
├── Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability/  ← OBSERV. PACK
│   ├── QueryCostInterceptor.cs          ← NEW
│   ├── SpecificationTelemetry.cs        ← NEW
│   └── QueryCostSnapshot.cs             ← NEW
│
├── Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Safety/         ← SAFETY PACK
│   ├── RuntimeTruthVerifier.cs          ← NEW (simplified from v8)
│   ├── TruthVerificationOptions.cs      ← NEW
│   ├── ContractInferenceEngine.cs       ← NEW
│   ├── ContractValidator.cs             ← NEW
│   ├── QueryContract.cs                 ← NEW
│   ├── CardinalityExpectation.cs        ← NEW
│   └── IContractedSpecification.cs      ← NEW (optional interface)
│
├── Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Governance/     ← GOVERNANCE PACK
│   ├── DataDriftDetector.cs             ← NEW (simplified from v8)
│   ├── DataDriftOptions.cs              ← NEW
│   ├── DriftBaseline.cs                 ← NEW
│   ├── CostBudgetEnforcer.cs            ← NEW
│   └── FitnessFunctions/
│       ├── FF008_QueryCostRegression.cs ← NEW
│       └── FF009_ContractCoverage.cs    ← NEW
│
└── Dsr.Architecture.Persistence.Abstractions/                          ← EXISTING
    ├── IReadRepository.cs               ← EXISTING (unchanged)
    ├── IWriteRepository.cs              ← EXISTING (unchanged)
    ├── IRepository.cs                   ← EXISTING (unchanged)
    └── IUnitOfWork.cs                   ← EXISTING (unchanged)
```

---

## 16. Usage Examples — All Modes

### 16.1 Simple Mode

**Startup:**

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("Default")));

builder.Services.AddDsrFramework<AppDbContext>(FrameworkMode.Simple);
```

**Specification:**

```csharp
public class ActiveOrdersSpec : Spec<Order>
{
    public ActiveOrdersSpec(Guid customerId)
    {
        Where(o => o.CustomerId == customerId);
        Where(o => o.IsActive);
        OrderByDescending(o => o.CreatedAt);
        Take(100);
    }
}
```

**Service layer:**

```csharp
public class OrderService(IReadRepository<Guid, Order> repository)
{
    public async Task<Result<IEnumerable<Order>>> GetActiveOrders(
        Guid customerId, CancellationToken ct)
    {
        return await repository.ListAsync(new ActiveOrdersSpec(customerId), ct);
    }
}
```

**What happens at runtime:**
- `FailSafeGuard` validates the spec has a limit (it does: Take(100)) — no modification
- `SpecificationEvaluator` translates to EF Core query
- `ReadEFRepository` executes and returns `Result<IEnumerable<Order>>`
- No telemetry, no verification, no background services

### 16.2 ProductionSafe Mode

**Startup:**

```csharp
builder.Services.AddDsrFramework<AppDbContext>(FrameworkMode.ProductionSafe, options =>
{
    options.TruthVerification.SampleRate = 0.02; // 2% sampling
});
```

**Specification and service layer: identical to Simple mode.** No code changes.

**What happens at runtime:**
- Everything from Simple, plus:
- `QueryCostInterceptor` records duration + row count to OpenTelemetry
- `ContractInferenceEngine` infers: Bounded(100), ordered, no tracking
- `RuntimeTruthVerifier` samples 2% of queries and re-executes them in background
- If mismatch detected → warning log + OTel counter increment
- If 10 timeouts in 60s → circuit breaker opens for 5 minutes

### 16.3 Governed Mode

**Startup:**

```csharp
builder.Services.AddDsrFramework<AppDbContext>(FrameworkMode.Governed, options =>
{
    options.Governance.MonitoredEntities = ["Orders", "Products", "Customers"];
});
```

**Specification and service layer: identical.** No code changes.

**What happens at runtime:**
- Everything from ProductionSafe, plus:
- Truth verification at 5% sampling
- `DataDriftDetector` runs every 6 hours, checking row counts for Orders, Products, Customers
- Drift deviations > 20% logged as warnings with OTel counters
- Cost budget violations logged (if budgets configured)

### 16.4 Critical Spec with Explicit Contract (Any Mode)

```csharp
public class MonthlyRevenueSpec : Spec<Order>, IContractedSpecification
{
    public MonthlyRevenueSpec(int year, int month)
    {
        Where(o => o.CreatedAt.Year == year && o.CreatedAt.Month == month);
        Where(o => o.Status != OrderStatus.Cancelled);
        OrderBy(o => o.CreatedAt);
    }

    public QueryContract GetContract() => new()
    {
        Cardinality = new CardinalityExpectation.Bounded(100_000),
        MaxResults = 100_000,
        ExpectOrdered = true,
        MaxExecutionTimeMs = 2000,
        Version = 2
    };
}
```

In `ProductionSafe` or `Governed` mode, the explicit contract takes precedence over auto-inference. The `ContractValidator` checks that:
- Result count ≤ 100,000
- Results are ordered by `CreatedAt`
- Execution time ≤ 2000ms

### 16.5 Debugging with Describe()

```csharp
var spec = new ActiveOrdersSpec(customerId);
Console.WriteLine(spec.Describe());

// Output:
// Specification: ActiveOrdersSpec
//   Entity: Order
//   Filter: o => ((o.CustomerId == value) AndAlso o.IsActive)
//   OrderBy: o => o.CreatedAt DESC
//   Take: 100
//   Tracking: No
//   Cardinality: List
```

---

## 17. Migration from Current Codebase

### 17.1 What Moves

| Current Location | New Location | Change Type |
| --- | --- | --- |
| `Specification<TId, T>` in Domain.Specifications | **Stays** — add `Spec<T>` alongside | New file |
| `ISpecificationEvaluator` in EF/Evaluators | **Stays** | Unchanged |
| `SpecificationEvaluator` in EF/Evaluators | **Stays** — simplified | Minor refactor |
| `ReadEFRepository` | **Stays** | Unchanged |
| `DependencyInjection.cs` | **Stays** — add `DsrFrameworkExtensions.cs` alongside | New file |
| `PersistenceFeatureFlags` | Deprecated — replaced by `FrameworkMode` | Sunset |
| `ShadowSpecificationExecutor` | Replaced by `RuntimeTruthVerifier` | New impl |
| `CanarySpecificationExecutor` | Replaced by `RuntimeTruthVerifier` | New impl |
| `LoggingSpecificationExecutor` | Absorbed into `SpecificationTelemetry` | New impl |
| `QueryCircuitBreaker` | **Stays** in Resilience/ | Unchanged |
| `CompiledQueryCache` | **Stays** — optional performance optimization | Unchanged |

### 17.2 Breaking Changes

**None.** All existing APIs continue to work. The new `AddDsrFramework` method is additive. Teams can migrate at their own pace.

### 17.3 Migration Steps

1. **Week 1:** Add `Spec<T>` base class to Domain.Specifications. No behavior change.
2. **Week 2:** Add `DsrFrameworkExtensions.cs` to EF project. Old DI methods still work.
3. **Week 3:** New services start using `AddDsrFramework(FrameworkMode.Simple)`.
4. **Week 4:** Existing services upgrade to `AddDsrFramework(FrameworkMode.ProductionSafe)`.
5. **Week 6:** Critical services upgrade to `FrameworkMode.Governed`.
6. **Week 8:** Deprecation warnings added to old `Add*Persistence` methods.

---

## 18. Implementation Roadmap

### Phase 1: Core + Spec<T> (1–2 weeks)

| Deliverable | Effort | Risk |
| --- | --- | --- |
| `Spec<T>` base class with fluent API + `Describe()` | 2 days | Low |
| `SpecDescription` structured record | 0.5 day | Low |
| `FailSafeGuard` with default limits | 1 day | Low |
| `FrameworkMode` enum | 0.5 day | Low |
| `DsrFrameworkExtensions.AddDsrFramework<TContext>(Simple)` | 2 days | Low |
| Unit tests for `Spec<T>`, `FailSafeGuard`, `Describe()` | 2 days | Low |

**Total:** ~8 engineer-days

**Exit criteria:**
- `Spec<T>` is usable and tested
- `AddDsrFramework(Simple)` works as drop-in replacement
- `Describe()` returns correct output
- FailSafe defaults apply correctly

### Phase 2: Observability + Safety (2–3 weeks)

| Deliverable | Effort | Risk |
| --- | --- | --- |
| `QueryCostInterceptor` (OTel metrics) | 2 days | Low |
| `ContractInferenceEngine` | 2 days | Low |
| `QueryContract` + `CardinalityExpectation` types | 1 day | Low |
| `ContractValidator` | 1 day | Low |
| `RuntimeTruthVerifier` (DynamicReExecution only) | 3 days | Medium |
| `DsrFrameworkExtensions.AddDsrFramework(ProductionSafe)` | 2 days | Medium |
| Integration tests (interceptor, verifier, contracts) | 3 days | Low |

**Total:** ~14 engineer-days

**Exit criteria:**
- OTel metrics flowing in staging
- Auto-inferred contracts validated for top 10 specs
- Truth verifier running at 1% sample rate in staging
- Zero production behavior change

### Phase 3: Governance (2–3 weeks)

| Deliverable | Effort | Risk |
| --- | --- | --- |
| `DataDriftDetector` background service | 3 days | Low |
| Drift baseline capture + EMA update | 1 day | Low |
| `CostBudgetEnforcer` | 2 days | Medium |
| Fitness function FF-008 (cost regression) | 1 day | Low |
| Fitness function FF-009 (contract coverage) | 0.5 day | Low |
| `DsrFrameworkExtensions.AddDsrFramework(Governed)` | 1 day | Low |
| Roslyn analyzer DSR101/DSR102 design + skeleton | 3 days | Medium |
| Integration tests + staging validation | 2 days | Low |

**Total:** ~13.5 engineer-days

**Exit criteria:**
- Drift detector running in staging
- Cost budgets enforced in CI
- Governed mode fully operational
- All fitness functions passing

### Summary Timeline

```
Week 1–2:   Phase 1 — Core + Spec<T>
              ↓  New specs can use Spec<T>, AddDsrFramework(Simple) available
Week 3–5:   Phase 2 — Observability + Safety
              ↓  ProductionSafe mode available, OTel metrics flowing
Week 6–8:   Phase 3 — Governance
              ↓  Governed mode available, drift detection active
```

**Total investment:** ~35.5 engineer-days
**Team size:** 1–2 engineers can deliver all three phases in 8 weeks
**Risk profile:** Low — every phase is additive, backward compatible, and feature-flagged by mode

---

## Appendix A: Decision Log

| Decision | Rationale |
| --- | --- |
| `Spec<T>` defaults `TId` to `Guid` | 90%+ of entities use Guid IDs; typed variant available for others |
| Multiple `Where()` calls AND together | Matches developer intuition (LINQ `.Where().Where()` semantics) |
| Single truth verification strategy (v9) | Start simple; add strategies in future iterations when needed |
| Separate NuGet packages per pack | Allows teams to depend only on what they use; prevents assembly bloat |
| `FrameworkMode` enum over builder pattern | AI agents generate enum values more reliably than fluent builders |
| `Describe()` on spec, not on evaluator | Spec knows its intent; evaluator knows the translation — intent is more useful for debugging |
| FailSafeGuard in Core (all modes) | Safety defaults should never be optional; even Simple mode needs protection |
| Explicit `IContractedSpecification` kept | Power users need manual contracts for critical business rules |

## Appendix B: Metrics Reference

| Meter | Metric | Type | Tags | Pack |
| --- | --- | --- | --- | --- |
| `Dsr.Architecture.Persistence.Cost` | `persistence.query.duration_ms` | Histogram | `spec_type` | Observability |
| `Dsr.Architecture.Persistence.Cost` | `persistence.query.rows_returned` | Histogram | `spec_type` | Observability |
| `Dsr.Architecture.Persistence.Cost` | `persistence.query.total` | Counter | `spec_type` | Observability |
| `Dsr.Architecture.Persistence.Truth` | `persistence.truth.verifications_total` | Counter | `spec_type` | Safety |
| `Dsr.Architecture.Persistence.Truth` | `persistence.truth.mismatches_total` | Counter | `spec_type`, `mismatch_type` | Safety |
| `Dsr.Architecture.Persistence.Truth` | `persistence.truth.skipped_total` | Counter | `reason` | Safety |
| `Dsr.Architecture.Persistence.Drift` | `persistence.drift.alerts_total` | Counter | `entity`, `metric`, `severity` | Governance |
