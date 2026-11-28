# Full Transformation Plan — DSR.Architecture Claude Environment

**Role of this document.** System blueprint. Not narrative, not discussion.
Every section prescribes a concrete artifact, contract, or migration step.
Target state: a deterministic, multi-agent, AI-native governance system that
runs on a local workstation today and scales to distributed execution
without rewrite.

**Baseline.** See `docs/Claude/FullSpectrumReview.md`. Design 8/10,
operation 2/10, AI-readiness 4/10. Target after this plan: 8/8/8.

**Non-negotiables.**
1. Every skill emits a canonical `Finding` — no skill ships that does not.
2. Every decision is produced by a deterministic function — no LLM arbitration.
3. Every runtime spec is either code or deleted.
4. Every secret is out of the repo.
5. Every architectural inventory is generated from filesystem, never typed.

---

## 1. Target Architecture Overview

### 1.1 Shape in one diagram

```
┌─────────────────────────────────────────────────────────────────────┐
│                           CONSTITUTION                               │
│                    CLAUDE.md  (authoritative prose)                  │
│                          ▲                                           │
│                 generates│ (constitution renderer)                   │
│    ┌─────────────────────┴──────────────────────┐                   │
│    │   skills.manifest.json (generated, signed) │                   │
│    │   debt.json · clauses.json · tiers.json    │                   │
│    └─────────────────────┬──────────────────────┘                   │
└──────────────────────────┼──────────────────────────────────────────┘
                           │ consumed by
                           ▼
┌─────────────────────────────────────────────────────────────────────┐
│                       ORCHESTRATOR AGENT                             │
│   Inputs: ChangeSet  Outputs: Plan (skill invocations, ordered)      │
│   Phases: gather → route → dispatch → collect → reduce → present     │
└───┬────────────────┬──────────────────┬──────────────────┬──────────┘
    │ dispatch       │ dispatch         │ dispatch         │ dispatch
    ▼                ▼                  ▼                  ▼
┌────────┐      ┌──────────┐      ┌────────────┐      ┌──────────┐
│GOVERN. │      │VALIDATOR │      │ARCHITECT.  │      │TESTING   │
│AGENT   │      │AGENT     │      │IMPROVER    │      │AUDITOR   │
│(veto)  │      │(conditional)   │(counter-   │      │(cond.)   │
│        │      │           │   │ proposal) │      │          │
└───┬────┘      └────┬──────┘   └─────┬──────┘      └────┬─────┘
    │ Finding[]      │ Finding[]       │ Finding[]        │ Finding[]
    └───────┬────────┴────────┬────────┴──────────┬──────┘
            ▼                 ▼                   ▼
      ┌─────────────────────────────────────────────┐
      │          FINDINGS BUS (JSON, shared)         │
      └───────────────────┬──────────────────────────┘
                          ▼
              ┌────────────────────────┐
              │   ARBITRATOR (pure fn) │
              │  conflicts → resolved  │
              └───────────┬────────────┘
                          ▼
              ┌────────────────────────┐
              │ DECISION ENGINE (pure) │
              │  Findings → Outcome    │
              └───────────┬────────────┘
                          ▼
              ┌────────────────────────┐
              │  SIGNAL PROCESSOR      │◀── MEMORY (read-only, annotate)
              │  (passive, order only) │
              └───────────┬────────────┘
                          ▼
                       OUTCOME
                          │
                          ├───► TELEMETRY EMITTER (JSONL)
                          └───► USER / CI / HOOK
```

### 1.2 Three runtime profiles

| Profile | Where runs | Agents realized as | Use |
|---|---|---|---|
| **Local** (default) | Single Claude Code session | Sub-agents via `Agent` tool + pure-function modules | Day-to-day |
| **CI** | GitHub Actions | Node/Python process invoking the same pure modules on a diff | PR gate |
| **Distributed** (future) | Worker processes | Same modules over a queue | Only if volume demands |

The **same** Finding/Decision schemas, **same** arbitrator, **same** decision
engine run in all three. The orchestrator differs; nothing else does.

### 1.3 What is *real code*, what stays declarative

| Asset | Form | Rationale |
|---|---|---|
| `Finding`, `Decision`, `Outcome`, `Conflict`, `Evidence`, `Annotation` | JSON Schemas (`.claude/schemas/*.json`) + TypeScript types | Cross-agent contract |
| `decision-engine` | Pure function (`.claude/runtime/lib/decision-engine.{ts,js}`) | Must be deterministic |
| `arbitrator` | Pure function (`.claude/runtime/lib/arbitrator.{ts,js}`) | Must be testable |
| `signal-processor` | Pure function | Passive, pure |
| `scoring` | Pure function | Replaces prose formula |
| `orchestrator` | Thin script calling agents + functions | Glue |
| Skill manifest | JSON generated from skill frontmatter | Source of truth |
| Skill body | Markdown (prompt for skill-runner agent) | LLM reads it |
| Telemetry | JSONL append via hook | Cheap, observable |
| Memory | Single `patterns.json` + schema | MVP |
| Secrets | `.env` (gitignored) + `settings.example.json` | Non-negotiable |

**Removed (see §9):** multi-actor memory, signed tokens, 1200 lines of
write-safety, process artifacts in `docs/Claude/`, `(23/9)` literal
inventories, Wiki references without verification.

---

## 2. Agent System Design

### 2.1 Agent roster (final, opinionated)

Eight agents. Not more. Each has a bounded responsibility and typed I/O.

| # | Agent | Owns | Input | Output |
|---|---|---|---|---|
| 1 | **Orchestrator** | Routing, dispatch, reduction, presentation | `ChangeSet` | `Outcome` |
| 2 | **Governance Enforcer** | All `governance/*` skills (5) | `ChangeSet`, scoped | `Finding[]` |
| 3 | **Validator** | `api-contract`, `persistence`, `performance`, `observability`, `ai-usability`, `distributed-systems` (12 skills) | `ChangeSet`, scoped | `Finding[]` |
| 4 | **Architecture Improver** | All `architecture/*` skills (4) | `ChangeSet`, scoped | `Finding[]` (PROPOSE-heavy) |
| 5 | **Testing Auditor** | All `testing/*` skills (8) | `ChangeSet`, scoped to tests | `Finding[]` |
| 6 | **Evolution Planner** | All `evolution/*` skills (2) | `ChangeSet` + `Decision` | `Finding[]` (advisory) |
| 7 | **Memory Agent** | Read `patterns.json`, annotate | `Finding[]` | `Annotation[]` |
| 8 | **Telemetry Emitter** | Append JSONL events | Any event | void |

**Removed from the classic 8-agent list:**
- *Conflict Arbitrator* → becomes a **pure function**, not an agent. Avoids LLM interpretation of determinism-critical logic.
- *Decision Engine* → pure function.
- *Signal Processor* → pure function.
- *Constitution / Governance Agent* → absorbed by Orchestrator; the constitution is data, not an agent.

Rationale: LLM agents are the wrong tool for deterministic reduction.
Keep agents for *skill execution* (interpretive work). Keep pure functions
for *decisions, scoring, arbitration, presentation* (determinism work).

### 2.2 Agent contracts

Every agent obeys this contract:

```ts
interface Agent<TIn, TOut> {
  name: string;              // e.g. "governance-enforcer"
  version: string;           // semver
  accepts: JSONSchema;       // for TIn
  emits: JSONSchema;         // for TOut (always Finding[] for skill agents)
  tools: ToolPermission[];   // minimal set; see §8
  invoke(input: TIn): Promise<TOut>;
}
```

Skill-running agents (#2–#6) all emit `Finding[]` — **identical output
schema** so the orchestrator can merge without ceremony. They differ only
in which skills they load and which tool permissions they require.

### 2.3 Boundaries (what each agent MUST NOT do)

- Governance Enforcer MUST NOT PROPOSE. Only REJECT/REQUIRE.
- Architecture Improver MUST NOT REJECT. Only PROPOSE. (Counter-proposal class.)
- Validator MUST NOT emit advisory findings outside its own concern areas.
- Testing Auditor MUST NOT evaluate production code (scope: `tests/**`).
- Memory Agent MUST NOT write during a decision path (read-only at
  evaluation time; writes gated by §7).
- Telemetry Emitter MUST NOT be on the decision path. Fire-and-forget.
- No agent may read `Finding[]` from another agent before the orchestrator
  calls the arbitrator. Agents are **leaves**; composition happens above.

### 2.4 Agent spec files

Location: `.claude/agents/<name>.md` with YAML frontmatter.

```yaml
---
name: governance-enforcer
version: 1.0.0
role: Enforces cardinal rules and Tier 0 invariants.
tools: [Read, Grep, Glob]      # no Bash, no Write
skills:                         # exact list, generated from manifest
  - governance/dependency-direction-enforcer
  - governance/abstraction-leakage-detector
  - governance/over-engineering-guard
  - governance/test-contract-enforcer
  - governance/concurrency-safety
phase: 1
veto: absolute
emits: Finding[]
---
```

Frontmatter is validated against `.claude/schemas/agent-manifest.schema.json`.

---

## 3. Data Model (Schemas)

All schemas live in `.claude/schemas/`. All have `$id`, `$schema`, and
`version`. All are required — an agent whose output does not validate is
treated as a REJECT on the meta-system (test to be written).

### 3.1 Finding (the atomic unit)

```json
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "$id": "https://dsr/claude/schemas/finding.schema.json",
  "title": "Finding",
  "type": "object",
  "required": [
    "id", "schema_version", "skill", "rule_id", "decision",
    "severity", "confidence", "target", "rationale"
  ],
  "properties": {
    "id":              { "type": "string", "pattern": "^f_[a-z0-9]{12}$" },
    "schema_version":  { "const": "1.0.0" },
    "skill":           { "type": "string" },
    "rule_id":         { "type": "string", "pattern": "^[A-Z]+-[0-9]+$" },
    "decision":        { "enum": ["REJECT","REQUIRE","PROPOSE","INFORM"] },
    "severity":        { "enum": ["critical","high","medium","low","info"] },
    "confidence":      { "type": "number", "minimum": 0, "maximum": 1 },
    "target": {
      "type": "object",
      "required": ["file"],
      "properties": {
        "file":        { "type": "string" },
        "line_start":  { "type": "integer" },
        "line_end":    { "type": "integer" },
        "symbol":      { "type": "string" },
        "diff_hunk":   { "type": "string" }
      }
    },
    "evidence":        { "type": "array", "items": { "$ref": "evidence.schema.json" } },
    "rationale":       { "type": "string", "maxLength": 1024 },
    "suggested_action":{ "type": "string" },
    "delegations":     { "type": "array", "items": { "type": "string" } },
    "tier":            { "enum": ["T0","T1","T2"] },
    "tags":            { "type": "array", "items": { "type": "string" } }
  },
  "additionalProperties": false
}
```

### 3.2 Evidence

```json
{
  "$id": "https://dsr/claude/schemas/evidence.schema.json",
  "type": "object",
  "required": ["kind"],
  "properties": {
    "kind":        { "enum": ["file_range","symbol","pattern_match","diff_hunk","benchmark","test_result","external_ref"] },
    "file":        { "type": "string" },
    "line_start":  { "type": "integer" },
    "line_end":    { "type": "integer" },
    "excerpt":     { "type": "string", "maxLength": 2048 },
    "ref":         { "type": "string" }
  },
  "additionalProperties": false
}
```

### 3.3 Conflict

```json
{
  "$id": "https://dsr/claude/schemas/conflict.schema.json",
  "type": "object",
  "required": ["id","finding_ids","kind","resolution"],
  "properties": {
    "id":          { "type": "string" },
    "finding_ids": { "type": "array", "minItems": 2, "items": { "type": "string" } },
    "kind":        { "enum": ["same_target_opposing","tier_escalation","priority_tie","undecidable"] },
    "resolution":  {
      "type": "object",
      "required": ["winner","applied_rule","trace"],
      "properties": {
        "winner":       { "type": "string" },
        "applied_rule": { "type": "string" },
        "trace":        { "type": "array", "items": { "type": "string" } }
      }
    }
  }
}
```

### 3.4 Decision

```json
{
  "$id": "https://dsr/claude/schemas/decision.schema.json",
  "type": "object",
  "required": ["outcome","finding_ids","conflicts","produced_at","inputs_hash"],
  "properties": {
    "outcome":      { "enum": ["APPROVE","CONDITIONAL_APPROVE","REJECT"] },
    "finding_ids":  { "type": "array", "items": { "type": "string" } },
    "conditions":   { "type": "array", "items": { "type": "string" } },
    "conflicts":    { "type": "array", "items": { "$ref": "conflict.schema.json" } },
    "justification":{ "type": "array", "items": { "type": "string" } },
    "produced_at":  { "type": "string", "format": "date-time" },
    "inputs_hash":  { "type": "string" }
  }
}
```

### 3.5 Outcome

Decision + presentation metadata. `signal-processor` output.

```json
{
  "$id": "https://dsr/claude/schemas/outcome.schema.json",
  "allOf": [
    { "$ref": "decision.schema.json" },
    { "type": "object", "properties": {
        "grouped_findings": { "type": "array" },
        "annotations":      { "type": "array", "items": { "$ref": "annotation.schema.json" } },
        "render_order":     { "type": "array", "items": { "type": "string" } }
    }}
  ]
}
```

### 3.6 Annotation (memory read output)

```json
{
  "$id": "https://dsr/claude/schemas/annotation.schema.json",
  "type": "object",
  "required": ["finding_id","pattern_id","signal"],
  "properties": {
    "finding_id":  { "type": "string" },
    "pattern_id":  { "type": "string" },
    "signal":      { "type": "number", "minimum": 0.5, "maximum": 2.0 },
    "note":        { "type": "string", "maxLength": 256 },
    "source":      { "const": "memory/patterns.json" }
  }
}
```

`signal` is a bounded multiplier affecting row order only, never outcomes.

### 3.7 ChangeSet (input to orchestrator)

```json
{
  "$id": "https://dsr/claude/schemas/change-set.schema.json",
  "required": ["id","files"],
  "properties": {
    "id":      { "type": "string" },
    "source":  { "enum": ["session","pr","cli"] },
    "base":    { "type": "string" },
    "head":    { "type": "string" },
    "files":   {
      "type": "array",
      "items": {
        "type": "object",
        "required": ["path","status"],
        "properties": {
          "path":    { "type": "string" },
          "status":  { "enum": ["added","modified","deleted","renamed"] },
          "hunks":   { "type": "array" },
          "symbols": { "type": "array" }
        }
      }
    },
    "metadata":{ "type": "object" }
  }
}
```

### 3.8 Rule IDs (mandatory, resolves R3)

Every skill declares its rules in frontmatter. IDs pattern: `<AREA>-<N>`.
Example: `GOV-DDE-01` for `governance/dependency-direction-enforcer` rule 1.
The manifest generator fails if any skill omits rule IDs.

---

## 4. Execution Flow

### 4.1 End-to-end pipeline

```
ChangeSet
    │
    ▼
[1] OrchestratorAgent.plan(change)           ← reads skills.manifest.json
    │                                          ← filters skills by triggers
    │                                          ← returns Plan = {Agent → Skill[]}
    ▼
[2] dispatch in parallel:                    ← each sub-Agent runs independently
       GovernanceEnforcer(change, skills1) → Finding[]   (Phase 1)
       ArchitectureImprover(change, skills2) → Finding[] (Phase 2)
       Validator(change, skills3) → Finding[]            (Phase 3)
       TestingAuditor(change, skills4) → Finding[]       (Phase 3)
       EvolutionPlanner(change, skills5) → Finding[]     (Phase 4)
    │
    ▼
[3] schema-validate every Finding            ← reject run if any invalid
    │
    ▼
[4] arbitrator.resolve(findings) → {findings, conflicts}
    │                                          ← deterministic; see §4.3
    ▼
[5] decisionEngine.reduce(findings, conflicts) → Decision
    │                                          ← deterministic; see §4.4
    ▼
[6] memory.annotate(findings) → annotations (read-only)
    │
    ▼
[7] signalProcessor.present(decision, findings, annotations) → Outcome
    │                                          ← passive; sort/group only
    ▼
[8] telemetry.emit("evaluation.completed", outcome)
    │
    ▼
Outcome returned to caller (human session or CI)
```

### 4.2 Where determinism lives

| Step | Determinism | Guarantee |
|---|---|---|
| 1. Plan | Deterministic (manifest + triggers → skills) | Same change → same skill set |
| 2. Skill runs (LLM) | **Non-deterministic** | Acknowledged; bounded by schema |
| 3. Validation | Deterministic | JSON Schema |
| 4. Arbitrator | **Deterministic** | Pure fn; tested |
| 5. Decision | **Deterministic** | Pure fn; tested |
| 6. Annotate | Deterministic | Pure read |
| 7. Present | Deterministic | Pure sort/group |
| 8. Telemetry | Deterministic | Append-only |

Non-determinism is *contained to step 2* and bounded by schema validation.
Two runs may produce different `Finding[]` but the reduction is identical.

### 4.3 Arbitrator algorithm (pseudocode)

```ts
function arbitrate(findings: Finding[]): { findings: Finding[], conflicts: Conflict[] } {
  const groups = groupBy(findings, f => `${f.target.file}:${f.target.symbol ?? ''}`);
  const conflicts: Conflict[] = [];

  for (const group of groups) {
    // Step 1: governance REJECT absorbs same-target PROPOSEs.
    const govReject = group.find(f => f.skill.startsWith('governance/') && f.decision === 'REJECT');
    if (govReject) {
      const absorbed = group.filter(f => f.id !== govReject.id && f.decision === 'PROPOSE');
      if (absorbed.length) {
        conflicts.push(mkConflict(group, govReject, 'same_target_opposing', 'J.Step3.absolute_veto'));
      }
      removeAll(findings, absorbed);
      continue;
    }
    // Step 2: tier escalation — T0 REQUIRE outranks T1 PROPOSE on same target.
    // Step 3: priority order D: correctness > compat > consistency > perf > AI-usability > ergonomics.
    // Step 4: if still tied → emit `undecidable` conflict with mandatory human flag.
  }
  return { findings, conflicts };
}
```

The algorithm is a *finite decision tree over labeled findings*. It
terminates. It is tested with fixtures derived from the review's §F5
examples (over-engineering-guard vs system-simplifier).

### 4.4 Decision reducer

```ts
function reduce(findings: Finding[], conflicts: Conflict[]): Decision {
  if (findings.some(f => f.decision === 'REJECT'))
    return mk('REJECT', findings, conflicts);

  const requires = findings.filter(f => f.decision === 'REQUIRE');
  if (requires.length)
    return mk('CONDITIONAL_APPROVE', findings, conflicts, requires.map(r => r.rationale));

  return mk('APPROVE', findings, conflicts);
}
```

That is the entire decision function. No thresholds, no scores, no memory.
This is the **Non-Consumption Invariant** made executable.

### 4.5 Passive vs active phases

- **Active** (affects Outcome): steps 2–5.
- **Passive** (never affects Outcome): steps 6–8.
- Memory annotations contribute **only** to render order in step 7.
- The multiset of `{decision, finding_id}` pairs produced in step 5 is
  required to be invariant under removal of `.claude/runtime/`,
  `.claude/memory/`, and `.claude/telemetry/`. This is verified by a test.

---

## 5. Skill System Redesign

### 5.1 New skill file format

Each skill becomes a **callable unit** with machine contract.

```markdown
---
name: governance/dependency-direction-enforcer
version: 1.2.0
area: governance
phase: 1
veto: absolute
tier: T0
triggers:
  files:
    - "src/**/*.cs"
  changes: ["added","modified"]
  excludes:
    - "tests/**"
rules:
  - id: GOV-DDE-01
    summary: Infrastructure must not be referenced from Application.
  - id: GOV-DDE-02
    summary: Persistence.Abstractions must not reference Domain.Specifications internals.
emits:
  decision: ["REJECT","REQUIRE","INFORM"]
delegations: []
depends_on: []
---

# Body (LLM prompt; unchanged prose allowed below)
```

Frontmatter is validated. Body is the LLM prompt. This is the **only**
format change required of every existing skill — the rest (prose body)
stays.

### 5.2 Skill manifest (generated)

`.claude/skills.manifest.json` is generated by a tool and committed.

```json
{
  "schema_version": "1.0.0",
  "generated_at": "2026-04-20T00:00:00Z",
  "skills": [
    {
      "name": "governance/dependency-direction-enforcer",
      "path": ".claude/skills/governance/dependency-direction-enforcer.md",
      "hash": "sha256:...",
      "version": "1.2.0",
      "area": "governance",
      "phase": 1,
      "veto": "absolute",
      "tier": "T0",
      "triggers": { "files": ["src/**/*.cs"], "changes": ["added","modified"] },
      "rules": [{ "id": "GOV-DDE-01" }, { "id": "GOV-DDE-02" }]
    }
    // ... one entry per skill
  ],
  "areas": {
    "governance": 5, "architecture": 4, "api-contract": 2,
    "persistence": 3, "performance": 2, "distributed-systems": 2,
    "observability": 1, "ai-usability": 2, "evolution": 2, "testing": 8
  },
  "totals": { "skills": 31, "areas": 10 }
}
```

The constitution's `(N skills, M areas)` literal is **deleted** and replaced
by a generated snippet that reads `totals` from the manifest.

### 5.3 Skill output contract

Every skill run returns `Finding[]`. Violations by a skill are detected at
schema-validation time and fail the run. A skill that emits no finding
returns `[]` — explicit silence.

### 5.4 Lifecycle

1. **Author** writes skill with frontmatter + rules.
2. **Regenerate manifest** (CI gate fails if drift).
3. **Meta-tests** assert: every rule ID cited in the constitution is
   emitted by some skill; every constitutional clause has at least one
   enforcing skill (G11 gap closed).
4. **Version bump** on any change to frontmatter, rules, or behavioral
   body — not on typos in prose.
5. **Deprecation** follows the framework's own deprecation pipeline
   (`DEPRECATIONS.md`).

### 5.5 Skill consolidations required by the review

- **`evolution/api-currency-verifier`**: split into `api-currency-verifier.static` (deterministic, default, reads pre-warmed cache) and `api-currency-verifier.web` (opt-in, advisory).
- **`performance/cache-correctness` ∩ `performance/compiled-query-stability`**: explicit precedence — `compiled-query-stability` wins on compiled-spec cache; `cache-correctness` owns TTL/invalidation. Declared in each skill's frontmatter `depends_on`.
- **`governance/over-engineering-guard` ↔ `architecture/system-simplifier`**: unchanged bodies; arbitrator §4.3 Step 1 resolves the conflict (governance REJECT absorbs architecture PROPOSE on same target).
- **`distributed-systems/event-contract-stability` ↔ `failure-mode-validator`**: idempotency of EDA → owned by `event-contract-stability`; retry/failure injection → owned by `failure-mode-validator`. Tiebreaker in frontmatter.

### 5.6 Constitutional coverage

A new skill **`governance/clause-coverage-verifier`** generates a matrix
of constitutional clauses × enforcing skills. Clauses without coverage
produce a `PROPOSE` finding against the constitution itself. Closes G11.

---

## 6. Runtime Transformation

### 6.1 Mapping spec → code

| Spec file (current, prose) | Becomes (new) | Deletion? |
|---|---|---|
| `runtime/decision-engine.md` (193 L) | `.claude/runtime/lib/decision-engine.ts` (~80 L) + `decision-engine.test.ts` | Spec reduced to README (~40 L) |
| `runtime/scoring-model.md` (255 L) | `.claude/runtime/lib/scoring.ts` (~40 L) | Spec reduced to docstring |
| `runtime/signal-processing.md` (345 L) | `.claude/runtime/lib/signal-processor.ts` (~120 L) | Spec reduced to README |
| `runtime/conflict-resolution.md` | **Deleted** — replaced by `arbitrator.ts` + `arbitrator.test.ts` | Yes |
| `runtime/orchestration.md` | `.claude/runtime/lib/orchestrator.ts` | Spec reduced |
| `runtime/hooks-intent.md` | Actual hooks in `.claude/settings.json` | Yes |

### 6.2 What stays declarative

- Skill bodies (LLM prompts).
- Agent definition files (under `.claude/agents/`).
- Constitution (`CLAUDE.md`) — trimmed; inventory moved to manifest.
- JSON schemas.
- Triggers in skill frontmatter.

### 6.3 What is removed entirely

- `conflict-resolution.md` — arbitrator is code.
- `memory/write-safety.md` sections C, S, P, V, X, R, A, G, U (~1000 L).
- `memory/actor-registry*`, `authorization-policy*`, `authorization-token*`, `write-intent*`, `snapshot-descriptor*`, `write-log-entry*` (7 schemas + 1 data file).
- Any `(23 skills, 9 areas)` literal in prose.
- Plaintext secrets (settings.json).

### 6.4 Runtime library layout

```
.claude/runtime/
  lib/
    types.ts                 // Finding, Decision, Outcome, etc.
    arbitrator.ts            // pure
    decision-engine.ts       // pure
    signal-processor.ts      // pure
    scoring.ts               // pure
    orchestrator.ts          // glue; calls agents via Claude Agent SDK or similar
    manifest.ts              // load + validate skills.manifest.json
    validate.ts              // JSON Schema gate
  hooks/
    post-tool-use.ts         // telemetry emit
    session-end.ts           // telemetry flush
  tests/
    arbitrator.test.ts
    decision-engine.test.ts
    signal-processor.test.ts
    meta-invariants.test.ts  // multiset invariant, non-consumption, etc.
```

Language choice: **TypeScript** (Node runtime). Rationale: (a) Claude Agent
SDK has first-class TS support; (b) GitHub Actions fits; (c) zero compile
toolchain vs .NET for the Claude tree. Alternative: Python — acceptable;
**not** C# (would couple meta-system to framework-under-governance).

---

## 7. Memory & Telemetry Design

### 7.1 Memory MVP

**Single file**: `.claude/memory/patterns.json`.
**Single schema**: `.claude/memory/pattern.schema.json`.
**Read path**: Memory Agent loads file, returns `Annotation[]` for matched patterns.
**Write path**: explicit CLI or hook; append-only, one entry per accepted finding.
**Bounded signal**: `[0.5, 2.0]` multiplier on render order only.
**Retention**: file truncated at 500 entries (FIFO).

```json
{
  "schema_version": "1.0.0",
  "patterns": [
    {
      "id": "pat_abc123",
      "finding_rule_id": "GOV-DDE-01",
      "target_hint": "src/Dsr.Architecture.Application/**",
      "observed_count": 3,
      "last_seen": "2026-04-20T12:00:00Z",
      "disposition": "accepted|dismissed",
      "signal": 1.2,
      "note": "Recurring in Application layer; maintainer dismissed twice."
    }
  ]
}
```

### 7.2 What leaves memory

Deleted (from the current `.claude/memory/`):
- `actor-registry.json` + schema
- `authorization-policy.json` + schema
- `authorization-token.schema.json`
- `snapshot-descriptor.schema.json`
- `write-intent.schema.json`
- `write-log-entry.schema.json`
- `write-safety.md` sections outside W/T/I-MVP
- `lifecycle.md` (folded into a 30-line README)

Keep: `patterns.json`, `pattern.schema.json`, a ~40-line `README.md`
documenting read/write, the signal multiplier, the retention policy.

### 7.3 Write invariants (bounded)

Surviving from the 139: **W1–W6** (atomic write, no partial state, signal
bounded, retention enforced, schema-valid on write, no writer on decision
path) and **T1–T2** (transactional append, recovery on crash). Total: 8,
not 139.

### 7.4 Telemetry

**Sink**: `.claude/telemetry/events.jsonl` (append-only, local).
**Emitter**: hooks in `settings.json` calling `hooks/post-tool-use.ts` and `hooks/session-end.ts`.
**Schema**: `.claude/schemas/event.schema.json`.
**Events** (minimal set):

| Event | When | Payload highlights |
|---|---|---|
| `evaluation.started` | Orchestrator begins | `{ change_id, skills_planned }` |
| `skill.invoked` | Per skill call | `{ skill, agent, duration_ms }` |
| `skill.emitted` | Per finding | `{ skill, rule_id, decision, severity }` |
| `arbitration.conflict` | On conflict | `{ kind, winner, applied_rule }` |
| `evaluation.completed` | End | `{ outcome, findings_count, conflicts_count, duration_ms }` |
| `hook.error` | On hook fail | `{ hook, error }` |

**Size cap**: 10 MB; rotate to `events.YYYY-MM-DD.jsonl`.
**Never read by decision path.** Read by evolution planner on explicit
invocation only.

### 7.5 Feedback loop

Simple and bounded:
1. User accepts/dismisses a finding via CLI.
2. CLI appends to `patterns.json` (accept → signal 1.2; dismiss → signal 0.8).
3. Next evaluation: render order reflects signal.
4. Outcomes do not change.

If in six months the signal is never used, **delete the memory layer**.
Burden of proof on the feature, not on the maintainer.

---

## 8. Security Model

### 8.1 Immediate actions (Day 0)

1. **Revoke** the OpenRouter token currently in `.claude/settings.json`.
2. **Rotate** to a new token.
3. `git filter-repo --replace-text` or equivalent to purge the token from history.
4. Add `.claude/settings.json` to `.gitignore`.
5. Create `.claude/settings.example.json` with placeholder.
6. Document secret location: `$HOME/.config/claude/dsr-architecture.env`.

### 8.2 Settings structure (new)

```
.claude/
  settings.example.json         # committed, no secrets
  settings.json                 # gitignored, local
  settings.local.json           # gitignored (permission allow-list)
```

`settings.example.json`:
```json
{
  "model": "claude-opus-4-6",
  "env": {
    "ANTHROPIC_AUTH_TOKEN_REF": "$CLAUDE_DSR_TOKEN"
  },
  "hooks": {
    "PostToolUse": [{ "script": ".claude/runtime/hooks/post-tool-use.ts" }],
    "SessionEnd": [{ "script": ".claude/runtime/hooks/session-end.ts" }]
  }
}
```

### 8.3 Tool access model per agent

| Agent | Read | Grep | Glob | Bash | Write | Edit | WebFetch | WebSearch |
|---|---|---|---|---|---|---|---|---|
| Orchestrator | ✓ | ✓ | ✓ | ✗ | ✗ | ✗ | ✗ | ✗ |
| Governance Enforcer | ✓ | ✓ | ✓ | ✗ | ✗ | ✗ | ✗ | ✗ |
| Validator | ✓ | ✓ | ✓ | ✗ | ✗ | ✗ | ✗ | ✗ |
| Architecture Improver | ✓ | ✓ | ✓ | ✗ | ✗ | ✗ | ✗ | ✗ |
| Testing Auditor | ✓ | ✓ | ✓ | **dotnet test only** | ✗ | ✗ | ✗ | ✗ |
| Evolution Planner (static) | ✓ | ✓ | ✓ | ✗ | ✗ | ✗ | ✗ | ✗ |
| Evolution Planner (web) | ✓ | ✓ | ✓ | ✗ | ✗ | ✗ | **budget=5** | **budget=5** |
| Memory Agent | ✓ | ✗ | ✗ | ✗ | **patterns.json only** | ✗ | ✗ | ✗ |
| Telemetry Emitter | ✗ | ✗ | ✗ | ✗ | **events.jsonl only** | ✗ | ✗ | ✗ |

Enforced via `settings.json` `permissions.allow` blocks, one per agent role.

### 8.4 Secret rotation cadence

- OpenRouter/Anthropic tokens: rotate quarterly.
- Web agent credentials (future): workload-identity; no static tokens.
- Audit: quarterly grep of repo for key patterns (`sk-`, `or-`, `xoxb-`).

---

## 9. Migration Plan (Phased)

Each phase has: **Build**, **Remove**, **Outcome**, **Meta-test that proves the phase is done**.

### Phase 1 — Stabilization (1–2 days)

**Build**
- Secrets contract (`.env`, `settings.example.json`, `.gitignore` updates).
- `skills.manifest.json` generator (`tools/generate-manifest.{ts,js}`).
- Replace `(23 skills, 9 areas)` literal in `CLAUDE.md` §J with a
  reference to `skills.manifest.json` + a generated table block.
- One-line fix: §K7 and §J reconciled via the generated table.
- `governance/concurrency-safety` added to the §D.1 Tier 0 mapping.

**Remove**
- Plaintext token in `.claude/settings.json`.
- Hardcoded skill count in constitution.

**Outcome** — The constitution tells the truth again. Credentials are out.
A generator produces the inventory.

**Meta-test** — `tests/meta/manifest-matches-fs.test.ts`: fails if
`skills.manifest.json` disagrees with `.claude/skills/**`.

### Phase 2 — Foundations (3–5 days)

**Build**
- `.claude/schemas/*.json` — Finding, Evidence, Conflict, Decision, Outcome, Annotation, ChangeSet, Event.
- `.claude/runtime/lib/types.ts` + `validate.ts` (Ajv or equivalent).
- `.claude/runtime/lib/arbitrator.ts` + tests (fixtures from §F5).
- `.claude/runtime/lib/decision-engine.ts` + tests.
- `.claude/runtime/lib/signal-processor.ts` + tests.
- `.claude/runtime/lib/scoring.ts` + tests.
- Frontmatter validator for skills; CI gate.
- Add `rules:` block to every skill (31 edits; rule IDs `AREA-SLUG-NN`).

**Remove**
- `runtime/conflict-resolution.md` (replaced by code).
- Prose-only versions of decision-engine/scoring/signal-processing specs
  (keep README-sized stubs referencing code).

**Outcome** — Deterministic reduction exists as code. Every skill has
machine-readable frontmatter. Schemas are committed.

**Meta-tests**
- `decision-engine.test.ts` — reduces known `Finding[]` fixtures to known `Decision`.
- `arbitrator.test.ts` — resolves the 6 canonical conflict cases.
- `meta-invariants.test.ts` — multiset invariant (presence vs absence of runtime layer produces identical `Decision`).

### Phase 3 — Agentization (5–8 days)

**Build**
- `.claude/agents/<name>.md` for the 8 agents defined in §2.
- `orchestrator.ts` wiring: loads manifest, plans, dispatches (via Agent SDK sub-agents), collects, reduces.
- Routing layer: `orchestrator` filters skills by `triggers.files` against ChangeSet.
- Convert **at least one skill per area** to emit `Finding[]` via the new format end-to-end. Demonstrates contract.
- CLI: `claude-dsr evaluate <diff-file>` → Outcome JSON.

**Remove**
- `memory/write-safety.md` sections C, S, P, V, X, R, A, G, U.
- `memory/actor-registry*`, `authorization-policy*`, `authorization-token*`, `write-intent*`, `snapshot-descriptor*`, `write-log-entry*`.
- `memory/lifecycle.md` (replaced by 40-line README).
- `hooks-intent.md` once actual hooks exist.

**Outcome** — An evaluation runs end-to-end: ChangeSet → Outcome. At least
one skill per area demonstrates the full contract.

**Meta-tests**
- `routing.test.ts` — skills trigger on declared file patterns only.
- `agent-contract.test.ts` — every agent emits schema-valid outputs.
- `coverage.test.ts` — every constitutional clause referenced in §C/§E has at least one skill.

### Phase 4 — Optimization (ongoing)

**Build**
- Convert remaining skills to the new frontmatter/rules format.
- Install hooks (`PostToolUse`, `SessionEnd`) writing `events.jsonl`.
- Memory MVP write path via CLI (accept/dismiss).
- `evolution/api-currency-verifier.static` + pre-warmed cache; `.web` opt-in.
- Move `docs/Claude/Diffs*`, `ExecutionLog*`, `SafetySummary*`, `GeneratedFiles*` into `docs/Claude/sessions/` (preserve history; declutter spec area).
- Versioning policy: every skill/schema/agent carries `version`; CI drift check.

**Remove**
- Any remaining prose safety theater.
- `docs/Wiki/` references in §I if the wiki is not present; replace with
  pointer to actual audit files.

**Outcome** — Fully observable, versioned, testable governance runtime.
Evolution score 8/10.

**Meta-tests**
- `telemetry-shape.test.ts` — events conform to schema.
- `version-drift.test.ts` — manifest + skills + constitution version pointers agree.
- `static-currency-cache.test.ts` — static verifier works with network disabled.

---

## 10. Key Design Decisions & Trade-offs

Each decision is stated, justified, and its counterfactual noted.

### D1. Arbitrator and Decision Engine are pure functions, not agents
**Decision.** Pure TypeScript functions.
**Why.** Determinism is the core property. LLMs are non-deterministic.
**Trade-off.** Harder to change by prose edit; must write code to evolve.
Acceptable — evolution of core logic deserves code review.
**Counterfactual.** If kept as an LLM agent: we reproduce F5 forever.

### D2. 8 agents, not 12+
**Decision.** Collapse Constitution/Conflict/Decision/Signal into Orchestrator + pure fns.
**Why.** Avoid ceremony. An agent is justified when bounded interpretive
work exists. Reduction is not interpretive.
**Trade-off.** Less symmetry with the review's 8-slot list; the review
itself says "you may redefine".

### D3. TypeScript for runtime
**Decision.** Node + TS for `.claude/runtime/lib/`.
**Why.** Native fit for Claude Agent SDK; trivial CI; no .NET coupling to
the framework being governed.
**Trade-off.** Adds a second language to the repo. Contained to `.claude/`.
**Counterfactual.** Python is viable; C# would couple meta to subject.

### D4. Memory MVP is one JSON file
**Decision.** `patterns.json`, no RBAC, no tokens, no snapshots.
**Why.** Single-actor reality; bounded signal; burden of proof on future growth.
**Trade-off.** If this ever grows to multi-actor, we rebuild. Accepted.

### D5. Telemetry is local JSONL, not a service
**Decision.** Append to `.claude/telemetry/events.jsonl`.
**Why.** Cheap, observable, grep-able, zero infra.
**Trade-off.** No distributed aggregation. Fine for the local profile; CI
can upload artifacts; distributed profile adds a sink adapter.

### D6. Skills keep prose bodies; only frontmatter hardens
**Decision.** Body is the LLM prompt; frontmatter is the contract.
**Why.** Preserve existing authoring investment. Change the seams, not the content.
**Trade-off.** Skill *interpretation* remains non-deterministic (bounded
by schema-validated output).

### D7. Web-augmented skills are opt-in
**Decision.** `evolution/api-currency-verifier.web` is non-default.
**Why.** Network is a determinism hazard and an SPoF (H3).
**Trade-off.** Static verifier needs pre-warmed cache; we commit that cost.

### D8. Delete, don't deprecate, the RBAC memory stack
**Decision.** Remove `actor-registry*`, `authorization-*`, signed tokens,
write-intent, snapshots, write-log.
**Why.** Multi-actor is unused and speculative.
**Trade-off.** Future multi-actor work restarts from zero. The current
system is also zero — deleting costs nothing we have today.

### D9. Constitution remains the source of authority; inventory moves to data
**Decision.** `CLAUDE.md` keeps §A–§D, §H, §I. Inventory tables become
`include:` blocks fed by `skills.manifest.json` and `debt.json`.
**Why.** Authority stays in prose; facts live in data. Drift is mechanical
to catch.
**Trade-off.** A generation step is required on every skill change. CI-enforced.

### D10. Testing subsystem (§K) folds into §D.1 dimensions
**Decision.** Tier 0/1/2 annotated with **scope** (production/test/both),
not duplicated.
**Why.** Remove the graft. One tier model, two scopes.
**Trade-off.** One-time constitution edit; after that, maintenance halves.

### D11. Non-Consumption Invariant is a test, not a claim
**Decision.** `meta-invariants.test.ts` computes decisions twice — once
with memory/telemetry present, once with them empty — and asserts multiset
equality.
**Why.** Moves the invariant from prose to verifiable property.
**Trade-off.** Adds a test cost on every CI run. Acceptable.

### D12. Anti-overengineering ratchet
**Decision.** Every new abstraction introduced by this plan must justify
against §H of CLAUDE.md (Remove / Merge / Reuse / Add). This plan already
removes more than it adds: ~1400 lines of prose deleted; ~600 lines of
code added; net negative surface.
**Why.** The review's dominant critique was spec bloat. The cure must not
recapitulate the disease.
**Trade-off.** Some elegance is lost (RBAC, snapshots, etc.). That's the point.

---

## Appendix A — Deliverables index

Concrete artifacts created or modified by this plan. This is the checklist.

**Created**
- `.claude/schemas/finding.schema.json`
- `.claude/schemas/evidence.schema.json`
- `.claude/schemas/conflict.schema.json`
- `.claude/schemas/decision.schema.json`
- `.claude/schemas/outcome.schema.json`
- `.claude/schemas/annotation.schema.json`
- `.claude/schemas/change-set.schema.json`
- `.claude/schemas/event.schema.json`
- `.claude/schemas/skill-manifest.schema.json`
- `.claude/schemas/agent-manifest.schema.json`
- `.claude/runtime/lib/types.ts`
- `.claude/runtime/lib/validate.ts`
- `.claude/runtime/lib/arbitrator.ts`
- `.claude/runtime/lib/decision-engine.ts`
- `.claude/runtime/lib/signal-processor.ts`
- `.claude/runtime/lib/scoring.ts`
- `.claude/runtime/lib/orchestrator.ts`
- `.claude/runtime/lib/manifest.ts`
- `.claude/runtime/hooks/post-tool-use.ts`
- `.claude/runtime/hooks/session-end.ts`
- `.claude/runtime/tests/*.test.ts`
- `.claude/agents/orchestrator.md`
- `.claude/agents/governance-enforcer.md`
- `.claude/agents/validator.md`
- `.claude/agents/architecture-improver.md`
- `.claude/agents/testing-auditor.md`
- `.claude/agents/evolution-planner.md`
- `.claude/agents/memory-agent.md`
- `.claude/agents/telemetry-emitter.md`
- `.claude/skills.manifest.json` (generated)
- `.claude/settings.example.json`
- `tools/generate-manifest.ts`
- `.claude/memory/pattern.schema.json`
- `.claude/telemetry/events.jsonl` (append-only sink; gitignored)

**Modified**
- `CLAUDE.md` §J (inventory → generated), §D.1 (concurrency-safety added; scope annotations), §K (folded scopes into §D.1), §I (wiki refs verified or removed), Runtime Passive Mode (points at code, not prose).
- All 31 skill files (add `rules:` frontmatter + rule IDs; no body changes required).
- `.gitignore` (add `.claude/settings.json`, `.claude/settings.local.json`, `.claude/telemetry/events*.jsonl`).

**Deleted**
- `.claude/runtime/conflict-resolution.md`
- `.claude/memory/write-safety.md` (kept as ~80-line stub with W/T/I only)
- `.claude/memory/lifecycle.md` (replaced by `README.md`)
- `.claude/memory/actor-registry.json` + schema
- `.claude/memory/authorization-policy.json` + schema
- `.claude/memory/authorization-token.schema.json`
- `.claude/memory/snapshot-descriptor.schema.json`
- `.claude/memory/write-intent.schema.json`
- `.claude/memory/write-log-entry.schema.json`
- Plaintext secrets in `.claude/settings.json` (token rotated and purged from history)
- `docs/Claude/Diffs[1-6].md`, `ExecutionLog[1-6].md`, `SafetySummary[1-6].md`, `GeneratedFiles[1-6].md` (moved to `docs/Claude/sessions/`)

---

## Appendix B — Review-finding → Plan-action traceability

| Review finding | Addressed by |
|---|---|
| F1 skill count drift | §5.2 manifest + §9 Phase 1 generator |
| F2 leaked credentials | §8.1 + §9 Phase 1 |
| F3 prose-only runtime | §6 + §9 Phase 2 |
| F4 no canonical Finding | §3 + §9 Phase 2 |
| F5 undecidable conflict | §4.3 arbitrator + §5.5 + §9 Phase 2 |
| F6 write-safety bloat | §7.2–7.3 + §9 Phase 3 |
| H1 output fragmentation | §3.1 + §5.3 |
| H2 judgment skills | Bounded via Finding schema; rule IDs |
| H3 api-currency SPoF | §5.5 split + §9 Phase 4 |
| H4 distributed-systems overlap | §5.5 tiebreaker |
| H5 Tier 0 mapping incomplete | §9 Phase 1 edit |
| R1 non-consumption unguarded | D11 meta-test |
| R2 scoring no fixtures | §6.1 tests |
| R3 no rule_id | §3.8 + §5.1 |
| R4 orchestration phases inert | §6.1 code |
| R5 conflict-resolution circular | Deleted; replaced by `arbitrator.ts` |
| M1 empty patterns | Acceptable baseline for MVP |
| M2–M4 memory ceremony | §7.2 deletions |
| T1–T2 telemetry prose | §7.4 hooks |
| C1 drift | §5.2 generator |
| C2 identity vs autonomy | Clarified by agent boundaries (§2.3) |
| C3 wiki refs | §9 Phase 4 verification |
| C4 debt hardcoded | Moved to `debt.json` |
| C5 testing graft | §9 Phase 4 fold into §D.1 |
| G1–G12 systemic gaps | Covered across §3–§7; closed by Phase 3 meta-tests |

---

*End of transformation plan. Implementation begins at Phase 1, task 1
(revoke the token).*
