# DEPRECATIONS

This file is the authoritative log of all deprecated symbols in the Dsr.Architecture
framework. Every `[Obsolete]` attribute in the codebase must have a corresponding entry here.

Format per entry:
- **Symbol** — fully qualified type or member
- **Package** — NuGet package name and version deprecated in
- **Reason** — why it is deprecated
- **Removal** — target major version for hard removal
- **Migration** — the replacement API or pattern

---

## [Tracked] MongoDB `SaveChangesAsync` cross-provider semantic divergence (C4 debt)

| Field       | Value |
|-------------|-------|
| **Symbol**  | `IUnitOfWork.SaveChangesAsync` — cross-provider semantic mismatch |
| **Package** | All persistence providers |
| **Reason**  | EF Core `SaveChangesAsync` commits the unit of work and returns affected rows (standard ORM behavior). MongoDB `UnitOfWork<TContext>.SaveChangesAsync` is a **transaction status indicator** that returns 1 if a session is active, 0 if not — it does NOT commit. This is by design (ISSUE-B6 fix: committing in SaveChangesAsync caused double-commit crashes when `CommitAsync` was called afterwards). ~~Dapper `UnitOfWork.SaveChangesAsync` commits but always returns 0.~~ **Fixed (Track 8, 2026-04-14):** Dapper now accumulates affected rows via `DapperDbContext.TrackAffectedRows` and returns the correct count from `SaveChangesAsync`. This three-way divergence has been reduced to a two-way divergence (EF Core vs MongoDB). |
| **Removal** | V15 — canonical semantic to be defined and normalized across remaining providers (EF Core, MongoDB) |
| **Migration** | **For MongoDB:** use explicit lifecycle management: `BeginTransactionAsync()` → operations → `CommitAsync()` or `ExecuteInTransactionAsync()`. Do not rely on `SaveChangesAsync` as a commit signal with MongoDB. The `IUnitOfWork.SaveChangesAsync` XML doc ("Commits all changes atomically") is incorrect for the MongoDB implementation and will be corrected in V15. |

**Risk note (Track 7, 2026-04-14):** `MongoUnitOfWork<TContext>.SaveChangesAsync` had a
secondary bug — it returned `1` even when no session was active (no-session path). Fixed in
v1.0.8: now returns `0` when `!_context.HasActiveSession`, consistent with
`UnitOfWork<TContext>` behavior and the existing regression test suite.

---

## [Tracked] `Dsr.Architecture.Result` V1 surface (RESULT-2026-Q2)

| Field       | Value |
|-------------|-------|
| **Symbol**  | `Result<T>.op_Implicit(Result<T>) → T?`, `Result<T>.op_Implicit(T) → Result<T>`, `Result<T>.ErrorMessages`, `Result.ErrorMessages`, `ErrorList` (type), `ResultStatus.NotFound`, `ResultStatus.Forbidden`, `ResultStatus.Unauthorized`, `ResultStatus.Conflict`, `Result<T>.NotFound(...)`, `Result<T>.Forbidden(...)`, `Result<T>.Unauthorized(...)`, `Result<T>.Conflict(...)` |
| **Package** | `Dsr.Architecture.Result` (current 1.0.0) |
| **Reason**  | The V1 Result surface bakes HTTP concerns into the core model, exposes a fragile string-bag error channel (`ErrorMessages`), and advertises implicit conversions that hide control-flow bugs (null-return on implicit `Result<T>→T?`). RESULT-2026-Q2 replaces this surface with `Outcome<T>` + catalog-backed `Error` + `ErrorCategory`; HTTP mapping is pushed to the edge package `Dsr.Architecture.Api`. See `docs/Refactors/Application/ResultPlan.md` and `ResultExecutionPlan.md`. |
| **Removal** | V15 (major bump at end of Phase 3). Phase 0 ships `[Obsolete(error:false)]`, Phase 1 promotes analyzer diagnostics to `warning`, Phase 3 deletes the V1 surface and ships Roslyn code-fixes (`Dsr.Architecture.ResultMigration.Analyzers`). |
| **Migration** | Replace implicit conversions with explicit `Result.Success(value)` / `result.GetValueOrThrow()`. Migrate `ErrorMessages`/`ErrorList` usages to `IReadOnlyList<Error>` with `ErrorCode` catalog entries. Move HTTP-flavored status mapping into `Dsr.Architecture.Api` via `OutcomeProblemDetailsMapper` (available Phase 1). Details in `docs/Refactors/Application/ResultPlan.md` §5. |

**Phase 0 risk note (RESULT-2026-Q2, 2026-04-20):** The framework's own `Dsr.Architecture.Result.Result` factory methods still reference the obsoleted members. `CS0618` is added to `NoWarn` in `src/Directory.Build.props` so framework internals build cleanly. Consumer projects see the warning. The NoWarn escape hatch is scheduled for removal at the end of Phase 2 when internals are fully on V2.

---

## [Removed] Sync repository methods — IReadRepository + IWriteRepository (V15)

| Field | Value |
|---|---|
| **Symbol** | All non-Async overloads on `IReadRepository<TId, TAggregate>` and `IWriteRepository<TId, TAggregate>`: `List`, `ListDynamic`, `Get`, `GetById`, `GetScalar`, `Any`, `Count`, `Add`, `AddRange`, `Update`, `Remove`, `RemoveById`, `RemoveRange` |
| **Package** | `Dsr.Architecture.Persistence.Abstractions`, `Dsr.Architecture.Infrastructure.Persistence.EntityFramework`, `Dsr.Architecture.Infrastructure.Persistence.Dapper`, `Dsr.Architecture.Infrastructure.Persistence.Mongo` |
| **Reason** | All sync methods are `.GetAwaiter().GetResult()` wrappers over async counterparts. Under concurrent load these block ThreadPool threads, exhausting the pool and causing latency spikes and timeouts — the canonical sync-over-async deadlock pattern. Violates CLAUDE.md F.2 (no sync-over-async). |
| **Removal** | V15 |
| **Migration** | Use the `Async` variant for every method: `ListAsync`, `ListDynamicAsync`, `GetAsync`, `GetByIdAsync`, `GetScalarAsync`, `AnyAsync`, `CountAsync`, `AddAsync`, `AddRangeAsync`, `UpdateAsync`, `RemoveAsync`, `RemoveByIdAsync`, `RemoveRangeAsync`. Pass a `CancellationToken` where available. |

---

## [Obsolete, error: true] EF 1.0.5 registration methods (FS-REL-02a-PERSISTENCE, ADR-REL-013)

| Field | Value |
|---|---|
| **Symbol** | `DependencyInjection.AddUnifiedPersistence<TContext>`, `AddReadOnlyPersistence<TContext>`, `AddWritePersistence<TContext>`, `AddTrackedDbContext<TContext>`, `AddMultiContextUnitOfWork` in `Dsr.Architecture.Infrastructure.Persistence.EntityFramework` |
| **Package** | `Dsr.Architecture.Infrastructure.Persistence.EntityFramework` (published 1.0.5; obsolete-as-error in 2.0, FS-REL-02a-PERSISTENCE, PR #35 (abde87c)) |
| **Reason** | The methods register 2-arity services against 3-arity open-generic implementations, so the container cannot be built (REL-001); `AddTrackedDbContext` and `AddMultiContextUnitOfWork` never register `IDbContextAccessor` and leave the repository constructor ambiguous (REL-041). Under CLAUDE.md §R.1 (1.x to 2.0) the accepted ADR-REL-013 and the 2.0 release-notes entry replace an `[Obsolete]` phase on 1.x; the bodies are unchanged (C.5: no old name with new semantics). |
| **Removal** | 3.0 |
| **Phase plan** | 2.0: `[Obsolete(error: true)]` (compile error CS0619), bodies unchanged. 3.0: methods deleted. |
| **Migration** | Per method, identical to the `[Obsolete]` message and to the 2.0 release notes (see the table below). |

| Method | Obsolete message (migration snippet) |
|---|---|
| `AddUnifiedPersistence<TContext>` | `Use services.AddEfPersistence<TContext>(o => …).AddRepository<TId, TAggregate>(); see the 2.0 release notes.` |
| `AddReadOnlyPersistence<TContext>` | `Use services.AddEfPersistence<TContext>(o => …).AddReadRepository<TId, TAggregate>(); see the 2.0 release notes.` |
| `AddWritePersistence<TContext>` | `Use services.AddEfPersistence<TContext>(o => …).AddWriteRepository<TId, TAggregate>(); see the 2.0 release notes.` |
| `AddTrackedDbContext<TContext>` | `Use services.AddEfPersistence<TContext>(o => …).EnlistInMultiContextUnitOfWork(); see the 2.0 release notes.` |
| `AddMultiContextUnitOfWork` | `Use .EnlistInMultiContextUnitOfWork() on each context: services.AddEfPersistence<TContext>(o => …).EnlistInMultiContextUnitOfWork(); see the 2.0 release notes.` |

---
