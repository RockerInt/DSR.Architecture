# Reliability Recovery — Baseline (Phase A)

Every claim carries a label: **EXECUTED** (run on the commit below), **STATIC** (code or doc reading
only) or **UNVERIFIED**. CI results are labeled **CI evidence**. Per CLAUDE.md §R.4, CI evidence
proves that checks pass, not that contracts hold.

## 1. Commit and environment (EXECUTED)

| Item | Value |
|---|---|
| Commit | `267a56b3b8dea004f2be60d9662723701312d854` (main == origin/main, 2026-11-29T17:30:55-05:00) |
| Phase A branch | `recovery/phase-a` (local only) |
| FS-PREFLIGHT-TFM | merged (PR #12, `4bb9d72`) |
| Pipeline state | `ctx.py status`: feat-de80d043cdcf (FS-PREFLIGHT-TFM), stage `done`, G1–G5 PASS. `ctx.py validate`: OK. No active run |
| Open PRs | #1–#4 from `devin/*` branches (2026-04-16/20). They are not pipeline PRs. See README §Conflicts |
| OS | macOS 26.4.1 (25E253), arm64 |
| .NET SDK | 10.0.103 (host 10.0.3) |
| Docker | Docker Desktop 28.3.2, aarch64, 10 CPUs, 8 GB |
| Infrastructure images (harness) | `mcr.microsoft.com/mssql/server:2022-CU14-ubuntu-22.04`, `postgres:16.4-alpine`, `mongo:7.0.14` (replica set), `redis:7.4.1-alpine`, `confluentinc/cp-kafka:7.6.1`, `nats:2.10.22 -js`, `testcontainers/ryuk:0.9.0` |
| Drivers (as resolved) | Microsoft.Data.SqlClient 6.1.8, Npgsql **9.0.0** (the Dapper pin; Dapper harness), Npgsql.EntityFrameworkCore.PostgreSQL 10.0.0 (EDA harness), MongoDB.Driver 3.9.0, Confluent.Kafka 2.5.*, NATS.Net 2.5.*, Microsoft.Data.Sqlite 10.0.13, StackExchange.Redis via Microsoft.Extensions.Caching.StackExchangeRedis 10.0.3 |
| Containers left behind | none (`docker ps` shows no harness containers after every run) |

## 2. Build (EXECUTED)

```
dotnet restore src/Dsr.Architecture.sln                                    # exit 0
dotnet build src/Dsr.Architecture.sln -c Release --no-restore -p:TreatWarningsAsErrors=true   # exit 0, 0 errors, 280 warnings
```

- Restore warnings: `NU1603` Microsoft.NET.Test.Sdk 17.15.0 resolved to 18.0.0 (Api.Tests, Observability.Tests,
  Samples.Greenfield.Tests). `NU1701` Microsoft.Composition / CodeAnalysis.Workspaces 1.0.1 (Analyzers.Tests).
  Both are known and documented in CLAUDE.md.
- The 280 warnings are mainly `CA1848`/`CA1873`. They are `WarningsNotAsErrors` (`src/Directory.Build.props:34`, SIMPLIFICATION-002).

## 3. Tests: every project, run by path (EXECUTED)

Command: `dotnet test <project> -c Release --logger trx`, one project at a time, with Docker available.

| Project | In .sln | Total | Passed | Failed | Skipped | Notes |
|---|---|---|---|---|---|---|
| Dsr.Architecture.Analyzers.Tests | yes | 5 | 5 | 0 | 0 | |
| Dsr.Architecture.Api.Tests | yes | 19 | 19 | 0 | 0 | |
| Dsr.Architecture.Application.Tests | yes | 25 | 25 | 0 | 0 | |
| Dsr.Architecture.Eda.Tests | yes | 52 | 52 | 0 | 0 | No host, no broker, no Testcontainers (STATIC) |
| Dsr.Architecture.Infrastructure.Caching.Tests | yes | 109 | 109 | 0 | 0 | No Redis. `ICacheService` is mocked (STATIC) |
| Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests | yes | 395 | 395 | 0 | 0 | Real NATS, but `NatsConnectionManager` is built directly. No `IHost` (STATIC) |
| Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests | **no** | 108 | 108 | 0 | 0 | SQL Server container. Repositories built directly with `FakeComplexityAnalyzer` (STATIC) |
| Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests | yes | 78 | 78 | 0 | 0 | Mongo replica set. Repositories built directly (STATIC) |
| Dsr.Architecture.Observability.Tests | yes | 9 | 9 | 0 | 0 | |
| **Dsr.Architecture.Persistence.Conformance.Tests** | **no** | **0** | 0 | 0 | 0 | **Discovers 0 tests: the project contains only its `.csproj`** (`git ls-files`) |
| Dsr.Architecture.Samples.Greenfield.Tests | yes | 3 | 3 | 0 | 0 | WebApplicationFactory, no persistence provider |
| Dsr.Qgs.Tests | **no** | 38 | 38 | 0 | 0 | |
| **Total** | | **841** | **841** | 0 | 0 | |

Subsets (EXECUTED):

- Fitness functions: `EF.Tests --filter "Category=FitnessFunction"`: **32/32 passed**.
- Conformance trait: `Persistence.Conformance.Tests --filter "Category=Conformance"`: **no test matches**.
  `Eda.Tests --filter "Category=Conformance"`: 16/16 passed. Api.Tests also has Conformance-tagged tests (STATIC).
- `[Skip]`: **none active** in `tests/` or `src/` (grep). The only `Skip =` hits are a remedy string in
  `TestingGovernanceFitnessTests.cs:84` and a variable in `SpecFuzzerTests.cs:265`.
- `KnownDefect` trait: used nowhere in tests, CI or `ctx.py` before Phase A (grep).
- Packages with **no test project**: Dapper, EDA.Providers.Kafka, EDA.InMemory, EDA.Outbox.EntityFramework, EventSourcing (STATIC).

Seed findings resolved since the pre-PR #5 audit (EXECUTED):

- The EF test project compiles and runs (108 tests).
- The NATS test project compiles (395 tests).
- The 3 failing fitness functions now pass (32/32), partly under the FS-ARCH-C dated exceptions in §6.

## 4. Reproduction harness (EXECUTED)

`../dsr-reliability-harness/` lives outside the repository and references repository projects by path. Results are
in DefectRegister.md. Final consolidated run: `../dsr-reliability-harness/results/final/*.trx`.

| Project | Scope | Infrastructure |
|---|---|---|
| Harness.Persistence | composition (EF/Mongo/Dapper), EF, Dapper (SQL Server, PostgreSQL on Npgsql 9.0.0, SQLite), Mongo | SQL Server, PostgreSQL, Mongo RS, SQLite file |
| Harness.Caching | `AddCachingInfrastructure` + `AddCachedReadRepository` over real Redis | Redis |
| Harness.Eda | `IEventBus` → EF outbox → dispatcher → Kafka / NATS / InMemory → consumer host. Inbox. EF PostgreSQL translation | PostgreSQL, SQL Server, Kafka, NATS |
| Harness.Published | the latest **nuget.org** packages in a clean, nuget.org-only package cache | SQL Server |

Convention: each test asserts the contract. **Failing = REPRODUCES; passing = FIXED / control.**

The harness deviates from consumer composition in documented ways:

1. Repository registrations are closed generics. Consumer registration is impossible because of REL-001.
2. EF builds with `ValidateOnBuild=false`, because of REL-010.
3. `IEventContextAccessor` is supplied by the harness, because the framework ships none (REL-036).
4. The caching inner source is an in-process counting repository. The system under test is the decorator plus Redis.

## 5. CI status (CI evidence, not contract evidence)

| Run | Commit | Result |
|---|---|---|
| CI `46318204916` | 267a56b | success (8 jobs) |
| QGS `46318204917` | 267a56b | **failure**: "Refresh baseline on green main" refused, proposed score 35.16 < prior 36.45. QGS has failed on every main push in the visible history (3670306 … 267a56b) |
| Publish to NuGet (dry run) `46315125157` | 4bb9d72 | **failure**, preflight blocked: NEW 15 / IDENTICAL 0 / CONFLICT 7 |
| Architecture Gates `46221720083` | b8f9318 | success. Later pushes did not trigger it (path filters) |

- **Required checks on main: none.** `gh api …/branches/main/protection` returns 404 "Branch not protected"; rulesets `[]`.
- The `Release preflight (dry run)` CI job treats preflight exit 2 (blocked) as a pass (`ci.yml:421-431`, STATIC).
- Preflight CONFLICT packages (same version as nuget.org, different content): Domain 1.0.6, Domain.Specifications 1.0.5,
  Persistence.Abstractions 1.0.7, TryCatch 1.0.0, Persistence.EntityFramework 1.0.5, Utilities 1.0.5, Infrastructure.Provider 1.0.4.

## 6. Dated exceptions and suppressions (STATIC)

| Exception | Expires | Tracking | Location |
|---|---|---|---|
| QGS `NO_TEST_PROJECT` Kafka | 2027-02-28T05:00Z | FS-QGS-B | `.qgs/suppressions.json:4-13` |
| QGS `NO_TEST_PROJECT` Dapper | 2027-02-28T05:00Z | FS-QGS-B | `.qgs/suppressions.json:14-23` |
| Application → EDA.Abstractions ProjectReference | 2027-02-28 (`ARCH_C_EXPIRES`) | FS-ARCH-C-01 | `.github/workflows/ci.yml:251-266`; CLAUDE.md |
| FF-002 reflection: `EfErrorTranslator` `GetProperty("Number")` | 2027-02-28 | FS-ARCH-C-02 | `architecture-gates.yml:181-190`; `ArchitectureExceptions.cs:12-29` |
| FF-002: `MigrationValidationStrategy` (GetMethod/MakeGenericMethod/Invoke/Task.Result) | 2027-02-28 | FS-ARCH-C-03 | `architecture-gates.yml:182,188` |
| CA2016 `[SuppressMessage]` `ShadowExecutionChannel.ExecuteAsync` | 2027-02-28 | FS-ARCH-C-04 | `ShadowExecutionChannel.cs:92` |

Undated:

- FF-002 permanent excludes (`architecture-gates.yml:173-179`).
- FF-004 allowlist, which is empty.
- DEBT-001 Domain.Specifications→EF Core and DEBT-002 Utilities→MongoDB.Bson, both INFO only.
- Newtonsoft exemption for TryCatch/Utilities.
- `CS0618` NoWarn in Dapper/EF/Mongo/Result (IAnalyticsSpecification until V15).
- TESTING-GOVERNANCE-001: `TestingGovernanceFitnessTests.cs:23` `ReportOnly = true`, so FF-T09/FF-T10 enforce nothing.

## 7. Release state (EXECUTED: nuget.org API, Publish run log)

| Package | Repo version | Latest on nuget.org |
|---|---|---|
| Application | 2.0.0 | 1.0.5 |
| Domain | 1.0.6 | 1.0.6 |
| Domain.Specifications | 1.0.5 | 1.0.5 |
| Persistence.Abstractions | 1.0.7 | 1.0.7 |
| Infrastructure.Persistence.EntityFramework | 1.0.5 | 1.0.5 |
| Infrastructure.Persistence.Mongo | 1.1.0 | 1.0.7 (built on `Dsr.Architecture.Infrastructure.Persistence` 1.0.8, a package that no longer exists in the repo) |
| Infrastructure.Provider | 1.0.4 | 1.0.4 |
| TryCatch | 1.0.0 | 1.0.0 |
| Utilities | 1.0.5 | 1.0.5 |
| Analyzers, Api, EventSourcing, Caching, EDA, EDA.Abstractions, EDA.InMemory, EDA.Outbox.EntityFramework, Kafka, NATS, Dapper, Observability, **Result** | — | **never published** |

- No 2.0 version plan exists (grep). ADR-REL-012 proposes one.
- `~/.nuget/packages` on the maintainer machine holds a **locally packed** `Persistence.EntityFramework 1.0.5` whose nuspec
  depends on `Dsr.Architecture.Result 1.0.0`, a package absent from nuget.org. The nuget.org 1.0.5 does not depend on it. This is
  the same version with different content, which is the preflight CONFLICT class reproduced on a developer cache (EXECUTED; REL-043).
