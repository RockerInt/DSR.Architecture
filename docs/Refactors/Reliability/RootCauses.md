# Root-Cause Analysis (Phase A §A5)

Verdicts: **CONFIRMED / PARTIAL / REJECTED**. Evidence labels: EXECUTED / STATIC. Defect IDs refer to DefectRegister.md.

## Verdict summary

| Hypothesis | Verdict | Defects explained |
|---|---|---|
| H1 Shared expression model | **PARTIAL**: all three symptom classes confirmed, the *shared* premise rejected | REL-003, REL-004, REL-005, REL-015, REL-019 |
| H2 Cache key vs tenancy | **REJECTED** (tenancy is not a supported feature) | REL-019 is a key-derivation defect |
| H3 Composition root | **CONFIRMED** (one shared cause for the three providers, plus independent composition defects) | REL-001 (shared); REL-010, 031, 036, 037, 038, 041, 042 (independent) |
| H4 Verification gaps | **CONFIRMED** | every REPRODUCES entry |
| H5 Outcome V1/V2 coexistence | **REJECTED** (V1 no longer exists) | none |
| H6 Failure swallowing | **CONFIRMED** (one shared pattern in caching and the hosted loops) | REL-022, 023, 025, 030, 034, 035, 039, 046; partly REL-032/033 |
| H7 Error translation | **CONFIRMED** | REL-008, REL-009 (+ category loss in REL-037) |
| R8 (new) Reflection over the hidden `Id` | **CONFIRMED** | REL-012, 013, 014, 018 |
| R9 (new) Acknowledge-before-durable ordering | **CONFIRMED** | REL-017, 027, 029, 032 |

Defects that remain independent of every hypothesis:

- REL-002 (`CompileAsyncQuery` with `ToList`)
- REL-006 (unspecified cross-provider semantics)
- REL-007 (missing destructive-operation guard)
- REL-011, REL-016, REL-020 (value-type miss test), REL-021, REL-024, REL-026, REL-028, REL-043, REL-044, REL-045

---

## H1. Expression model: PARTIAL

**Claim tested:** one shared visitor or serializer mishandles closure values, non-string constants and negation, causing (a) cache-key
collisions, (b) EF literal failures and (c) Dapper `!x.Flag`.

**Finding (STATIC, confirmed by EXECUTED symptoms):** there is **no shared visitor**. Four independent mechanisms each fail differently:

| Consumer | Mechanism | Closure values | Non-string constants | Negation / bool |
|---|---|---|---|---|
| Cache key | none: `CacheKeyStrategy.cs:155` hashes only aggregate name + spec type | ignored → **REL-019** (EXECUTED) | ignored | ignored |
| EF compiled-query key | `ExpressionFingerprintVisitor.cs:44-59` + `ExpressionStructuralHasher` + `SpecificationFingerprintShapeKeyGenerator.cs:32-51` | shape only, value ignored → REL-005 (STATIC) | **replaced by a `string` constant, so the tree rebuild throws** → **REL-003** (EXECUTED) | `!x` hashes equal to `x` (no `VisitUnary`) → REL-005 |
| EF query plan | same visitor + `ToString().GetHashCode()` (`QueryShapeExtractor.cs:63-73`) | type name only | same throw | — |
| Dapper SQL | `SqlExpressionVisitor.cs` | DisplayClass bound as a parameter → **REL-004** (EXECUTED) | int, bool and decimal work; `== null` is wrong → **REL-015** | **NOT dropped** → **REL-015** (EXECUTED; inverted on PostgreSQL and SQLite, error on SQL Server) |

`ParameterRebinder` and `SpecificationExtensions.And/Or` are correct. They only rebind parameters.

**Explains:** REL-003, REL-004, REL-005, REL-015, REL-019.

**Does not explain:** REL-002. The EF read path fails even with a string literal and with null criteria; its cause is the
`CompileAsyncQuery(… .ToList())` construction.

**Consequence for the plan:** there is no single visitor to fix. WP-03 (EF), WP-04 (Dapper) and WP-12 (cache key) each need
their own fix. They should share **one cross-provider expression conformance corpus**: the §6 list, `x.Qty > 15`, `x.Flag == true`,
`!x.Flag`, captured variables, nullable values, AND/OR and nested properties. The corpus runs against every consumer in WP-01.

## H2. Cache key derivation vs tenancy: REJECTED

**Is multi-tenancy supported and documented? No (STATIC).**

- `tenant` appears in `src/` only as a pass-through EDA envelope header: `EnvelopeHeaders.cs:35-36`, `KafkaHeaderKeys.cs:19`, `NatsHeaderKeys.cs:27`.
- There is no `ITenant`, tenant accessor or query filter.
- There is no mention in `README.md`, `docs/Wiki` or the Caching README.

**Conclusion:**

- The "two customers" collision is a key-derivation defect (REL-019, H1 row 1), not a tenant-isolation defect.
- Any consumer that implements tenancy through spec criteria inherits the leak, so REL-019 is CRITICAL regardless.
- Tenant isolation is recorded as **NOT SUPPORTED BY CONTRACT** in ContractMatrix.md. This is not a work item.

## H3. Composition root: CONFIRMED

**Shared cause (EXECUTED + STATIC).** Every repository-registering extension in EF, Mongo and Dapper maps a 2-arity open-generic
service (`IRepository<TId,TAggregate>`) to a 3-arity implementation (`…Repository<TContext,TId,TAggregate>`).

- MS.DI rejects this while it constructs the provider, before any validation runs. **REL-001** reproduces on all three providers,
  with and without `ValidateOnBuild`, and on the published EF 1.0.5.
- A different open generic cannot fix it, because `TContext` cannot be inferred. The fix needs either closed per-aggregate
  registration or a 2-arity adapter. That changes the registration contract: L3 (ADR-REL-013).

**Independent composition defects (not explained by the shared cause):**

| Defect | Cause |
|---|---|
| REL-010 | `ValidationMode` singleton needs `IValidationStrategy`, which is registered only behind a flag |
| REL-031 | NATS factories need `ConsumerDelegate`, which is never registered |
| REL-036 | missing `IEventContextAccessor` implementation; validator ordering; opaque Kafka validation |
| REL-037 | no `ITransactionalUnitOfWork` or Application pipeline implementations |
| REL-038 | the caching decorator expects closed descriptors |
| REL-041 | `IDbContextAccessor` never registered; ambiguous constructors |
| REL-042 | captive `IndexInitializer`; missing `IOutboxMessageHandler` |

**Why no CI check caught it after PR #5 (STATIC):**

1. No test calls a public `Add*Persistence` extension and then builds the container. `ValidateOnBuild`, `ValidateScopes` and
   `Host.Create*Builder` appear nowhere in `tests/`.
2. Tests construct repositories, connection managers and hosted services directly. Examples: EF `RepositoryFactory.cs:82-89`,
   Mongo `RepositoryFactory.cs:43-49`, NATS E2E `:72-80`.
3. The Mongo DI tests know about the arity rejection (`ServiceRegistrationTests.cs:11-14`) and work around it by hand-registering.
4. Dapper and Kafka have no test project. The Conformance project has no source files.
5. EF.Tests is outside the `.sln`, so the Gate 5 `dotnet test <sln>` skips it.
6. No check is required on `main`.
7. IEG/QGS scoring is static (name and call-graph confidence, `tools/Dsr.Ieg/Mapping/ConfidenceModel.cs:12-38`), so the gates
   reward test proximity, not behavior. This is §R.4 in practice.

## H4. Verification gaps: CONFIRMED

Every REPRODUCES defect survives because of one or more of these gaps:

| Gap | Instances |
|---|---|
| Tests do not exist | Dapper (no project), Kafka (no project), Outbox.EF, Inbox middleware, OutboxDispatcher, InMemory host; Conformance project has 0 source files (EXECUTED: 0 tests discovered) |
| Tests do not run in CI / gates | EF.Tests, Qgs.Tests, Conformance.Tests are outside the `.sln` (skipped by Gate 5); Architecture Gates path-filtered; no required checks |
| Tests discover 0 tests | Persistence.Conformance.Tests (EXECUTED) |
| Tests never resolve through the container | all providers (see H3 §2) |
| Tests replace the component under test with a fake | Caching tests mock `ICacheService` and the key strategy (`CachedReadRepositoryTests.cs:167-200`), hiding REL-019/020/021/022. EF tests force the non-compiled path (`FakeComplexityAnalyzer`), hiding REL-002/003 |
| Tests assert the defect as intended behavior | `Mongo.Tests/Transactions/TransactionTests.cs:97-126` (REL-017); `NatsStartupHostedServiceTests.cs:49-70` (REL-031) |
| Tests use only one literal shape | EF specs use only captured values (`TestEntities.cs:116,178,…`), hiding REL-003 |
| Skips | none (EXECUTED) |

## H5. Outcome V1/V2 coexistence: REJECTED

V1 no longer exists (STATIC):

- `src/Dsr.Architecture.Result` holds only `Outcome`, `Outcome<T>`, `Error`, `ErrorCatalog`, `ErrorCode` and `PagedOutcome`.
- `BannedApis.txt:1-6` records the deletion of V1 `Result`, `ResultStatus`, `ErrorList` and the implicit conversions.
- There is no `LegacyResultAdapter`, `DomainError` type or `DSR_RES_003`. Only `DSR_RES_001`/`002` exist.

The "succeeds but returns failure" defects have other causes:

- REL-012 and REL-014: reflection, R8.
- REL-002: the compiled query.
- REL-022 and REL-023: H6, `default(Outcome)`.

Stale V1 references remain in docs only (L0): `src/Directory.Build.props:19-24` and `src/Dsr.Architecture.Domain/README.md:13-14`.
ADR-REL-009 records the fact and is **not proposed**.

## H6. Failure swallowing: CONFIRMED

There is one shared pattern, **"catch, then return `default` or keep looping"**, and three concrete forms:

1. **`default(Outcome<T>)` as an error value** (REL-046). This is the shared mechanism behind REL-022 and REL-023 (EXECUTED: `Failure(Errors=null)`).
   - `CompositeResiliencePolicy.cs:66,78-82,102-115` and `FallbackPolicy.cs:58-62` return `default(TResult)`.
   - `Outcome<T>` is a struct whose default is a failure with `Errors == null`.
   - Related: REL-039 (inner failure cached as success) and the discarded result of `ExecuteAsync(Func<Task>)` (`:117-127`).
2. **Unobserved hosted loops.**
   - Kafka `Task.Run` (`KafkaConsumerHost.cs:106`) with a narrow catch, so REL-025 dies silently (EXECUTED: no log, host up).
   - NATS runners (`JetStreamSubscriptionHost.cs:101,121-128`) and null loggers: REL-034.
   - OutboxDispatcher catch-all loop: REL-035.
3. **Dispositions that only log.**
   - InMemory Retry/DeadLetter: REL-030 (EXECUTED).
   - Kafka DLQ failure with no `Seek`: REL-032.
   - Mongo and EF outbox mark outcomes discarded: REL-035.

The H6 list names cases that are **not** swallowing:

- NATS startup *rethrows* (`NatsStartupHostedService.cs:86-92`). Its failure is composition (H3, REL-031).
- The inbox does not swallow. Its defect is ordering (R9, REL-029).
- Repository catch-and-translate blocks keep error details (`ReadEFRepository.cs:56-182` etc.). That is correct behavior.

Remaining residue: `TryCatch.cs:39-50` (`Console.WriteLine` and swallow when there is no handler) and `Utilities.cs:97,125-140,931`.
TryCatch is referenced by EF and Dapper but not used in provider code (STATIC). It is a low-risk hygiene item tracked in ResidualRisks.md.

## H7. Error translation: CONFIRMED

There is no per-dialect mapping and no transient classification (EXECUTED + STATIC):

- `EfErrorTranslator.cs:77-87` reads an int `Number` property by **reflection** (FS-ARCH-C-02 exception). `PostgresException` has
  `SqlState` instead, and `DbUpdateException` is not a `DbException`. Result: a PostgreSQL unique violation becomes
  `unknown/Critical` (REL-008, EXECUTED). The SQL Server unique violation is correct (EXECUTED control).
- `TransientSqlNumbers` (`:21`) omits the connection-failure numbers, and `DbException.IsTransient` is not consulted. Result:
  connection failures become `unknown/Critical` on both engines and both providers (REL-009, EXECUTED).
- `DapperErrorTranslator.cs` duplicates the number-only logic.
- Mongo is the only provider that classifies transient errors (`MongoErrorTranslator.cs:61-75`).
- `TransactionBehavior.cs:86-97` then erases whatever category was translated (REL-037).

## R8 (new). Reflection over the hidden `Id` member: CONFIRMED

`Entity` declares `object? Id`, and `Entity<TId>` hides it with `public new TId? Id` (`Domain/Entities/Entity.cs:25,82`).
Any reflection by name is ambiguous:

- Dapper `GetProperty("Id")` throws `AmbiguousMatchException` after the INSERT (REL-012) and before the UPDATE (REL-014),
  on every dialect (EXECUTED).
- The insert-column filter excludes `Id` (REL-013).
- Mongo's BSON class maps collide on `_id` unless a per-`TId` class map is registered, and only ObjectId has one (REL-018, EXECUTED).

The fix inside the providers is a defect fix (L1): look up the declared `TId` property. Changing the `Entity` double-`Id` design
itself is a Domain contract change. It is recorded as a backlog proposal and is not needed for recovery.

## R9 (new). Acknowledge before durable: CONFIRMED

Several components report success or advance state before the effect is durable:

- Mongo `SaveChangesAsync` returns 1 without committing (REL-017, EXECUTED).
- The inbox records "processed" before the handler runs (REL-029, EXECUTED).
- The EF outbox reads without claiming and relies on a row version that Npgsql does not generate (REL-027, EXECUTED on PostgreSQL).
- Kafka stores later offsets past a message whose failure policy did not complete (REL-032, STATIC).

Each needs an explicit state machine (claim → publish → acknowledge; begin → handle → complete). ADR-REL-001, 002, 003 and 007
cover them.
