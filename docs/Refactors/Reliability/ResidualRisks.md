# Residual Risks, Limitations and Unverified Behavior (Phase A)

## 1. Defects not yet executed (STATIC only)

These 17 entries rest on code reading alone: REL-005, 011, 033, 034, 035, 037, 038, 039, 040, 041, 042, 044, 045, 047, 048, 049, 050
(REL-050 also has an executed reflection check outside the harness). Each is assigned
to a WP whose first step is an executed repro. If a repro does not reproduce, the entry is downgraded (§A4). REL-032 is CANNOT RUN
until REL-025 is fixed.

## 2. Masked behavior

| Masked behavior | Masked by | Unmasked in |
|---|---|---|
| EF captured-value correctness, ordering precedence, projections, paging (REL-004 EF, 005, 006 EF ordering, 011) | REL-002/003: every EF spec read fails | WP-03 |
| Kafka DLQ-unreachable offset handling, retry cap, rebalance (REL-032, 033) | REL-025: the loop dies on the first message | WP-10 |
| NATS connect, subscribe, deliver, reconnect | REL-031: the host cannot start | WP-13 |
| Composition of anything downstream of a repository (Application pipeline, caching decorator over a real provider) | REL-001 | WP-02 |
| Dapper write-after-insert behaviors, such as rowsAffected checks (REL-014 note) | REL-012/014: ambiguous `Id` | WP-07 |

Once a mask is removed, new defects are likely. The register must be revisited at the end of each of these WPs.

## 3. Unverified seed items (§A4 "Unverified")

| Item | State |
|---|---|
| EF outbox on SQL Server | **Now EXECUTED**: no duplicates with two dispatchers × 1,000 messages. Residual: duplicates after lease expiry (30 s, sequential batch) or after a failed MarkSent are plausible (STATIC). |
| Dapper with the Npgsql version pinned by its project | **Now EXECUTED** on Npgsql 9.0.0 (REL-007/008/009/012–016 reproduce). |
| Kafka rebalance | UNVERIFIED (masked by REL-025). |
| Dapper on SQLite | **Now EXECUTED**: `!x.Flag` inverted, `AddAsync` fails. |
| Dapper on MySQL | NOT SUPPORTED: no implementation exists, though `README.md:138` and `Dapper/README.md:14,118` advertise it (ADR-REL-010). |
| Static-only findings from earlier reports | Carried as STATIC entries above, or not registered when no code evidence was found. |

## 4. Published impact limitations

- Published impact is EXECUTED only for EF 1.0.5 (REL-001, REL-002/003) and for the EF 1.0.5 + Mongo 1.0.7 combination (REL-043).
- Published **Mongo 1.0.7** sits on a different, pre-refactor dependency line (`Dsr.Architecture.Infrastructure.Persistence` 1.0.8,
  Domain ≥ 1.0.1, Newtonsoft.Json). Its defects are marked UNKNOWN until executed against that package alone.
- Packages never published (Dapper, Caching, EDA, Kafka, NATS, Result and others) have published impact "NO (unpublished)".
- The maintainer's local NuGet cache holds a locally packed EF 1.0.5 that differs from nuget.org (REL-043). Any local test of
  "published" packages without an isolated cache is unreliable. Phase A used `NUGET_PACKAGES=<scratch>` with a nuget.org-only source.

## 5. Harness limitations

- The harness uses closed-generic registrations (REL-001), `ValidateOnBuild=false` for EF (REL-010) and a harness-supplied
  `IEventContextAccessor` (REL-036). Behaviors behind these workarounds could differ once the real composition works. WP-02
  re-runs every suite on real composition.
- The caching inner source is an in-process counting repository. The decorator and Redis are real. Source-side behavior
  (e.g. EF query cost under stampede) is not measured.
- The outbox concurrency test uses a recording `IEventPublisher`. The store and dispatcher are real; broker effects are not.
- Timing results (8.1 s to dead-letter, 30 s consume wait) come from one machine (macOS arm64, Docker Desktop, 10 CPUs). The
  harness asserts contract outcomes, not timings.
- Single runs: no repetition was used to measure flakiness. The outbox PostgreSQL duplicates (1,000 of 1,000) and every
  deterministic failure are far outside a flake margin. The SQL Server outbox "no duplicates" result is one run, not a proof.

## 6. Governance and process risks

| Risk | Detail | Mitigation |
|---|---|---|
| No required checks on `main` | `gh api …/branches/main/protection` returns 404. §5 "every new test runs in a required CI job" cannot be satisfied | Maintainer decision: enable branch protection (README §Decisions) |
| Gate 5 has no test filter | `ctx.py:490-491`. Quarantined repros in the `.sln` would fail every Gate 5 (conflicts with §R.5) | Made by the maintainer; under review as PR #15 (`pipeline/gate5-knowndefect-filter`), filter semantics EXECUTED-verified |
| QGS fails on every main push | The baseline refresh is refused (score 35.16 < 36.45) on every visible main run. The baseline cannot advance | Reported as a governance defect; not fixed (out of scope). It does not block Gate 5, which uses a temporary copy |
| Release dry run "green" while blocked | `ci.yml:421-431` treats preflight exit 2 as a pass | RELEASE-GATE-001 proposal |
| §R.7 not mechanically enforced | The preflight does not read the register | RELEASE-GATE-001 proposal |
| Deadline 2027-02-28 | Six dated exceptions expire about 13 weeks from Phase A | Order in WorkPackages.md §3; renewal policy in §5 |
| Open external PRs #1–#4 (`devin/*`, 2026-04) | Security and test PRs against an old base. They are likely to conflict with recovery work | Maintainer decision |
| Contract changes accumulate before 2.0 | ADR-REL-002/007/013 are breaking. Delaying them past 2.0 forces a 3.0 | ADR-REL-012 requires them before the first 2.0 tag |

## 7. Hygiene residue (not registered as defects)

- `TryCatch.cs:39-50` writes to `Console` and swallows when no handler is set (the `Console` write is now registered as REL-049). EF and Dapper reference TryCatch 1.0.0 from NuGet,
  which pulls Newtonsoft.Json into the providers transitively (§F.3). TryCatch is unused in provider code (STATIC).
- `Utilities.cs:97,125-140,931` contains bare `catch { }` blocks (STATIC).
- `EfErrorTranslator.cs:30-31` uses `throw exception;`, which resets the stack trace (STATIC).
- `Dapper.Contrib` 2.0.78 is referenced but unused (STATIC).
- Two public types are named `OutboxDispatcherOptions`, one in EDA and one in Mongo (STATIC).
- The Kafka options validator discards its error message (REL-036).
