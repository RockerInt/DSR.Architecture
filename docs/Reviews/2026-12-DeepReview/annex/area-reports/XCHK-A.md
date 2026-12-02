# XCHK-A: adversarial cross-check of claims A1–A12

Commit 7ae88d4 (branch `review/deep-2026-12`). Packages consumed from the local feed: Result 1.0.0, Application 2.0.0, Api 1.0.0,
Persistence.EntityFramework 1.0.5, EDA 1.0.5, EDA.Outbox.EntityFramework 1.0.0. I checked that the SHA-1 of every restored nupkg in
`nuget-cache` matches the one in `feed`. Repro: `../dsr-deep-review-scratch/verify/XCHK-A/Xchk/`
(`Program.cs`, `AppPipeline.cs`, `EfChecks.cs`). The repro uses the real `Microsoft.Extensions.DependencyInjection` container
(`ValidateOnBuild=true`, `ValidateScopes=true`), the framework's own registration extensions (`AddDsrApplication`, `AddEfPersistence`,
`.EnlistInMultiContextUnitOfWork()`, `AddCompiledQueriesPersistence`, `AddValidationMode`, `AddEfOutboxStore`) and MediatR `ISender.Send`.
EF checks ran against real PostgreSQL 16 (`docker run postgres:16-alpine`, container removed afterwards). The repo was not modified,
and nothing was built inside it.

## Verdict table

| Claim | Verdict | Evidence | Already in DefectRegister? | My severity |
|---|---|---|---|---|
| A1 failed `Outcome<T>` round-trips through STJ as success; shipped context throws on deserialization | **CONFIRMED** (both halves) | EXECUTED | No (REL-046 is `default(Outcome<T>)`, a different hole) | **CRITICAL** (success reported on failure) |
| A2 `new Outcome<T>()` is success | **CONFIRMED** (also `new PagedOutcome<T>()`) | EXECUTED | No (REL-046 covers `default`, which is a failure) | HIGH |
| A3 Idempotency stores and replays failed / transient outcomes | **CONFIRMED** | EXECUTED | No | HIGH |
| A4 Idempotency key not scoped by request type | **CONFIRMED** (plus a Critical variant when the response types differ) | EXECUTED | No | **CRITICAL** (wrong result returned as success) |
| A5 In-flight duplicate becomes Critical "Value cannot be null" | **CONFIRMED** | EXECUTED | No | HIGH |
| A6 Exception message is exposed in ProblemDetails.detail | **CONFIRMED** | EXECUTED | No | HIGH (information disclosure) |
| A7 `PagedOutcome<T>` validation failure throws out of Send | **CONFIRMED** | EXECUTED | No | HIGH |
| A8 `ApplicationPipelineOptions.Use*` bound but never read | **CONFIRMED** | EXECUTED + STATIC | No (REL-051 is the same pattern in EDA) | HIGH |
| A9 TransactionBehavior turns handler exceptions into Critical and bypasses IErrorPolicy | **CONFIRMED** | EXECUTED | **Partly**: REL-037 bullet 3 (STATIC) covers the CriticalUnknown mapping of persistence errors. The handler-exception scope and the IErrorPolicy bypass are new, and now EXECUTED | HIGH |
| A10 EF MultiContextUnitOfWork (a)(b)(c) | **CONFIRMED** (all three) | EXECUTED (PostgreSQL) | No. REL-041 fixed only registration; ContractMatrix.md:48 lists atomicity as UNVERIFIED; ADR-REL-007 does not cover it (see A10) | **CRITICAL** ((b) reports success and loses a write) |
| A11 EF UnitOfWork with a DbContextFactory loses the outbox row | **CONFIRMED** (also triggered by the framework's own `AddValidationMode` with its flag on) | EXECUTED (PostgreSQL) | No (REL-052 is a different factory/options problem) | **CRITICAL** (silent event loss) |
| A12 AggregateRoot subtype fails EF model building without Ignore | **CONFIRMED**, refined: `Ignore<ValidationCollector>()` alone is enough; ignoring `DomainEvents` alone is not | EXECUTED + STATIC | No (REL-F01 was a test-fixture compile error) | MEDIUM |

None of the 12 claims was refuted. A10 shows that the README's Scenario 4 fails as written (details under A10).

---

## Per-claim evidence

Command for every run: `cd ../dsr-deep-review-scratch/verify/XCHK-A/Xchk && dotnet run --no-build -- <a1|a3|a6|a7|a8|a8b|a9|a10|a11|a12>`.

### A1: failed `Outcome<T>` deserializes as success; source-generated context throws
- **STATIC.** `src/Dsr.Architecture.Result/Outcome.cs:19-26`: `Value`, `Errors` and `CorrelationId` are `[JsonInclude]` get-only auto-properties with no setter.
  `Outcome.cs:41-47`: a public parameterless ctor sets `_initialized=true` and `Errors=Empty`. `IsSuccess` (`:29`) is `_initialized && Errors.Count==0`.
  STJ uses the parameterless ctor and cannot assign get-only properties, so every payload comes back as the empty success.
  `PagedOutcome.cs:20-30,44-51` has the same shape.
- **EXECUTED (a1).**
  ```
  reflection JSON: {"Value":null,"Errors":[{"Code":{"Namespace":"dsr.validation","Key":"failed"},"Category":0,"Message":"name required"}],"CorrelationId":"corr-1"}
  reflection deserialize: IsSuccess=True Errors.Count=0 CorrelationId=''
  reflection deserialize (Web opts): IsSuccess=True Errors.Count=0
  context deserialize THREW InvalidOperationException: The member 'Outcome.Value' has been annotated with the JsonIncludeAttribute but is not visible to the source generator.
  PagedOutcome reflection round-trip: IsSuccess=True json={"Items":[],"Page":null,"Errors":[...],"CorrelationId":""}
  ```
  Serialization through `OutcomeJsonSerializerContext` works; deserialization throws. `Error` alone round-trips through the context.
- **Scope note.** The in-process `OutcomeIdempotencyStore` keeps the result by reference (`OutcomeIdempotencyStore.cs:12-13,61-68`), so this
  defect does not affect it. It affects any distributed cache, durable idempotency store, HTTP client or message that carries an `Outcome`.
  The XML doc of `OutcomeJsonSerializerContext` promises "byte-exact round-trip", which is false for reads.
- **Severity:** CRITICAL: a failure becomes a success silently (COMMON.md "success reported on failure"). It hurts S3/S4/S6.
- **Register:** not covered. REL-046 covers `default(Outcome<T>)`, which is the opposite case (failure with `Errors==null`).

### A2: `new Outcome<T>()` is success
- **STATIC.** `Outcome.cs:41-47` (public, documented "for serializer round-trip"). The class XML doc (`:8-10`) says "constructors are private", which is false.
- **EXECUTED (a1).** `new Outcome<int>(): IsSuccess=True Errors.Count=0`, `default(Outcome<int>): IsSuccess=False`, `new PagedOutcome<int>(): IsSuccess=True`.
- **Severity:** HIGH. A success can be fabricated with no value (an AI agent writing `new Outcome<T>()` gets a "success"). It is also the root cause of A1.
- **Register:** not covered (related to REL-046).

### A3: failed outcomes are stored and replayed
- **STATIC.** `Application/Behaviors/IdempotencyBehavior.cs:71-73` calls `CompleteAsync(response)` for every response, whatever `IsSuccess` is.
  `EDA/Idempotency/OutcomeIdempotencyStore.cs:39-43,61-68` replays any completed entry until its expiry (1 h by default, `:51,66`).
- **EXECUTED (a3).**
  ```
  send#1: IsSuccess=False Category=Unavailable Errors=[dsr.persistence.transient/Unavailable/'db down (transient)']
  send#2 (retry, same key): IsSuccess=False Category=Unavailable ...  handlerRuns=1
  ```
  A client retry of a transient failure keeps receiving the cached failure and the handler never runs again.
- **Severity:** HIGH. Retries become useless for the length of the TTL, and the failure is hidden behind a replay (S3/S6).
- **Register:** not covered. REL-037 only says that the IdempotencyBehavior dependencies have "no implementation in `src/`". That is
  **inaccurate**: `OutcomeIdempotencyStore` exists in Infrastructure.EDA. No extension registers it, though.

### A4: keys are not scoped by request type
- **STATIC.** `IdempotencyBehavior.cs:43,55-56` uses the raw `request.IdempotencyKey` as the store key, with no request-type prefix.
  `OutcomeResponseFactory.cs:45`: `if (source is TResponse direct) return direct;`.
- **EXECUTED (a3).**
  ```
  CmdA -> Value='A-result'; CmdB(same key) -> Value='A-result' IsSuccess=True ...; A runs=1 B runs=0
  CmdC(Outcome<int>, same key) -> IsSuccess=False Category=Critical Errors=[dsr.critical.unknown/Critical/'Failure requires at least one Error. (Parameter 'errors')']
  ```
  When the two commands share a response type, B returns A's value as a success and B's handler never runs. When the response types
  differ, the replay of a success goes through `Failure<TResponse>(source.Errors)` with empty errors. That throws, and the
  ExceptionHandling behavior turns it into a Critical failure.
- **Severity:** CRITICAL: wrong result reported as success, and the command is silently not executed. Client-generated keys such as
  UUIDs make collisions rare, but keys derived from business ids (an order id, for example) collide by design.
- **Register:** not covered.

### A5: an in-flight duplicate becomes a Critical failure
- **STATIC.** The `IIdempotencyStore` contract (`IIdempotencyStore.cs:9-13`) says that an in-flight key MUST throw `ConcurrencyConflictException`.
  The reference store does not throw. It returns `isOwner:false, existing:null` (`OutcomeIdempotencyStore.cs:44-48,57-58`). The behavior then
  calls `ForResponse<TResponse>(reservation.Existing!)` (`IdempotencyBehavior.cs:68`), which throws `ArgumentNullException`
  (`OutcomeResponseFactory.cs:44`). The bounded retry loop (`:75-91`) is never reached.
- **EXECUTED (a3).**
  ```
  duplicate while in-flight: IsSuccess=False Category=Critical Errors=[dsr.critical.unknown/Critical/'Value cannot be null. (Parameter 'source')']
  original: IsSuccess=True ... slowRuns=1
  ```
- **Severity:** HIGH. A concurrent duplicate should get Concurrency (retryable) or wait for the replay. Instead it gets a Critical error whose
  message is an internal parameter name (see A6 for how that message reaches HTTP clients).
- **Register:** not covered.

### A6: exception messages reach ProblemDetails.detail
- **STATIC.** `Application/Abstractions/DefaultErrorPolicy.cs:21-35` copies `exception.Message` into `Error.Message` for every branch
  except `NotImplementedException`. `Api/ProblemDetails/OutcomeProblemDetailsMapper.cs:39` sets `Detail = primary.Message`. When more than
  one error exists, `:93-99` also exposes every message in `extensions.errors`.
- **EXECUTED (a6).** A query handler throws `InvalidOperationException("Npgsql: password authentication failed for user 'admin' Host=10.0.3.7;Password=Sup3rS3cret")`:
  ```
  ProblemDetails status=500 title='Internal error' detail='Npgsql: password authentication failed for user 'admin' Host=10.0.3.7;Password=Sup3rS3cret'
  ProblemHttpResult.ProblemDetails.Detail='...Password=Sup3rS3cret'
  ```
- **Severity:** HIGH: information disclosure to HTTP clients on the default path (OWASP A05/A09 class). It is not CRITICAL because exposure
  depends on what the exception text contains.
- **Register:** not covered.

### A7: a failing `PagedOutcome<T>` query throws out of Send
- **STATIC.** `PagedOutcome.cs:69` only has `Failure(Error, string)`. `OutcomeResponseFactory.cs:56-67` requires
  `Failure(IReadOnlyList<Error>, string)` and throws `InvalidOperationException`. ValidationBehavior is outermost
  (`Application/DependencyInjection.cs:63`), so ExceptionHandling (`:67`) never sees the exception. On a handler exception,
  ExceptionHandling would hit the same factory inside its own catch block.
- **EXECUTED (a7).**
  ```
  valid PagedQ: IsSuccess=True
  Send THREW System.InvalidOperationException: Type 'Dsr.Architecture.Result.Paging.PagedOutcome`1[[System.Int32 ...]]' has no public static Failure(IReadOnlyList<Error>, string) factory. ...
  ```
- **Severity:** HIGH. The framework's own paged response type cannot fail through the pipeline: no Outcome comes back, and the exception escapes.
- **Register:** not covered.

### A8: `ApplicationPipelineOptions.Use*` flags are dead
- **STATIC.** `Application/Settings/ApplicationPipelineOptions.cs:11-18` declares the flags. `DependencyInjection.cs:29-30` binds them.
  `grep -rn "ApplicationPipelineOptions\|UseValidation\|UseTransaction" src` finds no reader. All 8 behaviors are added unconditionally (`:63-70`).
- **EXECUTED (a8, a8b),** configured with `Application:Pipeline:UseValidation|UseTransaction|UseIdempotency = false`:
  ```
  bound: UseValidation=False UseTransaction=False UseIdempotency=False
  ValCmd(N=0) with UseValidation=false: IsSuccess=False Category=Validation ...       (validation still ran)
  ValCmd(N=5) with UseTransaction=false: IsSuccess=True ... FakeUow.Commits=1        (transaction still ran)
  no UoW registered, UseTransaction=false: Send THREW InvalidOperationException: Unable to resolve service for type '...ITransactionalUnitOfWork' while attempting to activate 'TransactionBehavior`2[...]'
  UoW registered, no store, UseIdempotency=false: Send THREW InvalidOperationException: Unable to resolve service for type '...IIdempotencyStore' while attempting to activate 'IdempotencyBehavior`2[...]'
  ```
  The container builds under ValidateOnBuild because the open behaviors are not validated. The failure appears on the first `Send`.
- **Severity:** HIGH. The documented switches are ignored, so the "simple monolith" path (S1) cannot drop idempotency or transactions.
- **Register:** not covered (the same pattern as REL-051 in EDA).

### A9: TransactionBehavior maps handler exceptions to Critical and bypasses IErrorPolicy
- **STATIC.** `Application/Behaviors/TransactionBehavior.cs:40-46` runs `next` inside `ExecuteInTransactionAsync`. The catch-all at `:77-93`
  returns `CriticalUnknown/"Failed to persist changes."` for any exception, including exceptions thrown by the handler itself.
  TransactionBehavior is inside ExceptionHandling (`DependencyInjection.cs:67,69`), so the exception never reaches `IErrorPolicy`.
- **EXECUTED (a9).**
  ```
  command TimeoutException: IsSuccess=False Category=Critical Errors=[dsr.critical.unknown/Critical/'Failed to persist changes.']
  query   TimeoutException: IsSuccess=False Category=Unavailable Errors=[dsr.persistence.transient/Unavailable/'upstream timed out']
  custom IErrorPolicy, command: ... Critical ... 'Failed to persist changes.'
  custom IErrorPolicy, query:   ... Concurrency ... 'CUSTOM-POLICY'
  ```
- **Severity:** HIGH. The same exception gets a different classification on commands, so callers cannot tell that the failure is retryable,
  and a consumer's `IErrorPolicy` is ignored on every command.
- **Register:** partly covered. REL-037 code bullet 3 (`TransactionBehavior.cs:86-97 maps every non-conflict persistence error to
  CriticalUnknown`, STATIC, FS-REL-05) covers the mapping. That bullet cites lines `:86-97`; the catch-all is actually at `:77-93`. New
  facts: the mapping also applies to exceptions thrown by the handler, it bypasses the consumer's IErrorPolicy, and it is now EXECUTED.

### A10: EF `MultiContextUnitOfWork`
- **STATIC.** `Persistence.EntityFramework/MultiContextUnitOfWork.cs:34` snapshots `_accessor.DbContexts.ToList()` **before** the operation runs.
  It throws when the snapshot is empty (`:36-37`). It only enlists and saves the contexts in the snapshot (`:55-58`, `:63-66`).
  Contexts are added to the accessor only when a repository is resolved (`EfPersistenceBuilder.cs:157-161`). MediatR constructs the pipeline
  behaviors first and resolves the handler, together with its injected repositories, lazily inside the innermost delegate.
  `UseTransactionAsync(dbTransaction)` (`:57`) requires the same `DbConnection` object. Each scoped context opens its own connection, even
  when the connection strings are identical.
- **Setup.** Two contexts on the **same connection string** (as README Scenario 4 requires), both `.EnlistInMultiContextUnitOfWork()`,
  `AddDsrApplication`, and the consumer forwarding `ITransactionalUnitOfWork -> ITransactionalEFUnitOfWork`, because no builder registers it (REL-037).
- **EXECUTED (a10, PostgreSQL 16).**
  ```
  A10a: IsSuccess=False Errors=[dsr.critical.unknown/Critical/'Failed to persist changes.' cause=InvalidOperationException:No DbContexts registered in scope.]   rows (0,0)
  A10b: IsSuccess=True Errors=[]                                                                                                                          rows orders=1 reports=0
  A10c: IsSuccess=False ... cause=InvalidOperationException:The specified transaction is not associated with the current connection. ...                    rows unchanged
  control (single context resolved before Send): IsSuccess=True                                                                                           rows orders=2
  ```
  (b) reports success while the Report row is never written: the context was added to the accessor after the snapshot, so it was never saved.
- **Contradiction with the docs.** `EF/README.md:130-157` (Scenario 4) says the pattern "only works when all involved DbContext instances
  use the exact same ConnectionString". A10c used the exact same connection string and the shared transaction was still rejected. So the
  README's snippet with two repositories cannot work on PostgreSQL. The EF check compares connection objects in provider-neutral code, so the
  same is very likely true on SQL Server (UNVERIFIED: not run on SQL Server).
- **Severity:** CRITICAL. (b) is "success reported without persistence". (a) and (c) make the advertised multi-context capability unusable through TransactionBehavior.
- **Register:** not covered. REL-041 (FIXED) closed only the registration. `ContractMatrix.md:48` marks atomicity UNVERIFIED and defers it
  to ADR-REL-007, but ADR-REL-007 (`destructive operations`, defects REL-006/007/017) contains no mention of multi-context or atomicity.
  ADR-REL-013:19,209 points there, so in practice the item is not tracked by any ADR.

### A11: EF `UnitOfWork<TContext>` with a factory drops the outbox row
- **STATIC.** `Persistence.EntityFramework/UnitOfWork.cs:29-37` uses `factory.CreateDbContext()` when `IDbContextFactory<TContext>` is
  registered, so it gets a new context that is not the scoped one. Non-enlisted repositories use `IUnitOfWork<TContext>.Context`
  (`WriteEFRepository.cs` ctor, `EfPersistenceBuilder.cs:121-122,152-153`). `AddEfOutboxStore<TContext>`
  (`EDA.Outbox.EntityFramework/OutboxModelExtensions.cs:46-49`) binds `EfOutboxStore` to the **scoped** `TContext`, and its doc (`:30-37`)
  promises "a single SaveChangesAsync on the context commits both atomically". `AddValidationMode` registers the factory itself when its flag
  is on (`DependencyInjection.cs` `AddValidationMode`, `services.AddDbContextFactory<TContext>()`).
- **EXECUTED (a11, PostgreSQL 16).** Sequence: `repo.AddAsync(order)`, then `outbox.EnqueueAsync(envelope)`, then `IUnitOfWork<OrdersDb>.SaveChangesAsync()`.
  ```
  [control(no factory)]                 uow.Context same as scoped: True   SaveChanges=2  rows orders=1 outbox=1
  [consumer AddDbContextFactory]        uow.Context same as scoped: False  SaveChanges=1  rows orders=1 outbox=0
  [framework AddValidationMode(flag on)] uow.Context same as scoped: False  SaveChanges=1  rows orders=1 outbox=0
  ```
  Every call returned success; the aggregate was committed and the integration event was lost.
- **Scope.** This affects the `IUnitOfWork<TContext>` path, which README Scenarios 1–3 use. The enlisted path uses the scoped context
  through the accessor, so it is not affected by A11 (it has the A10 problems instead).
- **Severity:** CRITICAL: silent event loss with success reported. The framework's own validation-mode flag triggers it, not only consumer misconfiguration.
- **Register:** not covered. REL-052 concerns the options lifetime of the same factory, not context identity.

### A12: EF model building fails for `AggregateRoot<TId>` subtypes without Ignore
- **STATIC.** `Domain/Aggregates/AggregateRoot.cs:34`: `public ValidationCollector Validator { get; private set; }`. EF discovers it as a
  navigation, then reaches `Error` through `ValidationCollector.Errors`, and `Error` has no bindable ctor.
- **EXECUTED (a12).**
  ```
  [no Ignore at all]                 THREW InvalidOperationException: No suitable constructor was found for the type 'Error'. ... Cannot bind 'Code', 'Cause' ...
  [Ignore DomainEvents only]         THREW (same)
  [Ignore<ValidationCollector> only] model built OK
  [Ignore both (control)]            model built OK
  ```
  Refinement: `modelBuilder.Ignore<ValidationCollector>()` is necessary and sufficient. `DomainEvents` is an interface-typed collection that EF does not map.
- **Docs.** No consumer doc mentions it. `grep Ignore` over `README.md`, `src/*/README.md` and `docs/Wiki/*.md` returns nothing relevant.
  The workaround exists only in test fixtures (`tests/.../EF.Tests/Infrastructure/TestDbContext.cs:21`, `Conformance.Tests/Infrastructure/Contexts.cs:15`)
  and in compile-only README sample sources (`ReadmeSampleSources.cs:81,97`) that the README itself does not show. `docs/SummaryPlanExecution.md:202`
  mentions it as an InMemory-provider quirk, but it happens with Npgsql too.
- **Severity:** MEDIUM. It fails fast at first use with a confusing message (degraded operability, and an AI-usability trap); no data is affected.
  It ties into §R.6 ("Validator exposed on AggregateRoot", under review, ADR-REL-004).
- **Register:** not covered.

---

## Facts, opinions, recommendations

**Facts (EXECUTED):** all 12 claims reproduce on 7ae88d4 through the packed packages, using the public API and the real DI container.
New facts beyond the claims:
- REL-037's statement "no implementation in src/" for the idempotency store is inaccurate.
- REL-037 cites `TransactionBehavior.cs:86-97`; the catch-all is at `:77-93`.
- The multi-context atomicity item is routed to ADR-REL-007, which does not mention it.
- README Scenario 4's "same ConnectionString" condition is not sufficient.

**Opinions:**
- A1, A2 and A4 share one root cause: the Result types allow constructing and transporting a "success" without an explicit `Success(...)` call.
- A3, A4 and A5 together show that IdempotencyBehavior plus the reference store were never exercised end to end through `Send`.
- A10 and A11 show that the EF unit-of-work types do not have a single, well-defined context identity per scope.

**Recommendations** (to the maintainer; none were applied):
1. Make the `Outcome`/`PagedOutcome` parameterless ctor produce a failure or make it non-public. Use a custom `JsonConverter` (or
   `[JsonConstructor]` on the private ctor) and test the round trip through both reflection and the source-generated context.
2. In IdempotencyBehavior:
   - Do not complete reservations for failures, or at least not for Unavailable/Concurrency/Critical failures.
   - Prefix the key with the request type.
   - Make the reference store follow its contract and throw `ConcurrencyConflictException` when a key is in flight.
3. Use generic messages in `DefaultErrorPolicy` and keep the exception in `Cause`. Do not put `Message` into `Detail` for Critical/Unknown errors.
4. Add `PagedOutcome<T>.Failure(IReadOnlyList<Error>, string)`. Either honor the `Use*` flags or remove them (contract change, ADR).
5. In TransactionBehavior, rethrow non-persistence exceptions to ExceptionHandling, or route them through `IErrorPolicy`.
6. In MultiContextUnitOfWork:
   - Resolve every enlisted context at the start of the transaction, not from a lazy snapshot.
   - Share one `DbConnection` per scope.
   - Correct README Scenario 4.
   - Open a REL entry and a real ADR for atomicity.
7. In `UnitOfWork<TContext>`, always use the scoped context (or never mix it with the factory), and add a composition test with `AddEfOutboxStore`.
8. Document, or apply by convention, `Ignore<ValidationCollector>()` for EF (and decide it under ADR-REL-004 / §R.6).

## Executed
- `docker run -d --name xchka-pg -e POSTGRES_PASSWORD=pw -p 55439:5432 postgres:16-alpine`: started.
- `dotnet restore` / `dotnet build -v q` in `verify/XCHK-A/Xchk`: build succeeded (after fixing two compile errors in my own code).
- `shasum` of cache vs feed nupkgs: all 6 identical.
- `dotnet run --no-build -- a1|a3|a6|a7|a8|a8b|a9|a10|a11|a12`: outputs quoted above.
- `docker rm -f xchka-pg`: removed.

## docker ps
```
CONTAINER ID   IMAGE     COMMAND   CREATED   STATUS    PORTS     NAMES
```
