# Governance System — Hardened Execution Plan (v3)

**Date:** 2026-04-15
**Authority:** Principal Architect / Staff+ Governance Review
**Input:** `docs/Claude/GovernanceSystemUpgradePlan2.md` (Unified Arbitration Plan)
**Baseline Score:** 5.5/10

---

## 0. CRITICAL ANALYSIS OF PLAN 2

Plan 2 is an excellent diagnostic document. Its truth resolution (Section 1)
and enforcement gap map (Section 3) are authoritative. However, the execution
plan (Section 5) has five structural flaws that would delay risk reduction
and inflate implementation cost.

### 0.1 Sequencing Flaws Identified

| Item | In Plan 2 | Should Be | Why |
|------|-----------|-----------|-----|
| Branch protection | Phase 3 (P3-05) | **Phase 1** | GitHub settings toggle. Zero code. Closes the #1 bypass path (direct push to `main`). Delaying this to Phase 3 leaves the highest-risk vector open for 5+ sessions. |
| ApiCompat | Phase 3 (P3-04) | **Phase 2** | Cardinal Rule 3 has ZERO enforcement. Every session without it is a session where breaking API changes can ship. Baseline generation is a one-time cost. |
| Phase 0 as separate phase | Phase 0 (standalone) | **Folded into Phase 1** | Doc corrections are T0 work. Creating a dedicated phase for documentation fixes delays CI work by a full session. Do them in parallel. |
| Forbidden pattern scanner | Phase 1 (P1-05) | **Phase 2** | Valuable but not critical-path. Dependency direction (Cardinal Rule 1) and provider leakage (Cardinal Rule 2) are higher priority. Forbidden patterns are a coverage expansion, not a bypass closure. |
| Fix K.2 violations | Phase 3 (P3-02) | **Phase 2** | Mechanical fixes with zero dependencies. Can be done in parallel with test project creation. Blocking on Phase 3 wastes parallelism. |

### 0.2 Over-Engineering Risks

| Item | Risk | Simplification |
|------|------|----------------|
| P1-02: Modify 13+ publish workflows simultaneously | High blast radius. Any mistake blocks NuGet publishing for all packages. | Fix `publish.yml` only (covers all 12 packages via matrix). Deprecate individual `publish-*.yml` workflows after stabilization. |
| P4-03: Shared conformance test base with `[Theory]`/`MemberData` across providers | Complex shared infrastructure creates coupling between provider test projects. | Each provider gets its own conformance tests. Shared contract is a checklist document, not shared code. |
| P4-05: Governance Health Dashboard | Monitoring, not enforcement. Zero risk reduction. | **Cut entirely.** Revisit only after score reaches 9.0. |
| Phase 0 as gating phase | Blocks enforcement work behind documentation | Merge into Phase 1 as parallel track. |

### 0.3 Hidden Complexity

| Item | Hidden Cost |
|------|-------------|
| P2-03 extracting fitness functions | Requires classifying 69+ fitness functions as cross-cutting vs EF-specific. Some have implicit EF dependencies (e.g., they scan EF-specific paths). The extraction is not a simple file move. |
| P3-04 ApiCompat baseline | Generating baselines for 4 packages requires building each in Release mode, extracting public API surface, and storing it. First-time setup is non-trivial. |
| P1-03 dependency graph validator | Parsing `.csproj` XML and building a directed graph is more complex than a grep scan. Known debt exceptions (EF in Specifications) need allowlisting. |

### 0.4 Enforcement-First Violations

Plan 2 violates its own stated principle ("enforcement precedes expansion"):

- Phase 0 adds zero enforcement (doc-only)
- Phase 1 is strong but omits branch protection (the simplest, highest-ROI gate)
- Phase 2 adds test targets but no new enforcement gates
- Phase 3 finally adds ApiCompat and branch protection — **too late**

Cardinal Rule 3 (public surface is wire protocol) has zero enforcement across
all 4 phases until Phase 3. That is 5-7 sessions where breaking API changes
can still ship to NuGet undetected.

---

## 1. OPTIMIZED EXECUTION PLAN

Three phases. Each is self-contained and delivers measurable enforcement
improvement. No phase depends on completing all items in the previous phase —
only on specific deliverables marked as dependencies.

### Design Principles

1. **Bypass closure first.** The fastest path to risk reduction is closing
   the ways changes reach NuGet without validation.
2. **One workflow, not thirteen.** Fix `publish.yml` (matrix strategy, covers
   all 12 packages). Do not touch individual `publish-*.yml` until stabilized.
3. **Parallel tracks within phases.** Doc fixes, CI work, and mechanical
   code fixes can happen simultaneously.
4. **No rule without enforcement.** If we cannot enforce it in CI by end of
   Phase 2, downgrade it to Tier 2 (advisory).
5. **Score jumps must be front-loaded.** Phase 1 must deliver the largest
   score improvement.

---

## Phase 1 — Critical Enforcement

**Goal:** Close all bypass paths. Establish multi-package CI. Protect NuGet.
**Sessions:** 1-2
**Risk level:** LOW-MEDIUM (additive workflows, GitHub settings, doc fixes)
**Score target:** 5.5 → 7.5 (+2.0)

This phase has 3 parallel tracks that can execute simultaneously.

### Track A: Bypass Closure (CRITICAL — do first)

#### P1-01: Enable Branch Protection on `main`

- **Action:** GitHub repository settings:
  - Require pull request before merging
  - Require status checks to pass before merging
  - Disallow direct pushes to `main`
  - Disallow force pushes
- **Effort:** 5 minutes. Zero code.
- **Impact:** Eliminates the #1 bypass path. All changes must go through PR.
  Combined with P1-02, every NuGet publish now requires CI to pass.
- **Dependencies:** None
- **Risk:** LOW. Reversible in settings. May require adding the repository
  admin as bypass actor for emergency hotfixes.

#### P1-02: Add Validation Gate to `publish.yml`

- **File:** `.github/workflows/publish.yml`
- **Change:** Insert validation jobs BEFORE pack/push:
  1. `validate` job: `dotnet build -c Release -p:TreatWarningsAsErrors=true`
     for the matrix project
  2. `test` job: Run test projects that reference the changed package
     (if any exist). If no test project exists for the package, build-only
     gate still applies.
  3. `build-and-publish` job: `needs: [validate, test]`
- **Also:** Update SDK version from `dotnet-version: '10.0.x'` (already
  correct in main publish.yml; verify individual workflows).
- **DO NOT** modify the 12 individual `publish-*.yml` workflows yet. They
  are triggered by `workflow_dispatch` — branch protection + P1-01 reduces
  their risk. Consolidate them into `publish.yml` in Phase 3.
- **Impact:** Breaking changes, build failures, and test failures cannot
  ship to NuGet through the primary publish path.
- **Dependencies:** None
- **Risk:** MEDIUM. Test failures in unrelated packages could block publish.
  Mitigation: scope test execution to packages that depend on the changed
  package. Accept coupling as a safety feature for now.

#### P1-03: Fix `dependency-drift` Swallowed Exit Code

- **File:** `.github/workflows/architecture-gates.yml`
- **Change:** Remove `|| echo "Warning..."` from the `dependency-drift` job.
  Let `dotnet outdated --fail-on-updates` fail the job when internal packages
  are outdated.
- **Effort:** One-line change.
- **Impact:** Dependency drift becomes blocking instead of advisory.
- **Dependencies:** None
- **Risk:** LOW. If it blocks too aggressively, revert the single line.

### Track B: Cardinal Rule Enforcement (HIGH)

#### P1-04: Create Multi-Package CI Workflow

- **File:** `.github/workflows/ci.yml` (new)
- **Trigger:** `pull_request` and `push` to `main` on `src/**` and `tests/**`
- **Jobs:**
  1. `build-all` — `dotnet build` entire solution,
     `-p:TreatWarningsAsErrors=true`
  2. `test-all` — Run all existing test projects (EF, Caching, Mongo, EDA)
  3. `dependency-direction` — Parse all `.csproj` files, validate dependency
     graph (see P1-05)
  4. `provider-leakage` — Grep scan for provider namespaces in abstraction
     packages (see P1-06)
- **Impact:** 11 previously unmonitored packages now fail CI on build errors.
  4 test projects run on every PR.
- **Dependencies:** None
- **Risk:** LOW. Additive workflow. Does not modify existing gates.

#### P1-05: Dependency Direction Validator

- **Within:** `.github/workflows/ci.yml` (job: `dependency-direction`)
- **Method:** Script that parses `<ProjectReference>` from all `.csproj` files
  and validates the directed graph:
  - `Domain` → zero `ProjectReference` elements
  - `Domain.Specifications` → only `Domain` (exception: EF Core — tracked
    as DEBT-001, allowlisted with comment citing debt ID)
  - `Persistence.Abstractions` → only `Domain.Specifications` + `Domain`
  - `Application` → only `Persistence.Abstractions` (+ transitive)
  - `Infrastructure.*` → references flow downward only
- **Implementation:** Simple bash script with `grep` + validation. No need
  for a full graph library. The dependency rules are a finite, enumerable
  set of allowed references per package.
- **Impact:** Cardinal Rule 1 enforced across ALL packages on every PR.
- **Dependencies:** P1-04 (CI workflow exists)
- **Risk:** LOW. Known debt exceptions are allowlisted explicitly.

#### P1-06: Provider Leakage Scanner

- **Within:** `.github/workflows/ci.yml` (job: `provider-leakage`)
- **Method:** Grep scan for provider-specific namespaces in packages that
  must remain provider-agnostic:
  - Scan targets: `Domain/`, `Domain.Specifications/`, `Persistence.Abstractions/`,
    `Application/`
  - Prohibited patterns: `Microsoft.EntityFrameworkCore`, `MongoDB`,
    `Dapper`, `StackExchange.Redis`
  - Known exceptions (allowlisted with debt ID):
    - `Domain.Specifications` → EF Core (DEBT-001)
    - `Utilities` → `MongoDB.Bson` (DEBT-002)
- **Impact:** Cardinal Rule 2 enforced. New provider leakage fails CI.
- **Dependencies:** P1-04 (CI workflow exists)
- **Risk:** LOW. Grep-based, easy to debug.

### Track C: Constitutional Corrections (parallel, T0 autonomy)

These are the doc fixes from Plan 2's Phase 0. They execute in parallel
with Track A/B. Zero code changes, zero risk.

#### P1-07: Fix K.2.1/K.2.5 Contradiction

- **File:** `CLAUDE.md`
- **Change:** Amend K.2.1 to scope Guid.NewGuid() prohibition. Permitted in
  test infrastructure for unique database names (per K.2.5) and test
  isolation identifiers.
- **Source:** Plan 2, P0-01

#### P1-08: Update Known Architectural Debt

- **File:** `CLAUDE.md` Section J
- **Change:**
  - REMOVE: `Infrastructure.Caching -> Application` (verified fixed)
  - REMOVE: `IReadRepository at 16 methods` (verified: 8 methods)
  - KEEP all other entries (independently verified as current)
- **Source:** Plan 2, P0-02

#### P1-09: Fix Stale Counts and References

- **File:** `CLAUDE.md`
- **Change:** "23 skills, 9 concern areas" → "31 skills, 10 concern areas"
- **Source:** Plan 2, P0-03

#### P1-10: Complete DEPRECATIONS.md

- **File:** `DEPRECATIONS.md`
- **Change:** Add entries for 7 missing `[Obsolete]` symbols (5x WebUtilities
  sync methods, 2x TryCatchExtensions sync wrappers). All with removal
  version v2.0.0.
- **Impact:** Cardinal Rule 5 fully satisfied (9/9 symbols tracked).
- **Source:** Plan 2, P0-06

#### P1-11: Populate ARCHITECTURE_BACKLOG.md

- **File:** `ARCHITECTURE_BACKLOG.md`
- **Change:** Add all verified debt and violation entries from Plan 2 §1.8.
  DEBT-001 through DEBT-006, VIOLATION-001 through VIOLATION-004.
- **Source:** Plan 2, P0-07

#### P1-12: Fix Phase 4 Report and Testing-Governance-Plan Alignment

- **Files:** `TestGovernanceEnforcementReportPhase4.md`,
  `Testing-Governance-Plan.md`
- **Change:** Reclassify K.2.7/K.2.2 as "T0-Grandfathered". Add authority
  note to Testing-Governance-Plan.
- **Source:** Plan 2, P0-04 + P0-05

### Phase 1 — Score Impact Analysis

| Dimension | Before | After | Why |
|-----------|--------|-------|-----|
| CI enforcement coverage | 2/10 | 6/10 | Multi-package CI, publish gates, 2 Cardinal Rule scanners |
| Self-governance | 1/10 | 2/10 | Doc fixes correct drift, but no CI meta-validation yet |
| Debt tracking | 4/10 | 6/10 | Backlog populated, DEPRECATIONS.md complete |
| **Weighted Score** | **5.5** | **7.5** | +2.0 points |

### Phase 1 — What This Buys You

After Phase 1, the following bypass paths are closed:

| Bypass | Status |
|--------|--------|
| Push directly to `main` | **CLOSED** (branch protection) |
| Publish with zero tests | **CLOSED** (publish validation gate) |
| New dependency violation | **CLOSED** (CI dependency validator) |
| New provider leakage | **CLOSED** (CI leakage scanner) |
| GitHub UI merge without Claude | **MITIGATED** (CI gates run regardless of who merges) |

Remaining open bypasses (addressed in Phase 2-3):

| Bypass | Status |
|--------|--------|
| Breaking API change (no ApiCompat) | Open — Phase 2 |
| `workflow_dispatch` publish | Partially mitigated — Phase 3 |
| Modify workflows/CLAUDE.md silently | Open — Phase 3 |
| Forbidden patterns in 11 packages | Open — Phase 2 |

---

## Phase 2 — Coverage Expansion

**Goal:** Create enforcement targets for dead-zone rules. Add ApiCompat.
Extend scanning to all packages. Fix known violations.
**Sessions:** 3-5
**Risk level:** MEDIUM (new test projects, fitness function extraction,
ApiCompat tooling)
**Score target:** 7.5 → 8.5 (+1.0)

Phase 2 has 3 parallel tracks. Track A is the critical path.

### Track A: Structural Enforcement (CRITICAL)

#### P2-01: Add ApiCompat to Abstraction Packages

- **Method:** Add `Microsoft.DotNet.ApiCompat.Task` NuGet package to:
  - `Persistence.Abstractions`
  - `Domain`
  - `Domain.Specifications`
  - `Application`
- **Baseline:** Generate initial API surface baseline per package, stored
  in `api/{PackageName}.baseline.txt`.
- **CI integration:** Add `api-compat` job to `ci.yml`. Runs on every PR.
  Fails on any breaking change (removed types, changed signatures, removed
  interface members).
- **Update workflow:** When a breaking change is intentional, the PR must
  update the baseline file. The diff makes the break visible in code review.
- **Impact:** Cardinal Rule 3 ("public surface is wire protocol") gains
  enforcement. Breaking API changes fail CI. This is the single highest-value
  remaining enforcement gap.
- **Dependencies:** P1-04 (CI workflow)
- **Risk:** MEDIUM. Initial baseline generation requires careful validation.
  Mitigation: generate baselines from current `main` (which is the published
  state), so any subsequent change is diff'd against what consumers already
  have.

#### P2-02: Extract Cross-Cutting Fitness Functions

- **From:** `EntityFramework.Tests/FitnessFunctions/`
- **To:** `tests/Dsr.Architecture.Governance.Tests/`
- **Classification rule:**
  - **Move** if the fitness function scans paths outside
    `Infrastructure.Persistence.EntityFramework` (dependency direction,
    provider leakage, test infrastructure visibility, naming conventions,
    forbidden patterns across `src/`)
  - **Keep in EF** if it scans only EF-specific code (query plan validation,
    EF reflection elimination, compiled query stability)
- **CI:** Add `governance-tests` job to `ci.yml` that runs independently
  of EF tests. Trigger on `src/**`, `tests/**`, and `.claude/**`.
- **Impact:** Eliminates the Tier 0 single point of failure. Governance
  enforcement survives EF test project failures, path filter changes, or
  test filtering.
- **Dependencies:** P1-04 (CI workflow)
- **Risk:** MEDIUM. Some fitness functions may have implicit EF dependencies
  (e.g., scanning EF-specific paths as part of a broader scan). Each
  function must be individually verified to compile and pass without EF
  project references.

#### P2-03: Forbidden Pattern Scanner (All Packages)

- **Within:** `.github/workflows/ci.yml` (job: `forbidden-patterns`)
- **Scope:** All `src/**/*.cs` files
- **Patterns:**
  - `Newtonsoft.Json` in using directives
  - `dynamic` in method/property signatures (new code only — grep for
    `dynamic` excluding known allowlisted files)
  - `.Result`, `.Wait()`, `.GetAwaiter().GetResult()` (excluding comments
    and test code)
  - `Expression.Invoke` in specification code
  - `class.*Helper`, `class.*Util`, `class.*Manager`
- **Impact:** Section F enforcement extends from 1 package to 14.
- **Dependencies:** P1-04 (CI workflow)
- **Risk:** LOW. Grep-based scanner. May need allowlisting for existing
  violations — track as debt, do not block the scanner.

### Track B: Test Estate (HIGH)

#### P2-04: Create Domain Test Project

- **Path:** `tests/Dsr.Architecture.Domain.Tests/`
- **References:** `Dsr.Architecture.Domain` ONLY
- **Initial tests:**
  - Aggregate validation (valid + invalid inputs, `ValidationCollector`)
  - Value object equality (`Equals`, `GetHashCode`, `operator==`)
  - Domain event emission (state change → events populated)
  - Entity identity (Id assignment, equality)
- **Fitness functions:**
  - FF-D01: Zero I/O references in Domain project
  - FF-D02: No infrastructure package references in Domain.csproj
- **Impact:** K.6 Domain module rules gain an enforcement target. Pure unit
  tests, sub-second execution.
- **Dependencies:** P1-04 (CI runs tests)
- **Risk:** LOW. Pure domain logic, zero infrastructure.

#### P2-05: Create Application Test Project

- **Path:** `tests/Dsr.Architecture.Application.Tests/`
- **References:** `Application`, `Domain`, mock framework
- **Initial tests:**
  - Behavior pipeline ordering (Authorization → Validation → Transaction)
  - Command handler mock boundaries (mock `IWriteRepository`, real domain)
  - Query handler side-effect verification (no writes)
  - Idempotency behavior (duplicate command detection)
- **Fitness functions:**
  - FF-A01: No infrastructure package references
  - FF-A02: Mock boundary enforcement (no domain type mocks)
- **Impact:** 7 behaviors with zero test coverage gain enforcement.
- **Dependencies:** P1-04 (CI runs tests)
- **Risk:** LOW. Mock-based tests, no Testcontainers needed.

### Track C: Violation Cleanup (parallel, mechanical)

#### P2-06: Fix K.2 Violations

- **Scope:** 16 verified violations across 9 files (Plan 2, §1.8):
  - Replace `Guid.NewGuid()` in test logic with deterministic values or
    seeded factory
  - Replace `DateTimeOffset.UtcNow` with injected `TimeProvider`
  - Add justification comment to `[Collection("MongoIntegration")]`
  - Specify exception types in bare catch blocks
- **Impact:** Clean baseline for Tier 0 testing invariants.
- **Dependencies:** None (can start immediately)
- **Risk:** LOW. Mechanical refactoring. Each fix is independently verifiable.

#### P2-07: Downgrade Unenforceable Rules

- **Rules to downgrade (Tier 1 → Tier 2):**
  - K.3.6 (property-based tests) — zero infrastructure exists
  - K.3.7 (spec fuzz tests) — zero infrastructure exists
- **Rules to amend:**
  - K.2.7 — scope FluentAssertions mandate to behavioral test assertions.
    Fitness function structural assertions exempt.
- **File:** `CLAUDE.md`
- **Principle:** No rule at Tier 1 (REJECT) without a path to enforcement
  within 2 phases. Rules without enforcement are aspirational — Tier 2
  (PROPOSE) is the honest classification.
- **Promotion criteria documented:** Promote back to Tier 1 when first
  reference implementation ships and CI can validate.

### Phase 2 — Score Impact Analysis

| Dimension | Before | After | Why |
|-----------|--------|-------|-----|
| CI enforcement coverage | 6/10 | 8/10 | ApiCompat, forbidden patterns, governance tests decoupled |
| Self-governance | 2/10 | 3/10 | Fitness functions independent of EF |
| Debt tracking | 6/10 | 7/10 | Violations fixed, unenforceable rules honestly classified |
| Testing governance | 8/10 | 8.5/10 | Domain + Application test projects exist |
| **Weighted Score** | **7.5** | **8.5** | +1.0 points |

### Phase 2 — What This Buys You

| Previously Open Bypass | Status |
|------------------------|--------|
| Breaking API change | **CLOSED** (ApiCompat) |
| Forbidden patterns in 11 packages | **CLOSED** (all-package scanner) |
| Governance SPOF in EF tests | **CLOSED** (extracted governance tests) |
| No Domain/Application test targets | **CLOSED** (new test projects) |

---

## Phase 3 — Hardening

**Goal:** Promote report-only enforcement to blocking. Close meta-governance
gaps. Consolidate infrastructure.
**Sessions:** 6-8
**Risk level:** LOW-MEDIUM (promoting existing gates, consolidation)
**Score target:** 8.5 → 9.0+ (+0.5)

Phase 3 only executes after Phase 1 and Phase 2 are stable. "Stable" means:
CI is green for 2+ consecutive PRs, no false-positive blocks, no emergency
reverts of governance workflows.

### P3-01: Fix FF-T01 and Promote to Blocking

- **Scope:** Convert 34 public types in test `Infrastructure/` directories
  to `internal`. Add `[assembly: InternalsVisibleTo("...")]` where needed.
- **Then:** Remove report-only flag. FF-T01 becomes CI-blocking.
- **Impact:** Stops training developers to ignore governance output.
- **Dependencies:** P2-02 (fitness functions in governance project)
- **Risk:** LOW. Visibility changes only. Tests still compile via
  InternalsVisibleTo.

### P3-02: Promote FF-T08/T09/T10 to Hard Block

- **Scope:** After P2-06 fixes K.2 violations, these fitness functions
  should pass. Promote from report-only to CI-blocking.
- **Impact:** Tier 0 testing invariants become hard gates. Tier semantics
  fully restored.
- **Dependencies:** P2-06 (violations fixed)

### P3-03: Implement Directory.Packages.props

- **File:** `Directory.Packages.props` (new)
- **Change:** Centralize all NuGet package versions from 12+ `.csproj`
  files. Enable `<ManagePackageVersionsCentrally>`.
- **Impact:** Silent version divergence between packages becomes impossible.
  Removes DEBT-003 from backlog.
- **Dependencies:** None
- **Risk:** LOW. Well-documented .NET feature. One-time migration.

### P3-04: Governance Artifact Validation

- **Within:** `ci.yml` or governance test project
- **Validates:**
  - CLAUDE.md Section J skill count matches `.claude/skills/` file count
  - Every skill referenced in CLAUDE.md exists as a file
  - Every skill file has required sections
  - ARCHITECTURE_BACKLOG.md covers all Section J Known Debt items
  - DEPRECATIONS.md covers all `[Obsolete]` attributes in source
- **Impact:** Meta-governance gap closed. Constitutional drift becomes a
  CI failure.
- **Dependencies:** P1-04 (CI workflow)
- **Risk:** LOW. Read-only validation.

### P3-05: Consolidate Publish Workflows

- **Change:** Deprecate the 12 individual `publish-*.yml` workflows.
  `publish.yml` with matrix strategy already covers all packages.
  Individual workflows are redundant attack surface.
- **Method:**
  1. Verify `publish.yml` covers all 12 packages (already does)
  2. Add validation gates to `publish.yml` (already done in P1-02)
  3. Remove `workflow_dispatch` trigger from individual workflows (or
     delete them entirely if not needed for manual publishing)
- **Impact:** Closes the `workflow_dispatch` bypass for individual packages.
  Single publish pathway with validation.
- **Dependencies:** P1-02 (publish.yml has validation)
- **Risk:** MEDIUM. Must verify no external tooling depends on individual
  workflow dispatch. Check GitHub Actions usage logs first.

### P3-06: Cross-Provider Conformance Tests

- **Approach:** NOT a shared test base with `[Theory]`/`MemberData` (too
  complex, creates coupling). Instead:
  - Document a **conformance checklist** in
    `docs/Claude/Provider-Conformance-Checklist.md` listing every
    `IReadRepository` / `IWriteRepository` method.
  - Each provider test project (EF, Mongo, Dapper) implements its own
    conformance test class covering the checklist.
  - A governance fitness function validates that each provider test project
    has a class named `*ConformanceTests` with test methods matching the
    checklist.
- **Impact:** Cardinal Rule 4 (cross-provider parity) gains enforcement.
  K.2.11 (conformance suites) becomes structurally possible.
- **Dependencies:** P2-04, P2-05 (test projects exist)
- **Risk:** MEDIUM. Dapper is alpha — its conformance test will expose gaps,
  which is the point.

### P3-07: Create Dapper Test Project

- **Path:** `tests/Dsr.Architecture.Infrastructure.Persistence.Dapper.Tests/`
- **Infrastructure:** Testcontainers SQL Server
- **Initial tests:** Conformance tests per P3-06 checklist
- **Priority:** LOW-MEDIUM. Dapper is alpha quality. Tests will quantify
  the parity gap.
- **Dependencies:** P3-06 (conformance checklist exists)

### Phase 3 — Score Impact Analysis

| Dimension | Before | After | Why |
|-----------|--------|-------|-----|
| CI enforcement coverage | 8/10 | 9/10 | All fitness functions blocking, publish consolidated |
| Self-governance | 3/10 | 7/10 | Artifact validation, meta-governance CI |
| Debt tracking | 7/10 | 8/10 | Directory.Packages.props, conformance visibility |
| **Weighted Score** | **8.5** | **9.0** | +0.5 points |

---

## 2. CRITICAL PATH EXTRACTION

The **minimum** set of changes required to prevent the three highest-risk
scenarios:

### Risk: Breaking API change ships to NuGet

**Minimum fix (2 items):**
1. P1-01 — Branch protection (prevent direct push)
2. P1-02 — Publish validation gate (build + test before pack/push)

**Full fix (add 1 item):**
3. P2-01 — ApiCompat (detect breaking changes specifically)

### Risk: Dependency direction violation ships

**Minimum fix (2 items):**
1. P1-01 — Branch protection (prevent direct push)
2. P1-05 — Dependency direction validator in CI

### Risk: All governance enforcement lost

**Minimum fix (2 items):**
1. P2-02 — Extract fitness functions from EF project
2. P3-04 — Governance artifact validation

### Absolute Minimum Viable Enforcement

If you can only do 3 things from the entire plan:

1. **P1-01: Branch protection** — 5 minutes, closes #1 bypass
2. **P1-02: Publish validation gate** — 1 hour, prevents shipping broken packages
3. **P1-04 + P1-05: CI workflow with dependency validator** — 2 hours,
   enforces Cardinal Rule 1 across all packages

These 3 items alone move the score from 5.5 to ~7.0.

---

## 3. ITEMS CUT FROM PLAN 2

| Plan 2 Item | Disposition | Reason |
|-------------|-------------|--------|
| P4-05 (Governance Health Dashboard) | **CUT** | Monitoring, not enforcement. Zero risk reduction. Revisit at 9.0+. |
| Phase 0 as standalone phase | **MERGED** into Phase 1 Track C | Doc fixes should not gate enforcement work. |
| Individual publish workflow fixes | **DEFERRED** to Phase 3 consolidation | Fix `publish.yml` once. Don't touch 12 files simultaneously. |
| P4-03 shared `[Theory]`/`MemberData` test base | **SIMPLIFIED** to checklist + per-provider implementation | Shared test infrastructure creates coupling. Conformance is a contract, not shared code. |

---

## 4. RULE ENFORCEMENT TIMELINE

When each Cardinal Rule gains CI enforcement:

| Cardinal Rule | Current | After Phase 1 | After Phase 2 | After Phase 3 |
|---------------|---------|---------------|---------------|---------------|
| 1. Dependencies inward | 1 fitness function (EF only) | **CI validator (all packages)** | Governance tests (independent) | Blocking |
| 2. Provider concepts in providers | Zero | **CI scanner (all packages)** | Governance tests (independent) | Blocking |
| 3. Public surface = wire protocol | Zero | Zero | **ApiCompat (4 packages)** | Blocking |
| 4. Cross-provider parity | Zero | Zero | Zero | **Conformance tests** |
| 5. Deprecation pipeline | Partial (2/9) | **Complete (9/9)** | Maintained | Artifact validation |

**Cardinal Rule enforcement %:**
- Current: ~10%
- After Phase 1: ~50%
- After Phase 2: ~70%
- After Phase 3: ~90%

---

## 5. RISK REGISTER

| Risk | Phase | Likelihood | Mitigation |
|------|-------|------------|------------|
| Publish validation gate blocks legitimate publish | 1 | MEDIUM | Scope test execution to changed package + dependencies. Accept some coupling as safety. |
| ApiCompat baseline drift | 2 | LOW | Baseline stored in git. Intentional breaks update baseline in same PR. |
| Fitness function extraction breaks some tests | 2 | MEDIUM | Verify each function compiles independently before merging. |
| Branch protection blocks emergency hotfix | 1 | LOW | Add repository admin as bypass actor. Document emergency procedure. |
| Dependency validator false positive on known debt | 1 | LOW | Allowlist with debt ID comment. Review allowlist quarterly. |
| CI workflow becomes bottleneck (slow) | 1-2 | MEDIUM | Run independent jobs in parallel. Cache NuGet packages. |

---

## 6. SUCCESS CRITERIA

The plan is complete when:

- [ ] Zero bypass paths allow unvalidated code to reach NuGet
- [ ] All 5 Cardinal Rules have CI enforcement (at least scanner-level)
- [ ] Fitness functions are decoupled from any single provider project
- [ ] All Tier 0 rules are either CI-enforced or honestly downgraded
- [ ] Governance system can detect drift in its own artifacts
- [ ] Score reaches 9.0/10 on the Plan 2 weighted methodology

---

## 7. EXECUTION ORDER SUMMARY

```
Session 1:  P1-01 (branch protection)
            P1-02 (publish gate)
            P1-03 (fix dependency-drift)
            P1-07..P1-12 (doc fixes — parallel)

Session 2:  P1-04 (ci.yml)
            P1-05 (dependency validator)
            P1-06 (provider leakage scanner)

Session 3:  P2-01 (ApiCompat)
            P2-06 (fix K.2 violations — parallel)
            P2-07 (downgrade unenforceable rules — parallel)

Session 4:  P2-02 (extract fitness functions)
            P2-03 (forbidden pattern scanner)
            P2-04 (Domain test project)

Session 5:  P2-05 (Application test project)
            P3-01 (fix FF-T01 + promote)
            P3-02 (promote FF-T08/T09/T10)

Session 6:  P3-03 (Directory.Packages.props)
            P3-04 (governance artifact validation)
            P3-05 (consolidate publish workflows)

Session 7:  P3-06 (conformance checklist + tests)
            P3-07 (Dapper test project)
```

**Total: ~7 sessions to reach 9.0/10.** Front-loaded: score reaches 7.5
after 2 sessions (vs Plan 2's 3+ sessions to reach same milestone).

---

## Appendix: Plan 2 → Plan 3 Mapping

| Plan 2 ID | Plan 3 ID | Change |
|------------|-----------|--------|
| P0-01 | P1-07 | Merged into Phase 1 |
| P0-02 | P1-08 | Merged into Phase 1 |
| P0-03 | P1-09 | Merged into Phase 1 |
| P0-04 | P1-12 | Merged into Phase 1 |
| P0-05 | P1-12 | Merged into Phase 1 |
| P0-06 | P1-10 | Merged into Phase 1 |
| P0-07 | P1-11 | Merged into Phase 1 |
| P1-01 | P1-04 | Renumbered |
| P1-02 | P1-02 | Simplified (1 workflow, not 13) |
| P1-03 | P1-05 | Renumbered |
| P1-04 | P1-06 | Renumbered |
| P1-05 | P2-03 | **Moved to Phase 2** (coverage, not critical path) |
| P1-06 | P1-03 | Renumbered |
| P2-01 | P2-04 | Renumbered |
| P2-02 | P2-05 | Renumbered |
| P2-03 | P2-02 | Renumbered |
| P3-01 | P3-01 | Unchanged |
| P3-02 | P2-06 | **Moved to Phase 2** (mechanical, no dependencies) |
| P3-03 | P3-02 | Renumbered |
| P3-04 | P2-01 | **Moved to Phase 2** (Cardinal Rule 3 is critical) |
| P3-05 | P1-01 | **Moved to Phase 1** (5-minute settings change) |
| P4-01 | P3-04 | Moved to Phase 3 |
| P4-02 | P3-03 | Moved to Phase 3 |
| P4-03 | P3-06 | **Simplified** (checklist, not shared code) |
| P4-04 | P3-07 | Unchanged |
| P4-05 | — | **CUT** |
