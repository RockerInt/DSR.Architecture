# ADR-REL-021: Rename Infrastructure.EDA.Abstractions to Messaging.Abstractions (resolves FS-ARCH-C C-01)

- **Status:** Accepted (2026-12-03, RockerInt, maintainer), with the three corrections in "Acceptance". Drafted 2026-12-02 from deep review 2026-12 decision D6.
- **Date:** 2026-12-02
- **Recovery program:** docs/Refactors/Reliability/
- **Defects / candidates:** FS-ARCH-C C-01 (temporary exception, expires 2027-02-28); review IMP-303, DEBT-320.
- **Affected packages:** Infrastructure.EDA.Abstractions (renamed), and every project that references it: Application,
  Infrastructure.EDA, EDA.InMemory, EDA.Outbox.EntityFramework, EDA.Providers.Kafka, EDA.Providers.NATS.
- **Public-API impact:** Package id, assembly name and root namespace change. No type moves, no member changes.
- **ApiCompat classification:** Breaking in name only; nothing to break for consumers, because the package was never published.
- **Must land before 2.0:** Yes; before the first publish of the package, and before 2027-02-28 (FS-ARCH-C guard).

## Acceptance
Accepted by the maintainer on 2026-12-03, per CLAUDE.md §R.2, in the PR that applies the CLAUDE.md edits it requires (§C.1 and the
Commands bullet on Cardinal Rule 1). Maintainer's message, verbatim (the ADR-REL-021 part; the full messages are in
`docs/Reviews/2026-12-DeepReview/DECISIONS.md` §7):

> ADR-REL-021: accept with the three fixes from your brief: allow
> M.E.DependencyInjection.Abstractions; state the rule independently of the CI job
> (C-01 becomes one allowed edge in the FS-DR-04 allowed-edges matrix); rename the package
> id in DefectRegister entries and release-gate fixtures in the same PR. CLAUDE.md §C.1
> chain and the Commands bullet as in your brief. Update the FS-ARCH-C draft accordingly.

The three corrections are applied in "Decision" (items 2 and 3) and "Consequences" below. "The same PR" for the package-id rename in
the Defect Register and the release-gate fixtures is the PR that renames the package (FS-ARCH-C C-01), not the accepting PR: the
release gate (`.github/scripts/release/register.py`) rejects a register entry that names a package id the repository does not
build, so renaming the register before the project would fail the release preflight.

## Context and evidence
- **Never published** (EXECUTED in Phase A: `Baseline.md:139`, nuget.org API): "Analyzers, Api, EventSourcing, Caching, EDA,
  EDA.Abstractions, … **never published**". Repo version `1.0.0` (`…EDA.Abstractions.csproj:16`).
- **Its own references** (STATIC, `…EDA.Abstractions.csproj:20-22`): `Domain`, `Result`, and
  `Microsoft.Extensions.DependencyInjection.Abstractions` `10.0.*`. It has `InternalsVisibleTo Dsr.Architecture.Infrastructure.EDA`
  (`:26`). No provider or infrastructure types: the same shape as `Persistence.Abstractions`.
- **Referenced by** (STATIC, csproj grep): `src/`: Application, Infrastructure.EDA, EDA.InMemory, EDA.Outbox.EntityFramework,
  EDA.Providers.Kafka, EDA.Providers.NATS. `tests/`: Application.Tests, Eda.Tests, EDA.Providers.NATS.Tests,
  Persistence.Conformance.Tests. Source files using the namespace: 39 in the package itself, 24 in EDA, 10 in NATS, 6 in Kafka,
  4 in Application, 4 in InMemory, 3 in Outbox.EF; 24 in tests.
- **Why it is a violation today:** only the `Infrastructure.` prefix. Since FS-DR-04 the dependency-direction job reads one allow-list,
  `.github/scripts/dependency-graph/allowed-edges.json`, where the Application → `Dsr.Architecture.Infrastructure.EDA.Abstractions`
  edge is the dated exception `FS-ARCH-C-01` (expires 2027-02-28). (At drafting, 2026-12-02, it was a grep exception in `ci.yml`.) The Application types that need it (`IEventPublisher`, `IMessageContext`,
  `MessageEnvelope`, `IIntegrationEventHandler`) use its contracts.

## Options
1. **Rename and reclassify** as an abstraction-layer package `Dsr.Architecture.Messaging.Abstractions`. **Recommended** (IMP-303).
2. **Move `IIntegrationEvent` and the contracts Application needs into Application.** Splits the messaging contract across two
   packages, and EDA would depend on Application for its own wire types. Fallback only.
3. **Renew the exception** past 2027-02-28. Defers the problem; rejected.

## Decision (accepted 2026-12-03; proposed text with the acceptance corrections)
1. Rename package id, assembly name, project folder and root namespace from `Dsr.Architecture.Infrastructure.EDA.Abstractions` to
   `Dsr.Architecture.Messaging.Abstractions`. Types and members keep their names. `InternalsVisibleTo` keeps pointing at
   `Dsr.Architecture.Infrastructure.EDA`.
2. Classify it as an abstraction package, beside `Persistence.Abstractions`. Cardinal Rule 1 becomes
   `Infrastructure -> Application -> Persistence.Abstractions -> Domain.Specifications -> Domain`, plus
   `Application -> Messaging.Abstractions -> Domain`. **Messaging.Abstractions may reference only the projects Domain and Result and
   the package `Microsoft.Extensions.DependencyInjection.Abstractions`** (acceptance correction 1: the package already references
   it, `…EDA.Abstractions.csproj:20-22`). Cardinal Rule 2 applies to it: no broker, EF, Mongo or other provider types.
3. **The rule, independent of how CI checks it** (acceptance correction 2): Application → Messaging.Abstractions is an allowed inward
   edge, and Messaging.Abstractions' only allowed edges are those in decision 2. In the FS-DR-04 allowed-edges matrix
   (`.github/scripts/dependency-graph/allowed-edges.json`, the single authority the dependency-direction job reads), FS-ARCH-C C-01
   replaces the dated exception `FS-ARCH-C-01` with one allowed edge under `Dsr.Architecture.Application`, and renames the
   `Dsr.Architecture.Infrastructure.EDA.Abstractions` entry and every edge that names it. Expiry guards for the other FS-ARCH-C
   items stay until those items are resolved (FS-ARCH-C criterion).
4. No `[TypeForwardedTo]` and no shim package: there is no published consumer.

## Consequences
- Packages: six `src/` projects and four test projects change `ProjectReference` paths and `using` directives (mechanical; no
  behavior change). Kafka, NATS, InMemory and Outbox.EF keep their own package ids (`Infrastructure.EDA.*`); only their
  `using Dsr.Architecture.Infrastructure.EDA.Abstractions…` lines change.
- Documents and files that name the old package id are updated in the PR that renames it (FS-ARCH-C C-01): ADR-REL-002 and
  ADR-REL-012 tables, package READMEs, ContractMatrix.md, `.github/scripts/dependency-graph/allowed-edges.json` (and the
  `legacy-comparison.md` beside it), `.github/workflows/outcome-conformance.yml`, and (acceptance correction 3):
  - **DefectRegister.md:** every "Affected packages" cell that names `Dsr.Architecture.Infrastructure.EDA.Abstractions` (REL-029 and
    REL-072 at acceptance) and the Component lines that name it. Evidence tables recorded before the rename (REL-073's restore
    tables) keep the id they recorded.
  - **Release-gate fixtures and exceptions** (`.github/scripts/release/` fixtures, `.github/release-exceptions.json`): every
    occurrence of the old id. None exists at acceptance (grep, 2026-12-03); any added before the rename is renamed with it.
  - The release gate rejects unknown package ids, so these renames land in the same commit range as the project rename, not earlier.
- **CLAUDE.md** (applied in the accepting PR, §R.2): the Cardinal Rule 1 chain (§C.1) and the Commands bullet on Cardinal Rule 1.
  Until C-01 merges, that bullet still names the dated exception, because the package has not been renamed yet.
- ADR-REL-023 (2.0 scope) interaction: Application is proposed stable 2.0.0. A stable package cannot depend on a prerelease without
  NuGet warning NU5104 at pack. So Messaging.Abstractions must ship stable whenever Application does, even if the EDA implementations
  ship as previews.
- Tests (§R.5): no behavioral test is needed (rename only). Required: build with `TreatWarningsAsErrors`, the dependency-direction check
  passing without the `FS-ARCH-C-01` exception, a self-test that injects Application → Infrastructure.EDA and expects the check to fail
  (IMP-301), and one that injects a forbidden reference from Messaging.Abstractions (e.g. to Persistence.Abstractions) and expects it to fail.
- Owning work: FS-ARCH-C C-01 (draft fixed in the same PR as this ADR; `init` no later than 2027-01-15).

## Open questions
1. ~~Name: `Messaging.Abstractions` vs `Eda.Abstractions`.~~ Settled at acceptance: `Dsr.Architecture.Messaging.Abstractions`.
2. Should the namespace drop `Infrastructure` in the EDA implementation packages too? Not proposed here (§R.3 and scope).
