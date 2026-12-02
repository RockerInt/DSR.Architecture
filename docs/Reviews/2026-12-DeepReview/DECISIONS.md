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
| D4 | ADR-REL-020 (MediatR dependency, with the `src/` inventory) | Drafted, Proposed |
| D5 | `CLAUDE.md` §A carve-out, §I and Commands (Wiki marked historical), Commands (DSR_RES_001/002 claim corrected) | Applied |
| D6 | ADR-REL-021 (rename to `Messaging.Abstractions`); `docs/Claude/featurespecs/FS-ARCH-C.json` fixed | ADR Proposed; draft fixed |
| D7 | ADR-REL-022 (multi-context transactions rejected at composition) | Drafted, Proposed |
| D8 | Recorded here; `docs/Refactors/Reliability/WorkPackages.md` §3 note | Recorded |
| D9 | `docs/Claude/featurespecs/FS-REL-17-CLAIMS.json` acceptance criterion | Applied |
| D10 | ADR-REL-023 (2.0 release scope) | Drafted, Proposed |
| Task 3 | `FS-REL-02c-APPLICATION.json` criteria (a)–(e); `ARCHITECTURE_BACKLOG.md` FS-REL-02a-EF-PROBE part (c) (GAP-413) | Applied |
| Task 4 | `docs/Claude/featurespecs/FS-REL-01c-QUARANTINE-REVIEW.json` | Draft only |

## 3. Points that conflict with an accepted ADR or with CLAUDE.md (not resolved)

These are listed for the maintainer. Nothing in this PR resolves them.

1. **D1 vs CLAUDE.md §R.7.** D1 relies on "§R.7 and the release preflight already block". §R.7 itself says the preflight
   "does not read the register today" and that the maintainer checks it by hand before any `release/*` tag. Without a packing
   freeze, the only block on re-shipping Provider 1.0.4 with CAND-201 (REL-055) is that manual check.
2. **D2 "accepted … approved together" vs the task "ADR drafts as Proposed".** The five ADRs are written as Proposed, as the
   task asks. Acceptance needs to be recorded in each ADR (as ADR-REL-013 did) before any FeatureSpec that implements one
   passes Gate 1 (§R.2).
3. **D1 vs CLAUDE.md §R.2 and the register's evidence rule.** A REPRODUCES entry with Evidence=test needs a repo test with the
   `KnownDefect` trait. The new entries have their repros only in the scratch harness outside the repo
   (`../dsr-deep-review-scratch/`), so they are recorded as Evidence=non-test until FS-REL-01c imports them. Gate 1 of a defect
   fix (§R.2) cannot pass on these entries before FS-REL-01c merges. The scratch harness is also not a git repository, unlike
   `../dsr-reliability-harness/`.
4. **D7 vs ADR-REL-013 (Accepted).** ADR-REL-013 and FS-REL-02a-PERSISTENCE shipped `.EnlistInMultiContextUnitOfWork()` and
   routed cross-context atomicity to ADR-REL-007. Rejecting multi-context transactions at composition changes what that
   accepted surface is for. ADR-REL-022 states the options; accepting it amends ADR-REL-013.
5. **FS-REL-02c criterion (b) vs ADR-REL-013 (Accepted).** The option "remove the flag from the ADR-REL-013 surface" amends an
   accepted ADR (Revision (4) keeps UseValidation, UseAuthorization, UseLogging, UseMetrics and UseExceptionHandling).
6. **D3 vs CLAUDE.md §E.4 and §R.6.** "Validation uses `Validator.Against`" and mandatory `AggregateRoot<TId>` inheritance are
   §R.6 rules under review. Accepting ADR-REL-019 requires the matching CLAUDE.md edit (§E.4, §R.6, Known Architectural Debt),
   which is not made here.
7. **D6 vs CLAUDE.md Cardinal Rule 1 text and Commands.** The rename makes the Cardinal Rule 1 chain and the "Application ->
   Infrastructure.EDA.Abstractions is a temporary exception" sentence stale. CLAUDE.md is not edited for D6 until ADR-REL-021 is
   accepted.
8. **D10 vs NuGet dependency rules.** A stable `Application` 2.0.0 that references a preview `Infrastructure.EDA.Abstractions`
   (the FS-ARCH-C C-01 edge) fails pack with NU5104. ADR-REL-023 therefore proposes `Messaging.Abstractions` and `Observability`
   as stable 2.0.0, which deviates from D10's "EDA* preview". It also puts EF at stable while ADR-REL-010 (Proposed) puts every
   provider at Preview, and it supersedes ADR-REL-012's (Proposed) "Mongo 2.0.0".
9. **D1 "status REPRODUCES" vs §R.4 for CAND-207.** CAND-207 (REL-068) has no executed repro: there is no implementation to run.
   It is registered as STATIC, not REPRODUCES.
10. **D2 (ADR-REL-016) goes further than the decision text.** C# cannot forbid `new S()` on a struct, so removing the public
    parameterless constructors turns `new Outcome<T>()` into `default`, which is REL-046's failure without errors. The draft also
    makes `default` a failure carrying one error and adds an analyzer rule (DSR_RES_004). That addition needs the maintainer's
    acceptance with the ADR.
11. **D2 (ADR-REL-018) vs CLAUDE.md §E.6, Cardinal Rule 5 and ADR-REL-012 (Proposed).** §E.6 says `IAnalyticsSpecification` is
    removed in "V15"; `DEPRECATIONS.md` has no analytics entry, which Cardinal Rule 5 requires. The draft proposes removal in 3.0.0.
    ADR-REL-012 makes removing EF Core from Domain.Specifications conditional on the `IReadRepository` ISP split; D2 sets no such
    condition. Two Known Architectural Debt lines (EF Core in Domain.Specifications; three analytics APIs) become stale when it lands.
12. **D4 (ADR-REL-020) vs FS-REL-02c.** The recommended option (internal dispatcher) changes `IUseCase : IRequest` on Application's
    public surface. If FS-REL-02c fixes that surface first, the change lands twice. The MediatR decision should come before
    FS-REL-02c's Gate 1, or FS-REL-02c must state that `IUseCase` may still change.
13. **D2 (ADR-REL-017) and D3 (ADR-REL-019) both change `AggregateRoot<TId>`** (rehydration hook and `Version`; `Validator`
    visibility and audit properties). They should be accepted and implemented together, or in a stated order.
14. **D6 (ADR-REL-021) renames a package named in other drafts.** ADR-REL-002 and ADR-REL-012 (both Proposed) still use the old
    package name.


D8 is not listed as a conflict: no written rule in CLAUDE.md, `.claude/**` or `docs/Refactors/Reliability/` defines the single
slot (searched 2026-12-02). It is the working practice described in [08 §1](08-Roadmap.md). D8 is recorded in
`WorkPackages.md` §3.
