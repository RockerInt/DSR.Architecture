# 06 — Target Design: Consumer-Facing Agent Material (R8)

Design only; nothing here is built. Based on [05](05-AI-Friendliness.md) (R6 assessment, R7 experiment).
Statements are **recommendations** unless labelled FACT.

## 1. Design principles (derived from the evidence)

1. **Framework changes beat documentation.** In R7, the most expensive failures came from missing seams, broken defaults and
   silent misconfiguration, not from missing prose. GAP-402 cost iterations in all 3 runs; missing implementations in all 3;
   NU1605 in 2. A skill that documents a workaround for GAP-402 becomes wrong the day GAP-402 is fixed. §6 therefore comes
   before the skill in the roadmap.
2. **One source of truth, many renderings.** The package READMEs, the skill reference files and `AGENTS.md` must be generated
   from, or verified against, the same compiled snippets. Hand-maintained copies drifted in every case observed (AIX-602/603/606).
3. **Every snippet compiles and runs in CI.** This extends the WP-02a `ReadmeSnippetTests` mechanism from "registration blocks
   in 4 READMEs" to "every C# block in every shipped Markdown file".
4. **Progressive disclosure.** The always-loaded part stays under ~2.5k tokens. Per-capability references load only when a task
   needs them.
5. **State maturity honestly.** Every capability page opens with its ContractMatrix tier (ADR-REL-010: Stable / Preview /
   Contracts-only / Not supported). The skill must never recommend a component whose tier is below what the scenario requires.

## 2. Structure

```
consumer-skill/                         (source; lives in the repo, see §4)
├─ SKILL.md                              ~2k tokens, always loaded
├─ reference/
│  ├─ architecture-selector.md           system shape → packages + patterns (table, ~1.5k)
│  ├─ domain.md                          AggregateRoot<TId>, Entity, DomainEvent, Validator.Against, Outcome, ErrorCatalog
│  ├─ persistence-ef.md                  AddEfPersistence builder, specs, UoW, EF model conventions (Ignore Validator/DomainEvents until fixed)
│  ├─ persistence-mongo.md               (tier banner: Preview)
│  ├─ persistence-dapper.md              (tier banner: Preview/alpha, supported spec subset per ADR-REL-006)
│  ├─ specifications.md                  criteria, And/Or semantics, paging, projections, what each provider translates
│  ├─ application-pipeline.md            AddApplicationPipeline (WP-02c), behaviors, order, idempotency, error policy
│  ├─ api-edge.md                        ToHttpResult, ProblemDetails, status map, what is (not) exposed to clients
│  ├─ messaging-outbox-inbox.md          outbox (EF), inbox (WP-11), domain-event → outbox bridge
│  ├─ transport-kafka.md / transport-nats.md / transport-inmemory.md
│  ├─ caching.md                         .WithCaching() (WP-02b), what is cacheable, invalidation limits
│  ├─ observability.md                   ActivitySource/Meter names, OTel wiring, health checks
│  └─ event-sourcing.md                  "Contracts only: no store ships" + what to implement yourself
├─ recipes/
│  ├─ S1-crud-monolith.md                full verified walkthrough (project layout, registration, 1 aggregate, tests)
│  ├─ S2-modular-monolith.md             one context per module, in-process events, boundary test
│  ├─ S3-reliable-messaging.md           outbox + inbox + transport + idempotency, Testcontainers tests
│  ├─ S4-read-heavy.md                   caching + compiled queries + read models (states what is not supported)
│  ├─ S5-event-sourced.md                (NSC today: explains contracts-only and the gap)
│  └─ S6-ha-distributed.md               (mostly NSC: lists what the framework does not provide)
├─ anti-patterns.md                      the top-10 mistakes table from 05 §3.2, each with the right form
├─ verify.md                             commands the agent MUST run (below)
└─ snippets/                             *.cs compiled + executed by CI; Markdown includes them by region
```

### 2.1 SKILL.md content (outline)

- **When to use:** the repository references any `Dsr.Architecture.*` package, or the user asks for Clean Architecture/DDD
  on .NET with this framework.
- **Decision guide:** 6 lines → `architecture-selector.md`.
- **Hard rules** (each one a single line, each backed by an analyzer or startup check where one exists):
  1. Results are `Outcome`/`Outcome<T>` (namespace `Dsr.Architecture.Result`). Never discard one; never `new Outcome<T>()`.
  2. Aggregates inherit `AggregateRoot<TId>`; no public setters; validation through `Validator.Against`.
  3. Filtering only through `Specification<TId,TAggregate>`; no inline LINQ in handlers.
  4. Commands mutate through the pipeline; no manual `SaveChangesAsync` in handlers.
  5. One registration call per provider context (builder); never the `[Obsolete]` methods.
  6. Domain, Application and Infrastructure references point inward (with a test template in the recipe).
  7. Use only capabilities whose tier the selector marks as supported for your scenario.
- **Verification:** "Before you finish, run the commands in `verify.md`."
- **Pointers:** a table of capability → reference file.

### 2.2 verify.md (what the agent must run)

- `dotnet build -warnaserror` with `Dsr.Architecture.Analyzers` referenced. After FS-DR-03 it arrives transitively.
- A host start smoke test with `ValidateOnBuild=true, ValidateScopes=true`. Once FEAT-704 (startup diagnostics, in FS-REL-02b/c/d) exists, also the framework’s
  `IStartupDiagnostics` (or equivalent) report.
- The architecture test from the recipe (layer references; module isolation for S2).
- Integration tests against real infrastructure (Testcontainers) for every provider/transport used.

## 3. Multi-agent interoperability (one source, three agents)

| Agent | Entry file | How it is produced |
|---|---|---|
| Claude Code | `SKILL.md` + `reference/` (skill folder or plugin) | the source itself |
| Codex CLI | `AGENTS.md` (repo root of the consumer) | generated: SKILL.md "hard rules + decision guide + pointers" rendered with relative links to `reference/` |
| Gemini CLI | `GEMINI.md` (or `AGENTS.md` via `contextFileName`) | same generated file |
| Any agent / web | `llms.txt` + `llms-full.txt` at the docs site or in the package | generated index + concatenation |

A generator, e.g. `tools/Dsr.ConsumerDocs`, renders the three entry files from `SKILL.md`. CI fails if the generated files
are stale. Reference files are shared verbatim; only the entry file differs.

## 4. Versioning and distribution

**Recommendation: (A) in-repo source + (B) shipped inside the packages, with (C) a plugin as a thin wrapper.**

- **(A) Source of truth:** `docs/consumer/` (or `consumer-skill/`) in this repo, versioned with the code. A PR that changes
  public API must update the snippets, or CI fails (snippets compile against the PR's packages).
- **(B) Package content:** each package ships its own `README.md`, generated from the matching `reference/*.md` plus that
  package's snippets, plus XML docs. A meta-package or the `Dsr.Architecture.Result` package (every consumer has it) ships
  `contentFiles/any/any/dsr-agent/…`, i.e. SKILL.md + references + AGENTS.md template. It is **not** copied into the project
  automatically. A `dotnet dsr agent-init` tool, or a template item, copies it on request, so consumer repos do not get
  surprise files.
- **(C) Claude Code plugin / skill marketplace entry:** pins a framework version range, and pulls the same files from the
  release artifact.
- **Version coupling:** the skill version equals the release train version (2.0.x). Each reference file states the minimum
  package versions it is verified against. A release cannot publish if the skill's snippets fail against the packages being
  released (add to the release preflight).

## 5. Verification of the material itself

1. **Snippet compilation and execution (every PR):** extend `ReadmeSnippetTests` into a `ConsumerDocsTests` project.
   - It extracts every ```` ```csharp ```` block, or includes `snippets/*.cs` by region.
   - It compiles them against the packed packages, not project references, which also catches packaging defects such as NU1605.
   - It executes the ones marked `run`, with Testcontainers where needed.
2. **Recipe end-to-end tests (nightly):** each `recipes/S*.md` has a matching runnable solution under
   `tests/ConsumerRecipes/`, built from the recipe text by the extractor.
3. **Agent evaluation (per release, and on demand):** rerun the R7 harness (`annex/experiments/run-experiment.sh`) with the
   skill installed, ×3 runs × {Claude Code, Codex CLI, Gemini CLI}.
   - Track: build, tests, distinct compile-error sites, host-implemented seams, bypassed components, iterations.
   - Release target (proposal): S1 and S3 green in ≥ 2/3 runs per agent, 0 bypassed components, ≤ 8 iterations for S1.
   - This is an evaluation, not a required CI check: it costs money and is non-deterministic.

## 6. Framework changes that make agents succeed (higher leverage than docs)

| # | Change | Fixes (evidence) | Roadmap |
|---|---|---|---|
| 1 | `GenerateDocumentationFile=true` + README for every package + SourceLink/symbols | AIX-609, DEBT-307/108 | FS-DR-01 |
| 2 | Correct the 2 copied READMEs and every `Result` → `Outcome`; compile every C# block | AIX-602/603/606 | FS-DR-02 (with WP-17) |
| 3 | Ship analyzers transitively (in `Result`), fix DSR0007/DSR_DOM_001, add **DSR_RES_003: discarded Outcome** and **DSR_RES_004: `new Outcome<T>()`** | AIX-604/605, CAND-203/211 | FS-DR-03 |
| 4 | Default implementations for `IDomainEventCollector`, the Application `IDomainEventDispatcher` (→ `IOutboxWriter`/`IEventBus` bridge) and `IEventContextAccessor`, registered by the builders | GAP-404, REL-036/037, E1–E3 | WP-02c/02d scope extension + FS-DR-09 |
| 5 | Builders fail at startup with actionable messages for: missing compiled-query registration, missing handler assemblies, TransactionBehavior without a transactional UoW | AIX-610, GAP-413, REL-037 | FS-REL-02a-EF-PROBE / WP-02c |
| 6 | An EF model convention for `AggregateRoot<TId>`, e.g. `modelBuilder.ApplyDsrConventions()`, or remove `Validator` as public state (ADR-REL-004 option C, §R.6) | AIX-601, REL-022 | ADR decision D3 |
| 7 | `dotnet new dsr-api` (S1) and `dotnet new dsr-service` (S3) templates generated from the recipes, plus an architecture test | R7 iteration counts | FS-DR-12 (after 2.0) |
| 8 | Central package management + pinned versions (no NU1605 for consumers) | CAND-219, DEBT-109/312 | FS-DR-04 |
| 9 | Remove coexisting paths before 2.0: two `IDomainEventDispatcher`, two `IEventSourcedRepository`, `[Obsolete]` analytics where replacements fail on 2 providers, three transport registration styles | AIX-607/614, DEBT-303/309 | FS-DR-05 |

## 7. Context cost budget

| Load | Content | Budget (tokens) |
|---|---|---|
| Always | SKILL.md | ≤ 2,000 |
| Per task | architecture-selector.md + 1 recipe | ≤ 5,000 |
| On demand | 1–3 capability references | ≤ 3,000 each |
| Typical S1 task | SKILL + selector + S1 recipe + EF + domain | ≈ 12,000 |
| Typical S3 task | SKILL + selector + S3 recipe + EF + outbox/inbox + Kafka + pipeline | ≈ 20,000 |

This is comparable to today's ~11–14k tokens of README reading. With every snippet verified, it should replace the 18–24
exploratory build iterations observed in R7. That replacement is a hypothesis to measure with the evaluation in §5.3.

## 8. Governance prerequisite

CLAUDE.md §A currently forbids the maintainer persona from writing getting-started or README usage code. Building this material
requires an explicit carve-out:

> "Consumer documentation that is compiled and executed in CI (package READMEs, consumer skill, templates) is part of the
> public contract and is in scope."

That is a constitutional change. Only the maintainer can make it (decision D5).
