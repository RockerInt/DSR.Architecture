# Macro Plan

## 1. Feature Decomposition
- Fix the seven vulnerability advisories on five transitive packages
  - SQLite native bundle (SQLitePCLRaw.lib.e_sqlite3, GHSA-2m69-gcr7-jv3q, high)
    - Comes from the Dapper provider's Microsoft.Data.Sqlite dependency
    - Test projects that depend on the Dapper provider inherit the fix
  - Cryptography Pkcs (System.Security.Cryptography.Pkcs, GHSA-846f-f764-76mx high, GHSA-2fmv-rv2c-59x7 moderate)
    - Comes from the Dapper provider's Microsoft.Data.SqlClient dependency
    - Also comes, separately, from the EntityFramework test project's EF Core SqlServer dependency (test-only, nothing consumers see)
  - Mongo compression libraries (SharpCompress GHSA-6c8g-7p36-r338 moderate, Snappier GHSA-pggp-6c3x-2xmx high)
    - Come from the Mongo provider's MongoDB.Driver 3.6.0 dependency
    - MongoDB.Driver and MongoDB.Bson move together and stay in 3.x
    - Test projects that depend on the Mongo provider inherit the fix
  - SSH.NET (GHSA-mggc-4xg6-vcxf high, GHSA-q939-rpr3-3284 high)
    - Test-only. Comes from Testcontainers in the NATS, Mongo and EntityFramework test projects
    - All Testcontainers packages within one test project stay on one version
- Fix the analyzer version drift
  - The Result package's BannedApiAnalyzers reference names a version that NuGet resolves as written (4.14.0). This matches what resolves today and matches PublicApiAnalyzers, so the rule set that runs does not change
- Disclose consumer-visible dependency changes
  - For each src package whose published NuGet dependencies change: the package, the old and new dependency, and the advisory it fixes
  - If MongoDB.Driver is raised to 3.9.0 or later: the CSHARP-5629 note, and that MongoEntity/IMongoEntity are unaffected because they use [BsonId]
- Update governance records
  - Update the constitution's Commands line that lists the FS-QGS-A warnings so it says what is now resolved
  - Add a backlog entry only if something is left over
- Phasing (conceptual only)
  - Phase A: provider packages consumers see (Dapper, Mongo) and the Result analyzer
  - Phase B: test-only dependencies (Testcontainers / SSH.NET, the EntityFramework test project's Pkcs path)
  - Phase C: confirm inheritance clears the Conformance test project; touch it only if it does not

## 2. Modules Involved
- Dsr.Architecture.Infrastructure.Persistence.Dapper — direct parent of the vulnerable SQLite bundle and Pkcs packages. Its published dependency floors change.
- Dsr.Architecture.Infrastructure.Persistence.Mongo — direct parent of the vulnerable SharpCompress and Snappier packages through MongoDB.Driver/MongoDB.Bson. Its published dependency floors change, and the driver's minor-release behavior notes apply.
- Dsr.Architecture.Result — holds the BannedApiAnalyzers reference that drifts (NU1603). Since the analyzer is development-only, its rule set and its published dependencies stay as they are.
- Dsr.Architecture.Utilities — explicitly not changed. It keeps MongoDB.Bson 3.6.0 ("Utilities -> MongoDB.Bson" known debt). It is listed here only because of the version-floor divergence described in §4.1.
- Test projects outside src (NATS provider tests, Mongo provider tests, EntityFramework provider tests, and Conformance tests only if needed) — test-only Testcontainers / SSH.NET and EF SqlServer / Pkcs dependency paths. Nothing here is visible to consumers.

## 3. Data Flow
This change has no runtime data flow. The relevant flow is NuGet dependency resolution:

A consumer installs a framework provider package. That package's published dependency list names a direct parent at a minimum version (for example Microsoft.Data.Sqlite, Microsoft.Data.SqlClient, MongoDB.Driver). NuGet then resolves the parent's own transitive dependencies (SQLitePCLRaw, Pkcs, SharpCompress, Snappier). The vulnerable versions get in at that transitive step.

There are two ways to cut the flow:
- Raise the parent's floor, so its transitive dependencies resolve to patched versions.
- Have the provider package name the patched transitive package directly at an exact version, so NuGet's "nearest wins" rule picks it.

Either way, the provider's published dependency list changes. That change is the only thing consumers see.

Inside the repository, test projects pick up provider dependencies through their project references. So the Dapper and Mongo fixes reach the Conformance and Mongo test projects without further edits.

The test-only paths (Testcontainers to SSH.NET, EF SqlServer to SqlClient to Pkcs) end at the test project boundary and never reach a published package.

The Result analyzer reference is a build-time-only path. It affects which analyzer assembly is loaded during the strict build, not the published package.

## 4. Risks
### 4.1 Architecture Risks
- MongoDB.Driver 3.7.0 to 3.9.0 changes transaction-retry and retryable read/write internals. This is close to the known "Mongo SaveChangesAsync semantic mismatch" debt. A behavior shift could show up as Conformance or Mongo suite differences rather than build errors.
- CSHARP-5629 (driver 3.9.0): a consumer entity that maps a member named Id through [BsonElement] to a name other than _id is no longer treated as the document id. Framework types are unaffected, but raising the floor makes this change reach consumers through the framework's dependency.
- Pinning SharpCompress directly while keeping driver 3.6.0 means a 0.30 to 0.48 jump in a 0.x library the driver was not built against. That risks a runtime binary mismatch in compression paths, which is worse than the driver's own vendor-tested upgrade.
- Microsoft.Data.SqlClient 6.0.x to 6.1.x is a minor-line move with its own behavior notes (6.1.0). A direct exact Pkcs pin avoids that, but it adds a new published dependency to the Dapper provider that will need upkeep later. There is no central package management to help.
- EntityFramework test project: raising EF Core SqlServer to 10.0.13+ in the test project while the EF provider in src stays on an earlier EF Core 10.0.x patch gives a mixed EF Core patch graph in that test project. A test-only Pkcs pin avoids that.
- Testcontainers 4.4 to 4.14: from 4.7.0, all Testcontainers modules must be on the same version (they are not binary compatible across versions), and 4.9.0 pins Docker Engine API 1.44. Local or CI Docker daemons older than that API version would break container startup.
- Utilities stays on MongoDB.Bson 3.6.0 while the Mongo provider may move to 3.9.0+. Consumers who install both resolve the higher version. This is not a restore conflict, but it is a visible floor divergence.

### 4.2 Testing Risks
- The Mongo, NATS and EntityFramework suites need Docker. Docker API or container-startup problems after the Testcontainers bump could be mistaken for provider regressions, or could quietly turn into skips. The spec requires 0 skipped.
- The EntityFramework and Conformance test projects are outside the solution, so a solution-level build or test run does not prove they are fixed. They need their own vulnerability, build and test evidence.
- The Mongo driver's retry-internals changes may only show up as rare transaction-path failures. One green run is weak evidence for retry semantics.
- Inheritance may not clear the Conformance test project (for example, if it references a vulnerable parent directly). If not, the scope grows to a project the spec only conditionally allows.

### 4.3 Governance Risks
- C.3 (public surface is a wire protocol): I agree with the Architect's AT_RISK. No C# surface or declared Result API files change. But the published dependency lists of the Dapper and Mongo providers change, and a MongoDB.Driver floor of 3.9.0+ brings CSHARP-5629 to consumers. These must be disclosed as consumer-visible dependency changes. How they affect the per-package version bump (E.3) has to be decided explicitly, not inferred from the zero ApiCompat diff alone.
- C.1 (dependencies flow inward): PASS, as the Architect found. The risk is only accidental drift: a ProjectReference added or removed while editing a project file would trip the CI dependency-direction job.
- C.2 (provider concepts stay in provider projects): PASS. The risk is a fix placed in the wrong project. A direct Pkcs, SQLitePCLRaw, SharpCompress or Snappier reference must only ever go in the Dapper or Mongo provider projects or in test projects, never in an abstraction package. Utilities must not be touched (known debt, do not extend).
- C.4 (cross-provider parity): PASS. No abstraction member changes. Parity evidence for the Mongo driver bump comes from the Conformance suite passing.
- C.5 (deprecations are pipelines): PASS. Nothing is deprecated or removed.
- Known debt "No centralized package versioning": repeating per-project fixes is allowed, and must not be turned into a partial central-management mechanism (out of scope).
- Constitution text change: the Commands line naming the FS-QGS-A warnings is governance documentation. The update must report exactly what is resolved and keep the out-of-scope test-project warnings (Test.Sdk NU1603, Analyzers.Tests NU1701) listed as still open.

## 5. Strategic Options
- Option A: raise each direct parent within its current major (Microsoft.Data.Sqlite 10.0.x, Microsoft.Data.SqlClient 6.x, MongoDB.Driver/Bson 3.9.x, EF Core SqlServer 10.0.x in the EF test project, Testcontainers 4.14.x) — trade-offs: no new published dependencies, and every transitive set is vendor-tested together (best correctness). Removal bias also favors not adding direct references. On the downside, it brings the parents' minor-line behavior changes (Mongo retry internals, CSHARP-5629, SqlClient 6.1 notes, Testcontainers Docker API pin), and the EF test project may end up with mixed EF Core patches.
- Option B: add exact-version direct references to each patched transitive package, keeping every parent as it is — trade-offs: the parents' behavior stays the same and CSHARP-5629 does not reach consumers. On the downside, it adds new published dependencies on internal implementation packages that will need upkeep without central management. It also risks a binary mismatch (notably SharpCompress 0.30 to 0.48 under driver 3.6.0) and goes against removal bias.
- Option C: mix the two, choosing per path. Raise the parent where the vendor's own upgrade is the safer path, and pin the transitive package where the parent bump brings behavior changes that the advisory fix does not need — trade-offs: it matches each advisory to its lowest-risk fix and keeps test-only fixes out of the published graph. On the downside, it is less uniform and needs a reason recorded for each path.

## 6. Recommended Path
- Primary: Option C, mixing per path, weighed by the §D priority order (correctness, then compatibility).
  - Mongo provider: raise MongoDB.Driver and MongoDB.Bson together to 3.9.x. Driver-validated compression libraries matter more for correctness than avoiding CSHARP-5629, and pinning SharpCompress across 18 minors of a 0.x library under the old driver is the riskier choice. Disclose CSHARP-5629.
  - Dapper provider: raise Microsoft.Data.Sqlite within 10.0.x, a vendor patch line that brings the fixed SQLitePCLRaw. Fix Pkcs by raising Microsoft.Data.SqlClient within 6.x. If that minor-line move fails validation, use an exact Pkcs patch-line pin instead.
  - Test projects: raise Testcontainers to 4.14.x across all modules in each test project. Fix the EntityFramework test project's Pkcs path with whichever option keeps that project's EF Core patch graph consistent with the EF provider.
  - Result: set BannedApiAnalyzers to exact 4.14.0.
  - Conformance test project: touch it only if inheritance does not clear it.
  - Record every consumer-visible dependency change in the Safety Summary and the PR description.
- Fallback: if the Mongo 3.9.x bump fails the Conformance or Mongo suites (retry-internals regressions), or the Testcontainers 4.14 bump fails because of the Docker API pin, fall back on that path only.
  - Mongo: keep the driver on the highest 3.x that passes, and add exact-version direct references to patched Snappier and SharpCompress in the Mongo provider. Pin SharpCompress only after the compression paths are shown to work.
  - Tests: keep the current Testcontainers line and add an exact direct SSH.NET 2026.0.0 reference in the affected test projects, which Testcontainers' notes say works.
  - If neither route clears an advisory within the current majors, stop and escalate rather than cross a major version (out of scope).

## Architecture

### 1. Domain Impact
- AggregateRoot<TId> / domain entities: no impact. No Domain or Domain.Specifications project is touched, and no .cs file changes.
- IMongoEntity / MongoEntity<TId> (Persistence.Mongo provider types): no semantic impact if MongoDB.Driver/MongoDB.Bson are raised to 3.9.0+. Both declare the id with [BsonId], so the CSHARP-5629 rule about Id plus [BsonElement] does not apply. Consumer entities that map Id through [BsonElement] to a name other than _id could change behavior, and this is a consumer-visible dependency risk.
- OutboxMessage (Persistence.Mongo): no impact. It uses [BsonElement] only on non-Id members.
- Result package (Dsr.Architecture.Result): no domain impact. The analyzer reference becomes exact (BannedApiAnalyzers 3.11.0 written, 4.14.0 resolved, 4.14.0 written after the fix), so the banned-API rule set that runs stays the same.

### 2. Layer Boundaries
- Layers touched: Result (leaf), Infrastructure (Persistence.Dapper, Persistence.Mongo), test projects (EDA.Providers.NATS.Tests, Persistence.EntityFramework.Tests, Persistence.Mongo.Tests, and Persistence.Conformance.Tests only if inheritance does not clear it)
- Direction of flow: Unchanged. Only PackageReference versions change, or exact-version direct references to patched transitive packages are added. No ProjectReference is added or removed, so the order Infrastructure -> Application -> Persistence.Abstractions -> Domain.Specifications -> Domain and the leaf rules for Result stay as they are.

### 3. Leakage Risks
- Dapper: a direct reference to System.Security.Cryptography.Pkcs or SQLitePCLRaw.* would stay inside the Persistence.Dapper provider project. Acceptable, but it becomes a published NuGet dependency of that package.
- Mongo: the MongoDB.Driver/MongoDB.Bson types and any direct SharpCompress/Snappier reference stay inside the Persistence.Mongo provider project. Not a leak.
- Utilities: it references MongoDB.Bson 3.6.0 and is outside the affected set. Raising Mongo to 3.9.0 without Utilities causes no restore conflict (Persistence.Mongo does not reference Utilities), but a consumer that installs both gets two MongoDB.Bson floors. Changing the Bson reference in Utilities would go into known-debt territory and is not required.

### 4. Cardinal Rule Review
- C.1: PASS — No ProjectReference changes. The CI dependency-direction job's inputs are unchanged.
- C.2: PASS — Every changed or added package stays in its provider project (Dapper, Mongo) or in test projects. No provider type enters an abstraction package.
- C.3: AT_RISK — No C# public surface or PublicAPI.*.txt changes, but the published nuspec dependencies of Persistence.Dapper and Persistence.Mongo change (raised floors or new direct dependencies), and MongoDB.Driver 3.9.0 carries CSHARP-5629. Both must be disclosed as consumer-visible dependency changes.
- C.4: PASS — No persistence abstraction gains or loses a member. The provider bumps only patch vulnerabilities and do not change provider behavior contracts. Mongo 3.7/3.8 transaction-retry internals must still pass the Conformance suite.
- C.5: PASS — No [Obsolete], no removal, no deprecation pipeline involved.

### 5. Known-Debt Interaction
- Y — "Dapper provider at alpha quality (parity gap)": Persistence.Dapper's dependency floors change. The parity gap is unchanged and not extended.
- Y — "MongoDB `SaveChangesAsync` semantic mismatch (pending major bump)": the driver stays in 3.x (minor bump only), so the mismatch is neither resolved nor extended. The retry-internals changes in 3.7/3.8 are near that area.
- Y — "No centralized package versioning (`Directory.Packages.props` missing)": the fix is repeated per csproj and central package management stays out of scope. Not extended.
- Y — "Utilities -> MongoDB.Bson": Utilities keeps MongoDB.Bson 3.6.0 while Persistence.Mongo may move to 3.9.0+. Not extended, and it should not be touched in this change.
