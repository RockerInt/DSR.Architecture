# ADR-REL-021: Rename Infrastructure.EDA.Abstractions to Messaging.Abstractions (resolves FS-ARCH-C C-01)

- **Status:** Proposed (2026-12-02 draft, from deep review 2026-12 decision D6). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
- **Date:** 2026-12-02
- **Recovery program:** docs/Refactors/Reliability/
- **Defects / candidates:** FS-ARCH-C C-01 (temporary exception, expires 2027-02-28); review IMP-303, DEBT-320.
- **Affected packages:** Infrastructure.EDA.Abstractions (renamed), and every project that references it: Application,
  Infrastructure.EDA, EDA.InMemory, EDA.Outbox.EntityFramework, EDA.Providers.Kafka, EDA.Providers.NATS.
- **Public-API impact:** Package id, assembly name and root namespace change. No type moves, no member changes.
- **ApiCompat classification:** Breaking in name only; nothing to break for consumers, because the package was never published.
- **Must land before 2.0:** Yes; before the first publish of the package, and before 2027-02-28 (FS-ARCH-C guard).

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
- **Why it is a violation today:** only the `Infrastructure.` prefix. `ci.yml:313-320` (dependency-direction job) allows the
  Application → `Infrastructure\.EDA\.Abstractions\.csproj` edge as the dated FS-ARCH-C-01 exception, guarded by
  `ARCH_C_EXPIRES=2027-02-28` (`ci.yml:305-308`). The Application types that need it (`IEventPublisher`, `IMessageContext`,
  `MessageEnvelope`, `IIntegrationEventHandler`) use its contracts.

## Options
1. **Rename and reclassify** as an abstraction-layer package `Dsr.Architecture.Messaging.Abstractions`. **Recommended** (IMP-303).
2. **Move `IIntegrationEvent` and the contracts Application needs into Application.** Splits the messaging contract across two
   packages, and EDA would depend on Application for its own wire types. Fallback only.
3. **Renew the exception** past 2027-02-28. Defers the problem; rejected.

## Decision proposed
1. Rename package id, assembly name, project folder and root namespace from `Dsr.Architecture.Infrastructure.EDA.Abstractions` to
   `Dsr.Architecture.Messaging.Abstractions`. Types and members keep their names. `InternalsVisibleTo` keeps pointing at
   `Dsr.Architecture.Infrastructure.EDA`.
2. Classify it as an abstraction package. Cardinal Rule 1 chain becomes:
   `Infrastructure -> Application -> {Persistence.Abstractions, Messaging.Abstractions} -> Domain.Specifications/Domain` (Messaging.Abstractions
   references Domain and Result only). Cardinal Rule 2 applies to it: no broker, EF or Mongo types.
3. The dependency-direction job: replace the exception line with an explicit allowed edge (Application → Messaging.Abstractions),
   add a rule "Messaging.Abstractions may reference only Domain and Result", delete the FS-ARCH-C-01 comment. The `ARCH_C_EXPIRES`
   guard stays until C-03 and C-04 are also resolved (FS-ARCH-C criterion).
4. No `[TypeForwardedTo]` and no shim package: there is no published consumer.

## Consequences
- Packages: six `src/` projects and four test projects change `ProjectReference` paths and `using` directives (mechanical; no
  behavior change). Kafka, NATS, InMemory and Outbox.EF keep their own package ids (`Infrastructure.EDA.*`); only their
  `using Dsr.Architecture.Infrastructure.EDA.Abstractions…` lines change.
- Documents that name the old package must be updated in the same PR: ADR-REL-002 and ADR-REL-012 tables, FS-ARCH-C, package
  READMEs, `.github/workflows/ci.yml`, ContractMatrix.md.
- **CLAUDE.md needs a maintainer edit** on acceptance (not done here): Cardinal Rule 1 chain (§C.1) and the Commands section line
  "Application -> Infrastructure.EDA.Abstractions is a temporary exception (FS-ARCH-C-01, expires 2027-02-28)".
- ADR-REL-023 (2.0 scope) interaction: Application is proposed stable 2.0.0. A stable package cannot depend on a prerelease without
  NuGet warning NU5104 at pack. So Messaging.Abstractions must ship stable whenever Application does, even if the EDA implementations
  ship as previews.
- Tests (§R.5): no behavioral test is needed (rename only). Required: build with `TreatWarningsAsErrors`, the dependency-direction job
  passing without the exception, and a self-test that injects Application → Infrastructure.EDA and expects the job to fail (IMP-301).
- Owning work: FS-ARCH-C C-01 (draft fixed in the same PR as this ADR; `init` no later than 2027-01-15).

## Open questions
1. Name: `Messaging.Abstractions` (proposed) vs `Eda.Abstractions`. "Messaging" matches the Application `Messaging` namespace.
2. Should the namespace drop `Infrastructure` in the EDA implementation packages too? Not proposed here (§R.3 and scope).
