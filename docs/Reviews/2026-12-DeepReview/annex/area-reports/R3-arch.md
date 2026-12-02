# R3-arch: Technical debt, architecture, performance and operability (Dsr.Architecture @ 7ae88d4)

Reviewer area: R3 (technical debt and architecture) and R5 (performance, resilience, operability). Read-only review.
All repository facts are from commit 7ae88d4 on branch `review/deep-2026-12`. Executed checks ran only in
`../dsr-deep-review-scratch/verify/R3-arch/` against the local feed packed from this commit, or against copies
of repository files. No `dotnet build/test/restore` ran inside the repository. "assets" evidence means I read the
`obj/project.assets.json` files already present in the repository (produced by the restore of the in-progress test run).

## 1. Summary

The project graph is inward-flowing for project references, with one quarantined exception (Application -> EDA.Abstractions,
FS-ARCH-C-01). Four edges are hidden from the CI check because they are NuGet `PackageReference`s to Dsr packages. EF, Mongo and
Dapper consume the **published nuget.org** TryCatch 1.0.0 (net9.0, Newtonsoft.Json), and Provider consumes the published
Utilities 1.0.5 (net9.0, MongoDB.Bson 2.25, Newtonsoft.Json). The source of those packages is never shipped through them, and
§F.3 (no Newtonsoft) is broken transitively in every persistence provider. I mutated a copy of the csproj files and ran the
CI script on it: the `dependency-direction` job passed with three injected outward edges (EXECUTED).

Most of the new findings concern the consumer contract rather than the graph:
- The aggregate base-class contract is internally inconsistent. Under Mongo, `IncrementVersion()` changes a field that is never
  persisted or used for concurrency, and the `Validator` is written into documents (EXECUTED).
- The non-obsolete analytics API is EF-only, while Mongo and Dapper accept only the obsolete one.
- The Provider HTTP `Client` never returns a failed `Outcome` (EXECUTED).
- MediatR 14 (RPL-1.5 or commercial license) is a mandatory transitive dependency of Application, EDA, Kafka and NATS (EXECUTED
  license read).
- No package ships XML documentation (EXECUTED). This works against the "usable by AI coding agents in other repositories" half
  of the stated purpose.

Operability is thin. There is one `IHealthCheck` and it is never registered. Telemetry source and meter names are inconsistent,
and there is no benchmark harness, although governance requires BenchmarkDotNet evidence for any performance work.

## 2. Findings

### DEBT-301: The CI `dependency-direction` job ignores PackageReference edges and most packages
- Severity: HIGH. Evidence: EXECUTED + STATIC.
- Location: `.github/workflows/ci.yml:267-344`.
- Observed: the job greps `<ProjectReference` in six csproj files only (Result, Observability, Domain, Application, EventSourcing,
  TryCatch). It never reads `PackageReference`. It never checks Domain.Specifications, Persistence.Abstractions, Caching, EDA,
  Kafka, NATS, Outbox.EF, InMemory, Provider, Utilities, Api or the three providers.
  I copied every `src/**/*.csproj` to the scratch area, extracted the job's script and ran it there. Baseline: "ALL CHECKS
  PASSED". Then I injected three outward edges:
  - Domain -> `PackageReference Dsr.Architecture.Infrastructure.Persistence.EntityFramework`.
  - TryCatch -> `PackageReference Dsr.Architecture.Utilities`.
  - Persistence.Abstractions -> `ProjectReference Infrastructure.Caching`.

  Result: still "Dependency direction: ALL CHECKS PASSED".
- Expected: Cardinal Rule 1 is checked over the whole graph, including NuGet edges to Dsr packages. CLAUDE.md "Commands" says
  the rule "is checked mechanically".
- Why it matters: a governance claim that does not hold (§R.4). The real outward-capable edges today (DEBT-302) are exactly the
  kind the job cannot see.
- How to verify: `bash verify/R3-arch/cijob/job.sh` (the mutated copy is kept there).
- Recommended correction: IMP-301.
- Related: CORRECTNESS-003 (the same blind spot in the Provider Leakage job). The `dependency-drift` job
  (`architecture-gates.yml:196-211`) runs `dotnet outdated` on EF only.

### DEBT-302: Providers ship against stale published TryCatch and Utilities through PackageReference (§F.3 broken transitively)
- Severity: HIGH. Evidence: STATIC (csproj + assets) + EXECUTED (nuget.org nuspec queries).
- Location:
  - `Persistence.EntityFramework.csproj:34`, `Persistence.Mongo.csproj:39`, `Persistence.Dapper.csproj:41`:
    `PackageReference Dsr.Architecture.TryCatch 1.0.0`.
  - `Infrastructure.Provider.csproj:28`: `PackageReference Dsr.Architecture.Utilities 1.0.5`.
  - `src/nuget.config`: the only source is nuget.org.
- Observed:
  - nuget.org TryCatch 1.0.0 targets net9.0 and depends on Newtonsoft.Json 13.0.3. nuget.org Utilities 1.0.5 targets net9.0 and
    depends on MongoDB.Bson 2.25.0 and Newtonsoft.Json 13.0.3.
  - The assets files confirm the resolution: EF, Mongo and Dapper resolve `Dsr.Architecture.TryCatch/1.0.0 -> Newtonsoft.Json
    13.0.3`. Provider resolves `Dsr.Architecture.Utilities/1.0.5 (package) -> MongoDB.Bson 2.25.0, Newtonsoft.Json 13.0.3`.
  - The source TryCatch (net10, `ConfigureAwait(false)` fixes from commit 7f9013a, Newtonsoft removed) and the source Utilities
    (Bson 3.6.0) are not what these packages use.
  - No provider uses TryCatch at all: a grep for `TryCatch` in `src/**/*.cs` outside the TryCatch project returns nothing. It is a
    dead dependency.
  - A consumer combining Provider with Mongo gets Bson 3.9.0 unified over a Utilities assembly compiled against Bson 2.25, a major
    version apart (binary risk, UNVERIFIED).
- Expected: Dsr-internal edges are ProjectReferences, so a source fix ships with its consumers, and no Newtonsoft (§F.3).
- Why it matters: REL-043 and ADR-REL-012 require TryCatch and Utilities to bump before publishing. A bump in source never reaches
  EF, Mongo, Dapper or Provider while these PackageReferences pin the published 1.0.0 and 1.0.5. The REL-049 fix in TryCatch
  (Console writes) would also never reach the providers. This affects every scenario S1–S6 through the persistence providers.
- How to verify: the commands in §6 (items 3–4).
- Recommended correction: IMP-302.
- Related: this extends ResidualRisks.md §7 / RootCauses.md:158, which say "EF and Dapper": **Mongo too**, and Provider -> Utilities
  is not mentioned. It also extends REL-043 (the bump does not propagate).

### DEBT-303: The replacement for obsolete `IAnalyticsSpecification` is EF-only; Mongo and Dapper accept only the obsolete API
- Severity: HIGH. Evidence: STATIC.
- Location:
  - `Domain.Specifications/Interfaces/IAnalyticsSpecification.cs:12` and `AnalyticsSpecification.cs:13`: `[Obsolete]`, "Use
    IAggregationSpecification … or IGroupedAnalyticsSpecification instead. Will be removed in V15".
  - `Domain.Specifications/Aggregations/CountSpecification.cs` and `TypedAggregationDispatcher.cs:3,15ff`: `ExecuteAsync` calls
    `EntityFrameworkQueryableExtensions.CountAsync/SumAsync`.
  - Mongo `Repositories/MongoReadRepository.cs:201-206` (`GetScalarAsync`: "requires an analytics specification") and `:285`.
  - Dapper `DapperReadRepository.cs:82-87,172-177,222-227` ("Specification must be IAnalyticsSpecification").
  - Only EF handles `IAggregationSpecification` (`AutoCompiledSpecificationExecutor.cs:172-188`).
- Observed: the deprecation tells Mongo and Dapper users to migrate to an API that those providers reject with a Validation
  failure. The typed aggregation's own `ExecuteAsync` throws on any non-EF `IQueryable`: EF async extensions require
  `IAsyncQueryProvider` (UNVERIFIED for the Mongo LINQ provider).
- Expected: Cardinal Rule 4 (parity) and Cardinal Rule 5. A deprecation must have a migration path on every provider before
  removal.
- Why it matters: S1/S4 users on Mongo or Dapper are stuck on an API scheduled for removal. AI agents following the `[Obsolete]`
  text produce code that fails at runtime.
- How to verify: a Mongo Testcontainers test calling `GetScalarAsync<int>(new MyCountSpec())` (derived from
  `CountSpecification`) expects success and gets `ErrorCategory.Validation`.
- Recommended correction: IMP-305. Do not escalate `IAnalyticsSpecification` to `error:true` (SIMPLIFICATION-001 target) until
  parity exists.
- Related: SIMPLIFICATION-001 (its plan is unsafe as written), REL-016, REL-050, WP-19, CORRECTNESS-003.

### DEBT-304: The aggregate base hierarchy is inconsistent under Mongo: two `Version`s, persisted `Validator`, duplicated audit fields
- Severity: HIGH. Evidence: EXECUTED.
- Location:
  - `Domain/Aggregates/AggregateRoot.cs:22,34,49`.
  - `Domain/Entities/Entity.cs:25-40`.
  - `Persistence.Mongo/Abstractions/MongoEntity.cs:52,58` (`public new int Version`, `CreatedAt`, `ModifiedAt`).
  - `Mongo/Core/MongoDbConfigurator.cs:92-99` (unmaps `AggregateRoot<ObjectId>.Version`).
  - `MongoWriteRepository.cs:61,177,272,284`.
- Observed (consumer project `verify/R3-arch/mongo-entity`, Mongo package 1.1.0 from the feed, after
  `MongoDbConfigurator.EnsureConfigured()`): a `MongoEntity` subclass called the protected `IncrementVersion()` twice. Output:
  `MongoEntity.Version=1  AggregateRoot.Version=2  IAggregateRoot.Version=1`. The serialized document was
  `{ "enable", "createDate", "modifyDate", "validator" : { }, "_id", "version" : 1, "createdAt", "modifiedAt" }`.
  - The domain-side version is invisible to the repository and its concurrency filter, because those use the shadowing Mongo
    `Version`.
  - `Validator` (a `ValidationCollector`) is persisted.
  - The audit fields are stored twice: `createDate`/`createdAt` and `modifyDate`/`modifiedAt`.
  - A `MongoEntity<Guid>` fails serialization with `BsonSerializationException` (duplicate `_id`). This confirms REL-018 from
    another angle.

  EF needs `modelBuilder.Ignore<ValidationCollector>()` and `Ignore(e => e.DomainEvents)`: the conformance fixtures do this
  (`tests/.../Conformance.Tests/Infrastructure/Contexts.cs:15,22`), but the framework ships no helper. Dapper's
  `SqlStatementBuilder.cs:124-145` filters only `Version`, `DomainEvents` and `Id`, so `Validator` (with a private setter,
  `CanWrite == true`) is a candidate INSERT/UPDATE column (STATIC, not executed).
- Expected: one `Version`, with `IncrementVersion` effective for optimistic concurrency. No framework state in persisted
  documents. §E.4: "no public setters on domain state", yet `Entity` exposes `Id`, `Enable`, `CreateDate` and `ModifyDate` with
  public setters.
- Why it matters: S1/S6 on Mongo. Domain code that relies on `Version` gets silent wrong concurrency semantics. This is the
  concrete cost of "mandatory AggregateRoot inheritance" (Known Debt, §R.6). Every provider must special-case framework members.
- How to verify: `cd verify/R3-arch/mongo-entity && dotnet run -c Release`.
- Recommended correction: IMP-304. **Register it as a REL entry** (defect: the domain version does not drive concurrency).
- Related: REL-018, §R.6 (Validator on AggregateRoot; mandatory inheritance), RootCauses.md:175.

### DEBT-305: Provider `Client` never returns a failed Outcome; its `HttpClient` null fallback is dead code
- Severity: HIGH. Evidence: EXECUTED.
- Location: `Infrastructure.Provider/Client.cs:13,23,32-36` (and every verb); `Utilities/WebUtilities.cs:250-253,271-272`.
- Observed (`verify/R3-arch/provider-client`, Provider 1.0.4 from the feed):
  - A 500 response through `Client.Get<T>` threw `System.Exception: StatusCode: 500, Message: {"error":"boom"}`. It did not
    return `Outcome.Failure`, and the response body is copied into the exception message.
  - `new Client(null!, baseAddress)`: the `HttpClient` property was built from `baseAddress`, but `Get` threw
    `NullReferenceException`, because the methods use the primary-constructor parameter `httpClient`, not the property.
  - Methods have no `CancellationToken` and no `Async` suffix (`Get`/`Post`/`Update`/`Delete`, `IClient.cs:7-12`).
- Expected: an `Outcome<T>` return means failures are values (the framework's own contract). §G: `Async` suffix.
- Why it matters: callers who check `IsSuccess` never see failures, and unhandled `System.Exception`s carry response bodies
  (possible sensitive-data exposure). S3/S6 integrations have no cancellation.
- How to verify: `cd verify/R3-arch/provider-client && dotnet run -c Release`.
- Recommended correction: register as REL entries (Outcome contract, NRE). In 2.0: catch HTTP failures into
  `Error(…, ErrorCategory.External/Unavailable)`, use the `HttpClient` property, add a `CancellationToken`, rename with `Async`
  (L3, ADR). Or, under §R.3, put the package on the post-2.0 deprecation proposal list (IMP-314).
- Related: REL-047/048 (the same Utilities code path, different defects), WP-18.

### DEBT-306: MediatR 14 (RPL-1.5 or commercial license) is a mandatory transitive dependency of an MIT framework
- Severity: HIGH (strategic or legal; no runtime defect). Evidence: EXECUTED (read the license in the package).
- Location: `Application.csproj` (MediatR 14.0.0), `Infrastructure.EDA.csproj:29`. Kafka and NATS reach it via
  `ProjectReference Infrastructure.EDA` (assets: Kafka and NATS resolve MediatR 14.0.0, FluentValidation 12.2.0 and EF Core
  10.0.3).
- Observed: `nuget-cache/mediatr/14.0.0` declares `<requireLicenseAcceptance>true</requireLicenseAcceptance>`. Its LICENSE.md says
  the binaries are governed by the Reciprocal Public License 1.5, or by the Lucky Penny commercial license for anyone who does
  not want to release their source.
- Expected: a framework published under MIT does not force a reciprocal or commercial license on consumers without an explicit
  decision and documentation.
- Why it matters: every adopter of Application, EDA, Kafka or NATS inherits a license obligation (S1–S6). This is an adoption
  blocker for commercial users, and AI agents will not flag it.
- How to verify: `unzip -p nuget-cache/mediatr/14.0.0/*.nupkg LICENSE.md | head`.
- Recommended correction: IMP-310 (an ADR is required: keep and document it, pin the last Apache-2.0 MediatR, or use an internal
  dispatcher).
- Related: none in the register or backlog.

### DEBT-307: No package ships XML documentation; 8 ship no README; the analyzers do not flow to consumers
- Severity: MEDIUM. Evidence: EXECUTED (`unzip -l` of all 22 feed packages) + STATIC.
- Observed:
  - `xmldoc=0` in all 22 packages. `GenerateDocumentationFile` appears in no csproj or props (0 matches).
  - Packages without a README: Analyzers, Api, EDA.Abstractions, EDA.InMemory, EDA.Outbox.EntityFramework, EDA.Providers.Kafka,
    EDA.Providers.NATS, Observability.
  - No symbols or SourceLink.
  - `Dsr.Architecture.Analyzers` (DSR_RES_001/002, DSR0005, DSR0007) is a standalone package that no other package references,
    so consumers get none of these rules unless they reference it explicitly.
- Expected: for the stated purpose (correct use by AI coding agents in other repositories), the `///` contracts and the
  analyzers must reach the consumer.
- Why it matters: thousands of lines of XML docs are invisible to IntelliSense and to agents that inspect package metadata.
- How to verify: `for f in feed/*.nupkg; do unzip -l $f | grep -c 'lib/.*\.xml'; done`.
- Recommended correction: IMP-307.
- Related: none.

### DEBT-308: Deprecation hygiene breaks Cardinal Rule 5 and §H
- Severity: MEDIUM. Evidence: STATIC.
- Observed (`[Obsolete]` inventory, 13 attributes):
  - **Missing from DEPRECATIONS.md:**
    - `IAnalyticsSpecification` / `AnalyticsSpecification` (`…/IAnalyticsSpecification.cs:12`, `AnalyticsSpecification.cs:13`).
    - TryCatch `Try(this object, Action)` / `Try<T>(this object, Func<T?>)` (`TryCatchExtensions.cs:45,62`).
    - Five Utilities members (`WebUtilities.cs:167,180,194,207,225`).
    - Mongo `MongoDbContext.ExecuteInTransactionAsync` (two overloads, `MongoDbContext.cs:186,217`).
  - **No removal version:** Mongo says "will be removed in a future version" (forbidden by §H).
  - **Removal targets are not versions:** "V15" is used in code, CLAUDE.md §E.6 and DEPRECATIONS.md, but no package has a
    version 15. SIMPLIFICATION-001 says "removed in v2.0", TryCatch and Utilities say "v2.0.0", EF says "3.0".
  - **Stale entries:** DEPRECATIONS.md still tracks the Result V1 surface as live and describes a `CS0618` NoWarn in
    `src/Directory.Build.props`. The V1 surface is deleted (`BannedApis.txt`; ADR-REL-009), and the props file now says the NoWarn
    was removed while it still mentions a non-existent `LegacyResultAdapter` (`Directory.Build.props:19-24`). ADR-REL-009 lists the
    props and Domain README staleness but not DEPRECATIONS.md.
  - Only the five EF `error:true` methods are fully compliant (entry, removal 3.0, phase plan).
- Expected: Cardinal Rule 5: removal version, DEPRECATIONS.md entry and phase plan for every `[Obsolete]`.
- Why it matters: consumers and agents cannot plan migrations. The release gate cannot compute what 2.0 removes.
- How to verify: `grep -rn 'Obsolete' src --include='*.cs'` against the DEPRECATIONS.md headings.
- Recommended correction: one L0/L1 doc FeatureSpec: add the 4 missing entries, replace "V15" with a SemVer target per package,
  and archive the Result V1 entry under "[Removed]". Add a CI check: every `[Obsolete(` message must contain `Removal: <semver>`
  and a matching DEPRECATIONS.md symbol.
- Related: WP-17 (claims alignment), TESTING-OBSOLETE-001, ADR-REL-009.

### DEBT-309: Duplicate public type families and parallel implementations
- Severity: MEDIUM. Evidence: STATIC.
- Observed:
  - `IUnitOfWork` is declared 4 times: `Persistence.Abstractions/IUnitOfWork.cs`, plus a provider `IUnitOfWork<TContext>` with the
    same simple name in the EF, Mongo and Dapper root namespaces.
  - `IEventSourcedRepository<T,TId>` is declared twice with identical members: `Persistence.Abstractions/IEventSourcedRepository.cs`
    and `EventSourcing/Abstractions/Repositories/IEventSourcedRepository.cs`, the second in namespace
    `Dsr.Architecture.Domain.Abstractions.Repositories` inside the EventSourcing package. Neither has an implementation in `src/`.
  - `IDomainEventDispatcher` is declared twice: `Domain/Events/` and `Application/Abstractions/`.
  - `IEventPublisher` is declared twice: `Application/Abstractions/` and `EDA.Abstractions/Bus/`.
  - `ConcurrencyConflictException` is declared twice: `Persistence.Abstractions/Exceptions/` (sealed) and
    `Mongo/Concurrency/` (not derived from it). `TransactionBehavior.cs:69,81` catches only the abstraction type, and
    `IdempotencyBehavior.cs:75` retries only on it.
  - `BsonCollectionAttribute` is declared twice in the Mongo package (`BsonCollectionAttribute.cs` and
    `Abstractions/BsonCollectionAttribute.cs`), reconciled by reflection on property names (`MongoDbContext.cs:135-144`,
    `IndexInitializer.cs:168-177`).
  - Two complete outbox stacks: Mongo (`Mongo/Outbox/*`: `OutboxDispatcher`, `OutboxMessage`, `OutboxMessageStatus`,
    `OutboxDispatcherOptions`) and EDA (`EDA/Dispatch/OutboxDispatcher`, `IOutboxStore`, `EDA.Outbox.EntityFramework`).
  - Resilience is implemented four ways: EF `QueryCircuitBreaker`/`CircuitBreakerState`, Caching
    `CircuitBreakerPolicy`/`RetryPolicy`/`FallbackPolicy`/`CircuitState`, Mongo Polly 8.5.0, and EDA `Retry/V2`.
  - A `V2` namespace (`EDA.Abstractions.Reliability.V2`, `EDA.Retry.V2`) exists in a never-published package with no V1.
- Expected: §H "coexisting APIs that do the same thing live max two minor versions"; one name per concept for AI usability.
- Why it matters: agents pick the wrong `IUnitOfWork` or `IEventPublisher` by simple name. Mongo concurrency conflicts that
  escape as exceptions are not classified as Concurrency by the pipeline (UNVERIFIED whether any path lets them escape; the Mongo
  repository translates them first). S3 users face two outbox designs with different guarantees.
- How to verify: `grep -rlE "(class|interface) (IUnitOfWork|IEventSourcedRepository|IEventPublisher|ConcurrencyConflictException|BsonCollectionAttribute)\b" src`.
- Recommended correction: IMP-314 (backlog entries; under §R.3, removals wait for 2.0 ADRs). Because EventSourcing, EDA and Mongo
  1.1 are unpublished or a different line, deleting the EventSourcing duplicate interface and the `V2` namespace segment before
  the first release costs no consumer anything.
- Related: REL-036 (two `OutboxDispatcherOptions`), UNIFICATION-002 / REL-045, WP-09.

### DEBT-310: Pipeline order puts Validation and Authorization outside error handling and observability, and validates before authorizing
- Severity: MEDIUM. Evidence: STATIC.
- Location: `Application/DependencyInjection.cs:63-70`: order Validation, Authorization, Logging, Metrics, ExceptionHandling,
  Idempotency, Transaction, DomainEventDispatch (outermost first). `ValidationBehavior.cs:26-52` has no try/catch.
- Observed:
  - An unauthorized caller receives the validation errors (shape of the request contract) before authorization runs.
  - An exception thrown by a validator or an authorizer bypasses `ExceptionHandlingBehavior`.
  - Rejected requests produce no span, log or metric, because Logging and Metrics are inside.
- Expected: Authorization before Validation, with ExceptionHandling, Logging and Metrics outermost, as in common pipeline
  practice.
- Why it matters: information disclosure (S2/S3 APIs). Unconverted exceptions break the Outcome contract, and denial and
  validation rates are unobservable.
- How to verify: in a composed pipeline (needs the REL-037 workarounds), send a request that fails both the validator and the
  authorizer. Expected: Forbidden. Observed: Validation (to be executed).
- Recommended correction: reorder (an observable behavior change: an ADR or a defect fix under §R.2 if the order is classified as
  a defect). Pin the order with a composition test.
- Related: REL-037 (pipeline unresolvable). The order itself is not registered.

### DEBT-311: Transitive dependency weight contradicts "composable packages"
- Severity: MEDIUM. Evidence: STATIC (assets).
- Observed:
  - Microsoft.EntityFrameworkCore 10.0.3 resolves in Persistence.Abstractions, Application, Caching, EDA, Kafka, NATS, Mongo and
    Dapper, through `Domain.Specifications.csproj:33`.
  - Kafka and NATS also pull MediatR, FluentValidation and Application, through `Infrastructure.EDA -> Application`, which only
    `MediatorConsumerDispatcher.cs` and `OutcomeIdempotencyStore.cs` need.
  - Dapper mandates Microsoft.Data.SqlClient, Npgsql and Microsoft.Data.Sqlite together. Caching mandates
    StackExchangeRedis.
- Expected: an S1 Mongo or Dapper monolith or an S3 NATS microservice does not carry EF Core, MediatR or SQL Server native
  dependencies.
- Why it matters: the purpose statement (from a small monolith to a distributed system through composable packages), plus
  footprint, license (DEBT-306) and AOT impact.
- How to verify: the Python assets scan in §6 (item 5).
- Recommended correction: IMP-305 (it removes EF from Domain.Specifications) and IMP-314 (a MediatR bridge package, Dapper
  dialects).
- Related: CORRECTNESS-003 / Known Debt "Domain.Specifications -> EF Core". **The debt is wider than listed**: it reaches every
  provider and transport.

### DEBT-312: 22 floating package versions in 7 projects; BUILD-DEPS-001 understates the scope
- Severity: MEDIUM. Evidence: STATIC + EXECUTED (feed nuspecs).
- Observed: floating versions are:
  - `10.0.*`: DependencyInjection.Abstractions ×5, Logging.Abstractions ×5, Hosting.Abstractions ×4, Options ×3,
    DependencyInjection ×2.
  - `FluentValidation 12.*`, `Confluent.Kafka 2.5.*`, `NATS.Net 2.5.*`.

  They span Observability, EDA, EDA.Abstractions, InMemory, Outbox.EF, Kafka and NATS. The packed nuspecs show the drift:
  - EDA family needs DI.Abstractions ≥ 10.0.15, while Persistence.Abstractions and Application pin 10.0.3.
  - EDA resolves FluentValidation 12.2.0, while Application pins 12.1.1.
  - Utilities uses MongoDB.Bson 3.6.0, while Mongo uses 3.9.0.
  - EF uses Hosting.Abstractions 10.0.0, while the others use 10.0.3.

  There is no `Directory.Packages.props` and there are no lock files.
- Expected: reproducible restores (Known Debt "no centralized package versioning").
- Why it matters: the same commit can pack different dependency floors on different days. This interacts with REL-043.
- Recommended correction: IMP-306. Widen BUILD-DEPS-001 to all 22 references.
- Related: BUILD-DEPS-001, Known Debt.

### DEBT-313: Operability gaps: health, telemetry naming, startup validation
- Severity: MEDIUM. Evidence: STATIC.
- Observed:
  - **Health:** the only `IHealthCheck` is `Caching/Observability/HealthChecks/CacheHealthCheck.cs:12`. Nothing registers it
    (`AddHealthChecks` appears nowhere in `src/`). There is no health signal for EF, Mongo or Dapper connectivity, Kafka or NATS
    connection or consumer-loop liveness, or outbox backlog age.
  - **Telemetry names:** `Dsr.Architecture.Application`, `Dsr.Architecture.Observability`, `Dsr.Architecture.Caching`,
    `Dsr.Architecture.Caching.Repository`, `Dsr.Architecture.Infrastructure.EDA` and `Dsr.Architecture.Persistence.Shadow`
    (internal const, `ShadowExecutionChannel.cs:35`). Some names follow the package name and some do not.
  - **Meters:** `CacheTelemetry` (`CacheTelemetry.cs:38-41`) and `ApplicationTelemetry` create `Meter`s directly instead of using
    `IMeterFactory`. An instrument name carries its unit (`cache.operation.duration.ms`).
  - **Spans:** the persistence providers emit no spans of their own.
  - **OpenTelemetry:** there is no public list or helper that registers all sources with OpenTelemetry.
  - **Startup validation:** Caching options have no `IValidateOptions`/`ValidateOnStart`. EF, Mongo, Dapper, Kafka, NATS and
    EDA do have them.
- Expected: §D.1 observability signals; S3/S6 need health and correlated traces.
- Recommended correction: IMP-308, IMP-309.
- Related: this extends REL-034 ("no health signal") from the NATS/Kafka loops to the whole framework. TESTING-OBSERVABILITY-001.

### DEBT-314: Mongo outbox claims without a lease, so a crash after claiming strands messages forever
- Severity: HIGH. Evidence: STATIC.
- Location: `Mongo/Outbox/MongoOutboxRepository.cs:53-80`; `Mongo/Outbox/OutboxDispatcher.cs:122-123`.
- Observed: `GetPendingAsync` atomically flips `Pending -> InProgress` (`FindOneAndUpdate`, one message per round trip). Its filter
  selects only `Status == Pending`. Nothing ever returns an `InProgress` row whose `LastAttemptAt` is stale. A process crash or
  kill between claim and mark leaves the message unpublished forever, with no error.
  The backoff is `Math.Pow(BaseRetryDelaySeconds, RetryCount)`, so the option is the exponent base, not a delay (first retry
  after 1 s). The clock is wall time (`DateTime.UtcNow`), not `TimeProvider`.
- Expected: lease or visibility timeout and reclaim (at-least-once).
- Why it matters: S3/S6 silent message loss on any instance restart during dispatch.
- How to verify: Testcontainers Mongo (replica set): insert a message, call `GetPendingAsync`, dispose without marking, run a new
  dispatcher, and assert it is redelivered. Expected: it fails today.
- Recommended correction: inside FS-REL-09-OUTBOX, add a `LeaseUntil` field and reclaim `InProgress && LeaseUntil < now`, plus
  `TimeProvider`.
- Related: this **extends REL-035**, which cites Mongo `OutboxDispatcher.cs` lines but not the claim without a lease in the
  repository. WP-09.

### DEBT-315: TimeProvider adoption is split; 30 wall-clock sites remain in framework code
- Severity: LOW. Evidence: STATIC.
- Observed: EDA, Outbox.EF, InMemory and NATS inject `TimeProvider`. The rest read `DateTime.UtcNow`/`DateTimeOffset.UtcNow`
  directly:
  - Caching: `InvalidationCoordinator.cs:100`, `MemoryCacheService.cs:68`, `CacheWarmer.cs:45-94`, `InvalidationMessage.cs:52-80`.
  - Mongo: the outbox (above), `MongoWriteRepository.cs:60,96,138`, `MongoEntity.cs:21,31`.
  - Domain: `Entity.cs:19`, `DomainEvent.cs:19`.
  - `IntegrationEvent.cs:21`.
  - EF: `CacheEfficiencyVerifier.cs:77-79`, `MigrationValidationStrategy.cs:72`.
  - `KafkaDeadLetterWriter.cs:213`.
- Why it matters: outbox backoff, cache expiry and invalidation ordering cannot be tested deterministically (S3/S4).
- Recommended correction: IMP-312.
- Related: TESTING-DETERMINISM-001.

### DEBT-316: AOT and trimming claims and reflection hot spots
- Severity: LOW. Evidence: STATIC.
- Observed:
  - Only Application declares `<IsTrimmable>true</IsTrimmable>` (`Application.csproj:9`), and nothing declares
    `IsAotCompatible`. Application's composition relies on MediatR `RegisterServicesFromAssemblies` and FluentValidation
    `AddValidatorsFromAssemblies` (assembly scanning), and it suppresses IL2070 in `OutcomeResponseFactory.cs:49-53`.
  - Reflection or dynamic code elsewhere:
    - Mongo `IndexInitializer.cs:205-212` (`GetEntryAssembly().GetTypes()`).
    - Caching `CacheWarmer.cs:132-142` (`MakeGenericMethod`+`Invoke`) and `CacheVersionProvider.cs:55`.
    - Dapper `DependencyInjection.cs:44` (`Activator.CreateInstance(TContext, string)`, a constructor convention that is not
      declared in any signature).
    - Dapper `DapperErrorTranslator.cs:68` (`GetProperty("Number")`, the same pattern as FS-ARCH-C-02, but unflagged because
      the FF-002 scanner `architecture-gates.yml:161-173` covers EF only).
    - `Utilities.cs` (`Activator`, `dynamic`).
  - `IReadRepository.ListDynamicAsync` returns `dynamic`.
- Why it matters: .NET 10 Native AOT and trimmed containers (S3/S6). The `IsTrimmable` flag claims more than the package's
  composition delivers.
- Recommended correction: remove `IsTrimmable` until a trim analysis with a consumer passes, or annotate `AddDsrApplication`
  with `[RequiresUnreferencedCode]`. Widen FF-002 to all `src/`.
- Related: FS-ARCH-C-02/03.

### DEBT-317: Per-call expression compilation on read paths; no benchmark harness exists
- Severity: LOW. Evidence: STATIC (no BenchmarkDotNet project exists in the repository, so this is not measured).
- Observed:
  - `Specification.IsSatisfiedBy` compiles `Criteria` on every call (`Domain.Specifications/Specification.cs:84`).
  - Dapper projection runs `SELECT *` then `projection.Compile()` per call and projects in memory
    (`DapperSpecificationEvaluator.cs:50-52`).
  - Mongo HAVING values use `Expression.Lambda(...).Compile().DynamicInvoke()` per value (`ExpressionHelper.cs:94`).
  - `LoggingBehavior.cs:37` interpolates the span name per call (bounded cardinality, minor).
  - A grep for `BenchmarkDotNet` in any csproj finds nothing, while hot-path-optimizer and `Directory.Build.props` (CA1848
    note) require BenchmarkDotNet evidence.
- Why it matters: S4. It also means no performance claim in README or Wiki can be evidence-backed today (§R.4).
- Recommended correction: IMP-313. Cache the compiled `Criteria` lazily per spec instance.
- Related: SIMPLIFICATION-002, REL-040 (sync I/O; not re-reported).

### DEBT-318: Public-surface hygiene (naming, Forbidden §F.7/§F.8, leaked internals)
- Severity: LOW. Evidence: STATIC.
- Observed:
  - Typo `Conect`/`ConectAsync` in 8 public methods (`WebUtilities.cs:22-209`).
  - §F.8 type names: `Utilities`, `WebUtilities`, Mongo `ExpressionHelper`, Caching `CacheProfileManager`/`ICacheProfileManager`.
  - Nine public static translator and builder classes in Mongo (`Query/Translators/*`, `Specifications/Mongo*Builder`).
  - EF exposes `ExpressionFingerprintVisitor`, `ExpressionStructuralHasher`, `CompiledQueryFactory`, `AnalyticsQueryBuilder`,
    `CompiledQueryCache` and `BoundedCompiledQueryCache` publicly.
  - TryCatch's `Try(this object …)` extensions appear on every type, in namespace `Dsr.Architecture.Utilities.TryCatch`, which
    does not match the package.
  - EventSourcing types live in the `Dsr.Architecture.Domain.*` namespaces.
  - §F.7 boolean parameters: `ConsumerMappingBuilder.RequiresOrdering(bool required = true)` (`:48`),
    `NatsSubjectRuleSet(int, bool asciiOnly)` (`:47`), `MigrationValidationStrategy(…, bool failOnMismatch = true)` (`:34`),
    `ValidationCollector.Ensure(bool, string)`.
  - Unpublished packages make most of this free to fix before first release.
- Recommended correction: a 2.0 surface-cleanup FeatureSpec for the unpublished packages (EDA family, Caching, Observability,
  EventSourcing) with internalization. Keep the published ones on the deprecation pipeline.

### DEBT-319: `KafkaConsumerHost.Dispose` blocks sync-over-async with no timeout
- Severity: LOW. Evidence: STATIC. Location: `KafkaConsumerHost.cs:155-158`
  (`StopAsync(CancellationToken.None).GetAwaiter().GetResult()`).
- Observed: §F.2. If the poll loop is stuck, the `Dispose` during host shutdown waits unboundedly on a thread-pool thread.
- Recommended correction: implement `IAsyncDisposable` and bound the wait. Related: extends REL-034 (hosted loops), UNIFICATION-003.

### DEBT-320: The FS-ARCH-C draft is stale against WorkPackages
- Severity: LOW. Evidence: STATIC.
- Observed: `docs/Claude/featurespecs/FS-ARCH-C.json` still carries C-02 acceptance criteria, but WorkPackages.md:168 absorbed
  C-02 into WP-05.
  The C-01 scope is accurate: exactly four Application files (`IEventPublisher.cs`, `IMessageContext.cs`, `MessageEnvelope.cs`,
  `IIntegrationEventHandler.cs`) use only `IIntegrationEvent` from EDA.Abstractions.
  The CI comment's list "(IEventPublisher, IMessageContext, MessageEnvelope, IIntegrationEventHandler)" matches.
- Recommended correction: update the JSON (C-02 moved) before FS-ARCH-C starts (deadline 2027-01-15). See IMP-303 for C-01.

### Improvement proposals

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

## 3. Actual dependency graph (src, commit 7ae88d4)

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

### Known Architectural Debt list (§J): accuracy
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

## 4. Package decomposition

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

## 5. Facts, opinions and recommendations

**Facts** (EXECUTED or STATIC above):
- CI misses PackageReference edges (EXECUTED).
- Providers consume published net9 TryCatch and Utilities with Newtonsoft (assets plus nuget.org nuspecs).
- Mongo version shadowing and persisted `Validator` (EXECUTED).
- Provider `Client` throws instead of returning a failure (EXECUTED).
- MediatR 14 RPL-1.5 license (EXECUTED).
- No XML docs in any package (EXECUTED).
- 22 floating versions; one unregistered health check; no benchmarks; only EF supports the typed aggregation API (STATIC).

**Architectural opinions:**
- The Cardinal Rule 1 chain is sound but incomplete. It has no slot for messaging contracts, which is why C-01 looks like a
  violation.
- The mandatory base class costs more in provider special-casing than it saves.
- The framework has accumulated parallel designs (outbox, resilience, unit-of-work naming) faster than the "two minor versions"
  rule can retire them.
- MediatR should be a decision, not a default.

**Strategic recommendations**, ordered by value per cost:
1. IMP-302 + IMP-301 (cheap; they make REL-043's "must bump" real and make the governance claim true).
2. IMP-307 (cheap; directly serves the AI-agent half of the purpose).
3. IMP-310 (an ADR before 2.0 freezes the Application surface).
4. IMP-305 before any `error:true` on `IAnalyticsSpecification`.
5. IMP-304 as a recovery ADR (it fits §R.6).
6. DEBT-314 inside WP-09.
7. IMP-306, IMP-308, IMP-309, IMP-313.

New REL candidates for the maintainer: DEBT-304 (domain version not effective under Mongo), DEBT-305 (Provider `Client` Outcome
contract and NRE), DEBT-314 (Mongo outbox stranded claims, or fold into REL-035), DEBT-310 (pipeline order, if classified as a
defect).

## 6. Executed

1. `curl -s https://api.nuget.org/v3-flatcontainer/dsr.architecture.<id>/index.json` for 17 ids.
   - Published: TryCatch 1.0.0; Utilities 1.0.0–1.0.5; Provider 1.0.0–1.0.4; Domain 1.0.0–1.0.6; Domain.Specifications
     1.0.0–1.0.5; Persistence.Abstractions 1.0.0–1.0.7; Application 1.0.0-build.1–1.0.5; EF 1.0.0–1.0.5; Mongo 1.0.0–1.0.7.
   - Never published: Result, Dapper, EDA, EDA.Abstractions, Observability, Api, Caching, EventSourcing.
2. `curl -s …/<id>/<ver>/<id>.nuspec` for the published packages.
   - TryCatch 1.0.0: net9.0, Newtonsoft.Json 13.0.3. Utilities 1.0.5: net9.0, MongoDB.Bson 2.25.0 and Newtonsoft.Json 13.0.3.
   - Provider 1.0.4: net9.0, Domain 1.0.1 and Utilities 1.0.5. Domain 1.0.6: no dependencies.
   - Mongo 1.0.7: net9.0, `Dsr.Architecture.Infrastructure.Persistence` 1.0.8.
3. `unzip -p feed/*.nupkg '*.nuspec'` (Dsr and floating dependencies).
   - Local Domain 1.0.6 depends on Result 1.0.0 (same version as published, different content, consistent with REL-043).
   - EDA family needs DI.Abstractions ≥ 10.0.15. Kafka resolves Confluent.Kafka 2.5.3 and NATS resolves NATS.Net 2.5.16.
4. A Python scan of `src/*/obj/project.assets.json`:
   - TryCatch/1.0.0 resolves to Newtonsoft 13.0.3 in EF, Mongo and Dapper.
   - Provider resolves Utilities/1.0.5 as a *package*, with Bson 2.25.0 and Newtonsoft.
5. The same assets scan for EF Core, MediatR, FluentValidation and Newtonsoft per package. Results as in DEBT-311.
6. CI job mutation (`verify/R3-arch/cijob`): extracted `ci.yml` "Validate dependency graph" into `job.sh`, ran it on copied
   csproj files.
   - Baseline: "ALL CHECKS PASSED".
   - After injecting 3 outward edges: still "ALL CHECKS PASSED".
7. `verify/R3-arch/provider-client`: `dotnet run -c Release` (Provider 1.0.4 from the feed, local TCP server returning 500).
   - Output: `T1 500 -> threw System.Exception: StatusCode: 500, Message: {"error":"boom"}`.
   - Output: `T2 HttpClient property null? False … T2 null client -> threw System.NullReferenceException`.
8. `verify/R3-arch/mongo-entity`: `dotnet run -c Release` (Mongo 1.1.0 from the feed).
   - Output: `MongoEntity.Version=1 AggregateRoot.Version=2 IAggregateRoot.Version=1`.
   - The BSON document contains `"validator" : { }` and both `createDate`/`createdAt`.
   - `MongoEntity<Guid>` throws `BsonSerializationException`.
   - A first run without `EnsureConfigured` threw the duplicate `_id` exception for Guid.
9. `unzip -p nuget-cache/mediatr/14.0.0/*.nupkg LICENSE.md` and the nuspec: RPL-1.5 or Lucky Penny commercial license,
   `requireLicenseAcceptance=true`.
10. `unzip -l` for all 22 feed packages: xmldoc=0 in all; README missing in 8; no pdb.
11. Read-only greps and reads across `src/`, `.github/workflows/{ci,architecture-gates}.yml`, `docs/Refactors/Reliability/*`,
    `ARCHITECTURE_BACKLOG.md`, `DEPRECATIONS.md`, `docs/Releases/2.0/RELEASE-NOTES.md` and `docs/Claude/featurespecs/FS-ARCH-C.json`.
    No `dotnet` command ran in the repository.

Containers: I started none.
- Mid-review `docker ps` showed 4 containers that were not mine: postgres:16-alpine, redis:7-alpine,
  confluentinc/cp-kafka:7.6.1 and testcontainers/ryuk:0.12.0. They were created seconds before the check by the concurrent test
  run.
- Final `docker ps --format '{{.Names}}'`: empty (no running containers).
