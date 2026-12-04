# Patterns and Best Practices – Application Layer (Clean Architecture + DDD)

This document describes how the **Dsr.Architecture.Application** project should be structured and extended, aligned with the solution vision: **Enterprise Clean Architecture + DDD**.

The goal is to give a **unified view** of:

- What the Application layer is responsible for.
- Which building blocks exist today.
- Which patterns and behaviors you should use (and extend) when adding new features.

---

## 1. Role of the Application Layer

In DSR.Architecture, the Application layer sits between **Domain** and **Infrastructure / Presentation**:

- Orchestrates **use cases** (application services) using the domain model.
- Applies **cross-cutting concerns** (validation, logging, exception handling, transactions).
- Defines **contracts** and **abstractions** for:
  - How use cases are invoked (`IUseCase`, `ICommand`, `IQuery`).
  - How results are exposed (`Result`, `Result<T>`, `PagedResult<T>` from Domain).
  - How environment-dependent concerns are accessed (`ICurrentUserService`, `ITimeProviderService`).
- Stays independent from transport (HTTP, messaging) and persistence details.

Everything in this document builds on that responsibility.

---

## 2. Core Building Blocks

### 2.1 Use Cases and CQRS

**Existing types**

- `IUseCase<TResponse>` / `IUseCase<TRequest, TResponse>` and base classes `UseCase<TResponse>` / `UseCase<TRequest, TResponse>` (framework contract, no MediatR dependency since 2.0: handled by `IUseCaseHandler<TUseCase, TResponse>` and sent through `IUseCaseDispatcher.SendAsync`).
- `ICommand<TResponse>` / `ICommand<TRequest, TResponse>`: mark **write** operations.
- `IQuery<TResponse>` / `IQuery<TRequest, TResponse>`: mark **read-only** operations.

**Intent**

- **Commands** change state and typically return `Result` or `Result<T>`.
- **Queries** read state and typically return `Result<T>` or `PagedResult<T>`.

**Recommended conventions**

- Name commands and queries explicitly, e.g.:
  - `CreateOrderCommand`, `UpdateCustomerEmailCommand`.
  - `GetOrderByIdQuery`, `SearchCustomersQuery`.
- Group by feature (recommended) or by command/query folders.

This explicit CQRS style makes it very clear **where you can apply transactions, idempotency, and stronger invariants**.

---

### 2.2 Pipeline Behaviors (Cross‑Cutting Concerns)

The Application layer runs **use-case behaviors** (`IUseCaseBehavior<TUseCase, TResponse>`) to centralize cross-cutting concerns around every use case.
`IUseCaseDispatcher.SendAsync` resolves the behaviors registered for the use case and composes them outermost-first in registration order. The handler (`IUseCaseHandler<,>`) is resolved only at the innermost step, after every behavior has run, so it is constructed inside the transaction behavior's unit of work.
`AddDsrApplication(configuration, assemblies)` registers the handlers it scans and the default behaviors in a pinned order (Validation, Authorization, Logging, Metrics, ExceptionHandling, Idempotency, Transaction, DomainEventDispatch). A behavior you register before `AddDsrApplication` runs outermost; one you register after runs innermost.
A handler registered by hand outside the scan is not dispatched. Exactly one handler per use case is required across all `AddDsrApplication` calls on the same container.

Current behaviors:

1. **ValidationBehavior**
2. **LoggingBehavior**
3. **ExceptionHandlingBehavior**
4. **TransactionBehavior** (for commands)

Together they define a standard execution envelope for all use cases.

#### ValidationBehavior

- **Purpose:** Validate requests using FluentValidation **before** the handler runs.
- **Flow:**
  - Resolves all `IValidator<TRequest>` for the request.
  - Executes them asynchronously.
  - Converts validation failures to domain `Error` objects via `FluentValidationResultExtensions.AsErrors()`.
  - Returns `Result.Invalid(errors)` if there are errors, without executing the handler.
  - Logs validation errors with details (property and message).
- **Why:** Enforces input/business-rule validation in one place and keeps handlers focused on orchestration.
- **File:** `Application/Behaviors/ValidationBehavior.cs`

#### LoggingBehavior

- **Purpose:** Provide structured logging and basic performance metrics for each use case.
- **Flow:**
  - Logs request name and payload at `Information` level when handling starts.
  - Measures elapsed time with `Stopwatch`.
  - After handler execution:
    - If status is `Ok`, `NoContent`, or `Created`, logs success at `Information`.
    - Otherwise, logs at `Warning` including status, elapsed ms, and response.
- **Why:** Offers consistent, low-friction observability around all application operations.
- **File:** `Application/Behaviors/LoggingBehavior.cs`

#### ExceptionHandlingBehavior

- **Purpose:** Centralize error handling and protect callers from unhandled exceptions.
- **Flow:**
  - Wraps `next()` in a `try/catch`.
  - On `DomainException`:
    - Logs error with context.
    - Returns `Result.Error()` with the domain error message (when available).
  - On any other `Exception`:
    - Logs as an unhandled exception.
    - Returns `Result.Error("Unexpected server error")`.
- **Why:** Ensures consistent error shape and avoids leaking stack traces/technical details.
- **File:** `Application/Behaviors/ExceptionHandlingBehavior.cs`

#### TransactionBehavior (Commands Only)

- **Purpose:** Commit the Unit of Work once a **command** finishes successfully.
- **Flow:**
  - Applies only when `TRequest` implements `ICommand<TResponse>`.
  - Calls `next()` to execute the handler and obtain `TResponse`.
  - If `response.IsSuccess`:
    - Calls `IUnitOfWork.CompleteAsync()` to persist changes.
    - Logs successful commit at `Debug` level.
  - If commit fails:
    - Logs the exception.
    - Returns `Result.CriticalError("Failed to persist changes.")`.
- **Why:** Guarantees a single transaction boundary per command, without repeating commit logic in every handler.
- **File:** `Application/Behaviors/TransactionBehavior.cs`

#### Effective Pipeline Order

From outermost to innermost:

1. **ValidationBehavior** → Validate request.
2. **LoggingBehavior** → Log start and end, record duration.
3. **ExceptionHandlingBehavior** → Catch and translate exceptions.
4. **TransactionBehavior** (only for `ICommand`) → Commit UoW on success.
5. **Handler** → Execute business/use-case logic.

When you add new behaviors (authorization, metrics, etc.), position them **relative to these** depending on whether they should see raw exceptions, raw responses, or final Results.

---

### 2.3 Execution Context Abstractions

These abstractions expose **environment information** to handlers without coupling them to ASP.NET, authentication mechanisms, or system time.

#### ICurrentUserService

- **Purpose:** Provide information about the current user:
  - `UserId`, `UserName`, `IsAuthenticated`.
  - Claims and roles via helper methods.
- **Implemented by:** The host (e.g., API) using HTTP context, JWT claims, etc.
- **Use cases:** Authorization checks, auditing, ownership rules, multi-tenancy, etc.
- **File:** `Application/Abstractions/ICurrentUserService.cs`

#### ITimeProviderService

- **Purpose:** Provide the current UTC time (`UtcNow`) in a testable way.
- **Implemented by:** The host, optionally delegating to .NET’s `TimeProvider`.
- **Use cases:** Time-based business rules, audit timestamps, expiration checks.
- **File:** `Application/Abstractions/ITimeProviderService.cs`

These interfaces make it trivial to write tests that control user identity and current time.

---

## 3. Cross‑Cutting Patterns to Extend

On top of the existing building blocks, the following patterns are recommended extensions for enterprise scenarios.

### 3.1 Authorization Behavior

- **What:** A pipeline behavior that checks authorization **before** the handler runs.
- **Why:**
  - Centralizes permission logic.
  - Returns consistent `Result.Forbidden()` or `Result.Unauthorized()` values.
  - Keeps handlers focused on business orchestration.
- **Suggested shape:**
  - `IUseCaseAuthorizer<TRequest>` that returns `Result` or `bool`.
  - Behavior that:
    - Resolves the authorizer for `TRequest` (if any).
    - If unauthorized, returns `Result.Forbidden()` immediately.
    - Otherwise, calls `next()`.

Position this behavior **after Validation** (so it sees valid requests) and typically **before Logging** or immediately after Logging depending on what you want in the logs.

---

### 3.2 Idempotency for Commands

- **What:** Ensure that re‑sending the same command (same idempotency key) does not produce duplicate effects.
- **Why:**
  - Essential for APIs and messaging in unreliable networks.
  - Avoids duplicate resource creation or double side effects.
- **Suggested shape:**
  - Commands include an `IdempotencyKey` when required.
  - `IIdempotencyStore` abstraction in Application.
  - Behavior that:
    - Checks if the key has already been processed.
    - If yes, returns the stored Result.
    - If no, executes `next()`, then stores the Result against the key and lets TransactionBehavior commit.

This behavior typically wraps **around** TransactionBehavior for commands that require idempotency.

---

### 3.3 CorrelationId and Traceability

- **What:** A correlation identifier that flows through:
  - Request → Application layer → Domain Result → Logs → Messages/Events.
- **Why:**
  - Makes debugging distributed flows much easier.
  - Aligns with observability needs (logs, traces, metrics).
- **Suggested shape:**
  - Middleware in the host that:
    - Reads `CorrelationId` from headers or generates a new one.
    - Stores it in a context accessible to behaviors/handlers.
  - Logging and exception behaviors (and possibly handlers) read from that context and set `Result.CorrelationId`.

---

### 3.4 Domain Events Dispatch

- **What:** Dispatch domain events raised by aggregates once changes are persisted.
- **Why:**
  - Keeps side effects (notifications, integrations) decoupled from the command handler.
  - Follows DDD guidance: aggregates raise events; the application orchestrates their publication.
- **Suggested shape:**
  - Domain already provides:
    - `IDomainEventDispatcher`.
    - `AggregateRoot` with `DomainEvents`.
  - Infrastructure (or a behavior with access to the persistence context) collects DomainEvents from tracked aggregates and calls:
    - `IDomainEventDispatcher.DispatchAsync(events)`.
  - Alternatively, a dedicated behavior in Application can work against an abstraction such as `ICurrentUnitOfWorkDomainEvents` that exposes the pending events.

The key is to ensure events are dispatched **only after** a successful commit of the transaction.

---

### 3.5 DTOs and Contracts

- **What:** Clear request/response contracts for each use case.
- **Guidelines:**
  - Requests: immutable when possible, validated with FluentValidation.
  - Responses: use domain `Result`, `Result<T>`, or `PagedResult<T>`.
  - Keep mapping to external contracts (API DTOs, message payloads) outside the Application layer, or in dedicated mapping profiles.

This keeps Application focused on **business semantics**, not on transport or UI concerns.

---

### 3.6 Metrics and Observability

- **What:** Collect metrics per use case: duration, status, error types, counts.
- **Why:**
  - Supports SLOs, alerts, and performance analysis.
  - Complements logging and correlation IDs.
- **Suggested shape:**
  - Behavior that:
    - Starts a timer.
    - Calls `next()`.
    - Records success/failure, duration, and use case name into an `IMetrics` abstraction or OpenTelemetry `Activity`.

Position this behavior near LoggingBehavior so that logs and metrics stay aligned.

---

## 4. Adoption Roadmap (Priorities)

When evolving the Application layer, the following order balances effort and impact:

| Priority | Pattern / Practice                    | Effort | Impact |
|----------|---------------------------------------|--------|--------|
| High     | CQRS (`ICommand` / `IQuery`)         | Low    | High   |
| High     | Transaction behavior (commands)      | Low    | High   |
| High     | `ICurrentUserService` / `ITimeProviderService` | Low | High (tests + auditing) |
| Medium   | Authorization behavior               | Medium | High   |
| Medium   | CorrelationId in pipeline            | Low    | Medium |
| Medium   | Domain events dispatch                | Medium | High (DDD / event-driven) |
| Low      | Idempotency behavior                 | Medium | High in APIs / event-driven |
| Low      | Metrics behavior                     | Low    | Medium |

---

## 5. References

- Main repository README (Clean Architecture + DDD vision).
- `Dsr.Architecture.Application` README (current features).
- Domain: `IUnitOfWork`, `IDomainEventDispatcher`, `Result`, aggregates with `DomainEvents`.
