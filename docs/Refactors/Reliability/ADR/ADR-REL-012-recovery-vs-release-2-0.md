# ADR-REL-012: Recovery vs release 2.0, and informing 1.x consumers

- **Status:** Proposed (Phase A draft). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
- **Date:** 2026-11-29
- **Recovery program:** docs/Refactors/Reliability/
- **Defects:** REL-043; release questions CORRECTNESS-002, CORRECTNESS-003
- **Affected packages:** all
- **Public-API impact:** Summarizes the other ADRs.
- **ApiCompat classification:** Per package below.
- **Must land before 2.0:** This ADR is the 2.0 plan input.

## Public-API changes per recovery ADR

| ADR | Changes public API? | Packages | Lands before 2.0 |
|---|---|---|---|
| 001 Outbox claiming | additive options + schema | EDA, Outbox.EF, Mongo | yes |
| 002 Inbox | **breaking** (`IInboxStore`) | EDA.Abstractions, EDA | yes |
| 003 Kafka | additive options; behavior | Kafka | yes |
| 004 Cache keys/serialization | additive (B); breaking Domain if C | Caching (Domain if C) | yes |
| 005 Cache failure mode | additive; behavior | Caching | yes |
| 006 Dapper subset | behavior (wrong → explicit failure) | Dapper | yes |
| 007 Destructive / parity | semantic (major) | Persistence.Abstractions + 3 providers | yes |
| 008 Error translation | none (defect fix) | EF, Dapper, Application | yes |
| 010 Tiers | docs | all | yes |
| 011 Operational | additive | EF, Dapper, EDA, Kafka, NATS, Caching | yes |
| 013 Composition | **breaking** (registration model) | EF, Mongo, Dapper, Caching, EDA, Application, Persistence.Abstractions (+1 type) | yes |

Everything above lands before the first 2.0 tag, so that no ADR forces a 3.0 (§R.7).

## Version plan (proposal)
- **2.0.0:** Persistence.Abstractions, Persistence.EntityFramework, Persistence.Mongo, Domain (only if ADR-004 option C is adopted),
  Application (already 2.0.0 in the repo).
- **First release (1.0.0 or 2.0.0, maintainer choice; recommendation 2.0.0 for a uniform family)** for the 13 never-published packages.
- **Patch/minor** for the packages without API change, decided by the preflight report.
- The CONFLICT packages (same version, different content: Domain 1.0.6, Domain.Specifications 1.0.5, Persistence.Abstractions 1.0.7,
  TryCatch 1.0.0, EF 1.0.5, Utilities 1.0.5, Provider 1.0.4) **must bump** before any publish (REL-043).

## Informing 1.x consumers (defects with published impact YES)
- REL-001 (EF 1.0.5 registration unusable), REL-002/003 (EF 1.0.5 read path fails), REL-043 (Domain 1.0.6 binary break with Mongo 1.0.7).
- Options:
  - (a) release notes only;
  - (b) NuGet **deprecation** of EF 1.0.x and Mongo 1.0.x with the message "Unusable: see 2.0 release notes; migrate to 2.0";
  - (c) a 1.0.6 hotfix.
- **Recommendation: (b) together with (a).** The packages cannot work through their documented registration, so deprecation
  prevents new adoption at no cost to existing (non-working) consumers. Option (c) contradicts §R.1, under which nothing is owed to 1.x.
- Unpublished packages (Dapper, Caching, EDA, Kafka, NATS, Result): release notes only.
- **Note 2026-11-30:** REL-001 does not reproduce on Mongo 1.0.7 (API absent; see DefectRegister). The Mongo 1.0.x
  deprecation basis is invalid; pending revision (ARCHITECTURE_BACKLOG.md ADR-012-REV).

## Open release questions
- **EventSourcing outside the `.sln` (CORRECTNESS-002):** add it to the `.sln` so CI builds it, tier it *Contracts-only*
  (ADR-REL-010), and publish it only after its namespaces stop squatting `Dsr.Architecture.Domain.*`. That rename is breaking,
  but the package is unpublished.
- **EF Core in Domain.Specifications (CORRECTNESS-003, Known Debt):** remains a Known Architectural Debt for 2.0. Removing it is
  breaking for Domain.Specifications (published 1.0.5). The proposal is to do it in 2.0 only if the ISP split of `IReadRepository`
  also lands there; otherwise carry it to 3.0 with a DEPRECATIONS.md entry. **The maintainer decides.**

## Release gate (§R.7)
No `release/*` tag while any CRITICAL entry in DefectRegister.md is open for a package being released. The backlog proposal
for mechanical enforcement is in WorkPackages.md §6.
