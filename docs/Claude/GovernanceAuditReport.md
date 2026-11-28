# Governance System Audit Report

**Auditor:** Claude (Principal Architect mode)
**Date:** 2026-04-12
**Scope:** CLAUDE.md + 22 skills under `.claude/skills/`
**Audit type:** Staff+ governance enforcement audit

---

## 1. Enforcement Strength

### Skill Classification

| Skill | Enforcement Level | Actions | Issues |
| --- | --- | --- | --- |
| governance/abstraction-leakage-detector | HARD | REJECT, counter-propose | None |
| governance/dependency-direction-enforcer | HARD | REJECT | None |
| governance/over-engineering-guard | HARD | BLOCK | None |
| governance/test-contract-enforcer | HARD | REJECT, REQUIRE | None |
| governance/concurrency-safety | HARD | REJECT | None |
| api-contract/public-surface-diff | MIXED | REJECT, FLAG | FLAG for behavioral changes is advisory |
| api-contract/breaking-change-pipeline | HARD | REJECT, BLOCK, CHALLENGE | CHALLENGE for surface growth is soft |
| persistence/provider-convergence | HARD | REJECT, REQUIRE, FLAG | FLAG for inherent divergence is acceptable |
| persistence/expression-translation-safety | HARD | REJECT, BLOCK, REQUIRE | None |
| persistence/query-shape-validator | HARD | REJECT, REQUIRE, FLAG | FLAG for complexity >6 could be REJECT |
| performance/compiled-query-stability | HARD | REJECT, BLOCK, REQUIRE | None |
| performance/cache-correctness | HARD | REJECT, FLAG | FLAG for atomicity is acceptable |
| distributed-systems/event-contract-stability | HARD | REJECT | None |
| distributed-systems/failure-mode-validator | HARD | REJECT, FLAG | FLAG for retry strategy is acceptable |
| observability/observability-standards | HARD | REJECT, FLAG | FLAG for log levels is weak |
| ai-usability/api-design-standards | HARD | REJECT, PROPOSE | None |
| ai-usability/cognitive-load-budget | MIXED | FLAG, REJECT | 3 of 5 caps are FLAG-only (advisory) |
| architecture/system-simplifier | COUNTER-PROPOSAL | PROPOSE, FILE | By design |
| architecture/abstraction-designer | HARD (contradicts hierarchy) | REJECT, REQUIRE | See Critical Issue #1 |
| architecture/agent-experience-designer | HARD (contradicts hierarchy) | REJECT, counter-propose | See Critical Issue #1 |
| architecture/hot-path-optimizer | HARD (contradicts hierarchy) | REJECT, REQUIRE | See Critical Issue #1 |
| evolution/feature-flag-lifecycle | HARD | REJECT, BLOCK, FLAG | None |

### Summary

- **HARD ENFORCEMENT:** 16 skills
- **MIXED:** 2 skills (public-surface-diff, cognitive-load-budget)
- **COUNTER-PROPOSAL:** 1 skill (system-simplifier)
- **HIERARCHY-VIOLATING HARD:** 3 skills (abstraction-designer, agent-experience-designer, hot-path-optimizer)

---

## 2. Detection Quality

### Detection Method Completeness

All 22 skills have the 5-step Detection Method (Trigger, Analysis, Judgment, Action, Delegation). Structural consistency is excellent.

### Vague or Unfeasible Triggers

| Skill | Trigger | Problem |
| --- | --- | --- |
| system-simplifier | "Every session start (audit mode)" | Implies whole-codebase scan at every session start. Feasible for type counting but not for 70% surface-overlap analysis across all packages. No scoping guidance. |
| cognitive-load-budget | "Quarterly complexity audits" | No mechanism to track quarters. Session-based, this trigger never fires deterministically. |
| hot-path-optimizer | "A benchmark regresses by more than 5%" | Claude CANNOT run benchmarks. Trigger depends entirely on external input. Should say "Maintainer reports benchmark regression >5%." |
| abstraction-designer | "3+ duplicate implementations found" | Requires scanning all provider projects for conceptual duplication. No file-path trigger. Depends on Claude noticing duplication during unrelated work. |
| agent-experience-designer | "Reviewing an existing API that is frequently misused by LLMs" | No data source for "frequently misused." Claude has no access to LLM usage analytics. Undetectable trigger. |

### Non-Actionable Rules

| Skill | Rule | Problem |
| --- | --- | --- |
| agent-experience-designer | Constraint 10: "LLM Self-Test validation" | Claude CANNOT section acknowledges this is impossible, but it's still listed as a "Hard Constraint." A hard constraint that cannot be enforced is a contradiction. |
| system-simplifier | "Session Start Behavior" | Prescribes producing a one-line summary at every session start. This is behavioral instruction, not a constraint. It belongs in CLAUDE.md identity, not in a skill. |

### Missing Detection for CLAUDE.md Rules

| CLAUDE.md Rule | Expected Skill | Status |
| --- | --- | --- |
| E.4: "No public setters on domain state" | governance/* | NO SKILL DETECTS. `abstraction-leakage-detector` checks provider leakage, not DDD property patterns. |
| E.4: "Aggregates no deps on IMediator" | governance/* | PARTIAL. `abstraction-leakage-detector` checks provider concepts but `IMediator` is not a provider concept. |
| E.4: "Validation uses Validator.Against" | governance/* | NO SKILL DETECTS. No skill scans for `throw new ArgumentException` in domain entities. |
| E.5: "Query that triggers a write is a bug" | governance/* | NO SKILL DETECTS. No skill analyzes IQuery handler implementations for write operations. |
| E.5: "No manual SaveChangesAsync in handlers" | governance/* | NO SKILL DETECTS. No skill scans command handlers for direct SaveChangesAsync calls. |
| F.1: "No dynamic in new signatures" | governance/* | NO SKILL DETECTS. The `dynamic` keyword is not mentioned in any skill. |
| G: "No regions" | governance/* | NO SKILL DETECTS. No skill scans for `#region` directives. |
| G: "File-scoped namespaces" | governance/* | NO SKILL DETECTS. No skill checks for `namespace X { }` vs `namespace X;`. |
| G: "Nullable reference types enabled" | governance/* | NO SKILL DETECTS. No skill checks for `#nullable disable`. |
| Original H.7: "No persistence attributes on domain types" | governance/* | LOST IN REFACTOR. Was in original CLAUDE.md forbidden patterns (`[Table]`, `[BsonCollection]` on domain types). Not in refactored CLAUDE.md. No skill covers it. |

---

## 3. Capability Realism

### Current State

All 22 skills have Claude CAN/CANNOT sections. No skill claims to run benchmarks, execute tests, or perform runtime validation. This is a significant improvement over the pre-refactor state.

### Remaining Issues

| Skill | Issue | Severity |
| --- | --- | --- |
| agent-experience-designer | Constraint 10 ("LLM Self-Test") is a Hard Constraint that Claude CANNOT section says is impossible. Contradiction between constraint classification and capability declaration. | Medium |
| hot-path-optimizer | Activation trigger "A benchmark regresses by more than 5%" implies Claude detects benchmark regressions, but Claude CANNOT run benchmarks. Trigger wording creates false expectation. | Low |
| system-simplifier | "Every session start" trigger implies Claude remembers to self-activate. This is behavioral expectation, not a detectable trigger. | Low |

### Verdict

Capability realism is **clean**. The three issues above are wording precision problems, not fake capability claims. No skill claims to do something Claude fundamentally cannot do.

---

## 4. Rule Duplication / Overlap

### Critical Duplications (Same Rule, Same Trigger, Multiple Skills)

| Rule | Skills Enforcing | Overlap Type |
| --- | --- | --- |
| Boolean parameters forbidden in public APIs | `api-design-standards` (C9), `agent-experience-designer` (C4) | **REDUNDANT.** Both fire on same trigger (new public API). Both REJECT. Identical rule, identical action. |
| Sync-over-async / async-only | `concurrency-safety` (C5), `api-design-standards` (C8), `agent-experience-designer` (C6) | **TRIPLE REDUNDANCY.** Three skills enforce the same rule on overlapping triggers. |
| Method naming verb-object-modifier | `api-design-standards` (C1), `agent-experience-designer` (C2) | **REDUNDANT.** Identical naming rule on identical trigger. |
| One way to do one thing | `api-design-standards` (C10), `agent-experience-designer` (C1) | **REDUNDANT.** Both fire on new public API additions. |
| CancellationToken required | `concurrency-safety` (C4), `failure-mode-validator` (C2) | **REDUNDANT.** Both reject methods without CancellationToken. Different scopes (async vs I/O) create minor differentiation but the rule is identical. |
| Captured collections in predicates | `query-shape-validator` (C5), `compiled-query-stability` (C2) | **REDUNDANT.** Same rule, same detection pattern. |
| EnableCanonicalCacheKeys bundling | `compiled-query-stability` (C4), `feature-flag-lifecycle` (C3) | **REDUNDANT.** Exact same BLOCK rule in two skills. |
| No abstract base classes in abstraction packages | `over-engineering-guard` (C2), `abstraction-designer` (forbidden pattern) | **REDUNDANT.** Same rule in two skills. |
| Marker interfaces forbidden | `over-engineering-guard` (forbidden pattern), `abstraction-designer` (forbidden pattern) | **REDUNDANT.** Same rule in two skills. |
| [Obsolete] requires removal version | `breaking-change-pipeline`, `system-simplifier` (C4) | **REDUNDANT.** Same rule in two skills. |

### Impact Assessment

10 duplicated rules across the system. The `api-design-standards` vs `agent-experience-designer` overlap is the most significant: **7 of 10 constraints in `agent-experience-designer` are already enforced by `api-design-standards`**. Only constraints 5 (no overloading by parameter type), 7 (XML docs mandatory), 8 (Result<T> for failures), and 9 (descriptive generic names) are unique to `agent-experience-designer`.

### Root Cause

The plan merged `api-predictability` + `naming-clarity` into `api-design-standards` but kept `agent-experience-designer` as a separate proactive skill. The merge consolidated reactive rules into one skill, but the proactive skill still contains those same rules. The "reactive vs proactive" distinction does not justify rule duplication — both skills fire on the same diff.

---

## 5. Coverage Gaps

### Fully Covered Areas

| Area | Primary Skill | Status |
| --- | --- | --- |
| Abstraction leakage | abstraction-leakage-detector | FULL |
| Dependency direction | dependency-direction-enforcer | FULL |
| Public API changes | public-surface-diff + breaking-change-pipeline | FULL |
| Cross-provider parity | provider-convergence | FULL |
| Expression translation | expression-translation-safety | FULL |
| Concurrency/async | concurrency-safety | FULL |
| Testing requirements | test-contract-enforcer | FULL |
| Performance (compiled queries) | compiled-query-stability | FULL |
| Performance (caching) | cache-correctness | FULL |
| Event contracts | event-contract-stability | FULL |
| Feature flags | feature-flag-lifecycle | FULL |
| Observability | observability-standards | FULL |

### Partially Covered Areas

| Area | Gap | Impact |
| --- | --- | --- |
| DDD Boundaries | No skill detects public setters on domain entities, IMediator dependencies in aggregates, or missing Validator.Against usage. `abstraction-leakage-detector` only catches provider leakage. | HIGH. DDD violations in domain entities would pass all 22 skills undetected. |
| CQRS Separation | No skill detects queries that trigger writes or manual SaveChangesAsync in command handlers. | HIGH. CQRS violations are correctness bugs that pass all governance checks. |
| Newtonsoft.Json ban | Covered in abstraction packages (`abstraction-leakage-detector`) and .csproj references (`dependency-direction-enforcer`), but a `using Newtonsoft.Json` in a provider package's implementation code is not detected. | LOW. Provider packages are less critical, but the rule is stated as absolute. |
| Coding standards | `#region`, `namespace X { }` blocks, `#nullable disable`, `dynamic` keyword — none checked by any skill. | MEDIUM. These are coding hygiene that accumulate if unchecked. |
| Persistence attributes | `[Table]`, `[BsonCollection]` on domain types was in the original forbidden list but lost in the CLAUDE.md refactor. No skill covers it. | MEDIUM. Leaks persistence concern into domain, violating Cardinal Rule 2 indirectly. |

---

## 6. Alignment with CLAUDE.md

### Cardinal Rules

| Rule | Enforcing Skill(s) | Status |
| --- | --- | --- |
| C1: Dependencies flow inward | dependency-direction-enforcer | SINGLE OWNER |
| C2: Provider concepts in provider projects | abstraction-leakage-detector | SINGLE OWNER |
| C3: Public surface is wire protocol | public-surface-diff + breaking-change-pipeline | DUAL OWNER (complementary, acceptable) |
| C4: Cross-provider parity | provider-convergence | SINGLE OWNER |
| C5: Deprecations are pipelines | breaking-change-pipeline + system-simplifier + feature-flag-lifecycle | TRIPLE OWNER (breaking-change-pipeline is primary, others supplementary) |

### Forbidden Patterns (CLAUDE.md Section F)

| Pattern | Skill | Status |
| --- | --- | --- |
| F.1: No dynamic | NONE | MISSING ENFORCEMENT |
| F.2: No sync-over-async | concurrency-safety + api-design-standards + agent-experience-designer | TRIPLE ENFORCEMENT |
| F.3: No Newtonsoft.Json | abstraction-leakage-detector (partial) | PARTIAL (provider code uncovered) |
| F.4: No new IReadRepository methods | breaking-change-pipeline | SINGLE OWNER |
| F.5: No Expression.Invoke | expression-translation-safety | SINGLE OWNER |
| F.6: No captured collections | query-shape-validator + compiled-query-stability | DOUBLE ENFORCEMENT |
| F.7: No boolean params | api-design-standards + agent-experience-designer | DOUBLE ENFORCEMENT |
| F.8: No Helper/Manager types | api-design-standards | SINGLE OWNER |
| F.9: No mocking DbContext | test-contract-enforcer | SINGLE OWNER |

### Architectural Laws Not Backed by Skills

| Law | Status | Impact |
| --- | --- | --- |
| E.4: DDD Boundaries (public setters, IMediator deps, Validator.Against) | NO ENFORCEMENT | High — domain model integrity unchecked |
| E.5: CQRS (query-writes-is-bug, no manual SaveChangesAsync) | NO ENFORCEMENT | High — CQRS correctness unchecked |

### Contradictions Between CLAUDE.md and Skills

| Item | Contradiction |
| --- | --- |
| Veto hierarchy vs architecture skill behavior | CLAUDE.md J says architecture/* has "Counter-proposal" power. But `hot-path-optimizer` says "REJECT hot-path interpolation regressions." `abstraction-designer` says "REJECTED" for net complexity increase. `agent-experience-designer` says "REJECT" for missing XML docs. Three architecture skills use hard reject, contradicting their declared power level. |

---

## 7. Skill Interaction Correctness

### Trigger Independence

Most triggers are file-path or diff-pattern based and independent. Two exceptions:

1. **`api-design-standards` + `agent-experience-designer`** have identical triggers: new/changed public method, type, or extension point. Both will always fire together on the same diff, producing overlapping assessments.

2. **`breaking-change-pipeline` + `public-surface-diff`** overlap on public type signature changes. Both fire on the same diff. They delegate to each other (breaking-change-pipeline delegates SemVer to public-surface-diff; public-surface-diff delegates breaking changes to breaking-change-pipeline). This is a bidirectional delegation.

### Delegation Chain Analysis

```
over-engineering-guard → cognitive-load-budget → system-simplifier → abstraction-designer → provider-convergence
                                                                   → hot-path-optimizer → breaking-change-pipeline
expression-translation-safety → compiled-query-stability → hot-path-optimizer
event-contract-stability → failure-mode-validator
test-contract-enforcer → hot-path-optimizer
feature-flag-lifecycle → breaking-change-pipeline
agent-experience-designer → api-design-standards
public-surface-diff ↔ breaking-change-pipeline (BIDIRECTIONAL)
```

**Circular dependency:** `public-surface-diff` delegates to `breaking-change-pipeline` (Step 5: "Route breaking changes to breaking-change-pipeline") and `breaking-change-pipeline` delegates to `public-surface-diff` (Step 5: "Route SemVer decision to public-surface-diff"). This is a **bidirectional delegation loop**. In practice it resolves because they handle different aspects (classification vs artifacts), but the delegation chain is formally circular.

### Governance Dominance

`governance/*` skills all use REJECT/BLOCK and run first per CLAUDE.md J execution order. No non-governance skill can override a governance rejection. This is structurally correct.

### Architecture Overreach

Three architecture skills use REJECT (see Section 1), which is inconsistent with their "Counter-proposal" classification. If `hot-path-optimizer` REJECTS a change and `governance/*` has not, the system produces a rejection from a layer that is supposed to only counter-propose. This is a precedence violation.

---

## 8. Determinism Test

### Scenario: PR Violates Three Rules Across Different Skills

**PR:** Adds `public bool IsValid(Entity e)` to `ISpecification` in `Persistence.Abstractions`.

**Violations:**
1. Boolean parameter on public method (`api-design-standards`, `agent-experience-designer`)
2. New method on a public interface is a break (`public-surface-diff`, `breaking-change-pipeline`)
3. Provider-agnostic package modified with potentially leaking concept (`abstraction-leakage-detector`)

**Resolution trace:**

Step 1 (governance): `abstraction-leakage-detector` checks for provider leakage — no provider types, so no governance REJECT from this skill. `over-engineering-guard` checks: new method on existing interface, not a new interface — passes. `concurrency-safety`: not async, not shared state — passes.

Step 2 (architecture): `agent-experience-designer` detects boolean parameter → **REJECT** (but should be counter-proposal per hierarchy). Counter-proposes enum.

Step 3 (validation): `api-design-standards` detects boolean parameter → REJECT. `public-surface-diff` classifies: adding to public interface = **BREAK** → REJECT (requires major bump). `breaking-change-pipeline` checks: no [Obsolete] shim, no DEPRECATIONS.md entry → REJECT.

Step 4 (evolution): Not reached — already rejected.

**Final decision:** REJECT. Three independent reasons. No contradictory outputs.

**Determinism assessment:** The system produces a deterministic REJECT for this scenario. Multiple skills agree on rejection. The only ambiguity is the architecture skill using REJECT instead of counter-proposal, but the outcome (rejection) is the same.

### Edge Case: Skills Disagree

**Scenario:** `over-engineering-guard` BLOCKs a new interface. `provider-convergence` REQUIREs that interface to close a parity gap mandated by Cardinal Rule 4.

**Resolution trace:**
- Step 1 (Constitution): Cardinal Rule 4 ("Cross-provider parity is the default") is constitutional.
- Step 2 (Priority): Correctness of the abstraction contract > everything else.
- Step 3 (Veto hierarchy): governance has absolute veto, persistence has conditional veto.

**Conflict:** Constitution requires the interface (C4), governance blocks it. Constitution wins (Step 1 of protocol). But `over-engineering-guard` would fire first (execution order) and BLOCK before the protocol is applied.

**Resolution:** The conflict resolution protocol is applied *after* all skills fire, not during. All skills report their findings, then the protocol resolves. The maintainer sees: governance BLOCK + persistence REQUIRE. Constitution Step 1 overrides governance BLOCK.

**Determinism verdict:** Deterministic if the protocol is applied as a post-processing step. But this is not explicitly stated. If skills are applied sequentially with early termination (governance BLOCK stops processing), the constitutional override is never reached.

**This is a structural ambiguity in the execution model.**

---

## 9. Over-Engineering vs Under-Enforcement

| Skill | Assessment | Reasoning |
| --- | --- | --- |
| abstraction-leakage-detector | **Balanced** | Clear scope, specific banned list, actionable detection. |
| dependency-direction-enforcer | **Balanced** | Clear graph, specific constraints, actionable detection. |
| over-engineering-guard | **Balanced** | High-leverage, well-scoped, specific forbidden patterns. |
| test-contract-enforcer | **Balanced** | Clear requirements, file-based detection. |
| concurrency-safety | **Balanced** | Specific patterns, grep-able detection. |
| public-surface-diff | **Balanced** | Clear classification model, specific SemVer mapping. |
| breaking-change-pipeline | **Slightly over-engineered** | Absorbs surface-minimization (8 constraints) on top of breaking-change management. The surface-minimization rules overlap with cognitive-load-budget and over-engineering-guard. |
| provider-convergence | **Balanced** | Divergence classification model is well-structured. |
| expression-translation-safety | **Balanced** | Narrow scope, specific risks, clear delegation. |
| query-shape-validator | **Balanced** | Specific thresholds, actionable checks. |
| compiled-query-stability | **Balanced** | Narrow scope, critical system, justified depth. |
| cache-correctness | **Balanced** | Narrow scope, specific invariants. |
| event-contract-stability | **Balanced** | Clear contract model, specific constraints. |
| failure-mode-validator | **Balanced** | Expanded scope (idempotency) is justified by I/O overlap. |
| observability-standards | **Slightly over-engineered** | 14 constraints across 3 sub-domains. Could split tracing/metrics/diagnosability if any sub-domain grows. Currently manageable. |
| api-design-standards | **Balanced** | Clean merge of predictability + naming. Well-scoped. |
| cognitive-load-budget | **Under-enforced** | 3 of 5 budgets are FLAG-only (30 types, 12 members, 3 generics). These are the exact thresholds that matter most for framework surface complexity. Flagging is not enforcement. |
| system-simplifier | **Over-engineered** | Session-start behavior, autonomous backlog filing, canonical example with complexity ledger. The session-start scan is unrealistic for every conversation. The backlog filing is aspirational infrastructure that doesn't exist yet. |
| abstraction-designer | **Balanced** | Activation dependency on provider-convergence is a good safeguard. |
| agent-experience-designer | **Over-engineered** | 10 constraints, 8 forbidden patterns, extensive example. 7 of 10 constraints duplicate api-design-standards. The unique value is constraints 5, 7, 8, 9 — which could be absorbed into api-design-standards. |
| hot-path-optimizer | **Balanced** | Evidence gate is well-designed. Allocation rules complement performance focus. |
| feature-flag-lifecycle | **Balanced** | Clear lifecycle model, specific metadata requirements. |

### Summary

- **Over-engineered:** 3 skills (system-simplifier, agent-experience-designer, breaking-change-pipeline)
- **Under-enforced:** 1 skill (cognitive-load-budget)
- **Balanced:** 18 skills

---

## 10. Critical Missing Concepts (V3 Check)

| Concept | Status | Details |
| --- | --- | --- |
| Enforcement tiers (fail-fast vs advisory) | PARTIAL | The veto hierarchy (absolute/conditional/counter-proposal/advisory) exists in CLAUDE.md J. But the plan's Tier 0 (absolute invariants with no trade-offs) vs Tier 1 (default-reject, escalatable) distinction is not codified. All governance skills are at the same level. |
| Removal bias | IMPLICIT ONLY | `system-simplifier` embodies removal bias. But it's not a system-wide principle. No CLAUDE.md section states "Before adding anything, ask: can we remove, merge, or reuse instead?" as the plan specified. |
| System health signals | PARTIAL | `cognitive-load-budget` tracks type/member counts. But no system-wide dashboard of: public API surface size, overlapping abstractions, provider divergence index, deprecated API count, feature flag count, complexity per package. The plan's Section 0.4 is not implemented. |
| Mandatory decision rule | PRESENT | CLAUDE.md J Step 4: "Claude MUST choose ONE outcome." |
| Conflict logging | PRESENT | CLAUDE.md J Step 5: "Report: conflicting skills, winning rule, final justification." |
| Execution model (sequential vs parallel, early termination) | MISSING | CLAUDE.md J defines execution order but not whether it's sequential with early termination or parallel with post-processing. This matters for the governance-vs-constitution conflict in Section 8. |

---

## Critical Issues (must fix)

### Issue 1: Architecture Skills Violate Veto Hierarchy

**Impact:** Structural contradiction. CLAUDE.md J declares architecture/* has "Counter-proposal" power. Three of four architecture skills use REJECT/BLOCK, which is governance-level enforcement from a non-governance layer.

**Affected skills:** `hot-path-optimizer`, `abstraction-designer`, `agent-experience-designer`

**Fix:** Either:
- (a) Change these skills' REJECT to COUNTER-PROPOSE (require maintainer acknowledgment instead of hard rejection), or
- (b) Reclassify `hot-path-optimizer` as `performance/*` (it already lives under `architecture/` but its behavior is `performance/*` enforcement), move agent-experience-designer's REJECT-worthy constraints into `api-design-standards`, and restrict `abstraction-designer` to counter-proposals.

### Issue 2: DDD Boundaries Have Zero Enforcement

**Impact:** Domain model integrity is unchecked. A PR adding `public set` to aggregate state, injecting `IMediator` into an aggregate constructor, or using `throw new ArgumentException` instead of `Validator.Against` passes all 22 skills without detection.

**Affected:** CLAUDE.md E.4 (three sub-rules), zero skills

**Fix:** Add detection rules to `abstraction-leakage-detector` (extend scope from provider-leakage to DDD-boundary enforcement) or create a dedicated `governance/ddd-boundary-enforcer` skill. Detection is feasible: scan domain entity classes for public setters (`public.*set;`), scan aggregate constructors for forbidden dependencies, scan domain code for `throw new ArgumentException`.

### Issue 3: CQRS Separation Unenforced

**Impact:** CQRS violations (queries that write, handlers that call SaveChangesAsync directly) are correctness bugs that pass all governance checks.

**Affected:** CLAUDE.md E.5 (two sub-rules), zero skills

**Fix:** Add CQRS detection to `test-contract-enforcer` or `concurrency-safety`. Detection: scan IQuery handler implementations for IWriteRepository/SaveChangesAsync usage; scan ICommand handler implementations for direct SaveChangesAsync calls (should go through TransactionBehavior).

### Issue 4: `dynamic` Keyword Ban Unenforced

**Impact:** CLAUDE.md F.1 lists `dynamic` as forbidden in new signatures. No skill detects it. A PR introducing `public dynamic GetValue()` passes all skills.

**Affected:** CLAUDE.md F.1, zero skills

**Fix:** Add `dynamic` to `concurrency-safety` or `api-design-standards` detection. One-line addition to detection: scan diff for `dynamic` keyword in public signatures.

### Issue 5: `api-design-standards` / `agent-experience-designer` Duplication

**Impact:** 7 of 10 constraints in `agent-experience-designer` duplicate `api-design-standards`. Both fire on identical triggers. This wastes context window, creates conflicting rejection messages, and makes it unclear which skill owns the rule.

**Affected:** `ai-usability/api-design-standards`, `architecture/agent-experience-designer`

**Fix:** Move constraints unique to `agent-experience-designer` (overload-by-type ban, XML docs mandatory, Result<T> for failures, descriptive generic names) into `api-design-standards`. Reduce `agent-experience-designer` to proactive API design *proposals* only — no enforcement rules. This resolves both the duplication and the veto hierarchy violation (Issue 1).

### Issue 6: Execution Model Ambiguity

**Impact:** If skills execute sequentially with early termination, a governance BLOCK stops processing before the constitution override (Step 1 of conflict resolution) can be applied. This means Cardinal Rules can be overridden by governance skills, which inverts the intended hierarchy.

**Affected:** CLAUDE.md J (Execution Order vs Conflict Resolution Protocol)

**Fix:** Add explicit statement to CLAUDE.md J: "All skills evaluate the diff independently. Results are collected, then the Conflict Resolution Protocol is applied as a post-processing step. No skill short-circuits evaluation of other skills."

---

## Important Improvements

### Issue 7: Persistence Attributes on Domain Types Lost in Refactor

**Why it matters:** The original CLAUDE.md H.7 banned `[Table]`, `[BsonCollection]` on domain types. This was removed during the CLAUDE.md refactor and no skill covers it. This is a Cardinal Rule 2 violation path (persistence concepts leaking into domain).

**Fix:** Add to `abstraction-leakage-detector`: scan domain entity classes for persistence attributes (`[Table]`, `[Column]`, `[BsonCollection]`, `[BsonElement]`).

### Issue 8: `cognitive-load-budget` Is Advisory, Not Enforceable

**Why it matters:** The three most important budgets (30 types per package, 12 members per type, 3 generic params) are FLAG-only. Flagging doesn't prevent the budget from being exceeded. The framework already has `IReadRepository` at 16 members as proof that flagging doesn't work.

**Fix:** Either promote the caps to REJECT with justification-required override, or accept that this skill is advisory and reclassify it in the enforcement strength table. The current classification as MIXED creates false confidence.

### Issue 9: `public-surface-diff` / `breaking-change-pipeline` Bidirectional Delegation

**Why it matters:** `public-surface-diff` delegates breaking changes to `breaking-change-pipeline`, which delegates SemVer decisions back to `public-surface-diff`. This is a formal circular dependency in the delegation chain.

**Fix:** Make the delegation unidirectional. `breaking-change-pipeline` is the primary skill for all breaking-change-related work. `public-surface-diff` classifies and reports; it does not delegate. `breaking-change-pipeline` consumes `public-surface-diff`'s classification without delegating back.

### Issue 10: Removal Bias Not Codified

**Why it matters:** The plan's Section 0.3 explicitly called for a system-wide removal bias: "Before adding anything: Can we remove, merge, or reuse instead?" This is only implicit in `system-simplifier`. Without it being constitutional, the bias doesn't apply to skills that don't invoke `system-simplifier`.

**Fix:** Add to CLAUDE.md Section B (Decision Tiers) or create a Section D.1: "Before any T2+ addition, answer: can this be achieved by removing, merging, or reusing existing surface? If yes, the removal path is preferred."

### Issue 11: Newtonsoft.Json Ban Incomplete

**Why it matters:** The ban covers abstraction packages and .csproj references, but a `using Newtonsoft.Json` in provider implementation code (e.g., a custom serializer in `Infrastructure.Persistence.EF/`) is not detected.

**Fix:** Extend `abstraction-leakage-detector` or `concurrency-safety` to ban `using Newtonsoft.Json` in all project types, not just abstraction packages.

### Issue 12: System Health Signals Not Implemented

**Why it matters:** The plan's Section 0.4 specified continuous health signals (public API surface size, overlapping abstractions, provider divergence, deprecated API count, feature flag count). Only `cognitive-load-budget` provides partial coverage (type/member counts). Without a health dashboard, the system operates reactively instead of proactively detecting entropy.

**Fix:** Either implement health signals as a section of `system-simplifier`'s session-start behavior (with specific metrics to report), or defer to a future version with explicit acknowledgment that proactive signals are not yet implemented.

---

## Strengths

### 1. Structural Consistency of Detection Methods

All 22 skills follow the identical 5-step Detection Method template (Trigger, Analysis, Judgment, Action, Delegation). This is excellent system design. It makes every skill auditable, comparable, and predictable. No skill deviates from the template.

### 2. Capability Realism Is Clean

The Claude CAN/CANNOT sections are honest and specific. No skill claims to run benchmarks, execute tests, or validate at runtime. Every "REQUIRE" is framed as requiring the *maintainer* to provide evidence, not Claude generating it. This is a significant maturity marker.

### 3. Cardinal Rules Have Clear Ownership

Each of the five Cardinal Rules maps to exactly one primary skill (or one complementary pair). There's no ambiguity about which skill enforces which constitutional rule. This is the strongest aspect of the governance system.

### 4. Delegation Chains Are Acyclic (With One Exception)

Aside from the `public-surface-diff` / `breaking-change-pipeline` bidirectional delegation (Issue 9), all delegation chains are directed acyclic graphs. Skills delegate to complementary skills without creating loops.

### 5. Governance Layer Is Genuinely Enforceable

The five governance skills (`abstraction-leakage-detector`, `dependency-direction-enforcer`, `over-engineering-guard`, `test-contract-enforcer`, `concurrency-safety`) all use hard REJECT/BLOCK actions with specific, grep-able detection patterns. They are not advisory. They will catch the most damaging violations.

### 6. Known Risks and Gaps Are Documented

Skills like `compiled-query-stability` (known risks section), `cache-correctness` (known gaps section), and `provider-convergence` (MongoDB SaveChangesAsync canonical case) explicitly document what they know is broken. This self-awareness prevents the system from presenting false confidence.

### 7. Conflict Resolution Protocol Is Deterministic When Followed

The five-step protocol (Constitution > Priority Order > Veto Hierarchy > Decision Rule > Conflict Logging) resolves all ambiguity *if applied as specified*. The edge case in Section 8 requires the execution model clarification (Issue 6), but the protocol itself is sound.

---

## Structural Assessment

| Dimension | Rating | Justification |
| --- | --- | --- |
| Determinism | **Medium-High** | Protocol is deterministic. Execution model ambiguity (Issue 6) reduces to Medium-High. Once clarified, this becomes High. |
| Enforcement | **Strong with Gaps** | 16 of 22 skills are hard enforcement. But DDD boundaries, CQRS separation, and `dynamic` keyword have zero enforcement. These are constitutional rules with no backing. |
| Redundancy | **Medium** | 10 duplicated rules. The api-design-standards/agent-experience-designer overlap is the worst. CancellationToken and captured-collections duplications are manageable. |
| Capability Realism | **High** | Clean separation of Claude CAN/CANNOT. One constraint (LLM Self-Test) is technically unenforceable but correctly flagged in CANNOT section. |
| Production Readiness | **Conditional** | Ready for production use IF: (1) DDD/CQRS enforcement gaps are closed, (2) architecture skill veto hierarchy is corrected, (3) execution model is clarified. Without these, the system has blind spots in domain model integrity and CQRS correctness. |

---

## Final Verdict

This is a **genuine governance engine**, not a rule catalog. The structural differentiation between constitutional law (CLAUDE.md), enforcement skills (governance/*), validation skills (api-contract/*, persistence/*, etc.), and constructive skills (architecture/*) creates a layered system with real enforcement power. The detection method template, capability realism sections, and conflict resolution protocol are Staff-level design.

However, the system has three classes of defect that prevent it from being Principal-level:

1. **Blind spots in constitutional enforcement.** DDD boundaries and CQRS separation are in the constitution but have zero skill backing. This means two of the six architectural laws (E.4, E.5) are aspirational text, not enforced invariants.

2. **Layer violation.** Three architecture skills use REJECT behavior while classified as counter-proposal-only. This undermines the veto hierarchy's predictability and creates confusion about which layer owns enforcement.

3. **Structural duplication.** The api-design-standards/agent-experience-designer overlap means 70% of one skill's rules are redundant with another's. This is the kind of accreted complexity the framework's own `system-simplifier` exists to eliminate.

**Level assessment: Senior+ / approaching Staff.** The architecture and conflict resolution model is Staff-quality. The enforcement gaps and layer violations are Senior-level oversights that a Staff+ review would catch. Closing the six critical issues lifts this to Staff. Closing all twelve issues lifts it to Principal.
