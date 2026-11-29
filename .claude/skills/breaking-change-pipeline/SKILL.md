---
name: breaking-change-pipeline
description: "Area — api-contract. Compute the public API delta of a change, map it to the minimum SemVer bump, classify breaking changes, enforce migration artifacts and deprecation phases, and challenge public surface growth. Use on any edit to a public type, member, signature or generic constraint; on [Obsolete]; on remove/rename/replace/v2 mentions; pre-PR and pre-release."
---

# Breaking Change Pipeline

Merged on 2026-11-27 from `breaking-change-pipeline` (classification) and `breaking-change-pipeline` (enforcement).

**Recovery Mode:** a break referenced by an accepted recovery ADR for the 2.0 release is handled per CLAUDE.md §R.1, not rejected.

## Activation

Run on every change touching:
- Any `public` type declaration or member signature, including new ones
- Any generic constraint on a public type
- Any default parameter value on a public method
- Any `[Obsolete]` annotation
- Any mention of remove/rename/replace/v2
- Pre-PR and pre-release

## Claude CAN

- Identify all changed public types and members in a diff
- Classify changes as additive, behavioral, or removal
- Map changes to the minimum SemVer bump
- Detect stealth breaks (semantic changes with identical signatures)
- Verify deprecation artifacts exist
- Challenge new public declarations

## Claude CANNOT

- Run ApiCompat (require the maintainer to provide output)
- Execute binary compatibility checks
- Verify downstream consumer impact automatically
- Verify Roslyn zero-caller analysis (require results)

## Detection Method

1. **Trigger:** Diff touches public declarations, member signatures or generic constraints, or adds `[Obsolete]`
2. **Classify:** Enumerate each changed public symbol; classify it (Hard Constraint 1)
3. **Judge:** Map to SemVer; flag stealth breaks; check deprecation-pipeline compliance and phase evidence for removals
4. **Act:** REJECT incorrect version bumps and missing artifacts; FLAG behavioral changes; CHALLENGE unjustified surface growth
5. **Delegation:** None.

## Hard Constraints

### Classification and SemVer

1. **Every public API change is classified as:**
   - **Additive:** new public type/member, loosened visibility, unsealed type
   - **Behavioral:** semantic change with identical signature (null semantics, exception types, thread-safety)
   - **Removal/Rename:** removed member, tightened visibility, sealed type, renamed member

2. **SemVer mapping (non-negotiable):**
   - Additive → minor bump minimum
   - Behavioral → minor or major depending on contract scope
   - Removal/Rename → major bump

3. **The surface includes:** generic constraints, default parameter values, exception types thrown, null semantics (nullable annotations), thread-safety guarantees, return value semantics.

4. **Adding a method to a public interface is ALWAYS a break**, even with a default implementation, because consumers may implement or mock the interface.

### Breaking Changes

5. **Every breaking change requires three artifacts in the same PR:**
   - New API (replacement)
   - `[Obsolete("Use X. Removed in vY.", error: false)]` shim
   - `DEPRECATIONS.md` entry

6. **Stealth breaks are still breaks:** return value changes, exception types, thread-safety contract changes, null semantics.

### Deprecation Pipeline

- Phase 1: `[Obsolete(error: false)]` + `DEPRECATIONS.md` entry with removal target
- Phase 2: Warnings enabled by default, minimum one minor version
- Phase 3: `error: true`, minimum one minor version
- Phase 4: Removed in a major version after Roslyn confirms zero callers

### Surface Minimization

7. **Default visibility is `internal`.** Public requires justification.
8. **New public extension methods require a cross-package consumer** or a documented use case.
9. **`IReadRepository` is closed at 8 methods** until its ISP split (`CLAUDE.md` F.4). Additions go on segregated interfaces.
10. **Factory methods are preferred over public constructors** for aggregates.
11. **Every new public type/member must justify its existence** against the existing surface.

### Known Pending Breaks

- MongoDB `SaveChangesAsync` semantic mismatch
- `IAnalyticsSpecification` removal (V15 minimum)

## Validation Steps

1. Identify all changed public types and members
2. Classify each change (additive/behavioral/removal)
3. Map to the minimum SemVer bump
4. Report affected packages and consumer blast radius
5. Flag any stealth breaks
6. Check the three artifacts and the deprecation phase for every break

## Veto Behavior

- REJECT a PR bumping patch when the diff contains additive members
- REJECT removal without the three artifacts, or of an `[Obsolete]` member without phase-progression evidence
- REJECT `[Obsolete]` without a removal target version
- REJECT stealth breaks without L3 classification (`CLAUDE.md` §B)
- REJECT single-caller extension methods
- FLAG any behavioral change as requiring explicit acknowledgment
- CHALLENGE any new public declaration (could it be internal?)
- BLOCK additions to `IReadRepository`
