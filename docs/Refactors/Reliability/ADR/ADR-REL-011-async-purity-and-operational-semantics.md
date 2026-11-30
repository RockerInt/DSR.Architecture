# ADR-REL-011: Async purity, hosted-service failure visibility and bounded retries

- **Status:** Proposed (Phase A draft). Not accepted. Acceptance by the maintainer is required (CLAUDE.md §R.2).
- **Date:** 2026-11-29
- **Recovery program:** docs/Refactors/Reliability/
- **Defects:** REL-002 (sync part), REL-034, REL-035, REL-040, REL-045; REL-042 (index-creation failure visibility only; assigned 2026-11-30 by ADR-REL-013's revision, decisions unchanged)
- **Affected packages:** Persistence.EntityFramework, Persistence.Dapper, Infrastructure.EDA, EDA providers, Caching; Persistence.Mongo (REL-042 index initializer, added 2026-11-30)
- **Public-API impact:** Additive: `IHealthCheck` registrations, metrics. No signature removal.
- **ApiCompat classification:** Additive.
- **Must land before 2.0:** Recommended.

## Decisions proposed
1. **No synchronous I/O in async paths.** This is enforced in two ways:
   - **Executable:** a conformance fixture wraps connections in a guard `DbConnection`/`DbCommandInterceptor` that fails the test on
     any synchronous `Open`, `Execute*` or `Commit` inside an async API call. The Phase A interceptor already detected the
     synchronous query in REL-002.
   - **Static:** extend FF-004 (sync-over-async scanner) to flag `Connection.Open()`, `BeginTransaction()`, `Commit()`, `.Count()`
     on `IQueryable`, and `EF.CompileQuery` in async methods. The empty allowlist stays the policy.
2. **Hosted-service failure visibility.**
   - Every long-running loop is a `BackgroundService` with supervised restart and backoff.
   - Faults are logged at Error/Critical through an injected `ILogger`. No `NullLogger` defaults in DI-created types.
   - Each loop exposes a health check: Unhealthy while faulted, Degraded while backing off.
   - Metrics: `*.loop.faulted`, `*.loop.last_success_age`.
3. **Bounded retries everywhere:** consumer retries (attempt cap), outbox (time budget, ADR-REL-001), cache (single retry, then
   fail-open), dispatcher iteration (exponential backoff).
4. **Resilience parity (UNIFICATION-002):** one documented transient-retry behavior per provider, built on the ADR-REL-008 classifier.
   The EF breaker decorates the executor actually used.
5. **Logging hygiene:** payloads, credentials and tenant data are never logged. Error logs carry MessageId, Topic and error code only.
