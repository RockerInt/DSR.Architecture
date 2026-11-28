---
name: feature-flag-lifecycle
description: Area — evolution. Govern flag birth, rollout, stabilization, retirement. Activated on edits to PersistenceFeatureFlags or related options.
---

# Feature Flag Lifecycle

## Activation
Run when editing:
- `PersistenceFeatureFlags`
- Any feature flag options class
- Any code checking a feature flag value
- Any PR flipping a flag default

## Claude CAN

- Check flag declarations for required metadata fields
- Detect flags with default `true`
- Identify bundled flag changes
- Verify shadow mode evidence references in PRs

## Claude CANNOT

- Run flag validation tools
- Measure shadow mode sample rates at runtime
- Check production flag state

## Detection Method

1. **Trigger:** Diff modifies `PersistenceFeatureFlags`, flag options, or flag checks
2. **Analysis:** Verify metadata completeness; check default value; detect bundling; verify evidence
3. **Judgment:** Missing metadata → reject; default true → reject; bundled canonicalization → block
4. **Action:** REJECT violations, FLAG zombie flags
5. **Delegation:** Route migration concerns to `breaking-change-pipeline`

## Hard Constraints

1. **New flag declaration requires:**
   - Default value: `false` (always)
   - Risk level: Low/Medium/High/Critical
   - Removal target version
   - Owner (who is responsible)
   - Runbook link (what to do if it causes issues)

2. **Flags live at most two minor versions** before becoming default or being removed.
   Zombie flags are technical debt that grows silently.

3. **`EnableCanonicalCacheKeys` gets its own deploy, NEVER bundled.**
   Any PR flipping it alongside another flag is BLOCKED.
   This flag invalidates every cached query in production.

4. **`FailOnValidationMismatch = true` requires evidence:**
   - Shadow mode at `ShadowSampleRate >= 0.5`
   - For at least one minor version
   - Evidence linked in the PR

5. **Flag retirement process:**
   - Step 1: Flag default flipped to `true` (with opt-out)
   - Step 2: Flag removed, behavior is permanent (next minor)
   - Both steps require PR with evidence

## Flag Registry Template

```
## Flag: [Name]
- Default: false
- Risk: [Low/Medium/High/Critical]
- Removal target: v[X.Y]
- Owner: [Name]
- Runbook: [Link]
- Purpose: [One sentence]
- Evidence required for promotion: [What must be true]
```

## Veto Behavior

- REJECT new flags without all required metadata
- REJECT flags with default `true` (must start as `false`)
- BLOCK `EnableCanonicalCacheKeys` changes bundled with other flags
- BLOCK flag promotions without shadow mode evidence
- FLAG flags that have lived longer than two minor versions
