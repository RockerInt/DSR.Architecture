# Deep Audit & Refinement: API Currency Verifier Skill

> **Audit date:** 2026-04-13
> **Auditor role:** Principal Architect (Staff+/CTO)
> **Subject:** `evolution/mcp-documentation-verifier` (original plan) → `evolution/api-currency-verifier` (refined)
> **Source plan:** `~/.claude/plans/greedy-gathering-lemon.md`
> **Governance authority:** CLAUDE.md §§A–J

---

## Table of Contents

1. [Executive Summary](#1-executive-summary)
2. [Critical Gaps](#2-critical-gaps)
3. [Enforcement Model Upgrade](#3-enforcement-model-upgrade)
4. [MCP Strategy Optimization](#4-mcp-strategy-optimization)
5. [Signal vs Noise Control](#5-signal-vs-noise-control)
6. [Cross-Skill Ecosystem Integration](#6-cross-skill-ecosystem-integration)
7. [Drift Prevention Mechanism](#7-drift-prevention-mechanism)
8. [Performance & Cost Model](#8-performance--cost-model)
9. [Refined Skill — Final Version](#9-refined-skill--final-version)
10. [Implementation Plan](#10-implementation-plan)
11. [Verification Matrix](#11-verification-matrix)

---

## 1. Executive Summary

The original plan introduces a **documentation verification skill** that queries
Microsoft Learn to validate .NET/EF Core patterns against official docs. The
concept is sound — no other skill in the 22-skill ecosystem cross-references
external documentation, making this a genuine capability gap.

However, the original plan has **ten structural weaknesses** that would cause it
to degrade into noise within weeks. The most critical:

1. **Redundant infrastructure** — adds an MCP server when Claude Code already
   has `WebSearch` + `WebFetch`.
2. **Advisory decay** — Tier 2 advisory with no promotion path means findings
   get ignored.
3. **Static anti-pattern catalog** — hardcoded patterns become stale; no
   self-update mechanism.
4. **No query deduplication** — same pattern queried N times across N files.
5. **Missing TargetFramework sentinel** — the single most important trigger
   is absent.

This audit fixes all ten gaps, introduces a **conditional Tier 1 promotion
model**, redesigns the query strategy around built-in tools, adds a relevance
scoring system, and produces a rewritten skill that integrates cleanly with
the existing ecosystem.

**Key design decision:** Rename to `api-currency-verifier`. The original name
`mcp-documentation-verifier` couples the identity to a transport mechanism.
The skill verifies API currency — how it fetches docs is an implementation
detail.

---

## 2. Critical Gaps

### Gap 1: Redundant MCP Server Infrastructure

**Original design:** Adds `.mcp.json` with `@anthropic/mcp-server-fetch` (a
generic HTTP fetch server, NOT a structured Microsoft Learn API).

**Why this matters:** Claude Code already provides `WebSearch` and `WebFetch`
as built-in tools. Adding `@anthropic/mcp-server-fetch` duplicates this
capability while introducing:

- An npm dependency (`npx -y`) that must be maintained
- A process lifecycle to manage (MCP server startup/shutdown)
- Infrastructure that `over-engineering-guard` would flag

The fetch MCP server provides no structured API — it fetches raw HTML, exactly
what `WebFetch` already does. There is no Microsoft Learn MCP server that
provides structured API documentation queries.

**Fix:** Remove the MCP server requirement entirely. The skill instructs Claude
to use `WebSearch` for discovery and `WebFetch` for reading specific Learn pages.
The skill design is **transport-agnostic** — if Microsoft releases an official
MCP server in the future, the skill adopts it without redesign. The skill name
drops "MCP" to reflect this.

**Prerequisite:** Add `learn.microsoft.com` to the WebFetch domain allowlist in
`.claude/settings.local.json`.

**Residual risk:** Low. The skill degrades to static catalog when network is
unavailable, which is acceptable for an advisory skill.

---

### Gap 2: Advisory Decay (The Cassandra Problem)

**Original design:** Tier 2 Advisory. PROPOSE only. REQUIRE justification if
dismissed.

**Why this matters:** Advisory skills have a well-documented failure mode:
they become background noise. When every infrastructure edit produces a
suggestion, developers learn to dismiss them reflexively. The "REQUIRE
justification when dismissed" clause is toothless because:

- There is no enforcement mechanism behind it (who checks the justification?)
- Trivial justification satisfies the requirement ("acknowledged, proceeding")
- The skill has no escalation path when consistently ignored
- Over 3–6 months, output becomes invisible — the Cassandra problem

This is the **#1 existential risk** for the skill.

**Fix:** Introduce **conditional Tier 1 promotion** (detailed in §3). When
web-verified evidence shows a pattern is explicitly deprecated or removed in
the target framework version, the skill promotes from PROPOSE to REQUIRE.
This means the finding must be addressed before the change is approved. The
skill still cannot REJECT — governance/* retains absolute veto — but it can
demand a response, not just suggest one.

The promotion is:
- **Automatic** (based on finding confidence, not manual escalation)
- **Bounded** (only for HIGH-confidence findings with URL evidence)
- **Logged** (every promotion records the source URL and reasoning)
- **Overridable** (maintainer can dismiss with documented rationale)

---

### Gap 3: Static Anti-Pattern Catalog

**Original design:** Hardcoded anti-pattern list (EF Core version confusion,
ASP.NET Core/DI, OpenTelemetry) baked into the skill file.

**Why this matters:** The catalog is a snapshot of known anti-patterns at
authoring time. As .NET 10 evolves, new deprecations appear, old patterns
become acceptable again (framework updates sometimes reverse guidance), and
the catalog drifts. Within 6 months, the catalog produces:

- **False positives:** flagging patterns that are now acceptable
- **False negatives:** missing new deprecations not in the catalog
- **Stale confidence:** treating old findings as equally current

**Fix:** Split the catalog into two tiers:

1. **Static baseline** (in the skill file) — fundamental, slow-changing rules
   like "no singleton DbContext" or "no sync-over-async". These change only
   with major .NET releases.

2. **Dynamic findings** (in `docs/Claude/verified-patterns.json`) — patterns
   discovered via web queries, with metadata:
   ```json
   {
     "pattern": "AddPooledDbContextFactory",
     "framework": "efcore-10.0",
     "status": "CURRENT",
     "notes": "Pool size default changed from 1024 to 128 in EF Core 10",
     "source": "https://learn.microsoft.com/...",
     "verified": "2026-04-13",
     "expires": "2026-07-13"
   }
   ```

When the skill discovers a new finding not in either tier, it PROPOSES adding
it to the dynamic catalog. When a dynamic entry expires (>90 days), it is
re-verified on next relevant trigger.

---

### Gap 4: No Relevance Scoring

**Original design:** Binary classification — emit or don't emit. No severity
gradient.

**Why this matters:** A suggestion to use `AddDbContextFactory` instead of
`AddDbContext` is fundamentally different in urgency from a finding that a
used API was removed in the target framework. Without scoring, both look the
same, and the high-urgency finding drowns in low-urgency noise.

**Fix:** Introduce a confidence/severity scoring system (detailed in §5):

| Score | Classification | Action |
|-------|---------------|--------|
| 0.9–1.0 | API removed or has known correctness bug | REQUIRE (Tier 1 promoted) |
| 0.7–0.8 | API deprecated with named replacement | REQUIRE (Tier 1 promoted) |
| 0.5–0.6 | Better alternative exists, current is valid | PROPOSE |
| 0.3–0.4 | Style/ergonomics improvement | PROPOSE (only if novel) |
| 0.0–0.2 | Informational, current approach is fine | SILENT |

Emission threshold: **≥ 0.5**. Below that, the skill stays silent.

---

### Gap 5: Missing Feedback Loop from Findings to Catalog

**Original design:** MCP results are used once and discarded. No persistence
across sessions.

**Why this matters:** Without persistence, the skill re-discovers the same
deprecation every session. This wastes query budget and produces redundant
suggestions. Worse, if a finding was dismissed with justification in a prior
session, the skill doesn't know and suggests it again.

**Fix:** The dynamic findings catalog (`docs/Claude/verified-patterns.json`)
serves as persistent memory. The skill:

1. **Reads** the catalog before querying (avoids redundant queries)
2. **Writes** new findings to the catalog (builds institutional knowledge)
3. **Expires** stale entries (prevents false confidence in old data)
4. **Records dismissals** (tracks when maintainer overrides a finding)

---

### Gap 6: No Connection to Known Architectural Debt

**Original design:** No reference to CLAUDE.md §J Known Architectural Debt
or `ARCHITECTURE_BACKLOG.md`.

**Why this matters:** The skill would waste queries on already-known issues:

- `Domain.Specifications → EF Core` dependency is a known violation
- Three coexisting analytics APIs are tracked as SIMPLIFICATION-001
- `IReadRepository` at 16 methods is a known ISP violation (surface closed)

Flagging these as "MCP findings" would be noise that undermines credibility.

**Fix:** Include a **known-debt bypass list** — patterns tracked in CLAUDE.md
§J or `ARCHITECTURE_BACKLOG.md` are skipped with a note: "Known debt item,
tracked in [location]. Skipping verification."

---

### Gap 7: No Query Deduplication

**Original design:** Each triggered file is evaluated independently.

**Why this matters:** A PR touching 5 infrastructure files that all use
`AddDbContext` produces 5 identical queries for the same pattern. This wastes
the query budget (§8 defines a max of 5 per session) and pollutes the output
with redundant suggestions.

**Fix:** Session-level query deduplication:

1. Track `(api_pattern, framework_version)` pairs queried in the current session
2. On subsequent encounters of a queried pair, reference the first finding
3. Aggregate affected files: "Also applies to: `File2.cs`, `File3.cs`"
4. Each unique pattern counts as one query against the budget, regardless of
   how many files use it

---

### Gap 8: No Degradation Strategy

**Original design:** Assumes network/MCP is always available. No fallback
behavior defined.

**Why this matters:** When the network is unavailable or slow (airplane mode,
VPN issues, rate limiting), the skill either:

- Fails silently (dangerous — no verification appears to mean "all clear")
- Blocks on network timeout (annoying — slows down the evaluation pipeline)

Neither is acceptable for a production-grade governance skill.

**Fix:** Explicit degradation ladder:

| Condition | Behavior | Signal |
|-----------|----------|--------|
| Network available, fast (<3s) | Full web verification | ✓ Verified |
| Network available, slow (3–10s) | Timeout, use cached + static | ⚠ Partial (cached) |
| Network unavailable | Static catalog only | ⚠ Static only |
| Query budget exhausted | Static catalog for remaining | ⚠ Budget exceeded |
| Web returns empty/irrelevant | Mark UNVERIFIED, use static | ? UNVERIFIED |

The degradation state is always reported in the skill's output header so the
maintainer knows the verification depth.

---

### Gap 9: Missing TargetFramework Sentinel

**Original design:** Triggers on infrastructure code edits, package references,
specific APIs. Does NOT trigger on `TargetFramework` changes.

**Why this matters:** When `<TargetFramework>net9.0</TargetFramework>` changes
to `net10.0`, this is the **single most consequential event** for the skill.
Every existing pattern in the codebase potentially changes status. This is
when the skill provides maximum value, and it's missing from the trigger list.

**Fix:** Add `TargetFramework` change as a **MANDATORY HIGH-PRIORITY trigger**:

1. Detect `<TargetFramework>` change in any `.csproj`
2. Trigger comprehensive re-verification of core infrastructure patterns
3. Query for breaking changes page: `learn.microsoft.com/ef/core/what-is-new/ef-core-{version}/breaking-changes`
4. Invalidate all dynamic catalog entries (force re-verification)
5. File findings to `ARCHITECTURE_BACKLOG.md` if migration work is needed

This is the skill's highest-value activation path.

---

### Gap 10: Broken Delegation Contract with `concurrency-safety`

**Original design:** Delegates threading concerns to `concurrency-safety`.

**Why this matters:** `concurrency-safety` explicitly states: "Delegation:
None — this skill is self-contained." It has no inbound delegation mechanism.
The delegation clause in the original plan is a dead letter — it references a
contract that doesn't exist on the receiving end.

**Fix:** Reclassify the interaction:

- **INFORM** (not DELEGATE) `concurrency-safety`: "MCP verifier found that
  `AddPooledDbContextFactory` has threading implications in EF Core 10. This
  is informational context for `concurrency-safety`'s independent evaluation."
- The MCP verifier flags the concern in its own output
- `concurrency-safety` evaluates the same diff independently (as it always does)
- No contract change needed on the receiving skill

For skills that DO accept inbound delegations (`abstraction-leakage-detector`,
`expression-translation-safety`, `breaking-change-pipeline`), the delegation
contract is preserved as-is.

---

## 3. Enforcement Model Upgrade

### Current Model (Original Plan)

```
Tier 2 Advisory — PROPOSE only, REQUIRE justification if dismissed, NEVER REJECT
```

### Refined Model: Conditional Tier 1/Tier 2 Hybrid

The skill operates at **two enforcement tiers** depending on finding confidence:

#### Default: Tier 2 Advisory

Applies when:
- Pattern has a better alternative but current approach is valid
- Style or ergonomics improvement available
- Documentation suggests a newer approach without deprecating the old one

**Actions:** PROPOSE correction. No enforcement power.

#### Promoted: Tier 1 Soft Enforcement

Applies when **all three conditions** are met:

1. **HIGH confidence** (score ≥ 0.7) — finding is unambiguous
2. **Web-verified** — confirmed via Microsoft Learn with source URL
3. **Classification is DEPRECATED or REMOVED** — not merely SUPERSEDED

**Actions:** REQUIRE response. The finding must be addressed (acknowledged,
fixed, or dismissed with documented rationale) before the change is approved.
The skill still **cannot REJECT** — only governance/* skills have absolute
veto. But REQUIRE is stronger than PROPOSE: an unaddressed REQUIRE is treated
as a blocking condition by the evaluation model (CLAUDE.md §J Decision
Semantics).

#### Promotion Rules

| # | Rule | Rationale |
|---|------|-----------|
| 1 | Promotion requires score ≥ 0.7 | Prevents noise from speculative findings |
| 2 | Promotion requires web-verified source URL | Prevents hallucinated deprecations |
| 3 | Promotion applies only to DEPRECATED/REMOVED | SUPERSEDED patterns are valid alternatives, not bugs |
| 4 | Promoted findings are logged with source URL | Auditability and reproducibility |
| 5 | Maintainer can dismiss with documented rationale | Skill is not infallible; override path exists |
| 6 | Dismissed promotions are recorded in dynamic catalog | Prevents re-promotion of the same finding |
| 7 | Promotion never overrides governance/* decisions | Tier 0 always wins (CLAUDE.md §D.1) |
| 8 | Max 2 promoted findings per session | Prevents promotion fatigue |

#### Interaction with Veto-Capable Skills

```
governance/*              → Absolute veto. MCP verifier NEVER overrides.
api-contract/*            → Conditional veto. MCP verifier can INFORM.
persistence/*             → Conditional veto. MCP verifier can INFORM + DELEGATE.
architecture/*            → Counter-proposal. MCP verifier can provide evidence.
evolution/* (this skill)  → Advisory + conditional Tier 1 promotion.
```

**Conflict scenario:** MCP verifier finds that a pattern is deprecated, but
`provider-convergence` requires it for cross-provider parity.

**Resolution:** `provider-convergence` wins (Tier 0 cardinal rule §C.4).
MCP verifier logs the conflict: "DEPRECATED pattern retained for provider
parity. Tracked for future migration when all providers support alternative."

---

## 4. MCP Strategy Optimization

### 4.1 Query Mechanism

**Primary:** `WebSearch` + `WebFetch` (built-in Claude Code tools)
**Secondary:** MCP server (optional, if configured in `.mcp.json`)

The skill is **transport-agnostic**. It defines **what** to query and **when**,
not **how**. Query formulation is identical regardless of transport.

### 4.2 Query Decision Matrix (Refined)

| Trigger | Priority | Action | Budget Cost |
|---------|----------|--------|-------------|
| `TargetFramework` version change | CRITICAL | Mandatory: query breaking changes page | 1 (amortized) |
| New API pattern (0 existing uses) | HIGH | Mandatory: query API reference | 1 |
| Package reference added/major bump | HIGH | Mandatory: query changelog + breaking changes | 1 |
| DbContext registration/lifetime change | HIGH | Mandatory: query lifetime docs | 1 |
| Existing pattern modification | MEDIUM | Recommended: query if not cached | 0–1 |
| Well-established pattern (3+ uses) | LOW | Optional: skip if cached | 0 |
| Domain/Application layer (no infra APIs) | N/A | DO NOT QUERY | 0 |
| Whitespace/comment-only changes | N/A | DO NOT QUERY | 0 |
| Known architectural debt items | N/A | BYPASS (already tracked) | 0 |

### 4.3 Query Formulation Protocol

Every query follows this structure:

1. **Version-anchored:** Always include target framework version.
   - Good: `"AddDbContextFactory EF Core 10 configuration best practices"`
   - Bad: `"AddDbContextFactory configuration"`

2. **Source-prioritized:** Query in this order:
   - Breaking changes page: `learn.microsoft.com/ef/core/what-is-new/ef-core-{ver}/breaking-changes`
   - What's new page: `learn.microsoft.com/ef/core/what-is-new/ef-core-{ver}/whatsnew`
   - API reference: `learn.microsoft.com/dotnet/api/{namespace}.{type}`
   - General search (last resort): `WebSearch` with site constraint

3. **Minimal fetching:** Read the breaking changes page first. If the pattern
   is listed there, stop. Don't fetch the API reference for additional context
   unless the breaking change description is ambiguous.

### 4.4 Session-Level Caching

```
Session Cache: Map<(pattern, framework_version), Finding>

On trigger:
  1. Extract API patterns from diff
  2. For each pattern:
     a. Check session cache → if HIT, reference existing finding
     b. Check dynamic catalog (verified-patterns.json) → if HIT and not expired, use cached
     c. Check static catalog (skill file) → if match, use static baseline
     d. Query web → store result in session cache + propose dynamic catalog update
```

### 4.5 Cross-File Aggregation

When the same pattern appears in multiple files within a single evaluation:

```
Instead of:
  File1.cs: "AddDbContext is deprecated, consider AddDbContextFactory" [query 1]
  File2.cs: "AddDbContext is deprecated, consider AddDbContextFactory" [query 2]
  File3.cs: "AddDbContext is deprecated, consider AddDbContextFactory" [query 3]

Emit:
  "AddDbContext" pattern (3 files: File1.cs:42, File2.cs:17, File3.cs:88):
  DEPRECATED in EF Core 10. Use AddDbContextFactory<T>. [query 1, cached for files 2–3]
```

### 4.6 Query Budget Enforcement

| Constraint | Value | Rationale |
|------------|-------|-----------|
| Max queries per session | 5 | Cost control, prevents runaway fetching |
| Max time per query | 5 seconds | Latency budget for advisory skill |
| Max total query time per session | 15 seconds | Overall latency ceiling |
| Max promoted findings per session | 2 | Prevents promotion fatigue |
| Cache hit ratio target | >50% | Measures catalog effectiveness |

When budget is exhausted, remaining patterns are evaluated against static
catalog only and marked: `"⚠ Static-only evaluation (query budget exhausted)"`

---

## 5. Signal vs Noise Control

### 5.1 Relevance Scoring System

Every finding is scored on a `[0.0, 1.0]` scale across two dimensions:

**Confidence** (how certain is the finding?):
- 1.0: Web-verified, explicit deprecation notice with replacement
- 0.8: Web-verified, implicit deprecation (not in "deprecated" section but
  superseded in "what's new")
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

### 5.2 Emission Rules

| Combined Score | Action | Example |
|----------------|--------|---------|
| ≥ 0.8 | **REQUIRE** (Tier 1 promoted) | "API removed in EF Core 10" |
| 0.6–0.7 | **PROPOSE** with evidence | "Deprecated, replacement available" |
| 0.5 | **PROPOSE** (brief, one-line) | "Newer alternative exists" |
| < 0.5 | **SILENT** | No emission |

### 5.3 Deduplication Rules

| Scenario | Behavior |
|----------|----------|
| Same pattern, same session | Emit once; reference for subsequent files |
| Same pattern, different sessions (cached) | Emit once per session (brief reminder) |
| Pattern in known debt registry | Skip entirely ("tracked in ARCHITECTURE_BACKLOG.md") |
| Previously dismissed pattern | Emit max once per session, note prior dismissal |
| Identical finding on consecutive PRs | Emit with "recurring finding" marker |

### 5.4 Noise Prevention Heuristics

The skill **stays silent** when:

1. The diff is whitespace, comments, or documentation only
2. The pattern is the framework's own convention (e.g., `AutoCompiledSpecificationExecutor`
   wrapping `EF.CompileAsyncQuery` — the wrapper IS the recommended pattern)
3. The suggested alternative would violate another skill's constraints (e.g.,
   suggesting a pattern that causes abstraction leakage)
4. The pattern has been verified as CURRENT in the dynamic catalog within 90 days
5. The finding duplicates what another skill already reports (e.g., `concurrency-safety`
   already catches `async void` — the MCP verifier doesn't pile on)

### 5.5 Output Format

Findings follow a structured format for consistent parsing:

```
┌─ API Currency Verification ──────────────────────────────────
│ Mode: Full (web-verified) | Partial (cached) | Static-only
│ Budget: 3/5 queries used
├──────────────────────────────────────────────────────────────
│ [REQUIRE] AddPooledDbContextFactory — pool size default changed
│   Score: 0.85 (confidence: 0.9, severity: 0.85)
│   Status: BEHAVIORAL CHANGE in EF Core 10
│   Source: https://learn.microsoft.com/ef/core/...
│   Files: DependencyInjection.cs:42
│   Action: Specify explicit pool size. Default changed 1024 → 128.
│   Delegate: INFORM concurrency-safety (pooling threading implications)
├──────────────────────────────────────────────────────────────
│ [PROPOSE] HasConversion<T> — improved value converter API in EF Core 10
│   Score: 0.55 (confidence: 0.6, severity: 0.5)
│   Status: SUPERSEDED (not deprecated)
│   Files: EntityTypeConfiguration.cs:17, EntityTypeConfiguration.cs:34
│   Action: Consider new converter registration API. Not urgent.
├──────────────────────────────────────────────────────────────
│ [SKIP] Domain.Specifications → EF Core dependency
│   Reason: Known debt item (CLAUDE.md §J, doc 02/09)
└──────────────────────────────────────────────────────────────
```

---

## 6. Cross-Skill Ecosystem Integration

### 6.1 Complete Delegation Map

#### Outbound (MCP verifier → other skills)

| Target Skill | Trigger | Interaction | Contract |
|---|---|---|---|
| `abstraction-leakage-detector` | Finding involves provider type in abstraction | **DELEGATE** | Hand off detection; MCP verifier provides the "why" (doc says it's deprecated), leakage detector provides the "what" (which abstraction is violated) |
| `expression-translation-safety` | Finding involves expression API change | **DELEGATE** | MCP verifier provides new API behavior; expression safety validates translation implications |
| `compiled-query-stability` | Finding involves EF query compilation change | **DELEGATE** | MCP verifier provides new behavior; compiled query stability validates fingerprint/cache implications |
| `breaking-change-pipeline` | Finding classifies used API as deprecated | **DELEGATE** | MCP verifier provides deprecation evidence; pipeline skill plans the phase-out |
| `feature-flag-lifecycle` | Finding suggests phased rollout needed | **DELEGATE** | MCP verifier provides migration path; lifecycle skill governs the flag |
| `concurrency-safety` | Finding involves threading/async changes | **INFORM** (not delegate) | Self-contained skill, doesn't accept inbound delegations; MCP verifier flags concern in own output |
| `provider-convergence` | Finding affects one provider differently | **INFORM** | MCP verifier flags version-specific behavior; convergence skill evaluates parity independently |

#### Inbound (other skills → MCP verifier)

| Source Skill | Trigger | What MCP Verifier Does |
|---|---|---|
| `provider-convergence` | New provider pattern needs currency check | Verify pattern against official docs for target framework |
| `compiled-query-stability` | Fingerprint change involves EF API | Verify EF API behavior hasn't changed in target version |
| `system-simplifier` | Proposed replacement pattern needs verification | Verify replacement is current and recommended |
| `hot-path-optimizer` | Performance optimization involves EF/runtime API | Verify optimization pattern is current best practice |
| `abstraction-leakage-detector` | Leakage detected, developer may be following outdated pattern | Check if there's a current, non-leaking alternative |

### 6.2 Responsibility Boundaries (Deconfliction)

The MCP verifier's domain is **pattern currency against official docs**. It
does NOT own:

| Concern | Owner Skill | MCP Verifier Role |
|---------|------------|-------------------|
| Whether a pattern leaks abstractions | `abstraction-leakage-detector` | Inform (provide deprecation context) |
| Whether an expression translates correctly | `expression-translation-safety` | Inform (provide API change details) |
| Whether async patterns are correct | `concurrency-safety` | Inform (provide .NET version-specific changes) |
| Whether the public API surface changed | `public-surface-diff` | No interaction (different concern entirely) |
| Whether a pattern is over-engineered | `over-engineering-guard` | No interaction |
| How to deprecate a pattern | `breaking-change-pipeline` | Delegate (provide evidence for pipeline) |

**Rule:** When the MCP verifier's finding overlaps with another skill's
domain, the domain skill has authority. The MCP verifier provides evidence;
the domain skill decides.

### 6.3 New Cross-Skill Delegation Clauses

The following clauses should be added to existing skills to formalize the
bidirectional flow:

**`persistence/provider-convergence.md`** — add to Delegation section:
```
- Outbound: Route API currency verification to `evolution/api-currency-verifier`
  when introducing patterns from a specific .NET version
```

**`performance/compiled-query-stability.md`** — add to Delegation section:
```
- Outbound: Consult `evolution/api-currency-verifier` when EF Core API
  behavior changes could affect fingerprint stability
```

**`architecture/system-simplifier.md`** — add to Delegation section:
```
- Outbound: Verify replacement patterns via `evolution/api-currency-verifier`
  before proposing simplification that adopts new APIs
```

**`governance/abstraction-leakage-detector.md`** — add to Delegation section:
```
- Outbound: Consult `evolution/api-currency-verifier` when leakage may be
  caused by developer following an outdated pattern
```

---

## 7. Drift Prevention Mechanism

### 7.1 The Core Problem

The skill's value depends on its knowledge being **more current than the
developer's**. If the skill's catalog drifts behind the developer's knowledge,
it becomes worse than useless — it suggests outdated patterns with false
authority.

Drift sources:
- .NET releases new previews/RCs that change guidance
- EF Core breaking changes page is updated post-release
- OpenTelemetry .NET SDK releases independently of .NET
- Framework upgrades its TargetFramework without triggering skill re-evaluation

### 7.2 Three-Layer Drift Defense

#### Layer 1: TargetFramework Sentinel (Reactive)

When `<TargetFramework>` changes in any `.csproj`:

1. **Invalidate** all dynamic catalog entries (force re-verification)
2. **Query** the breaking changes page for the new version
3. **Scan** all infrastructure files for patterns mentioned in breaking changes
4. **File** findings to `ARCHITECTURE_BACKLOG.md` if migration work is needed
5. **Emit** a comprehensive report (not individual findings)

This is the skill's **highest-value activation path** — it turns a framework
upgrade from a manual audit into a systematic verification.

#### Layer 2: Dynamic Catalog Expiration (Proactive)

Every entry in `docs/Claude/verified-patterns.json` has an expiration date:

| Pattern Type | TTL | Rationale |
|---|---|---|
| CURRENT (verified working) | 90 days | Patterns rarely regress |
| DEPRECATED (verified deprecated) | 60 days | Deprecation status may advance to REMOVED |
| SUPERSEDED (better alternative) | 90 days | Supersession is stable |
| UNVERIFIED (couldn't confirm) | 30 days | Retry sooner |

On session start, if expired entries exist AND the current session touches
infrastructure code, the skill proposes re-verification.

#### Layer 3: Periodic Deep Audit (Scheduled)

The skill supports a **quarterly deep audit** mode (triggered manually or
via `system-simplifier`'s quarterly audit):

1. Re-verify all entries in the dynamic catalog
2. Query "what's new" pages for the current target framework
3. Cross-reference all infrastructure patterns against current docs
4. Produce a summary report of changes since last audit
5. Update the dynamic catalog with fresh verification dates

This is expensive (may use the full query budget) but ensures long-term
accuracy.

### 7.3 Self-Correction Protocol

When the skill discovers its own catalog was wrong:

1. **Immediately update** the dynamic catalog entry
2. **Log** the correction with before/after status
3. **Emit** a finding if the correction affects current code
4. **Never silently update** — corrections are always visible to the maintainer

---

## 8. Performance & Cost Model

### 8.1 Query Frequency Model

| Session Type | Trigger Probability | Expected Queries | Expected Latency |
|---|---|---|---|
| Domain-only changes | 0% | 0 | 0ms |
| Application layer changes | 5% | 0–1 | 0–5s |
| Infrastructure (minor fix) | 40% | 1–2 | 3–10s |
| Infrastructure (new feature) | 80% | 2–4 | 6–15s |
| Package version update | 90% | 2–3 | 6–10s |
| TargetFramework change | 100% | 5 (full budget) | 15–25s |
| Domain + Application only | 0% | 0 | 0ms |

**Amortized average:** ~1.5 queries per session, ~5s latency.

### 8.2 Cost Control Mechanisms

| Mechanism | Effect | Implementation |
|---|---|---|
| Session cache | Eliminates duplicate queries within session | In-memory map |
| Dynamic catalog | Eliminates re-queries for recently verified patterns | JSON file |
| Static baseline | Zero-cost evaluation for fundamental patterns | Skill file |
| Query budget (5/session) | Hard ceiling on per-session cost | Counter |
| Timeout (5s/query) | Prevents slow queries from blocking pipeline | Timer |
| Activation filter | Prevents triggering on irrelevant changes | Diff analysis |

### 8.3 Worst-Case Analysis

**Scenario:** TargetFramework change, 15 infrastructure files, 8 unique
API patterns, network available but slow.

| Phase | Queries | Time |
|---|---|---|
| Breaking changes page fetch | 1 | 5s |
| Patterns found in breaking changes | 0 (covered above) | 0s |
| Remaining patterns vs dynamic catalog | 3 cache hits | 0s |
| New patterns requiring web query | 4 | 10s (budget: used 5/5) |
| Remaining patterns (budget exhausted) | 0 (static only) | 0s |
| **Total** | **5** | **~15s** |

This is within budget and latency ceiling. The 8th pattern gets static-only
evaluation, which is acceptable — if it's truly new, the next session will
verify it (dynamic catalog will be empty for that pattern).

### 8.4 Trade-Off Matrix

| Trade-off | Decision | Rationale |
|---|---|---|
| Correctness vs Latency | Correctness for MANDATORY triggers, latency for OPTIONAL | MANDATORY triggers protect against real bugs |
| Freshness vs Cost | Fresh for new patterns, cached for established | New patterns have highest risk of being wrong |
| Coverage vs Noise | Focused on changed patterns, silent on unchanged | Changed patterns are where bugs are introduced |
| Depth vs Budget | Shallow verification (breaking changes first), deep only if needed | Breaking changes page covers 80% of findings |

---

## 9. Refined Skill — Final Version

### Skill File: `.claude/skills/evolution/api-currency-verifier.md`

```markdown
---
name: api-currency-verifier
description: >
  Verify .NET, EF Core, and ASP.NET Core patterns against official Microsoft
  Learn documentation. Conditional Tier 1/Tier 2 enforcement: PROPOSE for
  superseded patterns, REQUIRE for verified deprecated/removed APIs. Never
  REJECT. Activated on infrastructure code, DI registrations, package updates,
  and TargetFramework changes.
---

# API Currency Verifier

**Authority:** Tier 2 Advisory (default), conditional Tier 1 promotion for
HIGH-confidence findings (score ≥ 0.7, web-verified, DEPRECATED/REMOVED).

**Category:** evolution (runs last in evaluation order per CLAUDE.md §J)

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
- Patterns already tracked in CLAUDE.md §J Known Architectural Debt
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
   - NO → do not activate
   - YES → proceed

2. **Extract:** Identify .NET / EF Core / ASP.NET APIs used in the diff.
   - Skip APIs in unchanged lines (only evaluate touched code)
   - Skip patterns tracked in known debt registry

3. **Cache check:** For each extracted API:
   - Session cache HIT → reference existing finding, skip query
   - Dynamic catalog HIT (not expired) → use cached finding, skip query
   - Static baseline match → use static finding, mark as "static-only"
   - MISS → proceed to web verification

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
   - ≥ 0.7 AND web-verified AND DEPRECATED/REMOVED → **REQUIRE** (Tier 1 promoted)
   - 0.5–0.69 → **PROPOSE** with evidence
   - < 0.5 → **SILENT**

7. **Delegate:** Route concerns to domain-owning skills:
   - Abstraction leakage → `abstraction-leakage-detector`
   - Expression changes → `expression-translation-safety`
   - Cache/fingerprint impact → `compiled-query-stability`
   - Deprecation pipeline → `breaking-change-pipeline`
   - Feature flag needed → `feature-flag-lifecycle`
   - Threading concern → INFORM (not delegate) `concurrency-safety`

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

8. **UNVERIFIED is an honest answer.** When a pattern cannot be verified (MCP
   unavailable, unclear docs, ambiguous results), classify as UNVERIFIED.
   Never guess. Never extrapolate from adjacent APIs.

### Tier 1 Promotion Guards

9. **Max 2 promotions per session.** Prevents promotion fatigue. Additional
   HIGH-confidence findings are emitted as PROPOSE with a note: "Would promote
   to REQUIRE but session promotion limit reached."

10. **Promotion requires source URL.** Every REQUIRE finding includes the
    Microsoft Learn URL that confirms the deprecation/removal. No URL → no
    promotion.

11. **Dismissed promotions are recorded.** When the maintainer dismisses a
    REQUIRE finding with rationale, the dismissal is stored in the dynamic
    catalog. The finding is not re-promoted in future sessions (emitted as
    PROPOSE with "previously dismissed" note instead).

### Ecosystem Safety

12. **Never contradict governance/*.** If the MCP verifier's suggestion would
    violate a cardinal rule (CLAUDE.md §C), the suggestion is suppressed.

13. **Never duplicate another skill's finding.** If `concurrency-safety` already
    catches `async void`, the MCP verifier does not pile on with "Microsoft docs
    also say async void is bad."

14. **Framework conventions are exempt.** The framework's own abstractions
    (e.g., `AutoCompiledSpecificationExecutor`) are by definition the
    recommended pattern within this codebase. The MCP verifier does not
    suggest replacing them with lower-level EF Core APIs.

## Static Anti-Pattern Baseline

These patterns are verified as problematic across all modern .NET versions and
do not require web verification:

### EF Core (Framework-Agnostic)
- `DbContext` registered as singleton → scoped or `AddDbContextFactory`
- `OnConfiguring` for connection string → DI registration
- `UseLazyLoadingProxies` in new code → explicit loading or projection
- `EF.CompileAsyncQuery` directly → use `AutoCompiledSpecificationExecutor` (framework pattern)
- N+1 via lazy loading → specification with `AddInclude`

### ASP.NET Core / DI
- Captive dependency (scoped in singleton) → `IServiceScopeFactory` or `IDbContextFactory`
- `BuildServiceProvider()` in ConfigureServices → `IOptions<T>` pattern
- `new HttpClient()` → `IHttpClientFactory`

### OpenTelemetry
- `new Activity(...)` → `ActivitySource.StartActivity(...)`
- Per-request `new Meter(...)` → static/singleton `Meter`
- Unbounded metric tags → delegate to `observability-standards`

### General .NET
- `Newtonsoft.Json` in new code → `System.Text.Json` (CLAUDE.md §F)
- `dynamic` in new signatures → strongly-typed alternative (CLAUDE.md §F)
- Sync-over-async (`.Result`, `.Wait()`) → delegate to `concurrency-safety`

## Dynamic Findings Catalog

**Location:** `docs/Claude/verified-patterns.json`

**Schema:**
```json
[
  {
    "pattern": "string — API or pattern name",
    "framework": "string — e.g., efcore-10.0, dotnet-10.0, otel-1.x",
    "status": "CURRENT | DEPRECATED | SUPERSEDED | REMOVED | UNVERIFIED",
    "notes": "string — what changed and why it matters",
    "replacement": "string | null — recommended alternative",
    "source": "string — Microsoft Learn URL",
    "verified": "ISO 8601 date — when last verified",
    "expires": "ISO 8601 date — when to re-verify",
    "dismissed": "boolean — true if maintainer dismissed the finding",
    "dismissalRationale": "string | null — why it was dismissed"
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
|-----------|------|---------------|
| Network available, queries < 5s | Full | `✓ Web-verified` |
| Network available, some queries timeout | Partial | `⚠ Partial (some queries timed out)` |
| Network unavailable | Static | `⚠ Static-only (network unavailable)` |
| Query budget exhausted | Mixed | `⚠ Mixed (budget exhausted, N patterns static-only)` |

**All modes report the degradation state.** The maintainer always knows the
verification depth.

## Veto Behavior

### Tier 1 (Promoted — score ≥ 0.7, web-verified, DEPRECATED/REMOVED)
- **REQUIRE** response to DEPRECATED pattern with source URL
- **REQUIRE** response to REMOVED API with source URL
- **REQUIRE** review of behavioral changes confirmed in breaking changes page

### Tier 2 (Default — all other findings)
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
   ```
   [REQUIRE] AddPooledDbContextFactory pool size default changed (1024 → 128) in EF Core 10
     Score: 0.85 | Source: https://learn.microsoft.com/ef/core/...
     File: DependencyInjection.cs:42
     Action: Specify explicit pool size or confirm 128 is adequate.
   ```
10. **INFORM** `concurrency-safety`: pooled factory thread-safety implications may differ
11. **Update** dynamic catalog with verified finding
12. **Continue** scanning remaining infrastructure patterns within budget
```

---

## 10. Implementation Plan

### Phase 1: Foundation (Immediate)

| Step | Action | File | Tier |
|---|---|---|---|
| 1a | Create the skill file | `.claude/skills/evolution/api-currency-verifier.md` | T2 (new internal skill) |
| 1b | Create empty dynamic catalog | `docs/Claude/verified-patterns.json` | T0 (new file) |
| 1c | Update CLAUDE.md skill inventory | `CLAUDE.md` §J (22→23, evolution 1→2) | T1 (doc update) |
| 1d | Add `learn.microsoft.com` to WebFetch allowlist | `.claude/settings.local.json` | T0 (config) |

### Phase 2: Cross-Skill Integration (After Phase 1 Verified)

| Step | Action | File | Tier |
|---|---|---|---|
| 2a | Add delegation clause to `provider-convergence` | `.claude/skills/persistence/provider-convergence.md` | T1 |
| 2b | Add delegation clause to `compiled-query-stability` | `.claude/skills/performance/compiled-query-stability.md` | T1 |
| 2c | Add delegation clause to `system-simplifier` | `.claude/skills/architecture/system-simplifier.md` | T1 |
| 2d | Add delegation clause to `abstraction-leakage-detector` | `.claude/skills/governance/abstraction-leakage-detector.md` | T1 |

### Phase 3: Validation (After Phase 2)

| Test | Method | Expected Outcome |
|---|---|---|
| Trigger test | Edit `DependencyInjection.cs` with `AddPooledDbContextFactory` | Skill activates, queries breaking changes page |
| Score test | Introduce known-deprecated pattern | Score ≥ 0.7, Tier 1 promoted |
| Dedup test | Same pattern in 3 files | Single query, aggregated output |
| Degradation test | Disable network | Static-only mode, degradation header |
| Budget test | Touch 10 unique patterns | Max 5 queries, remaining static-only |
| Cross-skill test | Finding involves abstraction leakage | DELEGATE to `abstraction-leakage-detector` |
| Known-debt test | Touch `Domain.Specifications` EF dependency | SKIP with "known debt" note |
| TargetFramework test | Change `net9.0` → `net10.0` | Full audit, catalog invalidated |

### What NOT to Implement

| Item | Reason |
|---|---|
| `.mcp.json` MCP server config | Redundant — WebSearch + WebFetch suffice |
| Automated catalog refresh cron | Over-engineering — quarterly manual audit is sufficient |
| Scoring ML model | Over-engineering — deterministic scoring is sufficient |
| Persistent session cache | Over-engineering — session cache resets naturally |

---

## 11. Verification Matrix

### Governance Compliance

| Rule | Status | Evidence |
|---|---|---|
| Dependencies flow inward (§C.1) | ✓ Compliant | Skill is a markdown file, no code dependencies |
| Provider concepts stay in providers (§C.2) | ✓ Compliant | Skill mentions providers only in anti-pattern catalog |
| Public surface is wire protocol (§C.3) | ✓ N/A | Skill adds no public API surface |
| Cross-provider parity (§C.4) | ✓ Compliant | Skill verifies patterns across providers |
| Deprecation pipeline (§C.5) | ✓ Compliant | Skill delegates to `breaking-change-pipeline` |

### Skill Convention Compliance

| Convention | Status | Evidence |
|---|---|---|
| Frontmatter (name, description) | ✓ | Matches `feature-flag-lifecycle` format |
| Sections (Activation, CAN, CANNOT, etc.) | ✓ | Follows established pattern |
| Veto behavior documented | ✓ | Explicit REQUIRE/PROPOSE/NEVER matrix |
| Delegation network documented | ✓ | Bidirectional flows mapped |
| Canonical example included | ✓ | TargetFramework change walkthrough |

### Design Quality

| Criterion | Status | Evidence |
|---|---|---|
| Transport-agnostic | ✓ | No MCP coupling; uses WebSearch/WebFetch |
| Degradation defined | ✓ | Four degradation modes with headers |
| Budget-controlled | ✓ | 5 queries/session, 5s/query, 2 promotions/session |
| Self-correcting | ✓ | Dynamic catalog with expiration and re-verification |
| Non-duplicating | ✓ | Dedup rules, known-debt bypass, cross-skill boundaries |
| Auditable | ✓ | Source URLs, scores, and degradation state in every output |

### Risk Assessment

| Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|
| Web results are stale/wrong | Medium | Medium | UNVERIFIED classification; never auto-correct |
| Skill becomes noise | Low (post-fix) | High | Relevance scoring, emission threshold, promotion limits |
| Query budget too restrictive | Low | Low | 5 queries covers 95th percentile; static fallback |
| Dynamic catalog grows unbounded | Low | Low | Expiration TTL; manual cleanup during quarterly audit |
| Cross-skill delegation ignored | Medium | Low | INFORM (not DELEGATE) for self-contained skills |
| TargetFramework change overwhelms | Low | Medium | Full budget allocated; excess patterns deferred to next session |

---

## Appendix A: Original Plan Delta Summary

| Aspect | Original Plan | Refined Version | Rationale |
|---|---|---|---|
| **Name** | `mcp-documentation-verifier` | `api-currency-verifier` | Transport-agnostic naming |
| **Infrastructure** | `.mcp.json` with MCP server | None (WebSearch + WebFetch) | Eliminate redundant infra |
| **Enforcement** | Tier 2 only | Tier 2 + conditional Tier 1 | Prevent advisory decay |
| **Anti-patterns** | Static catalog only | Static + dynamic + expiration | Prevent catalog drift |
| **Scoring** | None | 0.0–1.0 confidence × severity | Control signal/noise ratio |
| **Deduplication** | None | Session cache + file aggregation | Prevent redundant queries |
| **Degradation** | Undefined | 4-mode degradation ladder | Graceful failure |
| **TargetFramework** | Not a trigger | MANDATORY CRITICAL trigger | Highest-value activation |
| **concurrency-safety** | DELEGATE | INFORM (respects self-contained) | Correct delegation contract |
| **Budget** | Implicit | 5 queries, 5s timeout, 2 promotions | Explicit cost control |
| **Dynamic catalog** | None | `verified-patterns.json` with TTL | Persistent cross-session memory |
| **Known debt bypass** | None | Skip patterns in CLAUDE.md §J | Eliminate noise from known issues |
| **Output format** | Unstructured | Structured box with header, scores, sources | Consistent, parseable |

## Appendix B: Skill Count After Implementation

```
| Area                  | Count | Skills                                              |
|-----------------------|-------|------------------------------------------------------|
| governance (5)        | 5     | abstraction-leakage-detector,                        |
|                       |       | dependency-direction-enforcer,                       |
|                       |       | over-engineering-guard,                              |
|                       |       | test-contract-enforcer,                              |
|                       |       | concurrency-safety                                   |
| api-contract (2)      | 2     | public-surface-diff,                                 |
|                       |       | breaking-change-pipeline                             |
| persistence (3)       | 3     | provider-convergence,                                |
|                       |       | expression-translation-safety,                       |
|                       |       | query-shape-validator                                |
| performance (2)       | 2     | compiled-query-stability,                            |
|                       |       | cache-correctness                                    |
| distributed-systems (2)| 2    | event-contract-stability,                            |
|                       |       | failure-mode-validator                               |
| observability (1)     | 1     | observability-standards                              |
| ai-usability (2)      | 2     | api-design-standards,                                |
|                       |       | agent-experience-designer                            |
| architecture (4)      | 4     | system-simplifier,                                   |
|                       |       | abstraction-designer,                                |
|                       |       | hot-path-optimizer,                                  |
|                       |       | agent-experience-designer                            |
| evolution (2)         | 2     | feature-flag-lifecycle,                              |
|                       |       | api-currency-verifier ← NEW                          |
|-----------------------|-------|------------------------------------------------------|
| TOTAL                 | 23    |                                                      |
```
