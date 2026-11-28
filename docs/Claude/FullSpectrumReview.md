# Full-Spectrum Review — Claude Environment of DSR.Architecture

**Audience:** AI system designer responsible for evolving this environment into a next-generation, AI-first agent platform.
**Scope:** `/CLAUDE.md` and the entire `/.claude/` tree (skills, runtime, memory, telemetry, settings).
**Stance:** Brutal, non-generic, machine-consumable diagnostic. No solutions, only directions.
**Date of review:** 2026-04-20.

---

## 0. Inventory (factual baseline)

| Artifact | Count / Size | Notes |
|---|---|---|
| `CLAUDE.md` | 688 lines, 16 sections (A–K + Runtime stubs) | Constitution. Internally inconsistent (see §4-F1). |
| `.claude/skills/**` | 31 skills, 10 concern areas | CLAUDE.md §J still claims "23 skills, 9 areas". |
| `.claude/runtime/**` | 6 specification files (~1.2k lines) | Pure prose; zero executable artifacts. |
| `.claude/memory/**` | 2 prose docs + 7 JSON schemas + `patterns.json` | `patterns.json` content not validated; schemas oversized for a 1-actor repo. |
| `.claude/telemetry/**` | 3 specification files | No emitter. No transport. No hooks wired. |
| `.claude/settings.json` | 8 lines | **Contains a hardcoded OpenRouter API key in plaintext** (CRITICAL). |
| `.claude/settings.local.json` | ~280 lines | Permission allow-list for Bash/find/grep — leaks intent of past sessions. |
| Hooks installed | 0 | `hooks-intent.md` is aspirational. |
| Skills with decision-emitting code | 0 | All skills are markdown for an LLM to interpret. |
| Decision engine implementation | 0 lines of code | Pure spec. |

---

## 1. EXECUTIVE SUMMARY

- **Architectural maturity (design): 8 / 10.** The constitution and skill model are unusually well-thought-out for a personal framework repo: tiered enforcement, conflict-resolution protocol, three-pillar separation, removal-bias rule, and a normative passive mode. The vocabulary is precise and the boundaries are explicit.
- **Operational maturity (execution): 2 / 10.** Almost nothing in `.claude/runtime/`, `.claude/memory/`, or `.claude/telemetry/` actually runs. There is no decision engine, no signal processor, no telemetry emitter, no hook, no validator, no test fixture, no CI gate, no agent. Every "MUST" is a request to a future LLM session.
- **AI-readiness: 4 / 10.** Skills are LLM prompts with implicit semantics, not machine-decodable rules. Output schemas vary per skill. There is no canonical `Finding` JSON. Determinism is high in the *constitution* (tiered tables, priority lists) and low in the *skills* (judgment-heavy prose). Two runs of the same skill on the same diff will diverge.
- **One-paragraph diagnosis.** This is a *constitutionally rigorous, operationally inert* governance system. It is engineered as if it would orchestrate real agents, but ships as authoritative prose for a single LLM session to follow on its honour. The design conflates **design specs** with **executable contracts**, and `write-safety.md` (1300 lines, 139 invariants, 0 enforcement) is the exemplar. Evolving this to support specialized AI agents requires inverting the build: stop adding spec, start emitting structured data, validate the multiset invariants the docs already promise.

### Top 5 Risks

1. **Specification theater.** The system documents what should happen as if it were happening. Future agents reading this will assume facilities (decision engine, scoring, memory write path, telemetry events) that do not exist. Hallucinated reliance on absent systems is the dominant failure mode.
2. **Output schema fragmentation.** No two skills produce the same finding shape. Aggregation, conflict resolution, and routing across skills cannot be automated. A multi-agent successor system has nothing to consume.
3. **Conflict resolution is unenforceable.** CLAUDE.md §J Step 4 mandates "Claude MUST choose ONE outcome", but the priority order produces ambiguous answers in real cases (`over-engineering-guard` REJECT vs `system-simplifier` PROPOSE; identity-of-Claude split between A.6 "actively improve" and A "default autonomy: medium-low"). No arbitrator skill exists.
4. **Leaked credentials in repo.** `.claude/settings.json` has a plaintext OpenRouter token. This is a real, classified security incident regardless of the system's design quality.
5. **Drift between constitution and reality.** §J declares 23/9; reality is 31/10. §K was added later but §J was not updated. The constitution is no longer the source of truth — it is a stale authority.

---

## 2. ARCHITECTURE SCORECARD

| Dimension | Score | Justification |
|---|---|---|
| **Modularity** | 7 / 10 | Clean separation of concerns by directory (skills/runtime/memory/telemetry). Within skills: 10 areas with clear topical boundaries. Loses 3 points for cross-skill coupling without contracts (delegations are by name, not interface) and overlapping concerns (cache-correctness ↔ compiled-query-stability; over-engineering-guard ↔ system-simplifier). |
| **Semantic clarity** | 6 / 10 | Constitution vocabulary is sharp (T0/T1/T2, REJECT/REQUIRE/PROPOSE, multiset invariant). Individual skills are imprecise: terms like "concrete problem", "speculative", "reasonable", "incidental divergence" are interpretive, not algorithmic. |
| **Determinism (AI)** | 4 / 10 | Constitution: 8/10. Skills: 3/10. Runtime spec: 7/10 if implemented, 0/10 because absent. The system is deterministic for the parts a machine cannot run, and non-deterministic for the parts an LLM must interpret. |
| **DDD alignment** | 9 / 10 | The framework being governed is genuinely DDD/Clean/CQRS native, and the rules reflect that (E.4 aggregates, E.5 CQRS, E.6 specifications, parity across providers). The governance system itself does NOT model itself with DDD — runtime/memory/telemetry are technical layers, not domains, and there is no clear aggregate boundary in the meta-system. |
| **Maintainability** | 5 / 10 | Updating one rule requires editing CLAUDE.md, the skill, possibly `Tier 0 Enforcement Mapping`, possibly `K.8`, possibly `runtime/orchestration.md`. There is no single source of truth. The §J skill count error proves drift happens. |
| **Extensibility** | 6 / 10 | Adding a skill is mechanical (new markdown file under correct area). Adding a new *kind* of decision, a new tier, or a new pillar requires editing the constitution, all skills, runtime specs, and the schemas. The taxonomy is closed. |

---

## 3. SYSTEM MODEL (reconstructed)

The environment, as documented, has the following implicit architecture:

```
┌────────────────────────────────────────────────────────────────────┐
│                       CONSTITUTION (CLAUDE.md)                      │
│   Identity (A) · Tiers (B) · Cardinal Rules (C) · Priority (D)      │
│   Architectural Laws (E) · Forbidden (F) · Standards (G)            │
│   Improvement (H) · Uncertainty (I) · Skills+Conflict (J)           │
│   Testing (K) · Runtime stubs                                       │
│   AUTHORITY: absolute. Wins all ties.                               │
└─────────────────────────────────┬──────────────────────────────────┘
                                  │ delegates enforcement to
                                  ▼
┌────────────────────────────────────────────────────────────────────┐
│             SKILL LAYER (.claude/skills/, 31 files)                 │
│   ┌──────────┐ ┌──────────┐ ┌──────────┐ ┌──────────┐ ┌──────────┐ │
│   │governance│→│architectu│→│api-contra│ │persistenc│ │performan.│ │
│   │   (5)    │ │  re (4)  │ │  ct (2)  │ │   (3)    │ │   (2)    │ │
│   └──────────┘ └──────────┘ └──────────┘ └──────────┘ └──────────┘ │
│   ┌──────────┐ ┌──────────┐ ┌──────────┐ ┌──────────┐ ┌──────────┐ │
│   │distrib-sy│ │observ.   │ │ai-usabil.│ │evolution │ │testing   │ │
│   │ stems (2)│ │   (1)    │ │   (2)    │ │   (2)    │ │   (8)    │ │
│   └──────────┘ └──────────┘ └──────────┘ └──────────┘ └──────────┘ │
│   AUTHORITY: Veto hierarchy (governance=absolute; api-contract,    │
│   persistence=conditional; architecture=counter-proposal;           │
│   evolution=advisory). EXECUTED BY: a single LLM session reading    │
│   markdown. NOT executed by code, agents, or hooks.                 │
└─────────────────────────────────┬──────────────────────────────────┘
                                  │ outputs (informal)
                                  ▼
┌────────────────────────────────────────────────────────────────────┐
│              RUNTIME LAYER (.claude/runtime/, advisory)             │
│   decision-engine.md → Evaluate(F)→Outcome (SPEC ONLY)              │
│   signal-processing.md → dedupe/order/render (SPEC ONLY)            │
│   scoring-model.md → FinalScore = conf×sev×freq×hist (SPEC ONLY)    │
│   conflict-resolution.md → restates J §  (SPEC ONLY)                │
│   orchestration.md → pipeline phases (SPEC ONLY)                    │
│   hooks-intent.md → "no hooks installed; aspirational"              │
│   AUTHORITY: passive. Must NOT change decisions. NOT IMPLEMENTED.   │
└──────────┬──────────────────────────────────┬──────────────────────┘
           │ reads                             │ emits
           ▼                                   ▼
┌──────────────────────────┐        ┌──────────────────────────┐
│ MEMORY (annotative)      │        │ TELEMETRY (write-only)   │
│ patterns.json (empty)    │        │ events.md (catalog)      │
│ 7 JSON schemas           │        │ metrics.md (KPIs)        │
│ write-safety.md (1300L)  │        │ evaluation-log.md        │
│ lifecycle.md             │        │ NO emitter, NO transport │
│ Multi-actor RBAC (1 user)│        │ NO hook in settings.json │
│ AUTHORITY: read=advisory │        │ AUTHORITY: emit-only,    │
│ write path NOT BUILT     │        │ never read by decisions  │
└──────────────────────────┘        └──────────────────────────┘

External: docs/Claude/* (38 reports, plans, audits — most are
        process artifacts of past Claude sessions, not governance)
        ARCHITECTURE_BACKLOG.md, DEPRECATIONS.md (data files
        referenced by skills as the only writable side-effect)
```

**Ambiguities (explicitly stated, not invented):**

- **Who is the executor?** Constitution and skills are written for "Claude". A single Claude session must simultaneously be the parser of CLAUDE.md, the loader of every skill, the conflict resolver, the decision engine, the signal processor, the memory reader, the telemetry emitter, and the agent producing the change. There is no notion of distinct executors with bounded responsibility — the system is a *monolithic mental model* dressed as a layered architecture.
- **What is a "change" that triggers Evaluate(C)?** Never defined as a data type. Could be a diff, a PR, a single edit, a prompt. Each skill assumes a different granularity.
- **Where do skill outputs go?** Each skill describes its REJECT/REQUIRE/PROPOSE behavior in prose, but there is no shared output buffer, no aggregator, no transport. The decision engine spec assumes a `findings: Finding[]` exists; nothing produces it.
- **What is the lifecycle of a session?** `hooks-intent.md` mentions `SessionEnd`. `orchestration.md` describes phases. Neither maps to actual Claude Code session boundaries observable today.

---

## 4. CRITICAL FINDINGS (BLOCKERS)

### F1 — The Constitution lies about its own skill inventory

- **Description.** CLAUDE.md §J line 313 states `(23 skills, 9 concern areas)`. Filesystem reality: 31 skills, 10 areas. §K7 mentions the testing area was added (8 skills, area #10) but §J table was not updated.
- **Why it breaks AI evolution.** CLAUDE.md is loaded into every session as authoritative context. Future agents will instantiate a skill loop with the wrong cardinality, miss skills, mis-order phases, and silently degrade enforcement. A successor agent system that derives its plan from §J will be wrong on first run.
- **Impact.** HIGH. Every downstream artifact built from §J is contaminated.
- **Root cause.** The constitution is not generated from the skills directory. There is no manifest. Two writers (the testing-governance plan and §J author) update the same field.

### F2 — Plaintext credentials in `.claude/settings.json`

- **Description.** `.claude/settings.json` contains an OpenRouter API key in cleartext, committed to a git repo whose status shows it staged for many sessions.
- **Why it breaks AI evolution.** Beyond the immediate security exposure (revoke that key), this signals that the environment has no secret-management contract. A multi-agent successor will need credentials for tools (Microsoft docs, GitHub, telemetry sinks). With the current pattern, those credentials will leak the same way.
- **Impact.** CRITICAL.
- **Root cause.** No `settings.example.json` + gitignore pattern. No `env`-only convention. `testsettings.json` is a commented stub showing the same anti-pattern.

### F3 — Decision engine, scoring, signal processing, and writer are pure prose

- **Description.** `runtime/decision-engine.md` defines `Evaluate(F) → Outcome` with input/output schemas, but no implementation exists. Same for `scoring-model.md`'s `FinalScore` formula, `signal-processing.md`'s deduplication+render contract, and the entire `memory/write-safety.md` 1300-line spec. None of it is enforced by code, hooks, or tests.
- **Why it breaks AI evolution.** The "passive mode invariant" (multiset of decisions unchanged) is unverifiable. The "non-consumption invariant" (decision engine MUST NOT read scores) is unverifiable. A future agent that builds on these "guarantees" inherits zero actual guarantees.
- **Impact.** CRITICAL — the runtime layer's authority claims are uncashable.
- **Root cause.** Spec-first culture without an obligation to ship a minimum-viable executor.

### F4 — No canonical Finding/Decision data type

- **Description.** Skills emit findings in 31 different shapes. `decision-engine.md` assumes `{skill, decision, severity, confidence, target, rationale, suggested_action}`. `signal-processing.md` adds `{rule_id, occurrences, targets[], audit}`. No `finding.schema.json` exists. No skill conforms to a documented schema.
- **Why it breaks AI evolution.** The successor system *must* aggregate findings across agents. Without a canonical Finding type, agents cannot be composed, conflicts cannot be detected, and telemetry cannot be normalized.
- **Impact.** HIGH.
- **Root cause.** Skills authored independently as LLM prompts; no contract-first discipline.

### F5 — Conflict resolution is undecidable in real cases

- **Description.** CLAUDE.md §J Step 4: "Claude MUST choose ONE outcome." But §A.6 says "actively simplify" while §B says "Default autonomy: medium-low" and §D ranks consistency below correctness. When `over-engineering-guard` REJECTs and `system-simplifier` PROPOSEs the same change (concrete example: unifying three resilience policies into one new abstraction), the priority order does not resolve it. There is no arbitrator skill.
- **Why it breaks AI evolution.** A multi-agent system requires a deterministic arbitrator. Today, the human maintainer is the arbitrator. That does not scale and cannot be delegated to other agents.
- **Impact.** HIGH.
- **Root cause.** §J defines a veto hierarchy but not a decidable algorithm. "Justify using priority order" is interpretive.

### F6 — `write-safety.md` is 1300 lines of safety theater

- **Description.** Specifies 139 invariants (W1–W12, T1–T10, C1–C10, S1–S10, P1–P5, V1–V10, I1–I12, D1–D10, X1–X14, R1–R14, A1–A12, G1–G10, U1–U10) for a writer that does not exist. Sections on multi-actor RBAC, signed capability tokens, snapshot hashing, end-to-end correlation IDs, and saturation pruning at 5MB / 10k records exist for a single-author repo whose `patterns.json` is empty.
- **Why it breaks AI evolution.** Future implementers will either (a) ignore the spec because it is too rigid, or (b) implement it and create vast surface area no one needs. Either path is bad. The document is a liability.
- **Impact.** HIGH.
- **Root cause.** Production-grade thinking applied to a v0 feature. No MVP discipline.

---

## 5. HIGH / MEDIUM FINDINGS (grouped)

### Skill layer

- **H1 — Output schema fragmentation.** Each skill prescribes its own output shape. Examples: `api-contract/breaking-change-pipeline.md` produces SemVer + 3-item checklist; `persistence/provider-convergence.md` produces divergence class + parity plan; `architecture/hot-path-optimizer.md` produces benchmark evidence + trade-off; `ai-usability/cognitive-load-budget.md` produces budget exceedance + split plan. None share a JSON envelope. (HIGH; see F4 for blocker form.)
- **H2 — Judgment-based skills lack decision criteria.** `over-engineering-guard` ("does this solve a concrete problem today?"), `provider-convergence` ("is divergence inherent or incidental?"), `api-currency-verifier` (manual confidence/severity assignment, lines 99-100, 283-286). Two runs produce different verdicts. (HIGH.)
- **H3 — `evolution/api-currency-verifier` is a single point of failure.** Sole skill that depends on WebSearch + WebFetch (5-query budget). Network failure degrades silently. Static-only fallback is not pre-warmed. `docs/Claude/verified-patterns.json` (3 bytes) suggests a cache exists but is empty. (HIGH.)
- **H4 — Circular delegation.** `distributed-systems/event-contract-stability` and `distributed-systems/failure-mode-validator` cross-reference without a tiebreaker rule. EDA idempotency falls under both. (MEDIUM.)
- **H5 — Tier 0 enforcement mapping is incomplete.** §D.1 maps cardinal rules to skills, but `governance/concurrency-safety` is referenced from §F2 yet absent from §D.1's Tier 0 mapping. `K.8` extension contains no enforcement of the K.5 forbidden patterns table. (MEDIUM.)

### Runtime layer

- **R1 — `decision-engine.md` §6.1 "Non-Consumption Invariant" is unguarded.** Spec forbids reading scores/memory; nothing prevents an implementer from doing it. (HIGH.)
- **R2 — `scoring-model.md` formula has no test fixtures.** `FinalScore = conf×sev×freq×hist`. No worked examples; no edge-case behavior on `severity=info, confidence=0.0`. (MEDIUM.)
- **R3 — `signal-processing.md` deduplication semantics rely on stable rule IDs that no skill emits.** Skills do not number their rules. Dedup contract refers to `rule_id`; rule_id does not exist. (HIGH.)
- **R4 — `orchestration.md` describes phases that map to no executable.** "Phase 1: skill execution; Phase 2: signal processing; Phase 3: passive aggregation." Nothing transitions phases. (MEDIUM.)
- **R5 — `conflict-resolution.md` restates §J without resolving it.** The conflict cases that §J leaves ambiguous are repeated, not solved. (MEDIUM.)

### Memory layer

- **M1 — `patterns.json` is empty.** Read path operates on `[]` — `historical_signal` defaults to `1.0` — score formula reduces to identity — passive aggregation has nothing to do. (MEDIUM.)
- **M2 — RBAC for one actor.** `actor-registry.json` has 1 entry; `authorization-policy.json` has roles `architect` / `maintainer` / `observer`; `observer` is syntactically valid but semantically powerless ("never permitted" in policy). UX trap. (MEDIUM.)
- **M3 — 7 JSON schemas for a future feature.** `actor-registry.schema.json`, `authorization-policy.schema.json`, `authorization-token.schema.json`, `snapshot-descriptor.schema.json`, `write-intent.schema.json`, `write-log-entry.schema.json`, plus base `schema.json`. None are referenced by code. (MEDIUM.)
- **M4 — `lifecycle.md` and `write-safety.md` overlap.** Lifecycle states described twice with different vocabulary (`observed/accepted/dismissed` vs the W/T/C/S series). (LOW.)

### Telemetry layer

- **T1 — Pure documentation.** `events.md` defines event names; nothing emits them. `metrics.md` defines KPIs; nothing computes them. `evaluation-log.md` defines log format; no log file exists. (HIGH for evolution; MEDIUM today.)
- **T2 — `hooks-intent.md` explicitly disclaims execution.** Status line: "DO NOT INSTALL AS-IS". Honest, but the document's existence sets future expectations that may not match what is built. (LOW.)

### Constitution

- **C1 — Drift between §J and §K7.** §J says 23/9; §K7 says 31/10. (HIGH; F1 elevates.)
- **C2 — `Identity` (§A) and `Default autonomy` (§B) conflict in spirit.** A.6 commands proactive improvement; B says medium-low autonomy. Read together, an LLM cannot tell when to act. (MEDIUM.)
- **C3 — `Uncertainty Protocol` (§I) references `docs/Wiki/` chapters 01-11 that may or may not exist.** No verification mechanism. (LOW; verifiable, fix at source.)
- **C4 — `Known Architectural Debt` is hard-coded inline (§J).** Should be a data file (`ARCHITECTURE_DEBT.json`) so skills can read structured truth, not parse markdown. (MEDIUM.)
- **C5 — `Testing Subsystem` (§K) is half-grafted.** §K extends D.1 and J but does not appear in B/C/D/E/F/G/H/I where it would also apply. The constitution feels stitched. (MEDIUM.)

---

## 6. SEMANTIC SYSTEM DIAGNOSIS

### Quality of rules

- **Constitutional rules (C, D, F):** high quality. Numbered, atomic, action-bound, mostly testable.
- **Architectural laws (E):** medium. Each is a stub deferring to skills. Stub-and-delegate is a coherent pattern, but creates two reading passes (E.1 says "null semantics are part of the surface", but no skill audits null semantics — see "Systemic Gaps").
- **Skill rules:** mixed. Pattern-detecting skills (`governance/dependency-direction-enforcer`, `governance/abstraction-leakage-detector`, `persistence/expression-translation-safety`) are deterministic. Judgment skills (`over-engineering-guard`, `system-simplifier`, `architecture/abstraction-designer`, `cognitive-load-budget`) ask the LLM to *interpret* rather than *match*.
- **Runtime rules:** algorithmic on paper, vacuous in practice.

### Skill composability

- Skills compose only by markdown reference (delegation by name). No interface, no input schema, no output schema.
- A successor system cannot wire skills into a graph because there are no edges — only mentions.
- **Composability score: 3/10.** Skills are siblings in a directory, not nodes in a system.

### Determinism level

- Determinism = same input → same output across runs.
- **Constitutional layer:** ~9/10. Tables are deterministic.
- **Pattern-detecting skills:** ~7/10. Regex- and AST-style rules; LLM interpretation adds noise.
- **Judgment skills:** ~3/10. Pure interpretation.
- **Runtime/memory/telemetry:** N/A — never executed.
- **Aggregate determinism: 4/10.** A multi-agent system inheriting this will not produce reproducible decisions.

### Missing semantic layers

1. **Data layer.** No `Finding`, `Decision`, `Outcome`, `Evidence` types.
2. **Routing layer.** No way to declare "this skill triggers on these file patterns / change types / symbols".
3. **Conflict resolution layer.** No arbitrator. §J is a procedure, not an algorithm.
4. **Verification layer.** No tests on the governance system itself. The multiset invariant is asserted, never tested.
5. **Manifest layer.** No `skills.manifest.json` listing skills, their phases, their veto power, their delegations.
6. **Versioning layer.** Skills, runtime specs, and the constitution have no version field. Drift cannot be detected.

---

## 7. AI-READINESS BREAKDOWN

### What works

- The **vocabulary is clean.** REJECT/REQUIRE/PROPOSE/INFORM, T0/T1/T2, the priority order, the cardinal rules — all are precise tokens an LLM can match.
- The **separation of constitution from skills** is correct in principle.
- The **veto hierarchy** (Step 3 of §J) gives an LLM a fast tiebreaker for clear cases.
- The **`Removal Bias` global rule** is excellent for LLM behavior — it inverts the default (LLMs love to add) toward subtraction.
- The **passive-mode invariant** (multiset equality of decisions) is the right kind of invariant — checkable, scoped, normative.

### What partially works

- Skills are loaded into context **as markdown, not as schemas.** An LLM can read them and follow them, but they are not callable.
- Conflict resolution **works for clear cases** (governance veto wins) and **fails for the interesting ones** (over-engineering vs simplification).
- The runtime spec **describes what would be enforced** but enforces nothing today, so an LLM can play along by formatting its own output to match the spec, with no guarantee that future LLMs will do the same.

### What fails

- **No agent decomposition.** The entire system is "one Claude session, multi-prompted." A specialized-agent architecture must split this into discrete agents with bounded responsibilities.
- **No machine-decodable findings.** Skills emit prose, not JSON.
- **No deterministic decision engine.** The reduction `Evaluate(F)→Outcome` is text.
- **No memory in motion.** The annotation pillar is empty.
- **No feedback loop.** Telemetry is write-only documentation; nothing learns from past sessions.
- **No environmental contract.** Skills assume tools (Read, Grep, Bash, WebFetch). Tool availability and permission model are out of scope of every skill.
- **No reproducibility.** Two sessions on the same diff produce different findings, different orderings, different aggregations. This is acceptable for a human assistant; it is unacceptable for a multi-agent system.

---

## 8. ANTI-PATTERNS (with concrete examples)

### A1 — Specification used as substitute for implementation

- **Example.** `memory/write-safety.md` is 1300 lines defining a writer that does not exist. The W-series invariants ("a write in session N cannot influence Overall(C) in session N") are unenforceable because nothing writes.
- **Why it harms AI.** Future agents read the spec, assume the guarantees, and act as if the writer is present.

### A2 — Authority by claim, not by code

- **Example.** `decision-engine.md` §6.1 "Non-Consumption Invariant" forbids the engine from reading scores, memory, or telemetry. There is no engine, no test, no lint rule. A future implementer can violate this on day one and nothing catches it.

### A3 — Output without contract

- **Example.** `governance/abstraction-leakage-detector.md` returns "list of leaks with file:line and recommended fix". `ai-usability/cognitive-load-budget.md` returns "budget table with deltas and split proposal". These cannot be aggregated by a downstream agent because they have no shared shape.

### A4 — Human-centric documentation pretending to be machine-readable

- **Example.** `evolution/api-currency-verifier.md` (368 lines) reads as a procedure for a human researcher with web access. The "score = min(confidence, severity)" formula sits in prose, not in a callable function. The ≤5 web queries is a budget enforced by the LLM's discipline.

### A5 — Overlap without precedence

- **Example.** `performance/cache-correctness.md` and `performance/compiled-query-stability.md` both touch the compiled-query cache. `governance/over-engineering-guard.md` and `architecture/system-simplifier.md` give opposite answers on the same change. `governance/abstraction-leakage-detector.md` and `persistence/expression-translation-safety.md` overlap on EF leaking into specifications. No precedence resolves these.

### A6 — Multi-actor ceremony for a single-actor reality

- **Example.** Memory schemas model `actor-registry`, `authorization-policy`, signed `authorization-token`, `write-intent` capability checks, audit `write-log-entry`. The repo has one author. The system is RBAC for a Bash script.

### A7 — Drift-as-design

- **Example.** §J says 23 skills; reality is 31. §K7 says "Total: 31 skills, 10 areas" but §J was not updated. The constitution permits its own facts to drift because no manifest forces alignment.

### A8 — Session boundaries treated as system boundaries

- **Example.** `hooks-intent.md` mentions `SessionEnd`. Skills assume they run "per change". But "session" and "change" are Claude Code conversational concepts, not data-model concepts. A successor system needs explicit `Evaluation` units.

### A9 — Wiki-as-source-of-truth

- **Example.** §I.1 says "Read the relevant `docs/Wiki/` audit chapter (01-11) before answering." Wiki content is not part of the governance contract; it is a research note. Treating it as a step in the protocol creates drift.

### A10 — Process artifacts polluting the spec area

- **Example.** `docs/Claude/` has 47 files: 6 versioned `Diffs*.md`, 6 `ExecutionLog*.md`, 6 `SafetySummary*.md`, 6 `GeneratedFiles*.md`. These are session journals, not architecture. Mixing them with `Testing-Governance-Plan.md` (which IS spec) muddies the boundary between authoritative documents and historical noise.

---

## 9. SYSTEMIC GAPS — what must exist but does not

### G1 — Canonical data types

`Finding`, `Decision`, `Outcome`, `Evidence`, `Conflict`, `Annotation` — none exist as JSON schemas. Without these, no agent system can compose.

### G2 — Skill manifest

A `skills/manifest.json` enumerating: name, area, phase, veto power, file patterns it triggers on, decisions it can emit, delegations to other skills. Today, this exists only as prose in §J.

### G3 — Decidable conflict arbitrator

A skill or function that, given a set of findings, mechanically applies §D priority order and returns a single Outcome with a justification trace. Today, the maintainer is the arbitrator.

### G4 — Verification of meta-system invariants

A test suite proving:
- Multiset invariant of passive mode (CLAUDE.md Runtime stub).
- Non-consumption invariant of decision engine (§6.1).
- Three-pillar separation (CLAUDE.md table).
- Skill manifest matches filesystem reality (would have caught F1).

### G5 — Routing layer

A way for skills to declare "I trigger on changes to `src/Domain/**`, type `interface`, with public visibility." Today, every skill assumes it is invoked on every change.

### G6 — Real telemetry

A JSONL log written by a hook, with the schema specified in `events.md`. Without this, nothing learns and nothing is observable.

### G7 — Secrets contract

`.env` + `settings.example.json` + gitignore + a documented "where do agent credentials live" answer. Today, credentials are committed.

### G8 — Agent decomposition

The mapping from "a Claude session reads CLAUDE.md and 31 skills" to "N specialized agents each owning a bounded responsibility." Today, the system is a monolith dressed as a microservice mesh.

### G9 — Versioned constitution

Every skill, runtime spec, and constitution section needs a semver. Drift detection requires versions.

### G10 — Bidirectional contract with `ARCHITECTURE_BACKLOG.md` and `DEPRECATIONS.md`

These are referenced as the only writable side-effects of the system. Their schema is not formalized; their lifecycle is not enforced. A skill should be able to write a structured backlog item; today it writes markdown.

### G11 — Coverage of constitutional clauses by skills

§E.1 mentions "null semantics" as part of the surface — no skill audits it. §E.5 mentions `TransactionBehavior` ownership — no skill audits "manual SaveChangesAsync" calls. §F.4 forbids new methods on `IReadRepository` — no skill detects additions. These clauses are aspirational without skill backing.

### G12 — Cross-provider parity verification

§C.4 mandates parity, `persistence/provider-convergence.md` describes it, but no automation compares EF / Mongo / Dapper method surfaces. A parity matrix should be auto-generated.

---

## 10. EVOLUTION READINESS

**Score: 3 / 10.**

### What this score means

The system is **conceptually ready** for specialized agents (the model is layered, the boundaries are named, the vocabulary is precise) and **operationally not ready** (no data contracts, no executable runtime, no telemetry feedback, no manifest, no arbitrator, no agent decomposition, no secrets management).

### Distance to a multi-agent system

| Capability needed for specialized agents | Present? | Distance |
|---|---|---|
| Canonical message types between agents | No | Large |
| Skill-as-callable contract | No (markdown only) | Large |
| Deterministic conflict arbitration | No | Medium |
| Tool-permission contract per agent | No | Medium |
| Observable execution (telemetry) | No (write-only spec) | Large |
| Memory with read+write paths | No (read only, store empty) | Large |
| Versioning of skills + constitution | No | Small |
| Manifest of skills | No | Small |
| Test fixtures for the meta-system | No | Medium |
| Secrets handling | No (credentials leaked) | Critical |
| Agent decomposition (who owns what) | No | Large |
| Routing (which agent triggers when) | No | Medium |

### What would need to be true for the score to reach 8/10

- Every skill output is a `Finding` JSON object validated against a schema.
- The decision engine, signal processor, and arbitrator are real code, invoked by hooks.
- Skill execution is observable (telemetry JSONL) and replayable (audit log).
- Skills are versioned; the constitution is generated from a manifest.
- Memory has a tested write path with the smallest viable safety surface (W1–W12 only).
- Specialized agents are defined with bounded responsibilities and a routing contract.
- Secrets are out of the repo. Hooks are installed. CI runs the meta-system tests.

---

## 11. TRANSFORMATION DIRECTIONS (no implementation, only direction)

### Restructure

- **Promote the decision engine, scoring, signal processing, and arbitrator from "spec" to "executable contract".** They must produce output an agent system can consume. Until they exist as code or as structured data, the runtime layer is decoration.
- **Decompose the monolithic Claude session into bounded specialized agents.** Candidate decomposition: (a) Constitution Loader & Routing Agent, (b) Cardinal-Rule Enforcer, (c) Architecture Improver, (d) Validator (api-contract + persistence + performance + observability + ai-usability), (e) Test-Estate Auditor, (f) Conflict Arbitrator, (g) Evolution Planner. Each agent owns a closed set of skills and emits a typed Finding stream.
- **Collapse the testing extension (§K) into the main constitution structure**, not as a graft. Tier 0/1/2 should describe scopes (production / test / both), not duplicate tiers.
- **Move the constitution's mutable inventories** ("Known Architectural Debt", "Skill Inventory", "Tier 0 Enforcement Mapping") **into versioned data files** read by both the constitution renderer and agents.
- **Separate process artifacts from spec artifacts in `docs/Claude/`.** Move execution journals (`Diffs*`, `ExecutionLog*`, `GeneratedFiles*`, `SafetySummary*`) under `docs/Claude/sessions/`; keep `docs/Claude/` for spec.

### Introduce

- **A canonical `Finding` / `Decision` / `Outcome` JSON schema**, shared by every skill and every layer.
- **A `skills.manifest.json`** generated from skill frontmatter, validated against a schema, and used by the constitution to declare its own inventory.
- **A `governance/conflict-arbitrator` skill** that mechanically applies §D priority order and returns a single Outcome with a justification trace (not a fallback option list).
- **A meta-system test suite** that proves: multiset invariant of passive mode; non-consumption invariant of the decision engine; manifest matches filesystem; every constitutional clause has at least one enforcing skill.
- **A real telemetry transport** (JSONL append, file or sink), written by a `PostToolUse` / `SessionEnd` hook, with the schema in `events.md`.
- **An MVP write path for memory** covering only the W- and T-invariants (~25 of 139), with the rest deferred until needed.
- **A secrets contract** (`.env`, `settings.example.json`, gitignore pattern, documented credential locations for future agents).
- **A routing layer**: skills declare file-pattern / change-type triggers in frontmatter; an orchestrator picks skills to invoke per change.
- **A versioning policy** for the constitution and each skill; drift detected by checksum comparison.
- **A coverage matrix** of constitutional clauses → enforcing skills, auto-generated, with red rows for clauses without enforcement (§E.1 null semantics, §F.4 IReadRepository additions, etc.).

### Remove

- **`actor-registry.json`, `authorization-policy.json`, signed `authorization-token`, `write-intent.schema.json`, `snapshot-descriptor.schema.json`, `write-log-entry.schema.json`**, until a multi-actor scenario actually exists. Replace with a single "maintainer" identity and defer RBAC to the day a second actor appears.
- **`memory/write-safety.md` sections C, S, P, V, X, R, A, G, U** (≈1000 of 1300 lines). Keep W-, T-, I-MVP. Move the rest to a `future/` archive if anyone insists on retention.
- **The plaintext OpenRouter token in `settings.json`** — revoke, rotate, gitignore, replace with env reference.
- **The `(23 skills, 9 concern areas)` count in §J** — replace with a generated table or a reference to the manifest.
- **`evolution/api-currency-verifier`'s implicit web-search requirement.** Either pre-warm a verified-patterns cache that the skill consumes statically, or split the skill into static (deterministic, default) and web-augmented (advisory, opt-in).
- **`docs/Wiki/` references in §I**, unless the wiki is verified to exist and be normative.
- **The graft seam between §K (testing) and §J (skills)** — unify the skill inventory and tier model so testing is not a parallel system.

---

## Appendix A — Specific file/line evidence catalogue

| Finding | Evidence |
|---|---|
| F1 (skill count drift) | `CLAUDE.md:313` says 23/9; `CLAUDE.md:569` says 31/10; filesystem confirms 31/10. |
| F2 (leaked credentials) | `.claude/settings.json:1-8` cleartext `ANTROPIC_AUTH_TOKEN`. |
| F3 (specs without code) | `runtime/decision-engine.md:1-193`; `runtime/scoring-model.md:1-255`; `runtime/signal-processing.md:1-345`; `memory/write-safety.md:1-1300`; no corresponding source files in repo. |
| F4 (output schema fragmentation) | Compare `api-contract/breaking-change-pipeline.md:74-83` vs `persistence/provider-convergence.md:76-83` vs `architecture/hot-path-optimizer.md:94-99` vs `ai-usability/cognitive-load-budget.md:71-77`. |
| F5 (undecidable conflict) | `governance/over-engineering-guard.md:31-36` vs `architecture/system-simplifier.md:36-42`; `CLAUDE.md:101-108` (priority order); `CLAUDE.md:355-368` (veto hierarchy + decision rule). |
| F6 (write-safety bloat) | `memory/write-safety.md:1-1300`; sections W,T,C,S,P,V,I,D,X,R,A,G,U; 139 invariants; 0 enforcement code. |
| H1 (output fragmentation) | See F4 evidence. |
| H2 (judgment determinism) | `governance/over-engineering-guard.md:31-36`; `persistence/provider-convergence.md:51-56`; `evolution/api-currency-verifier.md:99-100,283-286`. |
| H3 (api-currency-verifier SPoF) | `evolution/api-currency-verifier.md:1-368` (entire skill); `docs/Claude/verified-patterns.json` (3 bytes). |
| H5 (incomplete Tier 0 mapping) | `CLAUDE.md:117-141` enumerates Tier 0 skills; `governance/concurrency-safety` referenced from `CLAUDE.md:253` (§F.2) but not in §D.1 mapping. |
| R3 (no rule_id) | `runtime/signal-processing.md:dedup section` references `rule_id`; no skill emits rule_id. |
| M1 (empty patterns) | `.claude/memory/patterns.json` — content not validated against schema, presumed empty per write-safety status. |
| M2 (RBAC ceremony) | `.claude/memory/actor-registry.json` (1 actor); `.claude/memory/authorization-policy.json` (3 roles, 1 used). |
| C1 (drift) | F1 evidence. |
| C2 (identity vs autonomy) | `CLAUDE.md:22` ("Actively simplify") vs `CLAUDE.md:54` ("Default autonomy: medium-low"). |
| C5 (testing graft) | `CLAUDE.md:414-606` (§K added wholesale; §J unmodified except cross-references). |
| A10 (process pollution) | `docs/Claude/` — 6× `Diffs[1-6].md`, 6× `ExecutionLog[1-6].md`, 6× `SafetySummary[1-6].md`, 6× `GeneratedFiles[1-6].md` mixed with `Testing-Governance-Plan.md`, `GovernanceAuditReport*.md`, etc. |

---

## Appendix B — Reading order for the successor system designer

1. CLAUDE.md §A–D (constitution core).
2. This report §3 (System Model) and §10 (Evolution Readiness).
3. CLAUDE.md §J + §K (skill inventory and testing extension), reconciled.
4. `.claude/runtime/decision-engine.md`, `signal-processing.md`, `scoring-model.md` (read as specs of what the successor must implement).
5. This report §4–§6 (blockers, high/medium findings, semantic diagnosis) — the punch list.
6. This report §11 (transformation directions) — boundaries for the redesign.
7. `.claude/memory/write-safety.md` last, and only the W- and T- sections; everything else is deferred.

---

*End of full-spectrum review.*
