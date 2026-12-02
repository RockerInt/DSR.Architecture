# 02 — Defect Candidates (R2)

Commit `7ae88d4`. These are **candidates**: nothing here enters `DefectRegister.md` until the maintainer decides (README §6).
None of them duplicates a registered REL entry. Where a candidate touches a REL entry, the relation is stated.

## 0. Method and cross-check protocol

- **Sources:**
  - Two defect-hunting areas: R2-app (Application, Result, Api, Observability) and R2-infra (EventSourcing, Provider,
    Utilities, TryCatch, Analyzers, Domain, Specifications, EF compiled queries).
  - Defect-class findings from R3, R4 and R7, renumbered here as CAND-3xx with their origin stated.
- **Repros:** every repro consumes the packages packed from this commit through a local feed and their public API, under
  `../dsr-deep-review-scratch/verify/<area>/`. They are outside the repo, as the brief requires.
- **Cross-check:** every CRITICAL and HIGH candidate was handed as a claim, without the original repro, to one of two
  adversarial verifiers. Each verifier was told to refute the claim and wrote its own repro from scratch.
  - XCHK-A: 12 claims. XCHK-B: 14 claims.
  - Result: **26 of 26 CONFIRMED**. Several were narrowed or widened; the severity below is the final one after cross-check.
  - Reports: [XCHK-A](annex/area-reports/XCHK-A.md), [XCHK-B](annex/area-reports/XCHK-B.md).
- Full finding blocks (observed/expected/verify/fix) are in the annex area reports. Each entry below condenses them; the
  annex holds the complete evidence and command output.

**Totals:**
- 44 candidates: 5 CRITICAL, 16 HIGH, 17 MEDIUM, 6 LOW.
- 38 are EXECUTED. The 6 STATIC ones are CAND-207, 116, 210, 215, 216 and 218; none of them is CRITICAL.

## 1. CRITICAL and HIGH candidates (all cross-checked)

### CAND-101 · CRITICAL · EXECUTED · XCHK-A A1 CONFIRMED
- **Location:** `src/Dsr.Architecture.Result/Outcome.cs:19-47`, `Outcome.NonGeneric.cs`, `PagedOutcome.cs`, `OutcomeJsonSerializerContext.cs`.
- **Observed:**
  - A failed `Outcome<T>` serialized with System.Text.Json and read back is `IsSuccess=True`, `Errors=[]`. The cause is a public
    parameterless constructor (success) plus `[JsonInclude]` get-only properties.
  - The shipped `OutcomeJsonSerializerContext` throws on every Outcome deserialization ("…annotated with JsonIncludeAttribute but
    is not visible to the source generator").
- **Expected:** a lossless round-trip, or a loud failure.
- **Why it matters:** S3/S6. Any cached, queued or HTTP-transported Outcome turns failures into successes.
  The in-memory idempotency store is not affected (it keeps references); distributed stores are.
- **Verify:** `XCHK-A/Xchk dotnet run -- a1`.
- **Fix:** a converter or a constructor that preserves state; a round-trip test per Outcome type.
- **Classification:** L1 defect fix if the parameterless constructor stays (see CAND-118); otherwise L3.
- **Related:** REL-046 (different case: `default(Outcome<T>)`), WP-15.

### CAND-107 · CRITICAL (raised from HIGH by XCHK-A) · EXECUTED · A4 CONFIRMED
- **Location:** `src/Dsr.Architecture.Application/Behaviors/IdempotencyBehavior.cs` (the key is used as is).
- **Observed:** command B sent with command A's idempotency key returns A's cached value as a **success**, and B's handler never
  runs. With different response types the replay becomes Critical "Failure requires at least one Error".
- **Expected:** keys scoped by request type (and ideally by payload hash), with a conflict reported on mismatch.
- **Why it matters:** S1–S3. The caller gets success for an operation that never ran: silently wrong results.
- **Verify:** `Xchk -- a4`.
- **Fix:** compose the key from request type + key; store a payload hash and fail on mismatch.
- **Related:** fold into WP-11 or FEAT-702.

### CAND-201 · CRITICAL · EXECUTED (this commit and nuget.org) · B1 CONFIRMED
- **Location:**
  - `src/Dsr.Architecture.Utilities/Utilities.cs:899-900`: `ToEntitySimple` uses default STJ options.
  - `WebUtilities.cs:250-253,271-272`.
  - `src/Dsr.Architecture.Infrastructure.Provider/Client.cs:34-112`.
- **Observed:**
  - `Client.Get<T>` against `{"id":7,"name":"widget"}` (ASP.NET Core default casing) returns `IsSuccess=True Id=0 Name=null`.
  - Non-2xx responses throw a bare `System.Exception` with the response body (a server-side secret appeared verbatim).
  - nuget.org Provider 1.0.4 binds correctly (Newtonsoft). This is an **unreleased regression** under the **same version number**.
- **Expected:** Web defaults (case-insensitive, camelCase); failures as `Outcome.Failure`.
- **Why it matters:** S3/S6 service-to-service calls get silent default data.
- **Fix:** `JsonSerializerDefaults.Web`; map status codes and transport errors to Outcome; bump the version (never re-ship 1.0.4).
- **Related:** widens REL-043; WP-18 (add to its scope). CAND-206 and R3 DEBT-305 are the same component and are merged into this entry.

### CAND-301 (= R4 GAP-401) · CRITICAL · EXECUTED · A10(b,c) CONFIRMED
- **Location:**
  - `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/MultiContextUnitOfWork.cs:34,55-66`: the context list is snapshotted at transaction start.
  - `EfPersistenceBuilder.cs:157-159`: a context is enlisted only when its repository is resolved.
  - `DependencyInjection.cs:203-206`: singleton `DbContextOptions`.
- **Observed** (PostgreSQL 16):
  - Two enlisted contexts, only one resolved before `Send`: the command **reports success and the second context's write is lost**.
  - Both resolved: it fails with "The specified transaction is not associated with the current connection", even with an
    identical connection string. That is the condition EF README Scenario 4 presents as sufficient.
- **Expected:** all-or-nothing, or a fail-fast at composition when atomicity cannot hold.
- **Why it matters:** S2 (per-module contexts), S3.
- **Fix:** eager enlistment + a shared per-scope connection, or declare cross-context atomicity Not Supported and reject the
  configuration. Never commit a subset.
- **Related:** REL-041. ADR-REL-013 routes its atomicity part to ADR-REL-007, which never mentions multi-context. **Ownerless in
  the plan.**

### CAND-302 (= R4 GAP-402) · HIGH · EXECUTED (R4 + all three R7 agents + XCHK-A A10(a))
- **Location:** `MultiContextUnitOfWork.cs:36-37`, `EfPersistenceBuilder.cs:157-159`, `Application/Behaviors/TransactionBehavior.cs:40,77-93`.
- **Observed:** every command under `TransactionBehavior` over EF fails with "No DbContexts registered in scope" (HTTP 500
  `dsr.critical.unknown`), unless a repository was resolved before `Send`. MediatR resolves the handler after the transaction opens.
- **Expected:** commands commit.
- **Why it matters:** S1–S3. WP-02c as specified (forwarding `ITransactionalUnitOfWork`) would ship a pipeline that fails
  100% of commands.
- **Fix:** eager enlistment of registered contexts at transaction start.
- **Related:** add "send a command end-to-end" to FS-REL-02c acceptance.

### CAND-303 (= R4 GAP-403) · CRITICAL · EXECUTED · A11 CONFIRMED
- **Location:**
  - `EntityFramework/UnitOfWork.cs:29-37`: uses `IDbContextFactory<TContext>` whenever one is registered.
  - `EDA.Outbox.EntityFramework/OutboxModelExtensions.cs:45-48` and `EfOutboxStore.cs:80`: the outbox enqueues on the scoped context.
- **Observed:** with a factory registered, the aggregate commits and the **outbox row is silently lost**: `productRows=1 outboxRows=0`,
  with success everywhere. The framework's own `AddValidationMode` registers such a factory (`DependencyInjection.cs:166-170`).
- **Expected:** the unit of work saves the scoped context.
- **Why it matters:** S3, lost integration events.
- **Fix:** an L1 defect fix: always the scoped `TContext`.
- **Related:** WP-09 prerequisite.

### CAND-102 · HIGH · EXECUTED · A3 CONFIRMED
- **Location:** `IdempotencyBehavior.cs:71-73`.
- **Observed:** failures, including transient `Unavailable`, are stored and replayed for the TTL. On the EDA path the key is the
  MessageId (7-day TTL), so every redelivery replays the failure until dead-letter.
- **Fix:** store only successes and deterministic failures. **Related:** WP-11.

### CAND-103 · HIGH (security) · EXECUTED · A6 CONFIRMED
- **Location:** `Application` `DefaultErrorPolicy` → `Api` `OutcomeProblemDetailsMapper`.
- **Observed:** `exception.Message` reaches `ProblemDetails.detail`. A database password in an exception message was returned
  over HTTP 500. The same text goes to span status descriptions.
- **Fix:** generic client text; keep the detail in logs only. **Related:** WP-05 (error translation) or a new FS.

### CAND-104 · HIGH · EXECUTED · A7 CONFIRMED
- **Observed:** a `PagedOutcome<T>` query that fails (for example validation) throws `InvalidOperationException` out of `Send`.
  `OutcomeResponseFactory` needs `Failure(IReadOnlyList<Error>, string)`, which `PagedOutcome<T>` lacks.
- **Related:** WP-15.

### CAND-105 · HIGH · EXECUTED (R2 + E1 + E2) · A8 CONFIRMED
- **Location:** `ApplicationPipelineOptions` (all `Use*` flags) and `LoggingRedactionOptions.PayloadLogging`.
- **Observed:** the options are bound and never read. Behaviors run and their dependencies are required with every flag `false`.
  ADR-REL-013 keeps five of these flags in 2.0.
- **Related:** WP-02c (it must make them real or delete them). Same pattern as REL-051.

### CAND-106 · HIGH · EXECUTED · A5 CONFIRMED
- **Observed:** for an in-flight key, `OutcomeIdempotencyStore` returns a non-owner reservation with `Existing=null`. Its
  interface says it must throw `ConcurrencyConflictException`. The behavior dereferences `Existing!`, and the duplicate gets
  Critical "Value cannot be null".
- **Related:** WP-11.

### CAND-108 · HIGH · EXECUTED · A9 CONFIRMED
- **Location:** `TransactionBehavior.cs:77-93`, which sits inside `ExceptionHandlingBehavior`.
- **Observed:** every command handler exception becomes Critical "Failed to persist changes.", bypassing `IErrorPolicy`.
  The same `TimeoutException` maps to Unavailable (503) on a query and Critical (500) on a command. Masks a handler's legitimate
  NotFound when infrastructure misbehaves (E1, E3).
- **Related:** widens REL-037 (bullet 3) from persistence errors to all handler exceptions; WP-05. REL-037's line citation
  (`:86-97`) should read `:77-93`.

### CAND-202 · HIGH · EXECUTED (this commit and nuget.org 1.0.5) · B2 CONFIRMED (wider)
- **Location:** `src/Dsr.Architecture.Domain.Specifications/Specification.cs:248-323`.
- **Observed:**
  - `And`/`Or` keep only the right operand's Includes/OrderBy/Paging/Cardinality. A paged spec composed with `And` becomes unbounded.
  - A null criterion means "all", yet `all.Or(x)` and `x.Or(all)` both narrow to `x`.
- **Why it matters:** S1/S4 wrong or unbounded results; published impact YES.
- **Fix:** merge shapes with a defined precedence; null = true in `Or`.
- **Related:** none. Needs a Domain-level WP (proposed FS-DR-07).

### CAND-203 · HIGH · EXECUTED · B3 CONFIRMED
- **Location:** `src/Dsr.Architecture.Analyzers/DSR0007_DomainEventDispatcherBoundaryAnalyzer.cs:30-41,133-159`.
- **Observed:** the allow-list names the assembly `Dsr.Architecture.Application.Abstractions`, which does not exist (that is a
  namespace). A consumer dispatcher using only `IOutboxWriter` gets 6× `error DSR0007`, even on the interface being implemented.
  The repo tests compile stubs in the same assembly, which masks it (`AnalyzerTestHarness.cs:46-48`).
- **Fix:** match by symbol; test with metadata references.
- **Related:** CAND-210/211 (analyzer wiring).

### CAND-204 · HIGH (consumers; no framework code uses it) · EXECUTED · B4 CONFIRMED (narrowed)
- **Location:** `src/Dsr.Architecture.TryCatch/TryCatchExtensions.cs:94-161`.
- **Observed:** `Catch(Task)` runs on success, and `Finally(Task)` (the only Finally overload) starts before `Apply` and runs
  concurrently with Try. The `Func<Exception,Task>` Catch overload is correct.
- **Fix:** `[Obsolete]` the Task overloads with a removal version and add `Func<Task>` overloads (contract change, ADR).
- **Related:** REL-049 covers only the Console write; published impact LIKELY YES.

### CAND-207 · HIGH · STATIC
- **Location:** `src/Dsr.Architecture.EventSourcing` (`IEventStore.cs:22-43` keyed by Guid; `IEventSourcedRepository.cs:11-40`
  generic over TId) and `Domain/Aggregates/AggregateRoot.cs:22,43-49` (protected Version setter, no rehydration hook).
- **Observed:** the event-sourcing contracts cannot be implemented against the framework's own aggregate without reflection.
  Non-Guid ids cannot address the store.
- **Why it matters:** S5 contracts are unusable as published, while README sells "Event Sourcing".
- **Fix:** an ADR to fix the contracts before 2.0 (effort S), keeping the Contracts-only tier.
- **Related:** GAP-412, DEBT-110.
- **Not cross-checked by execution:** there is no implementation to run. Two areas (R2-infra, R4) reached it independently by reading the code.

### CAND-209 · HIGH (masked today) · EXECUTED at key level · B7 CONFIRMED (wider)
- **Location:** `…EntityFramework/CompiledQueries/Extensions/SpecificationFingerprintShapeKeyGenerator.cs:42-95`.
- **Observed:** compiled-query keys collide for different Include targets, Paging values (Skip/Take are baked as constants),
  OrderBy member/direction, projection result type, and Cardinality. Once REL-002/003 are fixed this means wrong-page data or
  `InvalidCastException`.
- **Related:** **widens REL-005**; add to FS-REL-03 acceptance.

### CAND-304 (= R3 DEBT-314, R2 B10) · HIGH · EXECUTED (mongo:7.0) · B10 CONFIRMED
- **Location:** `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Outbox/MongoOutboxRepository.cs:53-80`.
- **Observed:** the claim is `Pending → InProgress` with no lease. After a crash mid-batch, a second dispatcher claims 0 messages
  and the messages stay InProgress forever.
- **Related:** ContractMatrix §4 "Crash after claim · Mongo" is UNVERIFIED and should read BROKEN; extends REL-035; WP-09.

### CAND-305 (= R3 DEBT-303, R6 AIX-607) · HIGH · EXECUTED · B11 CONFIRMED
- **Location:** `Mongo/Repositories/MongoReadRepository.cs:201-207`, `Dapper/DapperReadRepository.cs:172-178`.
- **Observed:** the `[Obsolete]` replacements for `IAnalyticsSpecification` (`CountSpecification`, `SumSpecification`) fail at
  runtime on Mongo and Dapper with a Validation error asking for the obsolete interface. EF accepts them.
- **Why it matters:** Cardinal Rules 4 and 5; the deprecation has no working replacement on two providers.
- **Related:** SIMPLIFICATION-001, REL-006.

### CAND-306 (= R4 GAP-406) · HIGH · EXECUTED · B12 CONFIRMED
- **Location:** `EDA.Abstractions/Bus/PublishOptions.cs:9-16`, `EDA/Bus/EnvelopeFactory.cs:44-68`.
- **Observed:** `ScheduledAtUtc` is never read, so a "deliver in 1 h" message is published immediately with Success.
  `TimeToLive` only becomes a header that nothing enforces.
- **Fix:** reject non-null values until implemented (defect fix), or remove them from 2.0 (ADR).

### CAND-307 (= R2 B14, R4 GAP-407, R1 DEBT-109) · HIGH · EXECUTED (5 independent runs)
- **Observed:** a fresh consumer referencing only `Dsr.Architecture.Application` 2.0.0 fails restore with NU1605
  (M.E.DependencyInjection.Abstractions 10.0.15 vs 10.0.3). `Infrastructure.EDA` 1.0.5 has the same trap. The cause is floating
  `10.0.*` versions baked in at pack time.
- **Fix:** central package management, no floating versions in `src/`.
- **Related:** BUILD-DEPS-001 (lists 5 of 22 floating refs), REL-043.

## 2. MEDIUM and LOW candidates (index; full blocks in the annex)

| ID | Sev | Label | Summary | Related |
|---|---|---|---|---|
| CAND-109 | MEDIUM | EXECUTED | Validation/authorization run outside logging, metrics, tracing and exception handling; a throwing validator escapes `Send`; unauthorized callers receive validation details (R3 DEBT-310 merged) | WP-02c |
| CAND-110 | MEDIUM | EXECUTED | Correlation id as a metric tag (unbounded cardinality) on 3 instruments | WP-14 |
| CAND-111 | MEDIUM | EXECUTED | `ExceptionHandlingBehavior` rethrows every `OperationCanceledException`, including HttpClient timeouts | WP-14 |
| CAND-112 | MEDIUM | EXECUTED | ProblemDetails status from the first error, `category` from `PrimaryCategory` (400 labelled Critical) | — |
| CAND-114 | MEDIUM | EXECUTED | `Map`/`Combine`/`GetValueOrThrow` crash on `default(Outcome<T>)`; add to REL-046 evidence | REL-046 |
| CAND-116 | MEDIUM | STATIC | The idempotency retry loop also wraps `CompleteAsync`, so a durable store conflict after commit re-runs the handler | WP-11 |
| CAND-205 | MEDIUM (cross-check lowered it from HIGH) | EXECUTED | Transient `Entity<TId>` instances compare equal (HashSet keeps 1 of 2); hash changes after Id assignment | FS-DR-07 |
| CAND-208 | MEDIUM (lowered from HIGH) | EXECUTED | `UseBoundedCache=true` sets SizeLimit on the app's shared `IMemoryCache`, breaking unrelated app code | FS-REL-03 |
| CAND-210 | MEDIUM | STATIC | Analyzers wired nowhere; `DSR_RES_001/002` WarningsAsErrors is a no-op (= DEBT-102) | FS-DR-03 |
| CAND-211 | MEDIUM | EXECUTED | Analyzer false negatives: DSR_DOM_001 dead (abstract type); DSR_RES_001 bypasses; DSR0005 misses the broker port | FS-DR-03 |
| CAND-212 | MEDIUM | EXECUTED | `ValidationCollector` never resets: one failed validation poisons the aggregate | §R.6, ADR-REL-004 |
| CAND-213 | MEDIUM | EXECUTED | Utilities mutate inputs, alias instances, parse with the current culture (`"1.5"` → 15 under es-CO) | WP-18 |
| CAND-214 | MEDIUM | EXECUTED | TryCatch swallows cancellation and returns default; a synchronous throw escapes `.Try()` | WP-18 |
| CAND-215 | MEDIUM | STATIC | EF compiled path drops the CancellationToken; `GetAsync(spec)` materializes every match | FS-REL-03 |
| CAND-216 | MEDIUM | STATIC | Snapshot/upcasting contracts cannot do what they document; `EventType` = short type name | GAP-412 |
| CAND-219 | MEDIUM | EXECUTED | Provider 1.0.4, Utilities 1.0.5 and TryCatch 1.0.0 are same-version/different-content vs nuget.org | REL-043 |
| CAND-308 (= R3 DEBT-304, B9) | MEDIUM (lowered from HIGH) | EXECUTED | Mongo `MongoEntity.Version` hides `AggregateRoot.Version`; `IncrementVersion()` is ignored on Mongo (divergence from EF); `"validator": {}` persisted | WP-08 |
| CAND-113 | LOW | EXECUTED | Pipeline-built failures never carry the ingress correlation id | — |
| CAND-115 | LOW | EXECUTED | Dispatch doc says "after commit"; actual order is begin → handler → dispatch → commit; two `IDomainEventDispatcher` → CS0104 | FEAT-701 |
| CAND-117 | LOW | EXECUTED | Two failures with identical errors compare unequal | — |
| CAND-118 | LOW as a defect / HIGH as AI hazard (AIX-605, A2) | EXECUTED | `new Outcome<T>()`, `new Outcome()`, `new PagedOutcome<T>()` are successes; root cause of CAND-101 | WP-15 |
| CAND-217 | LOW | EXECUTED | `Entity<TId>.Id` getter throws after a write through `IEntity.Id` | — |
| CAND-218 | LOW | STATIC | Domain.Specifications README names nonexistent methods; dead nullable branches in `SumSpecification` | WP-17 |

## 3. Updates to existing register entries (proposals, not applied)

| REL | Proposed update | Evidence |
|---|---|---|
| REL-005 | Widen the scope: include targets, paging values, OrderBy member/direction, projection type, cardinality (CAND-209) | XCHK-B B7 |
| REL-025 | Root cause: `KafkaMessageMapper.ParseUtc` passes `DateTimeStyles.RoundtripKind` with `AssumeUniversal`/`AdjustToUniversal` → `ArgumentException` on every framework message | E2 transcript (EXECUTED) |
| REL-037 | `OutcomeIdempotencyStore` **does** exist in Infrastructure.EDA (unregistered); the catch-all is at `TransactionBehavior.cs:77-93`; scope widened by CAND-108 | XCHK-A |
| REL-041 / ADR-REL-007 | The atomicity part has no owner (ADR-REL-007 never mentions multi-context); CAND-301/302 provide the repros | XCHK-A A10 |
| REL-043 | Add Provider 1.0.4, Utilities 1.0.5 and TryCatch 1.0.0 (CAND-219) | XCHK-B B1/B8 |
| REL-046 | Add `new Outcome<T>()`/`new PagedOutcome<T>()` (CAND-118) and the Result combinator crashes (CAND-114) | XCHK-A A2 |
| REL-047 | Status STATIC → REPRODUCES: a second call on a shared client fails with `FormatException` on `Authorization` | R2-infra (EXECUTED) |
| REL-049 | The TryCatch Console part is EXECUTED (329 bytes to stdout) | R2-infra |
| ResidualRisks §7 | Mongo also references nuget.org TryCatch; no provider uses it in code | XCHK-B B8 |
| ContractMatrix §4 | "Crash after claim · Outbox Mongo": UNVERIFIED → BROKEN (CAND-304) | XCHK-B B10 |
