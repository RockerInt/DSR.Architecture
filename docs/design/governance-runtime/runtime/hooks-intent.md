# Hooks Intent (Documentation Only)

> **Status:** This file documents the **intended** future hook points
> for the governance runtime. **No hooks are installed. No executable
> commands are added to `settings.json`.** This is a design-note
> placeholder; nothing here runs.

---

## 1. Why Not Modify `settings.json` in v1

The current `.claude/settings.json` holds load-bearing environment
variables. Adding even empty hook placeholders carries non-zero risk:

- A malformed `hooks` object could invalidate the file.
- A future Claude Code version could interpret empty matchers
  differently than expected.
- Human operators may accidentally fill placeholders with commands
  without review.

The **safer path** is to leave `settings.json` untouched and document
the intent here. When the governance system is ready to materialize a
hook, the maintainer adds it explicitly and reviewably.

---

## 2. Intended Hook Points

### 2.1 `SessionEnd`

**Intent.** At session termination, flush in-memory telemetry events
to `.claude/telemetry/evaluation-log.jsonl` (see
`../telemetry/evaluation-log.md`).

**Why advisory.** The hook is a *persistence convenience*, not an
enforcement mechanism. Absence of the hook means telemetry is
ephemeral; decisions are unaffected.

**Example shape (DO NOT INSTALL AS-IS):**

```jsonc
// Intended future shape — for review, not execution.
// "hooks": {
//   "SessionEnd": [
//     {
//       "matcher": "*",
//       "hooks": [
//         { "type": "<to-be-defined-flush-command>" }
//       ]
//     }
//   ]
// }
```

### 2.2 `PostToolUse`

**Intent.** Emit `skill.triggered`, `finding.emitted`, and
`decision.made` events when governance-related tool invocations
complete.

**Why advisory.** Telemetry emission only. Never blocks a tool result.
Absence of the hook leaves the governance system fully functional.

**Example shape (DO NOT INSTALL AS-IS):**

```jsonc
// Intended future shape — for review, not execution.
// "hooks": {
//   "PostToolUse": [
//     {
//       "matcher": "Edit|Write",
//       "hooks": [
//         { "type": "<to-be-defined-emit-command>" }
//       ]
//     }
//   ]
// }
```

---

## 3. Hard Guarantees

1. **No commands are registered** in `settings.json` by this layer.
2. **No automation runs** as a consequence of this document existing.
3. **Absence of the hooks is the default** — the governance system
   must function identically with or without them.
4. When a hook is eventually installed, it must be reviewed against
   the telemetry guarantees in `../telemetry/metrics.md` §3 and
   `../telemetry/events.md` §3.
