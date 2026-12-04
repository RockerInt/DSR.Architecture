# Maintainer decisions on the deep review 2026-12

- **Date:** 2026-12-02
- **Decided by:** the maintainer
- **Input:** the deep review at commit `d3f72b9` (branch `review/deep-2026-12`), accepted as input.
- **Scope of the follow-up task:** docs and specs only. No `src/` or `tests/` changes, no pipeline run.

## 1. Decisions (verbatim)

> - D1: register all CRITICAL and HIGH candidates as REL entries (status REPRODUCES,
>   evidence = harness path + commit). No separate packing freeze: §R.7 and the release
>   preflight already block. Apply the register updates in 02 §3.
> - D2: accepted as separate ADRs, approved together: duplicate interfaces; PublishOptions
>   ScheduledAtUtc/TimeToLive removed from 2.0; public parameterless Outcome ctors removed +
>   [MemberNotNullWhen] on Value; EventSourcing contracts fixed + added to sln; analytics:
>   implement typed-aggregation parity on Mongo and Dapper (IMP-305), which removes EF Core
>   from Domain.Specifications.
> - D3: ADR-REL-004 option C (Validator not public state) + IMP-304.
> - D4: draft a MediatR ADR that first inventories every MediatR API used in src/ (file:line),
>   then compares keep+disclose / pin 12.x / internal dispatcher. Proposed only.
> - D5: CLAUDE.md §A carve-out: "Consumer documentation compiled and executed in CI (package
>   READMEs, XML docs, consumer skill, templates) is part of the public contract and in
>   scope." Also: §I marks docs/Wiki/01-11 as historical; correct the DSR_RES_001/002 claim.
> - D6: rename Infrastructure.EDA.Abstractions → Messaging.Abstractions (ADR); fix the
>   FS-ARCH-C draft (C-01 by rename, C-02 → WP-05, public_surface_delta enum) before init.
> - D7: for 2.0, multi-context transactions are rejected at composition with an actionable
>   message; cross-module consistency goes through domain events + outbox. ADR; supersedes
>   the multi-context part of REL-041 / ADR-REL-007.
> - D8: docs/tooling-only work (no src/ changes) may run outside the single pipeline slot.
> - D9: WP-17 positioning: S5 contracts-only; S6 and Mongo+EDA not supported.
> - NEW D10: draft ADR-REL-0xx "2.0 release scope": stable core (Result, Domain,
>   Specifications, Persistence.Abstractions, EF, Application, Api) vs 2.0.0-preview.N for
>   Caching, EDA*, Kafka, NATS, Dapper, Mongo. Proposed only; I decide later.

## 2. Where each decision is applied

| Decision | Artifact in this PR | State |
|---|---|---|
| D1 | `docs/Refactors/Reliability/DefectRegister.md`: REL-053 … REL-073 (21 entries: 5 CRITICAL, 16 HIGH, one per CRITICAL/HIGH candidate), and the 02 §3 updates to REL-005, 025, 037, 041, 043, 046, 047, 049; `ContractMatrix.md` §4 and `ResidualRisks.md` §7 | Applied |
| D2 | ADR-REL-014 (duplicate interfaces), ADR-REL-015 (`PublishOptions` schedule/TTL), ADR-REL-016 (Outcome construction and nullability), ADR-REL-017 (EventSourcing contracts and `.sln`), ADR-REL-018 (typed-aggregation parity) | Drafted, **Proposed** (see §3, items 2, 10, 11, 13) |
| D3 | ADR-REL-019 (aggregate contract: ADR-REL-004 option C + IMP-304) | Drafted, Proposed |
| D4 | ADR-REL-020 (MediatR dependency, with the `src/` inventory) | Accepted 2026-12-03 (§7); implemented by FS-DR-MEDIATR (§8) |
| D5 | `CLAUDE.md` §A carve-out, §I and Commands (Wiki marked historical), Commands (DSR_RES_001/002 claim corrected) | Applied |
| D6 | ADR-REL-021 (rename to `Messaging.Abstractions`); `docs/Claude/featurespecs/FS-ARCH-C.json` fixed | ADR Proposed; draft fixed |
| D7 | ADR-REL-022 (multi-context transactions rejected at composition) | Drafted, Proposed |
| D8 | Recorded here; `docs/Refactors/Reliability/WorkPackages.md` §3 note | Recorded |
| D9 | `docs/Claude/featurespecs/FS-REL-17-CLAIMS.json` acceptance criterion | Applied |
| D10 | ADR-REL-023 (2.0 release scope) | Drafted, Proposed |
| Task 3 | `FS-REL-02c-APPLICATION.json` criteria (a)–(e); `ARCHITECTURE_BACKLOG.md` FS-REL-02a-EF-PROBE part (c) (GAP-413) | Applied |
| Task 4 | `docs/Claude/featurespecs/FS-REL-01c-QUARANTINE-REVIEW.json` | Draft only |

## 3. Points that conflict with an accepted ADR or with CLAUDE.md

These were listed for the maintainer in PR #37. The maintainer resolved them on 2026-12-02 (second round, §4). The
resolutions use the numbering C1–C12 of the PR #37 report; each one is recorded under the item it resolves. Every ADR stays
Proposed.

1. **D1 vs CLAUDE.md §R.7.** D1 relies on "§R.7 and the release preflight already block". §R.7 itself says the preflight
   "does not read the register today" and that the maintainer checks it by hand before any `release/*` tag. Without a packing
   freeze, the only block on re-shipping Provider 1.0.4 with CAND-201 (REL-055) is that manual check.
   - **Resolution (2026-12-02, C1):** draft FS-REL-RELEASE-GATE (L1): the DefectRegister gains an "Affected packages" column, and the release preflight fails if any package in the release has a CRITICAL entry with status REPRODUCES, unless a maintainer-signed exception exists in a versioned file. Until it merges, no version bump of Provider or Utilities. Draft: `docs/Claude/featurespecs/FS-REL-RELEASE-GATE.json`.
2. **D2 "accepted … approved together" vs the task "ADR drafts as Proposed".** The five ADRs are written as Proposed, as the
   task asks. Acceptance needs to be recorded in each ADR (as ADR-REL-013 did) before any FeatureSpec that implements one
   passes Gate 1 (§R.2).
   - **Resolution (2026-12-02, C4):** no change (as drafted).
3. **D1 vs CLAUDE.md §R.2 and the register's evidence rule.** A REPRODUCES entry with Evidence=test needs a repo test with the
   `KnownDefect` trait. The new entries have their repros only in the scratch harness outside the repo
   (`../dsr-deep-review-scratch/`), so they are recorded as Evidence=non-test until FS-REL-01c imports them. Gate 1 of a defect
   fix (§R.2) cannot pass on these entries before FS-REL-01c merges. The scratch harness is also not a git repository, unlike
   `../dsr-reliability-harness/`.
   - **Resolution (2026-12-02, C2):** no change (as drafted).
4. **D7 vs ADR-REL-013 (Accepted).** ADR-REL-013 and FS-REL-02a-PERSISTENCE shipped `.EnlistInMultiContextUnitOfWork()` and
   routed cross-context atomicity to ADR-REL-007. Rejecting multi-context transactions at composition changes what that
   accepted surface is for. ADR-REL-022 states the options; accepting it amends ADR-REL-013.
   - **Resolution (2026-12-02, C5):** ADR-REL-022's recommendation changes to: remove `.EnlistInMultiContextUnitOfWork()` from the 2.0 surface (never published) and amend ADR-REL-013 accordingly; if the method has a remaining valid purpose under D7, the ADR states it instead. ADR-REL-022 now states one (it is the only EF path that registers the transactional unit of work, so something must still designate the single transactional context) and records how the removal applies to it. The ADR-REL-013 amendment is drafted as Proposed amendment (5).
5. **FS-REL-02c criterion (b) vs ADR-REL-013 (Accepted).** The option "remove the flag from the ADR-REL-013 surface" amends an
   accepted ADR (Revision (4) keeps UseValidation, UseAuthorization, UseLogging, UseMetrics and UseExceptionHandling).
   - **Resolution (2026-12-02, C6):** FS-REL-02c (b) = remove the `Use*` flags; behaviors are enabled only through builder methods. ADR-REL-013 Revision (4) is amended in the draft (Proposed amendment (5) in ADR-REL-013), and FS-REL-02c's criteria are updated.
6. **D3 vs CLAUDE.md §E.4 and §R.6.** "Validation uses `Validator.Against`" and mandatory `AggregateRoot<TId>` inheritance are
   §R.6 rules under review. Accepting ADR-REL-019 requires the matching CLAUDE.md edit (§E.4, §R.6, Known Architectural Debt),
   which is not made here.
   - **Resolution (2026-12-02, C12):** CLAUDE.md §R.2 now says: "An ADR is accepted only in the same PR that applies the CLAUDE.md edits it requires." ADR-REL-019's CLAUDE.md edits land with its acceptance.
7. **D6 vs CLAUDE.md Cardinal Rule 1 text and Commands.** The rename makes the Cardinal Rule 1 chain and the "Application ->
   Infrastructure.EDA.Abstractions is a temporary exception" sentence stale. CLAUDE.md is not edited for D6 until ADR-REL-021 is
   accepted.
   - **Resolution (2026-12-02, C12):** same rule: ADR-REL-021's CLAUDE.md edits land in the PR that accepts it.
8. **D10 vs NuGet dependency rules.** A stable `Application` 2.0.0 that references a preview `Infrastructure.EDA.Abstractions`
   (the FS-ARCH-C C-01 edge) fails pack with NU5104. ADR-REL-023 therefore proposes `Messaging.Abstractions` and `Observability`
   as stable 2.0.0, which deviates from D10's "EDA* preview". It also puts EF at stable while ADR-REL-010 (Proposed) puts every
   provider at Preview, and it supersedes ADR-REL-012's (Proposed) "Mongo 2.0.0".
   - **Resolution (2026-12-02, C7):** ADR-REL-023's adjustment is accepted (Messaging.Abstractions and Observability stable). TryCatch, Utilities and Provider stay on 1.x with no new versions; they and `Dsr.Architecture.Infrastructure.Persistence` 1.0.10 (DEBT-112) go to a backlog deprecation item (`ARCHITECTURE_BACKLOG.md` DEPRECATE-1X-001). ADR-REL-023 stays Proposed.
9. **D1 "status REPRODUCES" vs §R.4 for CAND-207.** CAND-207 (REL-068) has no executed repro: there is no implementation to run.
   It is registered as STATIC, not REPRODUCES.
   - **Resolution (2026-12-02, C3):** no change (as drafted).
10. **D2 (ADR-REL-016) goes further than the decision text.** C# cannot forbid `new S()` on a struct, so removing the public
    parameterless constructors turns `new Outcome<T>()` into `default`, which is REL-046's failure without errors. The draft also
    makes `default` a failure carrying one error and adds an analyzer rule (DSR_RES_004). That addition needs the maintainer's
    acceptance with the ADR.
   - **Resolution (2026-12-02, C8):** no change (as drafted).
11. **D2 (ADR-REL-018) vs CLAUDE.md §E.6, Cardinal Rule 5 and ADR-REL-012 (Proposed).** §E.6 says `IAnalyticsSpecification` is
    removed in "V15"; `DEPRECATIONS.md` has no analytics entry, which Cardinal Rule 5 requires. The draft proposes removal in 3.0.0.
    ADR-REL-012 makes removing EF Core from Domain.Specifications conditional on the `IReadRepository` ISP split; D2 sets no such
    condition. Two Known Architectural Debt lines (EF Core in Domain.Specifications; three analytics APIs) become stale when it lands.
   - **Resolution (2026-12-02, C9):** analytics removal version is 3.0.0. When ADR-REL-018 is accepted, CLAUDE.md §E.6 and `DEPRECATIONS.md` are updated in the same PR (also required by the C12 rule).
12. **D4 (ADR-REL-020) vs FS-REL-02c.** The recommended option (internal dispatcher) changes `IUseCase : IRequest` on Application's
    public surface. If FS-REL-02c fixes that surface first, the change lands twice. The MediatR decision should come before
    FS-REL-02c's Gate 1, or FS-REL-02c must state that `IUseCase` may still change.
   - **Resolution (2026-12-02, C10):** draft FS-DR-MEDIATR (L3, manual Gate 1) implementing ADR-REL-020's internal dispatcher; FS-REL-02c depends on it. Draft: `docs/Claude/featurespecs/FS-DR-MEDIATR.json`.
13. **D2 (ADR-REL-017) and D3 (ADR-REL-019) both change `AggregateRoot<TId>`** (rehydration hook and `Version`; `Validator`
    visibility and audit properties). They should be accepted and implemented together, or in a stated order.
   - **Resolution (2026-12-02, C11):** ADR-REL-017 and ADR-REL-019 are accepted together and implemented in one FeatureSpec.
14. **D6 (ADR-REL-021) renames a package named in other drafts.** ADR-REL-002 and ADR-REL-012 (both Proposed) still use the old
    package name.
   - **Resolution:** none given; open.


D8 is not listed as a conflict: no written rule in CLAUDE.md, `.claude/**` or `docs/Refactors/Reliability/` defines the single
slot (searched 2026-12-02). It is the working practice described in [08 §1](08-Roadmap.md). D8 is recorded in
`WorkPackages.md` §3.

## 4. Maintainer resolutions, second round (2026-12-02, verbatim)

> - C1: draft FS-REL-RELEASE-GATE (L1): DefectRegister gains an "Affected packages"
>   column; the release preflight fails if any package in the release has a CRITICAL
>   entry with status REPRODUCES, unless a maintainer-signed exception exists in a
>   versioned file. Until it merges: no version bump of Provider or Utilities.
> - C5: ADR-REL-022 recommendation changes to: remove .EnlistInMultiContextUnitOfWork()
>   from the 2.0 surface (never published) and amend ADR-REL-013 accordingly. If the
>   method has a remaining valid purpose under D7, state it in the ADR instead.
> - C6: FS-REL-02c (b) = remove the Use* flags; behaviors are enabled only through
>   builder methods. Amend ADR-REL-013 Revision (4) in the draft.
> - C7: accept ADR-REL-023's adjustment (Messaging.Abstractions and Observability
>   stable). TryCatch, Utilities, Provider stay on 1.x, no new versions; add them and
>   Infrastructure.Persistence 1.0.10 (DEBT-112) to a backlog deprecation item.
> - C9: analytics removal version 3.0.0; when ADR-REL-018 is accepted, CLAUDE.md §E.6
>   and DEPRECATIONS.md are updated in the same PR.
> - C10: draft FS-DR-MEDIATR (L3, manual Gate 1) implementing ADR-REL-020's internal
>   dispatcher; FS-REL-02c depends on it.
> - C11: ADR-REL-017 and 019 are accepted together and implemented in one FeatureSpec.
> - C12: add to CLAUDE.md §R: "An ADR is accepted only in the same PR that applies the
>   CLAUDE.md edits it requires."
> - C2, C3, C4, C8: no change (as drafted).
>   Update WorkPackages.md order: FS-REL-01c → FS-REL-RELEASE-GATE → FS-DR-04 →
>   FS-DR-MEDIATR → FS-REL-02c → FS-REL-02a-EF-PROBE; FS-ARCH-C init by 2027-01-15.
>   Keep every ADR Proposed.

Mapping of C1–C12 (PR #37 report) to the §3 items: C1 = 1, C2 = 3, C3 = 9, C4 = 2, C5 = 4, C6 = 5, C7 = 8, C8 = 10, C9 = 11,
C10 = 12, C11 = 13, C12 = 6 and 7. Item 14 had no C number and stays open.

## 5. Maintainer decision, release-gate code-owner protection (2026-12-02, verbatim)

> Code-owner review: I accept CODEOWNERS on .github/release-exceptions.json as advisory
> protection. Reason: I am the only collaborator and cannot approve my own PRs; the
> exception must appear in a PR diff and in the version's release notes. Revisit when
> a second maintainer joins.

Context (FS-REL-RELEASE-GATE, Gate 4): ruleset 28406048 on `main` has `require_code_owner_review: false`, so
`.github/CODEOWNERS` (owner `@RockerInt`, the only collaborator with write access) does not block a PR that edits
`.github/release-exceptions.json`. The release preflight still applies an exception only for the exact package version
and REL, and only if the release notes of that version list the REL as a known issue.


## 6. Maintainer rulings, dependency hygiene (2026-12-03, verbatim)

> R-DEP-1 (standing rule): correcting a package's dependency graph (removing unused
> dependencies, central exact pinning, raising declared floors to the versions already
> tested) is an L1 defect fix when the package's next version is a major or its first
> release. It must be listed in that version's release notes. It does not need its own
> ADR. Any other dependency change follows §R.2 as before.
>
> R-DEP-2: the new pack-and-restore check is accepted as REL-073's repro, provided it is
> shown failing on the parent commit for EVERY package that fails to restore today (not
> only Application), and passing after the fix.
>
> R-DEP-3: Npgsql 10 for Dapper is accepted. It aligns Dapper with EF's PostgreSQL
> provider (already on Npgsql 10) and with what Dapper's tests already run; Dapper was
> never published.
>
> R-DEP-4: the PR must show that the new allowed-edges matrix reproduces today's
> allow-lists exactly (a diff or table: old grep rules vs new matrix), plus the three
> injected-edge self-test failures.

Context (FS-DR-04, run feat-773c58f6a946): the delegated Gate 1 approver escalated Macro Plan v1 (hash
`458258d8…`) as L3 under §R.2, because REL-073 has non-test evidence only and the nuspec dependency changes are
consumer-visible, and because the Architecture review marked C.1, C.3 and C.4 AT_RISK. The maintainer kept the plan
unrevised and gave these rulings before approving it at Gate 1. They are passed to the Gate 4 auditor.

## 7. Maintainer acceptance of ADR-REL-020, 021, 022 and ADR-REL-013 amendments (5) and (6) (2026-12-03, verbatim)

First message:

> FS-DR-04 is merged (PR #42, main at 9c040fa). Docs-only PR (branch
> docs/adr-acceptance-020-021-022) to accept three ADRs, each with the CLAUDE.md edits it
> requires in the same PR (rule C12). Show me every diff before committing; commit only
> after my OK.
>
> ADR-REL-020: accept option (c) with these amendments in the ADR:
> - IUseCaseDispatcher is public, one interface, one SendAsync method.
> - Benchmark acceptance for FS-DR-MEDIATR: per-Send time no more than 10% above
>   MediatR 14 and allocations no higher, measured with BenchmarkDotNet.
> - 2.0 release notes get an "IRequest → IUseCase" migration section with before/after
>   code; record which MediatR version Application 1.0.5 depended on.
> - CLAUDE.md §E.4: replace `IMediator` with "any dispatcher".
> - Amend FS-REL-02c (e) to name the framework handler interface.
> - Note that accepting (c) later removes MediatR from Directory.Packages.props.
> - Draft FS-DR-MEDIATR (L3, manual Gate 1); FS-REL-02c depends on it.
>
> ADR-REL-022: accept option 2 with this correction: the rule is one transactional context
> PER COMMAND, not per container. Each module's context can be transactional; a command
> commits atomically in exactly one context; a command that writes through a second
> context fails fast (this settles open question 1). The ADR proposes how a command is
> mapped to its context and must require an S2 test: two modules with their own contexts,
> each command atomic in its own context, a cross-context command failing at runtime with
> an actionable message. Rename MultiContextUnitOfWork and .EnlistInMultiContextUnitOfWork()
> together to names that match this rule (propose them). Accept ADR-REL-013 amendment (5)
> in the same PR (C5 + C6: Use* flags removed). Amend FS-REL-02c's two multi-context
> references. Draft FS-DR-08 as the spec that implements ADR-REL-022.
> If per-command contexts conflict with anything already accepted, stop and report
> instead of accepting.
>
> ADR-REL-021: accept with the three fixes from your brief: allow
> M.E.DependencyInjection.Abstractions; state the rule independently of the CI job
> (C-01 becomes one allowed edge in the FS-DR-04 allowed-edges matrix); rename the package
> id in DefectRegister entries and release-gate fixtures in the same PR. CLAUDE.md §C.1
> chain and the Commands bullet as in your brief. Update the FS-ARCH-C draft accordingly.
>
> Housekeeping (same PR): update the FS-DR-04-FIX3 spec's SDK criterion from
> "latestPatch" to the ruled exact pin (10.0.404, rollForward "disable"), referencing my
> Gate 1 ruling.
>
> Then CI (45-minute timeout; close/reopen once if no checks after 3 minutes). Merge only
> if all required checks pass, the governance docs check passes, and the Known-defects
> verdict is OK. Stop if any check fails.

Conflict reported before any edit: the per-command rule conflicts with accepted ADR-REL-013 ("If a second provider forwards it,
registration throws (one transactional unit of work per container)", section "`ITransactionalUnitOfWork` and Application
behaviors"), which FS-REL-02c criterion 8 repeats. The maintainer's resolution:

> Option 1. Add amendment (6) to ADR-REL-013 in the same PR, with my explicit OK:
> "one transactional unit of work per container" becomes "one transactional context per
> command":
> - Each provider builder may register a transactional unit of work for its own context;
>   registering one twice for the same context stays idempotent.
> - TransactionBehavior selects the unit of work per command through the
>   command-to-context mapping ADR-REL-022 proposes.
> - Zero-config for S1: if exactly one transactional context is registered, every command
>   maps to it implicitly; no mapping configuration is required.
> - With two or more transactional contexts, the mapping is required. A command type with
>   no mapped context, or mapped to more than one, fails at startup (composition-time
>   validation over the registered handler assemblies), not on the first request.
> - A command that writes through a second context at runtime fails fast (ADR-REL-022).
> - Amend FS-REL-02c criterion 8 and ADR-REL-022 open question 2 to match.
> Record in DECISIONS.md that amendment (6) supersedes accepted ADR-REL-013 text before
> any of it shipped (the guard is built by FS-REL-02c), so no consumer is affected.
>
> Prepare everything in one PR: ADR-REL-020, ADR-REL-021, ADR-REL-022 with ADR-REL-013
> amendments (5) and (6), and the FS-DR-04-FIX3 housekeeping, all as in my previous
> message. Show me every diff before committing; commit only after my OK. Then CI and the
> same merge conditions.

**Record (amendment (6)):** ADR-REL-013 amendment (6) supersedes accepted ADR-REL-013 text ("one transactional unit of work per
container"; "a second forwarding throws") before any of it shipped. The guard was to be built by FS-REL-02c; it is not on `main`
and is in no published package, so no consumer is affected.

**Where applied (this PR):**
- ADR-REL-020: Accepted, option (c) with the amendments (decision section). Application 1.0.5 depended on MediatR 14.0.0 (nuget.org
  nuspec, EXECUTED 2026-12-03). CLAUDE.md §E.4. FS-DR-MEDIATR updated; FS-REL-02c (e) and (c) name `IUseCaseHandler<,>` /
  `IUseCaseBehavior<,>`.
- ADR-REL-021: Accepted with the three corrections. CLAUDE.md §C.1 and the Cardinal Rule 1 Commands bullet. FS-ARCH-C updated. The
  register and release-gate renames are scheduled in the rename PR (FS-ARCH-C C-01), because the release gate rejects unknown package
  ids (see ADR-REL-021 "Acceptance").
- ADR-REL-022: Accepted, one transactional context per command; mapping, guard, renames (`EfTransactionalUnitOfWork<TContext>`,
  `.UseAsTransactionalContext(...)`) and the S2 test requirement. ADR-REL-013 amendments (5) and (6) accepted. FS-REL-02c criteria
  1, 8 and 10 amended. FS-DR-08 drafted.
- FS-DR-04-FIX3 criterion (a) states the exact pin ruled at its Gate 1.

## 8. FS-DR-MEDIATR resolves DEBT-306 and GAP-408 (2026-12-04)

DEBT-306 (`03-Debt-and-Architecture.md`) and GAP-408 (`04-Architectural-Range.md`, the same finding: MediatR 14.0.0 is RPL-1.5 or commercial with
`requireLicenseAcceptance`, and was a mandatory transitive dependency of Application and Infrastructure.EDA) are **resolved** by FS-DR-MEDIATR,
which implements ADR-REL-020 option (c) (accepted 2026-12-03, §7). Application and Infrastructure.EDA no longer reference MediatR, the `MediatR`
entry is removed from `src/Directory.Packages.props`, and no project in the tree references the package. The 2.0 release notes carry the
"IRequest → IUseCase" migration section, which records that Application 1.0.5 depended on MediatR 14.0.0. PR: #44 (FS-DR-MEDIATR, branch
`feat/fs-dr-mediatr`). Evidence: `docs/Refactors/Reliability/Evidence/FS-DR-MEDIATR/` and the implementation section of
ADR-REL-020. No backlog entries are created for these items.

## 9. ADR-REL-020 amendment: container-wide one-handler guarantee (2026-12-04)

Raised by the independent review of PR #44 (finding C-1: INFRA-01, with ARCH-01, DATA-01, SEC-03 and QA-05). Maintainer rulings, recorded here and in the amendment section of
`docs/Refactors/Reliability/ADR/ADR-REL-020-mediatr-dependency.md`:

1. **L3 amendment to ADR-REL-020, approved by the maintainer at Gate 1 (2026-12-04).** The one-handler guarantee is container-wide, not per `AddDsrApplication` call. No `DefectRegister.md` REL entry is needed.
   Check points and exception types:
   - Duplicate handlers: `InvalidOperationException` at the `AddDsrApplication` call that introduces the duplicate (names the use case, both handlers and both scanned-assembly sources).
   - Missing handlers: `OptionsValidationException` at host start (Options startup validation), before any hosted service starts and before any request. Without a host: `InvalidOperationException` with the same text at the first resolution of `IUseCaseDispatcher`.
   - The exception type depends on which check point fires first; the text does not. `ValidateOnBuild` alone does not run the missing-handler check.
2. **Ruling E-1 (verbatim intent).** The test `Missing_Handler_Fails_At_Startup_And_Names_The_Use_Case` was introduced by this PR (9277aba) and was never on main, so criterion 2(c) is not violated in spirit. Its Act moves to the new failure
   point (register, build with `ValidateOnBuild`/`ValidateScopes`, resolve `IUseCaseDispatcher`). The assertion stays identical (`InvalidOperationException`, message naming `Fx.Orphan`), and it adds the assertion that `AddDsrApplication` itself does not throw.
3. PERF-01 (benchmark wording) is restated in the ADR as: threshold met in one run per side, different SDKs, same 10.0.15 runtime, allocations lower (−176 B per Send, reproduced).

Open LOW findings of the review are tracked in `ARCHITECTURE_BACKLOG.md` (section "PR #44 review follow-ups").

## 10. PR #44 round-2 review rulings (2026-12-04)

Maintainer rulings after the round-2 re-review of PR #44 (Infrastructure Architect, Quality and Consumer DX reviewers, head `24d4a38`). They close the review cycle for PR #44; no further pipeline run on it.

1. **QA-02 is closed per the approved plan.** The reachable response-type-mismatch branch is tested; the innermost-step handler guard is documented as unreachable, by design (FS-DR-MEDIATR-FIX criterion 9, Macro Plan A.5).
2. **DX-201 is accepted as a tracked before-2.0 item, folded into FS-DR-02's scope.** README and release-notes wording becomes "before the first `AddDsrApplication` call", and the README snippet registers its behavior with `TryAddEnumerable`. The same FS-DR-02 item notes the host-start exception-type caveats INFRA-201 (`InvalidOperationException` when a hosted service's constructor resolves the dispatcher) and DX-202 (`AggregateException` when another startup validation also fails). Backlog: PR44-DX-201.
3. **All other new LOW findings go to the backlog with their IDs:** INFRA-201, INFRA-202, DX-202, QA-201, QA-202, QA-203, DX-203, DX-204, DX-205 (`ARCHITECTURE_BACKLOG.md`, section "PR #44 Review Follow-ups").
4. **TESTING-DEPS-003** (central package management for `tests/`) is the correct reference for the test-only `Microsoft.Extensions.Hosting` 10.0.15 vs 10.0.3 split; it stays as cited in the PR description.

With these rulings the reviewer merge condition for PR #44 is satisfied.
