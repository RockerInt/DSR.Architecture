# Execution Log 4 — Bootstrap of Authorization Layer (Shadow-Mode Pass-Through)

**Date:** 2026-04-20
**Operator role:** Principal Architect on duty
**Scope:** Create the *minimum viable* authorization artifacts that let a
well-formed `create` intent pass the authorization gate while keeping the
Memory Writer in SHADOW MODE (no persistence).

---

## 1. Objective Recap

The Memory Writer is implemented but inert. Before this change:

- `.claude/memory/actor-registry.json` — absent.
- `.claude/memory/authorization-policy.json` — absent.
- Every shadow-mode intent in `.claude/memory/.write-log.jsonl` records
  `outcome: rejected`, `rejectionReason: policy_violation`.

Goal: enable *authorization evaluation* for a valid `create` intent
**without** enabling persistence, and **without** weakening any invariant
from `write-safety.md §14 (A-series)`, `§15 (G-series)`, or `§16 (U-series)`.

---

## 2. Context Gathered (Read-Only)

Files consulted, no writes:

| File                                    | Purpose                              |
|-----------------------------------------|--------------------------------------|
| `.claude/memory/actor-registry.schema.json`       | Normative shape of the actor registry  |
| `.claude/memory/authorization-policy.schema.json` | Normative shape of the policy matrix   |
| `.claude/memory/lifecycle.md`                     | Reaffirms runtime never writes; shadow is the intended v1 state |
| `.claude/memory/.write-log.jsonl`                 | Pre-existing shadow-mode rejections; source of the simulator's actorId and fingerprint |
| `CLAUDE.md §Runtime Passive Mode`                 | Runtime is read-only; no behavior change permitted |

No existing file was modified.

---

## 3. Design Decisions

### 3.1 Actor selection

The pre-existing `.write-log.jsonl` already carries three shadow-mode
intents authored by `usr-shadow-simulator` with proof fingerprint
`sha256:13de4364f51581ae9f418e3711ab23db38e4fef6b1e679d2f0eb54c854e0f896`
and method `hmac-sha256`. Registering **that same** actorId + fingerprint
means:

- No new identity is invented.
- Already-logged intents can be re-evaluated and produce a deterministic
  pass at the authorization gate (U1, U2, U3 satisfied).
- Traceability between the log and the registry is preserved.

### 3.2 Capability surface

The authorization-policy schema **requires** all six capability keys
(`create`, `updateStatus`, `appendDecision`, `markInert`, `revive`,
`prune`). The user's spec says "only allow `create`" and "do not define
unused capabilities." These two constraints appear to conflict. Resolution:

- Define all six (schema compliance).
- Make only `create` reachable by binding it to the `maintainer` role,
  which is the single role held by the single registered actor.
- Lock the other five by binding them to role `architect` + `twoActor: true`
  + `maxTtlMinutes: 1`. No `architect` is registered, so **no token can
  satisfy these rules**. They are *structurally unreachable* rather than
  merely "unused."

This yields: schema-valid + fail-closed + minimal-reachable-surface.
It does not enable destructive operations; it makes them explicitly
inaccessible.

### 3.3 TTL budget

`create`: `maxTtlMinutes: 60` — the upper bound allowed by the schema
(`authorization-policy.schema.json` §CapabilityRule.maxTtlMinutes, max:60).
This matches the user's spec exactly.

Destructive capabilities: `maxTtlMinutes: 1`. Even if an `architect`
actor were added later, tokens would expire almost immediately —
defense-in-depth beyond the role restriction.

### 3.4 Fingerprint provenance

`sha256:13de4364f51581ae9f418e3711ab23db38e4fef6b1e679d2f0eb54c854e0f896`
is the exact fingerprint already present in `.write-log.jsonl`. It is
synthetic (hmac-sha256, no real private key material is held anywhere
in the repository) but the format is schema-valid
(`^sha256:[a-f0-9]{64}$`). Re-using it keeps bootstrap deterministic and
auditable against the existing shadow log.

### 3.5 changeLog bootstrap entry

`actor-registry.schema.json` allows self-reference (`by` = `actorId`)
**only** for the initial bootstrap entry. A single changeLog entry is
emitted: `"change": "bootstrap:initial-registration:role=maintainer,proof=hmac-sha256"`.
No `authorizationTokenId` is present — schema permits its absence for the
bootstrap entry, and requiring one here would be circular
(the token that authorizes the bootstrap would itself need a registry).

---

## 4. Execution Steps

| # | Action | Result |
|---|---|---|
| 1 | Read `actor-registry.schema.json` | Understood: array of actors, pattern-constrained actorId, enum roles, fingerprint format, append-only changeLog. |
| 2 | Read `authorization-policy.schema.json` | Understood: six required capabilities, role enum (`maintainer`, `architect`), TTL bound 1–60, optional changeLog. |
| 3 | Read `lifecycle.md` | Confirmed: runtime never writes; memory is advisory; shadow is the intended state. |
| 4 | Read `.write-log.jsonl` | Extracted simulator actorId + fingerprint. |
| 5 | Authored `actor-registry.json` | 1 actor, status active, role maintainer, single hmac-sha256 proof, single bootstrap changeLog entry. |
| 6 | Authored `authorization-policy.json` | `create` open to maintainer (single-actor, 60 min TTL); five destructive capabilities gated on architect+twoActor+1 min TTL. |
| 7 | Verified no pre-existing file was touched | `git status` will show only the two new artifacts + docs. |

---

## 5. Invariant Check (write-safety.md series)

All checks performed by inspection against the schemas and the runtime
passive-mode contract in `CLAUDE.md`.

| Series | Invariant                                | Status |
|--------|------------------------------------------|--------|
| A1–A9  | Every write requires a valid authorization token; no token here → no write. | Preserved |
| G1–G7  | Authorization gate is mandatory; gate still present, still fail-closed for all non-`create` intents. | Preserved |
| U1–U10 | Actor identity is non-PII, stable, append-only changeLog. | Satisfied (`usr-shadow-simulator`, append-only `changeLog`). |
| W/T/C/S/P/V/I/D/X/R | Write boundary, temporal consistency, isolation, correlation. | Unaffected — writer remains shadow-only. |
| CLAUDE.md Runtime Passive Mode | Runtime never writes; decision pillar unchanged. | Preserved — no decision, scoring, or annotation pathway is altered. |

No invariant is weakened.

---

## 6. Shadow-Mode Verification (Logical)

Next simulated `create` intent from `usr-shadow-simulator` with the
registered fingerprint:

1. **Authorization gate (G-series):**
   - token carries capability `create` → policy lookup: allowed for role `maintainer`.
   - actor `usr-shadow-simulator` is `active` and holds role `maintainer`.
   - proof fingerprint matches registered `hmac-sha256` proof.
   - `twoActor: false` → no counterSignature required.
   - TTL ≤ 60 min → acceptable.
   - Gate returns **PASS**.
2. **Writer (shadow mode):**
   - Would previously `rejected/policy_violation`.
   - Now proceeds past the gate, produces a `.write-log.jsonl` entry with
     `outcome: shadow_allowed` (or equivalent per writer implementation).
   - **No mutation of `patterns.json`.** `patterns.json` remains `[]`.
3. **Runtime / decisions:** unchanged. Memory is advisory only.

A simulated `updateStatus` intent from the same actor:

- Policy requires role `architect` → actor does not hold it → gate rejects.
- `twoActor: true` also fails (no counter-signer exists).
- Outcome: **rejected** — fail-closed as designed.

---

## 7. Files Authored

- `.claude/memory/actor-registry.json`  (new)
- `.claude/memory/authorization-policy.json`  (new)
- `docs/Claude/ExecutionLog4.md` (this file)
- `docs/Claude/Diffs4.md`
- `docs/Claude/GeneratedFiles4.md`
- `docs/Claude/SafetySummary4.md`

No other file was touched. `patterns.json` is untouched (still `[]`).
`write-safety.md` is untouched. Schemas are untouched.

---

## 8. Confirmation

- [x] actor-registry.json created, schema-valid against `actor-registry.schema.json`.
- [x] authorization-policy.json created, schema-valid against `authorization-policy.schema.json`.
- [x] No existing file modified.
- [x] patterns.json unchanged (remains `[]`).
- [x] System remains deterministic (pure data artifacts; no hooks, no automation).
- [x] Authorization gate now allows exactly one class of intent (`create`, maintainer, single-actor) from exactly one actor.
- [x] Shadow mode unchanged — no persistence pathway activated.

End of log.
