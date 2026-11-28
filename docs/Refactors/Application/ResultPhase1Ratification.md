# Phase 1 Ratification Brief (RESULT-2026-Q2)

**Required by plan §Phase 1.3 step 1 before V2 implementation lands.**
This document is the ARCHITECT sign-off artifact for the V2 public shape,
the `ErrorCategory` enum values, and the `ErrorCode` catalog seed.

Sign below to authorize steps 2–10.

| Approval | Value |
|----------|-------|
| ARCHITECT | @jonathan-jimenez — _signed: 2026-04-20_ |
| CODE AUDITOR | TBD |
| MIGRATION ENGINEER | TBD |

---

## 1. V2 public shape (additive, same assembly)

```csharp
namespace Dsr.Architecture.Result.V2;

public interface IResult
{
    bool                          IsSuccess       { get; }
    bool                          IsFailure       => !IsSuccess;
    IReadOnlyList<Error>          Errors          { get; }
    string                        CorrelationId   { get; }
    ErrorCategory?                PrimaryCategory { get; }
}

public interface IResult<out T> : IResult
{
    T? Value { get; }
}

public readonly record struct Outcome<T> : IResult<T>;
public readonly record struct Outcome    : IResult;   // non-generic alias
public readonly record struct ErrorCode(string Namespace, string Key);
public sealed record          Error(ErrorCode Code, ErrorCategory Category, string Message, Exception? Cause = null);
public enum                   ErrorCategory { /* see §2 */ }
```

Invariants:

- `Outcome<T>` is a `readonly record struct` — value-type by design, no
  mutation surface, `with`-expression-friendly.
- `Outcome<T>` satisfies `IsSuccess ^ IsFailure` (property-based test `I1`).
- `Error` is a sealed record — reference identity on logical equality.
- `ErrorCode` is a `readonly record struct` — zero-allocation catalog
  lookups; namespace gate enforced by `DSR_RES_001`.
- `Exception? Cause` is retained for diagnostics; NEVER serialized on the
  wire (see `OutcomeJsonSerializerContext` `JsonIgnore`).

## 2. `ErrorCategory` enum values (ratified)

Closed set. New values require an ADR plus a bump of the metric schema
version (per `OutcomeTelemetrySchema.md §Schema governance`).

```csharp
public enum ErrorCategory
{
    Validation,    // input invariants failed — caller can fix and retry
    BusinessRule,  // domain invariant failed — caller-facing, non-transient
    Conflict,      // state conflict (e.g. optimistic concurrency)
    NotFound,      // requested resource does not exist
    Unauthorized,  // authentication missing or invalid
    Forbidden,     // authenticated but not permitted
    Concurrency,   // optimistic/ pessimistic concurrency collision
    Integration,   // upstream dependency produced an error
    Unavailable,   // transient — retryable with backoff
    Critical       // unexpected failure — exception-translated
}
```

Retry decision mapping (for `IConsumerRetryPolicy` — ratified):

| Category       | Decision  |
|----------------|-----------|
| Validation     | `DoNotRetry` |
| BusinessRule   | `DoNotRetry` |
| Conflict       | `RetryWithBackoff` (bounded) |
| NotFound       | `DoNotRetry` |
| Unauthorized   | `DoNotRetry` |
| Forbidden      | `DoNotRetry` |
| Concurrency    | `RetryWithBackoff` (bounded) |
| Integration    | `RetryWithBackoff` |
| Unavailable    | `RetryWithBackoff` |
| Critical       | `DeadLetter`  |

## 3. `ErrorCode` catalog seed (ratified)

Closed catalog. Consumer assemblies are forbidden from constructing
`new ErrorCode("dsr.*", ...)` — enforced by `DSR_RES_001` at `warning`.

| Code                              | Category      |
|-----------------------------------|---------------|
| `dsr.persistence.concurrency`     | `Concurrency` |
| `dsr.persistence.unique_violation`| `Conflict`    |
| `dsr.persistence.transient`       | `Unavailable` |
| `dsr.persistence.unknown`         | `Critical`    |
| `dsr.spec.translation_failed`     | `Integration` |
| `dsr.validation.failed`           | `Validation`  |
| `dsr.authz.unauthorized`          | `Unauthorized`|
| `dsr.authz.forbidden`             | `Forbidden`   |
| `dsr.resource.not_found`          | `NotFound`    |
| `dsr.business_rule.violated`      | `BusinessRule`|
| `dsr.integration.upstream_error`  | `Integration` |
| `dsr.critical.unknown`            | `Critical`    |

## 4. Feature flag semantics

`ApplicationPipelineOptions.UseV2Outcome`:

- Type: `bool`, default `false`.
- Scope: DI-registered `IOptions<ApplicationPipelineOptions>`; read once at
  behavior registration time, not per-request.
- Toggle: flipping at runtime is NOT supported. A restart is required.
- Observable effect: when `true`, V2 behaviors replace V1 in the MediatR
  pipeline. V1 types remain public and consumable via adapters.

## 5. Out-of-scope for Phase 1

- Removal of V1 — Phase 3.
- Source-gen code-fixes — Phase 3.
- Flag flipped to `true` default — Phase 2.
- API edge assembly `Dsr.Architecture.Api` — separate PR, owner: API ENGINEER.

---

**On ARCHITECT signature, MIGRATION / APPLICATION / DOMAIN / INFRA / EDA /
OBSERVABILITY / API engineers may proceed with their Phase 1 §Phase 1.3
steps 2–10 in parallel.**
