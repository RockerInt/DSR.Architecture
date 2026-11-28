# Global Pattern Consolidation — Concept-Level Abstraction

**Date:** 2026-04-20
**Extends:** `CandidateModelRefinement.md` (which refined
`ExecutionLog5.md §3.6`).
**Relationship:** Additive. Introduces one new record type
(`GlobalPattern`) and one foreign-key field on `PatternDefinition`.
Does not remove or rename anything.

**Scope of change:** Data-shape extension only. No change to:

- The pipeline (candidate → intent → validate → authorize → isolate
  → write).
- Any invariant in `write-safety.md` (all 139 preserved).
- Any schema under `.claude/memory/`.
- Any runtime file, skill, constitution section, or shadow-log entry.
- The `patternKey` formula or any `patternKey` value already recorded
  in `.write-log.jsonl`.

**Goal:** Prevent fragmentation of learned knowledge across scopes.
Two `PatternDefinition`s that describe the *same conceptual issue*
in different locations now roll up under a shared `GlobalPattern`,
so accept/dismiss decisions, dispositions, and narrative context
can be reused across scopes without being re-learned.

---

## 1. Motivation

`CandidateModelRefinement.md §2.1` made the `PatternDefinition`
stable across runs for a fixed `(skill, ruleId, normalizedScope)`
triple. Scope is part of identity. Consequence:

- A new file that exhibits the **same** rule in a **new** module
  produces a **different** `patternKey` and a **different**
  `PatternDefinition`.
- Maintainer context accumulated on the first scope (rationale, links
  to incidents, agreed remediation plan) does not automatically carry
  to the second scope.
- Memory fragments along the `normalizedScope` axis even when the
  *concept being learned* is a single one.

The fix is a concept-level layer **above** scope. Multiple
`PatternDefinition`s with the same conceptual identity map to one
`GlobalPattern`. Scope-level records remain the authoritative unit
for candidate production and writer input; the global layer is a
lookup table for reuse.

---

## 2. Two-layer identity

```
GlobalPattern  (concept-level, 1)
  ├── PatternDefinition  (scope-level, 1..N)
  │     ├── PatternInstance  (observation-level, 1..N)
  │     └── ...
  └── PatternDefinition  (scope-level, another scope)
        └── PatternInstance (observation-level, 1..N)
```

| Layer | Axis of identity | Stable across |
|---|---|---|
| `GlobalPattern` | concept — `ruleId` + `semanticCategory` | all scopes, all files, all evaluations |
| `PatternDefinition` | concept **+ normalizedScope** | evaluations, within one scope |
| `PatternInstance` | a single observation | one `(finding, target)` pair |

The **writer never sees `GlobalPattern`**. The writer still consumes
`Candidate` objects whose `definition.patternKey` is the sole pattern
identity on the write path. `GlobalPattern` is a read-side index
used by the detector for consolidation annotations and by the
maintainer for cross-scope reuse.

---

## 3. `GlobalPattern` record

### 3.1 Shape

| Field | Type | Required | Meaning |
|---|---|:---:|---|
| `globalPatternKey` | string `gp-<16 hex>` | yes | Deterministic: `"gp-" \|\| hex16(sha256(ruleId \|\| U+001F \|\| semanticCategory))`. |
| `globalName` | string (≤ 80 chars) | yes | Human-readable concept label. E.g. `sync-over-async-via-taskrun`. Not a key. |
| `globalDescription` | string (≤ 280 chars) | yes | Normalized, scope-independent description of the concept. |
| `ruleId` | string | yes | Canonical rule identifier shared by all child `PatternDefinition`s. |
| `semanticCategory` | string | yes | Taxonomy label from the fixed vocabulary in §5. |
| `decisionStrength` | enum `REJECT \| REQUIRE \| PROPOSE` | yes | Strength class shared across all child definitions; drift is forbidden and emits `memory.global_decision_drift`. |
| `constitutionalMapping` | object \| null | yes | `{ cardinalRule, forbiddenPattern }` — reuses the definition-level mapping. Identical across all children by construction (same `ruleId`). |
| `childPatternKeys` | string[] | yes | List of `PatternDefinition.patternKey` values currently known to map to this global. Append-only within a constitution version. |
| `globalHash` | string `sha256:<hex>` | yes | `sha256` over the canonical JSON of the above fields excluding `childPatternKeys` (which grows over time). Mirrors `definitionHash`. |

### 3.2 Determinism

```
globalPatternKey
  = "gp-" || hex16(sha256( ruleId || U+001F || semanticCategory ))
```

The formula is a pure function of two fields. Given a fixed skill
version and a fixed taxonomy (§5), the key is stable across:

- Evaluations.
- File-system changes (adding, renaming, or removing scopes).
- The entire lifetime of the rule — until the rule itself is
  deprecated (in which case a new `ruleId` produces a new global).

### 3.3 Invariants for `GlobalPattern`

| ID | Invariant | Rationale |
|---|---|---|
| G-1 | `globalPatternKey` is a pure function of `(ruleId, semanticCategory)`. | Determinism; enables cross-scope reuse by construction. |
| G-2 | `ruleId` and `semanticCategory` are **never mutated** once a `GlobalPattern` exists. A rename requires emitting a new `GlobalPattern`. | Key stability. |
| G-3 | `decisionStrength` is fixed at creation. Instance drift is impossible because the decision strength is inherited from the rule, not from child scopes. | Aligns with `CandidateModelRefinement.md §2.2 I-4`. |
| G-4 | `childPatternKeys` is **append-only** within a constitution version. Children are never removed or reordered; a rebasing rule change produces a new global. | Preserves audit reversibility. |
| G-5 | `GlobalPattern` carries **no location data**. Paths, lines, symbols live on `PatternInstance` only. | Concept-level abstraction cannot re-introduce scope. |
| G-6 | `GlobalPattern` is **invisible** to the writer. It is consumed only by the detector's consolidation step and by maintainer presentation. | Preserves the `write-safety.md` boundary. |
| G-7 | `GlobalPattern` is **advisory**. It never overrides a skill decision, a Cardinal Rule, or a Tier-0 invariant. | Matches memory's overall authority posture. |

---

## 4. `PatternDefinition` — one-field extension

The refined definition from `CandidateModelRefinement.md §2.1` gains a
single new field:

| Field | Type | Required | Meaning |
|---|---|:---:|---|
| `globalPatternKey` | string `gp-<16 hex>` | yes | Foreign key to the parent `GlobalPattern`. Derived deterministically from the definition's own `(ruleId, semanticCategory)`. |

**No other field changes.** Specifically:

- `patternKey` formula is **unchanged** — still
  `sha256(skill \u001F ruleId \u001F normalizedScope)`.
- `patternName`, `description`, `skill`, `ruleId`, `decisionStrength`,
  `normalizedScope`, `constitutionalMapping`, `definitionHash`
  retain their definitions and semantics from §2.1.

A `PatternDefinition` gains a `semanticCategory` value by reading the
skill rule's metadata (read-only); it is not stored on the
definition because it is already implied by `ruleId` (rule → category
is a constant mapping; see §5). Storing it on `GlobalPattern` is
sufficient.

---

## 5. Semantic category taxonomy

`semanticCategory` is a value from a **fixed, read-only taxonomy**
owned by the skill system. The detector does not invent categories.

Initial taxonomy (examples relevant to current skills):

| Category | Description | Example `ruleId`s |
|---|---|---|
| `concurrency.async-misuse` | Forms that fake, hide, or subvert asynchronous semantics. | `DSR_CONC_001` (sync-over-async), future `DSR_CONC_002` (ConfigureAwait missing) |
| `dependency.abstraction-leakage` | Provider or implementation types surfacing in abstraction packages. | `DSR_LEAK_001` (EF Core in abstraction), `DSR_LEAK_002` (Mongo.Bson in abstraction) |
| `naming.utility-noun` | Type names in the Helper / Util / Manager / Common family. | `DSR_NAME_001` |
| `public-api.signature` | Forbidden public-signature shapes (bool params, `dynamic`). | `DSR_API_002`, `DSR_API_003` |
| `persistence.expression-safety` | Unsafe expression composition in specs. | `DSR_SPEC_007` |
| *(extensible, but additions are T2 per CLAUDE.md §D.1)* | | |

Rules: each `ruleId` belongs to **exactly one** category. Categories
are coarser than rules; two rules may share a category (that is the
whole point) but no rule spans multiple categories. Category
assignments are part of the skill's public metadata.

**Why the `(ruleId, semanticCategory)` composite instead of
`ruleId` alone?**

- Robustness against rule aliasing: if `DSR_LEAK_001` is split into
  `DSR_LEAK_001a` (EF) and `DSR_LEAK_001b` (Dapper) in a future skill
  version, the category remains `dependency.abstraction-leakage`. The
  composite lets maintainers observe the split as a deliberate
  taxonomy-preserving rename, and it protects the global key from
  accidental mutation when only one coordinate changes.
- Verifiability: the category is the skill's public statement of
  intent; pairing it with the `ruleId` prevents a silent
  re-categorization from re-homing a GlobalPattern under a different
  concept.

Within a single skill version, `semanticCategory` is functionally
determined by `ruleId`, so `globalPatternKey` is effectively keyed by
rule. Across skill versions, the pair guards against invisible drift.

---

## 6. Consolidation rule

Two `PatternDefinition`s `A` and `B` map to the same `GlobalPattern`
iff **both**:

| Predicate | Holds when |
|---|---|
| `A.ruleId == B.ruleId` | Authoritative — the rule is the unit of skill policy. |
| `category(A.ruleId) == category(B.ruleId)` | Taxonomic — corroborates rule identity; guards against renames. |

Since category is a function of `ruleId`, this reduces to "same
`ruleId` with a consistent category assignment across skill versions."
The normalizedScope axis is **dropped** — consolidation is
explicitly scope-agnostic. That is the entire mechanism by which
fragmentation is prevented.

Consolidation **never** crosses:

- Skills (different skills emit different rule namespaces; a shared
  `ruleId` across skills is a bug and is surfaced as
  `memory.global_rule_collision`).
- Decision strengths (forbidden by G-3; a strength mismatch between
  two definitions sharing a `ruleId` indicates a classification bug).
- Categories (forbidden by G-2; impossible by construction given the
  fixed taxonomy).

---

## 7. Worked examples — v3 shadow candidates under the extended model

Both v3 candidates already recorded in `.write-log.jsonl` lines 7–8
now each map to a single-child `GlobalPattern`. If a future scan
finds the same rule in a new scope, it will add a second child to
the same global — the consolidation event `memory.global_pattern_expanded`
is emitted and no new global is created.

### 7.1 `gp-<…>` for Candidate A

```json
{
  "globalPatternKey": "gp-<sha16(DSR_CONC_001 U+001F concurrency.async-misuse)>",
  "globalName": "sync-over-async-via-taskrun",
  "globalDescription": "Wrapping a synchronous delegate in Task.Run to return a Task. Blocks a thread-pool worker per call and hides sync-over-async from awaiters. Forbidden per CLAUDE.md §F item 2; concept applies independently of where the wrapper is defined.",
  "ruleId": "DSR_CONC_001",
  "semanticCategory": "concurrency.async-misuse",
  "decisionStrength": "REJECT",
  "constitutionalMapping": { "cardinalRule": null, "forbiddenPattern": "§F.2" },
  "childPatternKeys": [
    "pat-aa1b25eb0649394a"   // PatternDefinition for TryCatchExtensions
  ],
  "globalHash": "sha256:<derived>"
}
```

Downstream semantics:

- A maintainer who writes a disposition on `pat-aa1b25eb0649394a`
  can mark the *global* (e.g., "we will remove this API in v2.0.0")
  and have that context surface on any future scope that joins the
  same global.
- If a future run discovers a second `Task.Run(delegate)` wrapper in
  `src/Dsr.Architecture.Legacy/…`, the detector produces a new
  `PatternDefinition` with its own `patternKey` (distinct scope) but
  links it to **the same** `gp-…`. The writer input is still per-
  scope; the *knowledge* about the concept is shared.

### 7.2 `gp-<…>` for Candidate B

```json
{
  "globalPatternKey": "gp-<sha16(DSR_LEAK_001 U+001F dependency.abstraction-leakage)>",
  "globalName": "ef-core-leak-in-abstraction",
  "globalDescription": "An abstraction-layer package references Microsoft.EntityFrameworkCore. Violates Cardinal Rule 2 (provider types must not appear in abstractions). Concept applies to any abstraction scope where EF Core surfaces.",
  "ruleId": "DSR_LEAK_001",
  "semanticCategory": "dependency.abstraction-leakage",
  "decisionStrength": "REJECT",
  "constitutionalMapping": { "cardinalRule": "§C.2", "forbiddenPattern": null },
  "childPatternKeys": [
    "pat-b9c7e42feec02b42"   // Domain.Specifications/Aggregations scope
  ],
  "globalHash": "sha256:<derived>"
}
```

**Anticipated consolidation.** The Known Architectural Debt list
(CLAUDE.md §J) also names `Utilities -> MongoDB.Bson`. When a skill
emits `DSR_LEAK_002` against the Utilities scope, a **separate**
global is created — `DSR_LEAK_002 ≠ DSR_LEAK_001`. If the skill is
later reorganized so a single `DSR_LEAK_001` covers both EF and Mongo
leaks under the shared `dependency.abstraction-leakage` category, the
existing global absorbs the new scope as an additional
`childPatternKeys[]` entry — no duplicate concept is ever created.

---

## 8. Pipeline impact — none

| Pipeline stage | Input | Change under this extension |
|---|---|---|
| Candidate detection | `F`, telemetry window, memory snapshot | Produces `Candidate` with the extra `definition.globalPatternKey` field. Detector also emits/updates a `GlobalPattern` record **adjacent to** the candidate (read-side artifact; never sent to the writer). |
| Intent construction | `Candidate` | **Unchanged.** `WriteIntent.target.pattern = candidate.definition.patternKey` — scope-level key, identical formula, identical value. |
| Validate (`I-series`) | `WriteIntent` | **Unchanged.** Schema validation does not see `globalPatternKey`. |
| Authorize (`A/G/U-series`) | `WriteIntent`, token | **Unchanged.** Tokens bind to `intentId` + `preconditionHash`. |
| Isolate (`X-series`) | Resolved write call | **Unchanged.** |
| Write (`W-series`) | Bounded record mutation | **Unchanged.** Writer persists the per-scope `patternKey`. `GlobalPattern` records live outside `patterns.json` in the detector's read-side index; no new persistence is introduced (shadow mode preserved). |

The writer's view of the world is **byte-identical** to the view
before this extension: the same `patternKey`, the same intent shape,
the same gate, the same isolation envelope, the same shadow-mode
`io_error` termination.

---

## 9. Invariant posture

| Layer | Status |
|---|---|
| `patternKey` formula | Unchanged. `pat-aa1b25eb0649394a` and `pat-b9c7e42feec02b42` remain byte-identical; `.write-log.jsonl` lines 7–8 remain valid. |
| `write-safety.md` (all 139 invariants, W / T / C / S / P / V / I / D / X / R / A / G / U) | Unchanged. `GlobalPattern` is invisible to the Writer Phase by G-6. |
| `.claude/memory/patterns.json` | Unchanged (`[]`). |
| Authorization system (policy, registry, gate) | Unchanged. |
| Runtime passive mode (decision pillar) | Unchanged. Memory is still advisory; `GlobalPattern` annotations are presentation metadata only. |
| Three-pillar separation (Decisions / Scores / Annotations) | Preserved. `GlobalPattern` lives in the **annotation** pillar; it cannot enter the decision pillar by G-7. |
| Skills, schemas, constitution, source tree | Unchanged. |

---

## 10. Reuse mechanics (read-side)

What `GlobalPattern` enables, concretely:

1. **Cross-scope dispositions.** A maintainer's accept/dismiss on any
   child `PatternDefinition` can be presented alongside every other
   child in the report, labeled `globally_observed_in_<N>_scopes`.
   The disposition itself is **not** automatically propagated — each
   write still targets one scope-level `patternKey` (W6, bounded by
   record).
2. **Cold-start reduction.** A new scope that matches an existing
   global inherits its `globalDescription` and `constitutionalMapping`
   without re-deriving them from rule metadata. Faster render; no
   semantic change.
3. **Drift detection.** If two children disagree on
   `decisionStrength` (forbidden under G-3), the detector emits
   `memory.global_decision_drift` and suppresses candidate production
   for the affected children until the drift is resolved — same
   failure-closed posture as `memory.candidate_decision_drift` in
   `ExecutionLog5.md §3.4`.
4. **Trend visibility.** Presentation can render
   `len(global.childPatternKeys)` as a fragmentation indicator.
   Growing child count across runs signals that a concept is
   spreading through the codebase — a systemic signal no single
   `PatternDefinition` could expose.

None of the above touches the decision path. All four are passive
runtime / presentation features, aligned with
`CLAUDE.md §Runtime Passive Mode`.

---

## 11. Reversibility

`GlobalPattern` is an index built from `PatternDefinition` records
and read-only skill taxonomy metadata. Discarding the extension
means:

- Delete the index.
- Strip the `globalPatternKey` field from any `PatternDefinition`
  in-flight.
- Every `patternKey` remains the same; every write-log entry remains
  the same; every decision remains the same.

This satisfies W12 (removable) at the extension layer.

---

## 12. Summary

> `GlobalPattern` adds a concept-level layer **above**
> `PatternDefinition`. It consolidates all scope-level definitions
> that share `(ruleId, semanticCategory)` into a single conceptual
> record, enabling cross-scope reuse of dispositions, descriptions,
> and constitutional mappings. `patternKey` is unchanged, the writer
> is unchanged, the pipeline is unchanged, and all 139
> `write-safety.md` invariants are preserved. The extension is purely
> additive and fully reversible.
