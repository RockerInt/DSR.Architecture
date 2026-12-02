# Dsr.Architecture.Infrastructure.Persistence.Mongo

![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.Infrastructure.Persistence.Mongo?style=flat-square)
![License](https://img.shields.io/badge/license-MIT-blue.svg?style=flat-square)
![Target Framework](https://img.shields.io/badge/.NET-10.0-512bd4?style=flat-square&logo=dotnet)

`Dsr.Architecture.Infrastructure.Persistence.Mongo` is the MongoDB-based implementation of the persistence layer for the **Dsr.Architecture** ecosystem. It provides high-performance, scalable, and modular data access patterns that integrate seamlessly with the Domain and Application layers.

## Key Features

- **Unified Repository Pattern**: Implementation of `IRepository<TId, TAggregate>`, `IReadRepository<TId, TAggregate>`, and `IWriteRepository<TId, TAggregate>` for MongoDB.
- **DDD Alignment**: Native support for `AggregateRoot<TId>` and `IAggregateRoot<TId>` with full audit field support (`CreateDate`, `ModifyDate`).
- **Specification Pattern Support**: Native support for `ISpecification` and `IAnalyticsSpecification` translating criteria, ordering, and paging into optimized MongoDB queries.
- **Advanced Analytics**: Support for complex aggregation pipelines (Group By, Sum, Count, Avg, Max, Min) through the Specification pattern.
- **Unit of Work & Transactions**: Coordinated multi-document operations with MongoDB session and transaction management.
- **Result-Oriented API**: Consistent use of the `Result<T>` pattern for explicit error handling and signal-based flow control.
- **Fluent Dependency Injection**: Easy-to-use extension methods for service registration and configuration.
- **Bson Mapping Support**: Automatic camelCase convention and ObjectId-to-String serialization out of the box.

## Architecture

The library follows the repository pattern with specification support and aligns with the DSR.Architecture core principles:

```
IRepository<TId, TAggregate> (Combined)
    ├── MongoReadRepository (Read operations)
    └── MongoWriteRepository (Write operations)
```

## Usage

### 1. Configuration

Register the MongoDB context and its repositories. `AddMongoPersistence` returns a builder; each `AddRepository` call registers the unified `IRepository`, `IReadRepository` and `IWriteRepository` for one aggregate (`AddReadRepository` and `AddWriteRepository` register one side only). An aggregate belongs to exactly one context; claiming it from a second context throws `InvalidOperationException` naming both contexts.

<!-- dsr:registration-snippet -->
```csharp
services.AddMongoPersistence<AppDbContext>(options =>
{
    options.ConnectionString = connectionString;
    options.Database = "SalesDb";
}).AddRepository<ObjectId, Order>();
```

A missing `ConnectionString` or `Database` fails when the host starts.

### 2. Define Entities

Entities should inherit from `MongoEntity` (if using `ObjectId`) or any class that implements `IAggregateRoot<TId>` and inherits from `AggregateRoot<TId>`:

```csharp
[BsonCollection("orders")]
public class Order : MongoEntity
{
    public Order(ObjectId id) : base(id) { }
    
    // Parameterless constructor for MongoDB mapping
    protected Order() { }

    public string OrderNumber { get; set; } = string.Empty;
    public decimal TotalAmount { get; set; }
}
```

### 3. Custom DbContext

Inherit from `MongoDbContext` to define your database context:

```csharp
public class AppDbContext : MongoDbContext
{
    public AppDbContext(IOptions<MongoDbContextOptions> options)
        : base(o =>
        {
            o.ConnectionString = options.Value.ConnectionString;
            o.Database = options.Value.Database;
        })
    {
    }
}
```

## Usage Examples

### Using the Repository

Inject `IRepository<TId, TAggregate>` into your application services:

```csharp
public class CreateOrderService
{
    private readonly IRepository<ObjectId, Order> _repository;
    private readonly IUnitOfWork<AppDbContext> _uow;

    public CreateOrderService(IRepository<ObjectId, Order> repository, IUnitOfWork<AppDbContext> uow)
    {
        _repository = repository;
        _uow = uow;
    }

    public async Task<Result<Order>> ExecuteAsync(Order order)
    {
        await _uow.ExecuteInTransactionAsync(async (ct) => 
        {
            await _repository.AddAsync(order, ct);
        });
        
        return Result<Order>.Success(order);
    }
}
```

### Querying with Specifications

Define reusable query logic in the Domain layer:

```csharp
public class ActiveOrdersSpecification : Specification<ObjectId, Order>
{
    public ActiveOrdersSpecification(ObjectId customerId)
    {
        Criteria = x => x.CustomerId == customerId && x.Status == OrderStatus.Active;
        OrderBy(x => x.CreatedAt);
        PagingPerPages(1, 10);
    }
}

// In your service:
var spec = new ActiveOrdersSpecification(customerId);
var activeOrders = await _repository.ListAsync(spec);
```

### Analytical Queries

Perform complex aggregations:

```csharp
public class SalesSummarySpecification : AnalyticsSpecification<ObjectId, Order>
{
    public SalesSummarySpecification()
    {
        GroupBy(x => x.Category);
        AddAggregation(AggregationType.Sum, x => x.TotalAmount, "TotalSales");
    }
}

// Returns dynamic result containing grouped data and aggregations
var summary = await _repository.ListDynamicAsync(new SalesSummarySpecification());
```

## Implementation Details

- **Mapping**: Use `[BsonCollection("name")]` attribute to specify custom collection names.
- **Serializers**: Uses `ObjectIdSerializer(BsonType.String)` for `ObjectId` properties.
- **LINQ**: Fully optimized for LINQ3 provider available in MongoDB .NET Driver 3.x.

## Dependencies

- `MongoDB.Driver` (3.x)
- **[Dsr.Architecture.Persistence.Abstractions](https://github.com/RockerInt/DSR.Architecture/tree/main/src/Dsr.Architecture.Persistence.Abstractions)**: Core interfaces and contracts for the persistence layer.
- **[Dsr.Architecture.Domain.Specifications](https://github.com/RockerInt/DSR.Architecture/tree/main/src/Dsr.Architecture.Domain.Specifications)**: Provides the specification pattern support for complex queries.
- **[Dsr.Architecture.Domain](https://github.com/RockerInt/DSR.Architecture/tree/main/src/Dsr.Architecture.Domain)**: Core domain types including `IAggregateRoot<TId>`, `Result<T>`, and `Result`.
- **[Dsr.Architecture.TryCatch](https://github.com/RockerInt/DSR.Architecture/tree/main/src/Dsr.Architecture.TryCatch)**: Functional extensions for error handling and safe execution.

## Contributing

Please submit issues or pull requests through the official repository on [GitHub](https://github.com/RockerInt/DSR.Architecture).

## License

This project is licensed under the MIT License. See the [LICENSE](https://github.com/RockerInt/DSR.Architecture/blob/main/LICENSE) file for more details.
