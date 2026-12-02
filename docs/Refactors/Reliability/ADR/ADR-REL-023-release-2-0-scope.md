# ADR-REL-023: 2.0 release scope (stable core, previews for the rest)

- **Status:** Proposed (2026-12-02 draft, from deep review 2026-12 decision D10). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2). The maintainer decides later.
- **Maintainer resolution C7 (2026-12-02, `docs/Reviews/2026-12-DeepReview/DECISIONS.md` §3 item 8):** the adjustment is accepted in substance: Messaging.Abstractions and Observability ship as stable 2.0.0. TryCatch, Utilities and Provider stay on 1.x with no new versions; they and `Dsr.Architecture.Infrastructure.Persistence` 1.0.10 (DEBT-112) go to the backlog deprecation item DEPRECATE-1X-001. Status stays Proposed: the maintainer decides the release scope later (D10).
- **Date:** 2026-12-02
- **Recovery program:** docs/Refactors/Reliability/
- **Defects / candidates:** REL-043, CAND-219, CAND-307 (packaging); every CRITICAL entry per package (§R.7).
- **Affected packages:** all 22 projects under `src/`.
- **Public-API impact:** None by itself. It decides which packages carry a stable `2.0.0` and which `2.0.0-preview.N`.
- **ApiCompat classification:** N/A (version policy). Previews keep the right to break between previews.
- **Must land before 2.0:** Yes; it is the release plan input together with ADR-REL-012.

## Context
- ADR-REL-012 proposes a uniform 2.0.0 family (including Mongo 2.0.0). The deep review found that only the core can plausibly meet §R.7
  (no open CRITICAL in a released package) on a reasonable horizon; messaging, caching, Dapper and Mongo carry most CRITICAL entries and
  most unbuilt seams (review 04, 08).
- ADR-REL-010 defines support *tiers* (Stable = conformance suite green in a required job). This ADR defines *version labels*. They are
  related but not the same: see decision 3.
- NuGet rule (STATIC, NuGet behavior): packing a stable package that depends on a prerelease package raises **NU5104**; the repo
  builds with `TreatWarningsAsErrors`, so the edge must not exist at pack time.

## Package rows (STATIC: csproj `<Version>` and `ProjectReference`s on the working tree, 2026-12-02)

| Package | Repo version | Dsr dependencies | Proposed 2.0 label | Note |
|---|---|---|---|---|
| Result | 1.0.0 | — | **2.0.0** (D10) | never published |
| Domain | 1.0.6 | Result | **2.0.0** (D10) | ADR-REL-019 lands first |
| Domain.Specifications | 1.0.5 | Domain | **2.0.0** (D10) | EF Core reference removed first (ADR-REL-018, IMP-305) |
| Persistence.Abstractions | 1.0.7 | Domain.Specifications | **2.0.0** (D10) | |
| Persistence.EntityFramework | 1.0.5 | Persistence.Abstractions, Result, Domain.Specifications; TryCatch 1.0.0 (nuget.org) | **2.0.0** (D10) | TryCatch edge: IMP-302 proposes removing it |
| Application | 2.0.0 | Domain, Persistence.Abstractions, **Infrastructure.EDA.Abstractions**, Result, Observability | **2.0.0** (D10) | see NU5104 below |
| Api | 1.0.0 | Result | **2.0.0** (D10) | never published |
| Observability | 1.0.0 | Result | **2.0.0** (proposal) | Application depends on it, so it must be stable |
| Infrastructure.EDA.Abstractions (→ Messaging.Abstractions, ADR-REL-021) | 1.0.0 | Domain, Result | **2.0.0** (proposal, deviates from D10's "EDA*") | Application depends on it |
| Analyzers | 1.0.0 | — | ships inside Result 2.0.0 (proposal, IMP-307); standalone id `2.0.0-preview.N` until CAND-203/211 are fixed | |
| Infrastructure.EDA | 1.0.5 | EDA.Abstractions, Application, Domain | 2.0.0-preview.N (D10) | never published (the 1.0.5 is a repo version only) |
| EDA.InMemory | 1.0.0 | EDA.Abstractions | 2.0.0-preview.N (D10) | |
| EDA.Outbox.EntityFramework | 1.0.0 | EDA.Abstractions | 2.0.0-preview.N (D10) | CAND-303 |
| EDA.Providers.Kafka | 1.0.0 | EDA.Abstractions, EDA | 2.0.0-preview.N (D10) | REL-025 |
| EDA.Providers.NATS | 1.0.0 | EDA.Abstractions, EDA | 2.0.0-preview.N (D10) | REL-031 |
| Infrastructure.Caching | 1.0.0 | Persistence.Abstractions, Domain, Domain.Specifications | 2.0.0-preview.N (D10) | REL-019/020/022 |
| Persistence.Dapper | 1.1.0 | Persistence.Abstractions, Result; TryCatch 1.0.0 (nuget.org) | 2.0.0-preview.N (D10) | never published |
| Persistence.Mongo | 1.1.0 | Persistence.Abstractions, Result; TryCatch 1.0.0 (nuget.org) | 2.0.0-preview.N (D10) | published 1.0.7; supersedes ADR-REL-012's "Mongo 2.0.0" |
| EventSourcing | 1.0.0 | Domain | 2.0.0-preview.N (proposal) | Contracts-only tier; contracts fixed by ADR-REL-017; not in the `.sln` today |
| TryCatch | (none in csproj) | — | **not in the 2.0 train** (proposal) | published 1.0.0; CONFLICT class (REL-043); any republish needs a new version |
| Utilities | 1.0.5 | — | **not in the 2.0 train** (proposal) | CAND-201 (CRITICAL) and REL-047; CONFLICT class |
| Infrastructure.Provider | 1.0.4 | Domain, Utilities | **not in the 2.0 train** (proposal) | CAND-201 regression at the published version number |

## Decision proposed
1. Stable `2.0.0`: Result, Domain, Domain.Specifications, Persistence.Abstractions, Persistence.EntityFramework, Application, Api (D10),
   plus Observability and Messaging.Abstractions because stable packages depend on them (proposal).
2. `2.0.0-preview.N`: Caching, Infrastructure.EDA and every `Infrastructure.EDA.*` implementation, Kafka, NATS, Dapper, Mongo (D10), and
   EventSourcing (proposal). A preview is promoted to `2.x` stable by the WP that closes its last CRITICAL and turns its conformance suite
   green in a required job.
3. A package may carry a stable version only if (a) no CRITICAL entry is open for it in DefectRegister.md (§R.7) and (b) its ADR-REL-010
   tier is Stable or Contracts-only. Preview labels may ship with open CRITICAL entries only if the release notes list them (§R.7
   maintainer acceptance still applies to any `release/*` tag).
4. TryCatch, Utilities and Provider stay on their 1.x line and are not published with 2.0 (proposal). Their 2.0-train dependents drop
   them (IMP-302) or reference them as published.
5. The release preflight (`.github/scripts/release/`) is extended to read the register per package and to fail on NU5104.

## Consequences and interactions (flagged)
- **NU5104 / ADR-REL-021:** stable Application → `Infrastructure.EDA.Abstractions` (the FS-ARCH-C-01 edge) forces that package to be
  stable. D10 lists "EDA*" as preview; this ADR therefore proposes the abstractions package as the one stable exception. If ADR-REL-021 is
  rejected and C-01 is solved by moving types into Application instead, the exception disappears.
- **Infrastructure.EDA depends on Application** (stable) — allowed (preview on stable). The reverse never exists.
- **§R.7 today:** the stable set still has open or candidate CRITICAL entries (EF REL-002/003; Result CAND-101; Application CAND-107; EF
  multi-context CAND-301 until ADR-REL-022's FS lands). The scope does not lower the bar; it limits which packages must meet it.
- **ADR-REL-010 tension:** ADR-REL-010 assigns EF to Preview tier. Decision 3(b) means a stable EF 2.0.0 requires EF's suite to be green
  first. Either the tier is promoted before release or EF moves to preview.
- **ADR-REL-012:** its "Version plan" section is superseded where it differs (Mongo, the uniform-family recommendation). Its CONFLICT
  bump rule and 1.x deprecation advice stay.
- Release notes list the label of every package and the criteria for promotion.

## Open questions
1. Observability and Messaging.Abstractions as stable: accept, or remove Application's dependency on them before 2.0?
2. EventSourcing: preview, or no publish at all until a consumer needs it?
3. Does "N" track a shared train number (all previews move together) or per package? Recommended: shared, simpler for consumers.
