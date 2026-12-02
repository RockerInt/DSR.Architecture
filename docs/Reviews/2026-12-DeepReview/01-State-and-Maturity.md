# 01 — Current State and Maturity (R1)

Commit `7ae88d4` (== `origin/main`) · 2026-12-02. Full area report with every finding block and command:
[annex/area-reports/R1-state.md](annex/area-reports/R1-state.md).

## 0. Baseline executed by the lead (EXECUTED, this commit)

| Check | Command | Result |
|---|---|---|
| CI-form build | `dotnet restore src/Dsr.Architecture.sln` then `dotnet build … -c Release --no-restore -p:TreatWarningsAsErrors=true` | 0 errors, 281 warnings (CA1848/CA1873 are excluded from WarningsAsErrors by `src/Directory.Build.props`) |
| Solution tests (quarantine excluded) | `dotnet test src/Dsr.Architecture.sln -c Release --no-build --filter "KnownDefect!~REL-"` | **847 passed, 0 failed**: Application 25, Api 19, Observability 9, Eda 52, Greenfield 3, Analyzers 5, Caching 110, Mongo 78, NATS 395, Kafka 1, Persistence.Conformance 148, Conformance.Eda 2 |
| EF tests (outside the sln) | `dotnet test tests/…EntityFramework.Tests -c Release --no-build --filter "KnownDefect!~REL-"` | **108 passed, 0 failed** |
| Quarantined repros | `--filter "KnownDefect~REL-"` over Persistence.Conformance, Conformance.Eda, Caching, Kafka | **80 of 80 fail**: every quarantined defect still reproduces, none passes unexpectedly (Persistence.Conformance 62, Conformance.Eda 9, Caching 6, Kafka 3) |
| Packaging | `dotnet pack` of all 22 `src/*/*.csproj` | No package contains an XML documentation file (`GenerateDocumentationFile` is set nowhere). 8 packages contain no README |
| Containers | `docker ps` after every run | empty (except Ryuk reapers, which exit on their own) |

**Reading:** CI is green and 80 known defects reproduce at the same time. This confirms Phase A's main finding on today's
commit: green CI shows the checks pass, not that the contract holds (§R.4).

## 1. Maturity verdicts

The criteria were defined before any package was assessed:
- **stable:** the contract is exercised against real infrastructure in a required CI job on this commit; no open CRITICAL or
  HIGH register entry on its primary path; docs match the surface; releasable (no CONFLICT).
- **preview:** implemented and partly verified in required CI (unit or real-infra); open defects exist, but none is CRITICAL
  on the package's default primary path. The API may still change.
- **experimental:** implemented, but its core contract has no meaningful verification in CI (no test project, or controls only).
- **broken:** a CRITICAL defect with status REPRODUCES on the default primary use path, or the package cannot be composed
  through its documented registration.
- **orphaned:** the source is not what consumers receive, nothing in the framework consumes it, or it is contracts-only with
  no implementation. Also used for a published ID with no source.

### Inventory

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

**Summary:**
- **No package qualifies as stable.**
- **Broken** on their default primary path: EF, Dapper, Caching, Kafka, NATS composition.
- **Orphaned:** EventSourcing, TryCatch, Utilities, plus the nuget.org-only `Infrastructure.Persistence` 1.0.10.
- **Never published:** 13 of the 22 packages.
- **Same version as nuget.org but different content:** 7 of the 9 published packages. API drift measured with ApiDump (EXECUTED):
  - Domain −226/+14
  - EF −69/+344
  - Persistence.Abstractions −30/+25
  - Domain.Specifications −2/+49
  - Provider −12/+12
  - Utilities −6/+7
  - TryCatch −2/+2

  The register (REL-043) names this problem for some packages; Provider, Utilities and TryCatch extend it (CAND-219).

## 2. Advertised vs verified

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

## 3. Documentation drift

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

## 4. R1 findings index

Each finding block in the annex carries the full evidence format. "Cross-check" names the independent evidence: a second agent or a second area that reached the same fact.

| ID | Sev | Label | Finding | Cross-check |
|---|---|---|---|---|
| DEBT-101 | HIGH | EXECUTED | EF/Mongo/Dapper consume nuget.org TryCatch 1.0.0 (net9, Newtonsoft); Provider consumes nuget.org Utilities 1.0.5. The repo sources are consumed by nothing, and the release closure check cannot see the split | R3 DEBT-302 (independent); XCHK-B B8 |
| DEBT-102 | HIGH | EXECUTED | DSR analyzers never run on `src/` and never reach consumers; the `WarningsAsErrors DSR_RES_001/002` claim in CLAUDE.md is a no-op | R2 CAND-210, R6 AIX-604 (independent) |
| DEBT-103 | HIGH | STATIC | Versions are hand-set and unchecked. The preflight accepts any unpublished version, even a lower one. No ApiCompat/package validation (Cardinal Rule 3, §E.3) | — (STATIC, file:line in annex) |
| DEBT-104 | HIGH | STATIC | Shipped READMEs describe other packages (EDA = Provider, Result = Domain) or deleted APIs | R6 AIX-603; E1–E3 (independent) |
| DEBT-105 | MEDIUM | EXECUTED | README snippets outside the WP-02a mechanism are unverified and several fail to compile | R6 AIX-606 |
| DEBT-106 | HIGH | STATIC | Root README: "production-ready", "battle-tested Outbox/Event Sourcing", "Event Store implementations", `Result<T>`, broken restore/test commands, 8 packages omitted | WP-17 owns it |
| DEBT-107 | HIGH | STATIC | `docs/Wiki/01-11`, which CLAUDE.md §I calls authoritative, and the DeepWiki describe deleted APIs as "Stable"/"Ready" | — |
| DEBT-108 | MEDIUM | EXECUTED | No XML docs, 8 packages without README, no SourceLink/symbols, no package validation | lead's pack run |
| DEBT-109 | MEDIUM | EXECUTED | Floating dependency versions (`10.0.*`, `2.5.*`, `12.*`) make the nuspec lower bounds depend on the pack date. This causes the consumer NU1605 | R3 DEBT-312, R4 GAP-407, XCHK-B B14 |
| DEBT-110 | MEDIUM | STATIC | Duplicate/orphan contracts: `IEventSourcedRepository` ×2, `IDomainEventDispatcher` ×2; EventSourcing outside the sln | R3 DEBT-309 |
| DEBT-111 | MEDIUM | STATIC | DEPRECATIONS.md and the 2.0 release notes miss 11 `[Obsolete]` attributes and most breaking changes; removal target "V15" matches no version | R3 DEBT-308 |
| DEBT-112 | MEDIUM | EXECUTED | `Dsr.Architecture.Infrastructure.Persistence` 1.0.10 is live on nuget.org (3,665 downloads), has no source and is not deprecated; the backlog says it was never published | — |
| DEBT-113 | MEDIUM | EXECUTED | Reliability Baseline §5 and ContractMatrix §6–§7 are stale: 11 required checks are active, and conformance projects now have tests | — |
| DEBT-114 | LOW | STATIC | Malformed analyzer help links, stale descriptions, MediatR license not disclosed | R3 DEBT-306 |
