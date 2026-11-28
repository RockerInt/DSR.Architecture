# SAFE MIGRATION PLAN: EF Core Specification Pipeline

**Author:** Staff+ Engineering
**Date:** 2026-04-06
**Status:** Draft — pending review
**Scope:** `Dsr.Architecture.Infrastructure.Persistence.EntityFramework` + `Dsr.Architecture.Domain.Specifications`

---

## IMPLEMENTATION STATUS

| Order | Phase | Action | Status | Files Changed |
|---|---|---|---|---|
| 1 | 1.1 | Expression.Invoke → ParameterRebinder | **DONE** | `ParameterRebinder.cs`, `SpecificationExtensions.cs` |
| 2 | 1.2 | Property name audit | **DONE** | `SpecificationComplexityAnalyzer.cs` |
| 3 | 1.3 | AnyAsync direct impl | **DONE** | `ReadEFRepository.cs` |
| 4 | 1.4 | CountAsync direct impl | **DONE** | `ReadEFRepository.cs` |
| 5 | 2.1 | Cardinality telemetry | **DONE** | `Observability/CardinalityTelemetry.cs` |
| 6 | 2.2 | Logging decorator | **DONE** | `Observability/LoggingSpecificationExecutor.cs` |
| 7 | 2.3 | Cache TryGet + metrics hook | **DONE** | `CompiledQueryCache.cs` |
| 8 | 2.4 | Translation guard | **DONE** | `Observability/TranslationGuard.cs` |
| 9 | 3.1 | Bounded cache behind flag | **DONE** | `Observability/BoundedCompiledQueryCache.cs`, `DependencyInjection.cs` |
| 10 | 3.2 | Feature flags | **DONE** | `Observability/PersistenceFeatureFlags.cs`, `DependencyInjection.cs` |
| 11 | 4.1 | Fix `ISpecificationEvaluator`/`SpecificationEvaluator` compilation errors | **DONE** | `Evaluators/ISpecificationEvaluator.cs`, `Evaluators/SpecificationEvaluator.cs` |
| 12 | 4.2 | Wire `ISpecificationEvaluator` + shadow mode in DI | **DONE** | `DependencyInjection.cs` |
| 13 | 4.3 | Add unit tests for `SpecificationEvaluator` | **DONE** | `tests/.../SpecificationEvaluatorTests.cs` (8 tests) |
| 14 | 5.1 | CanarySpecificationExecutor wrapping ISpecificationEvaluator | **DONE** | `Observability/CanarySpecificationExecutor.cs` |
| 15 | 5.2 | `UseNewSpecificationEvaluator` flag swaps pipeline in DI | **DONE** | `DependencyInjection.cs` |
| 16 | 5.3 | Canary integration tests | **DONE** | `tests/.../SpecificationEvaluatorTests.cs` (10 tests total) |
| 17 | 6.1 | `GetAsync` delegates to `ExecuteSingleAsync` | **DONE** | `ReadEFRepository.cs` |

---

## IMPLEMENTATION NOTES

The following remaining items from the original plan are deferred to future iterations without impacting current functionality.

| Item | Scope | Notes |
|---|---|---|
| Full ReadEFRepository simplification (3.3) | Reduce to ~120 lines | Deferred until canary proven in prod — carries higher risk |
| Distributed cache (Phase 7) | Share compiled queries across processes | Purely additive, behind feature flag |
| EfAggregateDispatcher (2.7) | Replace reflection-based aggregation with static dispatch | Perf-only, zero API impact |

---

## EXECUTIVE SUMMARY

This is NOT a rewrite. This is a **controlled, verifiable, incrementally-rolled migration** of an existing production persistence layer. Every change is gated behind observability, feature flags, or shadow validation before it touches the user-facing code path.

**Golden rules:**

1. No behavioral change ships without being first **detected and measured**
2. No old code path is removed until the new one proves **identical results** under production load
3. Every phase is **instantly revertible** via config flip — no code rollback required

---