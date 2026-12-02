# Common rules for every deep-review subagent (read fully before starting)

## Target
- Repository: <repo> (Dsr.Architecture, a reusable .NET 10 framework, Clean Architecture + DDD,
  published 1.x on nuget.org; next release is 2.0 and may break 1.x when an accepted ADR justifies it).
- Branch `review/deep-2026-12`, commit 7ae88d4 (== origin/main). Date: 2026-12-02.
- Stated purpose (README.md): modular enterprise .NET framework, Clean Architecture + DDD, usable from a small simple monolith
  up to highly distributed, high-performance, resilient, highly available systems, through composable packages. Second half:
  AI coding agents (Claude Code, Codex, Gemini CLI) in OTHER repositories must be able to use it correctly.

## Hard constraints
- The repository is READ-ONLY for you. No edits, no `git` state changes, and NO `dotnet build/test/restore/pack` inside the repo
  (a test run is in progress and shares bin/obj). Never run `.claude/orchestration/scripts/ctx.py` (except `status`).
- Executable verification is encouraged where cheap: create a project under
  ../dsr-deep-review-scratch/verify/<your-area>/<name>/ and copy
  ../dsr-deep-review-scratch/consumer/nuget.config next to it, fixing relative paths
  (`globalPackagesFolder` -> ../dsr-deep-review-scratch/nuget-cache, local feed ->
  ../dsr-deep-review-scratch/feed). That feed holds all 22 Dsr.Architecture.* packages packed from THIS commit
  (versions as in each csproj, e.g. EntityFramework 1.0.5, Application 2.0.0). Use only the public API through those packages.
  Docker is available (Testcontainers OK). Remove every container you start; run `docker ps` at the end and report it.
- Never invent results. If you did not run it, it is STATIC or UNVERIFIED.

## Existing baseline you must use, not redo
`docs/Refactors/Reliability/`: DefectRegister.md (REL-001..REL-052 with status), ContractMatrix.md, RootCauses.md, ResidualRisks.md,
WorkPackages.md (WP-01a..WP-19, FS-REL-* FeatureSpecs in docs/Claude/featurespecs/), ADR/ (ADR-REL-001..013; only 013 is Accepted).
Done so far: WP-01a (quarantine) and WP-02a (persistence registration builders, PR #35). Queued: FS-REL-02b/c/d, FS-REL-02a-EF-PROBE,
FS-ARCH-C (must start by 2027-01-15; exceptions expire 2027-02-28), then WP-03.. per WorkPackages.md §3.
Do NOT re-report a registered REL defect. Mention a REL id only when you found something new about it (wrong status, wrong
location, wider scope, already fixed, etc.). README, docs/Wiki/01-11, package READMEs, ARCHITECTURE_BACKLOG.md "Shipped" items,
package descriptions and CLAUDE.md "Commands" statements are CLAIMS to verify; stale docs are themselves findings.
CLAUDE.md and tests/CLAUDE.md are the governance constitution (read the parts relevant to you).

## Evidence rules
- Every finding has an evidence label: EXECUTED (you ran it on this commit; give command + result), STATIC (code reading,
  file:line), UNVERIFIED (inference). file:line is mandatory for STATIC.
- Separate FACTS, ARCHITECTURAL OPINIONS and STRATEGIC RECOMMENDATIONS explicitly.
- Do not treat counts of files/lines/packages as quality. Do not recommend an abstraction because enterprise frameworks have it;
  show the need.

## Scenarios (used across areas)
S1 simple CRUD monolith · S2 modular monolith · S3 microservice with reliable messaging (outbox/inbox, Kafka/NATS, idempotency,
retries, DLQ, observability, health) · S4 high-throughput read-heavy (caching, compiled queries, Dapper, read models, stampede)
· S5 event-sourced domain (event store, snapshots, projections, upcasting, concurrency) · S6 highly available distributed system
(multi-instance safety, partial failure, resilience, sagas, scheduling, multi-tenancy).

## Finding format (every finding)
- ID (prefix given in your task), Severity (CRITICAL / HIGH / MEDIUM / LOW), Evidence label
- Location file:line
- Observed behavior / Expected behavior
- Why it matters (purpose half and/or scenario S1–S6 it hurts)
- How to verify (exact test or command)
- Recommended correction
- Dependencies and side effects; related existing item (REL-NNN, WP, FS, backlog line) or "none"
Severity guide: CRITICAL = data loss/corruption, cross-identity leak, silently wrong results, success reported on failure,
total unusability of an advertised capability. HIGH = wrong behavior on a common path, failure hidden, contract broken.
MEDIUM = edge-case wrong behavior, degraded operability. LOW = hygiene.

## Output
Write your full report as markdown to ../dsr-deep-review-scratch/reports/<your-area>.md and return the same
report as your final message (aim for 2,500–5,000 words; findings first, then facts/opinions/recommendations). List every
command you executed and its result in an "Executed" section, and the `docker ps` output at the end.
