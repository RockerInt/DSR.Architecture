# Dsr.Architecture.Infrastructure.Persistence.EntityFramework

![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.Infrastructure.Persistence.EntityFramework?style=flat-square)
![License](https://img.shields.io/badge/license-MIT-blue.svg?style=flat-square)
![Target Framework](https://img.shields.io/badge/.NET-10.0-512bd4?style=flat-square&logo=dotnet)

`Dsr.Architecture.Infrastructure.Persistence.EntityFramework` provides the Entity Framework Core implementation of the persistence abstractions defined in the **Dsr.Architecture** ecosystem. It offers a production-ready data access layer that supports Domain-Driven Design (DDD), CQRS, and advanced performance optimizations through an intelligent auto-compiled query engine.

## Key Features

- **Full Persistence Support**: Concrete implementations for `IRepository`, `IReadRepository`, and `IWriteRepository`.
- **Intelligent Compiled Queries**: Automated system that analyzes specification complexity to decide when to use EF Core compiled queries for maximum performance.
- **Safe Incremental Rollout**: Feature-flag-based pipeline migration with shadow mode validation and canary deployment support. Zero behavioral change on deploy.
- **SpecificationEvaluator**: New unified evaluator with cardinality enforcement (`First`, `Single`, `FirstOrDefault`, `SingleOrDefault`), direct scalar aggregation, and simplified analytics dispatch.
- **CQRS Optimized**: Specialized `ReadEFRepository` that defaults to no-tracking for improved read performance.
- **Result-Pattern Integration**: Seamlessly handles database operations and returns `Result<T>` or `Result` to maintain clean, exception-free application logic.
- **Advanced Analytics Engine**: Perform complex data aggregations and grouping directly in the database using the `AnalyticsSpecification`. Supports `GroupBy`, `Sum`, `Count`, `Average`, `Max`, `Min`, and `Having` clauses, all translated to efficient SQL.
- **Extensible DI**: `AddEfPersistence<TContext>(...)` returns a builder with per-aggregate `AddRepository`, `AddReadRepository` and `AddWriteRepository` calls.
- **Database Agnostic**: Compatible with any database provider supported by EF Core (SQL Server, PostgreSQL, SQLite, Oracle, etc.).

## Components Provided

### Repositories

- **`EFRepository<TContext, TId, TAggregate>`**: A composite repository for full CRUD operations, delegating to specialized read and write implementations.
- **`ReadEFRepository<TContext, TId, TAggregate>`**: Optimized for read operations, utilizing the compiled query engine and `NoTracking` by default.
- **`WriteEFRepository<TContext, TId, TAggregate>`**: Specialized for data modifications (Add, Update, Remove) with built-in existence and null checks.

### Unit of Work

- **`UnitOfWork<TContext>`**: Standard Unit of Work for managing a single `DbContext` lifecycle and atomic save operations.
- **`MultiContextUnitOfWork`**: Enlists several `DbContext` instances that share one database connection (see Scenario 4). Cross-context atomicity is not guaranteed by this package.

### Performance Engine

**Auto-Compiled Queries (Current Pipeline):**

- **`AutoCompiledSpecificationExecutor`**: The core engine that analyzes specifications, generates structural fingerprints, and caches compiled execution plans.
- **`SpecificationComplexityAnalyzer`**: Evaluates query "shape" (includes, criteria, ordering) to ensure compiled queries are used only where they provide a measurable benefit.
- **`CompiledQueryCache`**: A thread-safe cache for storing compiled delegates, bypassing LINQ translation overhead on subsequent executions.

**New Pipeline (Feature Flag — `UseNewSpecificationEvaluator`):**

- **`SpecificationEvaluator`**: Unified evaluator with cardinality-aware terminal operations, reflection-based async aggregation helpers, and simplified analytics dispatch.
- **`ISpecificationEvaluator`**: Clean interface for the new pipeline, independent of the current `ICompiledSpecificationExecutor`.

### Observability & Safety

- **`BoundedCompiledQueryCache`**: IMemoryCache-backed bounded cache replaces the unbounded `ConcurrentDictionary`, preventing memory growth in long-running services.
- **`CardinalityTelemetry`**: Tracks which `SpecCardinality` values are actually used across the system before enforcement.
- **`LoggingSpecificationExecutor`**: Decorator wrapping any executor with structured logging for query execution.
- **`ShadowSpecificationExecutor`**: Runs both old and new pipelines concurrently, compares results in background, always returns old pipeline result. Zero user-facing risk.
- **`CanarySpecificationExecutor`**: Wraps the new `SpecificationEvaluator` to match the old `ICompiledSpecificationExecutor` interface. Used when `UseNewSpecificationEvaluator` is true.
- **`TranslationGuard`**: Validates that expressions can be translated to SQL before execution.
- **`PersistenceFeatureFlags`**: Six feature flags for controlled, incremental rollout.

## Usage & Scenarios

`AddEfPersistence<TContext>(options)` registers the context (scoped), its `IUnitOfWork<TContext>` and returns an `EfPersistenceBuilder<TContext>`. Each `AddRepository<TId, TAggregate>()` call registers the unified `IRepository`, `IReadRepository` and `IWriteRepository` for one aggregate; `AddReadRepository` and `AddWriteRepository` register one side only. An aggregate belongs to exactly one context; claiming it from a second context throws `InvalidOperationException` naming both contexts.

Read and unified repositories need the compiled-query infrastructure, so call `services.AddCompiledQueriesPersistence()` first.

> [!NOTE]
> **Singleton options.** `AddEfPersistence` registers `DbContextOptions<TContext>` as a singleton (the context itself stays scoped). The options action runs once and must not depend on scoped services.

### Scenario 1: Unified Persistence (Read & Write)

<!-- dsr:registration-snippet -->
```csharp
services.AddCompiledQueriesPersistence();
services.AddEfPersistence<AppDbContext>(options => options.UseSqlServer(connectionString))
    .AddRepository<Guid, Order>();
```

```csharp
// Usage in Service
public class OrderService(IRepository<Guid, Order> repository, IUnitOfWork<AppDbContext> uow)
{
    public async Task<Result> CreateOrder(Order order)
    {
        var result = await repository.AddAsync(order);
        if (result.IsSuccess) await uow.SaveChangesAsync();
        return result;
    }
}
```

### Scenario 2: Optimized Read-Only Access

<!-- dsr:registration-snippet -->
```csharp
services.AddCompiledQueriesPersistence();
services.AddEfPersistence<AppDbContext>(options => options.UseSqlServer(connectionString))
    .AddReadRepository<Guid, Order>();
```

```csharp
// Usage
public class OrderQueryService(IReadRepository<Guid, Order> readRepository)
{
    public async Task<Result<IEnumerable<Order>>> GetAllActive()
        => await readRepository.ListAsync(new ActiveOrdersSpec());
}
```

### Scenario 3: Write-Only Persistence

Focuses exclusively on data modification operations, ideal for the command side of a CQRS system.

<!-- dsr:registration-snippet -->
```csharp
services.AddCompiledQueriesPersistence();
services.AddEfPersistence<AppDbContext>(options => options.UseSqlServer(connectionString))
    .AddWriteRepository<Guid, Order>();
```

```csharp
// Usage
public class CreateOrderHandler(IWriteRepository<Guid, Order> repository, IUnitOfWork<AppDbContext> uow)
{
    public async Task<Result<Order>> Handle(Order order)
    {
        var result = await repository.AddAsync(order);
        if (result.IsSuccess) await uow.SaveChangesAsync();
        return result;
    }
}
```

### Scenario 4: Multi-Context Enlistment

Enlists several contexts in `MultiContextUnitOfWork`, which shares one transaction across them (for example a business context and a reporting or outbox context).

> [!WARNING]
> **Multi-Context Unit of Work Requirement**  
> This pattern **only works** when all involved `DbContext` instances use the **exact same ConnectionString**. The engine shares the underlying `DbTransaction` across contexts, which is only supported by EF Core when they share the same physical connection. Atomic commit across contexts is not documented as a guarantee yet.

<!-- dsr:registration-snippet -->
```csharp
services.AddCompiledQueriesPersistence();
services.AddEfPersistence<AppDbContext>(options => options.UseSqlServer(connectionString))
    .EnlistInMultiContextUnitOfWork()
    .AddRepository<Guid, Order>();
services.AddEfPersistence<ReportingDbContext>(options => options.UseSqlServer(connectionString))
    .EnlistInMultiContextUnitOfWork()
    .AddRepository<Guid, Report>();
```

```csharp
// Usage
public class TransactionalHandler(ITransactionalEFUnitOfWork unitOfWork)
{
    public async Task Handle()
    {
        await unitOfWork.ExecuteInTransactionAsync(async (ct) => {
            // Operations here share the same transaction
        });
    }
}
```

### Scenario 5: Advanced Analytics with Grouping and Aggregations

Execute complex analytical queries for reporting and business intelligence.

```csharp
// Usage
public class SalesReportService(IReadRepository<Guid, Order> repository)
{
    public async Task<Result<IEnumerable<dynamic>>> GetSalesByCustomer()
    {
        var spec = new AnalyticsSpecification<Guid, Order>()
            .Where(o => o.Status == OrderStatus.Completed)
            .GroupBy(o => o.CustomerId)
            .AddAggregation(AggregationType.Sum, o => o.Total, "TotalSales")
            .AddAggregation(AggregationType.Count, o => o.Id, "OrderCount");

        return await repository.ListDynamicAsync(spec);
    }
}
```

### Scenario 6: Analytics with Filtering and Post-Aggregation Filtering (`Having`)

This scenario demonstrates a more complex analytical query that calculates aggregated sales data for customers who have spent over a certain threshold.

```csharp
// Usage
public class HighValueCustomerReport(IReadRepository<Guid, Order> repository)
{
    public async Task<Result<IEnumerable<dynamic>>> GetHighValueCustomers()
    {
        var spec = new AnalyticsSpecification<Guid, Order>()
            .Where(o => o.OrderDate > new DateTime(2023, 1, 1))
            .GroupBy(o => o.CustomerId)
            .AddAggregation(AggregationType.Sum, o => o.Total, "TotalSpent")
            .AddAggregation(AggregationType.Count, o => o.Id, "TotalOrders")
            .Having(group => group.Sum(o => o.Total) > 1000); // Post-aggregation filter

        return await repository.ListDynamicAsync(spec);
    }
}
```

This example filters orders after a certain date, groups them by customer, calculates the total amount spent and the number of orders, and finally, only returns customers who have spent more than 1000.

## Functional Result Pattern

All repository operations return a `Result<T>` or `Result` object. This pattern ensures that:

1. **Exceptions are handled** within the infrastructure layer and converted to failure results.
2. **Business logic remains clean** and doesn't need to use try-catch for expected database issues.
3. **Explicit state handling**: Developers must check `IsSuccess` before accessing the `Value`.

## Performance Optimization

The library includes an **Auto-Compiled Query Engine** to bypass LINQ-to-SQL translation overhead:

1. **Fingerprinting**: Generates a structural key based on the query shape (criteria, includes, ordering) with constant canonicalization.
2. **Analysis**: Evaluates if the query complexity warrants compilation.
3. **Caching**: Stores the compiled delegate in a thread-safe cache (now backed by bounded `IMemoryCache` when `UseBoundedCache` flag is enabled).
4. **Execution**: Subsequent calls with the same specification "shape" execute the compiled version directly.

### Pipeline Migration Strategy

The persistence layer includes a **safe, incremental rollout system** for migrating from the current `AutoCompiledSpecificationExecutor` to the new `SpecificationEvaluator`. Every change is gated behind feature flags:

| Flag | Default | Effect |
|---|---|---|
| `ShadowModeEnabled` | `false` | Runs new pipeline in background, compares results, old pipeline returned to user |
| `UseNewSpecificationEvaluator` | `false` | Full switch to new pipeline in production |
| `EnforceSpecCardinality` | `false` | Enforces `First`/`Single` vs `FirstOrDefault` based on specification's `SpecCardinality` |
| `UseBoundedCache` | `false` | Switches from unbounded `ConcurrentDictionary` to `IMemoryCache` (10,000 entry limit) |

```json
{
  "FeatureFlags": {
    "Persistence": {
      "ShadowModeEnabled": "true",
      "UseNewSpecificationEvaluator": "false",
      "EnforceSpecCardinality": "false",
      "UseBoundedCache": "true"
    }
  }
}
```

Environment variable overrides: `PERSISTENCE_FF__SHADOWMODEENABLED=true`

Rollout sequence:

1. **Deploy with flags at defaults** — zero behavioral change
2. **Enable `ShadowModeEnabled`** in staging — validate new pipeline against old results
3. **Enable `UseNewSpecificationEvaluator`** on canary instance — deploy to single prod instance
4. **Expand to all instances** after monitoring confirms no regressions

> [!NOTE]
> **Analytics and Compiled Queries**
> While the auto-compiled query engine supports analytics queries, it is designed to optimize for simple to medium complexity specifications. An `AnalyticsSpecification` with a `GroupBy` and a single aggregation is typically eligible for compilation. However, adding more aggregations or a `Having` clause increases the complexity score, and the engine may opt for direct execution to avoid the overhead of compiling highly complex queries. This ensures that you get the best performance for a wide range of query types.

## Installation

```bash
dotnet add package Dsr.Architecture.Infrastructure.Persistence.EntityFramework
```

## Dependencies

- **[Dsr.Architecture.Persistence.Abstractions](https://github.com/RockerInt/DSR.Architecture/tree/main/src/Dsr.Architecture.Persistence.Abstractions)**: Core interfaces and contracts for the persistence layer.
- **[Dsr.Architecture.Domain.Specifications](https://github.com/RockerInt/DSR.Architecture/tree/main/src/Dsr.Architecture.Domain.Specifications)**: Provides the specification pattern support for complex queries.
- **[Dsr.Architecture.Domain](https://github.com/RockerInt/DSR.Architecture/tree/main/src/Dsr.Architecture.Domain)**: Core domain types including `IAggregateRoot<TId>`, `Result<T>`, and `Result`.
- **[Dsr.Architecture.TryCatch](https://github.com/RockerInt/DSR.Architecture/tree/main/src/Dsr.Architecture.TryCatch)**: Functional extensions for error handling and safe execution.
- **Microsoft.EntityFrameworkCore.Relational**: Essential for relational (SQL) database support, including providers for SQL Server, PostgreSQL, MySQL, SQLite, Oracle, and others.

## Contributing

Contributions are welcome! Please submit issues or pull requests via [GitHub](https://github.com/RockerInt/DSR.Architecture).

## License

This project is licensed under the MIT License. See the [LICENSE](https://github.com/RockerInt/DSR.Architecture/blob/main/LICENSE) for details.

## Authors

- **Jonathan Jimenez** - *Initial work* - [RockerInt](https://github.com/RockerInt)

## Tags

infrastructure, persistence, entity-framework, repository, unit-of-work, cqrs, ddd, compiled-queries, performance, dsr-architecture, dotnet10
