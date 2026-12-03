# Reliability Recovery & Contract Integrity

**Program status:** Phase A complete. Waiting for the maintainer's decisions (§4). Phase B has not started.
**Mode:** CLAUDE.md §R (Reliability Recovery Mode) is active.
**Commit examined:** `267a56b` (main). **Phase A branch:** `recovery/phase-a` (local).

## 1. Documents

| File | Content |
|---|---|
| [Baseline.md](Baseline.md) | Commit, environment, build, per-project test results, CI status, dated exceptions, release state |
| [DefectRegister.md](DefectRegister.md) | REL-001 … REL-073 (+ REL-F01) with evidence status, file:line, repro path, published impact. REL-053 … REL-073 come from the deep review 2026-12 (decision D1) |
| [RootCauses.md](RootCauses.md) | H1–H7 verdicts plus two new root causes (R8, R9), with defect mapping |
| [ContractMatrix.md](ContractMatrix.md) | Capability × provider/dialect status, with a mapping to the tests that exist today |
| [ADR/](ADR/) | ADR-REL-001 … ADR-REL-023 (ADR-REL-013 *Accepted* 2026-11-30 by the maintainer, with amendments (5) and (6) accepted 2026-12-03; ADR-REL-020, 021 and 022 *Accepted* 2026-12-03; the others are *Proposed* drafts; ADR-REL-009 is a record, not proposed). ADR-REL-014 … 023 were drafted 2026-12-02 from the deep review decisions D2–D4, D6, D7 and D10 (`docs/Reviews/2026-12-DeepReview/DECISIONS.md`) |
| [WorkPackages.md](WorkPackages.md) | Conformance architecture (§A8), WP-01 … WP-17, order, queue reconciliation, deadline plan, backlog proposal |
| [ResidualRisks.md](ResidualRisks.md) | STATIC-only defects, masked behavior, unverified items, harness and governance limitations |
| `docs/Claude/featurespecs/FS-REL-*.json` | 18 FeatureSpec drafts, one per WP (WP-01 split into 01a/01b on 2026-11-30) |
| `../dsr-reliability-harness/` (outside the repo) | Executable repros: 4 projects, 100 tests, 82 reproduce. TRX files in `results/final/` |

## 2. Headline results (evidence-labeled)

- **The CI test suite (841 tests) is green (EXECUTED), yet 32 defects reproduce against real infrastructure (EXECUTED).** 14 of
  the 50 registered defects are CRITICAL (REL-047 … 050 added after Phase A from PRs #1, #3, #4). The suites stay green because tests construct components directly, mock the component
  under test, or assert the defect as intended behavior (RootCauses.md H4).
- **No persistence provider can be composed through its public registration.** EF, Mongo and Dapper fail with an
  open-generic arity error (REL-001). This also holds for the published EF 1.0.5.
- **No EF spec-based read works** (REL-002/003). Every specification read runs a synchronous query, discards the result and
  returns Critical. This also holds for the published EF 1.0.5.
- **Data-integrity defects:**
  - Dapper and Mongo empty the table or collection on null-criteria delete (REL-007).
  - Mongo `SaveChangesAsync` reports success and never commits (REL-017).
  - Dapper inserts and then reports failure (REL-012).
  - The cache returns one customer's data to another (REL-019).
  - The inbox marks failed messages as processed (REL-029).
- **The messaging transports are not usable end-to-end.** Kafka's consume loop dies silently on the first framework message
  (REL-025). The NATS host cannot start (REL-031). The PostgreSQL outbox double-publishes under two dispatchers (REL-027).
- **Root causes:**
  - H3 (composition), H4 (verification gaps), H6 (failure swallowing) and H7 (error translation) are CONFIRMED.
  - H1 is PARTIAL: the symptoms are confirmed, but four independent mechanisms produce them, not one shared visitor.
  - H2 and H5 are REJECTED: tenancy is not a feature, and V1 Result no longer exists.
  - New root causes: R8 (reflection over the hidden `Id`) and R9 (acknowledge before durable).

## 3. Work-package order

WP-01a quarantine → WP-02 composition (WP-01b contract suites in parallel) → FS-ARCH-C (C-01/03/04, deadline 2027-02-28) → WP-03 EF query → WP-04 Dapper translation →
WP-15 failure visibility → WP-05 error translation → WP-06 destructive semantics and parity → WP-07 Dapper writes → WP-08 Mongo UoW →
WP-09 outbox → WP-11 inbox → WP-10 Kafka → WP-13 NATS → WP-12 caching → WP-14 operational → WP-17 claims → WP-16 release 2.0.

Details and justification for the deviations are in WorkPackages.md §3.

## 4. Decisions that need the maintainer

1. **ADRs:** accept, revise or reject ADR-REL-001 … 008, 010 … 012 (ADR-REL-013: *accepted 2026-11-30*). Every WP that implements one escalates Gate 1 to you (§R.2).
   Contract changes requested:
   - Breaking: 002 (inbox), 007 (destructive/parity, Persistence.Abstractions major), 013 (registration model).
   - Additive: 001 (outbox schema), 003 (Kafka), 004/005 (caching), 011 (operational).
   - Behavioral: 006 (Dapper subset).
2. **Gate 5 filter:** *done.* Committed on `main` in `a350a29` (2026-11-29): `ctx.py:492-494` applies `--filter "KnownDefect!~REL-"`
   to Gate 5 (WorkPackages.md §1.3). It no longer blocks WP-01a.
3. **Required checks:** *done.* A repository ruleset on `main` requires 11 checks: Build (All Projects), Unit Tests, Integration Tests
   (Testcontainers), Dependency Direction (Cardinal Rule 1), Provider Leakage (Cardinal Rule 2), Forbidden Patterns (Section F),
   Governance docs check, qgs, Sync-Over-Async Scanner (FF-004), Reflection Scanner (FF-002), Internal Dependency Drift Check.
   Classic branch protection is not used.
4. **Queue reconciliation:**
   - FS-CONF-D: SPLIT into WP-01b, WP-05, WP-15 and WP-17.
   - FS-QGS-B: SPLIT/SUPERSEDE into WP-01a, WP-04/07, WP-05 and WP-10, with a residual Utilities micro-spec.
   - FS-ARCH-C: C-02 goes to WP-05; C-01/03/04 are kept and pulled forward.
   - The renewal policy for the 2027-02-28 exceptions is in WorkPackages.md §5.
5. **1.x consumers:** NuGet deprecation of EF 1.0.x and Mongo 1.0.x, plus release notes (ADR-REL-012). Recommended.
6. **§R.6 rule under review:** ADR-REL-004 option C (stop exposing `Validator` as public state on `AggregateRoot`). Phase A recommends
   option B now, with C as a separate decision.
7. **CORRECTNESS-003** (EF Core in Domain.Specifications): fix in 2.0 or carry to 3.0.
8. **Version for never-published packages:** 1.0.0 or 2.0.0. The recommendation is 2.0.0.
9. **Support tiers** (ADR-REL-010): initial assignment, with every provider at *Preview*.
10. **Open PRs #1–#4** (`devin/*`, April 2026): close, rebase or keep. They predate PR #5 onward and overlap recovery scope.
    Their findings not yet on `main` are registered as REL-047 … REL-050 (WP-18, WP-19), so closing them loses no finding.
    PR #2's persistence tests are not on `main` either; WP-01a decides whether to import any.

## 5. Conflicts found (§1 of the program prompt)

| # | Between | Conflict | Proposed resolution |
|---|---|---|---|
| C1 | Prompt §A8 vs repository | The prompt says ctx.py "is maintained outside the repo". It is tracked at `.claude/orchestration/scripts/ctx.py`, and `.claude/**` is read-only for this program | **Resolved by the maintainer** (2026-11-29): ctx.py now applies `--filter "KnownDefect!~REL-"` to both Gate 5 test steps. This is a working-tree change; it applies once committed to main |
| C2 | CLAUDE.md §R.5 vs pipeline definition | §R.5 says quarantined repros "never run … in `ctx.py qgs-gate`". Gate 5 runs `dotnet test src/Dsr.Architecture.sln` with no filter (`ctx.py:490`) | **Resolved** with C1 (filter semantics EXECUTED-verified) |
| C3 | CLAUDE.md §R.5 vs CI | A required "known defects" job is implied by "required CI job" wording, but no check is required on `main` | Decision 3 |
| C4 | CLAUDE.md "Precedence" / §K vs tests/CLAUDE.md | CLAUDE.md says the test requirements are "the IEG tiers in tests/CLAUDE.md". tests/CLAUDE.md defines *testing* Tiers 0/1/2, and IEG defines *confidence* tiers (HIGH/MEDIUM/LOW) | **Resolved** on `recovery/phase-a`: CLAUDE.md now says "testing tiers (Tier 0/1/2, K.2–K.4)" |
| C5 | CLAUDE.md Commands vs repository | "EF, Mongo (replica set), NATS, and Conformance tests use Testcontainers". The Conformance project has no source, its csproj comment says "unit-level only, synthesized provider exceptions", and Eda.Tests uses no Testcontainers | WP-01 makes it true; CLAUDE.md wording fix (maintainer) |
| C6 | `docs/Claude/featurespecs/FS-ARCH-C.json` vs `contracts.md §1` | `constraints.public_surface_delta` is free text, while the schema allows only `none \| additive \| breaking`. `ctx.py init` may reject it | Fix the draft before running it (not edited in Phase A, per the prompt) |
| C7 | Prompt §2.1 vs repository state | "If … a PR from the pipeline is open and unmerged, stop and ask." PRs #1–#4 are open, but they come from `devin/*` branches, not the pipeline. Phase A proceeded | Decision 10 |
| C8 | Prompt §5 rule 2 vs current code | "Verified through the real DI container" is impossible for every provider until REL-001 is fixed | Order WP-02 before every provider WP (WorkPackages.md §3) |
| C9 | CLAUDE.md §R.2 (Gate 1 checks register entries) vs repository | `DefectRegister.md` did not exist before Phase A. It exists now (this program) | Resolved by Phase A |
| C10 | ARCHITECTURE_BACKLOG.md vs evidence | Line 47 says the conformance matrix "Shipped 2026-04-20 (unit-level)", and line 52 says the outcome jobs shipped. The project has no source, and the jobs were removed | WP-17 corrects the claims (§R.4) |
| C11 | README / package READMEs vs evidence | Claims of MySQL support, "Fully supported" PostgreSQL/SQLite, Redis Pub/Sub invalidation, multi-layer cache, multi-context atomicity and "production-ready" are contradicted (ContractMatrix.md) | WP-17 |

A governance defect is reported and not fixed (prompt §A9 exception): **QGS fails on every main push.** The baseline refresh is refused
because of a score regression (35.16 < 36.45, run `46318204917`), so the baseline cannot advance. It does not block Gate 5, which runs
QGS against a temporary copy.

## 6. Phase A constraints honored

- Writes went only to `docs/Refactors/Reliability/**`, to new files in `docs/Claude/featurespecs/`, and to `../dsr-reliability-harness/`.
- Nothing under `src/`, `tests/`, CI, `.claude/**`, `.qgs/` or `PublicAPI.*` changed. Pipeline state is untouched: only
  `ctx.py status` and `validate` were run.
- Every container started was removed (Testcontainers/Ryuk). `docker ps` was checked after each run.
- Building the harness wrote build output into the repository's git-ignored `bin/` and `obj/` folders. No tracked file changed.
- One local commit was made on `recovery/phase-a`. No push, merge, rebase, tag or history rewrite.
