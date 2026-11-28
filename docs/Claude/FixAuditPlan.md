Now I have the complete violation landscape grounded in actual code. Executing the multi-agent orchestration.

---

# REMEDIATION SYSTEM — FULL EXECUTION

**Ground truth:** 47+ sync-over-async, 5 sources of non-determinism, 4 Newtonsoft.Json files, 3-way SaveChangesAsync divergence, `dynamic` on published public API, 12 files with `#region`, ~260 missing `ConfigureAwait(false)`.

---

## STEP 1 — PROBLEM DECOMPOSITION

### 🔴 Category A — Sync-Over-Async [CRITICAL]
| Sub-violation | Files | Count |
|---|---|---|
| `.GetAwaiter().GetResult()` in repo wrappers | EF (14), Dapper (14), Mongo (6+) | 42 |
| `.Result` blocking | WebUtilities.cs | 5 |

**Root cause:** Sync API surface on repositories was added by wrapping async methods. This creates ThreadPool starvation under load. Every sync wrapper is a loaded gun.

### 🔴 Category B — SaveChangesAsync Semantic Mismatch [CRITICAL]
| Provider | Behavior | Return |
|---|---|---|
| EF Core | Commits + returns rows changed | actual int |
| MongoDB UnitOfWork | Does NOT commit, returns session status | 0 or 1 |
| MongoDB MongoUnitOfWork | Commits, returns 1 always | 1 (even if 0 rows) |
| Dapper UnitOfWork | Calls Commit() but returns 0 | always 0 |

**Root cause:** Three providers implemented `SaveChangesAsync` with different semantic contracts. Consumer code switching providers gets silently wrong behavior — the canonical Cardinal Rule C4 violation.

### 🟠 Category C — Non-Determinism [HIGH]
| Location | Pattern | Impact |
|---|---|---|
| `Entity.cs:25` | `CreateDate = DateTime.UtcNow` | Every entity construction is non-deterministic |
| `DomainEvent.cs:15` | `OccurredOnUtc = DateTime.UtcNow` | Every event timestamp is non-deterministic |
| `ValidationCollector.DateTimeExtensions.cs:31,53` | `DateTime.UtcNow` in comparisons | Validation comparisons drift |
| DistributedIntegrationTests | `DateTimeOffset.UtcNow` in assertions | Flaky test |

### 🟠 Category D — Dynamic Keyword on Public API [HIGH]
| Location | Violation | Migration Status |
|---|---|---|
| `IEntity.Id: dynamic?` | F.1 — published contract | Legacy — `IEntity<TId>` is the successor |
| `Entity.Id: dynamic?` | F.1 — constructor param | Legacy — `Entity<TId>` is the successor |
| `ListDynamic`/`ListDynamicAsync` | F.1 — these ARE the analytics feature | Requires `ExpandoObject` or typed projection |

### 🟡 Category E — Newtonsoft.Json [MEDIUM]
| File | Usage |
|---|---|
| TryCatch.cs + TryCatchExtensions.cs | JSON error serialization |
| Utilities.cs + WebUtilities.cs | General JSON + HTTP response handling |

**Root cause:** Newtonsoft was the standard pre-.NET 6. Now banned by CLAUDE.md F.3.

### 🟡 Category F — Missing ConfigureAwait(false) [MEDIUM/SYSTEMIC]
**Scope:** ~260 await calls across all infrastructure packages lack `.ConfigureAwait(false)`. One file (`PersistenceVerificationHostedService.cs`) is the only compliant example in the entire codebase.

### 🟢 Category G — Regions [LOW/MECHANICAL]
28 `#region` directives across 12 files. All in repository implementations and abstractions.

### 🟢 Category H — Obsolete Without Removal Version [LOW]
Audit cited `MongoDbContext.ExecuteInTransactionAsync` needs `[Obsolete]` with removal version. Scan confirms no `[Obsolete]` attributes exist anywhere — the annotation was never added.

---

## STEP 2 — STRATEGY DESIGN (Remediation Architect)

**Guiding constraint:** No big-bang refactors. Each track must be independently committable, buildable, and testable.

### Phased Migration Plan

```
Phase 1: Zero-risk mechanical fixes (T0-T1, autonomous)
  → ConfigureAwait(false) via analyzer enforcement
  → #region removal (28 files, mechanical)
  → [Obsolete] with version on MongoDbContext.ExecuteInTransactionAsync

Phase 2: Deprecation pipeline start (T2, requires ack)
  → [Obsolete] on non-generic IEntity / Entity → IEntity<TId> migration
  → [Obsolete] on sync repository methods → async-only future
  → Entity.CreateDate TimeProvider injection (domain change, T2)

Phase 3: Newtonsoft.Json migration (T3, major version prep)
  → TryCatch + Utilities migrate to System.Text.Json
  → Coordinate with SemVer bump in package versioning

Phase 4: SaveChangesAsync normalization (T3, major version)
  → Define canonical semantic: "commits active transaction, returns affected count"
  → Normalize Dapper and MongoDB implementations
  → Major version bump required

Phase 5: Sync-over-async elimination (T3, breaking)
  → Remove all sync wrappers from public repository interfaces
  → Add [Obsolete] in Phase 2 to create migration window
  → Remove in major version bump
```

**Sequencing rationale:**
- Phases 1-2 can ship as minor version bumps (additive deprecations, no removals)
- Phases 3-5 are coordinated into a single major version bump to minimize consumer disruption
- Phase 2 deprecations create a minimum 2-minor-version migration window per CLAUDE.md H

---

## STEP 3 — AGENT CHALLENGE

**Domain & API Guardian challenge:**

Phase 2 (`[Obsolete]` on non-generic `IEntity`) is NOT safe to do in one shot. `IEntity` is the base interface of every entity in every downstream system. Marking it obsolete without a DEPRECATIONS.md entry, a compiler-warning-suppression strategy for existing code, and a migration path document is a compliance failure on the deprecation pipeline rule (C5). The `[Obsolete]` must include the removal version AND a migration document must exist before the attribute ships.

**Determinism Engineer challenge:**

Entity.CreateDate fix (Phase 2) is more complex than "inject TimeProvider." The Entity base class is a pure domain type — injecting `TimeProvider` as a constructor dependency would violate E.4 (aggregates have no infrastructure dependencies). The safe fix is a `TimeProvider`-aware factory or accepting `DateTime` as a constructor parameter instead of defaulting. Both are T2 changes. The factory approach is preferred since it keeps domain types pure.

**Concurrency Expert challenge:**

The sync wrapper removal (Phase 5) cannot simply delete the sync methods. Downstream consumers calling `List(specification)` instead of `ListAsync(specification)` will get compile errors across potentially dozens of services. The deprecation window (Phase 2) must be long enough and the migration tooling (IDE fix, Roslyn analyzer) must exist before removal. Recommendation: the `[Obsolete(error: true)]` escalation to compile error must not happen until the major version, and it must be advertised in release notes.

**SRE & Risk Engineer challenge:**

Phase 4 (SaveChangesAsync normalization) has the highest production risk. The MongoDB UnitOfWork currently has TWO conflicting implementations (`UnitOfWork.cs` which does NOT commit vs `MongoUnitOfWork.cs` which DOES commit). This is not just a cross-provider semantic issue — it's an intra-provider bug. Any downstream using `UnitOfWork.cs` variant is silently not committing. This must be treated as a **bug fix**, not a semantic normalization, and shipped as a patch to the MongoDB package with a critical changelog notice. Do NOT wait for the major version bump for this specific bug.

---

## STEP 4 — FINAL REMEDIATION PLAN

### Track 1 — ConfigureAwait(false) [Mechanical, Phase 1]

| Field | Value |
|---|---|
| Root cause | All infrastructure async methods missing `.ConfigureAwait(false)`, creating deadlock risk in consumers with SynchronizationContext (ASP.NET classic, WPF, Blazor Server) |
| Fix strategy | Enable CA2007 analyzer in `Directory.Build.props` as warning-as-error; run `dotnet format` analyzers to auto-fix; verify with grep |
| Migration | Immediate fix — no public API surface change |
| Risk | **LOW** — additive behavior on library code. ConfigureAwait(false) only removes context capture, which framework code should never depend on |
| Effort | ~2 hours — add analyzer, run format, review diff |

### Track 2 — Region Removal [Mechanical, Phase 1]

| Field | Value |
|---|---|
| Root cause | CLAUDE.md G forbids `#region`. 28 regions in 12 files are navigation aids that mask file complexity (the regions for "Sync Methods" / "Async Methods" actually indicate the deeper structural problem: these files are too long) |
| Fix strategy | Remove all `#region`/`#endregion` directives. Do NOT reorganize code — remove only |
| Migration | Immediate, T0 hygiene |
| Risk | **NONE** — `#region` has zero runtime effect |
| Effort | 30 minutes, mechanical |

### Track 3 — MongoDbContext.ExecuteInTransactionAsync Obsolete [Phase 1]

| Field | Value |
|---|---|
| Root cause | Existing method needs deprecation annotation before removal, but no `[Obsolete]` exists |
| Fix strategy | Add `[Obsolete("Use ExecuteInSessionAsync. Removal: V15. See DEPRECATIONS.md")]` |
| Migration | Requires DEPRECATIONS.md entry to exist first |
| Risk | **LOW** — warning only, no runtime change |
| Effort | 15 minutes |

### Track 4 — IEntity / Entity Dynamic Deprecation [Phase 2, requires T3 ack]

| Field | Value |
|---|---|
| Root cause | `IEntity.Id: dynamic?` and `Entity(dynamic? id)` are published public contracts. The `dynamic` keyword violates F.1. But these ARE the public API; removing them is a breaking change |
| Fix strategy | Two-step: (1) Add `[Obsolete("Use IEntity<TId>. Removal: V16. See DEPRECATIONS.md")]` to `IEntity` (non-generic), deprecate `Entity` non-generic class. (2) Ensure `IEntity<TId>` / `Entity<TId>` are the recommended path in all documentation |
| Migration | Deprecation only now; removal in V16 (major bump). DEPRECATIONS.md entry required before shipping |
| Risk | **MEDIUM** — every downstream that uses `IEntity` directly gets a compiler warning. Most will use `IEntity<TId>`. Suppressible. |
| Effort | 2-3 hours (attribute + DEPRECATIONS.md entry + package version bump) |

### Track 5 — Entity.CreateDate / DomainEvent.OccurredOnUtc TimeProvider [Phase 2, T2]

| Field | Value |
|---|---|
| Root cause | Domain types use `DateTime.UtcNow` directly, making them non-deterministic in tests and time-dependent in production |
| Fix strategy | **Do NOT inject TimeProvider into Entity constructors.** Instead: change `CreateDate` to require explicit DateTime parameter in Entity constructor (default stays for backward compat as `DateTime.UtcNow` but test code can pass `TimeProvider.GetUtcNow()`). For DomainEvent: same approach — change `OccurredOnUtc` init to require the time at construction site |
| Migration | **T2 — public constructor signature change.** Requires ack. Entity<TId> constructor becomes `protected Entity(TId id, DateTime? createDate = null)` where null → UtcNow. This is backward compatible for existing `new()` calls |
| Risk | **MEDIUM** — if downstream uses the Entity constructor directly (unusual, aggregates typically have private constructors + factory methods), they see behavioral change only if they pass explicit time |
| Effort | 3-4 hours |

**Concurrency Expert amendment:** ValidationCollector.DateTimeExtensions comparison `DateTime.UtcNow` is acceptable — it's semantically correct for "must be in the future/past relative to now." No fix needed.

### Track 6 — Sync-over-Async Deprecation [Phase 2, T3 preparation]

| Field | Value |
|---|---|
| Root cause | All sync repository methods are wrappers around async: `List(spec) => ListAsync(spec).GetAwaiter().GetResult()`. Under ThreadPool pressure (high concurrency, many tasks queued), this blocks a ThreadPool thread while waiting, starving other work |
| Fix strategy | Add `[Obsolete("Sync repository methods are deprecated and will be removed in V15. Use async variants. Removal: V15")]` to ALL sync methods on IReadRepository and IWriteRepository. Create DEPRECATIONS.md entry. Sync implementations remain functional for migration window |
| Migration | Deprecation now. Removal in V15. This starts the 2-minor-version window mandated by CLAUDE.md H |
| Risk | **MEDIUM** — downstream gets compiler warnings. Sync methods still work. |
| Effort | 4-6 hours (all three providers + abstractions interface) |

**SRE amendment:** WebUtilities.cs `.Result` blocking is different — these are utility methods in a utilities package, not repository layer. Same fix applies: `[Obsolete]` + async-only path preferred. Lower priority than persistence layer.

### Track 7 — MongoDB UnitOfWork Bug Fix [Phase 2 HOTFIX — NOT Phase 4]

| Field | Value |
|---|---|
| Root cause | **BUG (not design):** `UnitOfWork.cs` in MongoDB package returns a status indicator without committing. `MongoUnitOfWork.cs` actually commits. Two implementations with contradictory behavior exist in the same package. Downstream using the non-committing variant loses data silently |
| Fix strategy | (1) Immediately mark `UnitOfWork` (the non-committing one) as `[Obsolete("This implementation does not commit transactions. Use MongoUnitOfWork. Removal: V15")]`. (2) In V15: remove `UnitOfWork` entirely, keep only `MongoUnitOfWork`. (3) Align `MongoUnitOfWork.SaveChangesAsync` to return actual count (not always 1) |
| Migration | **Immediate hotfix for the Obsolete + warning.** The semantic normalization (returning actual count) is a patch version since it fixes incorrect behavior |
| Risk | **HIGH for doing nothing.** Low risk for adding Obsolete. Medium risk for semantic fix (consumers checking `== 1` vs `> 0`) |
| Effort | 3-4 hours |

### Track 8 — Dapper SaveChangesAsync Semantic Fix [Phase 4]

| Field | Value |
|---|---|
| Root cause | Returns `0` always. Correct behavior: return actual rows affected |
| Fix strategy | Dapper UnitOfWork must accumulate affected-row counts from executed operations and return the sum in SaveChangesAsync |
| Migration | This is a **bug fix** once SaveChangesAsync returns 0 instead of actual count. But some consumers may test for `== 0` meaning "no error" rather than "no rows." Breaking if so |
| Risk | **MEDIUM** — coordinate with consumers, add to release notes |
| Effort | 4-6 hours |

### Track 9 — Newtonsoft.Json Migration [Phase 3, T3]

| Field | Value |
|---|---|
| Root cause | `TryCatch` and `Utilities` packages use Newtonsoft.Json. CLAUDE.md F.3 bans it |
| Fix strategy | Migrate to `System.Text.Json`. Key differences: `JsonConvert.SerializeObject` → `JsonSerializer.Serialize`; `JObject`/`JToken` → `JsonDocument`/`JsonElement`. TryCatch's JSON error formatting and Utilities' HTTP response deserialization both need type-safe replacements |
| Migration | **T3 — behavioral difference between Newtonsoft and STJ for certain edge cases** (null handling, date formats, polymorphism). Requires integration test parity verification before shipping |
| Risk | **MEDIUM-HIGH** — behavioral divergence risk in edge cases. Needs parity test suite |
| Effort | 8-12 hours (4 files, parity testing) |

### Track 10 — CA2007 Enforcement Automation [Phase 1]

| Field | Value |
|---|---|
| Root cause | ConfigureAwait(false) gap is systemic — not a design issue but a missing process gate |
| Fix strategy | Add `<AnalysisLevel>latest-recommended</AnalysisLevel>` + `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` scoped to CA2007 in `Directory.Build.props`. Then run `dotnet format --verify-no-changes` as CI step |
| Migration | Immediate + automated. Does not require manual file-by-file fix first — CA2007 auto-fix handles it |
| Risk | **LOW** — may produce build failures in CI until all instances fixed (expected, intentional gate) |
| Effort | 1 hour (Directory.Build.props + CI config) + 2-3 hours to fix all instances |

---

## STEP 5 — EXECUTION PROMPTS

These are ready-to-run prompts for this Claude Code session. Run them in order. Each is scoped to one track.

---

### Prompt 1 — Region Removal (Track 2) — Safe to run now

```
You are the Determinism Engineer on the DSR.Architecture remediation team.

Task: Remove all #region and #endregion directives from .cs files under:
  /Users/jjimenez/Documents/Code/DSR.Architecture/src

Constraints:
- Remove ONLY the #region and #endregion lines themselves
- Do NOT reorganize, move, or reorder any code
- Do NOT change any logic, formatting, or comments other than the region markers
- VERIFY the file compiles after changes (check for mismatched if any)

The 12 files affected are:
1. src/Dsr.Architecture.Domain.Specifications/Specification.cs
2. src/Dsr.Architecture.Infrastructure.Caching/MultiLayer/MultiLayerCacheCoordinator.cs
3. src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperReadRepository.cs
4. src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperRepository.cs
5. src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperWriteRepository.cs
6. src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/CompiledQueries/AutoCompiledSpecificationExecutor.cs
7. src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/CompiledQueries/Extensions/SpecificationQueryBuilder.cs
8. src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/EFRepository.cs
9. src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/ReadEFRepository.cs
10. src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/WriteEFRepository.cs
11. src/Dsr.Architecture.Persistence.Abstractions/IReadRepository.cs
12. src/Dsr.Architecture.Persistence.Abstractions/IWriteRepository.cs

After removing regions, confirm: count of #region remaining = 0.
Run: grep -r "#region" src/ to verify.
```

---

### Prompt 2 — CA2007 Enforcement (Track 10) — Safe to run now

```
You are the Concurrency & Async Expert on the DSR.Architecture remediation team.

Task: Enable CA2007 (ConfigureAwait) analyzer enforcement across all infrastructure projects.

Step 1: Read /Users/jjimenez/Documents/Code/DSR.Architecture/Directory.Build.props
  (it may not exist — create it if missing)

Step 2: Add these properties to ensure CA2007 is enforced as a warning:
  <PropertyGroup>
    <Nullable>enable</Nullable>
    <TreatWarningsAsErrors>false</TreatWarningsAsErrors>
    <!-- ConfigureAwait enforcement -->
    <WarningsAsErrors>CA2007</WarningsAsErrors>
  </PropertyGroup>

Step 3: Add ConfigureAwait(false) to all await expressions in these files:
  - src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperReadRepository.cs
  - src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperWriteRepository.cs
  - src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/ReadEFRepository.cs
  - src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/WriteEFRepository.cs
  - src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Repositories/MongoReadRepository.cs
  - src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Repositories/MongoWriteRepository.cs

For each file: read it first, then add .ConfigureAwait(false) after every await expression
that doesn't already have it. Pattern to fix: `await X` → `await X.ConfigureAwait(false)`

Constraint: Do NOT change any other logic. Do NOT add/remove methods. Formatting only.
```

---

### Prompt 3 — MongoDB UnitOfWork Bug Fix (Track 7) — Hotfix

```
You are the SRE & Risk Engineer on the DSR.Architecture remediation team.

Task: Fix the critical MongoDB UnitOfWork bug — the non-committing UnitOfWork must be 
deprecated immediately to prevent data loss.

Context:
- MongoUnitOfWork.cs COMMITS the transaction (correct)
- UnitOfWork.cs returns a status indicator WITHOUT committing (BUG — data loss risk)
- Both exist in src/Dsr.Architecture.Infrastructure.Persistence.Mongo/

Step 1: Read both files:
  - src/Dsr.Architecture.Infrastructure.Persistence.Mongo/UnitOfWork/UnitOfWork.cs
  - src/Dsr.Architecture.Infrastructure.Persistence.Mongo/UnitOfWork/MongoUnitOfWork.cs

Step 2: On the non-committing UnitOfWork class, add at the class declaration:
  [Obsolete("This implementation does not commit transactions and risks data loss. " +
            "Use MongoUnitOfWork instead. Removal: V15. See DEPRECATIONS.md.")]

Step 3: Create or append to DEPRECATIONS.md at the repo root:
  ## [Deprecated] MongoDB UnitOfWork (non-committing)
  - **Symbol:** Dsr.Architecture.Infrastructure.Persistence.Mongo.UnitOfWork.UnitOfWork
  - **Reason:** Does not commit the MongoDB session transaction. Use MongoUnitOfWork.
  - **Removal version:** V15
  - **Migration:** Replace new UnitOfWork(...) with new MongoUnitOfWork(...)
  - **Deprecated in:** [current version]

Step 4: Verify MongoUnitOfWork.SaveChangesAsync — confirm it actually calls 
  CommitTransactionAsync. If line 82 returns 1 unconditionally even when no session,
  fix it to return 0 when no active session (not 1).

Risk constraint: Do NOT change IUnitOfWork signature. Only the implementation.
```

---

### Prompt 4 — Sync Method Deprecation (Track 6) — Phase 2

```
You are the Domain & API Guardian on the DSR.Architecture remediation team.

Task: Add [Obsolete] deprecation annotations to ALL sync repository methods 
across abstractions and all three providers.

Context: The sync methods (.GetAwaiter().GetResult() wrappers) violate CLAUDE.md F.2 
and create ThreadPool starvation risk. They must be deprecated before removal in V15.

Step 1: Read these files:
  - src/Dsr.Architecture.Persistence.Abstractions/IReadRepository.cs
  - src/Dsr.Architecture.Persistence.Abstractions/IWriteRepository.cs
  - src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/ReadEFRepository.cs
  - src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/WriteEFRepository.cs
  - src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperReadRepository.cs
  - src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperWriteRepository.cs
  - src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Repositories/MongoReadRepository.cs
  - src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Repositories/MongoWriteRepository.cs

Step 2: Identify all sync methods (non-async overloads) in these files.
  Pattern: method returns non-Task type but delegates to an Async counterpart.
  Example: Result<T> List(spec) => ListAsync(spec).GetAwaiter().GetResult()

Step 3: Add this attribute above each sync method signature:
  [Obsolete("Sync repository methods cause ThreadPool starvation. " +
            "Use the Async variant. Removal: V15. See DEPRECATIONS.md.")]

  Apply to: interface declarations AND implementation class methods.

Step 4: Add entries to DEPRECATIONS.md for the sync API surface group:
  ## [Deprecated] Sync repository methods (IReadRepository + IWriteRepository)
  - **Pattern:** All non-Async overloads (List, GetById, Find, Add, Update, Delete, etc.)
  - **Reason:** .GetAwaiter().GetResult() wrappers cause ThreadPool starvation
  - **Removal version:** V15
  - **Migration:** Use ListAsync, GetByIdAsync, FindAsync, AddAsync, UpdateAsync, DeleteAsync
  - **Deprecated in:** [current version]

Constraint: Do NOT remove the methods. Only annotate. Methods must remain functional.
Do NOT add [Obsolete] to Async variants.
```

---

### Prompt 5 — Entity Non-Determinism Fix (Track 5) — Phase 2

```
You are the Determinism Engineer on the DSR.Architecture remediation team.

Task: Fix non-deterministic DateTime.UtcNow usage in domain entity construction.

Context: 
- Entity.CreateDate defaults to DateTime.UtcNow at property initialization
- DomainEvent.OccurredOnUtc defaults to DateTime.UtcNow at property initialization
- These make entities untestable without real clock passage and date assertions non-deterministic
- CONSTRAINT: Do NOT inject TimeProvider into Entity — domain types must have zero infrastructure dependencies (CLAUDE.md E.4)

Files to read first:
  - src/Dsr.Architecture.Domain/Entities/Entity.cs
  - src/Dsr.Architecture.Domain/Events/DomainEvent.cs

Fix strategy for Entity.cs:
  Change: public DateTime CreateDate { get; set; } = DateTime.UtcNow;
  To:     public DateTime CreateDate { get; set; }
  
  Change the constructor to accept an optional DateTime parameter:
  protected Entity(dynamic? id, DateTime? createDate = null)
  {
      Id = id;
      CreateDate = createDate ?? DateTime.UtcNow;
  }
  And for Entity<TId>:
  protected Entity(TId id, DateTime? createDate = null) : base(id, createDate) { }

  This preserves backward compatibility (no args = UtcNow) while allowing 
  test code to pass a deterministic timestamp.

Fix strategy for DomainEvent.cs:
  Change: public DateTime OccurredOnUtc { get; init; } = DateTime.UtcNow;
  To: The DomainEvent constructor (or record primary constructor) should accept 
  DateTime occurredOnUtc as a parameter with default = DateTime.UtcNow.

Risk: These are PROTECTED constructors. If downstream aggregates call base(id) with 
no createDate, behavior is unchanged (they get UtcNow as before). This is backward compatible.

After editing: confirm no public constructor signatures changed. Only protected/internal constructors.
```

---

### Prompt 6 — IEntity Dynamic Deprecation (Track 4) — Phase 2, requires ack first

> ⚠️ **REQUIRES MAINTAINER ACKNOWLEDGMENT BEFORE RUNNING**
>
> This is a T3 change. Running it will produce compiler warnings across all downstream systems consuming non-generic `IEntity`. Run only after confirming in DEPRECATIONS.md that this is intentional.

```
You are the Domain & API Guardian on the DSR.Architecture remediation team.

Task: Start the deprecation pipeline for non-generic IEntity and Entity (the dynamic-Id variants).

PREREQUISITE: This prompt must only run after DEPRECATIONS.md has an entry for IEntity deprecation.
Check first — if DEPRECATIONS.md does not have an entry for IEntity, STOP and report back.

Files to read:
  - src/Dsr.Architecture.Domain/Entities/IEntity.cs
  - src/Dsr.Architecture.Domain/Entities/Entity.cs

Step 1: On the non-generic IEntity interface declaration, add:
  [Obsolete("IEntity with dynamic Id is deprecated. Use IEntity<TId> for type-safe identity. " +
            "Removal: V16. See DEPRECATIONS.md.")]

Step 2: On the non-generic Entity class declaration, add:
  [Obsolete("Entity with dynamic Id is deprecated. Use Entity<TId>. Removal: V16. See DEPRECATIONS.md.")]

Step 3: Do NOT mark IEntity<TId> or Entity<TId> as obsolete — these are the migration targets.

Step 4: Add DEPRECATIONS.md entry:
  ## [Deprecated] IEntity (non-generic, dynamic Id)
  - **Symbol:** Dsr.Architecture.Domain.Entities.IEntity
  - **Reason:** dynamic Id property violates CLAUDE.md F.1 (no dynamic in public signatures)
  - **Removal version:** V16
  - **Migration:** Use IEntity<TId> with explicit Id type parameter
  - **Deprecated in:** [current version]

Constraint: Do NOT change any method signatures. Do NOT remove any members.
Only add [Obsolete] attribute at the class/interface level.
```

---

## OUTPUT 5 — RISK ANALYSIS

### System-Level Risk Matrix

| Risk | Severity | Probability | Mitigation |
|---|---|---|---|
| MongoDB UnitOfWork data loss (existing bug) | **CRITICAL** | High if using UnitOfWork.cs variant | Hotfix deprecation (Prompt 3) immediately |
| ThreadPool starvation from sync wrappers | **HIGH** | Manifests under concurrent load | Deprecate now (Prompt 4), remove in V15 |
| SaveChangesAsync semantic divergence | **HIGH** | Any cross-provider code comparing return values | Normalize in next major version |
| Entity CreateDate non-determinism in tests | **MEDIUM** | Every test that asserts on CreateDate | Fix with backward-compatible constructor (Prompt 5) |
| Newtonsoft.Json edge cases after migration | **MEDIUM** | STJ has different null/date/polymorphism behavior | Parity test suite required before shipping Prompt 9 |
| Downstream compiler warnings from [Obsolete] | **LOW** | All sync-method callers, IEntity callers | Expected — this IS the migration signal |
| ConfigureAwait behavioral change | **NEGLIGIBLE** | Framework code should never depend on context capture | Safe |
| Region removal build break | **NONE** | Zero runtime effect | Safe |

### Safe Execution Order

```
NOW (Phase 1, no approval needed):
  Prompt 1 → Region removal        (zero risk)
  Prompt 2 → ConfigureAwait        (low risk)
  Prompt 3 → MongoDB hotfix        (critical bug fix)

AFTER ACK (Phase 2, T2 approval):
  Prompt 5 → Entity DateTime       (protected constructor, backward compat)
  Prompt 4 → Sync deprecations     (warnings only, methods still work)

AFTER EXPLICIT T3 ACK:
  Prompt 6 → IEntity dynamic       (warnings to ALL downstream consumers)

MAJOR VERSION (Phase 3-5, coordinate):
  Prompt 9 (not generated) → Newtonsoft.Json migration
  Track 8 → Dapper SaveChanges normalization
  Track 5 removal phase → Remove sync wrappers
```

---

**Standing recommendation from the system:** The MongoDB non-committing UnitOfWork is a production bug, not technical debt. It should be treated as a hotfix P0, not queued behind the phased plan. Any system using `Dsr.Architecture.Infrastructure.Persistence.Mongo.UnitOfWork.UnitOfWork` (not `MongoUnitOfWork`) is silently losing writes under transactional load.

Which track do you want to execute first?