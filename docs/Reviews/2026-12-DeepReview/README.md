# Dsr.Architecture — Deep Review, December 2026 (Executive Assessment)

**Commit reviewed:** `7ae88d4` (== `origin/main`) · **Date:** 2026-12-02 · **Branch:** `review/deep-2026-12` (local, not pushed)
**Mode:** read-only on `src/`, `tests/`, CI, `.claude/`, the reliability program and pipeline state. Scratch work in
`../dsr-deep-review-scratch/`. Every Docker container started was removed.
**Baseline used:** the reliability recovery program (`docs/Refactors/Reliability/`, REL-001…052). This review does not
re-audit it; it adds what is new and flags what is stale.

## 1. The question and the short answer

> *How far is the framework from its stated purpose, and what is the most effective path to close the gap?*

**Framework half** ("from a simple monolith to a highly distributed, resilient system"):
- **FACT:** today no scenario S1–S6 is supported through the framework as shipped.
  - The simplest path does not work out of the box. EF spec reads fail (REL-002). Every command fails under `TransactionBehavior`
    over EF (CAND-302). The Application package alone does not restore (CAND-307).
  - The distributed path (S3) is designed but nothing that moves a message works yet.
- **OPINION:** the architecture (layering, Outcome, specifications, envelope, composition-time validation) is sound. The gap is
  correctness and completeness, not design.
- After the queued recovery program, S1–S3 become reachable. S4 is partial. S5 and S6 are not served and should be declared so.

**AI half** ("agents in other repos build correct systems with it"):
- **FACT** (controlled experiment, EXECUTED): three fresh agents with only the shipped material built S1, S2 and S3.
  - Each needed 18–24 build iterations.
  - Each had to reverse-engineer the binaries, hand-write 2–6 framework seams that no package ships, and bypass broken components.
- **Causes:**
  - The packages ship **no XML docs**.
  - **8 of 22 packages ship no README**, and 2 READMEs belong to other packages.
  - The documented result type (`Result<T>`) does not exist.
  - **7 of 8** sampled README usage blocks do not compile.
  - The analyzers never reach consumers.
- **OPINION:** this is the largest and cheapest gap to close. Most of it is packaging and docs-as-tests, not new code.

## 2. Readiness criteria

Defined before any verdict was assigned. No numeric scores are used.

| Scope | READY / SUPPORTED when **all** hold |
|---|---|
| **2.0 release** | (1) §R.7: no open CRITICAL register entry in any released package. (2) Every public-API change required by accepted ADRs has landed. (3) Every package passes a packaging check: XML docs, README, package validation/ApiCompat. (4) No package reuses a published version number with different content. (5) README and package claims ≤ ContractMatrix |
| **Scenario Sx SUPPORTED** | A consumer composes it through public registrations only. The advertised behavior is verified against real infrastructure in a required CI job on the commit. No open CRITICAL/HIGH entry on its path. **PARTIAL:** holds for a subset, or needs consumer-written infrastructure. **NOT SUPPORTED:** broken, missing, or CRITICAL open |
| **AI-assisted consumption READY** | (1) A fresh agent given only the shipped material builds S1 and S3 with **0 bypassed components and 0 host-implemented framework seams**, in ≥ 2/3 runs, for at least two agent families. (2) Every snippet in shipped docs is compiled in CI against the packed packages. (3) XML docs ship. (4) Consumer-facing analyzers arrive transitively |

## 3. Verdicts

| Scope | Today | After the queued recovery program | After this review's pre-2.0 additions |
|---|---|---|---|
| **2.0 release** | **NOT READY**: 14 CRITICAL open in the register (13 reproduce, REL-001 partial) + 5 new CRITICAL candidates; 7 same-version/different-content packages; no XML docs | NOT READY unless the candidates below are absorbed | Achievable |
| S1 simple CRUD monolith | **NOT SUPPORTED** | PARTIAL (CAND-302 left: every command fails) | SUPPORTED (with FS-DR-08, amended FS-REL-02c) |
| S2 modular monolith | **NOT SUPPORTED** | PARTIAL (single shared context only; CAND-301 silent partial commit) | PARTIAL → SUPPORTED with FS-DR-08/09 and an S2 recipe |
| S3 reliable messaging | **NOT SUPPORTED** | PARTIAL (EF + Kafka/NATS); Mongo + EDA not supported | PARTIAL (needs FS-DR-09 bridge, CAND-303, FEAT-702) |
| S4 read-heavy | **NOT SUPPORTED** | PARTIAL | PARTIAL (FEAT-706 write invalidation; read models absent) |
| S5 event-sourced | **NOT SUPPORTED** (4 interfaces, no store) | NOT SUPPORTED | Contracts-only, declared (FS-DR-05) |
| S6 highly available | **NOT SUPPORTED** | NOT SUPPORTED (multi-instance outbox/cache only) | Declared NSC beyond outbox/cache safety |
| **AI-assisted consumption** | **NOT READY** (05) | NOT READY: the recovery program does not address packaging or docs | READY is plausible; to be measured with the eval harness (FS-DR-11) |

## 4. Top 10 actions (ordered by leverage per effort)

| # | Action | Why (evidence) | Plan item |
|---|---|---|---|
| 1 | **Register and schedule the 5 new CRITICAL candidates**, and stop packing Provider/Utilities at reused versions | CAND-301 multi-context commit reports success and loses a write. CAND-303: the outbox row is silently lost with a context factory, which the framework's own `AddValidationMode` registers. CAND-107: a command gets another command's cached success. CAND-101: a failed Outcome deserializes as success. CAND-201: Provider returns Success with an empty DTO (unreleased regression). All EXECUTED and independently cross-checked | DefectRegister; FS-DR-08, FS-DR-06/WP-11, FS-REL-15, WP-18 |
| 2 | **Amend FS-REL-02c acceptance: send a command end-to-end** (and make the `Use*` flags real or delete them) | As specified, WP-02c ships a pipeline that fails 100% of commands (CAND-302: reproduced 5 times independently). Flags are inert (CAND-105) | FS-REL-02c |
| 3 | **FS-DR-04: central package management and a real Cardinal Rule 1 gate** | Application 2.0.0 alone does not restore (NU1605, 5 runs). The CI dependency job passed three injected forbidden edges. Providers pull nuget.org TryCatch with Newtonsoft (§F.3) and never use it | FS-DR-04 |
| 4 | **FS-DR-01: ship XML docs and a README in every package** | No package ships XML docs; 8 ship no README. Agents reverse-engineered DLLs in all 3 runs | FS-DR-01 |
| 5 | **FS-DR-02: make the shipped docs executable truth** | `Result<T>` documented, `Outcome<T>` shipped. The EDA README is the Provider README. 7/8 usage blocks fail to compile. The sample teaches deleted V2 APIs | FS-DR-02 (pulled forward from WP-17) |
| 6 | **FS-DR-03: fix the analyzers and ship them with `Result`; add a discarded-Outcome rule** | Analyzers run nowhere (`src/` included). DSR0007 rejects the dispatcher shape it recommends. `new Outcome<T>()` is a silent success | FS-DR-03 |
| 7 | **FS-DR-08: EF unit-of-work correctness** | Prerequisite for any S2/S3 claim (CAND-301/302/303) | FS-DR-08 + ADR (D7) |
| 8 | **FS-DR-09: domain-event → outbox bridge with default seams** | Nothing reads `AggregateRoot.DomainEvents`. 5 seams have no implementation; every agent wrote them by hand | FS-DR-09 (FEAT-701) |
| 9 | **FS-DR-05 + MediatR ADR: settle the 2.0 surface** | Duplicate interfaces (`IDomainEventDispatcher` ×2, `IEventSourcedRepository` ×2, `IUnitOfWork` ×4). No-op options (`ScheduledAtUtc`). Unusable ES contracts. Obsolete analytics replacements fail on 2 of 3 providers. MediatR 14 is RPL-1.5/commercial while READMEs say MIT. All of these are cheap only before 2.0 | FS-DR-05, ADR (D2, D4) |
| 10 | **Position honestly, then build the consumer skill and measure it** | S5 contracts-only, S6 and Mongo+EDA NSC (WP-17). Then the consumer skill v1 plus the eval harness, rerun with Claude Code, Codex and Gemini | WP-17, FS-DR-10/11 |

The full mapping of every finding to existing FeatureSpecs and new FS-DR candidates, and the sequence that respects the single slot
and the **FS-ARCH-C `init` by 2027-01-15**, is in [08-Roadmap.md](08-Roadmap.md).

## 5. Findings at a glance

| Chapter | Content | New findings |
|---|---|---|
| [01-State-and-Maturity](01-State-and-Maturity.md) | Inventory, maturity per package (none stable), advertised vs verified, doc drift | DEBT-101…114 |
| [02-Defect-Candidates](02-Defect-Candidates.md) | 44 defect candidates (5 CRITICAL, 16 HIGH); **26/26 CRITICAL+HIGH claims confirmed by independent adversarial repro**; register update proposals | CAND-1xx/2xx/3xx |
| [03-Debt-and-Architecture](03-Debt-and-Architecture.md) | Dependency graph, Known Debt accuracy, package decomposition, API coherence, .NET evolution, R5 operability | DEBT-301…320, IMP-301…314 |
| [04-Architectural-Range](04-Architectural-Range.md) | S1–S6 matrix, exact consumer steps, gaps outside recovery | GAP-401…416 |
| [05-AI-Friendliness](05-AI-Friendliness.md) | R6 assessment + R7 controlled agent experiment (E1–E3) and how to repeat it with Codex/Gemini | AIX-601…616 |
| [06-Consumer-Skill-Design](06-Consumer-Skill-Design.md) | Target consumer skill, AGENTS.md interop, distribution, verification, token budget | design |
| [07-New-Features](07-New-Features.md) | FEAT-701…706 and rejected ideas | FEAT-7xx |
| [08-Roadmap](08-Roadmap.md) | Mapping, FS-DR-01…13, sequence, before/after 2.0 | FS-DR-NN |
| [annex/](annex/) | Area reports, cross-check reports, experiment prompts/journals/reports, subagent brief | evidence |

**Baseline evidence (EXECUTED on this commit):**
- CI-form build: 0 errors.
- 847 solution tests and 108 EF tests pass with the quarantine excluded.
- **All 80 quarantined repros still fail**: every registered defect still reproduces.

So CI is green and the contract is still broken, which confirms the program's premise (§R.4).

**Stale baseline items found:**
- ContractMatrix §6–7 and Baseline §5 are stale.
- REL-037 cites wrong lines and wrongly says no idempotency store exists.
- REL-041's atomicity part has no owner: ADR-REL-007 never mentions it.
- CLAUDE.md claims DSR_RES_001/002 are errors on `src/`; they never run.
- `docs/Wiki/01-11`, which CLAUDE.md §I calls authoritative, describes deleted APIs as "Stable".

## 6. Decisions needed from the maintainer

| # | Decision | Recommendation |
|---|---|---|
| D1 | Which candidates enter `DefectRegister.md` (02 §1–2), and the register updates in 02 §3 | Register all CRITICAL/HIGH; freeze Provider/Utilities packing until CAND-201 is fixed |
| D2 | Accept an ADR bundle for 2.0 surface coherence (FS-DR-05): duplicate interfaces, `ScheduledAtUtc`/`TimeToLive`, public parameterless Outcome ctors, EventSourcing contracts, analytics `[Obsolete]` vs parity (IMP-305) | Accept; analytics: implement parity (IMP-305), which also removes EF Core from Domain.Specifications (CORRECTNESS-003 in 2.0) |
| D3 | Aggregate contract (§R.6): stop exposing `Validator` as public state (ADR-REL-004 option C) and constrain providers on `IAggregateRoot<TId>` (IMP-304) | Accept option C for 2.0. It removes AIX-601, the EF/Mongo/cache serialization hazards and CAND-212's exposure |
| D4 | MediatR 14 (RPL-1.5 or commercial; `requireLicenseAcceptance`) as a mandatory dependency | ADR before 2.0. Minimum: disclose it. Preferred: an internal dispatcher behind `IUseCase` if the usage is as narrow as found (IMP-310) |
| D5 | Carve-out in CLAUDE.md §A: compiled consumer docs, the consumer skill and templates are in scope | Accept; without it the AI half of the purpose has no owner |
| D6 | FS-ARCH-C C-01: rename/reclassify the never-published `EDA.Abstractions` as an abstraction package (IMP-303) vs move `IIntegrationEvent` | Rename (no consumer breaks; it was never published). Fix the draft before `init` |
| D7 | Multi-context unit-of-work semantics (CAND-301) | Support it only with a shared connection enforced at composition, otherwise reject at startup. Never commit a subset |
| D8 | Allow docs/tooling-only FeatureSpecs (FS-DR-02, FS-DR-11) to run outside the single implementation slot | Accept for L0/L1 changes that touch no `src/` code |
| D9 | Positioning in WP-17: S5 Contracts-only, S6 NSC, Mongo + EDA NSC | Accept |

## 7. Method and limits

- **Agents used:**
  - 6 read-only review subagents (R1, R2×2, R3+R5, R4, R6), each with its own scratch verification projects.
  - 2 adversarial cross-check subagents that rebuilt repros from scratch without seeing the originals.
  - 3 isolated headless consumer agents (R7).

  No pipeline agent was used.
- Every finding carries EXECUTED/STATIC/UNVERIFIED and file:line. Facts, opinions and recommendations are separated in each
  chapter and in the annex reports.
- **Limits:**
  - The R7 agents are the same model family as the reviewer; there was one run each. This is not an independent validation.
  - The MediatR license reading is a report of file contents, not legal advice.
  - Performance statements are STATIC: no benchmark harness exists (DEBT-317).
  - Comparisons with MassTransit/Wolverine/NServiceBus/ABP/Marten are opinion.
