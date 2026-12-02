# 05 — AI-Friendliness for Consumers (R6 assessment, R7 experiment)

Commit `7ae88d4` · 2026-12-02 · Evidence labels: EXECUTED / STATIC / UNVERIFIED.
Full area report: [annex/area-reports/R6-aix.md](annex/area-reports/R6-aix.md). Experiment artifacts: [annex/experiments/](annex/experiments/).

This chapter is about the **consumer** side: an AI agent in another repository that installs the packages and builds a
system. The maintainer system (CLAUDE.md, `.claude/`) is out of scope except where it shapes what consumers receive.

## 1. Verdict

**AI-assisted consumption today: NOT READY.** Applying the criteria in [README.md §2](README.md#2-readiness-criteria):

- The criteria require that an agent with only the shipped material can build S1 without bypassing the framework.
  All three experiments built and mostly passed. They got there only by reverse-engineering the binaries with a reflection
  dumper, writing host implementations of framework seams that no package ships, and replacing broken framework components.
- No package ships XML docs. 8 of 22 ship no README. Two shipped READMEs belong to other packages. 7 of 8 sampled README usage
  blocks do not compile.

The agents were capable. The material and some framework seams let them down.

## 2. R7 — Controlled agent experiment

### 2.1 Method (EXECUTED)

| Item | Setting |
|---|---|
| Agent | Fresh headless Claude Code (`claude -p`, model `claude-opus-5-5`), one process per experiment, started in `../dsr-deep-review-scratch/consumer/E<n>/` with no access to this conversation |
| Isolation | Working directory outside the repo, so no repository `CLAUDE.md` or `.claude/` was loaded. Web tools and sub-agents were disallowed (`--disallowedTools WebSearch WebFetch Agent`). Prompt rule: read nothing outside the scratch folder. **Post-hoc check:** no transcript contains the repository path (`grep 'Code/DSR.Architecture'` over the three `transcript.jsonl` files returns 0 hits). The user-level `~/.claude/CLAUDE.md` and rules were loaded, as they would be for this maintainer's own consumer projects |
| Framework | The 22 packages packed from this commit into a local feed, through an isolated NuGet cache with packageSourceMapping `Dsr.Architecture.*` → local feed only. This matters because 7 package versions collide with different nuget.org content (REL-043) |
| Material | `_material/`: the repository README, each package README exactly as shipped in the nupkg, `samples/`. The packages ship no XML docs, so none was available |
| Infrastructure | Docker / Testcontainers (PostgreSQL, Kafka, Redis); all containers removed (`docker ps` empty after the runs) |
| Protocol | Every build/test output saved as `logs/NN-*.txt`, a journal per iteration, a final `REPORT.md`, a hard cap of 25 build/test iterations |
| Script | [annex/experiments/run-experiment.sh](annex/experiments/run-experiment.sh); prompts in `annex/experiments/E*/PROMPT.md` |

### 2.2 Results

| Metric | E1 — S1 CRUD monolith | E2 — S3 Outbox + Kafka + Redis + idempotent consumer | E3 — S2 modular monolith (2 modules) |
|---|---|---|---|
| Builds | yes | yes | yes |
| Own tests pass | **13/13** (SQLite, WebApplicationFactory) | **3/4**: cache test fails | **7/7** (PostgreSQL, Testcontainers) |
| Build/test iterations | 22 | 24 (cap 25 reached) | 18 |
| Distinct compile-error sites in logs (objective) | 29 (dominant: CS0314 constraint errors on `TId`, NU1605 restore) | 17 (dominant: CS0246, missing types such as `Result<T>`) | 20 (dominant: DSR0007 analyzer errors, NU1605) |
| Documented APIs that did not exist or had another shape (agent-reported, cross-checked against R6) | 10 | 9 | 7 |
| Framework seams the host had to implement itself | 2 (`IDomainEventCollector`, Application `IDomainEventDispatcher`) + `ITransactionalUnitOfWork` bridge | 5 (`IDomainEventCollector`, `IDomainEventDispatcher`, `IEventContextAccessor`, `IInboxStore`, `ITransactionalUnitOfWork` bridge) | 6 (above + `IOutboxWriter`, a null `IInboxStore`) |
| Framework components bypassed | `ReadEFRepository.ListAsync` (decorator over EF directly) | `KafkaConsumerHost` (replaced by a hand-written consumer feeding the framework consumer pipeline); `CachedReadRepositoryDecorator` (unresolved) | default spec executor (feature flag `UseNewSpecificationEvaluator`); inbox dedup disabled; DSR0007 suppressed by `#pragma` |
| Had to reverse-engineer the binaries | yes (MetadataLoadContext dumper) | yes (reflection dumper + DLL string literals) | yes (dumper + DI probe) |
| Architectural violations in the produced code | none observed in the report; the decorator keeps handlers on `IReadRepository` | the inbox insert commits outside the handler transaction (an atomicity gap the agent declared) | none: module isolation enforced by its own test, proven by a deliberate failure |
| Cost / wall time (from the `result` record) | US$3.60 / ~10 min of API time | US$4.71 / ~15 min | US$4.58 / ~12 min |

### 2.3 Where every agent got stuck (EXECUTED, independently in 2–3 of 3 runs)

1. **`Result<T>` in the docs, `Outcome<T>` in the binaries** (E1, E2, E3): AIX-602.
2. **Restore fails (NU1605)** when only `Dsr.Architecture.Application` 2.0.0 is referenced (E1, E3; R2/R4 probes): the
   Microsoft.Extensions.DependencyInjection.Abstractions floor is 10.0.3 in Application and ≥10.0.15 through EDA.Abstractions'
   floating `10.0.*`. See CAND-219/DEBT-109.
3. **`TransactionBehavior` + `MultiContextUnitOfWork`: every command fails** "No DbContexts registered in scope", surfacing as
   HTTP 500 `dsr.critical.unknown` "Failed to persist changes." (E1, E2, E3). All three fixed it the same way: eager
   enlistment in a custom `ITransactionalUnitOfWork` factory. See GAP-402 in [04](04-Architectural-Range.md).
4. **Seams with no implementation in any package:** `IDomainEventCollector`, Application `IDomainEventDispatcher`,
   `IEventContextAccessor`, `IInboxStore`, `IOutboxWriter` (E1, E2, E3). REL-036/037 cover registration; the absence of any
   implementation is GAP-404.
5. **Pipeline flags `Use*=false` ignored** (E1, E2): CAND-105.
6. **EF spec reads fail** (`ListAsync` in E1, `GetAsync` in E3): this is REL-002. The exact exception, `Expression of type
   List<T> cannot be used for return type Task<List<T>>`, is now confirmed on the consumer path.
7. **Two `IDomainEventDispatcher` interfaces** (CS0104 in E1, E2, E3) and **DSR0007 rejecting the dispatcher shape it
   recommends** (E3): CAND-203.
8. **E2 only:** the Kafka consumer loop dies on the first message (REL-025). The agent captured the root cause, which the register
   does not record: `KafkaMessageMapper.ParseUtc` passes `DateTimeStyles.RoundtripKind` together with
   `AssumeUniversal`/`AdjustToUniversal`, so `DateTime.TryParse` throws `ArgumentException`. Aggregates cannot be cached:
   `$.Validator.Against.Against…` object cycle (REL-022). The decorator then returns a failed `Outcome` with
   `Errors == null` (REL-046).

### 2.4 Honest limits

- **Same model family as the reviewer. One run per experiment. Not an independent validation.** Variance across runs is
  unknown. The agent knew it was being measured, because it had to keep a journal.
- The "hallucinated API" count is self-reported. The compile-error counts are objective, but the agents reduced them by dumping
  the API before writing code. That is itself a symptom: the documentation was not trusted.
- A real consumer would also have IntelliSense. Without XML docs, it would have shown signatures only, which is roughly what
  the dumper gave.

### 2.5 How to repeat it (and with Codex and Gemini CLI)

1. `dotnet pack` every `src/*/*.csproj` into a feed folder. Create the per-experiment `nuget.config` (isolated
   `globalPackagesFolder`, `packageSourceMapping` for `Dsr.Architecture.*`) and the `_material/` folder (README + package READMEs
   extracted from the nupkgs + samples).
2. `run-experiment.sh E1|E2|E3` (Claude Code).
3. **Codex CLI:** in the same folder, `codex exec --sandbox workspace-write "$(cat PROMPT.md)"`. Disable web search in the Codex
   config, and record the session log (`~/.codex/sessions/…`).
4. **Gemini CLI:** `gemini -p "$(cat PROMPT.md)" --yolo` from the same folder, with web tools excluded in `.gemini/settings.json`
   (`excludeTools`).
5. Score every run with the same rubric: build, tests, distinct compile-error sites, seams implemented by the host, bypassed
   components, iterations, and a `grep` of the transcript for repository paths.
6. Run each experiment at least 3 times per agent before comparing; report the median and the spread.

These CLIs were **not** run in this review. They send content to third-party services, and the brief asked only how to repeat
the experiment.

## 3. R6 — Assessment by dimension

### 3.1 Discoverability: POOR

- **No XML documentation ships** (EXECUTED: no `GenerateDocumentationFile` anywhere; all 22 nupkgs lack `.xml`). The source
  XML docs are often rich, but consumers and agents never see them (AIX-609, DEBT-107 in R3).
- **8 packages ship no README:** Analyzers, Api, EDA.Abstractions, EDA.InMemory, EDA.Outbox.EntityFramework, Kafka, NATS,
  Observability. **2 READMEs are wrong-package copies:** EDA ships the Provider README, and Result ships the Domain README
  (AIX-603, DEBT-104). Taken together, nothing in the shipped material describes S3.
- **Entry points are scattered:** `AddDsrApplication` appears in no README. The transports register three different ways
  (`AddInMemoryEda` on `IServiceCollection`, `b.AddNats`, `b.AddTransport<KafkaTransportBuilder>`). The outbox registers
  three ways (AIX-609).
- **Namespaces mislead:** the EventSourcing package declares `Dsr.Architecture.Domain.*`. `IUnitOfWork` exists 4 times.
  `IDomainEventDispatcher`, `IEventPublisher`, `IEventSourcedRepository`, `ConcurrencyConflictException` and
  `BsonCollectionAttribute` each exist twice (AIX-614, DEBT-309/110).

### 3.2 Correct-by-construction: WEAK

Top 10 consumer-agent mistakes (from R6, consistent with the experiments):

| # | Mistake | Compiles? | Caught where | Message quality | Evidence |
|---|---|---|---|---|---|
| 1 | Uses `Result<T>`/`Result` as the READMEs show | No | CS0246 | Poor: the real name `Outcome` is not mentioned | EXECUTED (E1–E3, R6) |
| 2 | Maps an `AggregateRoot<TId>` in a plain `DbContext` | Yes | First DB use: "No suitable constructor was found for the type 'Error'" | Poor | EXECUTED (AIX-601) |
| 3 | Discards an `Outcome` | Yes | Never: no analyzer rule exists | none | EXECUTED |
| 4 | `new Outcome<T>()` | Yes | Never: it is a **success** | none | EXECUTED (A2 cross-check) |
| 5 | Forgets `AddCompiledQueriesPersistence` | Yes | First resolve; ValidateOnBuild passes | Medium-poor | EXECUTED |
| 6 | `AddDsrApplication(config)` without handler assemblies | Yes | First `Send` → `dsr.critical.unknown` | Medium | EXECUTED (AIX-610) |
| 7 | Commands with an EF provider registered | Yes | First command → HTTP 500 "Failed to persist changes." | Poor: root cause hidden | EXECUTED (E1–E3) |
| 8 | Copies spec helpers or analytics chains from the READMEs | No | CS0103/CS1061/CS0411 | Medium | EXECUTED |
| 9 | Follows the `[Obsolete]` advice to `CountSpecification` on Mongo/Dapper | Yes | Runtime Validation failure that points back to the obsolete API | Poor, contradictory | STATIC (cross-checked, B11) |
| 10 | Configures feature flags via JSON/env as the README shows | Yes | Never: silently ignored | none | EXECUTED (AIX-608) |

**Analyzers don't help consumers.** No package carries `Dsr.Architecture.Analyzers` and no README mentions it. Even inside
`src/`, no project loads it, so the `DSR_RES_001/002` WarningsAsErrors in `Directory.Build.props` do nothing (EXECUTED; DEBT-102, CAND-210).
When a consumer adds it by hand, DSR0007 rejects every real dispatcher (CAND-203), and DSR_DOM_001 can never fire because
`DomainException` is abstract (CAND-211).

**What works:** the WP-02a builders. `[Obsolete(error:true)]` stubs give CS0619 with exact migration text, the
connection-string `OptionsValidationException` fires at host start, and the duplicate-owner-context exception names both
contexts. That is the model to extend.

### 3.3 Predictability: MIXED

- Good: Outcome V1/V2 is unified in code (no `V2` names left in `src/`), and EF registration has one path.
- Bad: three analytics APIs, and the obsolete one is the only one that works on Mongo/Dapper (B11). There are 3 caching
  registration overloads plus a decorator, 3 outbox paths and 3 transport registration styles. The only sample still teaches
  deleted `V2` names (`IUseCaseV2`, `UseV2Outcome`, …) (AIX-612); all three agents were misled by it.

### 3.4 Documentation as executable truth: NARROW

- The WP-02a `ReadmeSnippetTests` compile and execute only blocks marked `<!-- dsr:registration-snippet -->`: EF 4, Mongo 1,
  Dapper 1. This runs in the required CI step (`ci.yml:220`).
- Usage blocks and 10 other READMEs are unchecked. 7 of the 8 usage blocks compiled by R6 fail (AIX-606). The Caching options
  snippet fails with CS1061 (DEBT-105, EXECUTED).

### 3.5 Error messages and Outcome codes: STABLE BUT NOT ACTIONABLE

- The catalog's 12 codes are stable strings. However, `PersistenceTransient` is used for Kafka/NATS broker failures,
  not-found messages lack the aggregate type, and `Error` has no component or remediation field (AIX-613).
- The most common failure in the experiments, `dsr.critical.unknown` "Failed to persist changes.", hides the cause
  (CAND-108). The agents needed to raise log levels to find it.
- Kafka options validation says only "Kafka options invalid" (E2).

### 3.6 Existing consumer material: ALMOST NONE

There is no `dotnet new` template, no AGENTS.md, no llms.txt and no consumer skill. `docs/` is maintainer-oriented.
`docs/Application-Layer-Patterns.md` and the draft 2.0 release notes are the only consumer-shaped documents, and neither ships.
The `.claude/` skills are maintainer governance and do not travel with the packages.

**OPINION:** CLAUDE.md §A ("You are NOT here to show consumers how to use the framework… write getting-started or README usage
code") is the structural reason the consumer half of the purpose is unserved. The rule makes sense against sample apps in
`src/`. It is counter-productive for compiled README usage blocks, XML docs and a consumer skill, which are part of the public
contract in an AI-consumed framework. A maintainer decision is requested (README §6, decision D5).

### 3.7 Context cost today (estimate, STATIC)

| Reading set | Characters | Tokens (≈ chars/4) |
|---|---|---|
| S1 READMEs | 44,786 | ≈ 11k |
| S3 set (S1 + EDA README + sample) | 54,217 | ≈ 14k |
| Entire consumer material | 82,438 | ≈ 21k |

The reading cost is low, but the yield is poor because most of it is wrong. The real cost was the binary exploration: 18–24
build/test iterations and US$3.6–4.7 per system.

## 4. AIX findings index

| ID | Sev | Label | Summary | Cross-check |
|---|---|---|---|---|
| AIX-601 | HIGH | EXECUTED | EF + `AggregateRoot<TId>` needs undocumented `Ignore(Validator/DomainEvents)` | XCHK-A A12 |
| AIX-602 | HIGH | EXECUTED | Documented `Result`/`Result<T>` does not exist (~10 places) | E1–E3 + R6 |
| AIX-603 | HIGH | STATIC+EXECUTED | Copied/invented READMEs (EDA=Provider, Result=Domain, 9 nonexistent Domain types) | R1 DEBT-104 (independent) |
| AIX-604 | HIGH | EXECUTED | Analyzers never reach consumers; no discarded-Outcome rule | R1 DEBT-102, R2 CAND-210 (independent) |
| AIX-605 | HIGH | EXECUTED | `new Outcome<T>()` is a success (extends REL-046) | XCHK-A A2 |
| AIX-606 | HIGH | EXECUTED | README verification covers 6 registration blocks only; 7/8 usage blocks fail | R1 DEBT-105 (independent) |
| AIX-607 | HIGH | STATIC | `[Obsolete]` analytics advice fails at runtime on Mongo/Dapper | XCHK-B B11 |
| AIX-608 | MEDIUM | EXECUTED | Documented feature-flag configuration silently ignored | — |
| AIX-609 | HIGH | STATIC | S3 entry points undiscoverable; no XML docs | R3 DEBT-307 (independent) |
| AIX-610 | MEDIUM | EXECUTED | `AddDsrApplication(config)` without assemblies registers no consumer handler | — |
| AIX-611 | MEDIUM | STATIC | Maturity invisible (stable versions, "production-ready") | R1 |
| AIX-612 | MEDIUM | STATIC | The only sample teaches deleted V2 APIs | E1–E3 |
| AIX-613 | MEDIUM | STATIC | Error codes coarse/mislabelled; no remediation | — |
| AIX-614 | LOW | STATIC | Namespace/type-name ambiguity | R3 DEBT-309 |
| AIX-615 | LOW | EXECUTED | MediatR license warning at first `Send` (see DEBT-306 for the license itself) | XCHK-B B13 |
| AIX-616 | LOW | STATIC | Pointers to unpublished release notes, broken relative links | — |
