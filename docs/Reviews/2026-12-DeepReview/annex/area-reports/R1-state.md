# R1-state: current state, maturity, advertised vs verified, documentation drift

Reviewer area: R1-state. Commit 7ae88d4 (branch `review/deep-2026-12`, == origin/main). Date: 2026-12-02.
The repository was not modified. Executable checks ran only under
`../dsr-deep-review-scratch/verify/R1-state/`, against the local feed packed from this commit and nuget.org.

## 0. Summary

- **13 of 22 packages have never been published.** Of the 9 that have, **7 carry a csproj version equal to the nuget.org
  version but different content** (REL-043). I quantified the drift with the repo's own `ApiDump.cs`. Domain 1.0.6 lost 226
  public API lines and gained 14. Persistence.Abstractions 1.0.7: −30/+25. EF 1.0.5: −69/+344. TryCatch and Utilities
  even change TFM (net9.0 → net10.0).
- **There are two sources of truth for TryCatch and Utilities.** EF, Mongo and Dapper consume `Dsr.Architecture.TryCatch`
  1.0.0 from nuget.org, and Provider consumes `Dsr.Architecture.Utilities` 1.0.5 from nuget.org. No project consumes the repo
  sources of those two packages. Through these references every persistence provider pulls in a net9 assembly and
  Newtonsoft.Json, and Provider pulls in MongoDB.Bson 2.25. The release closure check would let this through after a version bump.
- **The analyzer enforcement that CLAUDE.md claims does not exist on `src/`.** No src project loads the analyzers.
  DSR_RES_001 also exempts every `Dsr.Architecture.*` assembly. No package carries the analyzers to consumers (EXECUTED probe).
- **Two shipped package READMEs belong to other packages.** The EDA nupkg ships the Provider README and the Result nupkg
  ships the Domain README. Domain, Application, Caching and Specifications READMEs reference removed or nonexistent APIs.
  The Caching configuration snippet does not compile (EXECUTED).
- **Docs that CLAUDE.md calls authoritative are stale.** CLAUDE.md names `docs/Wiki/01-11` as the authoritative audit docs.
  They still classify the deleted Domain Result/Guard API as "Stable" and EF and Caching as "Ready". AI agents are told to
  read them first (§I).
- **Maturity verdicts:** no package qualifies as *stable*. Five are *broken* on their primary path (EF, Dapper, Caching,
  Kafka, NATS composition). Three are *orphaned* (EventSourcing, TryCatch, Utilities), plus one orphaned package that exists
  only on nuget.org (`Dsr.Architecture.Infrastructure.Persistence` 1.0.10).

---

## 1. Findings

### DEBT-101: Sibling Dsr packages consumed from nuget.org make the repo sources of TryCatch and Utilities orphans, and the release closure cannot see it
- **Severity:** HIGH. **Evidence:** STATIC + EXECUTED (assets files, nupkg inspection).
- **Location:**
  - `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/…csproj:34`, `…Mongo/…csproj:39` and `…Dapper/…csproj:41`
    all have `<PackageReference Include="Dsr.Architecture.TryCatch" Version="1.0.0" />`.
  - `src/Dsr.Architecture.Infrastructure.Provider/…csproj:28` has `<PackageReference Include="Dsr.Architecture.Utilities" Version="1.0.5" />`.
  - `.github/scripts/release/preflight.py:419-429` (`_closure_reason`).
  - `.github/workflows/architecture-gates.yml:196-212` (Internal Dependency Drift Check).
- **Observed:**
  - `src/*/obj/project.assets.json` shows the resolved packages. EF and Mongo resolve `Dsr.Architecture.TryCatch/1.0.0` and
    `Newtonsoft.Json/13.0.3`. Provider resolves `Dsr.Architecture.Utilities/1.0.5`, `MongoDB.Bson/2.25.0` and
    `Newtonsoft.Json/13.0.3`. Mongo itself resolves MongoDB.Bson 3.9.0.
  - The nuget.org TryCatch 1.0.0 targets **net9.0** and depends on Newtonsoft.Json 13.0.3. The repo TryCatch targets net10.0
    with no dependencies and adds 2 `[Obsolete]` members. The nuget.org Utilities 1.0.5 targets net9.0 with Bson 2.25.0 and
    Newtonsoft. The repo Utilities 1.0.5 targets net10.0 with Bson 3.6.0 (EXECUTED nuspec/ApiDump diff).
  - TryCatch is referenced but used in **0** source files of EF, Mongo and Dapper (grep). ResidualRisks.md §7 names only EF
    and Dapper; Mongo has the same reference.
  - Closure blind spot. `_closure_reason` accepts a dependency when the in-run version differs from the declared version and
    the declared version exists on the feed. If TryCatch or Utilities are bumped to fix their CONFLICT, EF, Mongo, Dapper and
    Provider 2.0 will still declare and ship the nuget.org 1.0.0/1.0.5 binaries.
  - The required "Internal Dependency Drift Check" only runs `dotnet outdated` on the EF csproj (`--include "Dsr.Architecture"`).
    It passes because 1.0.0 is the latest TryCatch, and it never compares a PackageReference with the in-repo source.
- **Expected:** framework packages reference sibling packages via ProjectReference, so one commit produces one consistent
  graph. The release fails when a published package depends on a sibling ID at a version the release does not produce.
- **Why it matters:** CLAUDE.md §F.3 bans Newtonsoft.Json, yet every persistence provider pulls it in transitively. The repo
  code of TryCatch/Utilities (including the REL-049 fix area) is never what consumers run. The local scratch feed hides this:
  it maps all `Dsr.Architecture.*` IDs to the repo-packed versions, so consumer probes in this review see a TryCatch without
  Newtonsoft. Purpose half 1 (composable packages) and S1–S6 dependency hygiene.
- **How to verify:** `python3 -c` over `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/obj/project.assets.json`
  `libraries` (done). Then restore a consumer of nuget.org EF 1.0.5 with a nuget.org-only source and list Newtonsoft in
  `project.assets.json`.
- **Recommended correction:** remove the unused TryCatch PackageReference from EF, Mongo and Dapper (dead dependency, an L1
  defect fix by packaging). Turn Provider → Utilities into a ProjectReference. Add a release/CI check that fails when any
  `src` csproj has a `PackageReference` whose ID matches a `src/*/*.csproj` PackageId.
- **Dependencies / side effects:** changes nuspec dependency groups of EF, Mongo, Dapper and Provider. Those packages are
  NEW or CONFLICT anyway. Related: REL-043, REL-049, ResidualRisks.md §7, ADR-REL-012 (Proposed).

### DEBT-102: DSR analyzers never run on framework code and never reach consumers; the "build gate" is a no-op
- **Severity:** HIGH. **Evidence:** STATIC + EXECUTED.
- **Location:**
  - `src/Directory.Build.props` (`WarningsAsErrors … DSR_RES_001;DSR_RES_002`).
  - `CLAUDE.md` Commands bullet ("make … DSR_RES_001/002 … errors for all `src/` projects").
  - `src/Dsr.Architecture.Analyzers/DSR_RES_001_ReservedErrorCodeNamespaceAnalyzer.cs:20,36-37`.
  - `.github/workflows/analyzer-severity-enforcement.yml:44-53`.
  - `docs/Refactors/Reliability/ContractMatrix.md` §6.
  - `src/Dsr.Architecture.Analyzers/Dsr.Architecture.Analyzers.csproj:24-32`.
- **Observed:**
  - The only ProjectReference to `Dsr.Architecture.Analyzers` is in `tests/Dsr.Architecture.Analyzers.Tests`. No src project
    or sample references it, and no Directory.Build.props/targets injects it. `WarningsAsErrors` for an ID that no loaded
    analyzer emits does nothing.
  - Even if it were loaded, DSR_RES_001 returns early for any compilation whose assembly name starts with `Dsr.Architecture.`.
  - The analyzer-severity workflow promotes `DSR_RES_003`, which has no descriptor or analyzer in `src/` (grep: only docs mention it).
  - No packed nupkg carries an `analyzers/` folder or a dependency on `Dsr.Architecture.Analyzers` (EXECUTED unzip of all 22).
  - EXECUTED probe: a consumer that references only `Dsr.Architecture.Result` 1.0.0 and compiles `new ErrorCode("dsr.custom", "boom")`
    builds with 0 errors. The same consumer plus `Dsr.Architecture.Analyzers` 1.0.0 fails with `error DSR_RES_001`.
  - The analyzer package description still lists DSR0003 (removed per `AnalyzerReleases.Unshipped.md`) and gives
    DSR_RES_001/002 as "warning" and DSR_DOM_001 as "info". The descriptors say Error, Error and Warning.
- **Expected:** either the analyzers run on src (and the claim is true) or the claim is removed. Consumers get the analyzer
  with Result, or the docs say it is opt-in.
- **Why it matters:** governance relies on a gate that does not exist. ContractMatrix §6 marks Analyzers "VERIFIED (analyzer
  tests in CI; build gate)", and the build-gate half is false. Consumers and AI agents in other repos get no compile-time
  protection unless they know to add a separate package that no README mentions (purpose half 2).
- **How to verify:** `../dsr-deep-review-scratch/verify/R1-state/noanalyzer` and `withanalyzer`, run `dotnet build -c Release`.
- **Recommended correction:**
  - Add `<ProjectReference … OutputItemType="Analyzer" ReferenceOutputAssembly="false" />` for src through Directory.Build.props.
  - Decide whether the framework-assembly exemption in RES_001 is intended for src. If it is, document that the src gate is RES_002 only.
  - Ship the analyzer with Result (`analyzers/dotnet/cs`), or document it as a separate opt-in package.
  - Fix the description. Remove `DSR_RES_003` from the workflow or implement it.
- **Dependencies / side effects:** loading RES_002 on src may surface existing violations (there are many
  `new Error(` sites, e.g. `KafkaDeadLetterWriter.cs:82-160`, not checked for string codes). Related: none registered.

### DEBT-103: Versioning policy is hand-set and not checked; the release accepts any unpublished version, including lower ones
- **Severity:** HIGH. **Evidence:** STATIC + EXECUTED (nuget.org index, ApiDump).
- **Location:** every `src/*/*.csproj` `<Version>`; `src/Dsr.Architecture.TryCatch/…csproj` (no `<Version>`, implicit 1.0.0);
  `.github/scripts/release/preflight.py:378-397` (`classify`); CLAUDE.md §E.3 and Cardinal Rule 3.
- **Observed:**
  - `classify` marks a package NEW whenever its version is not listed on nuget.org. It never compares against `feed_latest`
    (reported only) or against the API delta.
  - Examples:
    - Mongo csproj 1.1.0 (a minor bump) over published 1.0.7, a different design with no shared API (backlog line 585-588 says it must be 2.0.0).
    - Mongo's published history skips 1.0.4, so a csproj value of 1.0.4 would be NEW and pushed below 1.0.7.
    - EDA starts at 1.0.5 and Dapper at 1.1.0, both never published.
    - Application jumps to 2.0.0 while its dependency Domain stays at 1.0.6 with a breaking change.
  - No project uses `EnablePackageValidation`, ApiCompat or PublicApiAnalyzers except Result. CLAUDE.md says "Per-package
    SemVer derived from ApiCompat diff, not author choice" and "Every change is classified by ApiCompat".
  - The custom ApiDump detects only same-version differences (CONFLICT). For the 7 CONFLICT packages, member-line removed/added
    counts (published vs repo) are:

    | Package | Removed | Added |
    |---|---|---|
    | Domain | 226 | 14 |
    | Domain.Specifications | 2 | 49 |
    | EF | 69 | 344 |
    | Provider | 12 | 12 (return types `Result<T>` → `Outcome<T>`) |
    | Persistence.Abstractions | 30 | 25 |
    | TryCatch | 2 | 2 (`[Obsolete]`) |
    | Utilities | 6 | 7 |

- **Expected:** a mechanical bump check (removed or changed members → major, added → minor, none → patch) and a monotonic
  version guard (repo version > feed latest).
- **Why it matters:** consumers resolve by version. A minor bump with a full redesign (Mongo) or a lower version silently
  breaks S1–S6 upgrades. REL-043 shows the existing harm (Domain 1.0.6 binary break).
- **How to verify:** the ApiDump commands in the Executed section. `grep -n feed_latest .github/scripts/release/*.py` shows the
  value is reported only.
- **Recommended correction:**
  - Add to preflight: fail if version ≤ feed latest, and fail if the API delta vs the latest published version requires a
    larger SemVer step than the csproj version gives.
  - Enable `EnablePackageValidation` with `PackageValidationBaselineVersion` per published package.
- **Dependencies / side effects:** WP-16 (FS-REL-16-RELEASE-2-0), ADR-REL-012 (Proposed). Related: REL-043 (not re-reported;
  this adds the API quantification and the policy gap).

### DEBT-104: Shipped package READMEs describe other packages or deleted APIs
- **Severity:** HIGH. **Evidence:** STATIC (files are packed via `PackageReadmeFile`).
- **Location:**
  - `src/Dsr.Architecture.Infrastructure.EDA/README.md:1-44` is a verbatim copy of the Provider README: title
    "DSR.Architecture.Infrastructure.Provider", REST-client features, `dotnet add package DSR.Architecture.Infrastructure.Provider`.
  - `src/Dsr.Architecture.Result/README.md:1-44` is a copy of the Domain README. It lists Entities, ValueObject, aggregates,
    domain events, `Guard`, `ErrorList`, `ResultStatus` and `PagedResult`. None is in Result: its types are `Outcome`,
    `Error`, `ErrorCode`, `ErrorCatalog`, `ErrorCategory`, `ValidationCollector`, `PageInfo`, …
  - `src/Dsr.Architecture.Domain/README.md:13-15` lists `IResult, Result, ResultStatus, Error, ErrorList, PagedResult`,
    `Guard, ValidationCollector, DomainError, ErrorSeverity, ErrorType`, `IDomainServices` and `IDomainPolcy`. ApiDump shows all
    were removed from Domain or never existed under those names (actual names: `IDomainService` and `IDomainPolicy<,>`).
  - `src/Dsr.Architecture.Application/README.md` ("Uses the Domain `Result` / `Result<T>`"; `ITimeProviderService` does not exist).
  - `src/Dsr.Architecture.EventSourcing/README.md` ("Dsr.Architecture.Domain (for `IDomainEvent`, `Result`, …)").
  - `src/Dsr.Architecture.Infrastructure.Provider/README.md` ("Utilities (project reference)": it is a nuget.org PackageReference).
- **Observed / Expected:** the README shown on nuget.org and inside the nupkg should describe that package's current surface.
- **Why it matters:** purpose half 2. An AI agent reading the Result package README will write `Result<T>`/`ResultStatus`
  code that does not compile. EDA consumers see REST-client docs. S2/S3.
- **How to verify:** `unzip -p feed/Dsr.Architecture.Infrastructure.EDA.1.0.5.nupkg README.md | head -3`.
- **Recommended correction:** rewrite the EDA, Result and Domain READMEs from the current public surface. Extend the WP-02a
  snippet mechanism to every packed README (see DEBT-105).
- **Dependencies / side effects:** none. Related: none registered.

### DEBT-105: README code snippets outside the WP-02a mechanism are unverified and several are wrong
- **Severity:** MEDIUM. **Evidence:** EXECUTED + STATIC.
- **Location:**
  - `src/Dsr.Architecture.Infrastructure.Caching/README.md:33-46` (`options.DefaultL1Expiration`/`DefaultL2Expiration`) and `:92` (`Result<Order>`).
  - `src/Dsr.Architecture.Domain.Specifications/README.md:19,66` (`ApplySplitQuery`).
  - `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/README.md:14,114-117`.
  - `tests/Dsr.Architecture.Persistence.Conformance.Tests/ReadmeSnippets/ReadmeSnippetTests.cs:17-29`.
- **Observed:**
  - EXECUTED: the Caching "full options" snippet compiled against packed Caching 1.0.0 fails with two CS1061 errors. The
    properties live under `options.MultiLayerOptions`.
  - `Result<Order>` no longer exists anywhere in src. `ApplySplitQuery()` does not exist; the API is `AsSplitQuery()`
    (`Specification.cs:224`).
  - The Dapper README says PostgreSQL and SQLite are "Fully supported" and MySQL is "Supported via `MySqlDapperDbContext`".
    That type does not exist, and every SQLite test is quarantined (REL-012, REL-015).
  - The WP-02a mechanism compiles and runs only blocks marked `<!-- dsr:registration-snippet -->`: EF 4 of 10 C# blocks,
    Mongo 1 of 6, Dapper 1 of 6, Abstractions 0 of 2 (guard only). Root README and the other 10 package READMEs are not scanned.
- **Expected:** every C# block in a packed README compiles against the package, or is explicitly marked illustrative.
- **Why it matters:** purpose half 2. The snippets are what agents copy. S4 (caching) and S1 (specifications).
- **How to verify:** `cd ../dsr-deep-review-scratch/verify/R1-state/caching-readme && dotnet build -c Release`.
- **Recommended correction:** extend `ReadmeSnippetExtractor` with a "compile-only" marker and scan every `src/*/README.md`.
  Fix the three APIs above. Align the Dapper wording with ContractMatrix (MySQL "not supported", per ADR-REL-010 Proposed).
- **Dependencies / side effects:** FS-REL-02b (caching) will rewrite the Caching README anyway. Related: ContractMatrix §1
  (MySQL NSC already noted).

### DEBT-106: Root README advertises capabilities that are absent, broken or removed, and omits 8 packages
- **Severity:** HIGH. **Evidence:** STATIC (+ ContractMatrix/DefectRegister citations).
- **Location:** `README.md:5,73-79,113-152,166-173,196-205` and the badges at `:18-30`.
- **Observed:**
  - "production-ready foundation" and "battle-tested … Outbox, Event Sourcing".
  - "Switch between … SQLite … Event Store implementations": no event store implementation exists.
  - "Explicit result handling (`Result<T>`)": removed.
  - "Domain has zero external dependencies": Domain depends on Result.
  - "`dotnet restore` / `dotnet test`" at the repo root: there is no `.sln`/project at the root, so both fail with MSB1003.
  - "10 tests" for EF: 104 `[Fact]/[Theory]` attributes today.
  - The project table and badges omit EDA, EDA.Abstractions, InMemory, Outbox.EF, Kafka, NATS, Result, Api, Observability
    and Analyzers. The Roadmap lists "Additional messaging provider integrations" as future work.
  - Badges for never-published packages (EventSourcing, Dapper, Caching) render "not found".
  - See §3 for the capability-by-capability verdicts.
- **Expected:** README claims match the ContractMatrix tiers (ADR-REL-010 Proposed: no Stable provider today).
- **Why it matters:** the README is the first and often only input of a human or AI consumer. S3/S5 adopters are told
  outbox and event sourcing are battle-tested.
- **How to verify:** `ls *.sln` (no match). Compare §3 below with ContractMatrix §1-§6.
- **Recommended correction:** replace the capability sections with a per-package tier table (the one in §2 of this report,
  or ADR-REL-010's once accepted). Remove "production-ready" and "battle-tested". Fix the commands to `src/Dsr.Architecture.sln`.
- **Dependencies / side effects:** ADR-REL-010 (Proposed) must land before 2.0. Related: ContractMatrix §A6 rule ("no
  capability stays advertised as supported without an integration test").

### DEBT-107: The "authoritative" audit docs (docs/Wiki 01-11, DeepWiki) describe a framework that no longer exists
- **Severity:** HIGH. **Evidence:** STATIC.
- **Location:** `CLAUDE.md` Commands ("Authoritative audit docs are `docs/Wiki/01-11`") and §I.1 ("Read the relevant
  `docs/Wiki/` audit chapter … before answering"); `docs/Wiki/README.md:3,31-37`; `docs/Wiki/10-Maturity.md:7-13,37-46,159,175-186`;
  `docs/DSR.Architecture-DeepWiki.md:85-123`.
- **Observed:**
  - Wiki README is dated 2026-04-11. It says "12 NuGet packages, MediatR with 7 behaviors".
  - Wiki 10 classifies "Domain — Result pattern" and "Guard validation API" as Stable (both deleted from Domain), Application
    at 1.0.6 (csproj 2.0.0, nuget 1.0.5), and EF and Caching as "Ready (with caveats)". ContractMatrix has EF every spec read
    BROKEN (REL-002/003) and 7 of 11 caching cells BROKEN.
  - Wiki 10 says "No XML doc comments on public APIs". The source has about 1,800 `/// <summary>` lines; the real gap is that
    none ship (DEBT-108).
  - No EDA, Kafka, NATS, Result, Api or Observability rows.
  - The DeepWiki lists `Infrastructure.Persistence.Provider.SqlServer/SqlLite` projects that do not exist.
- **Expected:** docs that CLAUDE.md tells agents to read first are either current or marked historical with a pointer to
  `docs/Refactors/Reliability/`.
- **Why it matters:** governance and purpose half 2. Agents working on this repo are instructed to ground answers in stale
  maturity claims, and §R.4 "claims are not evidence" is contradicted by the constitution's own pointer.
- **How to verify:** `grep -n 'Result pattern\|Guard' docs/Wiki/10-Maturity.md`, then compare with the ApiDump of Domain.
- **Recommended correction:** add a banner to `docs/Wiki/*` and the DeepWiki ("historical, 2026-04-11; current status:
  ContractMatrix.md"). Change the CLAUDE.md pointer to the Reliability docs while Recovery Mode is active.
- **Dependencies / side effects:** CLAUDE.md edits are maintainer-only. Related: none registered.

### DEBT-108: Packages ship without XML docs, 8 without README, no SourceLink or symbols, no package validation
- **Severity:** MEDIUM. **Evidence:** EXECUTED (lead's pack plus my unzip listing) + STATIC.
- **Location:** all `src/*/*.csproj` and `src/Directory.Build.props`.
- **Observed:**
  - No `GenerateDocumentationFile` anywhere, so no `lib/net10.0/*.xml` in any nupkg.
  - 8 nupkgs without README: Analyzers, Api, EDA.Abstractions, EDA.InMemory, EDA.Outbox.EntityFramework, Kafka, NATS, Observability.
  - No `PublishRepositoryUrl`/SourceLink, `IncludeSymbols`, `ContinuousIntegrationBuild` or `EnablePackageValidation`.
  - The doc comments exist in source (e.g. NATS 231 summaries, Mongo 254, Caching 288) but are lost to consumers.
- **Why it matters:** purpose half 2. IDE and agent tooling in consumer repos read XML docs and README from the package.
  The careful contract notes (e.g. Mongo `SaveChangesAsync` caveats) never reach them. S1–S6 debuggability without symbols.
- **How to verify:** `unzip -l feed/<pkg>.nupkg | grep -E 'lib/.*\.xml|README'`.
- **Recommended correction:** in `src/Directory.Build.props`, set `GenerateDocumentationFile=true` (with CS1591 handled as a
  Tier 2 signal), SourceLink and `.snupkg`. Add READMEs to the 8 packages.
- **Dependencies / side effects:** CS1591 warnings under `TreatWarningsAsErrors` would break the build unless suppressed or
  `NoWarn`'d. Related: none.

### DEBT-109: Floating dependency versions make package metadata, and the preflight verdict, depend on the pack date
- **Severity:** MEDIUM. **Evidence:** STATIC + EXECUTED (nuspec).
- **Location:**
  - `10.0.*` in EDA, EDA.Abstractions, InMemory, Outbox.EF, Kafka, NATS and Observability csprojs.
  - `Confluent.Kafka 2.5.*` (Kafka csproj:31), `NATS.Net 2.5.*` (NATS csproj:37), `FluentValidation 12.*` (EDA csproj:35).
- **Observed:** the packed Kafka nuspec declares `Microsoft.Extensions.* 10.0.15`. That is whatever was latest at pack time,
  so consumers are forced to that patch as a minimum. `preflight.compare` compares normalized nuspec dependency groups, so a
  package that was IDENTICAL yesterday can become CONFLICT after a Microsoft patch release with no source change. There are
  no lock files.
- **Expected:** exact versions (ideally Central Package Management, already listed as known debt "Directory.Packages.props missing").
- **Why it matters:** reproducible releases. S3/S6 operators cannot reason about what a given package version pulls.
- **How to verify:** `unzip -p feed/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.1.0.0.nupkg '*.nuspec' | grep dependency`.
- **Recommended correction:** pin exact versions and introduce `Directory.Packages.props`.
- **Dependencies / side effects:** CLAUDE.md §J known debt "No centralized package versioning".

### DEBT-110: Duplicate and orphan public contracts (event sourcing and domain-event dispatch)
- **Severity:** MEDIUM. **Evidence:** STATIC.
- **Location:**
  - `src/Dsr.Architecture.Persistence.Abstractions/IEventSourcedRepository.cs:11`
    (namespace `Dsr.Architecture.Persistence.Abstractions`) and
    `src/Dsr.Architecture.EventSourcing/Abstractions/Repositories/IEventSourcedRepository.cs:11` (namespace
    `Dsr.Architecture.Domain.Abstractions.Repositories`, a Domain namespace declared in another package).
  - `src/Dsr.Architecture.Domain/Events/IDomainEventDispatcher.cs:10` vs `src/Dsr.Architecture.Application/Abstractions/IDomainEventDispatcher.cs:9`.
- **Observed:**
  - There are two identical `IEventSourcedRepository<T,TId>` interfaces.
  - The EventSourcing package (4 types) is not in `Dsr.Architecture.sln`, has no implementation and no dedicated tests.
    `IEventStore` is implemented only by a test double (`tests/Dsr.Architecture.Eda.Tests/Infrastructure/InMemoryEventStore.cs`).
    It is compiled only because Eda.Tests references it.
  - The Domain `IDomainEventDispatcher` has zero uses in src, tests or samples. The Application one is used by
    `DomainEventDispatchBehavior` and DSR0007. No framework implementation exists; the sample supplies a no-op.
- **Expected:** one contract per concept, in the package that owns its namespace.
- **Why it matters:** agents pick the wrong interface (two identical names). An S5 adopter finds contracts with no
  implementation behind the README's "Event Store implementations".
- **How to verify:** the greps above.
- **Recommended correction:** as 2.0 contract changes (ADR needed, §R.2):
  - Remove the Domain `IDomainEventDispatcher`, which is dead.
  - Keep a single `IEventSourcedRepository`.
  - Move EventSourcing types out of `Dsr.Architecture.Domain.*` namespaces, or record the package as "contracts-only"
    (ADR-REL-010 Proposed). Removal of the package is not proposed (§R.3).
- **Dependencies / side effects:** public-surface change (L3). Related: ContractMatrix §6 (EventSourcing NSC).

### DEBT-111: DEPRECATIONS.md and the 2.0 release notes do not cover the actual obsolete or breaking surface
- **Severity:** MEDIUM. **Evidence:** STATIC + EXECUTED (ApiDump).
- **Location:**
  - `DEPRECATIONS.md:32-44,15-30`.
  - `[Obsolete]` at `src/Dsr.Architecture.TryCatch/TryCatchExtensions.cs:45,62`, `src/Dsr.Architecture.Utilities/WebUtilities.cs:167,180,194,207,225`,
    `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Core/MongoDbContext.cs:186,217`,
    `src/Dsr.Architecture.Domain.Specifications/AnalyticsSpecification.cs:13`, `Interfaces/IAnalyticsSpecification.cs:12`.
  - `docs/Releases/2.0/RELEASE-NOTES.md`.
- **Observed:**
  - 11 `[Obsolete]` attributes have no DEPRECATIONS entry, which Cardinal Rule 5 requires.
  - The two Mongo ones say "will be removed in a future version" with no removal version (§H forbids this).
  - The "[Tracked] Result V1 surface" entry still describes V1 types and a CS0618 NoWarn, but V1 types are deleted
    (`AnalyzerReleases.Unshipped.md`: "DSR0003 was removed with the V1 Result types") and the NoWarn was removed
    (`src/Directory.Build.props` comment).
  - Removal targets "V15" do not map to the package line (1.x → 2.0 → 3.0).
  - The 2.0 release notes have sections only for WP-02a..d. Nothing covers Domain (−226 API lines), Provider (`Result<T>` → `Outcome<T>`),
    Persistence.Abstractions, Specifications, or the TryCatch/Utilities TFM changes, although §R.1 requires each 1.x → 2.0
    break to have an accepted ADR and a release-notes entry. ADR-REL-009 (Outcome V1/V2) is still Proposed.
- **Why it matters:** the 2.0 upgrade path for published 1.x consumers (Domain 1,932 downloads, Application 1,351, …) is
  undocumented for the largest breaks. S1/S2 adopters upgrading.
- **How to verify:** `grep -c` the obsolete sites against `DEPRECATIONS.md` (0 matches for TryCatch/Utilities/ExecuteInTransactionAsync/IAnalyticsSpecification).
- **Recommended correction:** generate the release-notes API delta from ApiDump (published latest vs repo) for every
  package, and require an entry per removed member. Add the missing DEPRECATIONS entries with removal versions in the 2.x/3.x
  line. Mark the Result V1 entry as "Removed".
- **Dependencies / side effects:** WP-16. Related: REL-043, ADR-REL-009/012 (Proposed).

### DEBT-112: Package inventory on nuget.org includes an orphan with no source, and the backlog says it was never published
- **Severity:** MEDIUM. **Evidence:** EXECUTED (nuget.org search, registration and flat-container APIs).
- **Location:** nuget.org; `ARCHITECTURE_BACKLOG.md:584-586`.
- **Observed:**
  - `Dsr.Architecture.Infrastructure.Persistence` is published at versions 1.0.0 to **1.0.10**. The last one was published
    2026-02-27 for net10.0 and is **not deprecated**. It has 3,665 downloads, the highest of all IDs. It has no source in the repo.
  - Published Mongo 1.0.7 depends on it.
  - `…Persistence.SqlLite` 1.0.5 and `…Persistence.SqlServer` 1.0.4 are deprecated ("Legacy", alternate: EF). They are
    net9.0 and depend on the orphan, Utilities and Newtonsoft.
  - The backlog item asks for exactly this inventory, but it describes the orphan as "`Infrastructure.Persistence` 1.0.8; in
    the repo but never published". That is wrong: there is no source in the repo and the latest published version is 1.0.10.
- **Expected:** every published ID is either in the repo or deprecated with a pointer.
- **Why it matters:** the most-downloaded package is unmaintained and undeprecated. Consumers following it never reach the
  current design. S1.
- **How to verify:** `curl -s https://api.nuget.org/v3-flatcontainer/dsr.architecture.infrastructure.persistence/index.json`.
- **Recommended correction:** deprecate `Dsr.Architecture.Infrastructure.Persistence` on nuget.org at the 2.0 release
  ("superseded by Persistence.Abstractions + providers 2.0"), following ADR-REL-012 (c). Correct the backlog item.
- **Dependencies / side effects:** nuget.org action by the maintainer. Related: ADR-REL-012 (Proposed), backlog line 578-591.

### DEBT-113: Reliability baseline documents are stale after the ruleset and WP-01a/WP-02a
- **Severity:** MEDIUM. **Evidence:** EXECUTED (`gh api`) + STATIC.
- **Location:** `docs/Refactors/Reliability/Baseline.md` §5; `ContractMatrix.md` §6-§7 and header (`Commit 267a56b`).
- **Observed:**
  - Baseline §5 says "Required checks on main: none". `gh api …/rulesets` shows ruleset "main protection" (active, created
    2026-11-30) with 11 required checks: Build, Unit Tests, Integration Tests, Dependency Direction, Provider Leakage,
    Forbidden Patterns, Governance docs check, qgs, FF-004, FF-002, Internal Dependency Drift Check.
  - Not required: Release preflight, analyzer-severity-enforcement, outcome-*, result-surface-freeze, known-defects.
  - ContractMatrix §7 still says:
    - "Conformance: 0 tests, no CI". Today Persistence.Conformance has 107 test attributes (34 quarantined) and 148 executed cases.
    - Kafka, Outbox.EF and InMemory have "none". Today they have Conformance.Eda (outbox-table control ×2 DBs), the Kafka
      broker-level control and quarantined repros.
    - Caching has "no Redis". Today `CachingContractControlTests` does a Redis round-trip.
    - The harness is "not in CI".
  - §6 Analyzers "build gate" (DEBT-102).
  - §1-§5 operation cells and the global caveat are consistent with PR #35, the DefectRegister and the quarantine traits.
- **Why it matters:** the baseline is the input of every recovery FeatureSpec (§R.4). Stale coverage claims mis-scope WP-03+.
- **How to verify:** `gh api repos/RockerInt/DSR.Architecture/rulesets/28406048 --jq '.rules'`.
- **Recommended correction:** refresh Baseline §5 and ContractMatrix §6-§7 as part of the next WP close-out.
- **Dependencies / side effects:** none.

### DEBT-114: Hygiene
- **Severity:** LOW. **Evidence:** EXECUTED / STATIC / UNVERIFIED as marked.
- **Items:**
  - Analyzer help links are malformed: `https://github.com/RockerInt/DSR.Architecture/docs/Refactors/Application/ResultPlan.md`,
    with no `/blob/main/` (EXECUTED, seen in the DSR_RES_001 diagnostic).
  - Package descriptions:
    - Result: "Contains Result, Result of T" (it contains `Outcome`).
    - Caching: "repository implementations … for Redis".
    - Persistence.Abstractions: "Infrastructure persistence layer … including repository implementations".
    - Specifications: "diferents" (STATIC, csproj Description blocks).
  - Application and EDA depend on MediatR 14.0.0. Upstream, MediatR 13+ is commercially licensed (UNVERIFIED here; only
    `docs/Refactors/Application/ReviewReport.md:444` mentions a "paid-license"). Neither README nor the license note tells
    consumers.

---

## 2. Package inventory and maturity

### Maturity criteria (defined before assignment)
- **stable:** the contract is exercised against real infrastructure in a required CI job on this commit; no open CRITICAL or
  HIGH register entry on its primary path; docs match the surface; releasable (no CONFLICT).
- **preview:** implemented and partly verified in required CI (unit or real-infra); open defects exist, but none is CRITICAL
  on the package's default primary path. The API may still change.
- **experimental:** implemented, but its core contract has no meaningful verification in CI (no test project, or controls only).
- **broken:** a CRITICAL defect with status REPRODUCES on the default primary use path, or the package cannot be composed
  through its documented registration.
- **orphaned:** the source is not what consumers receive, nothing in the framework consumes it, or it is contracts-only with
  no implementation. Also used for a published ID with no source.

Surface = ApiDump of the packed assembly: types / member lines, public + protected (EXECUTED, an indicator only).
"CI" lists the jobs that run the package's tests. Every package except EventSourcing is built by the required
`Build (All Projects)` job. EventSourcing is not in the sln and is compiled only as a dependency of Eda.Tests.

| Package | TFM | In sln | Test projects | CI job(s) | csproj ver | nuget.org latest | Surface | Verdict | Evidence |
|---|---|---|---|---|---|---|---|---|---|
| Result | net10.0 | yes | none dedicated (Api, Observability, Application, Eda tests exercise it) | Unit Tests; result-surface-freeze (not required) | 1.0.0 | never published | 13 / 242 | preview | PublicAPI tracked; no direct Outcome/Error semantics test project |
| Domain | net10.0 | yes | none dedicated | (transitive) | 1.0.6 | 1.0.6 (**CONFLICT**, −226/+14) | 15 / 121 | preview, unreleasable at this version | REL-043; DEBT-103/104 |
| Domain.Specifications | net10.0 | yes | Caching, EF, Mongo tests | Unit, Integration | 1.0.5 | 1.0.5 (**CONFLICT**) | 17 / 173 | preview, unreleasable | EF Core dependency (known debt); README API drift (DEBT-105) |
| Persistence.Abstractions | net10.0 | yes | via provider/conformance tests | Unit, Integration | 1.0.7 | 1.0.7 (**CONFLICT**) | 8 / 28 | preview, unreleasable | REL-043 |
| Application | net10.0 | yes | Application.Tests, Eda.Tests, Persistence.Conformance (REL-037 quarantined), Greenfield | Unit, Integration, outcome-* | 2.0.0 | 1.0.5 | 38 / 180 | preview | `TransactionBehavior` cannot compose with framework persistence (REL-037 HIGH) |
| Api | net10.0 | yes | Api.Tests, Greenfield | Unit, outcome-conformance | 1.0.0 | never | 5 / 13 | preview | ContractMatrix §6 PARTIAL; no README |
| Observability | net10.0 | yes | Observability.Tests | Unit, outcome-round-trip | 1.0.0 | never | 3 / 18 | preview | ContractMatrix §6 PARTIAL; no README |
| Analyzers | netstandard2.0 | yes | Analyzers.Tests | Unit | 1.0.0 | never | n/a (analyzer) | preview | Works when referenced (EXECUTED); not applied to src or carried by any package (DEBT-102) |
| EventSourcing | net10.0 | **no** | none (Eda.Tests implements `IEventStore` as a test double) | none | 1.0.0 | never | 4 / 10 | **orphaned** (contracts only) | ContractMatrix §6 NSC; DEBT-110 |
| Infrastructure.Persistence.EntityFramework | net10.0 | yes | EF.Tests (not in sln), Persistence.Conformance, Conformance.Eda | Unit (EF step), Architecture Gates (FF-002/004 required), Integration | 1.0.5 | 1.0.5 (**CONFLICT**, −69/+344) | 54 / 438 | **broken** | REL-002/003 CRITICAL: default spec read path fails (quarantined repros); composition VERIFIED via `AddEfPersistence` |
| Infrastructure.Persistence.Mongo | net10.0 | yes | Mongo.Tests, Persistence.Conformance | Integration | 1.1.0 | 1.0.7 (different design and dependency line) | 51 / 366 | preview (CRITICAL off the read path) | REL-007, REL-017 CRITICAL; reads VERIFIED-in-harness; release notes "Mongo stays Preview" |
| Infrastructure.Persistence.Dapper | net10.0 | yes | Persistence.Conformance (composition only; all behavior repros quarantined) | Integration | 1.1.0 | never | 26 / 153 | **broken** (alpha) | REL-012/014/015 CRITICAL; release notes "Dapper is alpha" |
| Infrastructure.Caching | net10.0 | yes | Caching.Tests (mocked units + 1 Redis control) | Unit, Integration (Caching Conformance) | 1.0.0 | never | 57 / 714 | **broken** | REL-019/020/022 CRITICAL; README snippet does not compile (DEBT-105) |
| Infrastructure.EDA | net10.0 | yes | Eda.Tests, Conformance.Eda, Kafka.Tests, NATS.Tests | Unit, Integration, outcome-* | 1.0.5 | never | 7 / 39 | preview core; inbox broken | REL-029 CRITICAL (inbox), REL-036; README is the Provider README (DEBT-104) |
| Infrastructure.EDA.Abstractions | net10.0 | yes | via EDA tests | Unit, Integration | 1.0.0 | never | 39 / 429 | preview | no README |
| Infrastructure.EDA.InMemory | net10.0 | yes | Conformance.Eda (REL-030 quarantined) | Integration | 1.0.0 | never | 3 / 13 | experimental (test transport by its own description) | REL-030 |
| Infrastructure.EDA.Outbox.EntityFramework | net10.0 | yes | Conformance.Eda (outbox-table control ×2 DBs), Kafka.Tests | Integration | 1.0.0 | never | 5 / 66 | experimental | Only the table creation is verified in CI; REL-027/028 HIGH |
| Infrastructure.EDA.Providers.Kafka | net10.0 | yes | Kafka.Tests (1 broker-level control, 3 quarantined) | Integration | 1.0.0 | never | 5 / 101 | **broken** | REL-025 CRITICAL; the control does not touch framework code |
| Infrastructure.EDA.Providers.NATS | net10.0 | yes | NATS.Tests (395, real broker, direct construction), Conformance.Eda (REL-031) | Integration (`--fail-on-skipped`) | 1.0.0 | never | 11 / 131 | **broken** composition / transport preview | REL-031 CRITICAL: host cannot start via DI |
| Infrastructure.Provider | net10.0 | yes | none | Build only | 1.0.4 | 1.0.4 (**CONFLICT**) | 2 / 18 | experimental | No tests; consumes nuget.org Utilities 1.0.5 (DEBT-101); REL-047/048 via Utilities |
| TryCatch | net10.0 | yes | none | Build only | 1.0.0 (implicit) | 1.0.0 (**CONFLICT**, net9→net10) | 3 / 42 | **orphaned** | The repo source is consumed by nothing; providers use the nuget.org net9 build (DEBT-101); REL-049 |
| Utilities | net10.0 | yes | none | Build only | 1.0.5 | 1.0.5 (**CONFLICT**) | 4 / 88 | **orphaned** | Same as TryCatch; Bson 2.25 vs 3.6 split |
| *(nuget only)* Infrastructure.Persistence | net10.0 | — | — | — | — | 1.0.10, not deprecated | — | **orphaned** | DEBT-112 |
| *(nuget only)* Persistence.SqlLite / SqlServer | net9.0 | — | — | — | — | 1.0.5 / 1.0.4, deprecated | — | retired | nuget.org deprecation "Legacy" → EF |

Facts behind the table:
- All 22 src projects are packable and discovered by `release/discovery.py` (`src/*/*.csproj` with `IsPackable=true`),
  so EventSourcing would be released although CI never runs a test against it.
- Required CI test coverage per package (ruleset) comes only from `Unit Tests` and `Integration Tests (Testcontainers)`,
  plus FF-002 and FF-004 for EF/persistence code. The Release preflight is not required, and its CI form treats "blocked"
  (exit 2) as success (`ci.yml` release-preflight step; Baseline §5 already notes this).

---

## 3. Advertised vs verified

Status labels:
- **VERIFIED:** a test exercises the capability against real infrastructure and passes in a required CI job on this commit.
  The lead's run (847 passed, 0 failed, `KnownDefect!~REL-`) is the execution evidence. EF.Tests is outside the sln and was
  not in that run.
- **PARTIAL:** a subset of the contract is verified.
- **UNVERIFIED:** no executed evidence either way.
- **ABSENT:** no implementation exists.

| Claim (source) | Verdict | Evidence |
|---|---|---|
| "production-ready" / "enterprise-grade" (README.md:5; EF README:7; Caching README:5) | UNVERIFIED, and contradicted | 13 CRITICAL REPRODUCES entries in DefectRegister; ADR-REL-010: no provider qualifies as Stable |
| "battle-tested … Outbox" (README.md:169-173) | PARTIAL | Outbox table creation verified (Conformance.Eda control). Publish path VERIFIED-in-harness only. REL-027/028/029 reproduce |
| "battle-tested … Event Sourcing"; "Event Store implementations" (README.md:78,173) | ABSENT | EventSourcing is 4 interfaces; no `IEventStore` implementation in src (DEBT-110) |
| `IEventSourcedRepository` (README.md:147) | PARTIAL (contract only, declared twice) | DEBT-110 |
| "Optimistic concurrency via aggregate version tracking" (README.md:148) | PARTIAL | `AggregateRoot.Version` exists; only Mongo writes filter on `Version` (`MongoWriteRepository.cs:272`); EF/Dapper configure no concurrency token (grep); ContractMatrix §3 "Concurrency UNVERIFIED" |
| `Result<T>` explicit result handling (README.md:115; Application README) | ABSENT (renamed) | V1 deleted; the API is `Outcome<T>` (DEBT-104) |
| SQL Server / SQLite / MongoDB switchable (README.md:76-79) | PARTIAL | Composition VERIFIED for EF (SQL Server), Mongo and Dapper (SQL Server). SQLite only via Dapper; all SQLite repros quarantined (REL-012/015) |
| Dapper "SQL Server, PostgreSQL, SQLite, MySQL" (README.md:127; Dapper README:14,114-117) | PARTIAL / ABSENT (MySQL) | ContractMatrix §1; `MySqlDapperDbContext` absent |
| EF auto-compiled queries, feature-flag migration (README.md:125) | BROKEN on the default path | REL-002/003 (ContractMatrix §1); EF.Tests force the non-compiled path |
| Multi-context UoW (README.md:125) | PARTIAL | Registration VERIFIED (`EfMultiContextCompositionReproTests`); atomicity removed from the README, pending ADR-REL-007 |
| Unit of Work with transaction management (README.md:124; Abstractions README:14 "single atomic transaction") | PARTIAL | EF UNVERIFIED through the framework; Mongo BROKEN (REL-017); `ITransactionalUnitOfWork` not registered (REL-037) |
| Multi-layer L1+L2 cache (README.md:131,140) | BROKEN | REL-044 (provider selection and L1 not wired); ContractMatrix §5 |
| Distributed invalidation via Redis Pub/Sub (README.md:141; Caching README:11) | BROKEN | REL-024; no `Subscribe` call exists in the Caching package (grep) |
| Cache versioning (README.md:142) | PARTIAL | Unit-tested (mocked); cross-instance version divergence (REL-024) |
| Circuit breaker / retry / fallback (README.md:143) | BROKEN on Redis outage | REL-022/023 |
| Startup and scheduled cache warming (README.md:144) | UNVERIFIED | Only `ScheduledWarmer` is registered (`DependencyInjection.cs:141-147`); it warms on start only when `ScheduledWarmEntry` registrations exist. Unit tests are mocked; no Redis test |
| OpenTelemetry metrics and tracing for caching (README.md:145) | PARTIAL | `CacheMetrics`/`CacheTelemetry` exist; `CacheMetricsTelemetryTests` are unit-level |
| Transparent repository decorator (README.md:146) | BROKEN | REL-038/001 composition; REL-019 cross-query leak |
| Named cache profiles `ShortLived`, `Aggressive`, `Analytics` (README.md:147) | PARTIAL | They exist (`CacheProfileManager.cs:79-80`, `CacheProfile.cs:111+`); unit-level only |
| Write-through / write-behind modes (Caching README:9) | UNVERIFIED | `MultiLayerCacheCoordinator.cs:184-196`; L1 not wired (REL-044) |
| Validation pipelines (FluentValidation) (README.md:155) | PARTIAL | `ValidationBehavior` with unit tests in Application.Tests (in-process) |
| Centralized exception handling, logging, performance behaviors (README.md:154-156) | PARTIAL | `ExceptionHandlingBehavior`, `LoggingBehavior`, `MetricsBehavior`; unit tests only |
| Domain event dispatching (README.md:116) | PARTIAL | `DomainEventDispatchBehavior` exists; no framework `IDomainEventDispatcher` implementation; two interfaces (DEBT-110) |
| Kafka transport (descriptions; not in README) | BROKEN | REL-025/026 |
| NATS core and JetStream (description) | PARTIAL / BROKEN | 395 real-broker tests by direct construction; DI composition broken (REL-031) |
| Health checks | ABSENT for EDA; UNVERIFIED for caching | ContractMatrix §4 "no health check" (REL-034). The only `IHealthCheck` in src is `Caching/Observability/HealthChecks/CacheHealthCheck.cs:12`. No DI registration and no test reference it (grep) |
| Compile-time enforcement analyzers (Analyzers description; CLAUDE.md) | PARTIAL | Works when a consumer references the package; not on src, not carried (DEBT-102) |
| "Domain has zero external dependencies" (README.md:58) | PARTIAL | Domain → Result (in-house leaf package); no third-party dependencies |

ContractMatrix §1-§5 after PR #35 still matches the register and the quarantine traits. §6 (Analyzers) and §7 are stale (DEBT-113).

---

## 4. Documentation drift and snippet verification

- **Snippet mechanism (WP-02a).**
  - Files: `tests/Dsr.Architecture.Persistence.Conformance.Tests/ReadmeSnippets/*` and
    `Infrastructure/ReadmeSnippets/{ReadmeSnippetExtractor,ReadmeSnippetCompiler,ReadmeSampleSources}.cs`.
  - Marker: `<!-- dsr:registration-snippet -->`. Marked blocks are compiled with Roslyn, then executed in a real container
    with ValidateOnBuild and ValidateScopes. An unmarked block containing `services.Add*` fails the extractor.
  - Covered: EF (4 snippets), Mongo (1), Dapper (1), Abstractions (guard: 0 registration snippets). It runs in the required
    Integration job, as part of the 148 Persistence.Conformance cases.
  - Not covered: the root README, Application, Domain, Domain.Specifications, EventSourcing, Caching, EDA, Provider, Result,
    TryCatch and Utilities READMEs, and the unmarked usage blocks in EF/Mongo/Dapper (16 of 22 C# blocks).
- **Wrong APIs found in unverified READMEs:** Caching options (EXECUTED compile failure), `Result<Order>`, `ApplySplitQuery`,
  `ITimeProviderService`, `MySqlDapperDbContext`, Domain/Result type lists (DEBT-104/105).
- **XML docs:** present in source (about 1,800 summary lines across src) but not packed (DEBT-108). The Mongo
  `IUnitOfWork.SaveChangesAsync` XML doc ("Commits all changes atomically") is already recorded as incorrect in DEPRECATIONS.md.
- **Wiki/DeepWiki:** stale (DEBT-107).
- **CLAUDE.md Commands claims checked:**
  - Correct:
    - "Not in the solution: EF.Tests, Qgs.Tests, tools/*". However, `src/Dsr.Architecture.EventSourcing` is also outside
      the solution and CLAUDE.md does not say so.
    - "Application → EDA.Abstractions temporary exception": `ci.yml` `ARCH_C_EXPIRES=2027-02-28`.
  - Incorrect: "DSR_RES_001/002 … errors for all `src/` projects" (DEBT-102).

---

## 5. Packaging facts (lead EXECUTED, re-checked by unzip)

- `dotnet pack` of 22 projects: no `lib/**/*.xml` in any nupkg.
- 8 nupkgs without README: Analyzers, Api, EDA.Abstractions, EDA.InMemory, EDA.Outbox.EntityFramework, EDA.Providers.Kafka,
  EDA.Providers.NATS, Observability.
- No src project references `Dsr.Architecture.Analyzers`. The analyzers cannot run on src: there is no analyzer reference,
  and RES_001 self-exempts `Dsr.Architecture.*`. No package carries them to consumers (no `analyzers/` folder outside the
  Analyzers package, and no nuspec dependency on it).
- The packed Analyzers nupkg is correctly shaped (`analyzers/dotnet/cs/Dsr.Architecture.Analyzers.dll`, `developmentDependency=true`).

## 6. Release pipeline (publish.yml, .github/scripts/release/)

- **Trigger:** a tag push `release/*` publishes. `workflow_dispatch` is a dry run unless `dry_run=false`. A guard enforces
  tag format and ancestry to `origin/main`.
- **Package set:** every `src/*/*.csproj` whose evaluated `IsPackable` is true (22 today, including EventSourcing). No
  hand-maintained list and no solution file.
- **Steps:** each project gets restore, a CI-form build (`-c Release --no-restore -p:TreatWarningsAsErrors=true`) and
  `pack --no-build`. All-or-nothing.
- **Versions come from each csproj `<Version>`** (TryCatch has none, so 1.0.0). Nothing derives or validates them.
  `classify`:
  - NEW when the version is not on nuget.org (any value, including lower ones).
  - IDENTICAL when the public-API dump, the normalized dependency groups and the asset layout are equal.
  - CONFLICT otherwise.
- **Closure:** every internal dependency of a NEW package, at its declared lower bound, must be NEW or IDENTICAL in the run,
  or already on nuget.org (blind spot: DEBT-101).
- **Push:** `release.py push --plan` with `NUGET_API_KEY`. It refuses plans from dry runs or plans that are not releasable.
- **Current state:**
  - Last dispatch dry runs failed (blocked): `46315125157` and `46229799602`. Baseline §5 records NEW 15 / IDENTICAL 0 / CONFLICT 7.
  - Re-executing the preflight was not allowed (it builds inside the repo). My ApiDump comparison of the 7 same-version
    packages confirms all 7 are still CONFLICT at 7ae88d4 (EXECUTED).
  - §R.7 (no release with open CRITICAL entries) is not enforced mechanically (CLAUDE.md says so).

---

## 7. Facts, opinions, recommendations

**Facts** (the evidence-labelled items above). 22 src packages: 9 published IDs, of which 7 are same-version/different-content.
13 have never been published. No package meets the "stable" criteria. Five are broken on their primary path and three are
orphaned in the repo, plus one orphan that exists only on nuget.org. The analyzers do not run on src. Two shipped READMEs
belong to other packages.

**Architectural opinions:**
- The packaging graph is the weakest structural point right now. It has hand-set versions, PackageReferences to siblings,
  floating dependencies and no package validation. The release tool already detects the symptom (CONFLICT) but not the
  causes, so recovery fixes can still ship on top of stale sibling binaries.
- The docs layer works against purpose half 2:
  - The material an agent in another repo actually receives (nupkg README, XML docs) is the least accurate or missing.
  - The most accurate material (ContractMatrix, DefectRegister) is internal and unpublished.
  - The material CLAUDE.md points agents to (Wiki) is the oldest.

**Strategic recommendations** (in priority order, all compatible with §R.3, no removals):
1. Before any 2.0 tag:
   - Convert the sibling PackageReferences to ProjectReferences and drop the unused TryCatch references (DEBT-101).
   - Add the version-monotonicity and SemVer-step checks to `preflight.py`, plus `EnablePackageValidation` (DEBT-103).
   - Pin floating versions (DEBT-109).
2. Make the ContractMatrix tiers (ADR-REL-010) the single published status:
   - A tier line in every package README and description.
   - Replace the root README capability lists (DEBT-106).
   - Banner the Wiki as historical (DEBT-107).
3. Extend the WP-02a snippet compiler to every packed README. Pack XML docs and the 8 missing READMEs (DEBT-104/105/108).
4. Wire the analyzers into src through Directory.Build.props, and decide whether Result carries them to consumers (DEBT-102).
5. Generate the 2.0 release-notes API delta from ApiDump for all packages, not only WP-02a..d (DEBT-111). Deprecate the
   orphan `Dsr.Architecture.Infrastructure.Persistence` at release (DEBT-112).

---

## 8. Executed

All commands ran read-only against the repo, or under `../dsr-deep-review-scratch/verify/R1-state/`.

1. Read-only inventory: `grep` over `src/*/*.csproj` (TFM, Version, references); `grep 'Project(' src/Dsr.Architecture.sln`.
   Result: 22 projects. EventSourcing is not in the sln. TryCatch has no `<Version>`.
2. `curl https://api.nuget.org/v3-flatcontainer/<id>/index.json` for the 22 IDs. Result: the table in §2.
3. `curl 'https://azuresearch-usnc.nuget.org/query?q=Dsr.Architecture&take=50&prerelease=true'`. Result: 12 published IDs,
   including `Infrastructure.Persistence` 1.0.10 and deprecated SqlLite/SqlServer.
4. `curl …/v3/registration5-gz-semver2/<id>/index.json` for the 3 orphan IDs. Result: deprecation metadata and dependency
   groups as reported in DEBT-112.
5. Downloaded the published nupkgs of the 7 same-version packages (flat-container) and compared their nuspecs with the
   local-feed nupkgs. Result: every dependency group differs.
6. `dotnet run ApiDump.cs -- <dll>` (a copy of `.github/scripts/release/ApiDump.cs` in `verify/R1-state/apidump`) on the
   published and repo assemblies of the 7 packages. Result: removed/added line counts in DEBT-103.
7. The same ApiDump on all 21 packed lib assemblies. Result: the surface column in §2.
8. `python3` read of `src/{Provider,Mongo,EF}/obj/project.assets.json` (existing restore output; no restore run). Result:
   TryCatch 1.0.0, Utilities 1.0.5, Newtonsoft 13.0.3 and MongoDB.Bson 2.25.0/3.9.0 as in DEBT-101.
9. `verify/R1-state/noanalyzer`: `dotnet build -c Release` with Result 1.0.0 only, compiling `new ErrorCode("dsr.custom","boom")`.
   Result: **0 errors**.
10. `verify/R1-state/withanalyzer`: the same plus Analyzers 1.0.0. Result: **error DSR_RES_001**.
11. `verify/R1-state/caching-readme`: `dotnet build -c Release` of the verbatim Caching README options snippet against
    Caching 1.0.0. Result: **2 × CS1061** (`DefaultL1Expiration`, `DefaultL2Expiration`).
12. `unzip -l`/`unzip -p` over the 22 local-feed nupkgs. Result: no `analyzers/` folder outside Analyzers, no dependency on
    Analyzers, no `lib/**/*.xml`, 8 without README.
13. `gh api repos/RockerInt/DSR.Architecture/branches/main/protection`. Result: 404, branch not protected.
14. `gh api …/rulesets` and `…/rulesets/28406048`. Result: ruleset "main protection" with 11 required checks.
15. `gh run list --workflow publish.yml -L 3`. Result: the last two dispatches failed. `gh run list --workflow ci.yml -b main -L 2`:
    both succeeded (PR #35 and #36 merges).

`docker ps` at the end of the run. I started no containers.
```
CONTAINER ID   IMAGE                        COMMAND       CREATED          STATUS         PORTS                                           NAMES
771ba2dbd471   testcontainers/ryuk:0.12.0   "/bin/ryuk"   10 seconds ago   Up 9 seconds   0.0.0.0:55300->8080/tcp, [::]:55300->8080/tcp   testcontainers-ryuk-448ceeea-7369-42a6-9210-706daf0a7ca4
```
This Ryuk container belongs to another concurrent Testcontainers run (created about 10 s before the check). It is not mine.
