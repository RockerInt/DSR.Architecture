# Governance Runtime — design notes (NOT IMPLEMENTED)

Status: **not implemented.** Nothing in the repository reads, executes or writes
these files. They were moved here from `.claude/runtime/`, `.claude/memory/` and
`.claude/telemetry/` on 2026-11-27 (audit finding M8,
`docs/Claude/ClaudeCode-Ecosystem-Audit.md`).

| Folder | Content |
|---|---|
| `runtime/` | Passive presentation layer: decision engine, conflict resolution, scoring model, signal processing, orchestration, hook intent |
| `memory/` | Historical-signal store: schemas, lifecycle, write-safety protocol, authorization policy |
| `telemetry/` | Event, metric and evaluation-log specifications |

Removed at the move, because they were hand-made data rather than design:
`memory/.write-log.jsonl` (8 simulated entries) and `memory/actor-registry.json`.

Authority if this is ever implemented: **Constitution (`CLAUDE.md` §A–D) > Skills
(§J, `tests/CLAUDE.md`) > this layer.** The layer may only order, group and annotate
findings. It never produces, changes or suppresses a decision.

Skill paths inside these files use the old `<area>/<name>` layout. The current
layout is `.claude/skills/<name>/SKILL.md`, with the area stated in each description.
