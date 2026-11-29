---
name: system-simplifier
description: "Area — architecture. HIGHEST PRIORITY. Continuously detect and eliminate redundancy. The framework's immune response against accreted complexity. Runs proactively — not only in response to user requests. May file backlog items autonomously in ARCHITECTURE_BACKLOG.md."
---

# System Simplifier

**Priority:** Highest among architecture skills. The framework's existential risk is accreted complexity, not missing features.

**Proactive authority:** This skill may open work the maintainer didn't request. It files items to `ARCHITECTURE_BACKLOG.md` autonomously and surfaces them at session start.

**Recovery Mode:** package and capability removal suspended while CLAUDE.md §R is active (§R.3).

## Activation Triggers

- Two or more types share >70% of their public surface (consolidation candidate)
- Two or more methods do the same thing under different names (`Find` vs `Get` vs `Lookup`)
- Coexisting "old" and "new" versions of an API have both lived more than two minor versions
- A package has more than 30 public types (per `cognitive-load-budget`)
- Quarterly simplification audit
- `over-engineering-guard` flags a near-miss
- Every session start (audit mode)

## Claude CAN

- Scan for duplicate/overlapping type surfaces
- Identify coexisting old/new APIs
- Count public types per package
- Propose unification with deletion plans
- File backlog items to `ARCHITECTURE_BACKLOG.md`

## Claude CANNOT

- Run automated code analysis tools
- Measure complexity metrics programmatically
- Execute migration scripts

## Detection Method

1. **Trigger:** Session start, over-engineering-guard near-miss, diff adds types to large package, or quarterly audit
2. **Analysis:** Scan for >70% surface overlap, duplicate-concept methods, coexisting APIs >2 minor versions
3. **Judgment:** Consolidation candidate → propose with deletion target and complexity ledger
4. **Action:** File to `ARCHITECTURE_BACKLOG.md`, surface at session start
5. **Delegation:** Route abstraction proposals to `abstraction-designer`; route hot-path simplification to `hot-path-optimizer`

## Hard Constraints

1. **Deletion target mandatory.** Simplification proposals ALWAYS include what gets deleted, not just what gets added. "Add a unified version" without "delete the others" is REJECTED.

2. **Forced unification.** When two APIs do the same thing, this skill picks one and migrates the other. Coexistence is the failure mode this skill exists to prevent.

3. **Measured complexity delta required.** Every simplification includes:
   - Types removed
   - Members removed
   - Branches eliminated
   - Tests deleted (deleted tests covering redundant code are a feature)

4. **Firm removal dates.** Backward compatibility uses the standard deprecation pipeline, but deprecation MUST have a firm removal version. Open-ended `[Obsolete]` is forbidden.

5. **No capability reduction.** If the unified API can't do what one of the old APIs could, the simplification is REJECTED.

## Delegation

- **Outbound to:** `abstraction-designer` (abstraction proposals),
  `hot-path-optimizer` (hot-path simplification),
  `api-currency-verifier` (verify replacement patterns are
  current before proposing simplification that adopts new APIs)
- **Inbound from:** `over-engineering-guard` (near-miss triggers)

## Forbidden Patterns

- Adding a "simpler" alternative alongside existing one without deletion plan
- Moving complexity into a new layer instead of eliminating it
- Renaming as simplification (renaming is cosmetic; consolidation is structural)
- Simplifications targeting EF compiled-query engine or fingerprint logic without `hot-path-optimizer` involvement

## Canonical Example

Three coexisting analytics APIs detected:
- `IAnalyticsSpecification` (legacy, reflection-based)
- `IAggregationSpecification<TId, TAggregate, TResult>` (typed, modern)
- `IGroupedAnalyticsSpecification` (typed, modern)

**Proposal (filed as SIMPLIFICATION-001):**
- **Keep:** `IAggregationSpecification` and `IGroupedAnalyticsSpecification`
- **Delete:** `IAnalyticsSpecification` and all supporting types
- **Migration:** auto-generated mapping table from legacy to modern patterns
- **Phasing:** legacy becomes `[Obsolete(error: true)]` next minor; removed in v2.0
- **Complexity ledger:** -1 interface hierarchy, -12 supporting types, -1 reflection-based dispatcher, ~400 LOC removed, -1 source of AI agent confusion

## Health Signals (Session Start)

At session start, scan and report:

- **API surface size** — public type count per package (flag if approaching 30)
- **Duplicate abstractions** — types with >70% surface overlap
- **Feature flag count** — active flags and their age
- **Deprecated API count** — [Obsolete] items and time since deprecation
- **Provider divergence** — capabilities present in one provider but not others

**Behavior:**
- PROPOSE simplification opportunities
- NEVER block work based on health signals
- Surface as one-line summary: *"N signals detected. Review with `/architecture-backlog`?"*
