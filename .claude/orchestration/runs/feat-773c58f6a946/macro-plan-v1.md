# Macro Plan

## 1. Feature Decomposition
- FS-DR-04: dependency hygiene and a Cardinal Rule 1 gate that checks the real graph. This covers build metadata, packaging metadata, CI tooling and docs only. Public surface delta is none.
  - A. Failing-first evidence for REL-073 (CAND-307, HIGH)
    - Add a pack-and-restore consumer check. It packs every packable `src/` project to a local feed. For each package it restores a fresh consumer that references only that package, with NU1605, NU1603 and NU1608 treated as errors and nuget.org as the only other source.
    - Show it failing with NU1605 on the parent commit (at least for Dsr.Architecture.Application). This check is the repro the defect lacks today, because REL-073 has no test carrying the KnownDefect trait.
  - B. Internal edge normalisation
    - Every Dsr.Architecture.* -> Dsr.Architecture.* edge becomes a ProjectReference. No `src/` project keeps a package reference to a Dsr.Architecture.* package.
    - Delete the unused nuget.org TryCatch 1.0.0 dependency from the EF, Mongo and Dapper persistence providers. It is removed, not replaced, because no source uses it. Newtonsoft.Json leaves their graphs with it.
    - Infrastructure.Provider takes Utilities as a project edge instead of the nuget.org 1.0.5 package.
    - Provider and Utilities get no version bump and no new published version (D10/C7).
  - C. Central Package Management for `src/`
    - One central version manifest with exact versions only. Per-project version attributes are removed. Any override needs a dated, commented reason.
    - Unify each package to a single version across `src/`. The baseline is what `src/` restores to on the parent commit. The Micro Plan justifies each package where projects disagreed.
    - Decide whether test projects adopt the manifest or are excluded, with the reason recorded in the Micro Plan.
    - A required CI guard rejects floating or range versions and per-project version attributes.
  - D. Provider dependency fidelity
    - The EF, Mongo and Dapper tests run on the third-party versions each provider package declares, or the declared version is raised to the tested one and recorded as a dependency change.
    - Settle Dapper's Npgsql: 9.0.0 is declared, but 10.x is what the conformance suite actually tests.
    - Add an assertion that fails when a provider dependency's loaded version differs from its declared version. It applies to all three providers.
  - E. Cardinal Rule 1 and Rule 2 gates on the real graph
    - Replace the grep-based Rule 1 job with a csproj graph check. It reads ProjectReference edges and Dsr.* package edges, and compares them against one versioned allowed-edges matrix.
    - The matrix is default-deny: a project missing from it fails the check. Exceptions carry an id, a reason and an expiry, and fail once expired. FS-ARCH-C-01 (expires 2027-02-28) carries over with the ARCH_C_EXPIRES behaviour preserved.
    - Extend the Rule 2 job. It now also checks the third-party package references of the abstraction packages against a forbidden-provider list. DEBT-001 and DEBT-002 are tracked exceptions. The existing source-text scan is kept.
    - A Newtonsoft.Json guard on the restored graph of every packable `src/` project.
    - A fixture-based self-test of the graph check. It covers three kinds of forbidden edge, an expired exception, and the current graph passing.
    - Both required job names stay exactly as they are.
  - F. Records
    - The 2.0 release notes get a dependency section: TryCatch removed (and Newtonsoft.Json with it), exact lower bounds replacing floating ones, and any declared version raised under D.
    - REL-073 moves to FIXED (EXECUTED) in the Defect Register, and the release-gate fixtures stay consistent.
    - The replacement CLAUDE.md text is proposed in the PR description for the maintainer. The pipeline does not edit CLAUDE.md.
- Conceptual phasing: A (evidence), then B (edges), then C (central versions), then D (provider fidelity), then E (gates), then F (records). A must come first so the failing-first evidence is captured on the unfixed code. E is checked against the graph that B and C produce.

## 2. Modules Involved
- Dsr.Architecture.Application — the main REL-073 target. Its declared lower bounds clash with those flowing in from Infrastructure.EDA.Abstractions, which causes NU1605. It also carries the FS-ARCH-C-01 matrix exception.
- Dsr.Architecture.Infrastructure.EDA.Abstractions, Dsr.Architecture.Infrastructure.EDA, Dsr.Architecture.Infrastructure.EDA.InMemory, Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework, Dsr.Architecture.Infrastructure.EDA.Providers.Kafka, Dsr.Architecture.Infrastructure.EDA.Providers.NATS, Dsr.Architecture.Observability — they carry floating versions (10.0.*, 2.5.*, 12.*) that become exact central pins.
- Dsr.Architecture.Infrastructure.Persistence.EntityFramework, Dsr.Architecture.Infrastructure.Persistence.Mongo, Dsr.Architecture.Infrastructure.Persistence.Dapper — the unused TryCatch 1.0.0 dependency (and Newtonsoft.Json) is removed. They are also subject to the declared-vs-tested version check, including Dapper's Npgsql.
- Dsr.Architecture.Infrastructure.Provider — its Utilities edge changes from package to project. It is not republished.
- Dsr.Architecture.Utilities — becomes the project target of Provider's edge. It is not republished. DEBT-002 (MongoDB.Bson) becomes a tracked Rule 2 exception.
- Dsr.Architecture.Domain.Specifications — DEBT-001 (EF Core) moves under central versioning and becomes a tracked Rule 2 exception.
- Dsr.Architecture.Domain, Dsr.Architecture.Persistence.Abstractions, Dsr.Architecture.Result — abstraction or leaf packages. They move under central versioning (their version attributes come out) and are scanned by the Rule 2 package check.
- Dsr.Architecture.TryCatch — no change. It is the in-repo project behind the nuget.org package the providers stop depending on.
- Dsr.Architecture.Api, Dsr.Architecture.EventSourcing, Dsr.Architecture.Infrastructure.Caching, Dsr.Architecture.Analyzers — governed by the central manifest because it covers every `src/` project. Each must be listed in the allowed-edges matrix, since unlisted projects fail.
- Outside `src/` (named conceptually): the CI workflow (both required jobs plus the new required checks), the release preflight dry run, the Defect Register, the 2.0 release notes, and the conformance and provider test suites, which are affected by D.

## 3. Data Flow
Version authority moves from each project to one central manifest. When a `src/` project is restored, its package references resolve to the single exact version in the manifest instead of a floating or project-local one. Pack writes those exact versions into each package's nuspec as lower bounds, so the bounds no longer depend on the pack date. Internal edges are now all ProjectReferences, so pack turns them into dependencies on sibling packages built from the same commit, not on stale nuget.org artifacts. The packed set goes to a local feed. For each package, a fresh consumer restores against that feed plus nuget.org. A clean restore with no downgrade, range or compatibility warnings is the end-to-end proof that REL-073 is fixed.

In parallel, the graph check reads every `src/` project file and extracts its project edges and Dsr.* package edges. It looks each edge up in the allowed-edges matrix and fails on any edge that is not allowed, any project that is not listed, and any exception past its expiry. The Rule 2 job reads the effective per-project third-party package references of the abstraction packages and compares them with the forbidden-provider list. Matrix exceptions apply, and the source-text scan still runs. The Newtonsoft guard reads the restored dependency graph of each packable project. The self-test feeds the checks controlled fixtures and requires a failure that names each injected edge, plus a pass on the real graph.

For providers, each provider's test process reports the versions of its declared third-party dependencies that it actually loaded. These are compared with the versions declared in the package, and any mismatch fails.

Finally, the evidence flows into the records. The before and after results of the consumer check go into the Defect Register (REL-073 FIXED), the dependency changes go into the 2.0 release notes, and the proposed CLAUDE.md edits go into the PR description.

## 4. Risks
### 4.1 Architecture Risks
- Unifying versions changes lower bounds. Today the same package (for example M.E.DependencyInjection.Abstractions) resolves to different versions in different `src/` projects. Under central management each package gets one version, which must be at least the highest one any project needs, or the downgrade that causes NU1605 comes back. So some packages that pinned lower (Application's 10.0.3) will have higher declared lower bounds. That is a visible dependency change for consumers and must appear in the release notes.
- "Restores to on the parent commit" is ambiguous where projects disagree. The Micro Plan has to pick one version per package and justify any departure.
- Test-project scope. The test projects carry divergent, deliberate pins: Testcontainers 4.0.0 in NATS tests and 4.4.0 elsewhere, an exact SSH.NET 2026.0.0 and Pkcs 9.0.21 pins. Bringing them under the same manifest would force a choice between unifying (version drift in Docker-backed suites) and overrides (each needing a dated reason). It also widens the change.
- Npgsql in a single process. Npgsql.EntityFrameworkCore.PostgreSQL 10 requires Npgsql 10. If the conformance suite verifies Dapper in the same process, Dapper cannot load its declared 9.0.0 there. That forces either raising Dapper's declared Npgsql, or running Dapper's verification in its own process.
- Raising only Dapper's Npgsql widens the gap between the declared third-party baselines of the providers, which bears on C.4 parity (see 4.3).
- Provider and Utilities stay unpublished but their metadata changes. Provider's packaged dependency on Utilities changes kind and target version. The release preflight dry run might read the changed project files as grounds to plan a new version of either. AC-b forbids that, so it must be confirmed.
- The matrix as the new authority. Any edge wrongly whitelisted, debt entered as an ordinary allowed edge instead of an exception, or loosening relative to today's per-project allow-lists silently weakens C.1 and C.2. The matrix must reproduce the current allow-lists exactly and only tighten them.
- Rule 2 must read per-project references. The central manifest lists every provider package version in one place. A Rule 2 check that read the manifest instead of each project's references would give false positives or hide real references.
- Newtonsoft.Json may arrive through a path other than TryCatch, for example a third-party dependency of an EDA or caching package. The guard would then fail on something this spec does not own.
- The Analyzers project usually needs specific Roslyn versions and special asset handling. Central pinning must not change the analyzer's runtime compatibility.

### 4.2 Testing Risks
- The failing-first evidence must be captured on the unfixed parent commit before any metadata change and declared in the Micro Plan as an expected interim failure. If the order slips, the §R.2 and §R.5 evidence is lost and cannot be rebuilt after the fact.
- The consumer check depends on the network (nuget.org) and runs in a required job. Network flakiness becomes required-check flakiness, so it needs a deterministic local feed and clear failure messages.
- The loaded-version assertion must be equivalent for EF, Mongo and Dapper. An assertion that only covers Dapper would leave a parity gap in verification.
- Splitting Dapper's verification into its own process (if chosen) must not lower the test count of any required job (§5.5). The new process must also run against real infrastructure via Testcontainers in a required job (§R.5).
- Some test projects (the EF tests) are outside the solution and run by project path. Changes to central versions or to test-project scope must be checked against those runs too, not only against the solution build.
- The self-test fixtures must be isolated from the real `src/` graph so injected forbidden edges can never leak into the real check, and the real graph passing must be a separate assertion.
- Running the build only without `--no-restore` would re-promote the known NU1603/NU1701 warnings and mask whether central versioning helped. Verification must use the CI form.

### 4.3 Governance Risks
- C.1 (AT_RISK, agrees with the Architect): the spec adds no inward-violating edge, but the replacement check becomes the authority. Mitigations are default-deny for unlisted projects, FS-ARCH-C-01 carried over with its 2027-02-28 expiry and ARCH_C_EXPIRES behaviour, an exact match of today's allow-lists, and the self-test.
- C.2 (PASS, agrees with the Architect): the gate gets stricter. DEBT-001 and DEBT-002 must be exceptions with an id and a reason or expiry, not ordinary allowed edges. Otherwise known debt becomes permanently whitelisted, which goes against "quarantined, not extended".
- C.3 (AT_RISK, agrees with the Architect): ApiCompat sees no change, but nuspec dependency removals and raised lower bounds are observable dependency-contract changes. Under §R.1 they are acceptable for 2.0 only with release-notes entries (AC-h).
- Classification exposure (§B and §R.2), additional to the Architect's review. The spec classifies itself as L1 "dependency metadata only" and Gate 1 as delegable. This depends on two judgements:
  - (a) nuspec dependency changes are metadata, not public surface (C.3, §B.3 "no silent semantic changes"). They are not silent because they are recorded in the release notes, but the maintainer may disagree.
  - (b) the strict §R.2 Gate 1 check expects each cited REL entry to name a repro test with the KnownDefect trait. REL-073 has none: its evidence is non-test, and AC-d creates the repro inside this spec.

  If the Gate 1 approver reads §R.2 strictly, the REL-073 part cannot be pre-verified as a defect fix. The spec would then rest on L1 as an internal change with no surface change, not on the §R.2 defect-fix route. If (a) is judged L3, an ADR is needed and delegation no longer applies. I recommend that Gate 1 make this call explicitly rather than by default.
- C.4 (AT_RISK, agrees with the Architect): raising Dapper's declared Npgsql alone is acceptable as a dependency fix, but the declared-vs-loaded assertion must cover all three providers.
- C.5 (PASS): no `[Obsolete]` is added, and deprecating 1.x on nuget.org is out of scope.
- §R.3: removing the TryCatch dependency removes no package or capability; the TryCatch project stays.
- §R.5: the consumer check runs in a required job, never in the known-defects job. That is consistent because the fix lands in the same spec.
- AC-j / CLAUDE.md: the pipeline must not edit CLAUDE.md. Two lines become stale: the Commands bullet on the Rule 1 grep and the §J entry "No centralized package versioning". They are only proposed in the PR description.

## 5. Strategic Options
- Npgsql resolution
  - (N1) Raise Dapper's declared Npgsql to the 10.x already tested. Trade-offs: the smallest change and consistent with the .NET 10 baseline, with no test topology change. Consumers on Npgsql 9 must upgrade, which needs a release-notes entry, and it widens the declared-baseline gap between providers.
  - (N2) Keep 9.0.0 and verify Dapper in its own test process pinned to 9.0.0. Trade-offs: no consumer-visible raise. It costs test-topology complexity, an extra Docker-backed required run, and a constraint that keeps it from rejoining the shared conformance process.
- Central manifest scope
  - (S1) Scope it to `src/` only, with test projects excluded for a documented reason. Trade-offs: minimal blast radius, and the deliberate test-only pins (Testcontainers, SSH.NET, Pkcs) stay untouched. Test drift is still caught for providers by the loaded-version assertion. Two version regimes remain in the repo.
  - (S2) Make it repository-wide. Trade-offs: one source of truth. It forces Testcontainers to be unified or overridden, which risks Docker-suite behaviour changes and adds scope well beyond REL-073.
- Version unification baseline
  - (V1) Use the highest version any `src/` project restores to on the parent commit, per package. Trade-offs: removes the cause of the downgrade by construction and stays close to the parent. It raises some declared lower bounds.
  - (V2) Use the lowest common version. Trade-offs: the most permissive lower bounds for consumers. It reintroduces the downgrades REL-073 describes wherever a project was built against something newer.
- Graph source for the gates
  - (G1) Parse project files statically for edges (Rules 1 and 2), and read the restored graph only for the Newtonsoft guard. Trade-offs: deterministic, fast and testable with fixtures. The transitive third-party check is limited to the guard.
  - (G2) Use the restored graph for everything. Trade-offs: covers transitive edges. It needs a restore inside the gate job, is slower and noisier, and complicates the fixture self-test.

## 6. Recommended Path
- Primary: Capture the REL-073 failing-first consumer check on the parent commit first. Then normalise the internal edges, removing TryCatch from the three providers and making Provider -> Utilities a project edge with no version or publish change. Introduce a `src/`-scoped central manifest (S1), with each package unified to the highest version it restores to on the parent commit (V1) and per-package justification in the Micro Plan. Raise Dapper's declared Npgsql to the tested 10.x (N1), and add the declared-vs-loaded assertion for EF, Mongo and Dapper alike. Replace the Rule 1 job and extend the Rule 2 job with a static project-file graph check against a single default-deny allowed-edges matrix (G1). DEBT-001, DEBT-002 and FS-ARCH-C-01 go in as dated or tracked exceptions, and the Newtonsoft guard reads the restored graph. Keep both required job names and add the fixture self-test. Close with the release-notes dependency section, REL-073 FIXED with the check path, and the proposed CLAUDE.md text in the PR description. Gate 1 should explicitly confirm the L1 classification and the use of the in-spec check as REL-073's repro (see 4.3).
- Fallback: If Gate 1 judges the nuspec dependency changes to be public-surface (L3), split the spec. Ship the non-consumer-visible parts first as L1: the graph check and matrix, the self-test, the guards in report-only mode against the current graph, and the src-scoped central versioning pinned to the exact versions currently published. Move the TryCatch removal, the lower-bound raises and the Npgsql raise into a follow-up FeatureSpec under an accepted recovery ADR. If raising Npgsql is rejected on its own, switch to N2 (Dapper verified in its own process pinned to 9.0.0) without changing the rest of the primary path.

## Architecture

### 1. Domain Impact
- AggregateRoot<TId> / Entity / value objects (Dsr.Architecture.Domain): no impact. AC-i fixes public_surface_delta at none, with no src/**/*.cs or PublicAPI.*.txt change.
- Dsr.Architecture.Domain.Specifications package metadata: its Microsoft.EntityFrameworkCore 10.0.3 PackageReference (DEBT-001) moves under central version management and becomes a dated or tracked exception in the Rule 2 matrix. No domain semantics change.
- Persistence provider packages (EntityFramework, Mongo, Dapper): the dependency on the nuget.org package Dsr.Architecture.TryCatch 1.0.0 is removed from their nuspec, and Newtonsoft.Json with it. Dapper's declared Npgsql 9.0.0 is either kept and tested at 9.0.0, or raised to the version tested (AC-e). No repository or Unit of Work behaviour changes.
- Result / Observability / EDA packages: floating versions (10.0.*, 2.5.*, 12.*) become exact pins, which fixes the nuspec lower bounds. No domain types are touched.

### 2. Layer Boundaries
- Layers touched, in dependency order:
  - Domain and Domain.Specifications (csproj metadata only)
  - Persistence.Abstractions (CPM only)
  - Application (CPM only; the REL-073 consumer-restore target)
  - Infrastructure: EDA.*, Persistence.EntityFramework/Mongo/Dapper, Provider, Utilities (csproj metadata)
  - Leaf packages Result and Observability (CPM only)
  - Out-of-graph tooling: .github/workflows/ci.yml, .github/scripts/, docs/Releases/2.0, DefectRegister.md
- Direction of flow: the spec adds no new layer-to-layer dependency. One edge changes kind: Infrastructure.Provider -> Utilities goes from a nuget.org PackageReference (1.0.5) to a ProjectReference. Infrastructure -> Infrastructure is allowed by C.1. Three edges are deleted: EF, Mongo and Dapper -> TryCatch (PackageReference). The new allowed-edges matrix becomes the machine-readable form of the C.1 direction (Infrastructure -> Application -> Persistence.Abstractions -> Domain.Specifications -> Domain, plus the leaf packages Result and Observability). It has to reproduce the allow-lists in the current `dependency-direction` job (ci.yml lines 310-389) and the FS-ARCH-C-01 exception (Application -> Infrastructure.EDA.Abstractions, ARCH_C_EXPIRES=2027-02-28) without loosening them.

### 3. Leakage Risks
- The allowed-edges matrix could normalise known debt. DEBT-001 (Domain.Specifications -> Microsoft.EntityFrameworkCore) and DEBT-002 (Utilities -> MongoDB.Bson 3.6.0) must sit in the matrix as exceptions with an id and a reason/expiry (AC-f), not as ordinary allowed edges. Otherwise C.2 debt becomes permanently whitelisted and can be extended without the check noticing.
- Making Provider -> Utilities a ProjectReference means Provider's restored graph now takes MongoDB.Bson from the in-repo Utilities project, not from Utilities 1.0.5. Provider is an Infrastructure project, so this is not leakage into an abstraction package. Still, it must not add any MongoDB.* reach beyond DEBT-002, and Provider's nuspec dependency on Utilities changes kind even though neither package is republished (D10/C7).
- Central Package Management puts all provider package versions (EF Core, MongoDB.*, Dapper, Npgsql, Confluent.Kafka, NATS.*) in one Directory.Packages.props. A PackageVersion entry does not by itself create a reference, so this is no leakage. The C.2 boundary is still enforced by PackageReference per project, and the Rule 2 forbidden-provider check (AC-f) has to read the effective per-project references, not the central props.

### 4. Cardinal Rule Review
- C.1: AT_RISK — no new inward-violating edge. The risk is that the replacement graph check (AC-f/g) becomes the authority, so any edge whitelisted wrongly in the matrix or any project missing from it would silently weaken the C.1 gate. That includes the FS-ARCH-C-01 exception, which must keep its 2027-02-28 expiry.
- C.2: PASS — no provider type enters an abstraction package. The Rule 2 gate gets stricter (PackageReference scan added, .cs text scan kept), and the existing DEBT-001/DEBT-002 leaks stay as tracked exceptions, so they are quarantined, not extended.
- C.3: AT_RISK — no public type or member changes, so ApiCompat sees nothing. But removing TryCatch, and with it Newtonsoft.Json, from the EF/Mongo/Dapper nuspecs and changing nuspec lower bounds are observable dependency-contract changes for consumers who relied on the transitive flow. Under §R.1 that is acceptable only if it is recorded in the 2.0 release notes (AC-h). The L1 classification (no ADR) depends on these being treated as dependency metadata, not as surface.
- C.4: AT_RISK — no abstraction method is added. AC-e may raise Dapper's declared Npgsql (9.0.0 -> 10.x) alone, so declared third-party versions can diverge further across providers. Parity of the "tested at declared version" assertion has to hold for EF, Mongo and Dapper alike (constraints.providers lists all three).
- C.5: PASS — no [Obsolete] is introduced. 1.x package deprecation on nuget.org (DEPRECATE-1X-001) is explicitly out of scope.

### 5. Known-Debt Interaction
- Y — the spec interacts with these Known Architectural Debt entries in CLAUDE.md §J:
  - "Dapper provider at alpha quality (parity gap)": AC-e on Npgsql declared versus tested.
  - "Domain.Specifications -> EF Core": carried as a Rule 2 matrix exception, not resolved.
  - "No centralized package versioning (Directory.Packages.props missing)": resolved by AC-a. Per AC-j, the maintainer edits the CLAUDE.md line, not the pipeline.
  - "Utilities -> MongoDB.Bson": carried as a Rule 2 matrix exception, and its flow into Provider is now via ProjectReference.
  - "Verified reliability defects: docs/Refactors/Reliability/DefectRegister.md": REL-073 moves to FIXED. Because REL-073 has no KnownDefect-trait repro today, the §R.2 defect-fix classification at Gate 1 depends on the new pack-and-restore check serving as the failing-first repro (AC-d).
