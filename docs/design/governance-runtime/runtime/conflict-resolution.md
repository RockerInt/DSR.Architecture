# Conflict Resolution (Advisory)

> **Status:** This document restates and operationalizes the conflict
> resolution protocol from `CLAUDE.md` Section J. The constitution is
> authoritative; this file provides worked examples and guard-rails.

---

## 1. Core Rule

**`governance/*` always wins.** No runtime, memory, telemetry, or
lower-tier skill may override a `governance/*` `REJECT`.

**`evolution/*` never overrides enforcement.** Rollout and deprecation
concerns are advisory and cannot neutralize blocking findings.

---

## 2. Resolution Order

Applied in order until one step yields a decision:

1. **Constitution (`CLAUDE.md` §A–§D).** Any rule here is final.
2. **Priority chain (`CLAUDE.md` §D).**
   `Correctness > Compatibility > Consistency > Performance > AI Usability > Ergonomics`.
3. **Veto hierarchy (`CLAUDE.md` §J).**
   `governance/*` → absolute.
   `api-contract/*`, `persistence/*`, `testing/*` (test code only) → conditional.
   `architecture/*` → counter-proposal only.
   `evolution/*`, `observability/*`, `ai-usability/*` → advisory.
4. **Single-decision mandate.** Pick one outcome. A fallback may be
   offered only when ambiguity is truly irreducible.
5. **Conflict logging.** Record the conflicting skills, the winning
   rule (with section reference), and the priority-chain justification.

---

## 3. Worked Examples

### 3.1 Governance vs Architecture

- `governance/abstraction-leakage-detector` → `REJECT`: the change adds
  a `MongoDB.Bson` type to an abstraction package.
- `architecture/system-simplifier` → `PROPOSE`: collapse two related
  types into one to reduce surface.

**Resolution.** `REJECT` wins by Cardinal Rule 2 (Section C). The
`PROPOSE` is preserved as an advisory note for a future, compliant
simplification. The architecture suggestion cannot unlock the change.

### 3.2 API Contract vs Evolution

- `api-contract/public-surface-diff` → `REQUIRE`: bump major version;
  add `DEPRECATIONS.md` entry.
- `evolution/feature-flag-lifecycle` → `PROPOSE`: gate the new API
  behind a flag for two minor versions.

**Resolution.** `REQUIRE` is load-bearing (Cardinal Rule 5, §E.3).
`PROPOSE` is advisory. Change proceeds only after the `REQUIRE` is
satisfied; the flag proposal is either accepted on its own merit or
deferred.

### 3.3 Persistence Divergence

- `persistence/provider-convergence` → `REJECT`: a new method lands on
  `IReadRepository` with EF-only implementation.
- `ai-usability/api-design-standards` → `PROPOSE`: rename the method.

**Resolution.** `REJECT` wins (Cardinal Rule 4, §C). The naming
proposal is recorded but cannot proceed until parity is restored or
the method is moved off the abstraction.

### 3.4 Testing vs Production

- `testing/persistence` → `REJECT`: an integration test uses
  `InMemoryDatabase`.
- `governance/test-contract-enforcer` → `REQUIRE`: Testcontainers
  mandate applied.

**Resolution.** Both point the same direction. Aggregated outcome is
`REJECT` with a single consolidated condition: switch to
Testcontainers. `testing/*` has conditional veto over *test code only*;
it cannot block production changes.

### 3.5 Memory vs Skill

- `governance/dependency-direction-enforcer` → `REJECT`: fresh
  violation detected.
- Memory: the same pattern was `accepted` last month.

**Resolution.** `REJECT` wins. Memory is advisory and cannot neutralize
a governance decision. The memory entry may be surfaced as context
("previously accepted — revisit rationale") but does not change the
outcome. If the prior acceptance remains valid, the operator must
re-approve explicitly.

---

## 4. Anti-Patterns (Forbidden Resolutions)

The runtime must **never**:

1. Merge two skills' differing decisions into a compromise middle
   decision.
2. Suppress a `REJECT` because another skill issued `PROPOSE`.
3. Let `evolution/*` or `observability/*` neutralize a blocking finding.
4. Let memory auto-dismiss a governance finding.
5. Let a score threshold silence a `REQUIRE`.
6. Return "no conflict" when two skills differ on the same target —
   always log the conflict even when the priority chain cleanly
   selects a winner.

---

## 5. Ambiguity Protocol

When the priority chain does **not** yield a clean winner:

1. Prefer the more conservative outcome
   (`REJECT > REQUIRE > PROPOSE > INFORM`).
2. Record both candidates with a clear "primary vs fallback"
   annotation.
3. Request human adjudication via the standard `CLAUDE.md` §I
   uncertainty protocol.
4. Never silently pick one and drop the other.
