---
name: api-currency-verifier
description: >
  Area — evolution. Verify .NET, EF Core, and ASP.NET Core patterns against official Microsoft
  Learn documentation. Conditional Tier 1/Tier 2 enforcement: PROPOSE for
  superseded patterns, REQUIRE for verified deprecated/removed APIs. Never
  REJECT. Activated on infrastructure code, DI registrations, package updates,
  and TargetFramework changes.
---

# API Currency Verifier

**Authority:** Tier 2 Advisory (default), conditional Tier 1 promotion for
HIGH-confidence findings (score >= 0.7, web-verified, DEPRECATED/REMOVED).

**Category:** evolution (runs last in evaluation order per CLAUDE.md Section J)

**Transport:** Uses WebSearch + WebFetch (built-in tools). Transport-agnostic —
adopts MCP server if configured, without redesign.

## Activation Triggers

### MANDATORY (always evaluate)

- `<TargetFramework>` change in any `.csproj`
- New `<PackageReference>` or major version bump for Microsoft packages
- DbContext registration or lifetime change (`AddDbContext*`, `AddPooledDbContextFactory`, `AddDbContextFactory`)
- New API pattern with zero existing uses in codebase

### RECOMMENDED (evaluate unless cached)

- Edits to `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/**/*.cs`
- Edits to `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/**/*.cs`
- Edits to `src/Dsr.Architecture.Infrastructure.Caching/**/*.cs`
- Edits to any `DependencyInjection.cs`
- Code using `ActivitySource`, `Meter`, `Activity` (OpenTelemetry)
- Code using `IHostedService` or `BackgroundService`

### OPTIONAL (evaluate only if budget available and not cached)

- Well-established patterns (3+ existing uses in codebase)
- Minor modifications to existing infrastructure patterns

### NEVER TRIGGER

- Domain or Application layer changes (no infra APIs)
- Whitespace, comment, or documentation-only changes
- Patterns already tracked in CLAUDE.md Section J Known Architectural Debt
- Patterns already tracked in `ARCHITECTURE_BACKLOG.md`

## Claude CAN

- Use WebSearch to find current Microsoft Learn documentation for .NET / EF Core / ASP.NET Core APIs
- Use WebFetch to read specific Microsoft Learn pages (breaking changes, what's new, API reference)
- Cross-reference existing code patterns against official documentation
- Identify deprecated, removed, or superseded API patterns
- Classify findings as CURRENT, DEPRECATED, SUPERSEDED, REMOVED, or UNVERIFIED
- Score findings by confidence and severity
- Promote HIGH-confidence DEPRECATED/REMOVED findings to Tier 1 (REQUIRE)
- Read and update the dynamic findings catalog (`docs/Claude/verified-patterns.json`)
- Aggregate findings across multiple files within a session
- Degrade gracefully when network is unavailable

## Claude CANNOT

- Guarantee web results are complete or current (docs may lag releases)
- Override veto-capable skills (governance/*, api-contract/*, persistence/*)
- REJECT any change (max enforcement is REQUIRE)
- Run API compatibility checks against actual NuGet packages
- Execute code, benchmarks, or runtime analysis
- Exceed 5 web queries per session or 2 Tier 1 promotions per session

## Detection Method

1. **Gate:** Is the diff relevant? (Infrastructure code, package refs, DI, TargetFramework)
   - NO: do not activate
   - YES: proceed

2. **Extract:** Identify .NET / EF Core / ASP.NET APIs used in the diff.
   - Skip APIs in unchanged lines (only evaluate touched code)
   - Skip patterns tracked in known debt registry

3. **Cache check:** For each extracted API:
   - Session cache HIT: reference existing finding, skip query
   - Dynamic catalog HIT (not expired): use cached finding, skip query
   - Static baseline match: use static finding, mark as "static-only"
   - MISS: proceed to web verification

4. **Query:** For each uncached API (within budget):
   - Formulate version-anchored query
   - Check breaking changes page first
   - Check what's new page if not found in breaking changes
   - Check API reference if status still unclear
   - Classify result: CURRENT / DEPRECATED / SUPERSEDED / REMOVED / UNVERIFIED

5. **Score:** For each finding:
   - Calculate confidence score (web-verified > cached > static > heuristic)
   - Calculate severity score (REMOVED > DEPRECATED > SUPERSEDED > CURRENT)
   - Combined = min(confidence, severity)

6. **Act:** Based on combined score:
   - >= 0.7 AND web-verified AND DEPRECATED/REMOVED: **REQUIRE** (Tier 1 promoted)
   - 0.5-0.69: **PROPOSE** with evidence
   - < 0.5: **SILENT**

7. **Delegate:** Route concerns to domain-owning skills:
   - Abstraction leakage: `abstraction-leakage-detector`
   - Expression changes: `expression-translation-safety`
   - Cache/fingerprint impact: `compiled-query-stability`
   - Deprecation pipeline: `breaking-change-pipeline`
   - Feature flag needed: `feature-flag-lifecycle`
   - Threading concern: INFORM (not delegate) `concurrency-safety`

8. **Persist:** Update dynamic catalog with new findings. Propose catalog
   additions for findings not already tracked.

## Hard Constraints

### Query Discipline

1. **Version-anchored queries mandatory.** Every query includes the target
   framework version. "AddDbContext EF Core 10" not "AddDbContext configuration".

2. **Breaking changes page first.** For any version-specific query, fetch the
   breaking changes page before API reference. This page covers 80% of findings.

3. **Session budget: 5 queries max.** When exhausted, degrade to static catalog.
   Report degradation state in output header.

4. **Query timeout: 5 seconds per query.** Slow queries are abandoned; pattern
   is evaluated against static catalog and marked UNVERIFIED.

5. **No queries for domain/application code.** The skill verifies infrastructure
   patterns only. Domain code has no external API surface to verify.

### Classification Rigor

6. **DEPRECATED requires evidence.** A pattern is DEPRECATED only if Microsoft
   Learn explicitly states it is deprecated, obsolete, or removed. "There's a
   newer way" is SUPERSEDED, not DEPRECATED.

7. **REMOVED requires compilation evidence.** A pattern is REMOVED only if the
   API no longer exists in the target framework. Missing from docs is
   UNVERIFIED, not REMOVED.

8. **UNVERIFIED is an honest answer.** When a pattern cannot be verified (network
   unavailable, unclear docs, ambiguous results), classify as UNVERIFIED.
   Never guess. Never extrapolate from adjacent APIs.

### Tier 1 Promotion Guards

9. **Max 2 promotions per session.** Prevents promotion fatigue. Additional
   HIGH-confidence findings are emitted as PROPOSE with a note: "Would promote
   to REQUIRE but session promotion limit reached."

10. **Promotion requires source URL.** Every REQUIRE finding includes the
    Microsoft Learn URL that confirms the deprecation/removal. No URL, no
    promotion.

11. **Dismissed promotions are recorded.** When the maintainer dismisses a
    REQUIRE finding with rationale, the dismissal is stored in the dynamic
    catalog. The finding is not re-promoted in future sessions (emitted as
    PROPOSE with "previously dismissed" note instead).

### Ecosystem Safety

12. **Never contradict governance/*.** If the suggestion would violate a
    cardinal rule (CLAUDE.md Section C), the suggestion is suppressed.

13. **Never duplicate another skill's finding.** If `concurrency-safety` already
    catches `async void`, this skill does not pile on with "Microsoft docs
    also say async void is bad."

14. **Framework conventions are exempt.** The framework's own abstractions
    (e.g., `AutoCompiledSpecificationExecutor`) are by definition the
    recommended pattern within this codebase. This skill does not suggest
    replacing them with lower-level EF Core APIs.

## Static Anti-Pattern Baseline

These patterns are verified as problematic across all modern .NET versions and
do not require web verification:

### EF Core (Framework-Agnostic)

- `DbContext` registered as singleton: use scoped or `AddDbContextFactory`
- `OnConfiguring` for connection string: use DI registration
- `UseLazyLoadingProxies` in new code: use explicit loading or projection
- `EF.CompileAsyncQuery` directly: use `AutoCompiledSpecificationExecutor` (framework pattern)
- N+1 via lazy loading: use specification with `AddInclude`

### ASP.NET Core / DI

- Captive dependency (scoped in singleton): use `IServiceScopeFactory` or `IDbContextFactory`
- `BuildServiceProvider()` in ConfigureServices: use `IOptions<T>` pattern
- `new HttpClient()`: use `IHttpClientFactory`

### OpenTelemetry

- `new Activity(...)`: use `ActivitySource.StartActivity(...)`
- Per-request `new Meter(...)`: use static/singleton `Meter`
- Unbounded metric tags: delegate to `observability-standards`

### General .NET

- `Newtonsoft.Json` in new code: use `System.Text.Json` (CLAUDE.md Section F)
- `dynamic` in new signatures: use strongly-typed alternative (CLAUDE.md Section F)
- Sync-over-async (`.Result`, `.Wait()`): delegate to `concurrency-safety`

## Dynamic Findings Catalog

**Location:** `docs/Claude/verified-patterns.json`

**Schema:**

```json
[
  {
    "pattern": "string - API or pattern name",
    "framework": "string - e.g., efcore-10.0, dotnet-10.0, otel-1.x",
    "status": "CURRENT | DEPRECATED | SUPERSEDED | REMOVED | UNVERIFIED",
    "notes": "string - what changed and why it matters",
    "replacement": "string | null - recommended alternative",
    "source": "string - Microsoft Learn URL",
    "verified": "ISO 8601 date - when last verified",
    "expires": "ISO 8601 date - when to re-verify",
    "dismissed": "boolean - true if maintainer dismissed the finding",
    "dismissalRationale": "string | null - why it was dismissed"
  }
]
```

**Lifecycle:**

- Created when a new finding is discovered via web query
- Updated when re-verified (verified date and expires reset)
- Expired entries are re-verified on next relevant trigger
- Dismissed entries are not re-promoted but may be re-verified
- All entries invalidated on TargetFramework change

## TargetFramework Change Protocol

When `<TargetFramework>` changes in any `.csproj`:

1. **Invalidate** all dynamic catalog entries (set expired = now)
2. **Fetch** breaking changes page for the new framework version
3. **Cross-reference** breaking changes against all infrastructure code patterns
4. **Emit** comprehensive report (not individual findings per file)
5. **Propose** `ARCHITECTURE_BACKLOG.md` entries for migration work
6. **Use full query budget** (this is the highest-value activation)

## Degradation Behavior

| Condition | Mode | Output Header |
| --------- | ---- | ------------- |
| Network available, queries < 5s | Full | `Verified` |
| Network available, some queries timeout | Partial | `Partial (some queries timed out)` |
| Network unavailable | Static | `Static-only (network unavailable)` |
| Query budget exhausted | Mixed | `Mixed (budget exhausted, N patterns static-only)` |

All modes report the degradation state. The maintainer always knows the
verification depth.

## Scoring System

Every finding is scored on a `[0.0, 1.0]` scale across two dimensions:

**Confidence** (how certain is the finding?):

- 1.0: Web-verified, explicit deprecation notice with replacement
- 0.8: Web-verified, implicit deprecation (superseded in "what's new")
- 0.6: Static catalog match, not web-verified
- 0.4: Heuristic match (pattern resembles known anti-pattern)
- 0.2: Informational (new options available, current approach valid)

**Severity** (how bad is using the old pattern?):

- 1.0: API removed, code will not compile
- 0.8: API deprecated, correctness risk (behavioral change)
- 0.6: API deprecated, no correctness risk (just superseded)
- 0.4: Better alternative exists, no deprecation
- 0.2: Style preference, no functional difference

**Combined score** = `min(confidence, severity)` — the weaker dimension
governs. A high-severity finding with low confidence is not actionable. A
high-confidence finding with low severity is not urgent.

## Query Decision Matrix

| Trigger | Priority | Action | Budget Cost |
| ------- | -------- | ------ | ----------- |
| `TargetFramework` version change | CRITICAL | Mandatory: query breaking changes page | 1 (amortized) |
| New API pattern (0 existing uses) | HIGH | Mandatory: query API reference | 1 |
| Package reference added/major bump | HIGH | Mandatory: query changelog + breaking changes | 1 |
| DbContext registration/lifetime change | HIGH | Mandatory: query lifetime docs | 1 |
| Existing pattern modification | MEDIUM | Recommended: query if not cached | 0-1 |
| Well-established pattern (3+ uses) | LOW | Optional: skip if cached | 0 |
| Domain/Application layer (no infra APIs) | N/A | DO NOT QUERY | 0 |
| Whitespace/comment-only changes | N/A | DO NOT QUERY | 0 |
| Known architectural debt items | N/A | BYPASS (already tracked) | 0 |

## Veto Behavior

### Tier 1 (Promoted: score >= 0.7, web-verified, DEPRECATED/REMOVED)

- **REQUIRE** response to DEPRECATED pattern with source URL
- **REQUIRE** response to REMOVED API with source URL
- **REQUIRE** review of behavioral changes confirmed in breaking changes page

### Tier 2 (Default: all other findings)

- **PROPOSE** adoption of SUPERSEDED API with evidence
- **PROPOSE** configuration updates based on changed defaults
- **PROPOSE** dynamic catalog additions for new findings

### Always

- **INFORM** relevant skills when finding crosses their domain
- **DELEGATE** to domain-owning skill when finding requires their enforcement
- **SKIP** patterns in known debt registry (with note)
- **FLAG** UNVERIFIED patterns that could not be confirmed
- **NEVER** REJECT or BLOCK any change
- **NEVER** override governance/* decisions

## Delegation Network

### Outbound

- **DELEGATE TO:** `abstraction-leakage-detector` (leakage context),
  `expression-translation-safety` (expression API changes),
  `compiled-query-stability` (cache/fingerprint impact),
  `breaking-change-pipeline` (deprecation evidence),
  `feature-flag-lifecycle` (phased rollout)
- **INFORM:** `concurrency-safety` (threading context),
  `provider-convergence` (version-specific behavior)

### Inbound

- **FROM:** `provider-convergence` (verify new provider patterns),
  `compiled-query-stability` (verify EF API behavior),
  `system-simplifier` (verify replacement patterns),
  `hot-path-optimizer` (verify optimization patterns),
  `abstraction-leakage-detector` (check for non-leaking alternative)

## Canonical Example

Developer changes `<TargetFramework>net9.0</TargetFramework>` to `net10.0`:

1. **Trigger:** TargetFramework sentinel activates
2. **Invalidate:** All dynamic catalog entries marked expired
3. **Fetch:** WebFetch `learn.microsoft.com/ef/core/what-is-new/ef-core-10.0/breaking-changes`
4. **Cross-reference:** Find that `AddPooledDbContextFactory` pool size default changed from 1024 to 128
5. **Scan:** `DependencyInjection.cs:42` uses `AddPooledDbContextFactory` without explicit pool size
6. **Score:** confidence=0.95 (web-verified, explicit breaking change), severity=0.85 (behavioral change)
7. **Classify:** DEPRECATED behavior (old default no longer applies), combined=0.85
8. **Promote:** Tier 1 — REQUIRE response
9. **Emit:**

```text
[REQUIRE] AddPooledDbContextFactory pool size default changed (1024 -> 128) in EF Core 10
  Score: 0.85 | Source: https://learn.microsoft.com/ef/core/...
  File: DependencyInjection.cs:42
  Action: Specify explicit pool size or confirm 128 is adequate.
```

10. **INFORM** `concurrency-safety`: pooled factory thread-safety implications may differ
11. **Update** dynamic catalog with verified finding
12. **Continue** scanning remaining infrastructure patterns within budget
