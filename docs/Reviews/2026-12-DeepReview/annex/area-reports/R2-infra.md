# R2-infra: defect hunt (EventSourcing, Provider/Utilities, TryCatch, Analyzers, Domain, Domain.Specifications, EF compiled queries)

Commit 7ae88d4, branch `review/deep-2026-12`, 2026-12-02. Read-only on the repo. Verification projects live under
`../dsr-deep-review-scratch/verify/R2-infra/` and consume the packages packed from this commit
(local feed), except `published/` and `published-spec/`, which consume nuget.org only, with an isolated package folder.

Baseline read first: DefectRegister.md (index table; REL-002..005, 011, 040, 043, 047..050 in full), ResidualRisks.md.
Nothing below re-reports a registered REL. Where a finding touches a REL, it says what is new.

## Findings (ranked by severity)

### CAND-201: Provider `Client` returns Success with an empty DTO for camelCase JSON (unreleased regression)
- **Severity:** CRITICAL (silently wrong results reported as success). **Evidence:** EXECUTED (this commit and nuget.org).
- **Location:** `src/Dsr.Architecture.Utilities/Utilities.cs` `ToEntitySimple<T>` / `ToEntityListSimple<T>` (`JsonSerializer.Deserialize<T>(obj)` with default options), reached from `WebUtilities.MapResponse<T>` (`WebUtilities.cs:250-253`) and every `Client` method (`src/Dsr.Architecture.Infrastructure.Provider/Client.cs:36,51,67,82,98,112`).
- **Observed:** a stub server returns `{"id":7,"name":"widget"}`, the ASP.NET Core default casing. `Client.Get<Dto>` returns `IsSuccess=True Id=0 Name=null`. Default System.Text.Json options are case-sensitive, so no property binds and no error is raised.
- **Published comparison (EXECUTED):** nuget.org Provider 1.0.4 + Utilities 1.0.5 (net9.0, Newtonsoft.Json) return `Content=Dto(Id=7,Name=widget)` for the same response. The regression came in with commit `7f9013a` (Newtonsoft removed from Utilities). The csproj version stayed at 1.0.5, so the next pack ships different behavior under the same version.
- **Expected:** the DTO is populated (Web defaults: `PropertyNameCaseInsensitive`, camelCase), or the call fails. It must never report success with defaults.
- **Why it matters:** S3/S6. Every service-to-service call made through `IClient` against a standard ASP.NET Core API silently gets empty objects. Newtonsoft also coerced `"7"` into `int`, while STJ throws `JsonException`, and that exception escapes the `Outcome` (see CAND-206).
- **How to verify:** `cd verify/R2-infra/core && dotnet run`, check C5. Published: `cd verify/R2-infra/published && dotnet run`.
- **Correction:** use `JsonSerializerOptions(JsonSerializerDefaults.Web)` (a static, cached instance) in `ToEntitySimple`/`ToEntityListSimple` and the request serialization. Add a camelCase round-trip regression test. Bump the Utilities and Provider versions (see CAND-219).
- **Dependencies:** WP-18 (proposed FS-REL-18-UTILITIES-HTTP), which only covers REL-047/048/049. **Published impact:** NO (regression not yet released).

### CAND-202: `Specification.And/Or` drop the left operand's includes, ordering, paging, cardinality and split flag; `Or` with an all-matching side narrows the result
- **Severity:** HIGH (silently wrong result shape on the documented composition path). **Evidence:** EXECUTED (this commit and nuget.org Domain.Specifications 1.0.5).
- **Location:** `src/Dsr.Architecture.Domain.Specifications/Specification.cs:294-305` (`And`), `:312-323` (`Or`), `:248-274` (`CloneAllWithoutCriteria` copies only the argument's shape into the new spec). For null criteria: `:300` and `:318` (`Criteria ?? specification.Criteria`).
- **Observed:**
  - `left` has criteria, `AddInclude`, `OrderBy`, `Paging(0,10)` and `Cardinality(Single)`. `left.And(right)` gives `Includes=0 OrderBy=null Take=null Cardinality=List`. Over 30 rows, the combined spec returns 29 rows instead of a 10-row page.
  - `new Specification()` (null criteria; `IsSatisfiedBy` returns true for every row) `.Or(customer == "B")` yields criteria `o => o.Customer == "B"`, so it rejects customer A. TRUE OR x was turned into x.
  - nuget.org 1.0.5 gives the same results (`Includes=0 OrderBy=null Take=null`, `Or(all,B) matches A: False`).
- **Expected:** the composition merges both operands' shape, or rejects conflicting shapes explicitly. `Or` with a null side stays unrestricted.
- **Why it matters:** S1/S4. The package README shows exactly `activeSpec.And(premiumSpec)` (`Domain.Specifications/README.md:81`), with paging set on the left spec in the example above it. Paging silently disappears (unbounded reads), ordering becomes nondeterministic, includes go missing (null navigations), and `Single` cardinality checks are lost.
- **How to verify:** `verify/R2-infra/core` C1, C1b, C2. `verify/R2-infra/published-spec`.
- **Correction:** build the new spec from both operands: union of includes, left precedence for order/paging, or fail when both define paging. Treat null criteria as `true` in `Or` (the result is null criteria). This is a defect fix under §R.2 only if paired with a regression test. The merge policy for conflicting paging is a design decision.
- **Related:** none registered. **Published impact:** YES.

### CAND-203: DSR0007 reports an error on every real `IDomainEventDispatcher` implementation, including the outbox-only shape it recommends
- **Severity:** HIGH (an Error-severity analyzer breaks the build on the correct pattern). **Evidence:** EXECUTED.
- **Location:** `src/Dsr.Architecture.Analyzers/DSR0007_DomainEventDispatcherBoundaryAnalyzer.cs:15-26` (`AllowedAssemblyPrefixes` contains `"Dsr.Architecture.Application.Abstractions"`, but `IDomainEventDispatcher`, `IOutboxWriter` and `IDomainEventCollector` live in the assembly `Dsr.Architecture.Application`), `:118-144` (`IsAllowedType`).
- **Observed:** a consumer project (`Acme.Orders`, Analyzers 1.0.0 + Application 2.0.0) with `GoodDispatcher(IOutboxWriter outbox) : IDomainEventDispatcher { DispatchAsync => outbox.WriteAsync(...) }` gets 6 `error DSR0007` diagnostics. They point at the interface it implements and at `IOutboxWriter`: "references disallowed type 'Dsr.Architecture.Application.Abstractions.IOutboxWriter'".
- **Masking:** `tests/Dsr.Architecture.Analyzers.Tests/DSR0007Tests.cs` compiles framework stubs inside the same compilation (`AnalyzerTestHarness.cs:48,66+`), and same-assembly types are always allowed (`:133`). The test "Allows_Dispatcher_That_Uses_Only_OutboxWriter" passes for that reason only.
- **Expected:** no diagnostic for the outbox-only dispatcher.
- **Why it matters:** the second half of the stated purpose (AI agents in other repositories). Any consumer that opts into the analyzers cannot implement the dispatcher without suppressing the rule, and then loses the rule entirely.
- **How to verify:** `cd verify/R2-infra/analyzers && dotnet build` (look for `Cases.cs(65,…) error DSR0007`).
- **Correction:** allow types by containing namespace `Dsr.Architecture.Application.Abstractions`, not by assembly name. Add a test that references a real built `Dsr.Architecture.Application` metadata reference instead of in-compilation stubs.
- **Related:** none.

### CAND-204: `TryCatch` runs the catch block on success and the finally block before the try block
- **Severity:** HIGH (contract broken; compensation runs although nothing failed). **Evidence:** EXECUTED (this commit and nuget.org TryCatch 1.0.0).
- **Location:** `src/Dsr.Architecture.TryCatch/TryCatch.cs:11-26,64-84` (`Try`, `Catch`, `Finally` are `Task` values, already running), `TryCatchExtensions.cs:94-161` (`Catch(Task)`, `Finally(Task)`), `:79-86` (`Try(Func<Task<T>>)` invokes the delegate eagerly).
- **Observed:** `Try(Step("try",100)).Catch(Step("catch",0)).Finally(Step("finally",0)).Apply()` records the order `catch-compensation,finally,try`. The published 1.0.0 gives `catch,finally,try`. A catch task that faults when Try succeeds is never awaited, so its exception goes unobserved.
- **Expected:** catch runs only on failure; finally runs after try/catch.
- **Why it matters:** a consumer using `.Catch(RollbackAsync())` rolls back on every successful call. No framework `src/` code uses TryCatch (ResidualRisks §7), but it is a published standalone package.
- **How to verify:** `verify/R2-infra/core` C3; `verify/R2-infra/published`.
- **Correction:** the API needs `Func<Task>`/`Func<Exception,Task>` parameters (a contract change, ADR, §R.2). Alternatively mark the `Task` overloads `[Obsolete]` with a removal version (Cardinal Rule 5). §R.3 forbids removing the package.
- **Related:** REL-049 covers only the `Console.WriteLine`. Its TryCatch part is now EXECUTED: C4 captured 329 bytes of exception text on stdout. **Published impact:** YES.

### CAND-205: Entity equality treats transient entities as equal, and the hash changes when the Id is assigned
- **Severity:** HIGH (silent loss of child entities in `HashSet`-backed collections). **Evidence:** EXECUTED (this commit and nuget.org Domain 1.0.6).
- **Location:** `src/Dsr.Architecture.Domain/Entities/Entity.cs:42-57` and `:91-109`. Equality is `Id?.Equals(other.Id)` with no transient check. `GetHashCode` is `HashCode.Combine(GetType(), Id)` over a public mutable `Id` (`:25`, `:82-86`).
- **Observed:** two `new Order(Guid.Empty)` are `Equals == true`, and `HashSet` keeps 1 of 2. An entity added to a `HashSet` and then given an Id is no longer found (`Contains == false`). Published Domain 1.0.6: `transient Equals: True`.
- **Expected:** entities with a default Id are equal only by reference. Hash stability is documented or enforced (Id is immutable once set).
- **Why it matters:** S1/S2. An aggregate whose child collection is a `HashSet<OrderLine>` (or `Distinct()`, or dictionary keys) of new lines with DB-generated ids (`int` 0, unassigned Guid) keeps only one line, and the others are silently not persisted.
- **How to verify:** `verify/R2-infra/core` C11, C11b.
- **Correction:** `if (IsTransient() || other.IsTransient()) return ReferenceEquals(this, other);` where `IsTransient = EqualityComparer<TId>.Default.Equals(Id, default)`. This changes equality semantics (§B.3: L3, so ADR, unless classified as a defect fix with the maintainer).
- **Related:** none. **Published impact:** YES.

### CAND-206: Provider `Client` fails by throwing a bare `System.Exception` with the full response body; constructor fallbacks are dead
- **Severity:** HIGH (the failure path violates the `Task<Outcome<T>>` contract; the response body is copied into exception messages). **Evidence:** EXECUTED (this commit; the 404 behavior also on nuget.org 1.0.4).
- **Location:**
  - `WebUtilities.cs:250-253,271-272` (`MapResponse` throws `new Exception($"StatusCode: …, Message: {body}")`).
  - `Client.cs:36,51,…` (always `Outcome.Success(...!)`, no try/catch, no status mapping, no CancellationToken on `IClient`).
  - `Client.cs:23` (the `HttpClient` property's fallback `new HttpClient{BaseAddress}` is never used: every method passes the primary-constructor parameter `httpClient`).
  - `baseAddress` is ignored whenever a client is given.
- **Observed:**
  - 404 → `threw System.Exception: StatusCode: 404, Message: {"error":"nope","secret":"token-abc"}`.
  - `new Client(null!, url).Get` → `NullReferenceException`.
  - `new Client(new HttpClient(), url).Get` → `InvalidOperationException: An invalid request URI was provided…`.
  - Network errors, timeouts (`TaskCanceledException`) and `JsonException` also escape as exceptions.
- **Expected:** non-success, transport and deserialization failures become `Outcome` failures classified by the catalog (NotFound, transient for 5xx/timeouts). The response body is not copied into exception text. `baseAddress` or the fallback client is honored, or the parameters are removed.
- **Why it matters:** S3/S6. Callers who trust `Outcome` get unhandled exceptions. Bodies that can carry tokens or PII end up in logs. There is no cancellation or timeout control per call.
- **How to verify:** `verify/R2-infra/core` C5c, C6, C6b.
- **Correction:** wrap the I/O in `try/catch` mapping to `Outcome.Failure`. Map status codes to `ErrorCatalog`. Add `CancellationToken` (contract change, ADR). Use the property `HttpClient` (defect fix).
- **Related:** REL-047/048 (headers, lifetime) are different defects. REL-047 is now EXECUTED: a `Client` with base header `Authorization` on a shared `HttpClient` fails its second call with `FormatException: Cannot add value because header 'Authorization' does not support multiple values`, and the shared client keeps `Authorization` for every other user of it. The register status can move from STATIC to REPRODUCES.

### CAND-207: The EventSourcing contracts cannot be implemented against the framework's own aggregate (S5 is unusable through framework types)
- **Severity:** HIGH (an advertised capability cannot work through its documented composition). **Evidence:** STATIC. Not executed because there is no implementation to run; the incompatibility is at the type level.
- **Location:**
  - `src/Dsr.Architecture.EventSourcing/IEventStore.cs:22-43` (stream keyed by `Guid`).
  - `Abstractions/Repositories/IEventSourcedRepository.cs:11-40` (generic `TId`, `T : AggregateRoot<TId>`).
  - `src/Dsr.Architecture.Domain/Aggregates/AggregateRoot.cs:22,43-49` (`Version { get; protected set; }`, `IncrementVersion` protected, a single `DomainEvents` list with no committed/uncommitted split, no `Apply`/`LoadFromHistory`, a constructor that requires an id).
- **Observed (code):**
  - A repository for `AggregateRoot<string>` or `<int>` cannot address `IEventStore`, which takes `Guid` only.
  - A generic repository implementation cannot create `T` (no factory), replay events (no apply hook), or set `Version` after replay (protected setter). Each consumer must invent all of these, or use reflection.
  - `expectedVersion` semantics (new stream = 0 or −1? per stream or per event?) are undocumented, and no concurrency error code exists in `ErrorCatalog` for it.
  - README.md:155,190 lists "Event Sourcing" as a feature. Wiki 10-Maturity says "contracts only", so the docs disagree with each other.
- **Expected:** the contracts form an implementable whole (stream id type aligned with `TId`, a rehydration hook, version ownership), or README states "contracts only".
- **How to verify:** try to write `EventSourcedRepository<T,TId> : IEventSourcedRepository<T,TId>` over `IEventStore` without reflection. It does not compile for non-Guid ids, and `Version` cannot be set.
- **Correction:** ADR (contract change). Under §R.3 the capability stays. Simplification ideas go to `ARCHITECTURE_BACKLOG.md`.
- **Related:** none (no REL covers EventSourcing).

### CAND-208: `AddCompiledQueriesPersistence` with `UseBoundedCache=true` sets a global `SizeLimit` on the application's shared `IMemoryCache`
- **Severity:** HIGH (enabling a framework flag breaks unrelated application and library caching). **Evidence:** EXECUTED.
- **Location:** `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/DependencyInjection.cs:62-79` (`services.AddMemoryCache(options => options.SizeLimit = 10_000)`).
- **Observed:** with `FeatureFlags:Persistence:UseBoundedCache=True`, application code calling `IMemoryCache.Set("app:user:42", value)` throws `InvalidOperationException: Cache entry must specify a value for Size when SizeLimit is set.` With the flag false, the same call succeeds.
- **Expected:** the compiled-query cache uses a private `MemoryCache` instance (or a keyed one) and leaves the shared singleton alone.
- **Why it matters:** S4. The flag is meant to bound memory. Instead, every `IMemoryCache` user in the process (application code, third-party libraries) starts throwing. Also, `BoundedCompiledQueryCache` never calls `CompiledQueryCache.RecordEviction`, and `GetStats().EntryCount` reads `0` on the bounded path (`CompiledQueryCache.cs:95`), so the cache-efficiency telemetry is blind exactly when the bound is on.
- **How to verify:** `cd verify/R2-infra/boundedcache && dotnet run`.
- **Correction:** `new MemoryCache(new MemoryCacheOptions { SizeLimit = … })` owned by `BoundedCompiledQueryCache`, plus eviction callbacks into `RecordEviction`. This is a defect fix.
- **Related:** compiled-query-stability skill; none registered.

### CAND-209: Compiled-query keys collide on more dimensions than REL-005 lists
- **Severity:** HIGH once REL-002/003 are fixed: the first spec's delegate is reused (wrong include set, wrong page, wrong order) or the call fails with `InvalidCastException`. **Evidence:** EXECUTED at key level through the public `SpecificationFingerprintShapeKeyGenerator.GenerateKey`. End to end it is masked by REL-002.
- **Location:** `CompiledQueries/Extensions/SpecificationFingerprintShapeKeyGenerator.cs:30-52` and `:57-73`, consumed at `AutoCompiledSpecificationExecutor.cs:30,38,53,61-63`.
- **Observed (identical keys):**
  - a) `AddInclude(o=>o.Lines)` vs `AddInclude(o=>o.Customer)`: count only (`|INC:1`).
  - b) `Paging(0,10)` vs `Paging(10,10)`: presence only (`|SKIP|TAKE`).
  - c) `OrderBy(o=>o.Qty)` vs `OrderBy(o=>o.Customer)`: no content.
  - d) projections `o => new ProjA{V=o.Customer}` vs `o => new ProjB{W=o.Customer}`: neither the result type nor member-binding names are hashed. The cast at `:63` then throws `InvalidCastException` for the second type.
  - e) `Cardinality(Single)` vs `List`: not in the key.
  - (IncludeStrings are also by count, `:33-34`.)
- **Expected:** the key covers every shape-affecting property and the projection result type. Values baked into the compiled delegate are parameters or part of the key.
- **How to verify:** `verify/R2-infra/core` C13a–e. String literals were used because int literals hit REL-003.
- **Correction:** extend REL-005 rather than open a new entry. Add these cases to the FS-REL-03-EF-QUERY repro list.
- **Related:** REL-005 (wider scope than registered), REL-004.

### CAND-210: The analyzers are wired nowhere; the `WarningsAsErrors` for DSR_RES_001/002 in `src/` is a no-op
- **Severity:** MEDIUM (a governance claim is false; the rules protect nothing). **Evidence:** STATIC (grep) plus a package listing.
- **Location:** `src/Directory.Build.props` (`<WarningsAsErrors>…;DSR_RES_001;DSR_RES_002</WarningsAsErrors>`). No `.csproj`/`.props`/`.targets` outside `tests/Dsr.Architecture.Analyzers.Tests` references `Dsr.Architecture.Analyzers` (`grep -rln Dsr.Architecture.Analyzers` over project files returns only the test csproj). No packed nupkg in the feed declares a dependency on `Dsr.Architecture.Analyzers`, and only the Analyzers nupkg contains `analyzers/`.
- **Observed:** the CLAUDE.md "Commands" statement ("`src/Directory.Build.props` makes `CA2007` … and `DSR_RES_001/002` … errors for all `src/` projects") holds for CA2007 only. The DSR rules never run on framework code. Consumers get them only by adding the package explicitly.
- **Correction:** add `<ProjectReference … OutputItemType="Analyzer" ReferenceOutputAssembly="false"/>` in `src/Directory.Build.props` (after fixing CAND-203 and checking that framework code passes), or correct the claim. Decide whether consumer-facing packages (Result, Application) should carry the analyzer as a dependency.
- **Related:** none.

### CAND-211: Analyzer false negatives (DSR_DOM_001 dead, DSR_RES_002 unreachable, RES_001 bypasses, DSR0005/0007 miss the real broker port)
- **Severity:** MEDIUM. **Evidence:** EXECUTED (`verify/R2-infra/analyzers`, consumer assembly `Acme.Orders`).
- **Location/Observed:**
  - `DSR_DOM_001_DomainExceptionAnalyzer.cs:46-48` matches the literal type name `DomainException`, but `DomainException` is `abstract` (`Domain/Exceptions/DomainException.cs:11`). `throw new OrderRuleException(...)` (a subclass) gets no diagnostic. The rule can only fire on code that does not compile.
  - `DSR_RES_002`: `Error`'s only constructor takes `ErrorCode` (`Result/Error.cs:5-9`) and no implicit conversion exists. `new Error("acme.raw", …)` produces `DSR_RES_002` only together with `CS1503`. It never fires on compiling code.
  - `DSR_RES_001_…cs:59-77` flags `new ErrorCode("dsr.persistence", …)` and `new("dsr.persistence", …)` (controls, EXECUTED). It misses `new ErrorCode { Namespace = "dsr.persistence", Key = … }`, `code with { Namespace = "dsr.persistence" }` and `"DSR.persistence"` (ordinal comparison).
  - `DSR0005…cs:11` checks only `Dsr.Architecture.Application.Abstractions.IEventPublisher`. A pipeline behavior holding and calling `Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus.IEventPublisher` (the actual broker publisher) gets no diagnostic. The control behavior with the Application interface is flagged.
  - `DSR0007…cs:10` targets only `Application.Abstractions.IDomainEventDispatcher`. The duplicate `Dsr.Architecture.Domain.Events.IDomainEventDispatcher` (`Domain/Events/IDomainEventDispatcher.cs`) is never checked: a twin dispatcher calling the EDA bus publisher gets no diagnostic. The `"System"` assembly prefix allows `HttpClient` I/O inside a dispatcher.
  - The package description lists `DSR0003`, which does not exist.
- **Correction:** match by symbol (`InheritsFrom(DomainException)`), cover object initializers and `with` expressions, compare case-insensitively, add the EDA publisher to DSR0005/0007, and retire RES_002 or retarget it at `new ErrorCode(<non-catalog literal>)`. Add tests per case.
- **Related:** CAND-203.

### CAND-212: `ValidationCollector` never resets; one failed validation poisons the aggregate for every later command
- **Severity:** MEDIUM. **Evidence:** EXECUTED.
- **Location:** `src/Dsr.Architecture.Result/Validation/ValidationCollector.cs:5-48` (no `Clear`; `ToOutcome` does not reset), exposed as `AggregateRoot.Validator` (`AggregateRoot.cs:34`, private set).
- **Observed:** `order.SetQty(-1)` fails, then `order.SetQty(5)` also fails (`errors=1 Qty=0`) on the same instance.
- **Why it matters:** retries inside one scope, long-lived or in-memory aggregates (S5 actors, caches) and multi-step handlers fail permanently with stale errors. The collector is also not thread-safe (`ImmutableArray.Builder`).
- **Correction:** reset on `ToOutcome`, or scope the collector per command (`using var v = Validator.Begin()`). This touches a rule under review (§R.6), so it needs an ADR.
- **Related:** §R.6 ("Validator exposed on AggregateRoot").

### CAND-213: Utilities helpers mutate inputs, return aliased "instances" and parse with the current culture
- **Severity:** MEDIUM. **Evidence:** EXECUTED.
- **Location/Observed:**
  - `Utilities.cs` `GetSelectedRandom(this IList<T>)` (`oldList = list; oldList.RemoveAt(n)`): the caller's 5-item list has 3 items after picking 2. On an array-backed `IList<T>` it throws `NotSupportedException`. The array and `IEnumerable` overloads copy first, so the overloads are inconsistent.
  - `GetMultiInstances` returns `Enumerable.Repeat(clone, n)`: one object N times (`ReferenceEquals == True`).
  - `Get<T>`/`Get(Type,…)`, `GetValueOrNull`, `IsNumeric`, `GetDouble/Decimal/…` use `Convert.ChangeType`/`double.Parse` with the current culture and ignore `Utilities.DsrCulture` (default Invariant). Under `es-CO`, `"1.5".Get<decimal>()` gives `15`.
- **Correction:** copy before removing, clone per instance, and pass `DsrCulture` (or invariant) to every conversion. All are defect fixes.
- **Related:** REL-049 (the `CloneParseId` swallow) is separate.

### CAND-214: `TryCatch` swallows cancellation and returns `default`; eager delegate invocation escapes `Apply`
- **Severity:** MEDIUM. **Evidence:** EXECUTED.
- **Location:** `TryCatch.cs:99-110` (`catch (Exception)` includes `OperationCanceledException`; with no handler, the result is `default`), `TryCatchExtensions.cs:79-86` (`func()` is invoked inside `Try`, not inside `Apply`).
- **Observed:** a cancelled token gives `escaped=none value=null`, so the caller cannot tell cancellation from success with null. A `Func<Task<T>>` that throws synchronously throws at `.Try(...)`, outside the try/catch. A throwing lambda is ambiguous between the `Func<T?>` and `Func<Task<T?>>` overloads (CS0121).
- **Correction:** rethrow `OperationCanceledException` when the token is cancelled, and defer delegate invocation into `Apply`. ResidualRisks §7 notes "swallows when no handler" as hygiene; the cancellation and eager-invocation parts are new.

### CAND-215: The EF compiled path drops the CancellationToken; `GetAsync(spec)` materializes every match
- **Severity:** MEDIUM. **Evidence:** STATIC, masked by REL-002 (the compiled path fails today).
- **Location:** `CompiledQueries/AutoCompiledSpecificationExecutor.cs:38-42,61-65` (`query(context)`, token unused). `CompiledQueryFactory.cs:10-21` (signature `Func<DbContext, Task<List<T>>>`, no token). `AutoCompiledSpecificationExecutor.cs:162-183` (`ExecuteSingleAsync` = `ExecuteAsync(...).FirstOrDefault()`, no `Take(1)`, no Single enforcement), reached by `ReadEFRepository.GetAsync` (`ReadEFRepository.cs:87`).
- **Expected:** compiled queries take `CancellationToken` (`EF.CompileAsyncQuery((DbContext c, CancellationToken ct) => …)`). The single path applies `Take(1)` (First) or `Take(2)` plus a check (Single).
- **Correction:** add to the FS-REL-03-EF-QUERY scope.
- **Related:** REL-002, REL-040.

### CAND-216: EventSourcing snapshot and upcasting contracts cannot express the operations they document
- **Severity:** MEDIUM. **Evidence:** STATIC.
- **Location:** `ISnapshotStore.cs:22,32` (no version on save or get, no CancellationToken). `IEventStore.cs:22` (no "load from version N"). `IEventUpcaster.cs:23` (upcasts an already-deserialized `IDomainEvent`). `Domain/Events/DomainEvent.cs:23` (`EventType => GetType().Name`, short name).
- **Observed (code):**
  - After loading a snapshot, the store can only return the full history, so the snapshot is either pointless or events get applied twice.
  - Upcasting after deserialization means an old payload must already bind to the current CLR type, which is exactly the case upcasting exists for.
  - Short-name `EventType` collides across bounded contexts (`Orders.Created` vs `Billing.Created`) in a shared store or outbox.
- **Correction:** ADR together with CAND-207.

### CAND-217: `Entity<TId>.Id` getter throws after a write through the non-generic `IEntity.Id`
- **Severity:** LOW. **Evidence:** EXECUTED.
- **Location:** `Entity.cs:82-86` (`get => (TId?)base.Id`), `IEntity.cs:12` (public `object? Id { set; }`).
- **Observed:** for `AggregateRoot<int>`, `((IEntity)e).Id = null` makes the getter throw `NullReferenceException`, and `= 5L` makes it throw `InvalidCastException`. Code using the non-generic interface (reflection-based mappers, `Utilities.CloneParseId`) can put an entity in an unreadable state.
- **Correction:** validate in the `IEntity.Id` setter (explicit interface implementation) and throw `ArgumentException` at write time.

### CAND-218: Stale docs and dead code in Domain.Specifications
- **Severity:** LOW. **Evidence:** STATIC.
- **Location:** `Domain.Specifications/README.md:55-70` calls `ApplyOrderByDescending`, `ApplyAsNoTracking` and `ApplySplitQuery`, none of which exist (the real names are `ApplyOrderDescending`, `AsNoTracking()` and `AsSplitQuery()`). This matters for AI agents copying the README. `Aggregations/SumSpecification.cs:41-50`: the nullable branches are unreachable, because `where TValue : struct` excludes `Nullable<T>`.

### CAND-219: Same version, different content for Provider 1.0.4 and Utilities 1.0.5 (REL-043 is wider than registered)
- **Severity:** MEDIUM (packaging; HIGH if released as is, given CAND-201). **Evidence:** EXECUTED (nuget.org restore into an isolated folder).
- **Observed:**
  - nuget.org `Dsr.Architecture.Infrastructure.Provider 1.0.4` depends on `Dsr.Architecture.Domain 1.0.1` and its methods return `Dsr.Architecture.Domain.Entities.Result<T>` (`Content`, `ResultCode`, `ErrorMessage`). The repo's 1.0.4 depends on Domain 1.0.6 and returns `Dsr.Architecture.Result.Outcome<T>`: a source and binary break under an unchanged version.
  - nuget.org Utilities 1.0.5 targets net9.0 and depends on Newtonsoft.Json 13.0.3 + MongoDB.Bson 2.25.0. The repo's 1.0.5 targets net10.0 with STJ and MongoDB.Bson 3.6.0.
- **Correction:** version bumps (2.0 per §R.1) and release-notes entries. Add these packages to the FS-RELEASE-SAFETY preflight CONFLICT list.
- **Related:** REL-043 (it names EF/Mongo/Domain only).

## Suspicions checked and found OK (EXECUTED unless marked)
- **Chunked responses:** `ValidateContentAsync`/`ValidateContent` use `Content-Length > 0`, but after buffering `HttpContent` computes the length, so chunked JSON deserializes (C5b: `Id=7`).
- **Shared static `Random` in Utilities:** 64 threads × 200k concurrent `GetRandom` calls did not degenerate (864 distinct values in 2000 draws afterwards). On .NET 10 the unseeded `Random` uses the xoshiro implementation, which does not collapse to 0 the way the legacy one did. It is still not documented as thread-safe (hygiene: use `Random.Shared`).
- **`DomainEvent` JSON round-trip** with STJ: `EventId`, `OccurredOnUtc` and `Metadata` survive, and the record equality holds (C15).
- **`ParameterRebinder`:** reference-equality parameter replacement is correct for nested lambdas and captured variables; no `Expression.Invoke` in `SpecificationExtensions` (STATIC).
- **Turkish-culture `ToLower()` in `Utilities.IsNative`:** harmless, because value types short-circuit on `IsValueType` and the fallback list covers the rest (STATIC).
- **Compiled-query cache growth:** keys are shape-based (constants replaced by positional placeholders), so the unbounded `ConcurrentDictionary` grows with distinct shapes, not values (STATIC). The concurrent `GetOrAdd` may compile twice but caches one delegate (benign).
- **Analyzer hygiene:** all five analyzers call `EnableConcurrentExecution` and `ConfigureGeneratedCodeAnalysis(None)`. None crashed on the partial/erroneous code in the probe.
- **Domain-event list thread-safety:** `List` without a lock, but aggregates are single-threaded units by design; not a defect (STATIC).
- **Published `TryCatch` dependencies:** nuget.org TryCatch 1.0.0 has no dependencies. The ResidualRisks §7 statement that TryCatch pulls Newtonsoft into the providers could not be confirmed for that package (not further investigated).

## Facts, opinions, recommendations

**Facts:**
- 25 of 28 executed checks reproduce on this commit (`verify/R2-infra/core/run.log`).
- Spec composition, transient equality and TryCatch ordering also reproduce on nuget.org.
- The camelCase regression does not reproduce on nuget.org.
- The analyzers run in no `src` build.

**Architectural opinions:**
- The Provider/Utilities HTTP stack (static helpers that mutate a shared `HttpClient`, no cancellation, exceptions instead of `Outcome`) does not fit the framework's `Outcome` model. It is the weakest package in the S3/S6 path.
- EventSourcing is a set of interfaces that do not fit the framework's own aggregate. Calling it a feature in README.md misleads both humans and AI agents.

**Strategic recommendations:**
1. Fix CAND-201 before any Utilities/Provider pack (one-line options change plus a regression test). Bump the versions.
2. Add CAND-202 and CAND-205 to a Domain recovery work package. Both are published and silently wrong.
3. Fix CAND-203, then wire the analyzers into `src/` (CAND-210). Otherwise the DSR rules stay decorative.
4. Fold CAND-209 and CAND-215 into FS-REL-03-EF-QUERY, and CAND-208 into the same package or WP-14.
5. Update REL-047 (now EXECUTED) and REL-043 (wider scope), and the REL-049 TryCatch part (EXECUTED).

## Out-of-area observation
`Dsr.Architecture.Application 2.0.0` (local feed) alone fails `dotnet restore` in a fresh consumer:
`NU1605 package downgrade Microsoft.Extensions.DependencyInjection.Abstractions 10.0.15 → 10.0.3`
(Application pins 10.0.3; EDA.Abstractions 1.0.0 needs ≥ 10.0.15). EXECUTED in `verify/R2-infra/analyzers` before I added a
direct 10.0.15 reference. This belongs to the packaging area.

## Executed
| # | Command | Result |
|---|---|---|
| 1 | `cd verify/R2-infra/core && dotnet restore && dotnet build && dotnet run` (packages from this commit) | 25 DEFECT / 28 checks; output in `verify/R2-infra/core/run.log` (C1–C15, REL-047 exec) |
| 2 | `cd verify/R2-infra/analyzers && dotnet build` (Analyzers 1.0.0 + Application 2.0.0, assembly `Acme.Orders`) | first: NU1605 restore error (see above); after adding the DI 10.0.15 reference: RES_001 at lines 19, 20 only; DSR0005 for ControlBehavior only; DSR0007 on HttpDispatcher and GoodDispatcher for the interface/IOutboxWriter; no DOM_001, no diagnostic for RES_001 bypass lines 22–24, PublishingBehavior or DomainTwinDispatcher |
| 3 | same project plus a temporary `Res002.cs` | `DSR_RES_002` reported only together with `CS1503` (file then renamed to `Res002.cs.txt`) |
| 4 | `cd verify/R2-infra/boundedcache && dotnet run` | `UseBoundedCache=False: Set OK`; `UseBoundedCache=True: … THREW InvalidOperationException: Cache entry must specify a value for Size when SizeLimit is set.` |
| 5 | `cd verify/R2-infra/published && dotnet run` (nuget.org only, isolated `pkgs/`) | Provider 1.0.4 returns `Result<Dto>` with `Content=Dto(Id=7,Name=widget)`; 404 throws `System.Exception` with body; TryCatch order `catch,finally,try` |
| 6 | `cd verify/R2-infra/published-spec && dotnet run` (nuget.org Domain.Specifications 1.0.5 / Domain 1.0.6) | `And: Includes=0 OrderBy=null Take=null`; `Or(all,B) matches A: False`; `transient Equals: True` |
| 7 | `git log -S "JsonConvert.DeserializeObject" -- src/Dsr.Architecture.Utilities/Utilities.cs` | `7f9013a` (switch to STJ) |
| 8 | `grep -rln Dsr.Architecture.Analyzers` over csproj/props/targets; `unzip -l` / nuspec scan of the feed | only the analyzer test csproj; only the Analyzers nupkg carries `analyzers/`, none depends on it |

`docker ps` at the end: two `testcontainers/ryuk` containers (0.14.0 and 0.12.0, created seconds before the check). They do not belong
to this agent (I started no containers); they belong to the concurrent test run or another agent.
