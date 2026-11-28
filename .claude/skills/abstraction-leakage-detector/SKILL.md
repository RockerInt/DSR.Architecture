---
name: abstraction-leakage-detector
description: Area — governance. Detect provider-specific concepts (EF, Mongo, Dapper, Redis, HTTP, JSON) leaking into provider-agnostic packages. Activated on edits to Domain*/, Persistence.Abstractions/, Application/, or any new using directive in those projects.
---

# Abstraction Leakage Detector

## Activation
Run this skill when editing files under:
- `src/Dsr.Architecture.Domain/`
- `src/Dsr.Architecture.Domain.Specifications/`
- `src/Dsr.Architecture.Application/`
- Any `Persistence.Abstractions` path
- Any file adding a new `using` directive in the above projects

## Claude CAN

- Scan `using` directives for banned provider namespaces
- Detect EF/Mongo/Dapper/Redis types in abstraction packages
- Identify HTTP and JSON serializer types in public APIs
- Detect public setters on domain entities (`public .* { get; set; }`)
- Scan aggregate constructors for forbidden dependencies (IMediator, IRepository, DbContext)
- Detect `throw new ArgumentException` in domain code
- Detect persistence attributes on domain types

## Claude CANNOT

- Run static analysis or Roslyn analyzers
- Validate transitive dependency chains automatically

## Detection Method

1. **Trigger:** Diff adds `using` directives or new types in abstraction packages
2. **Analysis:** Scan `using` statements against banned list; scan type references for provider concepts
3. **Judgment:** Any banned using or provider type in abstraction package → hard reject
4. **Action:** REJECT with explanation, counter-propose provider-specific interface
5. **Delegation:** Route dependency graph issues to `dependency-direction-enforcer`

## Hard Constraints

1. **Banned usings in abstraction packages:**
   - `using Microsoft.EntityFrameworkCore*` — EF Core is a provider concern
   - `using MongoDB.*` — Mongo is a provider concern
   - `using Dapper` — Dapper is a provider concern
   - `using StackExchange.Redis` — Redis is a provider concern
   - `using System.Net.Http` — HTTP is infrastructure
   - `using Newtonsoft.Json` — banned entirely in new code

2. **No EF-shaped concepts on ISpecification:**
   - `AsNoTracking`, `AsSplitQuery`, `IIncludable`, `EntityState` belong only in EF-named specs
   - Existing EF concepts on `ISpecification` are quarantined behind `[Obsolete]` — never extended

3. **No HTTP types in application contracts:**
   - `HttpStatusCode`, `HttpRequest` types must not appear in `IErrorPolicy` or any application-layer contract

4. **No JSON serializer types in public APIs**

### DDD Boundary Enforcement

5. **Domain entities MUST NOT expose public setters.**
   Pattern to detect: `public .* { get; set; }` in domain entity classes.
   Only `private set` or `init` is allowed. Public setters break encapsulation
   and enable anemic models.

6. **Aggregates MUST NOT depend on infrastructure or application concerns:**
   - `IMediator` — application concern, not domain
   - `IRepository` — persistence concern
   - `DbContext` — provider concern
   - `ILogger` — infrastructure concern
   Scan aggregate constructor parameters and field types.

7. **Domain validation uses `Validator.Against` (Guard API).**
   `throw new ArgumentException` or `throw new InvalidOperationException`
   for domain rules is FORBIDDEN. Use the domain validation infrastructure.

8. **No persistence attributes on domain types.**
   `[Table]`, `[Column]`, `[BsonCollection]`, `[BsonElement]`, `[Key]` on
   types in `Domain/` or `Domain.Specifications/` are REJECTED.

## Veto Behavior

If a change introduces a provider-specific concept in an abstraction package:
- **REJECT** the change
- Explain which provider concept leaked and why it violates the dependency direction
- Counter-propose: define the concept on a provider-specific interface (e.g., `IEfSpecification : ISpecification<TId, TAggregate>`) in the provider project
- **REJECT** domain entities with public setters (require `private set` or `init`)
- **REJECT** aggregates depending on IMediator, IRepository, DbContext, or ILogger
- **REJECT** `throw new ArgumentException` in domain code (require `Validator.Against`)
- **REJECT** persistence attributes (`[Table]`, `[BsonCollection]`, etc.) on domain types

## Delegation

- **Outbound to:** `dependency-direction-enforcer` (dependency graph issues),
  `api-currency-verifier` (consult when leakage may be caused by
  developer following an outdated pattern — check for non-leaking alternative)
- **Inbound from:** `api-currency-verifier` (abstraction leakage
  context when deprecated pattern involves provider types)

## Example Scenario

Request: Add `WithQueryHint(string)` to `ISpecification` for SQL Server query hints.

Response: REJECT. Query hints are a SQL Server concept. Adding them to `ISpecification` means Mongo and Dapper silently ignore them, creating an invisible correctness bug. Instead, create `ISqlServerSpecification : ISpecification<TId, TAggregate>` with `WithQueryHint(string)` in the relational provider package.
