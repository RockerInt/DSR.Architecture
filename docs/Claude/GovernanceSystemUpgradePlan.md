# Governance System Upgrade Plan — Challenge Report

**Date:** 2026-04-15
**Author:** Governance Auditor (Challenge Mode)
**Scope:** Challenge to `GovernanceSystemReviewReport.md`, strengthened plan
**Method:** Deep-dive audit of CI pipelines, skill activation matrix,
actual test violations, rule-to-enforcement coverage

---

## Part I: Challenging the Previous Report

The previous report (GovernanceSystemReviewReport.md) rated the system
7.5/10 and issued a CONDITIONAL APPROVE. This challenge report argues
the rating is inflated, several conclusions are weak, and critical
findings were missed entirely.

---

### Challenge 1: The 7.5/10 Rating Is Inflated — Corrected to 5.5/10

**Why the previous report is wrong:**

The previous report conflated *skill coverage* with *enforcement*. Skills
are conversation-time evaluation — they run in Claude's context when a
developer happens to be using Claude. They have no CI/CD backing. If a
developer pushes directly to `main`, merges via GitHub UI without Claude
review, or works with a different AI tool, zero skills execute.

**Actual CI enforcement coverage:**

| CLAUDE.md Section | Rules | CI Coverage | Method |
|-------------------|-------|-------------|--------|
| C (Cardinal Rules) | 5 | ~10% | FF-007 only (1 of 5 rules) |
| E (Architectural Laws) | 15 | ~7% | FF-006 for EF only |
| F (Forbidden Patterns) | 9 | ~15% | Grep-based scan, EF only |
| K.2 (Testing Tier 0) | 15 | ~20% | FF-T01/T06/T07 hard; T08-T10 report-only; EF project only |
| K.3 (Testing Tier 1) | 7 | 0% | None |
| K.5 (Testing Forbidden) | 7 | ~30% | FF-T09/T10 report-only |

**The architecture-gates.yml workflow triggers ONLY on changes to:**
```yaml
paths:
  - 'src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/**'
  - 'tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/**'
```

**11 of 12 production packages have zero automated governance enforcement.**

A governance system where 80-85% of enforcement is manual review is a
documentation system with aspirational enforcement, not a production-grade
governance pipeline. The corrected rating accounts for:

| Dimension | Score | Weight | Contribution |
|-----------|-------|--------|-------------|
| Constitutional design (CLAUDE.md) | 9/10 | 25% | 2.25 |
| Skill system design | 8/10 | 15% | 1.20 |
| Testing governance design | 8/10 | 10% | 0.80 |
| CI enforcement coverage | 2/10 | 30% | 0.60 |
| Self-governance capability | 1/10 | 10% | 0.10 |
| Backlog & debt tracking | 3/10 | 10% | 0.30 |
| **Weighted Total** | | | **5.25/10** |

**Corrected rating: 5.5/10** — excellent design, poor enforcement.

---

### Challenge 2: "No Problematic Overlaps" Obscures the Real Problem

The previous report correctly found no skill-to-skill overlaps. But it
stopped there. The deeper audit reveals the real problem is not overlap
but **activation blind spots**.

**Three change types activate zero skills:**

| Change Type | Skills Activated | Risk |
|-------------|-----------------|------|
| GitHub workflow changes (`.github/workflows/`) | 0 | Broken CI, secret leakage, syntax errors ship undetected |
| CLAUDE.md changes | 0 | Constitutional drift, stale rules, contradictions accumulate |
| Skill file changes (`.claude/skills/`) | 0 | Activation triggers silently broken, skill logic contradictions |

The governance system cannot govern itself. There is no meta-governance.
A malformed skill file, a contradictory CLAUDE.md edit, or a broken
workflow can be committed with zero automated or skill-based detection.

---

### Challenge 3: CI is a Single Point of Failure

The previous report noted fitness functions are concentrated in the EF
test project (FINDING-006, rated Tier 1). This should be **Tier 0**.

**Proof:** If the EF test project is excluded from a CI run — via path
filter, test skip, build failure, or maintainer override — the following
enforcement is simultaneously lost:

- All architectural fitness functions (FF-001 through FF-069)
- All testing governance fitness functions (FF-T01 through FF-T10)
- Code coverage gate (85% threshold)
- Sync-over-async scanning
- Reflection scanning
- Dependency drift checking

**Every single automated governance gate is in one workflow, scoped to
one package.** This is not Tier 1. This is a critical architectural
single point of failure.

---

### Challenge 4: Breaking API Changes Can Ship to NuGet Undetected

Cardinal Rule 3 states: "The public surface is a wire protocol. Every
change is classified by ApiCompat."

**Reality:** No ApiCompat analyzer is configured anywhere in the
repository. No workflow runs API compatibility checks. No tool generates
surface diffs.

The 14 publish workflows (`publish-*.yml`) all follow the same pattern:
```
Checkout -> Setup .NET -> Restore -> Build -> Pack -> Push to NuGet
```

Zero tests. Zero validation. Zero API contract checks.

**A breaking change to `IReadRepository` can ship to NuGet in under
60 seconds via manual workflow dispatch.** This violates Cardinal Rule 3
at the infrastructure level, not just the governance level.

The previous report did not audit publish workflows at all.

---

### Challenge 5: Phase 4 Report Misclassifies Tier Levels

The Phase 4 enforcement report (`TestGovernanceEnforcementReportPhase4.md`)
contains classification errors that the previous governance review
accepted without verification:

| Rule | CLAUDE.md Tier | Phase 4 Classification | Error |
|------|---------------|----------------------|-------|
| K.2.7 — FluentAssertions | **Tier 0** (under K.2 "Tier 0 — Testing Invariants") | T2 Advisory | **Downgraded 2 tiers** |
| K.2.2 — Timing assertions | **Tier 0** (K.2.1 group "Deterministic Execution") | T1 Report-only | **Downgraded 1 tier** |
| K.2.8 — Empty catch blocks | **Tier 0** (K.2.3 group "No Silent Failures") | T0 Report-only | Correct tier, but report-only mode contradicts Tier 0 semantics |

**Impact:** Tier 0 means "inviolable, rejected." Report-only mode means
"logged but not blocking." These are contradictory. The Phase 4 report
applies K.1 (Adoption Mode) grandfathering to downgrade enforcement, but
does not say so explicitly — it just relabels the tiers.

**The previous governance review accepted these classifications verbatim**
(citing "46 raw Assert violations" as a tracking issue) without checking
whether they matched CLAUDE.md's actual tier assignments.

---

### Challenge 6: K.2 Violation Count Was Wrong

The previous report cited "46 raw Assert violations" from the Phase 4
report. The deep-dive audit found:

**Actual K.2.7 violations in test logic: 0**

The 46 raw `Assert.*` usages are concentrated in fitness function test
files (`FitnessFunctions/*.cs`). These are governance enforcement code,
not test logic. Fitness functions use `Assert.True(...)` to validate
structural properties of the codebase — this is the correct tool for
structural scanning assertions.

K.2.7 applies to "test assertions" — assertions that verify production
code behavior. Fitness functions verify codebase structure. The
distinction matters: FluentAssertions adds value for behavioral
assertions (diagnostic failure messages). For structural scanning
(`Assert.True(violatingFiles.Count == 0, violatingFiles.Join(...))`),
raw Assert with a formatted message is equivalent.

**The previous report should have challenged this number instead of
accepting it as a tracking metric.**

---

### Challenge 7: Actual K.2 Violations the Previous Report Missed

The deep-dive test compliance audit found 6-7 actual violations not
itemized in the previous report:

| Rule | File | Violation | Severity |
|------|------|-----------|----------|
| K.2.1 | `Caching.Tests/Integration/CachedReadRepositoryTests.cs:74` | `Guid.NewGuid()` in test aggregate constructor — used in assertion paths, not infrastructure | HIGH |
| K.2.1 | `Caching.Tests/Integration/CachedReadRepositoryTests.cs:281` | `Guid.NewGuid()` in test query — non-deterministic test input | HIGH |
| K.2.1 | `Caching.Tests/Distributed/DistributedIntegrationTests.cs:51` | `DateTimeOffset.UtcNow` in timing comparison — wall-clock assertion | HIGH |
| K.2.3 | `Mongo.Tests/Integration/DataConsistencyTests.cs:10` | `[Collection("MongoIntegration")]` without justification comment | MEDIUM |
| K.2.8 | `Mongo.Tests/Infrastructure/MongoTestFixture.cs:125-128` | Bare `catch` block in WaitForWriteReadiness — swallows all exceptions | MEDIUM |
| K.2.8 | `Mongo.Tests/Infrastructure/MongoTestFixture.cs:154-157` | Bare `catch` block in WaitForPrimary — swallows all exceptions | MEDIUM |
| K.2.8 | `EF.Tests/Infrastructure/FailureInjector.cs:220` | Bare `catch` in ConvergenceAwaiter — swallows all exceptions | LOW |

The previous report focused on aggregate counts from the Phase 4 report.
It did not independently audit the test code. A governance review that
does not verify the data it cites is incomplete.

---

### Challenge 8: Hub-and-Spoke Skill Dependencies Create Cascade Failure Risk

The skill delegation model has a hub-and-spoke structure where certain
skills are prerequisites for others:

```
public-surface-diff ──(prerequisite for)──> breaking-change-pipeline
provider-convergence ──(prerequisite for)──> abstraction-designer
over-engineering-guard ──(prerequisite for)──> system-simplifier
```

If `public-surface-diff` fails to activate (e.g., the diff doesn't match
its activation triggers but is still a breaking change), then
`breaking-change-pipeline` never evaluates the change.

Additionally, two skills cannot self-activate at all:
- `abstraction-designer` — requires `provider-convergence` findings or
  explicit maintainer request
- `hot-path-optimizer` — requires BenchmarkDotNet evidence + maintainer
  mention of "slow" or "allocation"

These are intentional design decisions, but the previous report did not
identify them as risks. A skill that cannot self-activate is a skill that
depends on human awareness to trigger.

---

### Challenge 9: The "CONDITIONAL APPROVE" Verdict Was Premature

The previous report's verdict was:
> "CONDITIONAL APPROVE. The governance system is approved for continued
> operation contingent on resolution of the four Tier 0 findings."

This verdict treats the system as fundamentally sound with minor fixable
issues. The deeper audit reveals the system has:

1. **Zero API breaking change detection** (Cardinal Rule 3 unenforced)
2. **Zero multi-package CI coverage** (11 of 12 packages unmonitored)
3. **Zero self-governance** (3 meta-change types activate 0 skills)
4. **Publish pipelines with zero validation** (NuGet push with no tests)
5. **Phase 4 tier misclassifications** accepted without verification

A system with these gaps is not "conditionally approved." It is
**approved for design, not approved for enforcement.** The distinction
matters: the design is excellent (9/10); the enforcement is embryonic
(2/10).

**Corrected verdict: DESIGN APPROVED, ENFORCEMENT NOT APPROVED.**

The governance system must achieve meaningful CI enforcement before it can
be considered operationally sound.

---

## Part II: Missed Findings

### MISSED-001: Publish Workflows Have Zero Governance

**Severity:** Critical
**Missed by:** All five agents in previous report

14 publish workflows push packages to NuGet.org with:
- Zero test execution
- Zero API compatibility checks
- Zero fitness function execution
- Zero dependency validation

The `publish.yml` (automated on push to `main`) uses `dorny/paths-filter`
to detect changed packages and publishes them. No validation step.

The 13 manual `publish-*.yml` workflows use `workflow_dispatch` and
follow: `checkout -> build -> pack -> push`.

**A package with a breaking change, a dependency violation, or a test
failure can be published to NuGet without any gate.**

### MISSED-002: .NET SDK Version Inconsistency in Publish Workflows

**Severity:** Medium

Publish workflows use inconsistent .NET SDK versions:
- `publish-Dsr.Architecture.Infrastructure.Caching.yml` → `9.0.x`
- `publish-Dsr.Architecture.Infrastructure.Persistence.Dapper.yml` → `9.0.x`
- `architecture-gates.yml` → `10.x`
- Other publish workflows → mixed

The framework targets `net10.0`. Publishing with .NET 9 SDK may succeed
(backward-compatible packing) but introduces risk of SDK-version-dependent
build behavior.

### MISSED-003: K.2.7 Tier Mislabeling Creates Precedent

**Severity:** Medium

If the Phase 4 report's downgrade of K.2.7 from Tier 0 to T2 is
accepted as precedent, future auditors may similarly downgrade Tier 0
rules to "Advisory" when violations are numerous. This hollows out the
tier system.

The correct approach per K.1 (Adoption Mode) is:
- **Label:** Tier 0 (Grandfathered)
- **Enforcement:** Not blocking for existing tests
- **Tracking:** Backlog entry with migration plan
- **Trigger:** Any modification to an existing test promotes it to full K.2

The Phase 4 report should use "T0-G" (Tier 0, Grandfathered) not "T2."

### MISSED-004: No `DEPRECATIONS.md` File Exists

**Severity:** Medium

Cardinal Rule 5 requires: "`[Obsolete]` requires a removal version, a
`DEPRECATIONS.md` entry, and a phase plan."

The deep-dive audit found no `DEPRECATIONS.md` file in the repository.
The `IAnalyticsSpecification` is marked obsolete with a removal target
(v15/v2.0) in `ARCHITECTURE_BACKLOG.md`, but no `DEPRECATIONS.md` tracks
it.

This means Cardinal Rule 5's enforcement mechanism does not exist at the
documentation level.

### MISSED-005: EventSourcing and TryCatch Projects Have Minimal Governance

**Severity:** Low-Medium

Two source projects have narrow skill activation:
- `Dsr.Architecture.EventSourcing` → 3-4 skills activate
- `Dsr.Architecture.TryCatch` → 3 skills activate

Neither has test projects. Neither has module-specific rules in K.6.
Neither is in the ARCHITECTURE_BACKLOG.md.

These are newer projects (v1.0.0) and may not warrant full governance yet,
but the previous report did not flag this gap.

### MISSED-006: Dependency Drift Check is Non-Blocking

**Severity:** Medium

The `dependency-drift` job in `architecture-gates.yml` runs
`dotnet outdated` but ends with:
```bash
|| echo "Warning: Internal DSR.Architecture packages are outdated."
```

The `|| echo` swallows the failure. Outdated internal packages produce a
warning message but **do not fail the workflow**. This means dependency
drift is detected but not blocked.

---

## Part III: Strengthened Upgrade Plan

The previous report's Fix/Update/Upgrade plan had 15 items. This
strengthened plan has 22 items organized by enforcement impact, not by
effort.

---

### Phase 0: Constitutional Fixes (Session 1)

These fix contradictions, stale data, and classification errors in the
governance documents themselves. Zero code changes.

#### P0-01: Fix K.2.1/K.2.5 Contradiction
**File:** `CLAUDE.md`
**Change:** Amend K.2.1:
```
FORBIDDEN in test logic (assertions, data generation, domain state).
Permitted in test infrastructure for isolation (database names per K.2.5,
collection identifiers).
```
**Rationale:** Constitutional contradiction. Skills already implement
the carve-out but the constitution does not.

#### P0-02: Update Known Architectural Debt (Section J)
**File:** `CLAUDE.md`
**Change:** Mark resolved: `Infrastructure.Caching -> Application`
(verified clean), `IReadRepository at 16 methods` (now 8). Add missing
items: EF Core in Domain.Specifications, MongoDB.Bson in Utilities,
missing Directory.Packages.props.
**Rationale:** Stale debt registry undermines auditor trust.

#### P0-03: Update Section J Skill Count
**File:** `CLAUDE.md`
**Change:** "23 skills, 9 concern areas" -> "31 skills, 10 concern areas"
**Rationale:** Factual error.

#### P0-04: Align Testing-Governance-Plan Numbering
**File:** `docs/Claude/Testing-Governance-Plan.md`
**Change:** Add header: "CLAUDE.md Section K is authoritative. This is
the design document." Align K.* numbering or add mapping table.
**Rationale:** Prevents citation drift between plan and constitution.

#### P0-05: Fix Phase 4 Tier Misclassifications
**File:** `docs/Claude/TestGovernanceEnforcementReportPhase4.md`
**Change:** Reclassify K.2.7 violations as "T0-Grandfathered" not "T2
Advisory." Reclassify K.2.2 violations as "T0-Grandfathered" not "T1."
**Rationale:** Tier labels must match CLAUDE.md definitions. K.1
grandfathering reduces enforcement, not severity.

#### P0-06: Create DEPRECATIONS.md
**File:** `DEPRECATIONS.md` (new)
**Change:** Create file per Cardinal Rule 5. Populate with
`IAnalyticsSpecification` deprecation (removal target, phase plan,
migration path). Reference from ARCHITECTURE_BACKLOG.md
SIMPLIFICATION-001.
**Rationale:** Cardinal Rule 5 requires this file. It does not exist.

#### P0-07: Populate ARCHITECTURE_BACKLOG.md
**File:** `ARCHITECTURE_BACKLOG.md`
**Change:** Add entries:
- DEBT-001: EF Core leak in Domain.Specifications (6 files, Cardinal Rule 2)
- DEBT-002: MongoDB.Bson in Utilities (Cardinal Rule 2)
- DEBT-003: Missing Directory.Packages.props (version drift risk)
- DEBT-004: Missing Dapper test project (K.2.11 structurally impossible)
- VIOLATION-001: 34 public types in test Infrastructure (FF-T01)
- VIOLATION-002: K.2.1 violations in Caching tests (3 instances)
- VIOLATION-003: K.2.8 bare catch blocks in fixture code (2-3 instances)
- VIOLATION-004: K.2.3 missing Collection justification (1 instance)
**Rationale:** Backlog has 3 entries for 10+ known issues. Underpopulated
backlog means undermanaged debt.

---

### Phase 1: CI Enforcement Foundation (Sessions 2-3)

These create the CI infrastructure necessary for the governance system
to function beyond conversation-time skill evaluation.

#### P1-01: Create Multi-Package CI Workflow
**File:** `.github/workflows/ci.yml` (new)
**Scope:** Trigger on PR for ALL source and test paths.
**Jobs:**
1. `build-all` — Build entire solution, warnings as errors
2. `test-all` — Run all test projects (Caching, EF, Mongo, EDA)
3. `coverage-gate` — 85% line coverage per test project

**Rationale:** Currently only EF changes trigger CI. A PR that breaks
Domain, Application, or any other package is not tested.

**Implementation:**
```yaml
on:
  pull_request:
    paths: ['src/**', 'tests/**']
  push:
    branches: [main]
    paths: ['src/**', 'tests/**']
```

#### P1-02: Add Dependency Direction Validator
**File:** `.github/workflows/ci.yml` (job: `dependency-check`)
**Method:** Parse all `.csproj` files. Build dependency graph. Validate:
- Domain has zero ProjectReferences
- Domain.Specifications references only Domain (+ known EF debt)
- Persistence.Abstractions references only Domain.Specifications
- Application references only Persistence.Abstractions (via ProjectReference)
- Infrastructure.* references downward only
**Rationale:** Cardinal Rule 1 has ~10% CI enforcement (one fitness
function). A graph-level check covers all packages.

#### P1-03: Add Forbidden Pattern Scanner (All Packages)
**File:** `.github/workflows/ci.yml` (job: `forbidden-patterns`)
**Method:** Grep-based scanning across ALL `src/` packages:
- `Newtonsoft.Json` in using directives
- `dynamic` in method signatures
- `.Result`, `.Wait()`, `.GetAwaiter().GetResult()`
- `Expression.Invoke` in specification code
- `class.*Helper`, `class.*Util`, `class.*Manager`
**Rationale:** Currently scanned only for EF package. Forbidden patterns
in Domain or Application are invisible to CI.

#### P1-04: Add Publish Validation Gate
**File:** All `publish-*.yml` workflows
**Change:** Add pre-publish steps:
1. `dotnet build -c Release -p:TreatWarningsAsErrors=true`
2. `dotnet test` (run relevant test project if it exists)
3. Only then: `dotnet pack` and `dotnet nuget push`
**Rationale:** Publish workflows currently have zero validation. A
breaking change can ship to NuGet in 60 seconds.

#### P1-05: Fix .NET SDK Version Inconsistency
**File:** All `publish-*.yml` using `9.0.x`
**Change:** Update to `10.x` to match `architecture-gates.yml` and
`net10.0` target framework.
**Rationale:** SDK version mismatch introduces build behavior risk.

---

### Phase 2: Test Estate Expansion (Sessions 3-5)

These close the enforcement blind spots created by missing test projects.

#### P2-01: Create Domain Test Project
**Path:** `tests/Dsr.Architecture.Domain.Tests/`
**Package references:** `Dsr.Architecture.Domain` only (zero
infrastructure)
**Initial tests:**
- Aggregate validation (real ValidationCollector, valid + invalid inputs)
- Value object equality (Equals, GetHashCode, operator==)
- Domain event emission (aggregate.DomainEvents after state change)
- Entity identity (Id assignment, equality by Id)
**Fitness functions:**
- FF-D01: Zero I/O references (no System.Net, System.IO, EF, Mongo, etc.)
- FF-D02: No infrastructure package references in .csproj
**Rationale:** Domain is the foundation layer. Its invariants are pure
and fast to test. Zero infrastructure dependencies means zero
Testcontainers overhead.

#### P2-02: Create Application Test Project
**Path:** `tests/Dsr.Architecture.Application.Tests/`
**Package references:** `Dsr.Architecture.Application`,
`Dsr.Architecture.Domain`, mock framework (NSubstitute or Moq)
**Initial tests:**
- Behavior pipeline ordering (Authorization -> Validation -> Transaction)
- Command handler mock boundaries (mock IWriteRepository, real domain)
- Query handler side-effect verification (no writes)
- Idempotency behavior (duplicate command detection)
**Fitness functions:**
- FF-A01: No infrastructure package references (no EF, Mongo, Dapper)
- FF-A02: Mock boundaries enforced (no mock of domain types)
**Rationale:** Application behaviors (7 behaviors in pipeline) are
critical cross-cutting concerns with zero test coverage.

#### P2-03: Extract Cross-Cutting Fitness Functions
**From:** `EntityFramework.Tests/FitnessFunctions/`
**To:** Dedicated `tests/Dsr.Architecture.Governance.Tests/` project
or shared directory.
**Move:** FF-T01 through FF-T10 (testing governance), any fitness
function that scans across multiple test projects.
**Keep in EF:** FF-001 through FF-069 (EF-specific architectural fitness).
**Rationale:** Cross-cutting fitness functions in a provider-specific
project is a single point of failure. If EF tests are filtered or skipped,
all governance enforcement is lost.

---

### Phase 3: Enforcement Hardening (Sessions 5-7)

These promote existing report-only enforcement to blocking, and add
missing enforcement for Cardinal Rules.

#### P3-01: Fix FF-T01 Violations and Promote to Hard Block
**Scope:** Convert 34 public types across 3 test projects to `internal`.
Add `[assembly: InternalsVisibleTo("...")]` where cross-class visibility
is needed within the same project.
**Promote:** FF-T01 from report-only to CI-blocking.
**Rationale:** A permanently failing fitness function trains developers
to ignore governance gates. Fix violations first, then enforce.

#### P3-02: Fix Actual K.2 Violations
**Scope:**
- `CachedReadRepositoryTests.cs:74,281` — Replace `Guid.NewGuid()` with
  deterministic test values or seeded factory
- `DistributedIntegrationTests.cs:51` — Replace `DateTimeOffset.UtcNow`
  with injected `TimeProvider`
- `DataConsistencyTests.cs:10` — Add justification comment to
  `[Collection("MongoIntegration")]`
- `MongoTestFixture.cs:125-128,154-157` — Specify exception types in
  catch blocks (`catch (MongoException)`)
- `FailureInjector.cs:220` — Specify exception type in catch block
**Rationale:** Actual Tier 0 violations. Small count, mechanical fixes.

#### P3-03: Promote FF-T08/T09/T10 to Hard Block
**Scope:** Change fitness function test category or CI filter to make
these blocking after verifying zero violations persist.
**Rationale:** Report-only mode for Tier 0 rules contradicts tier
semantics. These have 0 violations — promotion is risk-free.

#### P3-04: Add ApiCompat to CI Pipeline
**Method:** Add `Microsoft.DotNet.ApiCompat.Task` package to abstraction
and domain projects. Run as CI step:
```yaml
- name: API Compatibility Check
  run: |
    dotnet build src/Dsr.Architecture.Persistence.Abstractions/ \
      -p:ApiCompatValidateAssemblies=true
```
Store baseline API surface in `api/` directory. Any breaking change fails
CI.
**Rationale:** Cardinal Rule 3 (public surface is wire protocol) has zero
automated enforcement. ApiCompat is the tool CLAUDE.md explicitly
references.

#### P3-05: Add Provider Leakage Scanner
**Method:** CI job that greps for provider-specific namespaces in
abstraction packages:
```bash
grep -rn --include="*.cs" \
  -E 'using (Microsoft\.EntityFrameworkCore|MongoDB|Dapper|StackExchange\.Redis)' \
  src/Dsr.Architecture.Domain/ \
  src/Dsr.Architecture.Domain.Specifications/ \
  src/Dsr.Architecture.Persistence.Abstractions/ \
  src/Dsr.Architecture.Application/
```
**Known exceptions:** Domain.Specifications -> EF Core (tracked debt)
**Rationale:** Cardinal Rule 2 (provider concepts stay in provider
projects) has zero CI enforcement.

---

### Phase 4: Self-Governance & Maturity (Sessions 7-10)

These close the meta-governance gap and establish long-term sustainability.

#### P4-01: Add Governance Artifact Validation
**Scope:** CI step that validates:
- CLAUDE.md Section J skill count matches actual `.claude/skills/` count
- Every skill referenced in CLAUDE.md D.1, K.8 has a corresponding file
- Every skill file has required sections (Activation, Hard Constraints,
  Veto Behavior)
- ARCHITECTURE_BACKLOG.md has entries for every item in Section J Known
  Debt
- DEPRECATIONS.md exists and has entries for all `[Obsolete]` types
**Method:** Simple script scanning markdown and file system.
**Rationale:** Three meta-change types activate zero skills. Automated
validation closes this gap.

#### P4-02: Add Cross-Provider Conformance Test Infrastructure
**Scope:** Create shared conformance test base that runs the same test
logic against EF, Mongo, and Dapper (when Dapper matures).
**Pattern:** `[Theory]` with `MemberData` yielding provider-specific
repository factories. Each conformance test asserts identical behavior
across providers.
**Rationale:** K.2.11 and Cardinal Rule 4 require cross-provider parity.
Currently untestable without conformance infrastructure.

#### P4-03: Create Dapper Test Project
**Path:** `tests/Dsr.Architecture.Infrastructure.Persistence.Dapper.Tests/`
**Infrastructure:** `DapperTestFixture` with Testcontainers SQL Server,
`DapperRepositoryFactory` pattern.
**Initial tests:** Basic CRUD conformance tests matching EF/Mongo suites.
**Rationale:** K.2.11 is structurally impossible without this project.
Dapper is listed as alpha quality in known debt.

#### P4-04: Implement Directory.Packages.props
**File:** `src/Directory.Packages.props` (new)
**Change:** Centralize all NuGet package versions. Remove inline versions
from all `.csproj` files. Enable `<ManagePackageVersionsCentrally>true`.
**Rationale:** 12 projects with inline version specs. Version drift is
already tracked as known debt. Centralizing prevents silent divergence.

#### P4-05: Establish Governance Health Dashboard
**Method:** CI job that generates a summary report:
- Public API surface size per package (type + member count)
- Test coverage per package
- Known debt item count and age
- Fitness function pass/fail trend
- Deprecated API count and time since deprecation
**Output:** Markdown artifact attached to CI run, posted as PR comment.
**Rationale:** Section D.1 "System Health Signals" defines these metrics
but no mechanism captures them.

---

## Part IV: Dependency and Priority Map

```
Phase 0 (Constitutional Fixes)
   No dependencies. Execute first.
   │
   v
Phase 1 (CI Foundation)
   P1-01 (multi-package CI) ─── foundation for all subsequent CI work
   P1-02 (dependency validator) ─── no dependency
   P1-03 (forbidden patterns) ─── no dependency
   P1-04 (publish validation) ─── no dependency
   P1-05 (SDK versions) ─── no dependency
   │
   v
Phase 2 (Test Estate)
   P2-01 (Domain tests) ─── requires P1-01 for CI integration
   P2-02 (Application tests) ─── requires P1-01 for CI integration
   P2-03 (extract fitness functions) ─── requires P1-01 for CI integration
   │
   v
Phase 3 (Enforcement Hardening)
   P3-01 (fix FF-T01) ─── requires P2-03 (fitness functions in right project)
   P3-02 (fix K.2 violations) ─── no dependency, can parallel with Phase 2
   P3-03 (promote FF-T08-10) ─── requires P3-02 (violations fixed first)
   P3-04 (ApiCompat) ─── requires P1-01 for CI integration
   P3-05 (provider leakage) ─── requires P1-01 for CI integration
   │
   v
Phase 4 (Self-Governance)
   P4-01 (artifact validation) ─── requires Phase 0 fixes applied
   P4-02 (conformance infra) ─── requires P2-01, P2-02 test projects exist
   P4-03 (Dapper tests) ─── requires P4-02 conformance infrastructure
   P4-04 (Directory.Packages.props) ─── no dependency
   P4-05 (health dashboard) ─── requires P1-01 CI foundation
```

---

## Part V: Revised Scoring Projection

| Phase Completed | Projected Score | Key Improvement |
|----------------|-----------------|-----------------|
| Current state | 5.5/10 | — |
| After Phase 0 | 6.0/10 | Self-consistent constitution |
| After Phase 1 | 7.0/10 | Multi-package CI, publish gates |
| After Phase 2 | 7.5/10 | Test coverage for Domain, Application |
| After Phase 3 | 8.5/10 | Hard enforcement, ApiCompat, no violations |
| After Phase 4 | 9.0/10 | Self-governance, conformance, health metrics |

---

## Part VI: Corrected Final Verdict

### Previous Report Verdict (Challenged)
> CONDITIONAL APPROVE contingent on 4 fixes.

### Corrected Verdict
**DESIGN APPROVED. ENFORCEMENT NOT YET APPROVED.**

The governance system's constitutional design (CLAUDE.md, skills, tier
system, conflict resolution) is among the best-designed Claude governance
systems. The intellectual framework is sound.

The enforcement pipeline is embryonic. 80-85% of rules rely on
conversation-time skill evaluation with no CI backing. Breaking changes
can ship to NuGet undetected. 11 of 12 packages have zero automated
gates. The governance system cannot govern itself.

**The path from 5.5 to 9.0 is clear and achievable.** The phases above
are ordered by enforcement impact and have explicit dependencies. Phase 0
is documentation-only. Phase 1 creates the CI foundation. Phases 2-4
build on that foundation progressively.

**Key metric to track:** Percentage of Cardinal Rules with CI enforcement.
Current: ~10%. Target after Phase 3: >80%.
