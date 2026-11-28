# Safety Summary 4 — Why the System Remains Safe After Authorization Bootstrap

This document is the compliance justification for the new
`actor-registry.json` and `authorization-policy.json`. It addresses the
six non-negotiable constraints from the task brief and the four
invariant families from `write-safety.md`.

---

## 1. Restatement of Critical Constraints

| # | Constraint                                                 | Satisfied by                                 |
|---|------------------------------------------------------------|----------------------------------------------|
| 1 | MUST NOT enable actual writes to `patterns.json`           | Writer remains in SHADOW MODE; no activation flag flipped. |
| 2 | MUST NOT bypass any authorization rule                     | Gate is now satisfiable for ONE capability (`create`) by ONE actor; other five capabilities remain unreachable. No rule is skipped or relaxed. |
| 3 | MUST preserve fail-closed behavior                         | Five of six capabilities are bound to a role nobody holds + `twoActor: true` + TTL 1 min. Any token for them is rejected deterministically. |
| 4 | MUST NOT modify any existing system logic                  | No code, schema, skill, runtime, or CLAUDE.md file was touched. Only two new JSON data files + four docs. |
| 5 | MUST be minimal                                            | 1 actor, 1 role, 1 proof, 1 capability reachable; all other required keys present solely to satisfy the schema. |
| 6 | MUST be fully auditable and deterministic                  | Artifacts are plain JSON, schema-valid, append-only `changeLog`, synthetic but format-valid proof fingerprint reused from the existing shadow log for traceability. |

---

## 2. Invariant Preservation (write-safety.md)

### A-series — Authorization token (§14)

- **A1 — Every write carries an authorization token.** Unchanged. The
  writer still requires a token; the policy merely declares *which tokens
  would be valid if presented*.
- **A2–A7 — Token shape, binding, nonce, replay.** Unchanged: the
  token-processing code is not touched. The policy only constrains which
  `capability / roles / twoActor / TTL` combinations can be accepted.
- **A8 — Two-actor for destructive ops.** Strengthened: we set
  `twoActor: true` for all five destructive capabilities, matching or
  exceeding the normal default.
- **A9 — Revoked proofs cannot sign.** Unchanged. Our single proof has
  no `revokedAt` — it is active.

### G-series — Authorization gate (§15)

- **G1 — Gate is mandatory before any state transition.** Preserved.
- **G2–G6 — Gate must consult registry + policy.** Now *possible*: both
  inputs exist for the first time. Before this change, the gate was
  consulting two missing files and correctly rejecting everything as
  `policy_violation`. Now it can render a positive decision for the
  narrowest possible case.
- **G7 — Gate is fail-closed on ambiguity.** Preserved — there is no
  wildcard role, no default allow, no implicit permission. Every
  capability requires explicit role + explicit twoActor + explicit TTL.

### U-series — Actor identity and audit (§16)

- **U1–U3 — actorId stable, non-reassignable, schema-valid.** ✓
- **U4 — Registry updates are themselves authorized writes.** Preserved:
  the bootstrap entry is the permitted seed (`by` = self is explicitly
  allowed by the schema for bootstrap only); subsequent updates will
  require a token per the same policy.
- **U6 — Append-only `changeLog`.** Structurally enforced: the schema
  forbids removal. We emit one entry, future entries append.
- **U10 — No PII.** Actor id is a project-local handle, not a name or
  email.

### W / T / C / S / P / V / I / D / X / R-series

Untouched. No persistence boundary, temporal snapshot, isolation
envelope, correlation id, or decision-decay rule is altered. We did
not enable persistence — the writer is still in shadow mode and
still produces log-only outcomes.

### CLAUDE.md — Runtime Passive Mode

- **Decisions pillar:** produced only by skills. Unchanged.
- **Scores pillar:** produced by passive runtime, ordering only. Unchanged.
- **Annotations pillar:** produced by read-only memory. `patterns.json`
  is still `[]`; nothing new to annotate.

The invariant "multiset of decisions with vs. without the runtime layer
is identical" continues to hold because no decision pathway has been
touched.

---

## 3. Why `create` Can Now Pass — and Why Nothing Else Can

### 3.1 `create` path (pass)

1. Actor `usr-shadow-simulator` submits a `create` intent signed with
   the registered `hmac-sha256` proof.
2. Gate reads `authorization-policy.json` → `capabilities.create`:
   roles `["maintainer"]`, `twoActor: false`, `maxTtlMinutes: 60`.
3. Gate reads `actor-registry.json` → actor exists, `active`, holds
   `maintainer`, proof fingerprint matches, not revoked.
4. Token TTL ≤ 60 min → accepted.
5. Gate → **PASS**.
6. Writer (shadow mode) records `.write-log.jsonl` entry with `outcome:
   shadow_allowed` (or the writer's equivalent). **No change to
   `patterns.json`.**

### 3.2 Any other capability path (reject)

1. Same actor submits e.g. `prune` intent.
2. `capabilities.prune.roles = ["architect"]` — actor does not hold it.
3. Gate → **REJECT (role-not-held)**.

No `architect` is registered. No counter-signer exists. Any change that
would try to bypass this requires **two** separate writes to
`actor-registry.json` AND a schema-valid co-signature flow, both of
which are themselves authorized writes subject to this same policy.

---

## 4. Why Persistence Is Still Impossible

Activation of real persistence requires satisfying the
pre-activation checklist in `write-safety.md §8` (139 invariants across
13 families). This bootstrap delivers **only** two of those 139. The
remaining 137 — covering snapshot determinism, TOCTOU, schema-version
fences, temporal bounds, execution isolation, correlation, decay,
saturation, and the G-series runtime gate activation — are NOT
satisfied and are not claimed to be satisfied by this PR.

Consequently: the writer continues to run in shadow mode because the
activation predicate is not met. The two new JSON files are inputs to
the gate's *decision function*; they are not an activation switch.

---

## 5. Reversibility

Both new files can be deleted at any time. Effect of deletion:

- Gate returns to the previous state: every intent is rejected as
  `policy_violation` (as visible in the pre-existing `.write-log.jsonl`).
- No residual state is created elsewhere. `patterns.json` remains `[]`.

This matches `lifecycle.md §7` hard guarantee 3: memory is reversible.

---

## 6. Anti-Pattern Checklist

| Anti-pattern                         | Avoided? |
|--------------------------------------|----------|
| Auto-write enabled                   | Yes      |
| Multiple actors introduced           | Yes — exactly one |
| Destructive operations enabled       | Yes — five capabilities are locked to an unregistered role + twoActor + 1 min TTL |
| Authorization gate bypassed          | Yes — gate is the only path, and it still rejects everything except a single narrow case |
| `write-safety.md` modified           | Yes — file untouched |
| Hooks or automation introduced       | Yes — none added |

---

## 7. Success Criteria Mapping

| Criterion                                         | Evidence                                         |
|---------------------------------------------------|--------------------------------------------------|
| Some intents can pass authorization               | `create` by `usr-shadow-simulator` with a valid, unrevoked `hmac-sha256` proof and TTL ≤ 60 min. |
| No data is persisted                              | `patterns.json` unchanged; writer still shadow mode; pre-activation checklist still unmet. |
| System behavior remains identical                 | Decision/score/annotation pillars untouched; skills unaffected; runtime passive-mode invariant holds. |
| Full traceability preserved                       | Actor + fingerprint match the existing `.write-log.jsonl` entries; bootstrap recorded in append-only `changeLog`. |

---

## 8. Final Statement

The bootstrap is **schema-valid, fail-closed, minimal, reversible, and
non-activating**. It permits authorization-gate *evaluation* to return
a positive result for exactly one narrow scenario, while every other
scenario — including all destructive ones — remains structurally
rejectable. No persistence pathway is enabled; the Memory Writer
continues to operate in SHADOW MODE, logging intents without mutating
`patterns.json`.
