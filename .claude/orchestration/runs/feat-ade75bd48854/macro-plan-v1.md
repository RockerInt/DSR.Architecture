# Macro Plan

## 1. Feature Decomposition
- Release trigger and entry control
  - Replace the push-to-main publish trigger. A release starts only from a release-train tag (`release/YYYY.MM.DD[.N]`, already approved) or a manual dispatch.
  - Ref guard: the released commit must be an ancestor of main. The tag must match the release-train pattern. A manual dispatch that really publishes may run only from main.
  - Workflow hygiene: read-only default permissions, no interleaving of two releases, the SDK version matches the repo setting, and the NuGet secret is reachable only by the push step, which never runs in dry-run mode.
- Package discovery
  - The packable set is computed at run time from each project's evaluated packability. No hand-maintained list, and the solution file is not used as the source of truth, because EventSourcing is packable but not in the solution.
  - Expected result on the current tree: exactly 22 packages.
- Build and pack
  - CI-form build (Release, warnings as errors, no restore during the build), then pack without rebuilding.
  - All-or-nothing: if any of the 22 fails to build or pack, the run stops before preflight.
- Internal dependency graph and ordering
  - The internal package graph comes from the packed package metadata (dependencies in the framework's own namespace).
  - The push order is a topological sort. A cycle fails the run. The order follows the inward direction of Cardinal Rule 1.
- Preflight version classification
  - Each package is classified against nuget.org as NEW, IDENTICAL or CONFLICT.
  - Equivalence covers three things: the public API in both directions (including constraints, defaults, [Obsolete] and enum values), the dependency groups, and the target-framework folders. A version number alone never proves equivalence.
- Preflight closure check
  - Every internal dependency of a NEW package must be NEW in the same run or IDENTICAL on nuget.org at the declared version.
  - Both checks finish for all packages and print one combined report before the run fails.
- Push semantics
  - Only NEW packages are pushed, one at a time, in dependency order. Duplicates fail loudly (no skip-duplicate). IDENTICAL packages are reported as "already published".
  - Re-running after a partial failure is safe, because packages already pushed now classify as IDENTICAL.
- Dry-run and reporting
  - Dry run is the default for manual dispatch. It does everything except push.
  - Output is a Markdown summary plus a JSON artifact. Exit codes: 0 = releasable, 2 = blocked, 1 = tool failure.
- Single implementation with self-verification
  - One checked-in release script set, called by both the release workflow and CI.
  - Network-free self-verification against small fixture packages and a local stand-in for nuget.org.
- Pre-merge evidence
  - A new, strictly additive CI job runs the self-verification, then a live dry run against nuget.org. It passes on "blocked" (exit 2) and fails only on self-verification failure or exit 1 (approved).
- Removing bypasses
  - Delete the 13 manual per-package publish workflows (approved). Afterwards only the release workflow references the NuGet secret.
- Recording follow-ups
  - Add two architecture backlog items:
    - EventSourcing is not in the solution and must be resolved before the first release.
    - Investigate the Domain.Specifications package dependency on EF Core against Cardinal Rule 2.
- Release state at merge
  - The release workflow stays disabled. Re-enabling it is a manual maintainer step after the post-merge dry run.

Conceptual phasing:
1. Discovery, build and pack.
2. Graph and ordering.
3. Classification and closure.
4. Reporting and exit semantics.
5. Push gating.
6. Wiring the workflow and CI, then removing the bypasses and adding the backlog items.

## 2. Modules Involved
No project under `src/` is modified. Every packable project is an input that is only read: its declared version, package identity, packability and packed dependency metadata.
- Dsr.Architecture.Result: root of the internal graph. Never published. Classified NEW.
- Dsr.Architecture.Domain: CONFLICT at 1.0.6 (API moved to Result, new Result dependency).
- Dsr.Architecture.Domain.Specifications: CONFLICT at 1.0.5. Carries the EF Core package dependency that backlog item (2) investigates.
- Dsr.Architecture.Persistence.Abstractions: CONFLICT at 1.0.7 (Result to Outcome change). Every persistence provider and Application depend on it.
- Dsr.Architecture.Application: NEW at 2.0.0. Its closure depends on CONFLICT packages.
- Dsr.Architecture.TryCatch: CONFLICT at 1.0.0. The EF, Mongo and Dapper providers depend on it.
- Dsr.Architecture.Utilities: CONFLICT at 1.0.5. Includes the known MongoDB.Bson debt.
- Dsr.Architecture.Infrastructure.Provider: CONFLICT at 1.0.4.
- Dsr.Architecture.Infrastructure.Persistence.EntityFramework: CONFLICT at 1.0.5.
- Dsr.Architecture.Infrastructure.Persistence.Mongo: NEW at 1.1.0.
- Dsr.Architecture.Infrastructure.Persistence.Dapper: never published, NEW. Known alpha-quality parity debt.
- Dsr.Architecture.Infrastructure.EDA and the five EDA packages (Abstractions, InMemory, Outbox.EntityFramework, Providers.Kafka, Providers.NATS): never published, NEW. They test the graph ordering below Application.
- Dsr.Architecture.Infrastructure.Caching, Dsr.Architecture.Analyzers, Dsr.Architecture.Api, Dsr.Architecture.Observability: never published, NEW. Analyzers exercises comparison of analyzer folders.
- Dsr.Architecture.EventSourcing: packable but not in the solution. This proves that discovery cannot rely on the solution file, and it is the subject of backlog item (1).

## 3. Data Flow
1. A release-train tag push or a manual dispatch (dry run by default) starts the release workflow. In parallel, every pull request and every push to main starts the new CI preflight job, which always runs as a dry run with no secrets.
2. The ref guard checks the tag pattern, that the commit descends from main, and that a real dispatch runs from main. Any failure ends the run.
3. Discovery evaluates packability for every project under `src/` and produces the set of 22 packages.
4. All 22 are built in CI form and packed. Any failure ends the run before preflight.
5. Each packed package's metadata gives its internal dependency edges. These form the internal graph, which is topologically sorted. A cycle ends the run with exit 1.
6. For each package, nuget.org is queried by PackageId and Version.
   - If the version is absent, the package is NEW.
   - If the version is present, the published package is downloaded and compared with the fresh one on public API, dependency groups and TFM folders. The result is IDENTICAL or CONFLICT ("changed without version bump").
7. The closure check walks every NEW package's internal dependencies at their declared versions. A dependency that is a CONFLICT, or that exists neither in the run nor on nuget.org, is a closure failure.
8. A combined report is produced: per-package identity, repo version, latest nuget.org version, classification, closure status and push position, plus the verdict. It goes to the run summary (Markdown) and a JSON artifact.
9. Verdict and exit:
   - Blocked: exit 2. Nothing is pushed. The release workflow fails. The CI preflight job prints the report and passes.
   - Releasable and dry run: exit 0. Nothing is pushed.
   - Releasable and real run: NEW packages are pushed one at a time in topological order. This is the only point where the NuGet secret is used.
10. Expected result on the current tree: 7 CONFLICT, 15 NEW, 0 IDENTICAL, closure failures on NEW packages that depend on CONFLICT packages, verdict "blocked".

## 4. Risks
### 4.1 Architecture Risks
- False negatives in the API comparison: if the comparison tool ignores parameter defaults, [Obsolete] changes, generic constraints or enum values, a changed package could pass as IDENTICAL. That would defeat the purpose of the gate (C.3 / §E.3). The comparison method has to be chosen for full coverage of criterion (a), not for convenience.
- False positives from nondeterministic packing: assembly bytes, MVIDs, timestamps and metadata ordering differ between packs. Comparing bytes or package hashes instead of normalized API and dependency data would turn every published package into a CONFLICT, so re-runs would never be idempotent.
- Normalizing away known debt: the preflight must not whitelist or normalize the Domain.Specifications EF Core dependency or the Utilities MongoDB.Bson change. Doing so would quietly bless Known Architectural Debt (see the Architecture section, §3).
- Live dependency on nuget.org: flat-container availability and latency become a CI dependency. A network failure must be reported as a tool failure (exit 1), never as NEW, because a NEW misclassification could open the closure check.
- Discovery drift: packability evaluation depends on MSBuild property resolution. A project that inherits or overrides packability in an unexpected way could be silently included or left out. The "exactly 22" expectation is the guard.
- Fixture assets leaking into the framework graph: fixture packages and any helper project for the release tooling must sit outside `src/`. Otherwise discovery, the solution build, or the IEG/QGS inventories would count them.
- The graph is derived from packed metadata, not project references: if any project's package dependencies ever diverge from its project references, the push order follows what is actually published. That is the correct behavior, but it can surprise readers.

### 4.2 Testing Risks
- Network-free self-verification is mandatory. A fixture path that falls through to live nuget.org would make CI nondeterministic and could hide classification bugs.
- The "identical despite different assembly bytes" fixture is the most important negative case. Without it, a byte-level comparison bug would go unnoticed.
- The live dry-run expectation (exactly 7 CONFLICT / 15 NEW / 0 IDENTICAL) is a point-in-time fact. Any nuget.org publication or version bump on main changes it. The CI job must not hard-assert those counts, or it becomes brittle. Only exit-code semantics are enforced.
- Because the CI job passes on exit 2, a regression that wrongly returns 2 instead of 0 or 1 would not fail CI. The self-verification has to cover the exit-code mapping explicitly.
- Release workflow trigger and ref-guard behavior cannot be exercised before merge, because a dispatchable workflow must exist on the default branch. The post-merge dry run is the only end-to-end evidence for the workflow wiring.

### 4.3 Governance Risks
- C.3 (public surface is a wire protocol): the feature strengthens C.3. The residual risk is a comparison method too weak to catch every surface change. That is a stealth break the gate was meant to prevent. This matches the Architecture section's C.3 PASS and does not contradict it.
- C.1 (dependencies flow inward): no project reference changes. The existing CI dependency-direction job greps project references. Any helper project or fixture added for the release tooling must not be under a path that job scans, and the job itself must not be edited. This matches the Architecture section's C.1 PASS.
- C.2 (provider concepts stay in provider projects): backlog item (2) only records an investigation. Adjusting the Provider Leakage CI check, or the Domain.Specifications package dependency, is out of scope and must not be slipped into this change. This matches the C.2 PASS.
- C.4 / C.5: no exposure. Providers are only classified. The [Obsolete] marking exists only in a fixture, never on shipped surface. This matches the PASS verdicts.
- Scope discipline: the FeatureSpec lists the files allowed to change. Editing existing CI gate jobs or DEBT informational checks, or touching anything under `src/` or `tests/`, would break the "no version or source changes" criterion.
- Secret exposure: the NuGet secret must be referenced only in the release workflow's push step, never in CI. Deleting the 13 bypass workflows is what makes that criterion verifiable.
- Release state: the release workflow must remain disabled at merge. Re-enabling it is a manual maintainer action and out of scope.

## 5. Strategic Options
- API comparison method A: a checked-in, version-pinned System.Reflection.Metadata API dumper that compares normalized dumps in both directions. Trade-offs:
  - It covers every criterion-(a) dimension explicitly: defaults, [Obsolete], constraints and enum values.
  - It matches the method used in the 2026-11-28 comparison, which produced the expected 7 conflicts.
  - It is deterministic and needs no extra tool download.
  - It adds a small piece of tooling outside `src/` that has to be maintained.
- API comparison method B: an exact-version-pinned ApiCompat tool in strict mode, run in both directions. Trade-offs:
  - It is a Microsoft-maintained, standard tool, so there is less custom code.
  - Its default rules may not flag parameter-default changes or newly added [Obsolete] markings without extra configuration. That creates a false-negative risk against criterion (a).
  - Its output is harder to fold into the per-package report.
- Pipeline shape A: one job does discovery, build, preflight and push, with the push step conditional on the verdict and the dry-run flag. Trade-offs:
  - Simplest to read and reason about.
  - The secret is scoped by step, not by job.
- Pipeline shape B: a preflight job hands an artifact to a separate push job that alone holds the secret. Trade-offs:
  - Stronger isolation of the secret.
  - The packed set must be handed over as an artifact, which adds complexity and a risk that the pushed packages are not the packages that were verified.
  - The FeatureSpec's step-level secret scoping is enough.

## 6. Recommended Path
- Primary: Pipeline shape A with comparison method A, built in the conceptual phases from §1.
  - One release script set, shared by the release workflow and the additive CI preflight job.
  - Discovery from evaluated packability.
  - All-or-nothing CI-form build and pack.
  - A topological order from packed metadata.
  - Classification that compares a normalized, pinned metadata dump plus the dependency groups and TFM folders.
  - A combined report with the 0/2/1 exit semantics.
  - Push only NEW packages, without skip-duplicate.
  - Then delete the 13 bypass workflows, add the two backlog items, and leave the release workflow disabled.
  - Why: under the §D priority order, the contract's correctness and backward compatibility come first. Method A gives the most complete C.3 coverage and reproduces the verified baseline (7/15/0).
- Fallback: comparison method B (pinned ApiCompat, strict, both directions), with the rules for attribute and default-value changes explicitly turned on.
  - Use it if method A's tooling proves too costly to keep correct, or if review prefers a standard tool.
  - It is acceptable only if the self-verification fixtures for a new [Obsolete] marking and a changed API under the same version still produce CONFLICT.

## Architecture

### 1. Domain Impact
- None (no aggregate or value object): the FeatureSpec changes no file under src/ or tests/ (criterion "No version or source changes"), and public_surface_delta is "none". Every Domain, Domain.Specifications, Persistence.Abstractions, Application and Infrastructure.* type stays the same.
- Release artifact identity: this is a non-domain, process-level change. The pipeline now enforces that a published (PackageId, Version) pair is immutable with respect to public API, nuspec dependency groups and TFM folders. The 22 packable projects are read as inputs only (csproj `<Version>`, evaluated IsPackable, packed .nuspec). None of them changes.

### 2. Layer Boundaries
- Layers touched: none of `Domain → Specifications → Persistence.Abstractions → Application → Infrastructure`. All changes sit outside the layered graph, in CI/release tooling: .github/workflows/publish.yml, one additive job in .github/workflows/ci.yml, deletion of the 13 .github/workflows/publish-Dsr.Architecture.*.yml, new .github/scripts/release/ and .github/scripts/fixtures/release/, and two ARCHITECTURE_BACKLOG.md entries.
- Direction of flow: only one way, from tooling to the layers, at build/pack time. The release scripts read src/*/*.csproj properties and packed .nuspec dependency edges, and push in topological order of the internal package graph. That order matches the inward dependency direction: Result → Domain → Domain.Specifications → Persistence.Abstractions → Application / Infrastructure.*. No src project gains a ProjectReference or PackageReference. No src project references the tooling or the fixture packages.

### 3. Leakage Risks
- Existing CI gate jobs could be weakened: ci.yml already holds the mechanical Cardinal Rule checks ("Dependency Direction (Cardinal Rule 1)" and "Provider Leakage (Cardinal Rule 2)", which scans *.cs under src/Dsr.Architecture.Domain, Application and Persistence.Abstractions). The new "Release preflight (dry run)" job must be strictly additive. Editing those existing jobs, or the DEBT-001/DEBT-002 informational checks, is outside the FeatureSpec's file scope.
- Fixture packages under .github/scripts/fixtures/release/ could leak into the layered graph: they must stay outside src/, so the `src/*/*.csproj` discovery glob, src/Dsr.Architecture.sln, `dotnet test` on the solution and tools/Dsr.Ieg inventory never see them. If they did, they would become phantom packable projects or count toward IEG/QGS metrics.
- Provider-type exposure in the published API comparison: the strict API comparison of Domain.Specifications and Utilities will surface the known provider dependencies (Microsoft.EntityFrameworkCore 10.0.3, MongoDB.Bson 2.25.0→3.6.0) as CONFLICT detail. The tooling must report these, not normalize or whitelist them. Otherwise the release gate would quietly bless Known Architectural Debt.

### 4. Cardinal Rule Review
- C.1: PASS — no ProjectReference or PackageReference changes in src/. The push order is derived from, and matches, the existing inward graph. The ci.yml dependency-direction job stays the same.
- C.2: PASS — no abstraction package changes. Backlog item (2) only investigates the existing Domain.Specifications → EF Core package dependency and does not extend it.
- C.3: PASS — public_surface_delta is "none". The preflight strengthens C.3 by blocking republication of a changed surface under an unchanged version. The 7 existing "changed without version bump" packages are detected, not remediated (out of scope).
- C.4: PASS — no persistence abstraction method is added or changed. The EF, Mongo and Dapper providers are only classified (Dapper and Mongo are NEW; EF is CONFLICT), not altered.
- C.5: PASS — no `[Obsolete]` is added to framework surface. The `[Obsolete]` fixture is a test asset under .github/scripts/fixtures/release/ and is not a shipped public type.

### 5. Known-Debt Interaction
- Y — "Dapper provider at alpha quality (parity gap)": Infrastructure.Persistence.Dapper was never published and is classified NEW. The spec publishes nothing, so the parity gap is neither shipped nor extended.
- Y — "Domain.Specifications -> EF Core (audit doc 02, doc 09)": backlog item (2) investigates why the package-level EF Core 10.0.3 dependency is not flagged by the ci.yml Provider Leakage job (DEBT-001). Tracked, not extended.
- Y — "No centralized package versioning (Directory.Packages.props missing)": versions are read per csproj `<Version>` and never from the tag. Directory.Packages.props is explicitly out of scope, so the debt is neither fixed nor worsened.
- Y — "Utilities -> MongoDB.Bson": shows up as part of the Utilities 1.0.5 CONFLICT (MongoDB.Bson 2.25.0→3.6.0). Reported by the preflight, not modified.
