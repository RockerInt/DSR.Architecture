# Dsr.Architecture.Infrastructure.Persistence.Mongo — Plan v14 (10/10 Target)

## 1. Executive Summary

This plan defines the final, production-grade architecture for the MongoDB persistence layer aligned with:
- Clean Architecture
- DDD
- Specification Pattern (Composable MongoQuery)
- CQRS readiness
- DevSecOps best practices

### Objectives
- Eliminate all correctness risks
- Achieve feature parity (or superiority) vs EF Core implementation
- Provide a composable, type-safe, and scalable query system
- Integrate Outbox Pattern for eventual consistency
- Add concurrency control (optimistic locking)
- Deliver production-ready resilience and observability

---

## 2. Core Architectural Principles

1. **No silent failures** → All unsupported features throw explicit exceptions
2. **Single source of truth** → One pipeline builder
3. **Composable queries** → MongoQuery replaces ad-hoc specification translation
4. **Session-aware writes** → Full UnitOfWork transaction integrity
5. **Explicit configuration** → No global mutations at runtime
6. **Production-first** → Resilience, logging, security included

---

## 3. Target Architecture

```
Mongo/
├── Core/
│   ├── MongoDbContext.cs
│   ├── MongoDbContextOptions.cs
│   └── MongoSerializationConfig.cs
│
├── Abstractions/
│   ├── IMongoEntity.cs
│   ├── IMongoEntity<TId>.cs
│   ├── BsonCollectionAttribute.cs
│   └── MongoIndexAttribute.cs
│
├── Query/
│   ├── MongoQuery.cs
│   ├── MongoQueryBuilder.cs
│   ├── MongoQueryExecutor.cs
│   └── Translators/
│       ├── FilterTranslator.cs
│       ├── SortTranslator.cs
│       ├── ProjectionTranslator.cs
│       ├── GroupByTranslator.cs
│       ├── HavingTranslator.cs
│       └── PipelineBuilder.cs
│
├── Repositories/
│   ├── MongoReadRepository.cs
│   ├── MongoWriteRepository.cs
│   └── MongoRepository.cs
│
├── UnitOfWork/
│   └── UnitOfWork.cs
│
├── Outbox/
│   ├── OutboxMessage.cs
│   ├── OutboxPublisher.cs
│   └── OutboxProcessor.cs
│
├── Concurrency/
│   └── ConcurrencyHandler.cs
│
├── Resilience/
│   └── MongoRetryPolicy.cs
│
├── Indexes/
│   └── IndexInitializer.cs
│
└── DependencyInjection.cs
```

---

## 4. MongoQuery (Composable Query Model)

```csharp
public class MongoQuery<T>
{
    public Expression<Func<T, bool>>? Filter { get; init; }
    public List<(LambdaExpression Expr, bool Desc)> Sorts { get; } = new();
    public LambdaExpression? Projection { get; init; }
    public LambdaExpression? GroupBy { get; init; }
    public LambdaExpression? Having { get; init; }
    public int? Skip { get; init; }
    public int? Take { get; init; }
}
```

### Builder

```csharp
var query = MongoQueryBuilder<Order>
    .Create()
    .Where(x => x.Status == "Active")
    .OrderBy(x => x.CreatedAt)
    .ThenByDescending(x => x.Total)
    .Take(10)
    .Build();
```

---

## 5. Query Execution Pipeline

Pipeline order:

```
$match → $group → $match (having) → $project → $sort → $skip → $limit
```

### Key Rules
- No implicit sorting
- Having requires GroupBy
- Projection supports anonymous types
- Composite keys supported

---

## 6. Correct Aggregation Example

```csharp
$group:
{
  _id: "$Category",
  totalSales: { $sum: "$Amount" }
}
```

---

## 7. UnitOfWork + Transactions

```csharp
await session.StartTransactionAsync();

await collection.InsertOneAsync(session, entity);
await collection.UpdateOneAsync(session, filter, update);

await session.CommitTransactionAsync();
```

---

## 8. Outbox Pattern (Integrated)

### OutboxMessage

```csharp
public class OutboxMessage
{
    public ObjectId Id { get; set; }
    public string Type { get; set; }
    public string Payload { get; set; }
    public DateTime OccurredOn { get; set; }
    public DateTime? ProcessedOn { get; set; }
}
```

### Flow

1. Aggregate raises domain events
2. Events stored in Outbox within same transaction
3. Background processor publishes events
4. Mark as processed

---

## 9. Concurrency Control

### Optimistic Locking

```csharp
public class MongoEntity<TId>
{
    public TId Id { get; set; }
    public long Version { get; set; }
}
```

### Update

```csharp
var filter = Builders<T>.Filter.And(
    Builders<T>.Filter.Eq(x => x.Id, entity.Id),
    Builders<T>.Filter.Eq(x => x.Version, entity.Version)
);

var update = Builders<T>.Update
    .Set(x => x.Name, entity.Name)
    .Inc(x => x.Version, 1);
```

---

## 10. Resilience

- Polly retry policy
- Exponential backoff
- Circuit breaker (optional)

---

## 11. Index Strategy

```csharp
[MongoIndex("Category", "Status")]
public class Order {}
```

Auto-created at startup.

---

## 12. DevSecOps

- Connection string via environment variables
- Structured logging (no PII)
- Timeout configuration
- Health checks

---

## 13. Testing Strategy

### Unit Tests
- Translators
- Pipeline builder
- Expression parsing

### Integration Tests
- Mongo via Testcontainers
- Transactions
- Outbox flow

---

## 14. Phases

### Phase 1 (Critical Fixes)
- Aggregation bug
- Transactions
- Remove dead code

### Phase 2 (Architecture)
- MongoQuery
- Translators
- Repositories refactor

### Phase 3 (Advanced)
- Outbox
- Concurrency
- Indexing

### Phase 4 (Scaling)
- Streaming
- Caching
- Change streams

---

## 15. Final Score Target

| Category | Target |
|----------|--------|
| Architecture | 10 |
| Performance | 10 |
| Reliability | 10 |
| DevEx | 10 |
| Testability | 10 |
| DevSecOps | 10 |

---

## 16. Conclusion

This plan delivers a **production-ready Mongo persistence layer** with:

- Correct aggregation pipeline
- Strong consistency guarantees
- Event-driven architecture (Outbox)
- High scalability
- Clean and extensible design

**Result: 10/10 Architecture**
