# 05 — Execution Model

End-to-end flow analysis for commands and queries through the Dsr.Architecture pipeline.

---

## Pipeline Architecture

The application layer uses MediatR as the pipeline orchestrator. All use cases flow through a configurable behavior chain before reaching the handler.

### Behavior Registration Order

Behaviors are registered in this order (outermost → innermost):

```
1. ValidationBehavior        — validates request via FluentValidation
2. AuthorizationBehavior     — checks IUseCaseAuthorizer<TRequest>
3. LoggingBehavior           — structured logging with timing
4. MetricsBehavior           — IUseCaseMetrics recording
5. ExceptionHandlingBehavior — IErrorPolicy-based error transformation
6. IdempotencyBehavior       — IIdempotencyStore dedup (commands only)
7. TransactionBehavior       — IUnitOfWork.SaveChangesAsync (commands only)
```

All behaviors except `ExceptionHandlingBehavior` can be disabled via `ApplicationPipelineOptions`.

---

## Command Flow

```mermaid
sequenceDiagram
    participant C as Consumer
    participant M as MediatR
    participant V as ValidationBehavior
    participant A as AuthorizationBehavior
    participant L as LoggingBehavior
    participant MT as MetricsBehavior
    participant E as ExceptionHandlingBehavior
    participant I as IdempotencyBehavior
    participant T as TransactionBehavior
    participant H as CommandHandler
    participant R as Repository
    participant U as UnitOfWork
    participant DB as Database

    C->>M: Send(ICommand<TResponse>)
    M->>V: Handle()

    alt Validation fails
        V-->>C: Result.Invalid(errors)
    end

    V->>A: next()

    alt Authorization fails
        A-->>C: Result.Forbidden() / Unauthorized()
    end

    A->>L: next()
    Note over L: Start Stopwatch
    L->>MT: next()
    MT->>E: next()

    E->>I: next() [within try-catch]

    alt Idempotent + key exists
        I-->>E: Return stored result
    else
        I->>T: next()
        T->>H: next()
        H->>R: AddAsync/UpdateAsync/RemoveAsync
        R->>DB: Execute
        DB-->>R: Result
        R-->>H: Result<T>
        H-->>T: Result<T>
        T->>U: SaveChangesAsync()
        U->>DB: Commit
        alt Commit fails
            T-->>E: Result.CriticalError()
        end
        T-->>I: Result<T>
        Note over I: Store result for idempotency key
    end

    I-->>E: Result<T>

    alt Exception caught
        E->>E: IErrorPolicy.HandleException()
        E-->>MT: ErrorPolicyDecision.Result
    end

    MT->>MT: RecordExecution(name, status, elapsed)
    MT-->>L: Result<T>
    Note over L: Log elapsed, status
    L-->>A: Result<T>
    A-->>V: Result<T>
    V-->>M: Result<T>
    M-->>C: Result<T>
```

### Key Command Flow Details

1. **Validation** runs FluentValidation validators discovered via DI. Multiple validators per request type are supported. All failures are collected, not short-circuited.

2. **Authorization** iterates through all `IUseCaseAuthorizer<TRequest>` implementations. First failure stops the chain.

3. **Exception handling** wraps everything from idempotency inward. The `IErrorPolicy` transforms exceptions into `Result` types with HTTP status code suggestions, retry logic, and log level decisions.

4. **Transaction** calls `IUnitOfWork.SaveChangesAsync()` **only for commands** (constrained via `where TRequest : ICommand<TResponse>`). This is the key CQRS enforcement mechanism.

5. **Idempotency** checks `IIdempotencyStore` before executing. Stores results after execution. Only applies to commands implementing `IIdempotentCommand`.

---

## Query Flow

```mermaid
sequenceDiagram
    participant C as Consumer
    participant M as MediatR
    participant V as ValidationBehavior
    participant A as AuthorizationBehavior
    participant L as LoggingBehavior
    participant E as ExceptionHandlingBehavior
    participant H as QueryHandler
    participant R as ReadRepository
    participant SE as SpecificationExecutor
    participant DB as Database

    C->>M: Send(IQuery<TResponse>)
    M->>V: Handle()
    V->>A: next()
    A->>L: next()
    L->>E: next()
    E->>H: next()

    H->>R: ListAsync(specification)
    R->>SE: ExecuteListAsync(spec)

    alt EF Core Path
        SE->>SE: Analyze complexity
        alt Compiled query recommended
            SE->>SE: Cache lookup (shape key)
            alt Cache miss
                SE->>SE: EF.CompileAsyncQuery()
                SE->>SE: Store in cache
            end
            SE->>DB: Execute compiled delegate
        else Dynamic query
            SE->>DB: BuildQuery(spec).ToListAsync()
        end
    end

    alt MongoDB Path
        SE->>SE: BuildFilter(spec.Criteria)
        SE->>SE: ApplySorting + Paging
        SE->>DB: FindAsync(filter, options)
    end

    alt Dapper Path
        SE->>SE: Expression → SQL WHERE
        SE->>SE: Build SELECT + FROM + WHERE + ORDER BY + LIMIT
        SE->>DB: QueryAsync(sql, parameters)
    end

    DB-->>SE: Results
    SE-->>R: Result<ICollection<T>>
    R-->>H: Result<ICollection<T>>
    H-->>E: Result<TResponse>
    E-->>L: Result<TResponse>
    L-->>A: Result<TResponse>
    A-->>V: Result<TResponse>
    V-->>M: Result<TResponse>
    M-->>C: Result<TResponse>
```

### Key Query Flow Differences from Commands

- **No TransactionBehavior** — queries skip UoW commitment entirely
- **No IdempotencyBehavior** — queries are inherently idempotent
- **Specification execution** varies dramatically by provider

---

## EF Core Specification Execution Pipeline

The EF Core provider has the most sophisticated execution path:

```mermaid
graph TD
    START["Repository.ExecuteListAsync(spec)"] --> ROUTE{"Feature Flags"}

    ROUTE -->|"ShadowModeEnabled"| SHADOW["ShadowSpecificationExecutor"]
    ROUTE -->|"UseNewSpecificationEvaluator"| CANARY["CanarySpecificationExecutor"]
    ROUTE -->|"Default"| LOG["LoggingSpecificationExecutor"]

    SHADOW --> PRIMARY["AutoCompiledSpecificationExecutor<br/>(primary result)"]
    SHADOW -->|"If sampled"| CANDIDATE["New SpecificationEvaluator<br/>(shadow, async)"]
    SHADOW --> COMPARE["Compare results"]

    CANARY --> NEW["New SpecificationEvaluator"]

    LOG --> PRIMARY

    PRIMARY --> ANALYZE["SpecificationComplexityAnalyzer"]
    ANALYZE -->|"Score ≤ 6"| COMPILED["CompiledQueryCache"]
    ANALYZE -->|"Score > 6"| DYNAMIC["Dynamic LINQ"]

    COMPILED --> FINGERPRINT["ExpressionFingerprintVisitor"]
    FINGERPRINT --> CACHEKEY["Shape-based cache key"]
    CACHEKEY -->|"Hit"| EXEC_COMPILED["Execute cached delegate"]
    CACHEKEY -->|"Miss"| BUILD["EF.CompileAsyncQuery()"]
    BUILD --> EXEC_COMPILED

    NEW --> EVAL["SpecificationEvaluator.Apply()"]
    EVAL --> CB{"Circuit Breaker?"}
    CB -->|"Closed/HalfOpen"| EXEC_NEW["Execute query"]
    CB -->|"Open"| FAIL["CircuitOpenException"]

    classDef shadow fill:#ff9f43,color:white
    classDef compiled fill:#4a9eff,color:white
    classDef new fill:#26de81,color:white

    class SHADOW,CANDIDATE,COMPARE shadow
    class PRIMARY,COMPILED,FINGERPRINT,CACHEKEY compiled
    class CANARY,NEW,EVAL new
```

### Complexity Scoring

| Feature | Score |
|---------|-------|
| Criteria | +1 |
| Each Include | +3 |
| Ordering | +2 |
| Skip | +1 |
| Take | +1 |
| SplitQuery | +3 |
| GroupBy | +4 |
| Each Aggregation | +2 |
| Having | +3 |
| Projection | +2 |

**Decision:** Score ≤ 6 → compiled query, Score > 6 → dynamic LINQ.

---

## Error Policy Flow

```mermaid
graph TD
    EX["Exception caught"] --> TYPE{"Exception type?"}

    TYPE -->|"DomainException"| DOMAIN["HandleDomainException()"]
    TYPE -->|"TimeoutException<br/>TaskCanceledException"| TRANSIENT["Transient handling"]
    TYPE -->|"Other"| GENERAL["HandleException()"]

    DOMAIN --> ETYPE{"ErrorType?"}
    ETYPE -->|Validation| R400["Result.Invalid() → 400"]
    ETYPE -->|BusinessRule| R422["Result.Error() → 422"]
    ETYPE -->|Conflict| R409["Result.Conflict() → 409"]
    ETYPE -->|NotFound| R404["Result.NotFound() → 404"]
    ETYPE -->|Unauthorized| R401["Result.Unauthorized() → 401"]
    ETYPE -->|Technical| R500["Result.Error() → 500"]

    TRANSIENT --> R503["Result.Unavailable() → 503<br/>ShouldRetry=true, RetryAfter=5s"]

    GENERAL --> R500_2["Result.Error() → 500"]
```

---

## Pipeline Extensibility

### Adding a Custom Behavior

Consumers can add behaviors by:
1. Implementing `IPipelineBehavior<TRequest, TResponse>` from MediatR
2. Registering via DI before or after framework behaviors

### Replacing Error Policy

```csharp
// Register before AddApplicationServices()
services.AddSingleton<IErrorPolicy, MyCustomErrorPolicy>();
// Framework uses TryAdd, so pre-existing registration wins
```

### Selective Pipeline Configuration

```csharp
services.AddApplicationServices(options =>
{
    options.UseValidation = true;
    options.UseAuthorization = true;
    options.UseLogging = true;
    options.UseMetrics = false;      // disable metrics
    options.UseIdempotency = false;  // disable idempotency
    options.UseTransaction = true;
    // ExceptionHandling is always enabled
});
```

### Evaluation

**Strengths:**
- Pipeline is fully configurable — each behavior is opt-in
- `IErrorPolicy` replacement via `TryAdd` pattern is clean
- MediatR's open generic behavior registration makes adding behaviors trivial
- Transaction behavior is type-constrained to commands only

**Weaknesses:**
- Behavior ordering is fixed at registration time — consumers cannot reorder
- No behavior-level configuration (e.g., per-use-case validation skip)
- `ExceptionHandlingBehavior` cannot be disabled — this is intentional but limits consumers who want custom exception strategies outside the pipeline
