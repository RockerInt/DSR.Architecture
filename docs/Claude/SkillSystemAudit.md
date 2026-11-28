# Skill System Deep Audit

**Date:** 2026-04-13
**Author:** Claude (Principal Architect on duty)
**Scope:** All 23 skills in `.claude/skills/`, CLAUDE.md governance model, supporting artifacts
**Purpose:** Reverse-engineer the skill system to inform the design of a governed Memory System

---

## 1. Inventory

### 1.1 Complete Skill Registry

| # | Skill | Category | Authority | Activation Triggers | Primary Responsibility | Output Semantics |
|---|-------|----------|-----------|-------------------|----------------------|-----------------|
| 1 | `abstraction-leakage-detector` | governance | Tier 0 — absolute veto | Edits to Domain/, Domain.Specifications/, Application/, Persistence.Abstractions/; new `using` directives | Detect provider-specific concepts leaking into provider-agnostic packages; enforce DDD boundaries | REJECT |
| 2 | `concurrency-safety` | governance | Tier 0 — absolute veto | New/changed async methods, shared mutable state, Task.Run/.Result/.Wait(), missing ConfigureAwait, CQRS handlers | Enforce async discipline, thread-safety, CQRS read/write separation | REJECT, FLAG |
| 3 | `dependency-direction-enforcer` | governance | Tier 0 — absolute veto | .csproj edits, Directory.Packages.props, Directory.Build.props, new ProjectReference/PackageReference | Validate dependency graph remains inward-flowing DAG | REJECT |
| 4 | `over-engineering-guard` | governance | Tier 0/1 — absolute veto | New interface, abstract class, package, extension point; phrases like "abstract over," "make pluggable" | Prevent accreted abstraction — the framework's existential risk | BLOCK |
| 5 | `test-contract-enforcer` | governance | Tier 0/1 — conditional veto | New public types/members, persistence tests, performance changes, expression tree changes | Enforce test coverage requirements, Testcontainers mandate, conformance suites | REJECT, REQUIRE, FLAG |
| 6 | `breaking-change-pipeline` | api-contract | Tier 0/1 — conditional veto | Breaking changes, [Obsolete], remove/rename/replace/v2 mentions, new public declarations | Classify breaks, enforce migration artifacts, minimize public surface | REJECT, BLOCK, CHALLENGE |
| 7 | `public-surface-diff` | api-contract | Tier 0/1 — conditional veto | Any change to public types, members, signatures, generic constraints, default params | Compute precise public API delta, gate SemVer decisions | REJECT, FLAG |
| 8 | `expression-translation-safety` | persistence | Tier 0 — conditional veto | ParameterRebinder, SpecificationExtensions, ExpressionFingerprintVisitor, SqlExpressionVisitor, MongoDB builders | Validate expression trees translate correctly across all providers | REJECT, BLOCK, REQUIRE, FLAG |
| 9 | `provider-convergence` | persistence | Tier 0/1 — conditional veto | Single-provider features, repository abstraction changes, provider-specific implementations | Detect and close behavioral divergence across EF/Mongo/Dapper | REJECT, REQUIRE, FLAG |
| 10 | `query-shape-validator` | persistence | Tier 1 — enforcement | Specs with AddInclude, multiple includes, aggregation specs, OneToMany relationships | Prevent Cartesian explosions, N+1s, unbounded collection loads | REJECT, FLAG, REQUIRE |
| 11 | `cache-correctness` | performance | Tier 0 — conditional veto | MultiLayerCacheCoordinator, MemoryCacheService, RedisCacheService, CacheVersionProvider, InvalidationCoordinator | Catch correctness bugs in L1/L2 cache sync, version invalidation, distributed pub/sub | REJECT, FLAG |
| 12 | `compiled-query-stability` | performance | Tier 0 — conditional veto | ExpressionFingerprintVisitor, CompiledQueryCache, AutoCompiledSpecificationExecutor, shape-affecting ISpecification properties | Protect EF compiled-query cache from fingerprint collisions and unbounded growth | REJECT, REQUIRE, BLOCK |
| 13 | `event-contract-stability` | distributed-systems | Tier 1 — enforcement | Types extending DomainEvent, integration event classes, event serialization, event metadata | Treat event schemas as wire contracts; enforce additive-only evolution | REJECT |
| 14 | `failure-mode-validator` | distributed-systems | Tier 1 — enforcement | New I/O calls, async flows, resilience policies, external service integrations, idempotency primitives | Validate failure handling, idempotency, and resilience for every I/O path | REJECT, FLAG |
| 15 | `observability-standards` | observability | Tier 1 — enforcement | I/O entry points, metrics, log statements, error paths, circuit breakers | Enforce trace completeness, metric cardinality, diagnosability | REJECT, FLAG |
| 16 | `api-design-standards` | ai-usability | Tier 1 — enforcement (cannot be silenced) | New/changed public type, method, member, extension method, file names | Enforce naming, predictability, clarity for LLM-consumed APIs | REJECT, PROPOSE |
| 17 | `cognitive-load-budget` | ai-usability | Tier 1/2 — enforcement/advisory | New public types, packages, methods; quarterly audits | Cap framework surface complexity via hard budgets | REJECT, REQUIRE |
| 18 | `system-simplifier` | architecture | Tier 2 — counter-proposal (HIGHEST priority among architecture skills) | Session start, >70% surface overlap, coexisting APIs >2 versions, over-engineering near-miss, quarterly | Continuously detect and eliminate redundancy; file backlog items autonomously | PROPOSE, FILE |
| 19 | `abstraction-designer` | architecture | Tier 2 — counter-proposal (dependent: cannot self-activate) | provider-convergence finding, explicit maintainer request, 3+ duplicate implementations | Design new abstractions only when real duplication justifies them | PROPOSE, REQUIRE |
| 20 | `agent-experience-designer` | architecture | Tier 2 — advisory (PROACTIVE; never rejects) | Every new public API, frequently misused APIs, quarterly audit, "how would Claude use this?" | Shape APIs for AI/LLM first-try correctness | PROPOSE |
| 21 | `hot-path-optimizer` | architecture | Tier 2 — counter-proposal (evidence-gated) | Benchmark regression >5%, profiler output, perf keywords, hot-path code edits, quarterly | Optimize critical execution paths; requires BenchmarkDotNet evidence | PROPOSE, REQUIRE, FLAG |
| 22 | `api-currency-verifier` | evolution | Tier 2 advisory / conditional Tier 1 | TargetFramework change, new PackageReference, DbContext registration, infrastructure edits | Verify .NET/EF/ASP.NET patterns against current Microsoft Learn docs | REQUIRE (promoted), PROPOSE, INFORM, DELEGATE |
| 23 | `feature-flag-lifecycle` | evolution | Tier 1 — enforcement | PersistenceFeatureFlags edits, flag options, flag checks, flag default flips | Govern flag birth, rollout, stabilization, retirement | REJECT, BLOCK, FLAG |

### 1.2 Category Distribution

```
governance          ██████████████████████ 5 skills (21.7%) — absolute/conditional veto
api-contract        ████████              2 skills (8.7%)  — conditional veto
persistence         ████████████          3 skills (13.0%) — conditional veto
performance         ████████              2 skills (8.7%)  — conditional veto
distributed-systems ████████              2 skills (8.7%)  — enforcement
observability       ████                  1 skill  (4.3%)  — enforcement
ai-usability        ████████              2 skills (8.7%)  — enforcement/advisory
architecture        ████████████████      4 skills (17.4%) — counter-proposal/advisory
evolution           ████████              2 skills (8.7%)  — conditional enforcement
```

### 1.3 Veto Power Distribution

| Veto Level | Skills | Count |
|-----------|--------|-------|
| Absolute veto (Tier 0) | abstraction-leakage-detector, concurrency-safety, dependency-direction-enforcer, over-engineering-guard | 4 |
| Conditional veto (Tier 0/1) | test-contract-enforcer, breaking-change-pipeline, public-surface-diff, expression-translation-safety, provider-convergence, cache-correctness, compiled-query-stability | 7 |
| Enforcement (Tier 1) | query-shape-validator, event-contract-stability, failure-mode-validator, observability-standards, api-design-standards, feature-flag-lifecycle | 6 |
| Advisory/Enforcement (Tier 1/2) | cognitive-load-budget, api-currency-verifier | 2 |
| Counter-proposal/Advisory only | system-simplifier, abstraction-designer, agent-experience-designer, hot-path-optimizer | 4 |

**Observation:** 11 of 23 skills (47.8%) have veto or conditional veto power. The system is defense-heavy — by design, since framework errors are asymmetrically costly.

---

## 2. Enforcement Model

### 2.1 Decision Flow

```
Code Change
    │
    ▼
┌─────────────────────────────────────────────────┐
│ 1. GOVERNANCE/* (runs first, veto-capable)       │
│    abstraction-leakage-detector                  │
│    concurrency-safety                            │
│    dependency-direction-enforcer                 │
│    over-engineering-guard                        │
│    test-contract-enforcer                        │
└─────────────────┬───────────────────────────────┘
                  │ (all run, no short-circuit)
                  ▼
┌─────────────────────────────────────────────────┐
│ 2. ARCHITECTURE/* (runs second, counter-proposal)│
│    system-simplifier                             │
│    abstraction-designer                          │
│    agent-experience-designer                     │
│    hot-path-optimizer                            │
└─────────────────┬───────────────────────────────┘
                  │
                  ▼
┌─────────────────────────────────────────────────┐
│ 3. VALIDATION LAYER (runs third)                 │
│    api-contract/*                                │
│    persistence/*                                 │
│    performance/*                                 │
│    distributed-systems/*                         │
│    observability/*                               │
│    ai-usability/*                                │
└─────────────────┬───────────────────────────────┘
                  │
                  ▼
┌─────────────────────────────────────────────────┐
│ 4. EVOLUTION/* (runs last)                       │
│    api-currency-verifier                         │
│    feature-flag-lifecycle                        │
└─────────────────┬───────────────────────────────┘
                  │
                  ▼
┌─────────────────────────────────────────────────┐
│ CONFLICT RESOLUTION PROTOCOL                     │
│  Step 1: Constitution (CLAUDE.md A-D) wins       │
│  Step 2: Priority order resolves ties            │
│  Step 3: Veto hierarchy applied                  │
│  Step 4: Mandatory single decision               │
│  Step 5: Conflict logging                        │
└─────────────────┬───────────────────────────────┘
                  │
                  ▼
        APPROVE / REJECT / CONDITIONAL_APPROVE
```

### 2.2 Decision Semantics

| Decision | Meaning | Binding? |
|----------|---------|----------|
| REJECT | Change must not proceed | Yes |
| REQUIRE | Condition must be satisfied before approval | Yes (unsatisfied = REJECT) |
| BLOCK | Specific aspect blocked (variant of REJECT) | Yes |
| CHALLENGE | Justification demanded (variant of REQUIRE) | Conditional |
| PROPOSE | Non-blocking improvement suggestion | No |
| FLAG | Warning signal, no action required | No |
| FILE | Autonomous backlog entry | No |
| INFORM | Cross-skill notification | No |
| DELEGATE | Route concern to domain-owning skill | No |

### 2.3 Priority Order Under Conflict

```
1. Correctness of the abstraction contract
2. Backward compatibility of the public surface
3. Internal consistency (parity, naming, dependency direction)
4. Performance of the hot path
5. AI usability of the API
6. Developer ergonomics of the framework author
```

This priority order is the tiebreaker. A correctness REJECT always overrides a performance PROPOSE. A compatibility REJECT overrides a consistency REQUIRE.

### 2.4 Enforcement Boundaries

**Hard boundary:** Governance skills have absolute veto. No lower-tier rule overrides them.

**Soft boundary:** Architecture skills produce counter-proposals that are "first-class" per CLAUDE.md but cannot block. The gap between "first-class" and "non-blocking" is the system's primary tension point. In practice, architecture proposals may be ignored without consequence.

**Missing boundary:** There is no formal enforcement of *whether skills actually run*. The system depends entirely on Claude's activation judgment. No skill can force another skill to activate. The "parallel execution" mandate in CLAUDE.md Section J is procedural, not mechanical.

---

## 3. Delegation Graph

### 3.1 Complete Directed Graph

```
                    ┌──────────────────┐
                    │ api-currency-    │
          ┌───────▶│ verifier         │◀──────────────┐
          │         │ (EVOLUTION HUB)  │               │
          │         └──┬──┬──┬──┬──┬──┘               │
          │            │  │  │  │  │                   │
          │            │  │  │  │  └───INFORM──▶ concurrency-safety
          │            │  │  │  │                       (DEAD END)
          │            │  │  │  └──INFORM──▶ provider-convergence ──▶ expression-translation-safety
          │            │  │  │                     ▲                          │
          │            │  │  │                     │                          │
          │            │  │  └─────▶ feature-flag-lifecycle                   │
          │            │  │              │                                    │
          │            │  │              └──▶ breaking-change-pipeline        │
          │            │  │                       ▲  (SINK)                   │
          │            │  └───▶ compiled-query-stability ◀───────────────────┘
          │            │              │         ▲
          │            │              └──▶ hot-path-optimizer
          │            │                       │
          │            └────▶ abstraction-leakage-detector ◀──▶ dependency-direction-enforcer
          │                                    │
          │                                    └──▶ api-currency-verifier (bidirectional)
          │
          ├─ system-simplifier ──┬──▶ abstraction-designer ──▶ provider-convergence
          │       ▲              │                          └──▶ breaking-change-pipeline
          │       │              └──▶ hot-path-optimizer
          │       │
          │       └── over-engineering-guard (near-miss trigger)
          │
          ├─ cognitive-load-budget ──▶ system-simplifier
          │
          ├─ test-contract-enforcer ──▶ hot-path-optimizer
          │
          ├─ agent-experience-designer ──▶ api-design-standards (DEAD END)
          │
          ├─ query-shape-validator ──▶ compiled-query-stability
          │
          └─ event-contract-stability ◀──▶ failure-mode-validator
```

### 3.2 Hub Analysis

| Skill | Outbound | Inbound | Total | Role |
|-------|----------|---------|-------|------|
| `api-currency-verifier` | 7 (5 DELEGATE + 2 INFORM) | 5 | 12 | **Central hub** — highest connectivity in the system |
| `breaking-change-pipeline` | 0 | 4 | 4 | **Terminal sink** — receives from many, delegates to none |
| `compiled-query-stability` | 2 | 3 | 5 | **Performance hub** — bridges persistence and performance |
| `hot-path-optimizer` | 1 | 3 | 4 | **Performance sink** — terminal for perf concerns |
| `provider-convergence` | 2 | 3 | 5 | **Persistence hub** — bridges providers and evolution |
| `system-simplifier` | 3 | 2 | 5 | **Architecture hub** — drives simplification across system |
| `abstraction-leakage-detector` | 2 | 2 | 4 | **Governance hub** — bridges governance and evolution |

### 3.3 Isolated Skills (No Delegation)

These skills are explicitly self-contained — no inbound or outbound delegations:

| Skill | Category | Stated Reason |
|-------|----------|---------------|
| `concurrency-safety` | governance | "This skill is self-contained" |
| `cache-correctness` | performance | "None" under Delegation |
| `observability-standards` | observability | "None" under Delegation |
| `api-design-standards` | ai-usability | "This skill is self-contained" |
| `public-surface-diff` | api-contract | "This skill classifies only" |

**Assessment:** `public-surface-diff` is formally isolated but semantically coupled to `breaking-change-pipeline` — it produces classifications that `breaking-change-pipeline` "consumes." This is an implicit data-flow dependency with no formal delegation channel.

### 3.4 Structural Issues

**Dead delegations:** None found. All declared outbound targets exist.

**Circular dependencies:**
- `abstraction-leakage-detector` ←→ `api-currency-verifier` (bidirectional)
- `provider-convergence` ←→ `api-currency-verifier` (bidirectional)
- `compiled-query-stability` ←→ `api-currency-verifier` (bidirectional)
- `event-contract-stability` ←→ `failure-mode-validator` (bidirectional)

These bidirectional links are intentional (each skill routes different concerns to the other) but they lack cycle-breaking semantics. There is no guard against infinite delegation loops. In practice, loops don't occur because Claude's context window is the implicit terminator, but this is fragile.

**Missing delegation paths:**
1. `observability-standards` → nowhere. When a trace/metric concern overlaps with a performance concern (e.g., high-cardinality metrics causing perf degradation), there is no delegation to `hot-path-optimizer` or `cache-correctness`.
2. `concurrency-safety` → nowhere. When a thread-safety issue is detected in cache code, there is no delegation to `cache-correctness`.
3. `test-contract-enforcer` has no inbound delegations. No skill routes "you need tests for this" to it — skills that REQUIRE evidence (e.g., `hot-path-optimizer` requiring benchmarks) enforce their own test requirements independently.
4. `cognitive-load-budget` → `system-simplifier` exists, but `system-simplifier` → `cognitive-load-budget` does not. Simplification proposals cannot trigger a budget re-evaluation.

---

## 4. Signal Flow Analysis

### 4.1 Primary Signal Paths

**Path 1: Code Change → Governance → Decision**
```
.csproj edit → dependency-direction-enforcer → REJECT/APPROVE
using directive → abstraction-leakage-detector → REJECT → dependency-direction-enforcer (delegation)
async method → concurrency-safety → REJECT
new interface → over-engineering-guard → BLOCK → cognitive-load-budget (delegation)
```
Characteristic: Fast, binary. These paths produce REJECT/APPROVE with minimal intermediate processing.

**Path 2: Code Change → Persistence Validation → Decision**
```
spec composition → expression-translation-safety → REJECT/REQUIRE
  └──▶ compiled-query-stability (if fingerprint affected)
       └──▶ hot-path-optimizer (if performance proposal)
            └──▶ breaking-change-pipeline (if public API change)
```
Characteristic: Chain propagation. A single spec change can cascade through 4 skills.

**Path 3: Code Change → API Surface → Decision**
```
public declaration → public-surface-diff → classification
  ├── breaking-change-pipeline → REJECT/CHALLENGE (migration artifacts)
  ├── api-design-standards → REJECT/PROPOSE (naming)
  └── agent-experience-designer → PROPOSE (LLM usability)
```
Characteristic: Fan-out. One change activates 3-4 skills producing different signal types. The `public-surface-diff` → `breaking-change-pipeline` dependency is implicit (no formal delegation).

**Path 4: Infrastructure Change → Evolution → Decision**
```
TargetFramework change → api-currency-verifier
  ├── WebSearch/WebFetch → score → REQUIRE or PROPOSE
  ├── DELEGATE → abstraction-leakage-detector
  ├── DELEGATE → expression-translation-safety
  ├── DELEGATE → compiled-query-stability
  ├── DELEGATE → breaking-change-pipeline
  ├── DELEGATE → feature-flag-lifecycle
  ├── INFORM → concurrency-safety
  └── INFORM → provider-convergence
```
Characteristic: Broadcast. The `api-currency-verifier` acts as a change amplifier, touching 7 other skills.

**Path 5: Architecture (Proactive)**
```
session start → system-simplifier → health scan
  ├── PROPOSE simplification → ARCHITECTURE_BACKLOG.md
  ├── route to abstraction-designer → PROPOSE with deletion plan
  └── route to hot-path-optimizer → REQUIRE evidence
```
Characteristic: Background. Not triggered by code changes but by session lifecycle.

### 4.2 Signal Duplication

| Signal | Produced By | Risk |
|--------|------------|------|
| "async void is bad" | concurrency-safety, api-currency-verifier | api-currency-verifier explicitly avoids this (rule 13: "never duplicate another skill's finding") |
| "boolean param in public API" | api-design-standards, agent-experience-designer | agent-experience-designer defers naming enforcement to api-design-standards. But both can fire on the same change. |
| "ConfigureAwait missing" | concurrency-safety | Only one source — clean. |
| "public surface grew" | public-surface-diff, breaking-change-pipeline, cognitive-load-budget | Three skills independently measure surface growth. Each produces different signals, but the user experiences them as redundant. |
| "this needs tests" | test-contract-enforcer, hot-path-optimizer (for benchmarks), expression-translation-safety (for round-trip tests), provider-convergence (for conformance tests) | Four skills independently REQUIRE different types of evidence. No coordination on what "tested" means holistically. |
| "captured collection in predicate" | query-shape-validator, compiled-query-stability | Both reject captured collections. The activation triggers overlap (spec predicates affect both shape and fingerprint). |

### 4.3 Signal Gaps

| Gap | Description | Impact |
|-----|-------------|--------|
| No observability → performance link | High-cardinality metrics degrade perf, but observability-standards has no delegation to any performance skill | Metric cardinality issues are enforced in isolation without understanding runtime cost |
| No concurrency → cache link | Thread-safety bugs in cache code detected by concurrency-safety cannot be routed to cache-correctness for domain-specific analysis | Concurrency issues in cache code get generic treatment instead of cache-specific reasoning |
| No test aggregation | Four skills independently require evidence/tests but never produce a unified "test coverage assessment" | The maintainer receives N separate test demands with no prioritization |
| No cross-skill activation feedback | Skill A cannot confirm that skill B actually ran | A delegation is a hope, not a guarantee. If the delegated skill's activation triggers don't match, the concern is dropped silently |
| No "change size" signal | No skill reasons about whether a change is too large to evaluate correctly | Large PRs receive the same skill activation as single-line changes, but skill quality degrades with PR size |
| No regression detection | No skill tracks whether a previously-rejected pattern is reintroduced in a later session | A rejected pattern can reappear in the next conversation with zero memory of the prior rejection |

---

## 5. Decision Logic

### 5.1 Formal Model (as specified in CLAUDE.md)

```
Evaluate(change) → {APPROVE, REJECT, CONDITIONAL_APPROVE}
```

The decision is computed by:
1. All skills evaluate in parallel (within their execution tier)
2. Any REJECT → final decision = REJECT
3. Any unsatisfied REQUIRE → final decision = REJECT
4. All REQUIRE satisfied, no REJECT → CONDITIONAL_APPROVE
5. No REJECT, no REQUIRE → APPROVE

### 5.2 Implicit Scoring (Inferred)

CLAUDE.md does not define explicit severity scoring for most skills. Only `api-currency-verifier` has a formal scoring system (confidence * severity on [0.0, 1.0]). For all other skills, severity is determined by:

**Binary classification:** Most governance and persistence skills operate on binary logic — a rule is violated or it is not. There is no "partial violation." This makes the system predictable but inflexible.

**Implicit severity hierarchy (inferred from language):**
```
"FORBIDDEN" / "NEVER" / "BUG"  → absolute (always REJECT)
"REJECTED"                      → strong (REJECT unless explicit maintainer override)
"BLOCK"                         → strong (variant of REJECT with emphasis)
"REQUIRE evidence"              → conditional (REJECT if evidence missing)
"CHALLENGE"                     → medium (demand justification, may approve)
"FLAG"                          → low (informational, no action)
"PROPOSE"                       → advisory (non-blocking suggestion)
```

### 5.3 Multi-Finding Combination

When multiple findings exist for one change, the combination rule is:

1. **Worst-case wins.** One REJECT among 10 APPROVEs = REJECT.
2. **REQUIREs accumulate.** All REQUIRE conditions must be satisfied. There is no "meet 3 of 5."
3. **PROPOSEs are additive.** Multiple PROPOSE outputs are listed but do not combine into a REQUIRE.
4. **FLAGs have no combinatorial effect.** Ten FLAGs do not escalate to a REQUIRE.

**Missing:** There is no mechanism for escalating accumulated low-severity signals. If 8 skills FLAG something but none REJECT, the system treats this identically to 1 FLAG. This is a deliberate design choice (prevents false positives from overriding real judgment) but means the system cannot detect slow-burn degradation from many small concerns.

### 5.4 Ambiguity Resolution

When ambiguity is irreducible, CLAUDE.md mandates:
> "Provide a primary decision with a clearly marked fallback option. Never present two equal alternatives without a recommendation."

This means Claude must always break ties. The priority order (Section D) is the designated tiebreaker. In practice, most ambiguities are between:
- Performance vs. API surface (hot-path-optimizer wants to optimize, breaking-change-pipeline wants to minimize changes)
- Consistency vs. Ergonomics (provider-convergence wants parity, agent-experience-designer wants LLM usability)

The priority order resolves both: correctness > compatibility > consistency > performance > AI usability.

---

## 6. Existing Memory Model

### 6.1 Explicit State (Persistent, Governed)

| Artifact | Location | Owner | Read By | Written By | Lifecycle |
|----------|----------|-------|---------|-----------|-----------|
| `CLAUDE.md` | Root | Maintainer | All skills | Maintainer only | Static — changes are T3+ |
| `ARCHITECTURE_BACKLOG.md` | Root | system-simplifier | architecture/* | system-simplifier, unification-engine (mentioned but doesn't exist) | Persistent — items added/resolved |
| `docs/Claude/verified-patterns.json` | docs/Claude/ | api-currency-verifier | api-currency-verifier | api-currency-verifier | Dynamic — entries created, expired, dismissed |

### 6.2 Explicit State (Persistent, Ungoverned)

| Artifact | Location | Expected By | Actual State |
|----------|----------|-------------|-------------|
| `DEPRECATIONS.md` | Root | breaking-change-pipeline | **Does not exist** |
| `parity-gaps.md` | Unknown | provider-convergence | **Does not exist** |
| Flag Registry | Unknown | feature-flag-lifecycle | **No standalone file — embedded in `PersistenceFeatureFlags` class** |
| Shadow mode evidence | PR descriptions | feature-flag-lifecycle, compiled-query-stability | **Ephemeral — lives in PR descriptions, not tracked** |

### 6.3 Implicit State (Ephemeral, Ungoverned)

| Type | Description | Skills That Rely On It | Persistence |
|------|-------------|----------------------|-------------|
| Session cache | api-currency-verifier caches query results within a session | api-currency-verifier | Ephemeral — lost between conversations |
| Public-surface-diff classifications | public-surface-diff produces classifications consumed by breaking-change-pipeline | public-surface-diff, breaking-change-pipeline | Ephemeral — no persistence between sessions |
| Activation judgment | Claude decides which skills to activate based on diff content | All skills | Ephemeral — no record of activation decisions |
| Conflict resolution trace | CLAUDE.md requires conflict logging but the log is conversation text | All skills | Ephemeral — lost between conversations |
| Prior rejection memory | Whether a pattern was previously rejected | All skills | **None — a rejected pattern can reappear with no memory** |
| Backlog item status | Whether an ARCHITECTURE_BACKLOG item has been acted on | system-simplifier | Semi-persistent — in the file, but status is never automatically updated |
| Complexity metrics | Public type counts, surface sizes, provider divergence index | cognitive-load-budget, system-simplifier | **None — recomputed from scratch each session** |
| Health signals | Session-start health scan results | system-simplifier | Ephemeral — not persisted, recomputed each session |

### 6.4 Memory Classification Matrix

| Memory Type | Persistent? | Governed? | Explicit? | Current State |
|-------------|-------------|-----------|-----------|---------------|
| Cardinal rules (CLAUDE.md) | Yes | Yes | Yes | Healthy |
| Skill definitions (.claude/skills/) | Yes | Yes | Yes | Healthy |
| Architecture backlog | Yes | Partial | Yes | Sparse (3 items, no completed items) |
| Verified patterns catalog | Yes | Yes | Yes | Empty (`[]`) |
| Deprecations registry | N/A | N/A | N/A | **Missing entirely** |
| Parity gaps registry | N/A | N/A | N/A | **Missing entirely** |
| Session cache | No | No | Implicit | Volatile |
| Activation history | No | No | No | **Does not exist** |
| Decision history | No | No | No | **Does not exist** |
| Complexity baselines | No | No | No | **Does not exist** |
| Pattern rejection history | No | No | No | **Does not exist** |

**Key finding:** The system has strong *rules* (23 skill files, CLAUDE.md) but almost no *memory*. It knows what to do but doesn't remember what it has done. Every session is a cold start.

---

## 7. Noise Analysis

### 7.1 Noise Sources by Skill

| Skill | Noise Risk | Reason |
|-------|-----------|--------|
| `api-design-standards` | **High** | Fires on every public change. Naming rules are subjective ("type names convey responsibility in five seconds"). Will produce FLAGs on established names that were previously accepted. |
| `agent-experience-designer` | **High** | Fires on "every new public API." Produces PROPOSE on every new method. Most proposals will be ignored because they are additive suggestions, not corrections. |
| `cognitive-load-budget` | **Medium** | Fires on "any new public type." Soft caps produce REQUIRE justification for exceedances that may already have been justified in prior sessions (no memory of prior justifications). |
| `system-simplifier` | **Medium** | Fires at "every session start." Health signals are recomputed from scratch. The same simplification opportunities are re-reported every session until acted on. |
| `observability-standards` | **Medium** | 14 hard constraints. Many are format-level (naming conventions, bucket boundaries). These produce noise on code that is already correct but doesn't match the exact template. |
| `test-contract-enforcer` | **Low** | Fires on real conditions (new public members, persistence tests). But "missing test" is always actionable. |
| `concurrency-safety` | **Low** | Binary rules (missing ConfigureAwait, .Result). Low false-positive rate. |

### 7.2 Duplicate Suggestion Risk

| Scenario | Skills Involved | User Experience |
|----------|----------------|-----------------|
| New public method on abstraction | public-surface-diff + breaking-change-pipeline + api-design-standards + agent-experience-designer + cognitive-load-budget | 5 skills may produce output for one method addition. User receives surface classification, migration artifact demand, naming feedback, LLM usability suggestion, and complexity budget warning. |
| Spec with captured collection | query-shape-validator + compiled-query-stability | Both REJECT the same pattern for overlapping reasons. |
| New boolean parameter | api-design-standards + agent-experience-designer | Both will flag it — one REJECTs, the other PROPOSEs an alternative. |
| Infrastructure code with missing Activity span | observability-standards + failure-mode-validator | observability-standards REJECTs missing span; failure-mode-validator REJECTs missing timeout documentation. Same code, different complaints. |

### 7.3 Skills Most Likely Ignored Over Time

| Skill | Ignore Risk | Reason |
|-------|------------|--------|
| `agent-experience-designer` | **Very High** | Advisory-only, PROPOSE-only, never blocks. Over time, its suggestions blend into background noise. |
| `system-simplifier` (health signals) | **High** | Reports the same issues every session. Without resolution tracking, it becomes a broken record. |
| `cognitive-load-budget` (soft caps) | **High** | "Justify why package can't be split" is asked repeatedly for packages that have already been justified. No memory of prior justifications. |
| `observability-standards` (format rules) | **Medium** | Activity naming conventions and log template rules are correct but feel pedantic when they fire on established patterns. |
| `api-currency-verifier` (PROPOSE findings) | **Medium** | Low-score PROPOSE findings ("better alternative exists") are informational and easily dismissed without consequence. |

---

## 8. Critical Gaps (Top 10)

### Gap 1: No Decision Memory

**Severity: Critical**

The system has no memory of past decisions. A pattern rejected in session N can be reintroduced in session N+1 with zero resistance. The maintainer may need to re-explain why a rejected approach is being re-rejected. Skills cannot say "we rejected this before because..." — they can only re-derive the rejection from rules.

**Impact:** Decision fatigue. The maintainer and Claude re-litigate settled questions.

### Gap 2: No Activation Audit Trail

**Severity: Critical**

There is no record of which skills activated on which changes. The mandate "all skills evaluate independently and in parallel" cannot be verified. If a skill should have fired but didn't (e.g., `expression-translation-safety` missed a `ParameterRebinder` change because the diff was complex), there is no detection mechanism.

**Impact:** Silent enforcement gaps. The system's correctness depends on Claude's activation judgment, which is unauditable.

### Gap 3: Missing Governed Artifacts

**Severity: High**

Two artifacts referenced by skills do not exist:
- `DEPRECATIONS.md` (referenced by `breaking-change-pipeline` as a required migration artifact)
- `parity-gaps.md` (referenced by `provider-convergence` as required for single-provider features)

Skills that REQUIRE entries in these files will produce REJECTs that cannot be resolved because the files don't exist.

**Impact:** Either the REQUIRE is silently waived (undermining enforcement) or the maintainer must create the file on first encounter (friction).

### Gap 4: Empty Dynamic Catalog

**Severity: High**

`docs/Claude/verified-patterns.json` is `[]`. The `api-currency-verifier`'s dynamic catalog — its persistent memory — is empty. Every session starts with zero cached findings. The session budget (5 queries) is consumed from scratch every time.

**Impact:** Wasted query budget. Repeated web searches for patterns already verified. Degraded mode triggered more often than necessary.

### Gap 5: No Complexity Baseline

**Severity: High**

`cognitive-load-budget` and `system-simplifier` measure complexity but have no persistent baseline. Every session recomputes public type counts, surface sizes, and provider divergence from scratch. There is no way to detect *trends* — only snapshots.

CLAUDE.md explicitly says system health signals should be "evaluated as trends, not snapshots." But trends require historical data, which does not persist.

**Impact:** Cannot detect slow-burn complexity growth. Cannot say "public type count grew 12% over the last 5 sessions."

### Gap 6: No Delegation Verification

**Severity: Medium-High**

When skill A delegates to skill B, there is no confirmation that B activated. The delegation is a routing hint, not a guaranteed execution. If B's activation triggers don't match the current diff, the delegation is silently dropped.

**Impact:** Delegation graph is aspirational, not actual. Cross-cutting concerns may fall through gaps.

### Gap 7: No Feedback Loop for Advisory Skills

**Severity: Medium**

Architecture skills (`system-simplifier`, `agent-experience-designer`, `hot-path-optimizer`) produce PROPOSE outputs that are non-blocking. There is no mechanism to track whether proposals are accepted, rejected, or ignored. A skill cannot learn that its proposals are consistently ignored and adjust its behavior.

**Impact:** Advisory skills produce proposals into a void. Over time, proposal quality cannot improve because there is no signal about what was useful.

### Gap 8: Implicit public-surface-diff → breaking-change-pipeline Coupling

**Severity: Medium**

`public-surface-diff` explicitly states: "This skill classifies only. `breaking-change-pipeline` consumes the classification." But there is no formal delegation. `public-surface-diff` produces a classification into conversation text, and `breaking-change-pipeline` is expected to read it. This works only because both skills share Claude's context window.

**Impact:** If the system ever moves to parallel execution (skills as separate agents), this implicit coupling breaks silently.

### Gap 9: No PR/Change Size Gating

**Severity: Medium**

No skill evaluates whether a change is too large to analyze correctly. A 2000-line PR receives the same treatment as a 10-line PR, but skill quality degrades with change size. Large PRs overwhelm the context window, causing skills to miss patterns they would catch in smaller changes.

**Impact:** Large PRs receive lower-quality governance. The system's reliability is inversely correlated with PR size.

### Gap 10: Unification Engine Reference

**Severity: Low**

`ARCHITECTURE_BACKLOG.md` references a `unification-engine` skill that does not exist in the skill system. This is either a planned skill or a stale reference.

**Impact:** Minor confusion. The backlog file claims to be updated by a skill that doesn't exist.

---

## 9. Memory System Readiness

### 9.1 Natural Integration Points

| Integration Point | Skills Affected | Memory Type | Difficulty |
|-------------------|----------------|-------------|-----------|
| **Decision log** — persist REJECT/REQUIRE/APPROVE outcomes per change | All 23 skills | Decision history | **Low** — append-only log, no complex schema |
| **Activation audit** — record which skills fired per session | All 23 skills | Activation trace | **Low** — append-only, minimal schema |
| **Complexity baseline** — persist snapshot metrics after each session | cognitive-load-budget, system-simplifier | Metric time-series | **Medium** — requires schema for metrics, trend computation |
| **Proposal tracker** — track PROPOSE outcomes (accepted/ignored/rejected) | system-simplifier, agent-experience-designer, hot-path-optimizer, api-currency-verifier | Feedback loop | **Medium** — requires status tracking and correlation |
| **Verified patterns catalog** — pre-populate and maintain | api-currency-verifier | Already designed | **Low** — schema exists, file exists, just needs population |
| **Governed artifacts** — create DEPRECATIONS.md, parity-gaps.md | breaking-change-pipeline, provider-convergence | Registry | **Low** — create files with defined schemas |
| **Justification memory** — persist maintainer justifications for overrides | cognitive-load-budget, over-engineering-guard | Contextual | **Medium** — needs per-rule storage, expiration |

### 9.2 Skills That Benefit Most

| Rank | Skill | Benefit of Memory | Why |
|------|-------|-------------------|-----|
| 1 | `system-simplifier` | **Transformative** | Currently re-scans from scratch every session. With memory: track simplification proposals, detect trend, stop re-reporting resolved items. |
| 2 | `api-currency-verifier` | **Transformative** | Currently has empty catalog, burns query budget every session. With memory: persistent catalog eliminates redundant web queries. |
| 3 | `cognitive-load-budget` | **Major** | Currently cannot detect trends. With memory: "public type count grew from 142 to 157 over last 6 sessions" enables real trend enforcement. |
| 4 | `breaking-change-pipeline` | **Major** | Currently references DEPRECATIONS.md that doesn't exist. With memory: deprecation pipeline becomes real, not aspirational. |
| 5 | `provider-convergence` | **Major** | Currently references parity-gaps.md that doesn't exist. With memory: parity tracking becomes persistent. |
| 6 | `over-engineering-guard` | **Significant** | Currently re-challenges abstractions that were previously justified. With memory: "this was justified in session N because..." |
| 7 | `feature-flag-lifecycle` | **Significant** | Currently cannot track flag age across sessions. With memory: "EnableCanonicalCacheKeys has been active for 3 minor versions — exceeds 2-version limit." |
| 8 | `hot-path-optimizer` | **Moderate** | Currently cannot track benchmark baselines. With memory: regression detection across sessions. |

### 9.3 Memory Integration Risks

| Risk | Description | Affected Skills | Mitigation |
|------|-------------|----------------|------------|
| **Stale memory authority** | If memory records old decisions as authoritative, they may conflict with evolved rules | All governance skills | Memory records must always cite the rule version. Rules in CLAUDE.md always override memory. |
| **Memory bloat** | Decision logs grow without bound. After 100 sessions, the decision history is too large to load. | All skills | Retention policy: keep last N sessions, aggregate older records into summaries. |
| **False consistency** | Memory of a prior APPROVE doesn't mean the same change is correct now. Rules evolve, context changes. | over-engineering-guard, cognitive-load-budget | Memory entries are evidence, not precedent. Current rules + current code are always re-evaluated. |
| **Governance bypass via memory** | "The memory says this was approved" used to skip governance evaluation | governance/* | Cardinal rule: memory informs but never overrides active skill evaluation. Memory is Tier 2 advisory at best. |
| **Circular memory feedback** | system-simplifier reads its own prior proposals and re-proposes them with more confidence | system-simplifier, architecture/* | Proposals must cite current code state, not prior proposals. Deduplication key on proposal content. |
| **Metric manipulation** | Complexity baselines could be gamed by splitting sessions to reset metrics | cognitive-load-budget | Baselines are per-codebase, not per-session. Computed from git state, not from session history. |

### 9.4 Architecture Recommendation for Memory System

The memory system should be structured as three layers:

**Layer 1: Decision Log (Append-only, governed)**
- Every REJECT, REQUIRE, APPROVE decision
- Every skill activation
- Every conflict resolution trace
- Schema: `{session_id, timestamp, skill, change_description, decision, rule_cited, outcome}`
- Retention: Last 30 sessions in detail, then aggregated

**Layer 2: Registry State (CRUD, governed)**
- `DEPRECATIONS.md` — deprecation pipeline entries
- `parity-gaps.md` — provider divergence tracking
- `verified-patterns.json` — API currency findings
- Flag registry — feature flag lifecycle tracking
- Complexity baselines — metric snapshots
- Schema: Per-artifact as already designed in skills

**Layer 3: Contextual Memory (Append/update, advisory)**
- Maintainer justifications for overrides
- Proposal outcomes (accepted/rejected/ignored)
- Session health signal history
- Schema: `{topic, context, decision, rationale, date, expiry}`
- Authority: Tier 2 advisory only — never overrides active evaluation

**Integration principle:** Memory informs; rules decide. A memory record that says "pattern X was approved" does not pre-approve pattern X in a future session. It provides context for the skill to reason about, but the skill must still evaluate against current rules and current code state.

---

## Appendix A: Skill Capability Matrix

| Capability | CAN | CANNOT | Skills Affected |
|-----------|-----|--------|-----------------|
| Read code / diffs | Yes | — | All 23 |
| Run static analysis / Roslyn | — | No | All 23 |
| Run tests / benchmarks | — | No | test-contract-enforcer, hot-path-optimizer |
| Execute code | — | No | All 23 |
| WebSearch / WebFetch | Yes | — | api-currency-verifier only |
| Write to files | Yes | — | system-simplifier (ARCHITECTURE_BACKLOG.md), api-currency-verifier (verified-patterns.json) |
| Self-activate proactively | Yes | — | system-simplifier, agent-experience-designer |
| Delegate to other skills | Yes | — | 16 of 23 (7 are self-contained) |
| Veto / REJECT | Yes | — | 19 of 23 (4 architecture skills cannot) |
| Produce PROPOSE only | — | Cannot REJECT | agent-experience-designer, hot-path-optimizer |

## Appendix B: Rules-per-Skill Count

| Skill | Hard Constraints | Forbidden Patterns | Total Rules |
|-------|-----------------|-------------------|-------------|
| abstraction-leakage-detector | 8 | 0 | 8 |
| concurrency-safety | 10 | 0 | 10 |
| dependency-direction-enforcer | 4 | 0 | 4 |
| over-engineering-guard | 5 | 5 | 10 |
| test-contract-enforcer | 7 | 0 | 7 |
| breaking-change-pipeline | 8 | 0 | 8 |
| public-surface-diff | 4 | 0 | 4 |
| expression-translation-safety | 4 | 0 | 4 |
| provider-convergence | 10 | 0 | 10 |
| query-shape-validator | 5 | 0 | 5 |
| cache-correctness | 5 | 0 | 5 |
| compiled-query-stability | 4 | 0 | 4 |
| event-contract-stability | 6 | 0 | 6 |
| failure-mode-validator | 9 | 0 | 9 |
| observability-standards | 14 | 0 | 14 |
| api-design-standards | 11 | 0 | 11 |
| cognitive-load-budget | 5 | 0 | 5 |
| system-simplifier | 5 | 4 | 9 |
| abstraction-designer | 6 | 5 | 11 |
| agent-experience-designer | 4 | 0 | 4 |
| hot-path-optimizer | 10 | 6 | 16 |
| api-currency-verifier | 14 | 0 | 14 |
| feature-flag-lifecycle | 5 | 0 | 5 |
| **TOTAL** | **163** | **20** | **183** |

## Appendix C: Full Delegation Adjacency List

```
abstraction-leakage-detector
  OUT → dependency-direction-enforcer
  OUT → api-currency-verifier
  IN  ← api-currency-verifier
  IN  ← dependency-direction-enforcer

dependency-direction-enforcer
  OUT → abstraction-leakage-detector
  IN  ← abstraction-leakage-detector

over-engineering-guard
  OUT → cognitive-load-budget
  OUT → system-simplifier (near-miss trigger)

cognitive-load-budget
  OUT → system-simplifier

test-contract-enforcer
  OUT → hot-path-optimizer

concurrency-safety
  (self-contained — no delegations)
  IN  ← api-currency-verifier (INFORM only)

public-surface-diff
  (self-contained — implicit consumer: breaking-change-pipeline)

breaking-change-pipeline
  (terminal sink — no outbound delegations)
  IN  ← hot-path-optimizer
  IN  ← abstraction-designer
  IN  ← api-currency-verifier
  IN  ← feature-flag-lifecycle

expression-translation-safety
  OUT → compiled-query-stability
  IN  ← provider-convergence
  IN  ← api-currency-verifier

provider-convergence
  OUT → expression-translation-safety
  OUT → api-currency-verifier
  IN  ← api-currency-verifier (INFORM)
  IN  ← abstraction-designer

query-shape-validator
  OUT → compiled-query-stability

cache-correctness
  (self-contained — no delegations)

compiled-query-stability
  OUT → hot-path-optimizer
  OUT → api-currency-verifier
  IN  ← expression-translation-safety
  IN  ← query-shape-validator
  IN  ← api-currency-verifier

event-contract-stability
  OUT → failure-mode-validator
  IN  ← failure-mode-validator

failure-mode-validator
  OUT → event-contract-stability
  IN  ← event-contract-stability

observability-standards
  (self-contained — no delegations)

api-design-standards
  (self-contained — no delegations)
  IN  ← agent-experience-designer

agent-experience-designer
  OUT → api-design-standards

system-simplifier
  OUT → abstraction-designer
  OUT → hot-path-optimizer
  OUT → api-currency-verifier
  IN  ← over-engineering-guard (near-miss)
  IN  ← cognitive-load-budget

abstraction-designer
  OUT → provider-convergence
  OUT → breaking-change-pipeline

hot-path-optimizer
  OUT → breaking-change-pipeline
  IN  ← test-contract-enforcer
  IN  ← compiled-query-stability
  IN  ← system-simplifier

api-currency-verifier
  OUT → abstraction-leakage-detector
  OUT → expression-translation-safety
  OUT → compiled-query-stability
  OUT → breaking-change-pipeline
  OUT → feature-flag-lifecycle
  INFORM → concurrency-safety
  INFORM → provider-convergence
  IN  ← provider-convergence
  IN  ← compiled-query-stability
  IN  ← system-simplifier
  IN  ← hot-path-optimizer (verify optimization patterns)
  IN  ← abstraction-leakage-detector

feature-flag-lifecycle
  OUT → breaking-change-pipeline
```
