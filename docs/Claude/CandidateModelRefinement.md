# Candidate Model Refinement — Pattern Definition vs. Pattern Instance

**Date:** 2026-04-20
**Supersedes:** `ExecutionLog5.md §3.6` (evidence structure) — this
document replaces the single-record candidate shape with a normalized
two-part model. All other sections of `ExecutionLog5.md` remain in
effect unchanged.

**Scope of change:** Data-shape refinement of the candidate produced
by the detector. No change to:

- Pipeline stage ordering (candidate → intent → validate → authorize
  → isolate → write).
- Any invariant in `write-safety.md` (W / T / C / S / P / V / I / D /
  X / R / A / G / U — all 139 preserved).
- Any schema under `.claude/memory/`.
- Any runtime file, skill, or constitution section.
- Shadow-mode I/O suppression.

**Goal:** Separate *what the pattern is* from *where it currently
lives*, so memory can learn a stable semantic label that survives
target-set churn.

---

## 1. Why separate definition from instance

Under the unified shape in `ExecutionLog5.md §3.6`, a candidate mixed:

- Intrinsic, stable facts (`skill`, `ruleId`, `decision`, the
  pattern's conceptual identity).
- Transient, change-dependent facts (which files, which lines, which
  symbols were observed on this run).

Consequences of the mix:

1. Two runs of the same rule against slightly different file sets
   produced *different-looking* candidates even when the **pattern was
   the same** — readability suffered.
2. `patternKey` carried the entire semantic weight but had no
   human-readable twin, making the log opaque to reviewers.
3. Instances could not be aged independently of the definition;
   TTL/decay must apply to *observations*, not to the *concept*.

The refined model splits these concerns. The pipeline consumes the
same `Candidate` object; only its internal shape is normalized.

---

## 2. Refined candidate model

A `Candidate` is now a tuple of one `PatternDefinition` and one or
more `PatternInstance` records, plus the existing filter trace and
audit block.

```
Candidate
├── definition : PatternDefinition       (abstract, stable, 1)
├── instances  : PatternInstance[]       (concrete, transient, ≥ 1)
├── aggregate  : AggregateEvidence       (derived from instances)
├── filterTrace: [ { filter, outcome } ] (unchanged from §3.6)
└── audit      : AuditBlock              (unchanged from §3.6)
```

### 2.1 `PatternDefinition` (abstract pattern definition)

Intrinsic identity of the pattern. Depends only on skill + rule +
scope. Stable across evaluations.

| Field | Type | Required | Meaning |
|---|---|:---:|---|
| `patternKey` | string `pat-<16 hex>` | yes | `sha256(skill \u001F ruleId \u001F normalizedScope)` truncated to 16 hex chars, prefixed `pat-`. **Unchanged** from ExecutionLog5 §3.4. |
| `patternName` | string (≤ 80 chars) | yes | Human-readable label, lowercase kebab-ish. E.g. `sync-over-async-in-trycatchextensions`. Not a key. Derived from rule convention + scope. |
| `description` | string (≤ 280 chars) | yes | Normalized one-paragraph description of what the pattern is and why it matters. Derived from the skill's rule metadata. Never free-form prose. |
| `skill` | string | yes | Emitting skill, e.g. `governance/concurrency-safety`. |
| `ruleId` | string | yes | Canonical rule identifier, e.g. `DSR_CONC_001`. |
| `decisionStrength` | enum `REJECT \| REQUIRE \| PROPOSE` | yes | Strength class; drift across instances emits `memory.candidate_decision_drift` and suppresses the candidate (unchanged from §3.4). |
| `normalizedScope` | string | yes | The third field of the `patternKey` input, kept explicit for audit. E.g. `src/Dsr.Architecture.TryCatch/TryCatchExtensions`. |
| `constitutionalMapping` | object \| null | yes | `{ "cardinalRule": "<§C.n>" \| null, "forbiddenPattern": "<§F.n>" \| null }`. Populated when the rule maps to §C or §F of `CLAUDE.md`; governs F-5 filter behavior. |
| `definitionHash` | string `sha256:<hex>` | yes | `sha256` over the canonical JSON serialization of the above fields. Enables V-series-style proof that the abstract definition is byte-identical across runs. |

**Invariants for `PatternDefinition`:**

- D-1 (determinism): Given `(skill, ruleId, normalizedScope)`, all
  other fields are derived deterministically. Two runs produce
  byte-identical definitions.
- D-2 (key stability): `patternKey` is a pure function of
  `(skill, ruleId, normalizedScope)` — **exact same formula** as
  ExecutionLog5 §3.4. The refinement does not change any key.
- D-3 (name stability): `patternName` is derived from `ruleId` +
  last segment of `normalizedScope` via a fixed slugifier. Renames
  require a new `ruleId` or `normalizedScope` (hence a new key).
- D-4 (no mutation across runs): Definition fields are append-only
  across time. Once emitted, a definition record's values for a given
  `patternKey` never change within a constitution version.

### 2.2 `PatternInstance` (concrete pattern instance)

One observation of the pattern at a specific location at a specific
time, from a specific skill finding.

| Field | Type | Required | Meaning |
|---|---|:---:|---|
| `instanceId` | string `inst-<16 hex>` | yes | `sha256(patternKey \u001F findingId \u001F path \u001F line \u001F symbol)` truncated; unique per (finding, target). |
| `patternKey` | string `pat-<16 hex>` | yes | Foreign key into `PatternDefinition`. |
| `findingId` | string | yes | ID of the originating skill finding. |
| `evaluationId` | string `eval-<UUIDv4>` | yes | Evaluation that produced the finding. |
| `target` | object | yes | `{ path, line, symbol, kind }` — file path under repo root, 1-indexed line, fully-qualified symbol, kind ∈ `{method, type, field, file, module}`. |
| `confidence` | number `[0..1]` | yes | Skill-emitted confidence for this specific observation. |
| `observedAt` | ISO 8601 | yes | Timestamp of the finding emission. |

**Invariants for `PatternInstance`:**

- I-1 (isolation): Instances never carry decision or severity — those
  live on the definition or on the finding. An instance is *location
  metadata*, nothing more.
- I-2 (append-only semantics): Within an evaluation, instances are
  collected, not overwritten. Across evaluations, each evaluation
  produces its own instance set; historical instances remain in
  telemetry and are never rewritten.
- I-3 (scope-bounded): Every `target.path` must resolve under the
  repository root (F-4 filter enforces this).
- I-4 (no decision drift within instance set): All instances of a
  candidate share the same `decisionStrength` (a consequence of the
  definition's uniqueness on `patternKey` + `decisionStrength`).

### 2.3 `AggregateEvidence`

Derived from the instance list. Keeps the old §3.6 "evidence" roll-up
exactly, now as an explicit projection rather than an implicit one.

| Field | Type | Derivation |
|---|---|---|
| `occurrences` | int ≥ 1 | `len(instances)` |
| `findingIds` | string[] | Union of `instances[].findingId`. |
| `evaluationIds` | string[] | Union of `instances[].evaluationId`. |
| `targets` | object[] | Union of `instances[].target`, dedup by `(path, symbol)`. |
| `firstSeen` | ISO 8601 | `min(instances[].observedAt)` |
| `lastSeen` | ISO 8601 | `max(instances[].observedAt)` |
| `confidenceMax` | number | `max(instances[].confidence)` |
| `evidenceWindowHash` | `sha256:<hex>` | SHA-256 of the telemetry-window snapshot consumed (unchanged from §3.5). |

**Aggregate invariants:**

- A-1 (purity): `AggregateEvidence` is a pure function of the instance
  set. It introduces no new data.
- A-2 (round-trip): From `(definition, instances)`, the original
  finding set can be reconstructed (combined with telemetry records).
  Signals `signal-processing.md §2.1.b` reversibility.

### 2.4 Unchanged: `filterTrace` and `audit`

These blocks are carried verbatim from `ExecutionLog5.md §3.6`:

```
filterTrace: [
  { "filter": "F-1", "outcome": "pass" },
  { "filter": "F-2", "outcome": "pass" },
  { "filter": "F-3", "outcome": "pass" },
  { "filter": "F-4", "outcome": "pass" },
  { "filter": "F-5", "outcome": "pass | observed-only" },
  { "filter": "F-6", "outcome": "pass | saturation-warning" }
]

audit: {
  sourceIds:     [ findingId, ... ],
  targets:       [ target, ... ],
  skill:         definition.skill,
  ruleId:        definition.ruleId,
  decision:      definition.decisionStrength,
  severity:      <skill-emitted>,
  confidenceMax: aggregate.confidenceMax,
  firstSeen:     <source-order index of first contributing finding>
}
```

---

## 3. Worked examples — refined candidates from the v3 shadow run

The two candidates emitted in the v3 shadow run (`.write-log.jsonl`
lines 7–8, patterns `pat-aa1b25eb0649394a`, `pat-b9c7e42feec02b42`)
under the refined model.

### 3.1 Candidate A — sync-over-async in TryCatchExtensions

```json
{
  "definition": {
    "patternKey": "pat-aa1b25eb0649394a",
    "patternName": "sync-over-async-in-trycatchextensions",
    "description": "Extension method wraps a synchronous delegate in Task.Run, producing a fake asynchronous return. Blocks a thread-pool worker per call and hides sync-over-async from downstream awaiters. Forbidden per CLAUDE.md §F item 2.",
    "skill": "governance/concurrency-safety",
    "ruleId": "DSR_CONC_001",
    "decisionStrength": "REJECT",
    "normalizedScope": "src/Dsr.Architecture.TryCatch/TryCatchExtensions",
    "constitutionalMapping": {
      "cardinalRule": null,
      "forbiddenPattern": "§F.2"
    },
    "definitionHash": "sha256:<derived>"
  },
  "instances": [
    {
      "instanceId": "inst-<derived>",
      "patternKey": "pat-aa1b25eb0649394a",
      "findingId": "fnd-conc-001-a",
      "evaluationId": "eval-37517e5f-3dc6-6819-f61f-5a7bb8ace194",
      "target": {
        "path": "src/Dsr.Architecture.TryCatch/TryCatchExtensions.cs",
        "line": 50,
        "symbol": "Dsr.Architecture.TryCatch.TryCatchExtensions.Try(object, Action)",
        "kind": "method"
      },
      "confidence": 0.95,
      "observedAt": "2026-04-20T00:00:00Z"
    },
    {
      "instanceId": "inst-<derived>",
      "patternKey": "pat-aa1b25eb0649394a",
      "findingId": "fnd-conc-001-b",
      "evaluationId": "eval-37517e5f-3dc6-6819-f61f-5a7bb8ace194",
      "target": {
        "path": "src/Dsr.Architecture.TryCatch/TryCatchExtensions.cs",
        "line": 67,
        "symbol": "Dsr.Architecture.TryCatch.TryCatchExtensions.Try<T>(object, Func<T?>)",
        "kind": "method"
      },
      "confidence": 0.95,
      "observedAt": "2026-04-20T00:00:00Z"
    }
  ],
  "aggregate": {
    "occurrences": 2,
    "findingIds": ["fnd-conc-001-a", "fnd-conc-001-b"],
    "evaluationIds": ["eval-37517e5f-3dc6-6819-f61f-5a7bb8ace194"],
    "targets": [
      { "path": "src/Dsr.Architecture.TryCatch/TryCatchExtensions.cs", "line": 50, "symbol": "…Try(object, Action)", "kind": "method" },
      { "path": "src/Dsr.Architecture.TryCatch/TryCatchExtensions.cs", "line": 67, "symbol": "…Try<T>(object, Func<T?>)", "kind": "method" }
    ],
    "firstSeen": "2026-04-20T00:00:00Z",
    "lastSeen": "2026-04-20T00:00:00Z",
    "confidenceMax": 0.95,
    "evidenceWindowHash": "sha256:<telemetry-window-snapshot>"
  },
  "filterTrace": [
    { "filter": "F-1", "outcome": "pass" },
    { "filter": "F-2", "outcome": "pass" },
    { "filter": "F-3", "outcome": "pass" },
    { "filter": "F-4", "outcome": "pass" },
    { "filter": "F-5", "outcome": "pass" },
    { "filter": "F-6", "outcome": "pass" }
  ],
  "audit": {
    "sourceIds": ["fnd-conc-001-a", "fnd-conc-001-b"],
    "targets": [
      { "path": "src/Dsr.Architecture.TryCatch/TryCatchExtensions.cs", "line": 50, "symbol": "…Try(object, Action)" },
      { "path": "src/Dsr.Architecture.TryCatch/TryCatchExtensions.cs", "line": 67, "symbol": "…Try<T>(object, Func<T?>)" }
    ],
    "skill": "governance/concurrency-safety",
    "ruleId": "DSR_CONC_001",
    "decision": "REJECT",
    "severity": "high",
    "confidenceMax": 0.95,
    "firstSeen": 0
  }
}
```

### 3.2 Candidate B — EF Core leak in Domain.Specifications.Aggregations

```json
{
  "definition": {
    "patternKey": "pat-b9c7e42feec02b42",
    "patternName": "ef-core-leak-in-domain-specifications-aggregations",
    "description": "Files under Domain.Specifications/Aggregations reference Microsoft.EntityFrameworkCore, violating Cardinal Rule 2 (provider types must not appear in abstractions). The aggregation specifications package is part of the abstraction layer per CLAUDE.md §C.",
    "skill": "governance/abstraction-leakage-detector",
    "ruleId": "DSR_LEAK_001",
    "decisionStrength": "REJECT",
    "normalizedScope": "src/Dsr.Architecture.Domain.Specifications/Aggregations",
    "constitutionalMapping": {
      "cardinalRule": "§C.2",
      "forbiddenPattern": null
    },
    "definitionHash": "sha256:<derived>"
  },
  "instances": [
    { "instanceId": "inst-…", "patternKey": "pat-b9c7e42feec02b42", "findingId": "fnd-leak-001-a", "evaluationId": "eval-…194", "target": { "path": "src/Dsr.Architecture.Domain.Specifications/Aggregations/AnySpecification.cs",    "line": 3, "symbol": "…AnySpecification",   "kind": "file" }, "confidence": 1.0, "observedAt": "2026-04-20T00:00:00Z" },
    { "instanceId": "inst-…", "patternKey": "pat-b9c7e42feec02b42", "findingId": "fnd-leak-001-b", "evaluationId": "eval-…194", "target": { "path": "src/Dsr.Architecture.Domain.Specifications/Aggregations/AvgSpecification.cs",    "line": 4, "symbol": "…AvgSpecification",   "kind": "file" }, "confidence": 1.0, "observedAt": "2026-04-20T00:00:00Z" },
    { "instanceId": "inst-…", "patternKey": "pat-b9c7e42feec02b42", "findingId": "fnd-leak-001-c", "evaluationId": "eval-…194", "target": { "path": "src/Dsr.Architecture.Domain.Specifications/Aggregations/CountSpecification.cs",  "line": 3, "symbol": "…CountSpecification", "kind": "file" }, "confidence": 1.0, "observedAt": "2026-04-20T00:00:00Z" },
    { "instanceId": "inst-…", "patternKey": "pat-b9c7e42feec02b42", "findingId": "fnd-leak-001-d", "evaluationId": "eval-…194", "target": { "path": "src/Dsr.Architecture.Domain.Specifications/Aggregations/MaxSpecification.cs",    "line": 4, "symbol": "…MaxSpecification",   "kind": "file" }, "confidence": 1.0, "observedAt": "2026-04-20T00:00:00Z" },
    { "instanceId": "inst-…", "patternKey": "pat-b9c7e42feec02b42", "findingId": "fnd-leak-001-e", "evaluationId": "eval-…194", "target": { "path": "src/Dsr.Architecture.Domain.Specifications/Aggregations/MinSpecification.cs",    "line": 4, "symbol": "…MinSpecification",   "kind": "file" }, "confidence": 1.0, "observedAt": "2026-04-20T00:00:00Z" },
    { "instanceId": "inst-…", "patternKey": "pat-b9c7e42feec02b42", "findingId": "fnd-leak-001-f", "evaluationId": "eval-…194", "target": { "path": "src/Dsr.Architecture.Domain.Specifications/Aggregations/SumSpecification.cs",    "line": 4, "symbol": "…SumSpecification",   "kind": "file" }, "confidence": 1.0, "observedAt": "2026-04-20T00:00:00Z" },
    { "instanceId": "inst-…", "patternKey": "pat-b9c7e42feec02b42", "findingId": "fnd-leak-001-g", "evaluationId": "eval-…194", "target": { "path": "src/Dsr.Architecture.Domain.Specifications/Aggregations/TypedAggregationDispatcher.cs", "line": 2, "symbol": "…TypedAggregationDispatcher", "kind": "file" }, "confidence": 1.0, "observedAt": "2026-04-20T00:00:00Z" }
  ],
  "aggregate": {
    "occurrences": 7,
    "findingIds": ["fnd-leak-001-a", "…-b", "…-c", "…-d", "…-e", "…-f", "…-g"],
    "evaluationIds": ["eval-37517e5f-3dc6-6819-f61f-5a7bb8ace194"],
    "targets": "<union of instance targets, 7 items>",
    "firstSeen": "2026-04-20T00:00:00Z",
    "lastSeen": "2026-04-20T00:00:00Z",
    "confidenceMax": 1.0,
    "evidenceWindowHash": "sha256:<telemetry-window-snapshot>"
  },
  "filterTrace": [
    { "filter": "F-1", "outcome": "pass" },
    { "filter": "F-2", "outcome": "pass" },
    { "filter": "F-3", "outcome": "pass" },
    { "filter": "F-4", "outcome": "pass" },
    { "filter": "F-5", "outcome": "observed-only" },
    { "filter": "F-6", "outcome": "pass" }
  ],
  "audit": {
    "sourceIds": ["fnd-leak-001-a", "…-b", "…-c", "…-d", "…-e", "…-f", "…-g"],
    "targets": "<7 target objects>",
    "skill": "governance/abstraction-leakage-detector",
    "ruleId": "DSR_LEAK_001",
    "decision": "REJECT",
    "severity": "critical",
    "confidenceMax": 1.0,
    "firstSeen": 0
  }
}
```

---

## 4. Determinism & auditability

### 4.1 patternKey determinism (unchanged)

```
patternKey = "pat-" || hex16(sha256(
    skill ||
    U+001F ||
    ruleId ||
    U+001F ||
    normalizedScope
))
```

Inputs identical to `ExecutionLog5.md §3.4`. Therefore:

- The pattern keys `pat-aa1b25eb0649394a` and `pat-b9c7e42feec02b42`
  already recorded in `.write-log.jsonl` lines 7–8 remain valid.
- A v4 re-run against the same source tree produces the same keys.
- `definitionHash` is a new derived quantity; adding it does not
  change `patternKey`.

### 4.2 Evidence auditability (preserved + improved)

| Round-trip requirement | Preserved by |
|---|---|
| Raw finding reconstruction | `instances[].findingId` ∪ `audit.sourceIds` cover the same set as the previous `evidence.findingIds`. |
| Target reconstruction | `instances[].target` ∪ `audit.targets` cover the same set as the previous `evidence.targets`. |
| Timestamp reconstruction | `min`/`max(instances[].observedAt)` = previous `firstSeen`/`lastSeen`. |
| Confidence reconstruction | `max(instances[].confidence)` = previous `confidenceMax`. |
| Signal-processing §2.1.b | `audit` block unchanged; dedup still reversible. |

**Strict improvement:** each instance now carries a stable
`instanceId`, enabling direct lookup from a telemetry event to the
exact `(finding, target)` pair that produced it. The previous shape
carried this only implicitly via `sourceIds[]` + `targets[]` zipped
by index.

---

## 5. What this change does NOT do

| Concern | Confirmation |
|---|---|
| Pipeline stages | Unchanged. The detector still emits `Candidate` → consumer constructs `WriteIntent` → validate → authorize → isolate → write. |
| `WriteIntent.schema.json` | Unchanged. The intent still targets a `pattern` key; `patternKey` is identical under both shapes. |
| `write-safety.md` invariants (139) | Unchanged. The refinement lives upstream of the Writer Phase entirely. |
| Authorization model (A / G / U) | Unchanged. Tokens still bind to `intentId` + `preconditionHash`, neither of which depends on the candidate's internal shape. |
| Runtime passive mode | Unchanged. Decision pillar is untouched. |
| Persistence | `patterns.json` remains `[]`. Shadow-mode I/O suppression still active. |
| Prior log entries (lines 1–8 of `.write-log.jsonl`) | Unchanged and still valid. `targetPattern` values on lines 7–8 already use the refined `patternKey` format; they remain byte-identical. |
| Skill outputs | Unchanged. The detector consumes them; it does not shape them. |
| CLAUDE.md §J | Unchanged. Still consulted only as the skill-inventory authority filter (F-1). |

---

## 6. Migration from the §3.6 single-record shape

Any consumer of the old shape can derive the old fields in one pass:

```
old.patternKey        := new.definition.patternKey
old.skill             := new.definition.skill
old.ruleId            := new.definition.ruleId
old.decision          := new.definition.decisionStrength
old.severity          := new.audit.severity
old.evidence.findingIds    := new.aggregate.findingIds
old.evidence.evaluationIds := new.aggregate.evaluationIds
old.evidence.targets       := new.aggregate.targets
old.evidence.occurrences   := new.aggregate.occurrences
old.evidence.firstSeen     := new.aggregate.firstSeen
old.evidence.lastSeen      := new.aggregate.lastSeen
old.evidence.confidenceMax := new.aggregate.confidenceMax
old.evidenceWindowHash     := new.aggregate.evidenceWindowHash
old.filterTrace            := new.filterTrace
old.audit                  := new.audit
old.notAlreadyInMemoryProof := <carried alongside Candidate; unchanged>
```

The projection is loss-less and is a **pure rename**. No data is
added to the writer's view; no data is dropped.

---

## 7. Invariant posture summary

| Layer | Status |
|---|---|
| `patternKey` formula | Identical to `ExecutionLog5.md §3.4`. |
| `patternName` / `description` | New presentation fields; non-authoritative; never consumed by the writer's decision logic. |
| `instances[]` | Normalization of already-auditable evidence; strictly additive for audit. |
| Pipeline stage order | Unchanged. |
| All 139 `write-safety.md` invariants | Preserved — change is upstream of Writer Phase. |
| `patterns.json` | Unchanged (`[]`). |
| `.write-log.jsonl` | Unchanged from v3 shadow run (8 lines total). |
| Observable behavior (`Overall(C)`, skill decisions, gate outcomes) | Unchanged. |

**Net effect:** Candidates now carry a human-readable name and a
normalized description alongside the stable key; instances are
separated from the definition so that each observation has a first-
class identity. Everything outside the candidate shape is exactly as
it was in `ExecutionLog5.md`.
