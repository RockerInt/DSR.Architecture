You are a Principal .NET Architect and Framework Designer.

I need you to generate a **highly detailed, execution-ready implementation plan** for refactoring a complex persistence module built on:

- .NET (latest)
- Entity Framework Core
- DDD (AggregateRoot, Repository, Specification Pattern)
- Custom Specification + AnalyticsSpecification system
- Compiled Queries with caching
- Multi-DbContext Unit of Work

This is NOT a greenfield design. This is a **surgical refactor of an existing production-grade architecture**.

Your output MUST be practical, step-by-step, and safe to execute incrementally in a real codebase.

---

# CONTEXT

The system already has:

- Read/Write repository split (CQRS style)
- Specification pattern with:
  - Criteria (Expression<Func<T, bool>>)
  - Includes
  - Ordering
  - Pagination
  - Tracking flags
- AnalyticsSpecification supporting:
  - GroupBy
  - Aggregations (Sum, Count, Avg, Min, Max)
- Compiled query infrastructure:
  - Expression fingerprinting
  - Complexity analyzer
  - ConcurrentDictionary cache (currently unbounded)

---

# CRITICAL ISSUES IDENTIFIED

1. SpecCardinality is defined but ignored → incorrect results
2. Expression.And/Or uses Expression.Invoke → breaks EF translation
3. ScalarAggregationWrapper breaks IQueryable and uses sync-over-async
4. Compiled query cache has no eviction → memory leak risk
5. Cache keys include constant values → destroys compiled query reuse
6. AnyAsync/CountAsync implemented inefficiently via AnalyticsSpecification
7. Reflection-based aggregation execution (fragile and slow)
8. NuGet vs source divergence (property names mismatch)
9. Execution pipeline is fragmented (no central evaluator)

---

# TARGET ARCHITECTURE (GOAL)

Introduce a **SpecificationEvaluator (central pipeline)** that:

- Handles:
  - Dynamic queries
  - Compiled queries
  - Analytics queries
- Applies:
  - Cardinality correctly
  - Proper terminal operations (First, Single, etc.)
- Uses:
  - Canonical expression fingerprinting (no constant values)
  - Bounded cache (MemoryCache with eviction)
- Removes:
  - ScalarAggregationWrapper
  - Expression.Invoke usage
  - Reflection-based aggregation

---

# WHAT I NEED FROM YOU

Generate a **complete implementation plan** with the following structure:

---

## 1. PHASED EXECUTION PLAN

Break the work into phases:

- Phase 1: Correctness (critical fixes)
- Phase 2: Performance & scalability
- Phase 3: Architectural refactor

For EACH phase include:

- Objective
- Exact changes
- Files/modules impacted
- Risk level (Low/Medium/High)
- Rollback strategy

---

## 2. TASK BREAKDOWN (VERY DETAILED)

For each issue:

- Describe the problem in technical terms
- Provide exact refactoring steps
- Show BEFORE vs AFTER structure (not full code, but clear enough)
- Identify dependencies between tasks

---

## 3. NEW COMPONENT DESIGN

Design the following components:

### SpecificationEvaluator
- Responsibilities
- Public API
- Internal flow
- Interaction with repositories

### Dispatchers
- DynamicDispatcher
- CompiledDispatcher
- AnalyticsDispatcher

Explain:
- When each is used
- How decision is made

---

## 4. EXPRESSION SYSTEM FIX

Provide a clear plan to:

- Replace Expression.Invoke usage
- Introduce ParameterRebinder / PredicateBuilder
- Ensure EF Core compatibility

---

## 5. CACHE REDESIGN

Define:

- Use Dsr.Architecture.Infrastructure.Caching
- Cache abstraction
- MemoryCache configuration (size, TTL, eviction)
- Key generation strategy (canonicalization)

---

## 6. ANALYTICS PIPELINE REDESIGN

Explain:

- How to remove ScalarAggregationWrapper
- How scalar aggregations should execute
- How GroupBy queries should be built safely

---

## 7. REPOSITORY SIMPLIFICATION

Show how ReadEFRepository should look AFTER refactor:

- Responsibilities reduced
- Delegation to evaluator

---

## 8. MIGRATION STRATEGY

This is critical.

Provide:

- Step-by-step migration WITHOUT breaking production
- How to introduce new pipeline alongside old one
- Feature flags or toggles if needed
- Safe rollout strategy

---

## 9. TESTING STRATEGY

Define:

- Unit tests required
- Integration tests (EF Core)
- Edge cases:
  - Single vs First behavior
  - Aggregations
  - Complex specifications
- Regression protection

---

## 10. PERFORMANCE VALIDATION

Explain:

- How to benchmark before vs after
- Metrics to track:
  - Query compilation reuse
  - Memory usage
  - Execution time

---

# IMPORTANT CONSTRAINTS

- Do NOT oversimplify
- Do NOT give generic advice
- Be concrete and actionable
- Assume a senior developer will execute this
- Prefer clarity over verbosity
- Avoid unnecessary abstractions

---

# OUTPUT FORMAT

Use:

- Clear sections
- Bullet points
- Diagrams (ASCII if needed)
- Pseudocode where helpful

---

# GOAL

The result should be a **real-world execution plan** that I can follow to refactor the system safely into an enterprise-grade persistence framework.
