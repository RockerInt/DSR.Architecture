# 03 — Technical Debt, Architecture, Performance and Operability (R3, R5)

Commit `7ae88d4`. Full area report with every finding block, file:line and command:
[annex/area-reports/R3-arch.md](annex/area-reports/R3-arch.md). R4-range and R1-state contributed overlapping findings, which are
cross-referenced below.

## 1. Assessment

**FACTS**
- Every `ProjectReference` flows inward or into the leaf packages, except the quarantined Application → EDA.Abstractions.
  Cardinal Rule 1 holds **for the edges the CI job looks at**.
- That job is weak (EXECUTED, cross-checked):
  - It greps `<ProjectReference` in 6 of 22 csproj files and never reads `PackageReference`.
  - With three forbidden edges injected into a copy of `src/**/*.csproj`, it still prints "ALL CHECKS PASSED", including a
    reversed `ProjectReference` (Persistence.Abstractions → EF) (DEBT-301, XCHK-B B8).
- The Known Architectural Debt list in CLAUDE.md §J is accurate but incomplete. **Missing:**
  - providers → nuget.org TryCatch (Newtonsoft, §F.3);
  - Provider → nuget.org Utilities;
  - two outbox designs;
  - the MediatR license;
  - the Application → EDA.Abstractions exception.
- "EF Core in Domain.Specifications" is **wider** than stated: through Specifications, EF Core reaches every provider and every
  transport (DEBT-311).

**OPINIONS**
- The layering is sound. The debt is in the **edges nobody checks** (NuGet-based internal references, floating versions,
  analyzers not wired) and in **duplicate public type families**:
  - `IUnitOfWork` ×4
  - `IDomainEventDispatcher` ×2
  - `IEventSourcedRepository` ×2
  - two outbox stacks
  - four resilience implementations

  These matter more for AI consumers than for humans, because an agent picks whichever name it finds first.
- The mandatory `AggregateRoot<TId>` is a real adoption blocker. Concretely, it forces:
  - a public `ValidationCollector Validator` that EF maps as an entity (AIX-601) and Mongo persists (`"validator": {}`);
  - public mutable `Enable`/`CreateDate`/`ModifyDate`;
  - on Mongo, a second `Version` that hides the first (CAND-308).

  The provider type constraints require the concrete class in 103 places, while the abstractions already accept `IAggregateRoot<TId>`.

## 2. Findings index (R3 + R5)

| ID | Sev | Label | Finding | Cross-check / related |
|---|---|---|---|---|
| DEBT-301 | HIGH (governance; XCHK-B rated MEDIUM because it has no runtime effect) | EXECUTED | CI `dependency-direction` ignores `PackageReference` edges and 16 of 22 projects; injected forbidden edges pass | XCHK-B B8 CONFIRMED (wider) |
| DEBT-302 | HIGH | EXECUTED | EF/Mongo/Dapper reference nuget.org TryCatch 1.0.0 (net9 + Newtonsoft 13.0.3, unused in code); Provider → nuget.org Utilities 1.0.5. Source edits never reach them | = R1 DEBT-101; XCHK-B B8 |
| DEBT-303 | HIGH | EXECUTED | `[Obsolete]` analytics replacements are EF-only; Mongo/Dapper reject them | = CAND-305; XCHK-B B11 |
| DEBT-304 | MEDIUM | EXECUTED | Mongo aggregate hierarchy: two `Version`s, persisted `Validator`, duplicate audit fields | = CAND-308; XCHK-B B9 |
| DEBT-305 | HIGH | EXECUTED | Provider `Client` never returns a failed Outcome | merged into CAND-201 |
| DEBT-306 | HIGH (strategic) | STATIC (package files) | MediatR 14.0.0 is RPL-1.5 or commercial with `requireLicenseAcceptance`; mandatory transitive dependency of Application, EDA, Kafka, NATS; READMEs say MIT only | XCHK-B B13 (files only, no legal conclusion); = R4 GAP-408 |
| DEBT-307 | MEDIUM | EXECUTED | No XML docs, 8 packages without README, analyzers don't flow to consumers | = R1 DEBT-108, AIX-604/609 |
| DEBT-308 | MEDIUM | STATIC | `[Obsolete]` hygiene breaks Cardinal Rule 5: 4 obsolete groups without a DEPRECATIONS.md entry; "V15" matches no version; Mongo attribute without a removal version; DEPRECATIONS.md tracks deleted Result V1 | = R1 DEBT-111 |
| DEBT-309 | MEDIUM | STATIC | Duplicate public types and parallel designs (above) | = R1 DEBT-110, AIX-614 |
| DEBT-310 | MEDIUM | EXECUTED | Pipeline order: Validation/Authorization outside exception handling and observability; validates before authorizing | = CAND-109 |
| DEBT-311 | MEDIUM | EXECUTED | Transitive weight: EF Core reaches every provider and transport; Kafka/NATS pull MediatR + FluentValidation + Application through EDA | = R4 GAP-409 |
| DEBT-312 | MEDIUM | EXECUTED | 22 floating versions in 7 projects (BUILD-DEPS-001 lists 5); packed drift (DI 10.0.15 vs 10.0.3, FluentValidation 12.2.0 vs 12.1.1, Bson 3.6 vs 3.9) | = CAND-307 |
| DEBT-313 | MEDIUM | STATIC | Only one `IHealthCheck` (`CacheHealthCheck`), registered by nothing; inconsistent ActivitySource/Meter names; static Meters, not `IMeterFactory`; no OTel registration helper; caching options not validated at start | extends REL-034 |
| DEBT-314 | HIGH | EXECUTED | Mongo outbox claims without a lease | = CAND-304; XCHK-B B10 |
| DEBT-315 | LOW | STATIC | 30 `DateTime.UtcNow` sites in framework code while EDA uses `TimeProvider` | TESTING-DETERMINISM-001 |
| DEBT-316 | LOW | STATIC | AOT/trim: Application claims `IsTrimmable` while assembly-scanning (IL2070 suppressed); the FF-002 reflection scanner covers EF only | — |
| DEBT-317 | LOW | STATIC | Per-call `Expression.Compile` (`Specification.IsSatisfiedBy`, Dapper projection, Mongo HAVING); **no BenchmarkDotNet project exists** although governance requires benchmark evidence | SIMPLIFICATION-002 |
| DEBT-318 | LOW | STATIC | Surface hygiene: `ConectAsync` typo, §F.8 names (`Utilities`, `WebUtilities`), public Mongo translators, boolean parameters, namespace ≠ package | — |
| DEBT-319 | LOW | STATIC | `KafkaConsumerHost.Dispose` blocks sync-over-async with no timeout | REL-034 |
| DEBT-320 | LOW | STATIC | `FS-ARCH-C.json` is stale against WorkPackages (C-02 moved to WP-05; free-text `public_surface_delta`, conflict C6) | FS-ARCH-C |

From other areas, same chapter scope:
- R4 GAP-409: the EDA → Application edge exists only for never-registered code.
- R4 GAP-414: no modular-monolith primitives beyond the one-owner rule.
- R4 GAP-416: Mongo registers an unkeyed Polly `IAsyncPolicy` with `TryAddSingleton`.

These are in [04](04-Architectural-Range.md).

## 3. Actual dependency graph

### ProjectReference edges

| From | To |
| --- | --- |
| Api | Result |
| Application | Domain |
| Application | Persistence.Abstractions |
| Application | **Infrastructure.EDA.Abstractions** (FS-ARCH-C-01) |
| Application | Result |
| Application | Observability |
| Domain | Result |
| Domain.Specifications | Domain |
| Persistence.Abstractions | Domain.Specifications |
| EventSourcing | Domain |
| Observability | Result |
| Infrastructure.Caching | Persistence.Abstractions |
| Infrastructure.Caching | Domain |
| Infrastructure.Caching | Domain.Specifications |
| Infrastructure.EDA.Abstractions | Domain |
| Infrastructure.EDA.Abstractions | Result |
| Infrastructure.EDA | EDA.Abstractions |
| Infrastructure.EDA | **Application** |
| Infrastructure.EDA | Domain |
| EDA.InMemory | EDA.Abstractions |
| EDA.Outbox.EntityFramework | EDA.Abstractions |
| EDA.Providers.Kafka | EDA.Abstractions |
| EDA.Providers.Kafka | Infrastructure.EDA |
| EDA.Providers.NATS | EDA.Abstractions |
| EDA.Providers.NATS | Infrastructure.EDA |
| Persistence.EntityFramework | Persistence.Abstractions |
| Persistence.EntityFramework | Result |
| Persistence.EntityFramework | Domain.Specifications |
| Persistence.Mongo | Persistence.Abstractions |
| Persistence.Mongo | Result |
| Persistence.Dapper | Persistence.Abstractions |
| Persistence.Dapper | Result |
| Infrastructure.Provider | Domain |

Analyzers, Result, TryCatch and Utilities have no ProjectReferences.

### PackageReference edges to Dsr packages (invisible to CI)

| From | To | Resolved package (nuget.org) |
| --- | --- | --- |
| Persistence.EntityFramework | Dsr.Architecture.TryCatch 1.0.0 | net9.0, Newtonsoft.Json 13.0.3 |
| Persistence.Mongo | Dsr.Architecture.TryCatch 1.0.0 | net9.0, Newtonsoft.Json 13.0.3 |
| Persistence.Dapper | Dsr.Architecture.TryCatch 1.0.0 | net9.0, Newtonsoft.Json 13.0.3 |
| Infrastructure.Provider | Dsr.Architecture.Utilities 1.0.5 | net9.0, MongoDB.Bson 2.25.0, Newtonsoft.Json 13.0.3 |

### Governance-relevant third-party edges

| From | To | Note |
| --- | --- | --- |
| Domain.Specifications | Microsoft.EntityFrameworkCore 10.0.3 | Cardinal Rule 2, Known Debt |
| Utilities | MongoDB.Bson 3.6.0 | Known Debt |
| Application | MediatR 14.0.0 | RPL-1.5 or commercial |
| Infrastructure.EDA | MediatR 14.0.0 | RPL-1.5 or commercial |
| Application | FluentValidation 12.1.1 | |
| Infrastructure.EDA | FluentValidation 12.* | resolves 12.2.0 |
| Persistence.Mongo | Polly 8.5.0 | |
| Infrastructure.Caching | StackExchangeRedis | |
| Persistence.Dapper | SqlClient, Npgsql, Sqlite | all three mandatory |

### Cardinal Rule 1 check against the declared chain `Infrastructure -> Application -> Persistence.Abstractions -> Domain.Specifications -> Domain`
- Every ProjectReference flows inward or into the leaf packages (Result, Observability), except Application ->
  Infrastructure.EDA.Abstractions (quarantined C-01; see IMP-303).
- Infrastructure -> Infrastructure edges (Kafka/NATS -> EDA; Caching -> abstractions) are allowed by direction.
- Infrastructure.EDA -> Application is allowed by direction, but it couples every transport to MediatR (DEBT-311).
- The NuGet edges are inward by direction but reverse the source-of-truth relationship (DEBT-302).


## 4. Known Architectural Debt list (CLAUDE.md §J): accuracy

- Each item checked:
  - Domain.Specifications -> EF Core: still true. **Wider** than stated: it reaches all providers and transports (DEBT-311).
  - Utilities -> MongoDB.Bson: true. The published 1.0.5 also carries Newtonsoft and is what Provider uses (DEBT-302).
  - Mongo `SaveChangesAsync`: open (REL-017).
  - Three analytics APIs: true. It omits that the "modern" two are EF-only (DEBT-303).
  - `IReadRepository` at 8 methods: accurate (`IReadRepository.cs`: `ListAsync`, `ListAsync<TProjected>`,
    `ListDynamicAsync`, `GetAsync`, `GetByIdAsync`, `GetScalarAsync`, `AnyAsync`, `CountAsync`). The ISP split has not started.
  - Mandatory `AggregateRoot<TId>`: true. Concretely, a consumer aggregate must derive from `AggregateRoot<TId>`, which drags
    in `Entity` (`object? Id` plus `TId? Id` hiding, public mutable `Enable`/`CreateDate`/`ModifyDate`) and a public
    `ValidationCollector Validator`. On Mongo it must derive from `MongoEntity`, with a second `Version`, `CreatedAt` and
    `ModifiedAt`. TId is effectively ObjectId-only on Mongo (REL-018).
  - Dapper alpha: true.
  - No `Directory.Packages.props`: true.
- **Missing from the list:**
  - Application -> EDA.Abstractions (recorded only in the CI comment and FS-ARCH-C).
  - Providers -> published TryCatch and Utilities via NuGet with Newtonsoft (§F.3).
  - Two outbox designs (DEBT-309).
  - MediatR license (DEBT-306).


## 5. Package decomposition

Classification is opinion with stated reasons. Under §R.3, no removal is proposed during recovery; deprecation candidates go to the backlog only.

| Package | Class | Reasons |
|---|---|---|
| Result | Foundational | Leaf with no references; the Outcome contract that every layer uses. Keep. |
| Domain | Foundational | Aggregate, entity and event base. Keep. The contract needs IMP-304. |
| Domain.Specifications | Foundational, needs a split of execution out | The spec model belongs inward. The EF-bound `ExecuteAsync` belongs in providers (IMP-305). |
| Persistence.Abstractions | Foundational | Repository/UoW contracts plus `RepositoryRegistration`. Merging with Domain.Specifications is not recommended: the specs are useful without persistence (in-memory `IsSatisfiedBy`). |
| Application | Optional (CQRS pipeline) | Optional for consumers who do not want MediatR. License (DEBT-306). |
| Observability | Optional leaf | One meter class plus a DI extension that Application auto-registers. Keep as a leaf; too small to justify its own package long term, but merging into Result would add DI to the leaf (a regression), so keep. |
| Api | Independent extension | ASP.NET edge mapping; correctly isolated (Result only). Keep. |
| Analyzers | Independent extension, should ride with Result | It does not flow today (DEBT-307). Bundle into Result (IMP-307). |
| EventSourcing | Independent extension, interface-only | 4 interfaces, no implementation, a duplicate `IEventSourcedRepository`, wrong namespace. S5 is not served beyond contracts. Keep as "contracts-only" (ADR-REL-010 tier) or fold into Persistence.Abstractions; candidate for merge. |
| Infrastructure.EDA.Abstractions | Foundational for messaging (misnamed) | Depends only on Domain and Result. Reclassify or rename (IMP-303). |
| Infrastructure.EDA | Optional core | Contains the MediatR bridge. Split candidate (`EDA.MediatR`), so transports do not need Application. |
| EDA.InMemory / Kafka / NATS / Outbox.EntityFramework | Independent extensions | Correct shape. Kafka and NATS should depend on EDA.Abstractions plus an EDA core without MediatR. |
| Persistence.EntityFramework | Independent extension (provider) | Large public surface (54 public types); internalize the compiled-query machinery. |
| Persistence.Mongo | Independent extension (provider) | Contains a second outbox and duplicated types (DEBT-309). The outbox should move to an EDA store (`EDA.Outbox.Mongo`). |
| Persistence.Dapper | Independent extension (provider), alpha | Split dialect dependencies, or make them consumer-supplied. |
| Infrastructure.Caching | Optional extension | Mixes generic caching with repository decoration; bound to Redis. Possible split: `Caching` (generic, L1/L2) and `Caching.Repository`. |
| Utilities | Deprecate candidate (post-2.0) | §F.8 name, Bson dependency, reflection clone/convert, sync-over-async; only Provider uses it. Under §R.3, backlog proposal only. |
| TryCatch | Deprecate candidate (post-2.0) | Unused by the framework; its published 1.0.0 drags Newtonsoft into providers; `this object` extensions. Backlog proposal only. |
| Infrastructure.Provider | Deprecate or redesign candidate | Outcome contract broken (DEBT-305); overlaps with `IHttpClientFactory` and typed clients. Backlog proposal. |

## 6. Public API coherence (R3 §3 of the brief)

| Aspect | State | Evidence |
|---|---|---|
| Naming | Mostly consistent; `ConectAsync`/`Conect*` typos ship as public API; §F.8 names (`Utilities`, `WebUtilities`) | DEBT-318 |
| Discoverability | Namespaces do not match packages (EventSourcing declares `Dsr.Architecture.Domain.*`); registration entry points spread across 3 styles for transports and 3 for the outbox | AIX-609/614 |
| Overloads / boolean parameters | Boolean parameters in public methods (§F.7) remain in Utilities/Provider and some provider options methods | DEBT-318 |
| Extension-method sprawl | `IServiceCollection` extensions: improving with the WP-02a builders; Caching still has 3 `AddCachingInfrastructure` overloads plus `AddCachedReadRepository` | AIX-609; WP-02b |
| Nullable annotations | Enabled everywhere; `Outcome<T>.Value` is `T?` without `[MemberNotNullWhen(true, nameof(IsSuccess))]`, so every consumer access warns CS8604 (E1) | E1 REPORT §3 |
| `[Obsolete]` hygiene | Fails Cardinal Rule 5 (DEBT-308); EF `[Obsolete(error:true)]` stubs from WP-02a are the good pattern (exact migration text) but point to release notes that do not ship (AIX-616) | DEBT-308 |
| Coexisting APIs | Outcome V1/V2: **unified in code** (no `V2` names in `src/`; ADR-REL-009 is correct), but the sample and docs still teach V2. Analytics: three APIs; the "modern" two are EF-only. Registration: EF unified (WP-02a); Caching/Application/EDA pending WP-02b/c/d | AIX-612, CAND-305 |
| `IReadRepository` | 8 methods, ISP split not started (F.4 closed surface) | R3 §3 |

## 7. .NET evolution

| Topic | State | Recommendation |
|---|---|---|
| .NET 10 | All runtime packages target `net10.0`; Analyzers `netstandard2.0` (correct). The published TryCatch/Utilities are `net9.0` (DEBT-302) | Switch to `ProjectReference`s (IMP-302) |
| AOT / trimming | Not a goal today; reflection and `Expression.Compile` are pervasive; `IsTrimmable` on Application is inaccurate | Remove the inaccurate `IsTrimmable` claim, or test it with the trim analyzer; no AOT work before 2.0 |
| Source generators vs reflection | Assembly scanning (MediatR, FluentValidation), reflection over the hidden `Id` (R8 root cause) | Only as part of the MediatR ADR (IMP-310 option c) |
| `TimeProvider` | Adopted in EDA; 30 `DateTime.UtcNow` sites elsewhere | IMP-312, inside WP-14 |
| `IAsyncEnumerable` | Not used for streaming reads or event streams | No action before 2.0; consider for EventSourcing contracts when they are fixed (CAND-207) |
| Keyed services | Not used; would fix GAP-416 (Mongo Polly policy collision) and the per-context registrations | Use inside WP-02b/02d where a collision exists |
| Central package management | Absent (known debt); causes consumer NU1605 (CAND-307) | IMP-306 before 2.0 |

## 8. Performance, resilience and operability (R5)

All STATIC unless stated. No BenchmarkDotNet project exists, so **no hot-path claim in either direction is evidence-based**.
That is itself the main finding (DEBT-317, IMP-313).

| Area | Observation | Evidence | Related |
|---|---|---|---|
| Repository reads (EF) | The default path is broken (REL-002); the compiled-query key generator is called per query and hashes the expression tree; keys collide (CAND-209) | STATIC + EXECUTED keys | FS-REL-03 |
| Spec translation | `Specification.IsSatisfiedBy` compiles the criteria on every call; Dapper projection and Mongo HAVING compile per call | STATIC | DEBT-317 |
| Pipeline behaviors | 8 behaviors per request, all resolved even when "disabled" (CAND-105); `IdempotencyBehavior` retry loop wraps `CompleteAsync` (CAND-116) | EXECUTED | WP-02c |
| Serialization | STJ in the core; the Provider path silently mis-binds (CAND-201); Outcome round-trip broken (CAND-101); aggregates not serializable (object cycle via `Validator.Against`, REL-022) | EXECUTED | WP-12, WP-15 |
| Sync-over-async | `KafkaConsumerHost.Dispose` (DEBT-319); Dapper/EF analytics/validation (REL-040); Utilities | STATIC | WP-14 |
| Retries | Kafka unbounded (REL-033); outbox dead-letters after ~8 s (REL-028); Mongo Polly policy unkeyed (GAP-416) | — | WP-09/10/14 |
| Circuit breakers | Cache breaker shared across operations (REL-022); EF breaker inert (REL-045) | — | WP-12/14 |
| Startup / config validation | WP-02a builders validate connection strings at start; most other options are not `ValidateOnStart`; Kafka validation message is opaque (E2) | EXECUTED (E2) | FEAT-704 |
| Health checks | One `IHealthCheck`, never registered | STATIC | FEAT-703, WP-14 |
| OpenTelemetry | Sources and meters exist; inconsistent names; correlation id as a metric tag (CAND-110); no registration helper; no log-trace correlation helper | EXECUTED (CAND-110) | FEAT-703 |
| Graceful shutdown | NATS/Kafka loops: unobserved tasks, no health signal (REL-034); Kafka loop dies silently and the error surfaces only at `StopAsync` (E2) | EXECUTED (E2) | WP-10/13/14 |
| Multi-instance | EF outbox double-publish on PostgreSQL (REL-027); Mongo outbox no lease (CAND-304); in-process idempotency store only (GAP-410) | EXECUTED | WP-09/11, FEAT-702 |

## 9. Improvement proposals (IMP-301 … IMP-314)

All of these are strategic recommendations. Mapping to the plan is in [08](08-Roadmap.md).

- **IMP-301 (dependency gate):**
  - Replace the grep job with a script that parses every `src/**/*.csproj` (`ProjectReference` plus `PackageReference` whose
    Include starts with `Dsr.`) and checks it against an explicit allowed-edges matrix for all 22 packages, with a dated
    exceptions list.
  - Add a self-test that injects a forbidden edge (as in `verify/R3-arch/cijob`) and expects failure.
  - Same treatment for the Provider Leakage job (third-party `PackageReference`s such as EF Core in abstraction packages).
- **IMP-302 (internal edges):**
  - Remove the unused TryCatch `PackageReference` from EF, Mongo and Dapper. This drops Newtonsoft. Removing a nuspec dependency
    is a dependency-surface change, so it needs a 2.0 release-notes line.
  - Turn Provider -> Utilities into a `ProjectReference`.
  - Policy: Dsr-to-Dsr edges are always `ProjectReference`.
- **IMP-303 (resolve C-01 without moving types):**
  - EDA.Abstractions depends only on Domain, Result and DI.Abstractions, the same shape as Persistence.Abstractions. Its
    "Infrastructure." prefix is what makes the edge a violation.
  - Recommended: an ADR that classifies it as an abstraction-layer package and renames it before its first publish (it was never
    published, so no consumer breaks), for example `Dsr.Architecture.Messaging.Abstractions`. Then add it to the Cardinal Rule 1
    chain beside Persistence.Abstractions.
  - Fallback: move `IIntegrationEvent` into Application.Messaging, which needs `[TypeForwardedTo]` only if EDA.Abstractions has
    shipped.
- **IMP-304 (aggregate contract, recovery ADR under §R.6):**
  - (a) Providers constrain on `IAggregateRoot<TId>` as the abstractions already do. Today 103 constraints in providers require
    the concrete `AggregateRoot<TId>`.
  - (b) A single `Version`: delete Mongo's `new Version`, and have the repository read and increment the base one.
  - (c) Move audit properties out of `IEntity` (the TODO at `IEntity.cs:3`), with non-public setters.
  - (d) Ship `modelBuilder.ApplyDsrAggregateConventions()` (EF) and a Mongo class map that unmaps `Validator`/`DomainEvents`
    for every key type.
- **IMP-305 (analytics parity, removes EF from Domain.Specifications):**
  - Make the typed aggregation specs pure data (`AggregationDefinition` already exists) and move `ExecuteAsync` to provider
    evaluators.
  - Implement Mongo (`$group`) and Dapper (SQL aggregate) translation, then deprecate `IAnalyticsSpecification` with a real
    removal version.
  - This closes CORRECTNESS-003 and part of DEBT-311.
- **IMP-306:** `Directory.Packages.props` (Central Package Management) with exact versions, plus `RestorePackagesWithLockFile`
  in CI.
- **IMP-307:**
  - Set `<GenerateDocumentationFile>true</GenerateDocumentationFile>`, `IncludeSymbols`/`snupkg` and SourceLink in
    `src/Directory.Build.props`.
  - Add a README for every packed package.
  - Bundle the analyzer DLL into the Result package (`analyzers/dotnet/cs`), so DSR_RES rules travel with the type they protect.
- **IMP-308:**
  - One public `DsrTelemetry` constants class with every ActivitySource and Meter name, using a consistent
    `Dsr.Architecture.<Package>` scheme.
  - `IMeterFactory` for meters.
  - OTel units in the `unit:` argument, not in instrument names.
- **IMP-309:** health checks registered by each builder:
  - persistence connectivity
  - Kafka/NATS connection and consumer-loop liveness (closes REL-034's health part)
  - outbox oldest-pending age
  - registration of the existing `CacheHealthCheck`
- **IMP-310:** a MediatR ADR. Options: (a) keep 14.x and document the license prominently; (b) pin MediatR 12.x (Apache-2.0,
  security-fix horizon to check); (c) an internal dispatcher. The framework uses `IRequest`, `IPipelineBehavior`, `Send` and
  `RegisterServicesFromAssemblies` (UNVERIFIED that nothing else is used), which also opens a source-generated, AOT-friendly path.
  Recommended: (c) for 2.0 if the ADR confirms that narrow use; otherwise (a) as the minimum.
- **IMP-311:** pipeline order ExceptionHandling, Logging, Metrics, Authorization, Validation, Idempotency, Transaction,
  DomainEventDispatch, with a composition test that pins it.
- **IMP-312:** inject `TimeProvider` into all infrastructure services. Domain keeps explicit timestamp parameters (already
  supported in `Entity`'s constructor).
- **IMP-313:** a `benchmarks/` BenchmarkDotNet project (not packed) covering: spec fingerprinting and compiled-query lookup, the
  Mongo filter build, Dapper SQL generation, the 8-behavior pipeline overhead, and Outcome allocation. It is the prerequisite for
  SIMPLIFICATION-002 and any hot-path work.
- **IMP-314 (backlog-only under §R.3; packaging proposals):**
  - Split the MediatR bridge out of `Infrastructure.EDA` into `Infrastructure.EDA.MediatR`, so the transports stop depending on
    Application.
  - Split Dapper dialect dependencies.
  - Post-2.0 deprecation pipeline for Utilities, TryCatch and Provider (see table §4).
  - Delete the duplicate `IEventSourcedRepository`, and fold the Mongo outbox into the EDA outbox contract (one design).

