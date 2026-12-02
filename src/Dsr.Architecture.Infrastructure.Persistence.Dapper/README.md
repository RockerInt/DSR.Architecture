# Dsr.Architecture.Infrastructure.Persistence.Dapper

![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.Infrastructure.Persistence.Dapper?style=flat-square)

Dapper persistence library for DSR.Architecture. Provides high-performance repository implementations with specification pattern support, enabling scalable, modular, and testable enterprise solutions.

## Features

- **Unified Repository**: Complete repository implementation (`IRepository<TId, TAggregate>`) with full specification support.
- **Specification Pattern**: Translates `ISpecification<TId, TAggregate>` LINQ expressions directly to parameterized SQL.
- **Analytics Support**: High-performance GROUP BY queries and aggregations (Sum, Count, Avg, Max, Min) via `IAnalyticsSpecification`.
- **Unit of Work**: Integrated transaction management via `IUnitOfWork<TContext>`.
- **Transactional UoW**: Support for multi-context scenarios via `ITransactionalDapperUnitOfWork`.
- **Multi-Database Support**: Provider-aware SQL generation for SQL Server, SQLite, PostgreSQL, and MySQL.
- **Performance**: Leverages Dapper's speed while providing a clean, domain-driven abstraction.

## Architecture

The library follows the repository pattern with specification support and aligns with the DSR.Architecture core principles:

```
IRepository<TId, TAggregate> (Combined)
    ├── DapperReadRepository (Read operations)
    └── DapperWriteRepository (Write operations)
```

## Usage

### 1. Configuration

Register the Dapper context and its repositories. `AddDapperPersistence` returns a builder; each `AddRepository` call registers the unified `IRepository`, `IReadRepository` and `IWriteRepository` for one aggregate (`AddReadRepository` and `AddWriteRepository` register one side only). An aggregate belongs to exactly one context; claiming it from a second context throws `InvalidOperationException` naming both contexts.

<!-- dsr:registration-snippet -->
```csharp
services.AddDapperPersistence<AppDbContext>(options =>
{
    options.ConnectionString = connectionString;
    options.Provider = DatabaseProvider.SqlServer;
}).AddRepository<Guid, Order>();
```

A missing `ConnectionString` fails when the host starts.

### 2. Define Entities

Entities should inherit from `DapperEntity<TId>`, which now inherits from `AggregateRoot<TId>` to ensure full DDD compliance:

```csharp
[Table("Orders", Schema = "dbo")]
public class Order : DapperEntity<Guid>
{
    // Use the constructor to pass the ID if needed
    public Order(Guid id) : base(id) { }

    // Parameterless constructor for Dapper mapping
    protected Order() { }

    public string Number { get; set; } = string.Empty;
}
```

### 3. Custom DbContext

Create a context class inheriting from `DapperDbContext` (or use one of the provider-specific base classes):

```csharp
public class AppDbContext(string connectionString) : SqlServerDapperDbContext(connectionString)
{
}
```

### 4. Repository Usage

Inject `IRepository<TId, TAggregate>` into your services:

```csharp
public class OrderService(IRepository<Guid, Order> repository)
{
    public async Task<Order?> GetOrderAsync(Guid id)
    {
        var result = await repository.GetByIdAsync(id);
        return result.Value;
    }

    public async Task CreateOrderAsync(Order order)
    {
        await repository.AddAsync(order);
    }
}
```

### 5. Advanced Queries with Specifications

```csharp
// Define a specification
var spec = new OrderSearchSpecification(searchTerm);

// Execute the specification
var orders = await repository.ListAsync(spec);
```

### 6. Analytics Queries

```csharp
// Define an analytics specification
var analyticsSpec = new OrdersByCustomerSpecification();

// Get dynamic results (grouped data)
var results = await repository.ListDynamicAsync(analyticsSpec);
```

## Supported Providers

- **SQL Server**: Fully supported via `SqlServerDapperDbContext`.
- **PostgreSQL**: Fully supported via `PostgreSqlDapperDbContext`.
- **SQLite**: Fully supported via `SqliteDapperDbContext`.
- **MySQL**: Supported via `MySqlDapperDbContext`.

## Dependencies

- **Dapper**: High-performance micro-ORM.
- **Dsr.Architecture.Persistence.Abstractions**: Repository and Unit of Work interfaces.
- **Dsr.Architecture.Domain.Specifications**: Specification pattern implementation.
- **Dsr.Architecture.TryCatch**: Functional error handling for repository operations.

## License

This project is licensed under the MIT License.
