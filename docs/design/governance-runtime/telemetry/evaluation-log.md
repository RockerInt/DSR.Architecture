# Evaluation Log (Structural Spec, No Implementation)

> **Status:** Structural specification for future logging. No logger is
> implemented in v1. This document defines the shape the log will take
> when a transport materializes.

---

## 1. Purpose

The evaluation log is the **audit trail** for governance decisions.
Each entry captures enough context to reproduce a decision offline:

- Which skills ran.
- What findings they produced.
- Which decision was reached and why.
- Which memory records influenced ranking (if any).

The log is **read-only from the runtime's perspective**. Nothing in
`CLAUDE.md`, `.claude/skills/`, or `.claude/runtime/` consumes the log
during evaluation.

---

## 2. Record Shape

Each evaluation produces one log record:

```json
{
  "change_id": "<commit SHA, PR number, or synthetic id>",
  "started_at": "<ISO 8601>",
  "completed_at": "<ISO 8601>",
  "targets": ["<file path>", "..."],
  "skills_run": [
    {
      "name": "governance/dependency-direction-enforcer",
      "version": "<semver>",
      "duration_ms": 0,
      "status": "completed | failed | skipped"
    }
  ],
  "findings": [
    {
      "skill": "<skill name>",
      "rule_id": "<rule id>",
      "decision": "REJECT | REQUIRE | PROPOSE | INFORM",
      "severity": "critical | high | medium | low | info",
      "confidence": 0.0,
      "target": "<file path[:line]>",
      "rationale": "<text>",
      "score": 0.0,
      "score_inputs": {
        "confidence": 0.0,
        "severity_numeric": 0.0,
        "frequency_weight": 1.0,
        "historical_signal": 1.0
      },
      "memory_ref": "<pattern id or null>"
    }
  ],
  "outcome": {
    "decision": "APPROVE | APPROVE_WITH_ADVICE | CONDITIONAL_APPROVE | REJECT",
    "winning_rule": "<CLAUDE.md section reference>",
    "justification": "<priority-order reasoning>",
    "conditions": ["<REQUIRE condition>", "..."],
    "conflicts": [
      {
        "skills": ["<skill a>", "<skill b>"],
        "target": "<file>",
        "winner": "<skill a>",
        "reason": "<priority chain step>"
      }
    ]
  },
  "events": [
    { "name": "skill.triggered", "skill": "...", "timestamp": "..." }
  ],
  "telemetry": {
    "noise_ratio": 0.0,
    "conflict_count": 0,
    "repeated_findings": 0
  }
}
```

---

## 3. Storage Expectations (Future)

When implemented, the log should:

- Be **append-only** — existing records never mutated.
- Be **content-addressable** — keyed by `change_id`.
- Be **local-first** — default transport is a newline-delimited JSON
  file (`evaluation-log.jsonl`) inside `.claude/telemetry/`.
- Be **optional** — absent log file means logging is disabled; the
  runtime behaves identically.
- Respect the PII and sensitivity rules in `events.md` §5.

---

## 4. Non-Implementation Boundary

This v1 layer **does not**:

- Create any log file.
- Install any hook.
- Add any dependency.
- Run any process.

Materializing the logger is a future, explicitly-requested step. Until
then, this document serves as the contract any future implementation
must satisfy.
