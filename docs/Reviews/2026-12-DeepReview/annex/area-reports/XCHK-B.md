# XCHK-B — Adversarial cross-check of claims B1–B14

Commit 7ae88d4 (branch `review/deep-2026-12`), 2026-12-02. Repo was only read: no edits, no `dotnet` commands in the repo.
Every repro was written from scratch under `../dsr-deep-review-scratch/verify/XCHK-B/` and consumes the
local-feed packages, which were packed from this commit, through their public API. The one exception is `b1-nugetorg`, which
uses nuget.org packages in its own isolated packages folder. I did not open any other area's verify or report folder.

## Verdict table

| Claim | Verdict | Evidence | Existing REL / doc | My severity |
|---|---|---|---|---|
| B1 Provider `Client.Get<T>`: camelCase gives Success + empty DTO; non-2xx throws bare `System.Exception`; nuget.org 1.0.4 binds via Newtonsoft | **CONFIRMED** (all three parts) | EXECUTED | None. Wider scope for REL-043: the same version number holds different code | CRITICAL (silently wrong results on the default ASP.NET Core JSON casing) |
| B2 `Specification.And/Or` drop the left operand's Includes/OrderBy/Paging/Cardinality; `new Specification().Or(x)` narrows to x | **CONFIRMED** (also `x.Or(all)` narrows to x) | EXECUTED | None | HIGH (the Or-narrowing part gives silently wrong results) |
| B3 DSR0007 flags a dispatcher that uses only `IOutboxWriter` | **CONFIRMED** | EXECUTED | None | HIGH |
| B4 TryCatch runs catch/finally even when try succeeds, or before try finishes | **CONFIRMED, made more precise**: `Catch(Task)` always runs; `Catch(Func<Exception,Task>)` is deferred correctly; `Finally(Task)` (the only finally overload) always starts before `Apply` | EXECUTED | None (REL-049 covers only the Console write) | HIGH for consumers. No framework code uses it. |
| B5 Transient `Entity<TId>` equality, HashSet collapse, hash change after Id assignment | **CONFIRMED** | EXECUTED | None | MEDIUM |
| B6 `UseBoundedCache=true` puts SizeLimit on the app's shared `IMemoryCache` | **CONFIRMED** | EXECUTED | None (REL-010 is a different defect) | MEDIUM |
| B7 Shape keys collide for Include target, Paging values, OrderBy member, projection result type | **CONFIRMED** (all four at key level; Cardinality collides too) | EXECUTED (key generator) + STATIC (impact) | Wider scope for **REL-005** | HIGH (masked today by REL-002/003) |
| B8 CI `dependency-direction` checks only `<ProjectReference>`; providers use TryCatch; nuget.org TryCatch 1.0.0 brings Newtonsoft | **CONFIRMED** on the CI gap, which is wider than claimed. Providers do **not** use TryCatch in code. Newtonsoft is **CONFIRMED** transitive. | EXECUTED (script on a temp copy) + STATIC | CI gap: none. Newtonsoft/unused: already in ResidualRisks.md:150-151 and RootCauses.md:158, which list EF+Dapper only; Mongo also references it | MEDIUM |
| B9 `MongoEntity.Version` hides `AggregateRoot.Version`; `IncrementVersion()` changes a value that is not persisted or used | **CONFIRMED** | EXECUTED (Testcontainers mongo:7.0) | None | MEDIUM |
| B10 Mongo outbox claims without lease: a crash leaves messages InProgress forever | **CONFIRMED** | EXECUTED (Testcontainers mongo:7.0) | None. Turns ContractMatrix §4 "Crash after claim → recovery · Outbox Mongo" from UNVERIFIED to BROKEN | HIGH |
| B11 `CountSpecification`/`SumSpecification` replacements rejected by Mongo and Dapper `GetScalarAsync` with a Validation failure | **CONFIRMED** (EF accepts them, so this is a provider parity break) | EXECUTED (Mongo container, Dapper SQLite through DI) | Not REL-016 (that one is Dapper `CountAsync`) | HIGH |
| B12 `PublishOptions.ScheduledAtUtc`/`TimeToLive` never enforced | **CONFIRMED**: ScheduledAtUtc is dropped completely; TTL only becomes an `ExpiresAtUtc` header that nothing checks | EXECUTED (ScheduledAtUtc/header) + STATIC (TTL enforcement) | None | HIGH (a delayed message goes out immediately with no signal) |
| B13 MediatR 14.0.0 is RPL-1.5 / commercial with requireLicenseAcceptance | **CONFIRMED** (what the files say) | STATIC (package files) | None | HIGH (adoption/supply-chain opinion; no legal conclusion) |
| B14 A fresh consumer of Application 2.0.0 fails restore with NU1605 | **CONFIRMED** (EDA 1.0.5 has the same trap with M.E.DependencyInjection) | EXECUTED | None | HIGH |

No claim was refuted. B4 and B8 are narrowed in their details: the Func catch overload is fine, and the providers do not use TryCatch in code. B7 and B8 are wider than claimed.

---

## B1: Infrastructure.Provider `Client` (local-feed 1.0.4 vs nuget.org 1.0.4)

**Code (STATIC).**
- `src/Dsr.Architecture.Infrastructure.Provider/Client.cs:34-36`: `ConectAsync(...)` then `Outcome<TResponse>.Success(result.MapResponse<TResponse>()!)`. All verbs follow this pattern (`:49-51, :65-67, :80-82, :96-98, :110-112`). No try/catch and no failure path.
- `src/Dsr.Architecture.Utilities/WebUtilities.cs:250-253`: `MapResponse` returns `ValidateContent().ToEntitySimple<T>()` on 2xx, otherwise `throw HttpCallError(response)`.
- `WebUtilities.cs:271-272`: `HttpCallError` returns `new Exception($"StatusCode: …, Message: {body}")`.
- `src/Dsr.Architecture.Utilities/Utilities.cs:899-900`: `ToEntitySimple<T>` calls `JsonSerializer.Deserialize<T>(obj)` with no options, so it is case-sensitive. The `_options` at `:31` are used only for serialization.
- `Provider.csproj:28` takes Utilities as `<PackageReference Version="1.0.5">`. In the local feed this is the Utilities packed from this commit, which uses System.Text.Json.

**Executed** (`verify/XCHK-B/core`, real `HttpListener` server, Client from the local feed):
```
GET /camel:  IsSuccess=True Value=Id=0 Name=null
GET /pascal: IsSuccess=True Value=Id=7 Name=widget
GET /chunked: IsSuccess=True Value=Id=7 Name=widget
GET /fail threw System.Exception: StatusCode: 500,   Message: {"error":"db password=hunter2 leaked"}
```
**nuget.org comparison** (`verify/XCHK-B/b1-nugetorg`, isolated packages folder, nuget.org only; Provider 1.0.4 → Utilities 1.0.5 →
Newtonsoft.Json 13.0.3 + MongoDB.Bson per nuspec):
```
nuget.org Provider 1.0.4 GET /camel:  Content=[Id=7 Name=widget] ResultCode=0 ErrorMessage=null
nuget.org Provider 1.0.4 GET /pascal: Content=[Id=7 Name=widget] ...
nuget.org Provider 1.0.4 GET /fail threw System.Exception: StatusCode: 500,   Message: {"error":"boom"}
```
The nuget.org 1.0.4 `Get<T>` returns `Task<Dsr.Architecture.Domain.Entities.Result<T>>` (found by reflection). The repo's 1.0.4 returns `Task<Outcome<T>>`.

**Facts**
- (a) The camelCase regression is real and new relative to nuget.org: same package id and version, different behavior.
- (b) Both versions throw a bare `System.Exception` with the response body on non-2xx, so the throw is not a regression.
- (c) Local 1.0.4 and nuget.org 1.0.4 are binary-incompatible under the same version number (Result vs Outcome).

**Register:** not covered. (c) widens REL-043 (same-version/different-content), which today names EF/Mongo/Domain only. The same holds for Utilities 1.0.5 (STJ vs Newtonsoft) and TryCatch 1.0.0 (see B8).

**Severity:** CRITICAL. ASP.NET Core serializes camelCase by default, so the most common server returns `Success` with a default DTO (silently wrong result). The throw-on-non-2xx breaks the `Outcome` contract and can leak the server body into exception messages and logs (HIGH on its own).

**Fix:** use `JsonSerializerDefaults.Web` options in `ToEntitySimple` (or in a Provider-local deserializer), and map non-2xx and transport exceptions to `Outcome.Failure` with an HTTP error category. Bump the version so it does not reuse 1.0.4.

## B2: `Specification.And/Or`

**Code.** In `src/Dsr.Architecture.Domain.Specifications/Specification.cs:294-305` (And) and `:312-323` (Or), `newSpec` is created empty. Criteria is combined, or set to `Criteria ?? specification.Criteria` when either side is null (`:300`, `:318`). Then `newSpec.CloneAllWithoutCriteria(specification)` copies only the **right** operand's Includes/IncludeStrings/OrderBy/Take/Skip/SplitQuery and its `SpecCardinality` (`:248-279`). The left operand's metadata is never copied. A null criterion means "all" (`IsSatisfiedBy`, `:79-86`), so `all OR x` should be all, but `Criteria ?? other` returns `x`.

**Executed** (`core`):
```
left: Includes=1 OrderBy=set Skip=5 Take=10 Card=Single
a.And(b): Includes=0 OrderBy=null Skip=null Take=null Card=List
a.Or(b):  Includes=0 OrderBy=null Skip=null Take=null Card=List
all.Or(x).Criteria=o => (o.Amount > 100); IsSatisfiedBy(amount=5)=False  (expected True)
x.Or(all).Criteria=o => (o.Amount > 100); IsSatisfiedBy(amount=5)=False  (expected True)
```
**Additional facts:**
- `x.Or(all)` narrows as well. The claim only mentioned the left side.
- `Cardinality` is always overwritten by the right operand, even when the right one has the default value.

**Register:** none.

**Severity:** HIGH. Losing Paging turns a paged query into an unbounded one (S4), and losing Includes/OrderBy changes the results. The Or-with-"all" narrowing is silently wrong (CRITICAL-class), but only on an edge composition.

**Fix:** a defect fix. Merge both operands' metadata with a defined precedence. Treat a null criterion as `true` in Or (result: null/all) and as identity in And.

## B3: Analyzer DSR0007

**Code.** In `src/Dsr.Architecture.Analyzers/DSR0007_DomainEventDispatcherBoundaryAnalyzer.cs:30-41`, the allow-list has the prefix `"Dsr.Architecture.Application.Abstractions"` with the comment "IOutboxWriter / IDomainEventCollector live here". That is a namespace name, not an assembly name. `IOutboxWriter` and `IDomainEventDispatcher` live in assembly **Dsr.Architecture.Application** (`src/Dsr.Architecture.Application/Abstractions/IOutboxWriter.cs:15`, `IDomainEventDispatcher.cs:9`). `IsAllowedType` (`:133-159`) compares `ContainingAssembly.Name`, so `Dsr.Architecture.Application` is not on the list.

The repo's unit tests miss this. `tests/Dsr.Architecture.Analyzers.Tests/AnalyzerTestHarness.cs:46-47` compiles the stubs and the code under test into a single assembly, `"TestAssembly"`, so the same-assembly allowance at `:148` masks the bug.

**Executed** (`verify/XCHK-B/b3`): the consumer references Application 2.0.0 and Analyzers 1.0.0 from the local feed (plus a direct M.E.DI.Abstractions 10.0.15 to get past B14). It has one class that implements the dispatcher by calling only `writer.WriteAsync(events, ct)`. `dotnet build`:
```
6 Errores
error DSR0007: IDomainEventDispatcher 'OutboxOnlyDispatcher' references disallowed type 'Dsr.Architecture.Application.Abstractions.IOutboxWriter' ...
error DSR0007: ... references disallowed type 'Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher' ...
```
The analyzer even flags the interface it is enforcing.

**Side finding (EXECUTED):** with `using Dsr.Architecture.Application.Abstractions; using Dsr.Architecture.Domain.Events;` you get CS0104, an ambiguous `IDomainEventDispatcher`. Two public interfaces with that name exist: `Domain/Events/IDomainEventDispatcher.cs:10` and `Application/Abstractions/IDomainEventDispatcher.cs:9`. This hurts the AI-usability half of the stated purpose.

**Register:** none.

**Severity:** HIGH. The rule's default severity is Error, so the documented, correct shape fails the consumer build, and the only way out is to suppress the rule. That removes the protection the rule exists for.

**Fix:** allow by assembly `Dsr.Architecture.Application` restricted to the specific symbols (`IOutboxWriter`, `IDomainEventDispatcher`), or compare by symbol. Add a test whose stubs live in a separate referenced compilation.

## B4: TryCatch

**Code.** `src/Dsr.Architecture.TryCatch/TryCatch.cs:16,26` (`Catch`/`Finally` are `Task?` properties). In `TryCatchExtensions.cs`, `Catch(this TryCatch, Task)` (`:94-98`), `Catch<T>(…, Task<T?>)` (`:119-123`) and `Finally(…, Task)` (`:144-161`) store tasks that are already started, since C# evaluates the argument at the call site. `Catch(…, Func<Exception,Task>)` (`:106-110`, `:132-136`) is deferred. No deferred `Finally` overload exists. `Apply` only awaits these tasks (`:49`, `:55`).

**Executed** (`core`, try takes 200 ms and succeeds):
```
Task overloads, try SUCCEEDS:      try:start, catch:start, finally:start, before-Apply, catch:end, try:end
Func catch overload, try SUCCEEDS: try:start, finally:start, before-Apply, finally:end, try:end
```
**Precision:**
- With the Task overload, catch runs to completion on the success path.
- Finally always starts before `Apply()` and here finished **before** try did, so it runs concurrently with try, not after it.
- "Before try" holds for completion. It does not hold for start, because the Try argument is evaluated first.
- The Func catch overload behaves correctly.

**Published:** the nuget.org TryCatch 1.0.0 dll has the same `Catch`/`Finally` Task-property shape (metadata via `strings`), so it is LIKELY affected (not executed).

**Register:** REL-049 covers only `Console.WriteLine`. This defect is new.

**Severity:** HIGH for consumers (compensation or rollback code in `Catch(Task)` runs on success). No framework code calls TryCatch (see B8).

**Fix:** under §R.3 the package cannot be removed. Mark the Task overloads `[Obsolete]` with a removal version and add `Func<Task>` overloads for Catch and Finally.

## B5: `Entity<TId>` equality

**Code.** `src/Dsr.Architecture.Domain/Entities/Entity.cs:91-103` returns `Id?.Equals(other.Id) ?? other.Id == null`, with no transient check, and `:108-109` hashes `(GetType(), Id)` on a mutable `Id` (`:82-86`, public setter). The non-generic base (`:42-57`) behaves the same.

**Executed** (`core`):
```
transient Guid.Empty: e1.Equals(e2)=True
HashSet count after adding 2 distinct transient orders = 1
transient int 0: Equals=True
transient string null: Equals=True
hash changed after Id assignment=True; set2.Contains(e3) after Id assignment=False
```
**Register:** none.

**Severity:** MEDIUM. New child entities or aggregates with store-generated ids (int 0) that are collected in a set or deduplicated collapse into one, a silent loss in memory. An entity whose Id is assigned on save becomes unfindable in hashed collections. It becomes HIGH if child-entity collections are `HashSet`-backed.

**Fix:** treat default `TId` as transient, so transient entities are equal only by reference, and document hash stability. This changes Equals semantics, so it is a contract change (ADR) unless it is framed as a defect against the documented intent.

## B6: `UseBoundedCache` and the application's `IMemoryCache`

**Code.** `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/DependencyInjection.cs:63-66` calls `services.AddMemoryCache(options => options.SizeLimit = 10_000)`. `AddMemoryCache` registers the shared singleton `IMemoryCache` and a global `Configure<MemoryCacheOptions>`. The configure delegate applies no matter which call registered the cache first.

**Executed** (`core`, app calls `AddMemoryCache()` first, then `AddCompiledQueriesPersistence(cfg)` with `FeatureFlags:Persistence:UseBoundedCache=true`):
```
app IMemoryCache.Set threw InvalidOperationException: Cache entry must specify a value for Size when SizeLimit is set.
control (flag off): app IMemoryCache.Set OK
```
The registration order is irrelevant.

**Register:** none. REL-010 is the ValidateOnBuild issue.

**Severity:** MEDIUM. The flag is opt-in and the failure is loud, but turning a persistence flag on breaks unrelated application code at runtime.

**Fix:** give `BoundedCompiledQueryCache` its own private `MemoryCache` instance (or a keyed service) instead of the shared one.

## B7: Compiled-query shape keys

**Code.** In `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/CompiledQueries/Extensions/SpecificationFingerprintShapeKeyGenerator.cs`:
- `:42-46` adds Include **counts** only.
- `:48-52` compares the **method groups** `spec.OrderBy`/`spec.OrderByDescending` to null, so the result is always true. This part is already in REL-005.
- `:54-58` adds `|SKIP`/`|TAKE` flags without values.
- `:78-95` hashes the projection's normalized body, with no result type. `SpecCardinality` is never included.

`CompiledQueryRewriter.cs:108-118` bakes Skip/Take as `Expression.Constant(count)` into the compiled delegate, and `RewriteListQuery` (`:47-81`) applies no Includes at all. `SpecificationEvaluator.cs:117-126, 140-147` uses these keys for `_cache.GetOrAdd`. A projection with a different TProjected but the same key hits `as Func<…> ?? throw InvalidOperationException` (`:143-144`).

**Executed** (`core`, public `GenerateKey` from EF 1.0.5 local feed; criteria `o => o.Name == "n"`):
```
Include target: equal=True ...|INC:1|OB|OBD|NT
Paging values: equal=True  ...|OB|OBD|SKIP|TAKE|NT
OrderBy member: equal=True
OrderBy set vs no OrderBy: equal=True
OrderBy vs OrderByDescending: equal=True
Projection result type (o=>o.Amount int vs o=>(long)o.Amount): equal=True
Projection result type (o=>o.Name string vs o=>(object)o.Name): equal=True
Cardinality Single vs List: equal=True
(control) Projection member Amount vs Other: equal=False
```
**Incidental:** with an `int` literal criterion (`o.Amount > 1`), `GenerateKey` itself throws `InvalidOperationException: The binary operator GreaterThan is not defined for the types 'System.Int32' and 'System.String'`. That matches REL-003 (already registered, so it confirms that entry's scope reaches the key generator).

**Impact:**
- Different page values reuse the first page's baked delegate, which returns the wrong page (STATIC).
- A different projection type throws rather than returning wrong data (STATIC).
- Both are masked today by REL-002/003.

**Register:** this widens **REL-005**, whose entry lists string literals, unary, method-call object, OB/OBD and plan hash, but not include targets, paging values, projection type or cardinality.

**Severity:** HIGH (silent wrong-page data once REL-002/003 are fixed).

## B8: CI `dependency-direction`, TryCatch and Newtonsoft

**Code.** In `.github/workflows/ci.yml:267-344`, every check is `grep '<ProjectReference'`, and only Result, Observability, Domain, Application, EventSourcing and TryCatch are inspected. Domain.Specifications, Persistence.Abstractions, Caching, EF, Mongo, Dapper, EDA*, Provider, Api and Utilities are not inspected at all.

**Executed** (`verify/XCHK-B/b8`): I extracted the job's `run:` block into `dep.sh` and ran it on an rsync copy of `src/**/*.csproj`.
- Unmodified copy: `Dependency direction: ALL CHECKS PASSED`, exit 0.
- I then injected three forbidden edges into the copy:
  - Domain → `<PackageReference Dsr.Architecture.Infrastructure.Persistence.EntityFramework>`
  - TryCatch → `<PackageReference Dsr.Architecture.Application>`
  - Persistence.Abstractions → `<ProjectReference …EntityFramework.csproj>`
- Result: still `ALL CHECKS PASSED`, exit 0.

The gap is wider than claimed: even a ProjectReference that reverses the Rule-1 chain passes when it sits in an unchecked project. The only partial backstop I found is EF fitness test FF-007 (`tests/…EntityFramework.Tests/FitnessFunctions/ArchitecturalFitnessTests.cs:235-250`). It checks only EF → `*Application*` via `GetReferencedAssemblies()`, which lists only assemblies actually used.

**TryCatch use (STATIC).**
- `Infrastructure.Persistence.EntityFramework.csproj:34`, `Mongo.csproj:39` and `Dapper.csproj:41` each have `<PackageReference Include="Dsr.Architecture.TryCatch" Version="1.0.0" />`.
- `grep` for `TryCatch`, `Utilities.TryCatch` and `.Try(` in all three provider trees finds **no usage**. The claim's implied "they use it" is wrong: the reference is dead.
- Mongo also references it, while RootCauses.md:158 and ResidualRisks.md:150 name only EF and Dapper.

**Newtonsoft (EXECUTED + STATIC).**
- The nuget.org `dsr.architecture.trycatch.1.0.0.nupkg` (downloaded to `verify/XCHK-B/nugetorg-dl`) has nuspec group net9.0 → `Newtonsoft.Json 13.0.3`.
- The repo's existing `src/…EntityFramework/obj/project.assets.json` (read only) resolves `Dsr.Architecture.TryCatch/1.0.0 → Newtonsoft.Json 13.0.3` from nuget.org (`~/.nuget/packages/dsr.architecture.trycatch/1.0.0/.nupkg.metadata` source = api.nuget.org). So the repo build of EF pulls Newtonsoft transitively (§F.3).
- The nuget.org TryCatch dll itself contains no Newtonsoft symbol (`strings`), so the dependency is unused.
- The local-feed TryCatch 1.0.0, packed from this commit, has **no** dependencies. That is another same-version/different-content pair (REL-043 scope).
- The `forbidden-patterns` job (`ci.yml:~428`) greps only `*.cs` for `Newtonsoft.Json`, so it cannot see this transitive dependency either.

**Nuance:** EF → TryCatch is not itself a Rule-1 inversion, because TryCatch is a leaf. The real problems are the CI blind spot and the §F.3 transitive dependency.

**Register:** the Newtonsoft/unused part is in ResidualRisks.md §7 (not REL). The CI gap is new.

**Severity:** MEDIUM. It is a governance gap with no runtime effect. Fix: parse every `src/*/*.csproj` (ProjectReference + `PackageReference Dsr.*`) against an allow-matrix, and remove the three dead TryCatch references.

## B9: `MongoEntity.Version` shadowing

**Code.**
- `src/Dsr.Architecture.Domain/Aggregates/AggregateRoot.cs:22` defines `int Version { get; protected set; }` and `:49` defines `IncrementVersion() => Version++`.
- `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Abstractions/MongoEntity.cs:51-52` declares `[BsonElement("version")] public new int Version`.
- `Core/MongoDbConfigurator.cs:90-98` unmaps the base `AggregateRoot<ObjectId>.Version`.
- The concurrency filter and increment use `IMongoEntity.Version` (`Repositories/MongoWriteRepository.cs:177, 272, 284`).
- `IMongoEntity<TId>` re-declares `new int Version` (`IMongoEntity.cs:24`). Because of interface re-implementation, `IAggregateRoot.Version` maps to the shadow property.

**Executed** (`verify/XCHK-B/mongo`, mongo:7.0 container, `AddMongoPersistence<Ctx>().AddRepository<ObjectId,Gadget>()` with ValidateOnBuild):
```
after 3x IncrementVersion(): gadget.Version(MongoEntity)=1  ((IAggregateRoot)gadget).Version=1  ((AggregateRoot)gadget).Version=3
stored document: { "_id" : "...", "enable" : true, ..., "validator" : { }, "version" : 1, "createdAt" : ..., "name" : "g" }
Bump()+UpdateAsync: success=True MongoEntity.Version=2 IAggregateRoot.Version=2
```
After three `IncrementVersion()` calls, the persisted and interface-visible version is 1, while the hidden base field is 3 and is not stored. Later increments come only from the repository.

**Side fact:** the `Validator` collector is persisted as `"validator": {}` (relates to the §R.6 rule under review).

**Register:** none.

**Severity:** MEDIUM. Mongo optimistic concurrency still works through the shadow. But the domain API `IncrementVersion()` is silently ignored on Mongo, and it behaves differently on EF (provider divergence, Rule 4).

## B10: Mongo outbox claim without lease

**Code.** In `Persistence.Mongo/Outbox/MongoOutboxRepository.cs:53-80`, the filter is `Status == Pending` only, and the update sets `InProgress` plus `LastAttemptAt`. No predicate ever reclaims `InProgress` with an old `LastAttemptAt`. The only transitions out of InProgress are `MarkCompleted/MarkFailed/MarkDeadLetter` (`:92-191`). `DeleteProcessedAsync` touches only Completed/DeadLetter (`:200-204`). `OutboxDispatcher.cs:61-69` processes a claimed batch one message at a time, so cancellation mid-batch also strands the rest. The mark outcomes are discarded (`:85`, the same pattern as REL-035 for EF).

**Executed** (same container; repository resolved via `ActivatorUtilities` from the DI scope. Direct construction is used only for the repository's semantics: Mongo outbox composition is broken per REL-042):
```
dispatcher A claimed 3 messages, then 'crashes' (no Mark* call)
dispatcher B (new instance, 2 s later) claimed 0 messages
outbox docs: { ..., "status" : 1, "retryCount" : 0, "lastAttemptAt" : {...}, ... }  (x3, status 1 = InProgress)
outbox indexes: { "key" : { "_id" : 1 }, "name" : "_id_" }
```
**Register:** none. ContractMatrix.md §4 row "Crash after claim → recovery after lease", column Outbox · Mongo, says UNVERIFIED. It is now BROKEN (EXECUTED; no lease concept exists).

**Severity:** HIGH. Every process crash or deploy during a batch permanently strands messages with no alarm, which means lost delivery in S3/S6.

**Fix:** add a lease (`LeaseUntil`) and claim `Pending OR (InProgress AND LeaseUntil < now)`, as the EF `IOutboxStore.LeasePendingAsync(batch, leaseDuration)` contract already does.

## B11: Analytics replacements rejected by Mongo and Dapper

**Code.**
- `IAnalyticsSpecification` and `AnalyticsSpecification` are `[Obsolete]` and point to `CountSpecification`/`SumSpecification`/`IGroupedAnalyticsSpecification` (`Domain.Specifications/Interfaces/IAnalyticsSpecification.cs:12`, `AnalyticsSpecification.cs:13`).
- The replacements implement `IAggregationSpecification` (`Aggregations/CountSpecification.cs`) and do not implement `IAnalyticsSpecification`.
- Mongo `Repositories/MongoReadRepository.cs:201-207` and Dapper `DapperReadRepository.cs:172-178` both reject anything that is not `IAnalyticsSpecification`. The Dapper file is at the project root, not `Repositories/` as the claim said; the line numbers match.
- EF accepts `IAggregationSpecification` (`Evaluators/SpecificationEvaluator.cs:189`, `AutoCompiledSpecificationExecutor.cs:173`).

**Executed:**
- Mongo (`mongo` project, container): `GetScalarAsync<int>(CountSpecification): success=False errors=Validation:Scalar operation requires an analytics specification.` The control `CountAsync(same spec)` succeeded with value 1.
- Dapper (`verify/XCHK-B/dapper`, `AddDapperPersistence<SqliteDapperDbContext>(Sqlite in-memory).AddRepository<Guid,Widget>()`, resolved through DI):
  ```
  Dapper GetScalarAsync<int>(CountSpecification): success=False errors=Validation:Specification must be IAnalyticsSpecification.
  Dapper GetScalarAsync<decimal>(SumSpecification): success=False errors=Validation:Specification must be IAnalyticsSpecification.
  ```
**Additional fact:** the replacements' `ExecuteAsync(IQueryable)` calls EF Core `CountAsync`/`SumAsync`, so they are EF-only by construction, and Domain.Specifications depends on EF Core (known debt).

**Register:** not covered. REL-016 is Dapper `CountAsync` with ordinary specs. This falls under the "three coexisting analytics APIs" debt.

**Severity:** HIGH. The deprecation steers users onto an API that fails on 2 of 3 providers, which breaks Cardinal Rules 4 and 5 (a deprecation pipeline needs a working replacement).

## B12: `PublishOptions.ScheduledAtUtc` / `TimeToLive`

**Code.**
- `EDA.Abstractions/Bus/PublishOptions.cs:9-16` documents "UTC time at which the broker should release the message" and "Discard the message if not delivered within this window".
- `grep ScheduledAtUtc` over `src/` finds only the declaration: nothing reads it.
- `TimeToLive` is read once, in `EDA/Bus/EnvelopeFactory.cs:53-55`, which sets `Headers.ExpiresAtUtc` (`:68`).
- `ExpiresAtUtc` is read only by the Kafka/NATS header mappers (`KafkaMessageMapper.cs:131-132,222-223`, `NatsMessageMapper.cs:78-80,223`) to copy it to or from wire headers.
- No consumer pipeline, outbox dispatcher or InMemory code checks it. `IOutboxStore` has no available-at field (`IOutboxStore.cs:15-22`).

**Executed** (`verify/XCHK-B/b12`, `AddEda("default", …AddOutbox<RecordingOutbox>())` + an `IEventContextAccessor` workaround for REL-036; publish with `ScheduledAtUtc=now+1h, TTL=30s`):
```
PublishAsync(ScheduledAtUtc=+1h, TTL=30s): success=True
  header EnqueuedAtUtc = 2/12/2026 14:51:44
  header ExpiresAtUtc  = 2/12/2026 14:52:14
  any header equals scheduled time? False
```
The scheduled time is lost before the outbox, and the envelope is enqueued immediately and reported as Success.

**Register:** none.

**Severity:** HIGH. The public option is silently ignored: a "deliver in 1 h" message goes out at once (S6 scheduling). The TTL part is MEDIUM.

**Fix:** reject non-null `ScheduledAtUtc`/`TimeToLive` with a Validation failure until they are implemented (a defect fix), or implement them through an outbox `AvailableAtUtc` and consumer-side expiry.

## B13: MediatR 14.0.0 license (files only)

**Source:** `../dsr-deep-review-scratch/nuget-cache/mediatr/14.0.0/`; `.nupkg.metadata` gives the source as api.nuget.org.

**What the files say:**
- `mediatr.nuspec`: `<requireLicenseAcceptance>true</requireLicenseAcceptance>`, `<license type="file">LICENSE.md</license>`, `<projectUrl>https://mediatr.io/</projectUrl>`.
- `LICENSE.md` says that, by accessing Lucky Penny Software code, the license to the source and/or binaries "is governed by the Reciprocal Public License 1.5 (RPL1.5)" (https://opensource.org/license/rpl-1-5/). If you do not wish to release your source under those terms, you "may use … under the License Agreement described here: https://luckypennysoftware.com/license".
- `README.md:91-113` describes setting `cfg.LicenseKey`, says a license warning is logged under the category `LuckyPennySoftware.MediatR.License`, and points to mediatr.io for a key.

**Usage in the repo:** `src/Dsr.Architecture.Application.csproj:48` and `Infrastructure.EDA.csproj:29` reference MediatR 14.0.0. There is no `LicenseKey` anywhere in `src/` (grep). The Application 2.0.0 nuspec (local feed) has a `MediatR 14.0.0` dependency.

**Statement:** the files say RPL-1.5 or a separate commercial license agreement, and the package requires license acceptance. They do not say MIT. No legal conclusion is drawn.

**Register:** none.

**Severity (opinion):** HIGH as an adoption and supply-chain risk for an MIT framework whose consumers inherit the dependency.

## B14: NU1605 for a fresh Application 2.0.0 consumer

**Executed** (`verify/XCHK-B/b14`, a net10.0 console app with a single `PackageReference Dsr.Architecture.Application 2.0.0`, local feed):
```
error NU1605: Advertencia como error: Degradación del paquete detectada: Microsoft.Extensions.DependencyInjection.Abstractions de 10.0.15 a 10.0.3.
 b14 -> Dsr.Architecture.Application 2.0.0 -> Dsr.Architecture.Infrastructure.EDA.Abstractions 1.0.0 -> Microsoft.Extensions.DependencyInjection.Abstractions (>= 10.0.15)
 b14 -> Dsr.Architecture.Application 2.0.0 -> Microsoft.Extensions.DependencyInjection.Abstractions (>= 10.0.3)
```
**Root cause (STATIC):**
- `Application.csproj:49` pins `10.0.3`.
- `EDA.Abstractions.csproj:22`, `EDA.csproj:31`, `EDA.Providers.Kafka.csproj:32`, `NATS.csproj:38` and `Observability.csproj:26` use the floating `10.0.*`. At pack time that resolved to 10.0.15 and was baked in as `>= 10.0.15`.

So package metadata depends on when the package was packed, which is non-deterministic.

**Same class (EXECUTED in `b12`):** `Infrastructure.EDA 1.0.5 -> Microsoft.Extensions.DependencyInjection (>= 10.0.15)` triggers NU1605 against a consumer's 10.0.3 `Microsoft.Extensions.DependencyInjection`. Workaround: a direct reference to 10.0.15.

**Register:** none. The known debt "No centralized package versioning" is the root.

**Severity:** HIGH. The core 2.0 package does not restore out of the box.

**Fix:** pin every M.E.* version centrally (`Directory.Packages.props`) and ban floating versions in `src/`.

---

## Facts, opinions, recommendations

**Facts (executed on this commit):**
- The behaviors in B1–B7 and B9–B14 reproduce exactly as listed above.
- B8's CI script passes three injected forbidden edges.
- The three persistence providers reference TryCatch but never use it.
- Three same-version/different-content pairs exist between the local feed and nuget.org: Provider 1.0.4 (`Outcome` vs `Result`, STJ vs Newtonsoft behavior), Utilities 1.0.5 (STJ vs Newtonsoft dependency) and TryCatch 1.0.0 (no dependencies vs Newtonsoft).

**Architectural opinions:**
- B3, B11 and B12 share a pattern: an advertised replacement or option exists in the public surface but its enforcement or implementation path does not.
- These are worse for AI-agent consumers than missing features, because an agent follows the documented path.
- B2 and B5 are Domain-level correctness issues that sit upstream of every provider.

**Recommendations (proposals only):**
- Register B1, B2, B3, B4, B6, B9, B10, B11, B12 and B14 as new REL entries.
- Extend REL-005 with the B7 cases and REL-043 with the three package pairs above.
- Turn the B8 CI gap into an RG-style governance item.
- Mark the Mongo cell of ContractMatrix §4 "Crash after claim" as BROKEN.
- B1 needs a new Provider version number, never 1.0.4 again.

## Executed (commands and results)

All under `../dsr-deep-review-scratch/verify/XCHK-B/`, with `nuget.config` derived from `consumer/nuget.config` (absolute paths).

1. `b14: dotnet restore`: NU1605 error (quoted above).
2. `core: dotnet restore`: OK. `dotnet run`: outputs for B1, B2, B4, B5, B6 and B7 quoted above. The first B7 run threw the REL-003-class `InvalidOperationException` on an int literal; the rerun used a string criterion.
3. `b3: dotnet build --no-incremental`: 6 × `error DSR0007` (first attempt: CS0104 ambiguous `IDomainEventDispatcher`).
4. `mongo: dotnet run` (Testcontainers `mongo:7.0`): B9, B10 and B11 outputs quoted above. Run twice (the second run only reformatted the outbox dump). The container was deleted by Testcontainers each time.
5. `dapper` (`b11dapper.csproj`; the first name collided with the Dapper package id, NU1108): `dotnet run`: two Validation failures.
6. `b12: dotnet run`: the first run failed with NU1605 (M.E.DependencyInjection 10.0.15 vs 10.0.3); after bumping it to 10.0.15, the header dump is quoted above.
7. `nugetorg-dl`: `curl` of the nuget.org TryCatch 1.0.0, Provider 1.0.4 and Utilities 1.0.5 nupkgs, unzipped into `x-*`. Nuspec dependencies: TryCatch → Newtonsoft.Json 13.0.3; Provider → Domain 1.0.1 + Utilities 1.0.5; Utilities → MongoDB.Bson 2.25.0 + Newtonsoft.Json 13.0.3. Flat-container index: TryCatch {1.0.0}, Provider {1.0.0–1.0.4}, Utilities {1.0.0–1.0.5}.
8. `b1-nugetorg` (isolated `packages/`, nuget.org only): reflection showed `Client.Get -> Task<Result<T>>`. The run output is quoted above (camelCase binds).
9. `b8: python3 -I` extracted the CI `run:` block into `dep.sh`; `rsync` copied the csprojs. `bash ../dep.sh` gave PASSED (exit 0) before and after injecting three forbidden edges.
10. Read-only checks: `python3 -I` over `src/…EntityFramework/obj/project.assets.json` (TryCatch 1.0.0 → Newtonsoft 13.0.3), plus `~/.nuget/packages/dsr.architecture.trycatch/1.0.0/.nupkg.metadata` (source nuget.org).

## docker ps (end of run)

```
$ docker ps
CONTAINER ID   IMAGE     COMMAND   CREATED   STATUS    PORTS     NAMES
$ docker ps -a --filter label=xchk-b=1
CONTAINER ID   IMAGE     COMMAND   CREATED   STATUS    PORTS     NAMES
```
