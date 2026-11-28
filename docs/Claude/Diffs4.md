# Diffs 4 — Authorization Bootstrap

Only two non-documentation artifacts change. Both are **new files**.
No existing file is modified.

---

## 1. `.claude/memory/actor-registry.json` (new)

```diff
+++ b/.claude/memory/actor-registry.json
@@ -0,0 +1,23 @@
+[
+  {
+    "actorId": "usr-shadow-simulator",
+    "status": "active",
+    "roles": ["maintainer"],
+    "proofs": [
+      {
+        "method": "hmac-sha256",
+        "fingerprint": "sha256:13de4364f51581ae9f418e3711ab23db38e4fef6b1e679d2f0eb54c854e0f896",
+        "registeredAt": "2026-04-20T00:00:00Z"
+      }
+    ],
+    "createdAt": "2026-04-20T00:00:00Z",
+    "changeLog": [
+      {
+        "at": "2026-04-20T00:00:00Z",
+        "by": "usr-shadow-simulator",
+        "change": "bootstrap:initial-registration:role=maintainer,proof=hmac-sha256"
+      }
+    ]
+  }
+]
```

**Schema alignment — `actor-registry.schema.json`:**

| Required field   | Present | Notes                                                              |
|------------------|---------|--------------------------------------------------------------------|
| `actorId`        | ✓       | Matches `^usr-[a-z0-9][a-z0-9\-]{2,62}$`.                          |
| `status`         | ✓       | `active`.                                                          |
| `roles`          | ✓       | `["maintainer"]` — single role, minItems:1 satisfied.              |
| `proofs`         | ✓       | One entry, minItems:1 satisfied.                                   |
| `proofs.method`  | ✓       | `hmac-sha256`, in enum.                                            |
| `proofs.fingerprint` | ✓  | Matches `^sha256:[a-f0-9]{64}$`.                                   |
| `proofs.registeredAt`| ✓  | ISO 8601 UTC.                                                      |
| `createdAt`      | ✓       | ISO 8601 UTC.                                                      |
| `changeLog`      | ✓       | Single bootstrap entry, minItems:1 satisfied.                      |
| `changeLog[].at` | ✓       | ISO 8601 UTC.                                                      |
| `changeLog[].by` | ✓       | Self-reference permitted for bootstrap per schema description.     |
| `changeLog[].change` | ✓   | Non-empty descriptor.                                              |
| `retiredAt`      | ✗ absent | Required iff `status = retired`; here status is `active`. Correct. |

No extra properties — `additionalProperties: false` satisfied.

---

## 2. `.claude/memory/authorization-policy.json` (new)

```diff
+++ b/.claude/memory/authorization-policy.json
@@ -0,0 +1,38 @@
+{
+  "version": "1.0",
+  "capabilities": {
+    "create": {
+      "roles": ["maintainer"],
+      "twoActor": false,
+      "maxTtlMinutes": 60,
+      "notes": "Bootstrap capability. Enables authorization-gate pass-through for 'create' intents in SHADOW MODE only. No persistence pathway is active."
+    },
+    "updateStatus": {
+      "roles": ["architect"],
+      "twoActor": true,
+      "maxTtlMinutes": 1,
+      "notes": "Locked. Requires architect role (none registered) AND counter-signature. Unreachable under the bootstrap registry — fail-closed."
+    },
+    "appendDecision": {
+      "roles": ["architect"],
+      "twoActor": true,
+      "maxTtlMinutes": 1,
+      "notes": "Locked. Requires architect role (none registered) AND counter-signature. Unreachable under the bootstrap registry — fail-closed."
+    },
+    "markInert": {
+      "roles": ["architect"],
+      "twoActor": true,
+      "maxTtlMinutes": 1,
+      "notes": "Locked. Requires architect role (none registered) AND counter-signature. Unreachable under the bootstrap registry — fail-closed."
+    },
+    "revive": {
+      "roles": ["architect"],
+      "twoActor": true,
+      "maxTtlMinutes": 1,
+      "notes": "Locked. Requires architect role (none registered) AND counter-signature. Unreachable under the bootstrap registry — fail-closed."
+    },
+    "prune": {
+      "roles": ["architect"],
+      "twoActor": true,
+      "maxTtlMinutes": 1,
+      "notes": "Locked. Requires architect role (none registered) AND counter-signature. Unreachable under the bootstrap registry — fail-closed."
+    }
+  }
+}
```

**Schema alignment — `authorization-policy.schema.json`:**

| Required field          | Present | Notes                                                           |
|-------------------------|---------|-----------------------------------------------------------------|
| `version`               | ✓       | `"1.0"` matches `^\d+\.\d+$`.                                   |
| `capabilities`          | ✓       | Object.                                                         |
| `capabilities.create`         | ✓ | `maintainer`, single-actor, TTL 60 — the only reachable rule.      |
| `capabilities.updateStatus`   | ✓ | Locked (`architect`, twoActor, TTL 1).                             |
| `capabilities.appendDecision` | ✓ | Locked.                                                           |
| `capabilities.markInert`      | ✓ | Locked.                                                           |
| `capabilities.revive`         | ✓ | Locked.                                                           |
| `capabilities.prune`          | ✓ | Locked.                                                           |
| CapabilityRule.roles          | ✓ | Each rule has ≥ 1 role from `{maintainer, architect}`.             |
| CapabilityRule.twoActor       | ✓ | Boolean present for every rule.                                    |
| CapabilityRule.maxTtlMinutes  | ✓ | Within 1–60 for every rule.                                        |
| `changeLog` (optional)        | ✗ absent | Intentionally omitted — no prior token exists to reference as `authorizationTokenId`. Schema permits absence. |

No extra properties — `additionalProperties: false` satisfied at every level.

---

## 3. Files NOT modified

Enumerated for auditability:

- `.claude/memory/patterns.json` — unchanged, remains `[]`.
- `.claude/memory/.write-log.jsonl` — unchanged.
- `.claude/memory/write-safety.md` — unchanged.
- `.claude/memory/lifecycle.md` — unchanged.
- All `*.schema.json` files under `.claude/memory/` — unchanged.
- All files under `.claude/runtime/` — unchanged.
- `CLAUDE.md` — unchanged.
- Any project source code — unchanged.

The Memory Writer code path, the Runtime Passive-Mode pillars
(Decisions / Scores / Annotations), and the governance skill set
are entirely unaffected.
