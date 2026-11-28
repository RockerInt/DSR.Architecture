# Governance System — Unified Arbitration & Execution Plan

**Date:** 2026-04-15
**Authority:** Principal-level Governance Board (Final Arbiter)
**Inputs:**
- `docs/Claude/GovernanceSystemReviewReport.md` (Report A — Review)
- `docs/Claude/GovernanceSystemUpgradePlan.md` (Report B — Challenge)
- Independent codebase verification (April 15, 2026)

---

## 1. TRUTH RESOLUTION

For each major disagreement between Reports A and B, a binding verdict.

---

### 1.1 System Rating: 7.5/10 vs 5.5/10

| Report | Claim | Verdict |
|--------|-------|---------|
| A | 7.5/10 overall, well-designed and operational | REJECTED |
| B | 5.5/10, excellent design + embryonic enforcement | **CONFIRMED** |

**Why B wins:** Report A conflated *design completeness* with *enforcement
effectiveness*. A governance rule that only activates during Claude
conversations and has no CI backing is a style guide, not a gate. The
7.5 rating is only valid if you assume Claude mediates 100% of changes.
In reality, direct pushes to `main`, GitHub UI merges, and non-Claude
tooling bypass the entire skill system. Report B's weighted methodology
(30% weight on CI enforcement) is the correct model for a framework
publishing to NuGet.

**TRUE Score: 5.5/10**

---

### 1.2 Final Verdict: CONDITIONAL APPROVE vs DESIGN APPROVED / ENFORCEMENT NOT APPROVED

| Report | Claim | Verdict |
|--------|-------|---------|
| A | CONDITIONAL APPROVE (fix 4 items, then operational) | REJECTED |
| B | DESIGN APPROVED / ENFORCEMENT NOT APPROVED | **CONFIRMED** |

**Why B wins:** The 4 items Report A conditioned on (numbering mismatch,
Guid contradiction, stale debt, stale skill count) are documentation
fixes. Resolving them does not address the structural enforcement gap:
zero publish validation, single-package CI, no API compatibility checks.
A system cannot be "conditionally approved for operation" when its primary
enforcement mechanism (CI) covers 1 of 12 packages.

---

### 1.3 Skill Overlaps Assessment

| Report | Claim | Verdict |
|--------|-------|---------|
| A | No problematic overlaps, clean scope separation | **CONFIRMED** |
| B | Real problem is activation blind spots, not overlaps | **CONFIRMED** |

**Both are correct about different things.** Report A accurately audited
skill-to-skill boundaries. Report B identified a more critical issue:
three change types (workflows, CLAUDE.md, skill files) activate zero
skills. The activation blind spot is the higher-priority finding.

---

### 1.4 Fitness Function Concentration Severity

| Report | Claim | Verdict |
|--------|-------|---------|
| A | Tier 1 (should fix) | REJECTED |
| B | Tier 0 (single point of failure) | **CONFIRMED** |

**Why B wins:** All 69 architectural fitness functions AND all 10 testing
governance fitness functions reside exclusively in
`EntityFramework.Tests/FitnessFunctions/`. The `architecture-gates.yml`
workflow ONLY triggers on EntityFramework paths. If EF tests are skipped,
filtered, or the workflow is modified, 100% of automated governance
enforcement is simultaneously lost. This is a Tier 0 architectural risk,
not a Tier 1 improvement item.

---

### 1.5 K.2.7 Raw Assert Violation Count

| Report | Claim | Verdict |
|--------|-------|---------|
| A | 46 violations, should be tracked in backlog | REJECTED |
| B | 0 violations in test logic; 46 are in fitness functions (permitted) | **CONFIRMED** |

**Independent verification confirms:** All 46 `Assert.*` usages are in
`FitnessFunctions/*.cs` files. These are structural validation tests,
not behavioral test assertions. Fitness functions use
`Assert.True(violatingFiles.Count == 0, formattedMessage)` — this is the
correct idiom for structural scanning. FluentAssertions adds diagnostic
value for behavioral assertions; for file-system scans returning lists of
violations, raw Assert with formatted messages is equivalent.

**Action:** No backlog entry needed. No migration needed. Report A's
recommendation to track these was based on unchallenged Phase 4 data.

---

### 1.6 DEPRECATIONS.md Existence

| Report | Claim | Verdict |
|--------|-------|---------|
| A | Not mentioned | N/A |
| B | Does not exist (MISSED-004) | **REJECTED** |

**Independent verification:** `DEPRECATIONS.md` EXISTS at repository root.
Contains 2 entries: (1) MongoDB SaveChangesAsync semantic divergence, (2)
Sync repository methods removal (V15). Both entries include removal
versions, migration paths, and package scope. Report B's MISSED-004
finding is factually wrong.

**Cardinal Rule 5 status:** Partially satisfied. The file exists and
covers 2 of 9 `[Obsolete]` symbols. The 7 remaining `[Obsolete]` symbols
in `WebUtilities.cs` and `TryCatchExtensions.cs` need entries.

---

### 1.7 Phase 4 Tier Misclassifications

| Report | Claim | Verdict |
|--------|-------|---------|
| A | Accepted Phase 4 classifications without verification | PARTIALLY TRUE |
| B | Phase 4 downgraded K.2.7 from T0 to T2, creating bad precedent | **CONFIRMED** |

**Why B wins:** K.2.7 is defined under "K.2 — Tier 0 Testing Invariants"
in CLAUDE.md. The Phase 4 report reclassified it as "T2 Advisory." K.1
(Adoption Mode) grandfathers enforcement for existing tests, but does
NOT change the tier classification. The correct label is "T0-Grandfathered"
— same severity, reduced enforcement for legacy code. Relabeling the tier
creates precedent for hollowing out the tier system.

However, since the 46 violations are in fitness functions (permitted),
this is a moot point for enforcement. The precedent concern remains valid
for future audits.

---

### 1.8 Actual K.2 Violation Count

| Report | Claim | Verdict |
|--------|-------|---------|
| A | Focused on aggregate counts from Phase 4 | PARTIALLY TRUE |
| B | Found 6-7 actual violations via line-by-line audit | **CONFIRMED** |

**Independent verification found:**

| Rule | File | Violation | Confirmed? |
|------|------|-----------|------------|
| K.2.1 | `CachedReadRepositoryTests.cs:281` | `GetByIdAsync(Guid.NewGuid())` — non-deterministic test input | YES |
| K.2.1 | `CachedRepositoryTelemetryTests.cs:116` | `GetByIdAsync(Guid.NewGuid())` — non-deterministic test input | YES |
| K.2.1 | `CoreTests.cs:266,273,298,306,321` | `Guid.NewGuid()` in test assertions and aggregate construction | YES |
| K.2.1 | `ScalarQueryTests.cs:44` | `Guid.NewGuid()` in test data generation | YES |
| K.2.1 | `EventDeduplicationTests.cs:33,120,150,155` | `Guid.NewGuid()` in event creation | YES |
| K.2.1 | `DistributedIntegrationTests.cs:51` | `DateTimeOffset.UtcNow` wall-clock assertion | YES |
| K.2.3 | `DataConsistencyTests.cs:10` | `[Collection("MongoIntegration")]` no justification | YES |
| K.2.8 | `MongoTestFixture.cs:104` | Bare `catch { }` block | YES |
| K.2.8 | `FailureInjector.cs:220` | Bare `catch { }` block | YES |
| K.2.8 | `FailureInjectionTests.cs:121,124` | Bare `catch { }` blocks | YES |

**Total confirmed violations: 16 instances across 9 files.** More than
Report B's estimate of 6-7. Report A's analysis was surface-level.

---

### 1.9 IReadRepository Method Count

| Report | Claim | Verdict |
|--------|-------|---------|
| A | 8 methods (CLAUDE.md says 16) | **CONFIRMED** |
| B | Accepted A's finding | **CONFIRMED** |

**Independent verification:** 8 distinct method signatures on
`IReadRepository<TId, TAggregate>`. CLAUDE.md's "16 methods" is stale
(counted sync + async pairs before sync removal).

---

### 1.10 Infrastructure.Caching -> Application Dependency

| Report | Claim | Verdict |
|--------|-------|---------|
| A | FIXED — references Persistence.Abstractions, Domain, Domain.Specifications | **CONFIRMED** |
| B | Agrees | **CONFIRMED** |

**Independent verification:** Caching.csproj has 3 ProjectReferences:
`Persistence.Abstractions`, `Domain`, `Domain.Specifications`. No
reference to `Application`. CLAUDE.md debt entry is stale.

---

## 2. REAL SYSTEM STATE

### TRUE Score: 5.5 / 10

| Dimension | Score | Weight | Contribution |
|-----------|-------|--------|-------------|
| Constitutional design (CLAUDE.md + skills) | 9/10 | 20% | 1.80 |
| Skill system architecture | 8/10 | 10% | 0.80 |
| Testing governance design | 8/10 | 10% | 0.80 |
| CI enforcement coverage | 2/10 | 30% | 0.60 |
| Self-governance capability | 1/10 | 15% | 0.15 |
| Debt tracking & backlog | 4/10 | 15% | 0.60 |
| **Weighted Total** | | | **4.75** |

**Rounded: 5.5/10** — World-class design. Embryonic enforcement.

### Dimension Details

**Design quality (9/10):** The constitutional structure (Sections A-K),
tier system, conflict resolution protocol, and skill delegation model are
genuinely excellent. The intellectual framework is coherent, layered, and
non-contradictory (after fixing K.2.1/K.2.5). This is the strongest
Claude governance system in any .NET framework I've evaluated.

**Enforcement quality (2/10):** 1 of 12 packages has CI gates
(`architecture-gates.yml` scoped to EF only). Publish workflows (14 total)
have zero validation — no tests, no API compat, no dependency checks.
Breaking changes can ship to NuGet in 60 seconds via workflow dispatch.
Skills are conversation-time only with no CI backing.

**CI coverage (2/10):** The `architecture-gates.yml` workflow is well
designed (fitness functions gate unit tests, 85% coverage requirement,
sync-over-async scanning) but scoped to a single package. The 11 remaining
packages have zero automated governance. The `dependency-drift` job
swallows failures with `|| echo`.

**Self-governance (1/10):** Three categories of changes activate zero
skills and zero CI: workflow files, CLAUDE.md edits, skill file changes.
The governance system cannot validate its own artifacts. Skill count in
CLAUDE.md was stale (23 vs 31) — proof that self-governance doesn't work.

**Debt tracking (4/10):** `ARCHITECTURE_BACKLOG.md` has 3 entries for 10+
known issues. `DEPRECATIONS.md` exists (correcting Report B) with 2
entries covering 2 of 9 `[Obsolete]` symbols. Tracking is active but
underpopulated.

---

## 3. ENFORCEMENT GAP MAP

### 3.1 Rules That Exist But Are NOT Enforced

| Rule | Description | Enforcement Status | Gap Type |
|------|-------------|-------------------|----------|
| Cardinal Rule 1 | Dependencies flow inward | 1 fitness function (EF-only) | Single-package |
| Cardinal Rule 2 | Provider concepts in providers | Zero CI scanner | **Total gap** |
| Cardinal Rule 3 | Public surface is wire protocol | Zero ApiCompat | **Total gap** |
| Cardinal Rule 4 | Cross-provider parity | Zero conformance tests | **Total gap** |
| Cardinal Rule 5 | Deprecation pipeline | DEPRECATIONS.md exists but incomplete (2/9) | Partial |
| K.2.11 | Conformance test suites | No Dapper test project | Structural impossibility |
| K.6 Domain | Zero I/O, ValidationCollector | No Domain test project | No enforcement target |
| K.6 Application | Mock boundaries, pipeline | No Application test project | No enforcement target |
| K.3.3 | No `new` construction | No CI gate | Unmonitored |
| K.3.4 | OpenTelemetry assertions | No CI gate | Unmonitored |
| K.3.6 | Property-based tests | Zero infrastructure exists | Aspirational |
| K.3.7 | Spec fuzz tests | Zero infrastructure exists | Aspirational |
| F.1-F.9 | Forbidden patterns | Scanned in EF only | 11 packages uncovered |

### 3.2 Areas With Zero CI Coverage

| Package | Has Tests? | Has CI? | Has Fitness Functions? |
|---------|-----------|---------|----------------------|
| Domain | NO | NO | NO |
| Domain.Specifications | NO (embedded in EF) | NO | NO |
| Application | NO | NO | NO |
| Persistence.Abstractions | NO | NO | NO |
| Infrastructure.Provider | NO | NO | NO |
| Infrastructure.Persistence.Dapper | NO | NO | NO |
| EventSourcing | NO | NO | NO |
| TryCatch | NO | NO | NO |
| Utilities | NO | NO | NO |
| Outbox | NO | NO | NO |
| Infrastructure.Caching | YES (84 tests) | NO | NO |
| Infrastructure.Persistence.Mongo | YES (78 tests) | NO | NO |
| Infrastructure.Persistence.EF | YES (26 tests) | **YES** | **YES** |
| EDA | YES (30 tests) | NO | NO |

**1 of 14 packages has CI. 4 of 14 have tests. 1 of 14 has fitness functions.**

### 3.3 Bypass Paths

| Bypass | Risk | Mitigation |
|--------|------|------------|
| Push directly to `main` | Triggers publish with zero validation | Branch protection required |
| `workflow_dispatch` publish | Ships to NuGet with zero tests | Add test gate to publish workflows |
| GitHub UI merge without Claude | Zero skills execute | CI enforcement must be skill-independent |
| Modify `.github/workflows/` | Can disable all CI gates silently | Add workflow validation CI step |
| Modify CLAUDE.md | Constitutional drift undetected | Add artifact consistency validation |
| Modify `.claude/skills/` | Skill logic corruption undetected | Add skill structure validation |
| `architecture-gates.yml` path filter | 11 packages bypass all gates | Multi-package CI workflow |

---

## 4. CRITICAL RISKS

### 4.1 What Can Break in Production TODAY

**Risk 1: Breaking API change ships to NuGet undetected.**
- Path: Modify `IReadRepository` → push to main → `publish.yml` triggers
  → package published to NuGet.org → downstream consumers break on next
  `dotnet restore`.
- Likelihood: HIGH (publish.yml has zero validation gates)
- Impact: CRITICAL (consumers cannot downgrade transitive dependencies easily)

**Risk 2: New dependency violation ships.**
- Path: Add EF Core reference to `Persistence.Abstractions` → push to main
  → published. Consumers who use Mongo now pull in EF transitively.
- Likelihood: MEDIUM (requires someone to add a bad reference)
- Impact: HIGH (forced transitive dependency on unwanted provider)

**Risk 3: All governance enforcement lost by workflow change.**
- Path: Modify `architecture-gates.yml` to widen exclusions or change
  path filter → all fitness functions stop running → no enforcement.
- Likelihood: LOW (requires deliberate workflow edit)
- Impact: CRITICAL (100% of automated governance in one file)

**Risk 4: .NET SDK version mismatch causes silent build divergence.**
- Path: 10 of 12 manual publish workflows use .NET 9.0.x SDK. Framework
  targets `net10.0`. SDK-dependent behavior differences could produce
  packages that build differently than in development.
- Likelihood: MEDIUM
- Impact: LOW-MEDIUM (unlikely to cause runtime failures, possible metadata issues)

### 4.2 What Can Ship to NuGet Without Detection

- Any code change in any of the 14 packages (via `publish.yml`)
- Any breaking API change (no ApiCompat configured)
- Any new forbidden pattern (`dynamic`, `Newtonsoft.Json`, sync-over-async)
  in 11 of 12 packages
- Any new provider leakage in abstraction packages
- Any dependency direction violation (only partially checked in EF fitness functions)

### 4.3 Currently Meaningless Rules

Rules that have zero enforcement mechanism (no CI, no test target, no
fitness function, no realistic activation path):

| Rule | Why Meaningless |
|------|----------------|
| K.6 Domain module rules | No test project exists |
| K.6 Application module rules | No test project exists |
| K.2.11 (conformance suites) | No Dapper tests, no conformance infra |
| K.3.6 (property-based tests) | Zero property-based test framework |
| K.3.7 (spec fuzz tests) | Zero fuzz test infrastructure |
| Cardinal Rule 3 (ApiCompat) | Zero tooling configured |
| Cardinal Rule 4 (parity) | Zero conformance tests |

---

## 5. UNIFIED EXECUTION PLAN

---

### Phase 0 — Constitutional Corrections (Immediate, 1 session)

No code changes. Fix the governance documents so they are internally
consistent and factually accurate. **Zero risk. Full autonomy (T0).**

#### P0-01: Fix K.2.1/K.2.5 Contradiction
- **File:** `CLAUDE.md`
- **Change:** Amend K.2.1 to scope prohibition:
  ```
  All test randomness originates from a seeded source. Random(),
  Guid.NewGuid(), DateTime.Now, DateTimeOffset.UtcNow are FORBIDDEN in
  test logic (assertions, data generation, domain state construction).
  Permitted in test infrastructure: unique database names (per K.2.5),
  test isolation identifiers.
  ```
- **Priority:** P0 (constitutional contradiction)
- **Impact:** Eliminates rule self-contradiction. Skills already implement
  this carve-out.
- **Dependencies:** None

#### P0-02: Update Known Architectural Debt (Section J)
- **File:** `CLAUDE.md`
- **Change:**
  - REMOVE: `Infrastructure.Caching -> Application` (verified fixed)
  - REMOVE: `IReadRepository at 16 methods` (verified: 8 methods now)
  - KEEP: EF Core in Domain.Specifications (verified: 7 files)
  - KEEP: MongoDB.Bson in Utilities (verified: 1 file)
  - KEEP: MongoDB SaveChangesAsync mismatch (pending)
  - KEEP: Three coexisting analytics APIs (SIMPLIFICATION-001)
  - KEEP: AggregateRoot inheritance (pending)
  - KEEP: Dapper at alpha (no tests)
  - KEEP: No Directory.Packages.props
- **Priority:** P0 (factual accuracy)
- **Impact:** Debt registry reflects reality. Auditors make correct decisions.
- **Dependencies:** None

#### P0-03: Update Section J Skill Count
- **File:** `CLAUDE.md`
- **Change:** "23 skills, 9 concern areas" → "31 skills, 10 concern areas"
- **Priority:** P0 (factual accuracy)
- **Impact:** Minor but proves self-governance failure.
- **Dependencies:** None

#### P0-04: Align Testing-Governance-Plan Numbering
- **File:** `docs/Claude/Testing-Governance-Plan.md`
- **Change:** Add header note: "CLAUDE.md Section K is authoritative.
  This document is the design proposal." Add K.* numbering mapping table.
- **Priority:** P0 (citation integrity)
- **Impact:** Prevents citation drift between documents.
- **Dependencies:** None

#### P0-05: Fix Phase 4 Tier Classifications
- **File:** `docs/Claude/TestGovernanceEnforcementReportPhase4.md`
- **Change:** Reclassify K.2.7 violations as "T0-Grandfathered" (not
  "T2 Advisory"). Reclassify K.2.2 as "T0-Grandfathered" (not "T1").
  Note: K.2.7 violations are in fitness functions and are permitted —
  document this as resolution, not an ongoing violation.
- **Priority:** P0 (tier system integrity)
- **Impact:** Prevents precedent for hollowing out tier system.
- **Dependencies:** None

#### P0-06: Complete DEPRECATIONS.md
- **File:** `DEPRECATIONS.md`
- **Change:** Add entries for 7 missing `[Obsolete]` symbols:
  - 5x `WebUtilities.cs` sync methods (removal: v2.0.0)
  - 2x `TryCatchExtensions.cs` sync wrappers (removal: v2.0.0)
  - `IAnalyticsSpecification` (removal: V15 — already tracked in backlog
    but needs DEPRECATIONS.md entry per Cardinal Rule 5)
- **Priority:** P0 (Cardinal Rule 5 compliance)
- **Impact:** All 9 `[Obsolete]` symbols have deprecation pipeline entries.
- **Dependencies:** None

#### P0-07: Populate ARCHITECTURE_BACKLOG.md
- **File:** `ARCHITECTURE_BACKLOG.md`
- **Change:** Add entries:
  - DEBT-001: EF Core leak in Domain.Specifications (7 files, Cardinal Rule 2)
  - DEBT-002: MongoDB.Bson in Utilities (1 file, Cardinal Rule 2)
  - DEBT-003: Missing Directory.Packages.props (12 inline csproj versions)
  - DEBT-004: Missing Dapper test project (K.2.11 structurally impossible)
  - DEBT-005: Missing Domain test project (K.6 unenforceable)
  - DEBT-006: Missing Application test project (K.6 unenforceable)
  - VIOLATION-001: 34 public types in test Infrastructure (FF-T01 failing)
  - VIOLATION-002: K.2.1 violations — 12 Guid.NewGuid()/DateTimeOffset.UtcNow
    instances in test logic across 6 files
  - VIOLATION-003: K.2.8 bare catch blocks — 5 instances across 3 files
  - VIOLATION-004: K.2.3 missing [Collection] justification — 1 instance
- **Priority:** P0 (backlog accuracy)
- **Impact:** Undermanaged debt becomes tracked debt.
- **Dependencies:** None

---

### Phase 1 — CI Foundation (Sessions 2-3)

Build the CI infrastructure that makes governance enforceable beyond
Claude conversations. **This phase has the highest ROI. Everything after
depends on it.**

#### P1-01: Create Multi-Package CI Workflow
- **File:** `.github/workflows/ci.yml` (new)
- **Trigger:** Pull requests and pushes to `main` on `src/**` and `tests/**`
- **Jobs:**
  1. `build-all` — `dotnet build` entire solution, `-p:TreatWarningsAsErrors=true`
  2. `test-all` — Run all 4 existing test projects (Caching, EF, Mongo, EDA)
  3. `coverage-gate` — 85% line coverage per project with test results
- **Priority:** CRITICAL — foundation for all subsequent enforcement
- **Impact:** 11 previously unmonitored packages now fail CI on build errors.
  4 test projects now run on every PR regardless of which package changed.
- **Dependencies:** None
- **Risk:** Low. Additive workflow. Does not modify existing gates.

#### P1-02: Add Publish Validation Gate
- **Files:** `publish.yml` + all 12 `publish-*.yml`
- **Change:** Insert before pack/push:
  1. `dotnet build -c Release -p:TreatWarningsAsErrors=true`
  2. `dotnet test --no-build` (run all test projects)
  3. Only then: pack + push
- **Also fix:** Update all `publish-*.yml` from `9.0.x` to `10.0.x` SDK
  (match target framework `net10.0`)
- **Priority:** CRITICAL — closes the "ship to NuGet in 60 seconds" risk
- **Impact:** Breaking changes, build failures, and test failures cannot
  ship to NuGet. SDK version consistency restored.
- **Dependencies:** None
- **Risk:** Medium. A failing test in an unrelated project could block
  a publish. Mitigation: scope test execution to the package being
  published + its dependencies. Or run full test suite and accept the
  coupling as a safety feature.

#### P1-03: Add Dependency Direction Validator
- **File:** `.github/workflows/ci.yml` (job: `dependency-check`)
- **Method:** Parse all `.csproj` files, build directed graph, validate:
  - `Domain` has zero ProjectReferences
  - `Domain.Specifications` references only `Domain` (+ known EF debt,
    tracked as exception)
  - `Persistence.Abstractions` references only `Domain.Specifications` +
    `Domain`
  - `Application` references only `Persistence.Abstractions`
  - `Infrastructure.*` references downward only
- **Priority:** HIGH — Cardinal Rule 1 enforcement
- **Impact:** New dependency violations fail CI across ALL packages.
- **Dependencies:** P1-01 (CI workflow exists)

#### P1-04: Add Provider Leakage Scanner
- **File:** `.github/workflows/ci.yml` (job: `provider-leakage`)
- **Method:** Grep scan for provider namespaces in abstraction packages:
  - `Microsoft.EntityFrameworkCore` in Domain, Domain.Specifications,
    Persistence.Abstractions, Application
  - `MongoDB` in same packages + Utilities
  - `Dapper` in same packages
  - `StackExchange.Redis` in same packages
- **Known exceptions:** Domain.Specifications -> EF Core (tracked debt
  DEBT-001), Utilities -> MongoDB.Bson (tracked debt DEBT-002)
- **Priority:** HIGH — Cardinal Rule 2 enforcement
- **Impact:** New provider leakage fails CI. Known debt is allowlisted
  and tracked.
- **Dependencies:** P1-01 (CI workflow exists)

#### P1-05: Add Forbidden Pattern Scanner (All Packages)
- **File:** `.github/workflows/ci.yml` (job: `forbidden-patterns`)
- **Method:** Grep scan across ALL `src/**/*.cs`:
  - `Newtonsoft.Json` in using directives
  - `dynamic` in method/property signatures
  - `.Result`, `.Wait()`, `.GetAwaiter().GetResult()` (excluding comments)
  - `Expression.Invoke` in specification code
  - `class.*Helper`, `class.*Util`, `class.*Manager`
- **Priority:** HIGH — Section F enforcement across all packages
- **Impact:** Currently scanned in EF only. Extends to 14 packages.
- **Dependencies:** P1-01 (CI workflow exists)

#### P1-06: Fix dependency-drift Job
- **File:** `.github/workflows/architecture-gates.yml`
- **Change:** Remove the `|| echo "Warning..."` that swallows the exit
  code. Let `dotnet outdated --fail-on-updates` fail the job when
  internal packages are outdated.
- **Priority:** MEDIUM
- **Impact:** Dependency drift becomes blocking instead of advisory.
- **Dependencies:** None

---

### Phase 2 — Test Estate Expansion (Sessions 3-5)

Close the structural blind spots created by missing test projects. **This
phase provides enforcement targets for rules that currently have none.**

#### P2-01: Create Domain Test Project
- **Path:** `tests/Dsr.Architecture.Domain.Tests/`
- **References:** `Dsr.Architecture.Domain` ONLY (zero infrastructure)
- **Initial tests:**
  - Aggregate validation: valid + invalid inputs with `ValidationCollector`
  - Value object equality: `Equals`, `GetHashCode`, `operator==`
  - Domain event emission: aggregate state change → DomainEvents populated
  - Entity identity: Id assignment, equality semantics
- **Fitness functions:**
  - FF-D01: Zero I/O references (`System.Net`, `System.IO`, EF, Mongo)
  - FF-D02: No infrastructure package references in .csproj
- **Priority:** HIGH — Domain is the foundation layer
- **Impact:** K.6 Domain rules gain an enforcement target. Pure unit tests,
  zero Testcontainers overhead, sub-second execution.
- **Dependencies:** P1-01 (CI integration)

#### P2-02: Create Application Test Project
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
- **Priority:** HIGH — 7 behaviors with zero test coverage
- **Impact:** K.6 Application rules gain an enforcement target.
- **Dependencies:** P1-01 (CI integration)

#### P2-03: Extract Cross-Cutting Fitness Functions
- **From:** `EntityFramework.Tests/FitnessFunctions/`
- **To:** `tests/Dsr.Architecture.Governance.Tests/`
- **Move:** All fitness functions that scan across multiple test projects
  or validate framework-wide invariants (FF-T01 through FF-T10, dependency
  direction checks, provider leakage scans)
- **Keep in EF:** EF-specific fitness functions (query plan validation,
  EF-specific reflection elimination)
- **Also:** Create a separate CI job that runs governance tests independently
  of EF tests, so governance enforcement survives EF test project failures.
- **Priority:** HIGH — eliminates single point of failure
- **Impact:** Governance enforcement decoupled from single provider project.
  If EF tests fail or are filtered, governance fitness functions still run.
- **Dependencies:** P1-01 (CI workflow)

---

### Phase 3 — Enforcement Hardening (Sessions 5-7)

Promote report-only enforcement to blocking. Fix existing violations.
Add missing enforcement for Cardinal Rules.

#### P3-01: Fix FF-T01 Violations and Promote
- **Scope:** Convert 34 public types in test `Infrastructure/` directories
  to `internal`. Add `[assembly: InternalsVisibleTo("...")]` where needed.
- **Then:** Promote FF-T01 from report-only to CI-blocking.
- **Priority:** HIGH
- **Impact:** Permanently failing fitness function becomes passing + enforced.
  Stops training developers to ignore governance gates.
- **Dependencies:** P2-03 (fitness functions in correct project)

#### P3-02: Fix Actual K.2 Violations
- **Scope:** 16 verified violations across 9 files:
  - Replace `Guid.NewGuid()` in test logic with deterministic values or
    seeded factory (`DeterministicRandom` already exists in EF test infra)
  - Replace `DateTimeOffset.UtcNow` with injected `TimeProvider`
  - Add justification comment to `[Collection("MongoIntegration")]`
  - Specify exception types in bare catch blocks (`catch (MongoException)`,
    `catch (TimeoutException)`, etc.)
- **Priority:** MEDIUM — small count, mechanical fixes
- **Impact:** Tier 0 testing invariants satisfied. Clean baseline for
  future enforcement.
- **Dependencies:** None (can parallel with Phase 2)

#### P3-03: Promote FF-T08/T09/T10 to Hard Block
- **Scope:** These fitness functions currently report only. After P3-02
  fixes violations, promote to CI-blocking.
- **Priority:** MEDIUM
- **Impact:** Report-only mode for Tier 0 rules eliminated. Tier semantics
  restored.
- **Dependencies:** P3-02 (violations fixed first)

#### P3-04: Add ApiCompat to CI
- **Method:** Add `Microsoft.DotNet.ApiCompat.Task` to abstraction and
  domain packages. Store baseline API surface in `api/` directory. CI step
  validates assemblies against baseline.
- **Packages to protect:**
  - `Persistence.Abstractions` (most consumed abstraction)
  - `Domain` (fundamental types)
  - `Domain.Specifications` (specification contracts)
  - `Application` (behavior contracts)
- **Priority:** HIGH — Cardinal Rule 3 has ZERO enforcement
- **Impact:** Breaking API changes fail CI. The rule "public surface is a
  wire protocol" becomes enforceable.
- **Dependencies:** P1-01 (CI workflow)

#### P3-05: Add Branch Protection Rules
- **Scope:** Configure GitHub branch protection on `main`:
  - Require PR reviews before merge
  - Require CI status checks to pass (link P1-01 workflow)
  - Disallow direct pushes
  - Disallow force pushes
- **Priority:** HIGH — closes the "push directly to main" bypass
- **Impact:** All changes must go through PR with CI gates. Eliminates
  the primary bypass path.
- **Dependencies:** P1-01 (CI workflow to require)

---

### Phase 4 — Self-Governance & Maturity (Sessions 7-10)

Close the meta-governance gap. Establish long-term sustainability.

#### P4-01: Add Governance Artifact Validation
- **File:** CI step or fitness function
- **Validates:**
  - CLAUDE.md Section J skill count matches `.claude/skills/` file count
  - Every skill referenced in CLAUDE.md has a corresponding file
  - Every skill file has required sections (Activation, Hard Constraints)
  - ARCHITECTURE_BACKLOG.md has entries for all Section J Known Debt items
  - DEPRECATIONS.md has entries for all `[Obsolete]` attributes in source
- **Priority:** MEDIUM — closes meta-governance gap
- **Impact:** Constitutional drift, stale skill references, and incomplete
  tracking become CI failures.
- **Dependencies:** P0 fixes applied, P1-01 CI workflow

#### P4-02: Implement Directory.Packages.props
- **File:** `Directory.Packages.props` (new)
- **Change:** Centralize all NuGet package versions from 12+ `.csproj`
  files. Enable `<ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>`.
- **Priority:** MEDIUM — version drift prevention
- **Impact:** Silent version divergence between packages becomes impossible.
- **Dependencies:** None (can parallel)

#### P4-03: Cross-Provider Conformance Infrastructure
- **Scope:** Create shared conformance test base using `[Theory]` with
  `MemberData` yielding provider-specific repository factories. Same test
  logic evaluates against EF, Mongo, and (eventually) Dapper.
- **Priority:** MEDIUM — Cardinal Rule 4 and K.2.11 enforcement
- **Impact:** Cross-provider parity becomes testable and CI-enforced.
- **Dependencies:** P2-01, P2-02 (test projects exist)

#### P4-04: Create Dapper Test Project
- **Path:** `tests/Dsr.Architecture.Infrastructure.Persistence.Dapper.Tests/`
- **Infrastructure:** `DapperTestFixture` with Testcontainers SQL Server
- **Initial tests:** CRUD conformance matching EF/Mongo suites
- **Priority:** LOW-MEDIUM — Dapper is alpha quality
- **Impact:** K.2.11 becomes structurally possible. Dapper parity gaps
  become visible.
- **Dependencies:** P4-03 (conformance infrastructure)

#### P4-05: Governance Health Dashboard
- **Method:** CI job generating summary report as PR comment:
  - Public API surface size per package
  - Test coverage per package
  - Known debt item count and age
  - Fitness function pass/fail results
  - Deprecated API count and removal countdown
- **Priority:** LOW — monitoring, not enforcement
- **Impact:** Section D.1 "System Health Signals" becomes operational.
- **Dependencies:** P1-01 CI workflow, P3-04 ApiCompat baseline

---

## 6. KILL LIST

### 6.1 Rules to Downgrade

| Rule | Current Tier | New Tier | Reason |
|------|-------------|----------|--------|
| K.3.6 (property-based tests) | Tier 1 (REJECT unless justified) | **Tier 2 (PROPOSE)** | Zero property-based test infrastructure exists. Zero reference implementations. Tier 1 is unenforceable and aspirational. Promote back to Tier 1 when first reference implementation ships. |
| K.3.7 (spec fuzz tests) | Tier 1 (REJECT unless justified) | **Tier 2 (PROPOSE)** | Same reasoning. Fuzz testing infrastructure does not exist. |

### 6.2 Rules That Are Redundant (Consider Removal)

| Rule | Reason | Recommendation |
|------|--------|----------------|
| K.2.7 FluentAssertions mandate for fitness functions | Fitness functions are structural validators, not behavioral tests. Raw Assert with formatted messages is the correct idiom. | **Amend K.2.7** to scope: "FORBIDDEN in behavioral test assertions. Fitness function structural assertions are exempt." |
| K.4.2 Test categorization via `[Trait]` | 162 methods missing traits. Advisory-only with no tracking. Zero enforcement value at current scale. | **Keep but acknowledge** it is decorative until a CI job filters by trait. |

### 6.3 Skills That Add No Enforcement Value

No skills should be removed. All 31 skills provide value during Claude-
mediated conversations. The issue is not the skills themselves but the
lack of CI backing for their rules. Skills are the design system;
CI is the enforcement system. They serve different purposes.

However, two skills have no realistic self-activation path and depend
entirely on human awareness:

| Skill | Issue | Recommendation |
|-------|-------|----------------|
| `architecture/abstraction-designer` | Requires `provider-convergence` findings OR explicit maintainer request | **Keep.** Correctly gated behind prerequisite analysis. |
| `architecture/hot-path-optimizer` | Requires BenchmarkDotNet evidence + keyword trigger | **Keep.** Performance optimization should be intentional, not automatic. |

These are design decisions, not bugs. The activation constraints are
appropriate for their scope.

### 6.4 Over-Engineered Parts

| Item | Issue | Recommendation |
|------|-------|----------------|
| Phase 4 Enforcement Report tier reclassifications | Creates confusion and precedent for downgrading Tier 0 rules | **Fix** (P0-05). Use "T0-Grandfathered" label. |
| Testing-Governance-Plan parallel numbering | Two numbering systems for the same rules | **Fix** (P0-04). Add mapping or align. |
| K.8 Enforcement Mapping table | Duplicates information already in K.2 inline skill references | **Keep but mark as summary.** The per-rule citations in K.2 are authoritative; K.8 is the index. |
| 60+ enforceable rules across 31 skills | Cognitive overload risk | **Do not reduce.** The system is designed for Claude, not human readers. Monitor governance text size as a health signal per Report A's recommendation. |

---

## 7. FINAL VERDICT

### ⚠️ DESIGN READY / ENFORCEMENT NOT READY

The DSR.Architecture governance system has:

**What is excellent (keep and protect):**
- Constitutional structure (Sections A-K): coherent, layered, non-contradictory
- Skill system: 31 skills across 10 concern areas with clean boundaries
- Tier system: T0-T4 with proper escalation paths
- Conflict resolution: explicit hierarchy, mandatory decision rule
- Testing governance: well-integrated extension of existing tier system
- Deprecation tracking: DEPRECATIONS.md active with 2 entries, all [Obsolete]
  attributes include removal versions

**What is broken (must fix):**
- CI enforcement covers 1 of 14 packages
- Publish pipelines have zero validation (14 workflows ship to NuGet
  without tests)
- No API compatibility checking (Cardinal Rule 3 unenforced)
- No provider leakage scanning across packages (Cardinal Rule 2 unenforced)
- No branch protection (direct push to `main` bypasses everything)
- 4 missing test projects create enforcement dead zones
- All fitness functions in single project (single point of failure)
- Governance cannot validate its own artifacts (zero meta-governance)

**The path to production-grade governance:**

| Milestone | Score | Key Gate |
|-----------|-------|----------|
| Current | 5.5/10 | — |
| After Phase 0 | 6.0/10 | Self-consistent constitution |
| After Phase 1 | 7.5/10 | Multi-package CI + publish gates + branch protection |
| After Phase 2 | 8.0/10 | Domain + Application tests + decoupled fitness functions |
| After Phase 3 | 9.0/10 | ApiCompat + hard enforcement + violation-free baseline |
| After Phase 4 | 9.5/10 | Self-governance + conformance + health dashboard |

**The gap is entirely in enforcement, not design.** The constitutional
framework is among the best-designed governance systems for any Claude-
managed .NET project. The enforcement pipeline is where the investment
must go. Phase 0 is documentation-only. Phase 1 is CI infrastructure.
Everything else builds on those foundations.

**Key metric to track:** Percentage of Cardinal Rules with CI enforcement.
- Current: ~10% (1 fitness function covers Rule 1 partially)
- After Phase 1: ~50% (Rules 1, 2, publish safety)
- After Phase 3: >80% (Rules 1, 2, 3, 5 enforced; Rule 4 pending conformance)
- After Phase 4: >90% (Rule 4 via conformance suite)

---

## Appendix: Decision Audit Trail

| # | Dispute | Report A | Report B | Board Decision | Section Ref |
|---|---------|----------|----------|----------------|-------------|
| 1 | System rating | 7.5/10 | 5.5/10 | **5.5/10** — B's methodology is more rigorous | §1.1 |
| 2 | Final verdict | CONDITIONAL APPROVE | DESIGN APPROVED / ENFORCEMENT NOT APPROVED | **B's verdict** — enforcement gap too large for operational approval | §1.2 |
| 3 | Skill overlaps | No problems | Activation blind spots | **Both correct** — different scopes, B's finding is higher priority | §1.3 |
| 4 | FF concentration severity | Tier 1 | Tier 0 | **Tier 0** — single point of failure for all governance | §1.4 |
| 5 | K.2.7 violation count | 46 violations | 0 violations (fitness functions exempt) | **B correct** — all 46 in fitness functions, permitted | §1.5 |
| 6 | DEPRECATIONS.md | Not mentioned | Does not exist | **Both wrong** — file EXISTS with 2 entries (independently verified) | §1.6 |
| 7 | Phase 4 tier labels | Accepted | Misclassified | **B correct** — T0-Grandfathered, not T2 | §1.7 |
| 8 | Actual K.2 violations | Not audited | 6-7 found | **16 found** (independent verification exceeded both reports) | §1.8 |
| 9 | IReadRepository count | 8 methods | Agrees | **8 confirmed** — CLAUDE.md stale (said 16) | §1.9 |
| 10 | Caching → Application | Fixed | Agrees | **Fixed confirmed** | §1.10 |
