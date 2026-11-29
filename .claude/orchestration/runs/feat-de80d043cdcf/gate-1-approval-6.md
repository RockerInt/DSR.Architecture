## Plan Hash
0456e9cc43dd3c634ba7959b77898757fd8805e0ad0178ab29c999d78388362c

## Verdict
APPROVE

## Change Level
L1 — The change touches only the out-of-solution release tooling and its fixtures. No public surface and no framework code change, and public_surface_delta is none. Under CLAUDE.md §B this is an internal change with no public surface change. §B Risk Management item 3 does not apply, because no return value, exception type or null behavior of framework code changes.

## Cardinal Rule Review
- C.1: PASS — no `<ProjectReference>` or src/ dependency changes (Architecture §2).
- C.2: PASS — no abstraction package is touched, and ApiDump keeps using only in-box System.Reflection.Metadata (Architecture §3).
- C.3: PASS — there is no surface delta, and the preflight that guards the wire protocol gets more accurate, because a dropped TFM is now named as a consumer break (Architecture §4).
- C.4: PASS — no persistence abstraction changes, and the tooling is provider-neutral.
- C.5: PASS — the plan adds no `[Obsolete]`. It only reports existing `[Obsolete]` additions.

## Checklist
| check | result | evidence |
|-------|--------|----------|
| 1. Acceptance coverage | PASS | (1) §1 "Always compare" and §3 step 3. (2) §1 "Pair assemblies", including the replacement rule, the stated pairing and both paths in every reason. (3) §1 "Classify target framework changes", §1 "Carry the new reason lines" and §3 steps 5 to 7. (4) §1 "Account for one-sided assemblies", including the self-test assertion of the coverage invariant, repeated in §6 phase 1. (5) §1 "Extend the offline fixtures" (a) to (e), with the 32 existing cases unchanged. (6) §1 "Re-validate" and §4.2. (7) §1 "Regenerate" and §3 step 8. Scope: §2, §4.3 and Architecture §2 and §3. CI: §1 "Re-validate" closure condition names 'Release preflight (dry run)', 'Release wiring check' and 'Governance docs check', and says the publish workflow is not changed, enabled or run. |
| 2. Scope respected | PASS | No contradiction with out_of_scope: no version bump, no publish, no src/ or tests/ change, no ApiDump nullability work, no workflow change and no cross-TFM nuspec comparison. The Revision Log R1 adds no scope, and the residual folder reason (Option C) only keeps existing CONFLICT sensitivity. |
| 3. Schema (contracts §2) | PASS | All required sections are present, verbatim and in order, and `## Revision Log` (R1) is present. Outside `## Architecture` there are no file paths: §4.3 now says "the publish workflow", and only the src/ and tests/ roots are mentioned. The plan has no code, no test names and no IEG tier text. |
| 4. Architecture consistency | PASS | §4.3 matches Architecture §4 (C.1 to C.5 all PASS), and nothing is AT_RISK or a VIOLATION. The coarse-reason overlap left open in Architecture §1 is settled in §6 (Option C). The per-root wording for analyzers (§4.1) is non-blocking and left to Stage 2. |
| 5. Change level | PASS | L1, tooling only (see Change Level). |
| 6. Public surface | PASS | constraints.public_surface_delta is "none". §2 says no package, csproj or public surface changes. The report format is a tooling artifact, not a NuGet surface (Architecture §1). |
| 7. Previous revisions | PASS | RR1, the self-test asserts the coverage invariant: addressed in §1 "Account for one-sided assemblies" (third bullet) and §6 phase 1. RR2, CI closure condition: addressed in the §1 "Re-validate" last bullet, which names all three checks and keeps the publish workflow statement. RR3, "publish.yml" removed from §4.3: addressed, §4.3 now says "the publish workflow". |

## Required Revisions
None

## Escalation Reason
None
