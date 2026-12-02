# R6-aix — AI-friendliness for consumers (Dsr.Architecture @ 7ae88d4)

Reviewer scope: an AI coding agent in another repository that installs the 22 packages from the feed and builds S1–S6.
The consumer's whole world is `consumer/_material/` (repository README, 14 package READMEs as shipped, one sample) plus
the DLLs (no XML docs are shipped). Verification projects: `verify/R6-aix/probes` (runtime) and `verify/R6-aix/snippets`
(README snippets compiled against the packed packages). No `dotnet` command was run inside the repository.

## Findings

### AIX-601 — EF + `AggregateRoot<TId>` needs undocumented model configuration; first database use fails with a misleading EF error
- **Severity:** HIGH. **Evidence:** EXECUTED (probe P7 / P7m) + STATIC.
- **Location:** `src/Dsr.Architecture.Domain/Aggregates/AggregateRoot.cs:34` (public `ValidationCollector Validator`), `:25` (`DomainEvents`); every test context carries the workaround: `tests/Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Contexts.cs:15,22`, `ReadmeSnippets/ReadmeSampleSources.cs:86`, `tests/...EntityFramework.Tests/Infrastructure/TestDbContext.cs:28,39`.
- **Observed:** a plain `DbContext` with `DbSet<Order>` where `Order : AggregateRoot<Guid>` (exactly what the EF README implies) fails on `EnsureCreated()`/first query: `InvalidOperationException: No suitable constructor was found for the type 'Error'… Cannot bind 'Code', 'Cause'…`. EF discovers `Validator` → `ValidationCollector` → `Error` as entity types. Adding `modelBuilder.Ignore<ValidationCollector>()` and `b.Ignore(e => e.DomainEvents)` (the test-harness secret) makes S1 work (P7m: add, save, `GetByIdAsync` succeed on SQLite).
- **Expected:** the EF package either applies the aggregate-root conventions itself (e.g. a `modelBuilder.ApplyDsrAggregateConventions()` or a model customizer registered by `AddEfPersistence`) or the README states the two `Ignore` calls. No consumer material mentions `OnModelCreating`, `Ignore` or `ValidationCollector` in this role (grep over `_material`: 0 hits).
- **Why it matters:** S1/S2 are blocked on the very first run; the error names `Error`, a framework type the agent never mapped, so the agent will chase its own model. R.6 already lists `Validator` on `AggregateRoot` as "under review" for the cache boundary (REL-022); the persistence-mapping consequence is not registered.
- **How to verify:** `verify/R6-aix/probes` P7 (unmapped) vs P7m (mapped).
- **Correction:** short term, document the two `Ignore` calls in the EF README as a marked, compiled snippet; better, ship an EF convention helper and use it in the conformance contexts so tests and consumers share one path. Medium term, ADR under R.6 to stop exposing `Validator` as a public property.
- **Related:** REL-022 (same root, different symptom), R.6. New symptom.

### AIX-602 — The documented result type (`Result` / `Result<T>`) does not exist; the real type is `Outcome` in namespace `Dsr.Architecture.Result`
- **Severity:** HIGH. **Evidence:** EXECUTED (snippets `ef_s1_usage`, `abstractions_handler`, `mongo_usage`: CS0246 `Result` / `Result<>`) + STATIC.
- **Location:** consumer READMEs: Persistence.Abstractions `README.md:13,60-73,108`; EF `README.md:16,79,101,121,170,191,209,271`; Mongo `README.md:16,101,108,162`; Domain `README.md:13`; Result `README.md:13`; EventSourcing README; Application `README.md:16`; repository `README.md` ("Explicit result handling (`Result<T>`)"); `Dsr.Architecture.Result.csproj` `<Description>` ("Contains Result, Result of T"); `docs/Application-Layer-Patterns.md:21,41-42,237` (linked from the Application README). Source: `src/Dsr.Architecture.Result/Outcome.cs:13`, `Outcome.NonGeneric.cs:9`; no type named `Result` exists in `src/`.
- **Observed:** every consumer-facing description of the primary return type of every repository and handler names a type that does not exist. Inside files in a `Dsr.Architecture.*` namespace, `Result` resolves to the namespace, giving a second, more confusing error.
- **Why it matters:** this is the single most repeated API name in the consumer material; an LLM will generate `Result<T>` on every first try. `docs/Refactors/Reliability/RootCauses.md:131` classifies the stale V1 references as "docs only (L0)" and names two locations; for AI consumers it is not hygiene, it is the most frequent compile error, and it affects at least 10 locations plus the NuGet description.
- **How to verify:** `cd verify/R6-aix/snippets && dotnet build -p:Snip=ef_s1_usage`.
- **Correction:** replace `Result`/`Result<T>`/`PagedResult` with `Outcome`/`Outcome<T>`/`PagedOutcome<T>` in all READMEs, descriptions and `Application-Layer-Patterns.md`, and put every usage block under compile verification (AIX-606).
- **Related:** RootCauses.md:131 (wider scope than recorded).

### AIX-603 — Two package READMEs are copies of other packages; the Domain README lists nine non-existent types
- **Severity:** HIGH. **Evidence:** STATIC.
- **Location:** `src/Dsr.Architecture.Infrastructure.EDA/README.md:1-30` is the Infrastructure.Provider README ("client for making RESTful API calls"), packed into EDA 1.0.5. `src/Dsr.Architecture.Result/README.md` is the Domain README (entities, aggregates, value objects, …). Domain/Result README names `Guard`, `DomainError`, `ErrorSeverity`, `ErrorType`, `ErrorList`, `ResultStatus`, `PagedResult`, `IDomainServices`, `IDomainPolcy`: none exists in `src/` (grep). Application README names `ITimeProviderService`: does not exist.
- **Why it matters:** S3 (reliable messaging) has zero usable text: EDA's README describes a REST client, and EDA.Abstractions, EDA.InMemory, EDA.Outbox.EntityFramework, Kafka, NATS, Observability and Api ship none. The Result package (the type every API returns) documents entities instead of `Outcome`, `Error`, `ErrorCode`, `ErrorCatalog`.
- **Correction:** write real READMEs for Result and EDA; add READMEs for the 8 packages without one; fail `pack` in CI when a package's README title does not match its package id (cheap guard against the copy-paste class).
- **Related:** none (Domain README partly noted in RootCauses.md:131).

### AIX-604 — The compile-time guards exist but are not delivered; the most common silent mistake has no guard at all
- **Severity:** HIGH. **Evidence:** EXECUTED + STATIC.
- **Location:** `src/Dsr.Architecture.Analyzers/Dsr.Architecture.Analyzers.csproj` (DevelopmentDependency, packed only to `analyzers/dotnet/cs`); no package nuspec depends on it (feed nuspecs inspected); no README or repository README mentions it. `DiagnosticDescriptors.cs:28,46,60,75,88` help links.
- **Observed:** `silent.cs` (discard `await repo.AddAsync(o)`, `new ErrorCode("dsr.orders","x")`, `new Outcome<Order>()`) compiles with **0 warnings**. Adding `Dsr.Architecture.Analyzers 1.0.0` manually yields `error DSR_RES_001: ErrorCode 'dsr.orders' uses the reserved 'dsr.*' namespace…`. No analyzer exists for a discarded `Outcome`/`Task<Outcome>` (the five rules are DSR0005, DSR0007, DSR_DOM_001, DSR_RES_001, DSR_RES_002), and none of the public methods returning `Outcome` carry a "must use" hint.
- **Help links:** `https://github.com/RockerInt/DSR.Architecture/docs/...` lacks `/blob/main/`, and `docs/analyzers/` does not exist in the repo; DSR_RES_* point to `docs/Refactors/Application/ResultPlan.md`, a maintainer plan (STATIC; URLs not fetched).
- **Why it matters:** the Outcome pattern only works if outcomes are inspected; an agent discarding them gets silent data-loss-shaped bugs (writes not saved, failures ignored). Dapper README `README.md:85-88` itself discards the outcome of `AddAsync`; Mongo README `README.md:103-106` discards it inside `ExecuteInTransactionAsync` and then returns success.
- **Correction:** (1) make Result (or Domain) carry the analyzer as a transitive asset (`buildTransitive`/package dependency) so every consumer gets it; (2) add `DSR_RES_003: Outcome result discarded` (warning) for `Outcome`, `Outcome<T>`, `Task<Outcome…>`; (3) fix help links to consumer pages.
- **Related:** none.

### AIX-605 — `new Outcome<T>()` is a success with a default value (wider scope of REL-046)
- **Severity:** HIGH. **Evidence:** EXECUTED (P3).
- **Location:** `src/Dsr.Architecture.Result/Outcome.cs:40-47` (public parameterless ctor sets `_initialized = true`, `Errors = []`); same for non-generic `Outcome`.
- **Observed:** `new Outcome<int>()` → `IsSuccess=True, Value=0`; `new Outcome<string>()` → `IsSuccess=True, Value=null`; `new Outcome()` → `IsSuccess=True`. `default(Outcome<int>)` → `IsSuccess=False, Errors=null` (that half is REL-046). The XML doc at `Outcome.cs:15-16` says the sentinel "closes the silent-success hole"; it does for `default`, not for `new()`.
- **Why it matters:** `new T()` is a natural LLM completion for a struct return; it produces success-with-no-value, which flows through the pipeline and `ToHttpResult()` as 200. The ctor exists "for serializer round-trip" (comment `Outcome.cs:40`), which `[JsonConstructor]` on a private ctor or the source-generated context could serve instead.
- **How to verify:** probe P3.
- **Correction:** contract change under R.2 (L3): make the parameterless ctor non-public or produce the uninitialized/failure state; add an I1 test for `new()` alongside the REL-046 one. Register as an extension of REL-046.
- **Related:** REL-046 (only `default` recorded).

### AIX-606 — README verification covers 6 registration blocks; the usage blocks agents copy do not compile
- **Severity:** HIGH. **Evidence:** EXECUTED (compiled against feed packages) + STATIC.
- **Mechanism:** `tests/Dsr.Architecture.Persistence.Conformance.Tests/ReadmeSnippets/ReadmeSnippetTests.cs:17-29` scans 4 READMEs (EF, Mongo, Dapper, Persistence.Abstractions); only blocks preceded by `<!-- dsr:registration-snippet -->` are compiled and executed (EF 4, Mongo 1, Dapper 1 = 6 blocks), in the required CI step `ci.yml:220-229`. Unmarked usage blocks are explicitly skipped (`ReadmeSnippetExtractor.cs:45-53`, and the mechanism README says "Usage blocks stay unmarked"). Caching, Specifications, Application, Domain, Result, EventSourcing, EDA READMEs and the repository README are not scanned at all, so the "unmarked `services.Add`" guard does not apply to e.g. the Caching README.
- **Unverified snippets sampled (compiled verbatim, minimal domain types added):**

| README block | Result |
|---|---|
| EF Scenario 1/2/3 usage (`Task<Result>`) | CS0246 `Result` |
| EF Scenario 5 analytics | CS1061: `ISpecification` has no `GroupBy` (`.Where` returns `ISpecification`) + CS0618 obsolete |
| EF Scenario 6 `Having(group => …)` | CS0411 cannot infer `TKey` + CS0618 |
| Specifications "Standard Specification" | CS0103 ×3: `ApplyOrderByDescending` (real: `ApplyOrderDescending`), `ApplyAsNoTracking` (real: `AsNoTracking`), `ApplySplitQuery` (real: `AsSplitQuery`) |
| Specifications analytics | compiles, CS0618 obsolete |
| Persistence.Abstractions handler | CS0246 `Result` |
| Caching "full options" | CS1061 `DefaultL1Expiration`, `DefaultL2Expiration` not on `CachingInfrastructureOptions` |
| Mongo `CreateOrderService` | CS0246 `Result<>` |

- **Why it matters:** the verified part (registration) is the part with the fewest names; the hallucination-inducing part is the usage code. A green README test (R.4) currently says nothing about 80% of the code in READMEs.
- **Correction:** extend the extractor to compile every `csharp` block in every packed README (allow an explicit `<!-- dsr:no-compile -->` opt-out with a reason), with a per-README sample set; add the 10 unscanned READMEs.
- **Related:** FS-REL-02a mechanism; nothing registered for usage blocks.

### AIX-607 — The `[Obsolete]` analytics message steers agents to types that Mongo and Dapper reject at runtime
- **Severity:** HIGH. **Evidence:** STATIC + EXECUTED (warning text).
- **Location:** `src/Dsr.Architecture.Domain.Specifications/AnalyticsSpecification.cs:13` and `Interfaces/IAnalyticsSpecification.cs:12` ("Use aggregation base classes (CountSpecification, SumSpecification, etc.) or IGroupedAnalyticsSpecification instead. Will be removed in V15."); `Aggregations/CountSpecification.cs:12-13` implements `IAggregationSpecification`, not `IAnalyticsSpecification`; `Mongo/Repositories/MongoReadRepository.cs:201-206` and `Dapper/DapperReadRepository.cs:172-177` return `ValidationFailed` "Scalar operation requires an analytics specification" / "must be IAnalyticsSpecification" for anything else. Only EF handles `IAggregationSpecification` (grep: EF files only).
- **Observed:** an agent that does the right thing with CS0618 (switch to `CountSpecification`) gets a runtime `Validation` failure on 2 of 3 providers whose text asks for the obsolete type. "V15" is not a version any package will have (next is 2.0). No README documents the replacement types.
- **Why it matters:** compiler guidance and runtime guidance contradict each other; cross-provider parity (Cardinal Rule 4) is broken on the recommended path; S4 analytics on Mongo/Dapper.
- **Correction:** until parity exists, remove the replacement advice from the obsolete message or implement `IAggregationSpecification` in Mongo/Dapper; replace "V15" with a real removal version (Cardinal Rule 5).
- **Related:** ARCHITECTURE_BACKLOG SIMPLIFICATION-001 (three analytics APIs), REL-006 (divergence, different methods).

### AIX-608 — Documented feature-flag configuration is silently ignored
- **Severity:** MEDIUM. **Evidence:** EXECUTED (P4).
- **Location:** EF README `README.md:61,70` (`services.AddCompiledQueriesPersistence();` without configuration), `:235-248` (JSON under `FeatureFlags:Persistence`, env override `PERSISTENCE_FF__SHADOWMODEENABLED=true`); `DependencyInjection.cs:48-52,397-405` (flags read only when `IConfiguration` is passed; only from `FeatureFlags:Persistence`); `Observability/PersistenceFeatureFlags.cs:9-13`.
- **Observed:** README registration form + JSON flag → `UseBoundedCache=False`. With configuration passed → `True`. With configuration passed and `PERSISTENCE_FF__USEBOUNDEDCACHE=true` → `False` (the variable maps to `PERSISTENCE_FF:USEBOUNDEDCACHE`, a different section, and the switch is case-sensitive). README also says "Six feature flags" and tabulates four.
- **Correction:** document `AddCompiledQueriesPersistence(builder.Configuration)` in the marked snippets; remove or implement the env-var claim; log the effective flags once at startup.
- **Related:** none.

### AIX-609 — S3 entry points are undiscoverable, and each transport registers differently
- **Severity:** HIGH (purpose half: "AI agents must use it correctly"). **Evidence:** STATIC.
- **Facts:** `AddDsrApplication` (`Application/DependencyInjection.cs:21`) is not named in any README (Application README says only "reference this package"). EDA entry points: `services.AddEda(busName, b => …)` (`EDA/Configuration/EdaServiceCollectionExtensions.cs:37,133`, namespace `…EDA.Configuration`); InMemory is a **service-collection** call outside the configurator: `services.AddInMemoryEda(o => …)` (`EDA.InMemory/InMemoryEdaExtensions.cs:27`); NATS is a **builder extension**: `b.AddNats(…)` (`NATS/Configuration/NatsTransportBuilder.cs:137`); Kafka has **no extension**, only `b.AddTransport<KafkaTransportBuilder>(k => …)` (`Kafka/Configuration/KafkaTransportBuilder.cs:15-21`); EF outbox is `services.AddEfOutboxStore<T>()` which must precede `AddEda` (REL-036), while the builder offers `b.AddOutbox<TStore>()`; Mongo has `AddMongoPersistenceWithOutbox` (quarantined). Api: `AddOutcomeProblemDetails` in `Dsr.Architecture.Api.DependencyInjection`; Observability: `AddDsrObservability` in `…Observability.DependencyInjection`. None of these packages ships a README, and no package ships XML docs (no `GenerateDocumentationFile` anywhere in `src/`), although the source has rich `///` docs (e.g. `EfPersistenceBuilder.cs:13-105`). The `AddEda` XML doc tells the caller to register `IEventContextAccessor` "via `AddApplicationServices`", a method that does not exist at this commit (`EdaServiceCollectionExtensions.cs:33-35`).
- **Why it matters:** for S3 the agent must discover APIs by reflecting over DLLs with no docs; three transport shapes defeat pattern transfer from one provider to the next.
- **Correction:** `GenerateDocumentationFile=true` in `src/Directory.Build.props` (cheapest, highest-leverage change in this report); one README per EDA package with a marked, compiled registration snippet; one transport registration shape (`b.AddKafka`, `b.AddNats`, `b.AddInMemory`) via the 02d spec.
- **Related:** REL-036 (traps), FS-REL-02d-EDA.

### AIX-610 — `AddDsrApplication(configuration)` without assemblies registers no consumer handlers; failures surface as `dsr.critical.unknown`
- **Severity:** MEDIUM. **Evidence:** EXECUTED (P5, P5b).
- **Location:** `Application/DependencyInjection.cs:50-52` (default scan = framework assembly).
- **Observed:** `params Assembly[]` makes the call compile with no assembly; `Send(new Ping())` returns `Failure` `dsr.critical.unknown|Critical|No service for type 'MediatR.IRequestHandler`2[Ping,…]' has been registered.` (ExceptionHandlingBehavior converts the exception). Over HTTP this is a 500. Passing `typeof(Ping).Assembly` works. ValidateOnBuild cannot catch it.
- **Correction:** require at least one assembly (overload without `params`, or throw "AddDsrApplication: pass the assembly that contains your handlers, e.g. typeof(Program).Assembly"); map "no handler" to a configuration-specific code rather than `critical.unknown`.

### AIX-611 — Maturity is invisible to consumers: alpha/preview packages are described as production-ready and versioned as stable
- **Severity:** MEDIUM. **Evidence:** STATIC.
- **Location:** Dapper README `:114-117` ("Fully supported" SQL Server/PostgreSQL/SQLite; MySQL "Supported", known false per ResidualRisks.md:35), repository README ("production-ready foundation", "battle-tested"), EF README ("production-ready data access layer"), Caching README ("production-grade"); versus `docs/Releases/2.0/RELEASE-NOTES.md` Known issues: "Mongo stays Preview", "Dapper is alpha (REL-012 to REL-016)". Package versions are stable (Dapper 1.1.0, Mongo 1.1.0; no prerelease suffix).
- **Why it matters:** agents choose providers from README text. An S4 agent will pick Dapper "for speed" and hit CRITICAL REL-012/014/015.
- **Correction:** a maturity line at the top of each package README (Stable/Preview/Alpha + link to known issues); prerelease suffixes for alpha packages until R.7 is met.
- **Related:** ADR-REL-010, REL-012..016 (not re-reported).

### AIX-612 — The only sample documents an API that no longer exists and is not consumable
- **Severity:** MEDIUM. **Evidence:** STATIC.
- **Location:** `samples/GreenfieldOutcomeService/README.md` (names `IUseCaseV2`, `IQueryV2`, `ValidationBehaviorV2`…`DomainEventDispatchBehaviorV2`, `DefaultErrorPolicyV2`, `IIdempotencyStoreV2`, `MediatorConsumerDispatcherV2`, `UseV2Outcome`: 0 hits in `src/`); `appsettings.json` sets `Application:Pipeline:UseV2Outcome`, which `ApplicationPipelineOptions` (`Settings/ApplicationPipelineOptions.cs`) no longer has; csproj uses `ProjectReference`s; the README calls itself "throwaway… deleted before Phase 3".
- **Facts in its favour:** the code compiles and is tested in CI (`ci.yml:128-131`), and it is the only place that shows `AddDsrApplication(config, typeof(Program).Assembly)`, `IQuery<Outcome<T>>`, `ToHttpResult()` and the three seams a host must stub (`ITransactionalUnitOfWork`, `IDomainEventCollector`, Application `IDomainEventDispatcher`, the latter needing a `using` alias because Domain has a type with the same name).
- **Correction:** turn it into a maintained, PackageReference-based sample (S1) with an accurate README, and add one for S3.

### AIX-613 — Error codes are stable but coarse and sometimes mislabeled; messages rarely name the component or the remedy
- **Severity:** MEDIUM. **Evidence:** STATIC + EXECUTED (P7m message).
- **Location:** `Result/ErrorCatalog.cs` (12 codes, all `dsr.*`); usage counts by grep: `PersistenceTransient` 33 (including Kafka/NATS publishers: `KafkaEventPublisher.cs:79,143,162,164,166,199`), `IntegrationUpstreamError` 0. `Error` (`Result/Error.cs:10-14`) has code, category, free text, cause; no component or remediation field.
- **Observed:** broker failures, including Kafka "possibly persisted" (where a retry may duplicate), are reported as `dsr.persistence.transient` / `Unavailable`; `WriteEFRepository.cs:110` says "Entity not found in the database." without type or id (the read side does include the id: EXECUTED P7m `Aggregate with id '…' not found.` without the type). Validation codes cover both caller mistakes and framework preconditions ("Entity cannot be null").
- **What works:** codes are constant, namespaced and catalogued; categories map to HTTP via the Api mapper; the WP-02a builder messages are good (below).
- **Correction:** add `dsr.messaging.*` codes (transient, possibly_delivered, poison) or use `IntegrationUpstreamError`; include aggregate type and id in not-found messages; document the catalog with "what to do" per code in the Result README.

### AIX-614 — Namespace/package mismatches and duplicate type names cause ambiguity errors
- **Severity:** LOW. **Evidence:** STATIC.
- **Facts:** EventSourcing package declares `Dsr.Architecture.Domain.EventSourcing` and `Dsr.Architecture.Domain.Abstractions.Repositories` (`EventSourcing/Abstractions/Repositories/IEventSourcedRepository.cs`), and `IEventSourcedRepository<T,TId>` with identical constraints also exists in `Persistence.Abstractions/IEventSourcedRepository.cs:11`. Same-name public types in different namespaces: `IDomainEventDispatcher` (Domain.Events, Application.Abstractions), `IEventPublisher` (Application.Abstractions, EDA.Abstractions.Bus), `BsonCollectionAttribute` (Mongo, Mongo.Abstractions), `ConcurrencyConflictException` (Mongo.Concurrency, Persistence.Abstractions.Exceptions), `OutboxMessageStatus` and `OutboxDispatcherOptions` (EDA vs Mongo, the latter in REL-036), `IUnitOfWork` ×4.
- **Why it matters:** CS0104 ambiguity when the natural `using`s are combined (the sample already needs `using AppIDomainEventDispatcher = …`).
- **Correction:** backlog item for 2.0 naming consolidation; the EventSourcing duplicate is a candidate for removal under an ADR.

### AIX-615 — Undocumented commercial-license dependency (MediatR 14) and wrong dependency lists
- **Severity:** LOW. **Evidence:** EXECUTED (P8).
- **Observed:** under a host, the first `Send` logs `warn: LuckyPennySoftware.MediatR.License … If you are running in production you are required to have a licensed version.` Application nuspec depends on MediatR 14.0.0; the Application README lists only Domain, FluentValidation and Logging.Abstractions (actual: also Result, Observability, Persistence.Abstractions, EDA.Abstractions, MediatR, Options).
- **Correction:** state the MediatR dependency and its license in the Application README.

### AIX-616 — Pointers that lead nowhere for a consumer
- **Severity:** LOW. **Evidence:** STATIC.
- **Facts:** `[Obsolete]` messages end "see the 2.0 release notes" (`EF/DependencyInjection.cs:22-35`) with no URL; the notes are a repo-only draft (`docs/Releases/2.0/RELEASE-NOTES.md:3`). Application README links `../../docs/Application-Layer-Patterns.md` (relative, broken on nuget.org, and itself teaches `Result<T>`). Repository README "Install via NuGet (when published)" names 3 of 22 packages, its project table omits 10 (Result, Api, Observability, Analyzers, all EDA). Analyzer help links (AIX-604).

### Known items re-observed (not new; message-quality note only)
- Forgetting `AddCompiledQueriesPersistence()` (EXECUTED P1): ValidateOnBuild passes; resolution throws `No service for type '…CompiledQueries.Interfaces.ICompiledSpecificationExecutor'` with no hint of the missing call. Tracked as FS-REL-02a-EF-PROBE. `EfContextStartupValidator` (`EfPersistenceBuilder.cs:171-196`) already runs at host start and could check this too.
- Application command path (EXECUTED P9): `AddDsrApplication` + `AddEfPersistence` passes ValidateOnBuild; the first `ICommand` throws `Unable to resolve service for type '…IDomainEventCollector'…` — no implementation ships, and the README tells the host to register `IUnitOfWork` (the behavior needs `ITransactionalUnitOfWork`). REL-037; the README error is a new aspect.

## Top 10 agent mistakes

| # | Mistake | Compiles? | Caught where | Message quality | Evidence |
|---|---|---|---|---|---|
| 1 | Returns/handles `Result<T>` / `Result` as every README says | No | Compile, CS0246 (or CS0118 inside `Dsr.Architecture.*` namespaces) | Poor: the right name (`Outcome`) appears nowhere in the docs; must be found by reflecting over the DLL | EXECUTED snippets; AIX-602 |
| 2 | Maps an `AggregateRoot<TId>` entity in a plain `DbContext` | Yes | Runtime, first DB use | Poor: EF says "No suitable constructor for 'Error'", nothing points to `Validator`/`ValidationCollector` | EXECUTED P7; AIX-601 |
| 3 | Discards the `Outcome` of `AddAsync`/`UpdateAsync`/publish (README examples do it) | Yes | Never | None: no analyzer rule exists | EXECUTED `silent.cs` 0 warnings; AIX-604 |
| 4 | Writes `return new Outcome<T>();` / `new Outcome()` | Yes | Never: it is a success with `default` value | None | EXECUTED P3; AIX-605 |
| 5 | Forgets `AddCompiledQueriesPersistence()` | Yes | Runtime, first repository resolve (ValidateOnBuild passes) | Medium-poor: raw DI message names an internal-looking type, no remedy | EXECUTED P1; FS-REL-02a-EF-PROBE |
| 6 | `AddDsrApplication(configuration)` without handler assembly | Yes | Runtime, every `Send` → `Failure dsr.critical.unknown` (HTTP 500) | Medium: text names the missing `IRequestHandler`, but category says "critical unknown" | EXECUTED P5; AIX-610 |
| 7 | Sends an `ICommand` with a provider registered, expecting the pipeline to work | Yes | Runtime, first command (ValidateOnBuild passes) | Medium: names `IDomainEventCollector`, but no implementation ships and README says `IUnitOfWork` | EXECUTED P9; REL-037 |
| 8 | Uses Specifications README helpers (`ApplyOrderByDescending`, `ApplyAsNoTracking`, `ApplySplitQuery`) or EF analytics chain | No | Compile CS0103 / CS1061 / CS0411 | Medium: the compiler is precise, but the agent must guess the real names | EXECUTED snippets; AIX-606 |
| 9 | Follows the CS0618 advice and switches to `CountSpecification` on Mongo/Dapper | Yes | Runtime `Failure` Validation | Poor: message demands the obsolete type | STATIC; AIX-607 |
| 10 | Configures persistence flags via JSON/env as the EF README shows | Yes | Never (flags silently default) | None | EXECUTED P4; AIX-608 |

Also observed: reserved `dsr.*` ErrorCode (caught only if the agent adds the analyzer package by itself; then a clear DSR_RES_001 error); calling 1.x `AddUnifiedPersistence` (CS0619 with the exact replacement: good); missing connection string under a host (`OptionsValidationException: The ConnectionString for AppDb is missing: set it in the AddEfPersistence options callback.`: good; without a host the check never runs and EF's own message appears, P2c); same aggregate in two contexts (registration-time `InvalidOperationException` naming both contexts: good, P6).

## Facts

**Discoverability map (package → namespace of entry point → README names it?)**

| Package | Entry point | Namespace | Named in consumer material? |
|---|---|---|---|
| Persistence.EntityFramework 1.0.5 | `AddCompiledQueriesPersistence`, `AddEfPersistence<T>().Add*Repository` | `…Persistence.EntityFramework` | Yes, verified snippets |
| Persistence.Mongo 1.1.0 | `AddMongoPersistence<T>()` | `…Persistence.Mongo` | Yes, verified snippet |
| Persistence.Dapper 1.1.0 | `AddDapperPersistence<T>()` | `…Persistence.Dapper` | Yes, verified snippet |
| Application 2.0.0 | `AddDsrApplication(config, params Assembly[])` | `Dsr.Architecture.Application` | Only in the sample code |
| Caching 1.0.0 | `AddCachingInfrastructure` (3 overloads), `AddCachedReadRepository` | `…Infrastructure.Caching` | Yes, unverified, partly wrong |
| EDA 1.0.5 | `AddEda` | `…EDA.Configuration` | No (README is the Provider README) |
| EDA.InMemory / NATS / Kafka | `services.AddInMemoryEda` / `b.AddNats` / `b.AddTransport<KafkaTransportBuilder>` | three different namespaces | No README |
| EDA.Outbox.EntityFramework | `services.AddEfOutboxStore<T>`, `modelBuilder.ApplyEdaOutboxConfiguration` | `…EDA.Outbox.EntityFramework` | No README |
| Api | `AddOutcomeProblemDetails`, `ToHttpResult` | `Dsr.Architecture.Api.DependencyInjection` / `.ProblemDetails` | Sample only |
| Observability | `AddDsrObservability` | `…Observability.DependencyInjection` | No |
| Result | `Outcome`, `Error`, `ErrorCatalog` | `Dsr.Architecture.Result` | No (README describes Domain) |
| Analyzers | — | — | Nowhere |

**Predictability.** Outcome V1/V2: the V2 suffixes and `UseV2Outcome` are gone from `src/` (0 hits); one result type remains, which is good, but all docs still describe V1 `Result` and the sample README describes V2 names. EF registration: one way (old methods are `[Obsolete(error:true)]` with exact migration text), good. Analytics: three coexisting APIs (backlog SIMPLIFICATION-001), the recommended one EF-only (AIX-607). Caching: `AddCachingInfrastructure` ×3 overloads plus `AddCachedReadRepository` plus the planned `RepositoryRegistration` chaining (Persistence.Abstractions README:88). Outbox: `services.AddEfOutboxStore<T>()` before `AddEda`, `b.AddOutbox<T>()`, and `AddMongoPersistenceWithOutbox`. Transports: three shapes (AIX-609).

**Documentation as executable truth.** Verified in CI: 6 registration blocks in the EF, Mongo and Dapper READMEs (compiled verbatim with Roslyn, built with ValidateOnBuild + ValidateScopes, every registered service resolved). Not verified: all usage blocks in those READMEs, and every block in the Caching, Specifications, Application, Domain, Result, EventSourcing, EDA, TryCatch, Utilities, Provider and repository READMEs, plus the sample README.

**Consumer material.** No `dotnet new` template, no AGENTS.md, no llms.txt, no consumer-facing skill (searched repo). `docs/` is maintainer-oriented (Refactors, Wiki audit, design, Claude); `docs/Application-Layer-Patterns.md` and `docs/Releases/2.0/RELEASE-NOTES.md` are the only consumer-shaped documents and neither ships in a package.

**Context cost (estimate, labelled).** S1 reading set (repository README + Domain, Result, Application, Persistence.Abstractions, Specifications, EF READMEs): 4,460 words / 44,786 chars ≈ **11.2k tokens** (chars/4). The brief's words/4 formula gives 1.1k, which underestimates real tokenization (≈ words×1.3 ≈ 5.9k). S3 set (S1 + EDA README + sample): 5,415 words / 54,217 chars ≈ **13.6k tokens** (chars/4; words/4 = 1.4k). Entire consumer world: 8,044 words / 82,438 chars ≈ 20.6k tokens. The reading cost is low; the problem is yield. Of the 8 README usage blocks I compiled (6 from the S1 set, plus Caching and Mongo), 7 fail to compile. For S3, the README text gives nothing usable, so the real cost is DLL metadata exploration with no XML docs (not measured).

## Architectural opinions
- The framework has invested heavily in maintainer-side AI tooling (31 skills, a gated pipeline) and almost nothing in consumer-side AI material. CLAUDE.md §A ("You are NOT here to show consumers how to use the framework… write 'getting started' or README usage code") makes this the expected result: the maintainer agent is told not to write the material that would make the second half of the stated purpose true. In my opinion this rule is right about generated sample apps in `src/`, and wrong as a blanket ban: compiled README usage blocks, XML docs and per-package READMEs are part of the public contract (Cardinal Rule 3 applies to what agents read as much as to signatures).
- The WP-02a pattern (marked snippet, compiled verbatim, executed in a real container) is the right mechanism; it now needs to cover usage code and all packages. Its own error messages (connection string, owner context, CS0619 migration text) are the best-quality consumer messages in the framework and the model for the rest.
- Correct-by-construction is weak where it matters most for an Outcome-based API: nothing stops ignoring an outcome or fabricating a success. The analyzer package is the right vehicle; it just never reaches a consumer.

## Strategic recommendations (ordered by leverage per effort)
1. `GenerateDocumentationFile=true` for all `src/` packages (source already documented). Small diff, big gain for any agent that reads DLL metadata.
2. Ship the analyzers transitively and add an "Outcome discarded" rule (AIX-604).
3. Fix the two copy-pasted READMEs and write READMEs for the 8 packages without one, each with a marked registration snippet; mass-replace `Result<T>` with `Outcome<T>` (AIX-602/603).
4. Extend README verification to every `csharp` block of every packed README (AIX-606).
5. Ship an EF aggregate-root model convention or document it in a verified snippet (AIX-601).
6. Close the `new Outcome<T>()` hole together with REL-046 (AIX-605).
7. Add a maturity banner per package and prerelease versions for alpha packages (AIX-611).
8. Ship a consumer-facing `llms.txt`/AGENTS-style index in the packages (entry point per scenario, one obvious way each). This is consumer guidance, so it needs an explicit maintainer exception to §A.

## Executed
- `cat`/`wc` over `consumer/_material` (word/char counts above).
- `unzip -l` / `unzip -p *.nuspec` on feed packages Result 1.0.0, Application 2.0.0, Domain 1.0.6, Analyzers 1.0.0 → no XML files; Analyzers is a development dependency in `analyzers/dotnet/cs`; no package depends on it.
- `verify/R6-aix/probes` (`dotnet build`, `dotnet run`; packages EF 1.0.5, Application 2.0.0, EF Sqlite 10.0.3, Hosting 10.0.3) → results P1–P9 as quoted above (P1 resolve throws missing `ICompiledSpecificationExecutor`; P2a/P2b `OptionsValidationException` with connection-string messages; P2c EF "No database provider"; P3 `new Outcome<int>()` IsSuccess=True; P4 flags False/True/False; P5 `dsr.critical.unknown` no handler; P5b success; P6 owner-context exception; P7 EF "No suitable constructor for 'Error'"; P7m add/save/get succeed; P8 MediatR license warning; P9 `IDomainEventCollector` unresolved).
- `verify/R6-aix/snippets` (`dotnet build -p:Snip=<name>` for 10 snippet files; EF 1.0.5, Mongo 1.1.0, Caching 1.0.0, EF SqlServer 10.0.3) → diagnostics in AIX-606; `obsolete.cs` → CS0619 with migration text; `silent.cs` → 0 warnings, and with `-p:WithAnalyzers=true` (Analyzers 1.0.0) → `error DSR_RES_001`.
- `dotnet nuget why … System.Security.Cryptography.Pkcs` → comes from my own `Microsoft.EntityFrameworkCore.SqlServer` reference (not a framework issue; no finding).
- Static: `grep` over `src/`, `tests/`, `.github/workflows/`, `docs/` (all file:line references above).
- No containers started by this reviewer. `docker ps` at the end showed `postgres:17-alpine`, `postgres:16-alpine`, `redis:7-alpine` and `testcontainers/ryuk` started seconds earlier by another process (the in-progress test run), not by me.
