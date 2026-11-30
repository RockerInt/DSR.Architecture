# ADR-REL-010: Support tiers for providers, brokers and packages

- **Status:** Proposed (Phase A draft). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
- **Date:** 2026-11-29
- **Recovery program:** docs/Refactors/Reliability/
- **Defects:** REL-031, REL-044, P10 claims (MySQL/Oracle/SQLite), EventSourcing
- **Affected packages:** all (package descriptions, README, `DatabaseProvider` enum documentation)
- **Public-API impact:** None (tiering only; no package or capability removal, §R.3). Optional `[Experimental]`-style attribute is NOT proposed.
- **ApiCompat classification:** N/A.
- **Must land before 2.0:** Yes (tiers appear in 2.0 release notes).

## Proposal
Each provider and capability carries a tier in its package description and README. A capability is **Stable** only while its
conformance suite passes in a required CI job.

| Tier | Meaning | Initial assignment (proposal) |
|---|---|---|
| Stable | Conformance suite green in a required job | none today (every provider has CRITICAL defects) |
| Preview | Implemented, conformance in progress; may change in minor versions | EF (SQL Server, PostgreSQL), Mongo, Dapper (SQL Server, PostgreSQL, SQLite), Caching (Redis), Outbox EF (SQL Server, PostgreSQL), Kafka, NATS (core and JetStream), InMemory |
| Contracts-only | Interfaces without an implementation | EventSourcing, Inbox store (until ADR-REL-002 ships one) |
| Not supported | Advertised but not implemented | Dapper MySQL, Dapper Oracle (enum values only; README claims MySQL), tenant isolation in caching |

The program's exit criterion is that a provider is promoted to Stable by the WP that makes its suite green. Tiering removes nothing.
"Not supported" items stay in the backlog as proposals.
