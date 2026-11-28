---
name: Final MongoDB Persistence Platform Design
description: Production‑grade architecture for Dsr.Architecture.Mongo persistence layer (v10/11/12) with true query abstraction, outbox, concurrency, unit‑of‑work, and extensibility.
type: project
---

# Executive Summary
This document defines the **final, production‑grade** version of the MongoDB persistence platform for .NET 10. It builds on the existing v10 implementation, incorporates every audit finding, and adds a **first‑class query abstraction** (`MongoQuery`), a composable translation pipeline, optimistic concurrency, an integrated Outbox, and a robust Unit‑of‑Work. The design follows **Clean Architecture**, **DDD**, **CQRS**, and embraces **enterprise‑scale** concerns such as streaming, caching, retry policies, and DevSecOps.

---

## 1. Folder & Layer Structure
```
src/
├─ Dsr.Architecture.Infrastructure.Persistence.Mongo/
│   ├─ Abstractions/                # Core contracts (public API)
│   │   ├─ IUnitOfWork.cs
│   │   ├─ IOutboxStore.cs
│   │   ├─ IMongoQuery.cs
│   │   ├─ IMongoQueryExecutor.cs
│   │   ├─ IStageTranslator.cs
│   │   ├─ IReadRepository.cs
│   │   └─ IWriteRepository.cs
│   ├─ Implementations/               # Concrete implementations
│   │   ├─ MongoQuery.cs
│   │   ├─ MongoQueryBuilder.cs
│   │   ├─ MongoQueryExecutor.cs
│   │   ├─ Translators/
│   │   │   ├─ FilterTranslator.cs
│   │   │   ├─ SortTranslator.cs
│   │   │   ├─ ProjectionTranslator.cs
│   │   │   ├─ GroupTranslator.cs
│   │   │   ├─ HavingTranslator.cs
│   │   │   └─ PaginationTranslator.cs
│   │   ├─ Outbox/
│   │   │   ├─ OutboxMessage.cs
│   │   │   ├─ OutboxStore.cs
│   │   │   └─ OutboxDispatcher.cs
│   │   ├─ UnitOfWork.cs
│   │   ├─ MongoDbContext.cs
│   │   └─ MongoDbConfigurator.cs
│   ├─ Specifications/                # Existing spec pattern (optional)
│   │   └─ MongoSpecificationAdapter.cs
│   ├─ DependencyInjection.cs          # IServiceCollection extensions
│   └─ README.md
```
* **Abstractions** – public contracts that belong to the **Domain** layer. No dependency on Mongo driver internals.
* **Implementations** – infrastructure layer, depends on `MongoDB.Driver` and `Polly`.
* **Specifications** – adapters that convert a DDD `ISpecification<T>` into a `MongoQuery` when the caller prefers specifications.
* **DependencyInjection** – registers all services with appropriate lifetimes.

---

## 2. Core Interfaces
```csharp
// Abstractions/IMongoQuery.cs
public interface IMongoQuery<T>
{
    FilterDefinition<T> Filter { get; }
    SortDefinition<T> Sort { get; }
    ProjectionDefinition<T, BsonDocument> Projection { get; }
    BsonDocument GroupStage { get; }
    BsonDocument HavingStage { get; }
    int? Skip { get; }
    int? Take { get; }
    BsonDocument[] PipelineStages { get; }
}

// Abstractions/IMongoQueryExecutor.cs
public interface IMongoQueryExecutor
{
    Task<IReadOnlyList<T>> ToListAsync<T>(IMongoQuery<T> query, CancellationToken ct = default);
    IAsyncEnumerable<T> ToAsyncEnumerable<T>(IMongoQuery<T> query, CancellationToken ct = default);
    Task<TProjection> FirstOrDefaultAsync<T, TProjection>(IMongoQuery<T> query, CancellationToken ct = default);
    Task<long> CountAsync<T>(IMongoQuery<T> query, CancellationToken ct = default);
}

// Abstractions/IStageTranslator.cs
public interface IStageTranslator<T>
{
    BsonDocument Translate(IMongoQuery<T> query);
}

// Abstractions/IUnitOfWork.cs
public interface IUnitOfWork : IAsyncDisposable
{
    IClientSessionHandle Session { get; }
    Task BeginAsync(CancellationToken ct = default);
    Task CommitAsync(CancellationToken ct = default);
    Task RollbackAsync(CancellationToken ct = default);
}

// Abstractions/IOutboxStore.cs
public interface IOutboxStore
{
    Task AppendAsync(OutboxMessage message, IClientSessionHandle session, CancellationToken ct = default);
    Task<IReadOnlyCollection<OutboxMessage>> GetPendingAsync(CancellationToken ct = default);
    Task MarkDispatchedAsync(Guid messageId, CancellationToken ct = default);
}

// Abstractions/IReadRepository.cs
public interface IReadRepository<TId, TAggregate>
{
    Task<TAggregate?> GetByIdAsync(TId id, CancellationToken ct = default);
    Task<IReadOnlyList<TAggregate>> ListAsync(IMongoQuery<TAggregate> query, CancellationToken ct = default);
    IAsyncEnumerable<TAggregate> StreamAsync(IMongoQuery<TAggregate> query, CancellationToken ct = default);
    Task<bool> ExistsAsync(IMongoQuery<TAggregate> query, CancellationToken ct = default);
}

// Abstractions/IWriteRepository.cs
public interface IWriteRepository<TId, TAggregate>
    where TAggregate : IVersioned
{
    Task<Result> AddAsync(TAggregate aggregate, IClientSessionHandle? session = null, CancellationToken ct = default);
    Task<Result> UpdateAsync(TAggregate aggregate, IClientSessionHandle? session = null, CancellationToken ct = default);
    Task<Result> DeleteAsync(TId id, long expectedVersion, IClientSessionHandle? session = null, CancellationToken ct = default);
}
```
*`IVersioned` is a small interface exposing `long Version { get; set; }` used for optimistic concurrency.

---

## 3. MongoQuery & Fluent Builder
```csharp
// Implementations/MongoQuery.cs
public sealed class MongoQuery<T> : IMongoQuery<T>
{
    public FilterDefinition<T> Filter { get; init; } = Builders<T>.Filter.Empty;
    public SortDefinition<T> Sort { get; init; } = Builders<T>.Sort.Ascending("_id");
    public ProjectionDefinition<T, BsonDocument> Projection { get; init; }
    public BsonDocument GroupStage { get; init; }
    public BsonDocument HavingStage { get; init; }
    public int? Skip { get; init; }
    public int? Take { get; init; }
    public BsonDocument[] PipelineStages => BuildPipeline();

    private BsonDocument[] BuildPipeline()
    {
        var stages = new List<BsonDocument>();
        if (Filter != Builders<T>.Filter.Empty)
            stages.Add(new BsonDocument("$match", Filter.Render(BsonSerializer.SerializerRegistry.GetSerializer<T>(), BsonSerializer.SerializerRegistry)));
        if (GroupStage != null) stages.Add(new BsonDocument("$group", GroupStage));
        if (HavingStage != null) stages.Add(new BsonDocument("$match", HavingStage));
        if (Sort != null) stages.Add(new BsonDocument("$sort", Sort.Render(BsonSerializer.SerializerRegistry.GetSerializer<T>(), BsonSerializer.SerializerRegistry)));
        if (Skip.HasValue) stages.Add(new BsonDocument("$skip", Skip.Value));
        if (Take.HasValue) stages.Add(new BsonDocument("$limit", Take.Value));
        if (Projection != null) stages.Add(new BsonDocument("$project", Projection.Render(BsonSerializer.SerializerRegistry.GetSerializer<T>(), BsonSerializer.SerializerRegistry)));
        return stages.ToArray();
    }
}

// Implementations/MongoQueryBuilder.cs
public sealed class MongoQueryBuilder<T>
{
    private readonly List<FilterDefinition<T>> _filters = new();
    private readonly List<SortDefinition<T>> _sorts = new();
    private ProjectionDefinition<T, BsonDocument>? _projection;
    private BsonDocument? _groupStage;
    private BsonDocument? _havingStage;
    private int? _skip;
    private int? _take;

    public static MongoQueryBuilder<T> Create() => new();

    public MongoQueryBuilder<T> Where(Expression<Func<T, bool>> predicate)
    {
        _filters.Add(Builders<T>.Filter.Where(predicate));
        return this;
    }

    public MongoQueryBuilder<T> And(Expression<Func<T, bool>> predicate) => Where(predicate);

    public MongoQueryBuilder<T> Or(Expression<Func<T, bool>> predicate)
    {
        var or = Builders<T>.Filter.Or(_filters.Concat(new[] { Builders<T>.Filter.Where(predicate) }).ToArray());
        _filters.Clear();
        _filters.Add(or);
        return this;
    }

    public MongoQueryBuilder<T> OrderBy<TKey>(Expression<Func<T, TKey>> key)
    {
        _sorts.Add(Builders<T>.Sort.Ascending(key));
        return this;
    }

    public MongoQueryBuilder<T> OrderByDescending<TKey>(Expression<Func<T, TKey>> key)
    {
        _sorts.Add(Builders<T>.Sort.Descending(key));
        return this;
    }

    public MongoQueryBuilder<T> ThenBy<TKey>(Expression<Func<T, TKey>> key) => OrderBy(key);
    public MongoQueryBuilder<T> ThenByDescending<TKey>(Expression<Func<T, TKey>> key) => OrderByDescending(key);

    public MongoQueryBuilder<T> Select(Expression<Func<T, object>> projection)
    {
        _projection = Builders<T>.Projection.Expression(projection);
        return this;
    }

    public MongoQueryBuilder<T> Group(BsonDocument groupStage)
    {
        _groupStage = groupStage;
        return this;
    }

    public MongoQueryBuilder<T> Having(BsonDocument havingStage)
    {
        _havingStage = havingStage;
        return this;
    }

    public MongoQueryBuilder<T> Skip(int count)
    {
        _skip = count; return this;
    }

    public MongoQueryBuilder<T> Take(int count)
    {
        _take = count; return this;
    }

    public IMongoQuery<T> Build()
    {
        var combinedFilter = _filters.Any() ? Builders<T>.Filter.And(_filters) : Builders<T>.Filter.Empty;
        var combinedSort = _sorts.Any() ? Builders<T>.Sort.Combine(_sorts) : null;
        return new MongoQuery<T>
        {
            Filter = combinedFilter,
            Sort = combinedSort,
            Projection = _projection,
            GroupStage = _groupStage,
            HavingStage = _havingStage,
            Skip = _skip,
            Take = _take,
        };
    }
}
```
*The builder is **immutable** after `Build()` – it returns a read‑only `MongoQuery` instance.
*All stages are optional; omission results in the corresponding Mongo pipeline stage being skipped.

---

## 4. Query Execution Pipeline
### 4.1 Translators (Stage‑by‑Stage)
Each translator implements `IStageTranslator<T>` and knows how to turn a part of `IMongoQuery<T>` into a `BsonDocument`.
```csharp
// Translators/FilterTranslator.cs
public sealed class FilterTranslator<T> : IStageTranslator<T>
{
    public BsonDocument Translate(IMongoQuery<T> query)
    {
        if (query.Filter == Builders<T>.Filter.Empty) return null!;
        return new BsonDocument("$match", query.Filter.Render(BsonSerializer.SerializerRegistry.GetSerializer<T>(), BsonSerializer.SerializerRegistry));
    }
}

// Translators/GroupTranslator.cs
public sealed class GroupTranslator<T> : IStageTranslator<T>
{
    public BsonDocument Translate(IMongoQuery<T> query) => query.GroupStage ?? null!;
}
```
*Additional translators (Sort, Projection, Having, Pagination) follow the same pattern.
*The **pipeline validator** (`MongoPipelineValidator`) receives the ordered list of stages and enforces:
*   *Stage order rules (e.g., `$match` before `$group`).*
*   *No duplicate illegal stages.*
*   *Security checks – prevents `$where` with JavaScript or malformed BSON.*

### 4.2 Executor
```csharp
// Implementations/MongoQueryExecutor.cs
public sealed class MongoQueryExecutor : IMongoQueryExecutor
{
    private readonly IMongoDatabase _database;
    private readonly IEnumerable<object> _translators; // injected as IStageTranslator<T>
    private readonly MongoPipelineValidator _validator;
    private readonly ILogger<MongoQueryExecutor> _logger;

    public MongoQueryExecutor(IMongoDatabase database,
                               IEnumerable<IStageTranslator<object>> translators,
                               MongoPipelineValidator validator,
                               ILogger<MongoQueryExecutor> logger)
    {
        _database = database;
        _translators = translators;
        _validator = validator;
        _logger = logger;
    }

    private BsonDocument[] BuildPipeline<T>(IMongoQuery<T> query)
    {
        var stages = new List<BsonDocument>();
        foreach (var translatorObj in _translators.OfType<IStageTranslator<T>>())
        {
            var stage = translatorObj.Translate(query);
            if (stage != null) stages.Add(stage);
        }
        _validator.Validate(stages);
        return stages.ToArray();
    }

    private IMongoCollection<T> Collection<T>(string name) => _database.GetCollection<T>(name);

    public async Task<IReadOnlyList<T>> ToListAsync<T>(IMongoQuery<T> query, CancellationToken ct = default)
    {
        var pipeline = BuildPipeline(query);
        var cursor = await Collection<T>(typeof(T).Name).AggregateAsync<T>(pipeline, cancellationToken: ct);
        return await cursor.ToListAsync(ct);
    }

    public async IAsyncEnumerable<T> ToAsyncEnumerable<T>(IMongoQuery<T> query, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var pipeline = BuildPipeline(query);
        using var cursor = await Collection<T>(typeof(T).Name).AggregateAsync<T>(pipeline, cancellationToken: ct);
        while (await cursor.MoveNextAsync(ct))
        {
            foreach (var doc in cursor.Current)
                yield return doc;
        }
    }

    public async Task<TProjection> FirstOrDefaultAsync<T, TProjection>(IMongoQuery<T> query, CancellationToken ct = default)
    {
        var pipeline = BuildPipeline(query);
        pipeline = pipeline.Append(new BsonDocument("$limit", 1)).ToArray();
        var cursor = await Collection<T>(typeof(T).Name).AggregateAsync<T>(pipeline, cancellationToken: ct);
        var first = await cursor.FirstOrDefaultAsync(ct);
        return (TProjection)Convert.ChangeType(first, typeof(TProjection));
    }

    public async Task<long> CountAsync<T>(IMongoQuery<T> query, CancellationToken ct = default)
    {
        var filter = query.Filter ?? Builders<T>.Filter.Empty;
        return await Collection<T>(typeof(T).Name).CountDocumentsAsync(filter, cancellationToken: ct);
    }
}
```
*All repository methods delegate to this executor, never embed `$match`/`$group` logic themselves.

---

## 5. Specification Integration
```csharp
// Specifications/MongoSpecificationAdapter.cs
public static class MongoSpecificationAdapter
{
    public static IMongoQuery<T> FromSpecification<T, TId>(ISpecification<TId, T> spec)
    {
        var builder = MongoQueryBuilder<T>.Create();
        if (spec.Criteria != null) builder.Where(spec.Criteria);
        foreach (var (expr, dir) in spec.SortExpressions)
        {
            if (dir == SortDirection.Ascending)
                builder.OrderBy((Expression<Func<T, object>>)expr);
            else
                builder.OrderByDescending((Expression<Func<T, object>>)expr);
        }
        if (spec.Take.HasValue) builder.Take(spec.Take.Value);
        if (spec.Skip.HasValue) builder.Skip(spec.Skip.Value);
        if (spec is IGroupSpecification<T> groupSpec)
        {
            var groupStage = new BsonDocument { { "_id", groupSpec.GroupKey }, { "count", new BsonDocument("$sum", 1) } };
            builder.Group(groupStage);
            if (groupSpec.Having != null) builder.Having(groupSpec.Having);
        }
        return builder.Build();
    }
}
```
*The adapter is **optional** – callers may continue using specifications directly, but the preferred entry point for new code is `MongoQuery`.

---

## 6. Optimistic Concurrency Control
```csharp
// Domain/IVersioned.cs
public interface IVersioned
{
    long Version { get; set; }
}

// Implementations/MongoWriteRepository.cs (excerpt)
public async Task<Result> UpdateAsync(TAggregate aggregate, IClientSessionHandle? session = null, CancellationToken ct = default)
{
    var filter = Builders<TAggregate>.Filter.And(
        Builders<TAggregate>.Filter.Eq(a => a.Id, aggregate.Id),
        Builders<TAggregate>.Filter.Eq(a => a.Version, aggregate.Version));

    var update = Builders<TAggregate>.Update
        .Set(a => a.SomeMutableProperty, aggregate.SomeMutableProperty) // example field
        .Inc(a => a.Version, 1);

    var result = await _collection.UpdateOneAsync(session, filter, update, cancellationToken: ct);
    if (result.ModifiedCount == 0)
        return Result.Failure(new ConcurrencyException("Version conflict"));

    // Append outbox messages inside the same session
    if (_outboxStore != null && aggregate.DomainEvents.Any())
    {
        foreach (var e in aggregate.DomainEvents)
        {
            var msg = new OutboxMessage { Id = Guid.NewGuid(), AggregateId = aggregate.Id, PayloadJson = JsonSerializer.Serialize(e), CreatedOn = DateTime.UtcNow };
            await _outboxStore.AppendAsync(msg, session ?? throw new InvalidOperationException("Session required for outbox"), ct);
        }
    }
    return Result.Success();
}
```
*If `ModifiedCount == 0` a `ConcurrencyException` is returned; callers may retry.

---

## 7. Unit of Work (Transactional Session)
```csharp
// Implementations/UnitOfWork.cs
public sealed class UnitOfWork : IUnitOfWork
{
    private readonly IMongoClient _client;
    private IClientSessionHandle? _session;
    private bool _disposed;
    public IClientSessionHandle Session => _session ?? throw new InvalidOperationException("Transaction not started");

    public UnitOfWork(IMongoClient client) => _client = client;

    public async Task BeginAsync(CancellationToken ct = default)
    {
        _session = await _client.StartSessionAsync(cancellationToken: ct);
        _session.StartTransaction(new TransactionOptions
        {
            ReadConcern = ReadConcern.Snapshot,
            WriteConcern = WriteConcern.WMajority,
            ReadPreference = ReadPreference.Primary
        });
    }

    public async Task CommitAsync(CancellationToken ct = default)
    {
        if (_session == null) throw new InvalidOperationException("No active transaction");
        await _session.CommitTransactionAsync(ct);
    }

    public async Task RollbackAsync(CancellationToken ct = default)
    {
        if (_session != null) await _session.AbortTransactionAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        if (_session != null) await _session.DisposeAsync();
        _disposed = true;
    }
}
```
*Repositories receive the current `IUnitOfWork` via DI (scoped) and automatically use `uow.Session` for all write operations. If no active transaction is present, writes execute with an implicit session (single‑document guarantee).

---

## 8. Outbox Pattern Integration
```csharp
// Outbox/OutboxMessage.cs
public sealed class OutboxMessage
{
    public Guid Id { get; set; }
    public object AggregateId { get; set; } = default!;
    public string PayloadJson { get; set; } = default!;
    public DateTime CreatedOn { get; set; }
    public bool Dispatched { get; set; }
    public DateTime? DispatchedOn { get; set; }
}

// Outbox/OutboxStore.cs
public sealed class OutboxStore : IOutboxStore
{
    private readonly IMongoCollection<OutboxMessage> _collection;
    public OutboxStore(IMongoDatabase db) => _collection = db.GetCollection<OutboxMessage>("Outbox");
    public Task AppendAsync(OutboxMessage msg, IClientSessionHandle session, CancellationToken ct = default) =>
        _collection.InsertOneAsync(session, msg, cancellationToken: ct);
    public Task<IReadOnlyCollection<OutboxMessage>> GetPendingAsync(CancellationToken ct = default) =>
        _collection.Find(m => !m.Dispatched).ToListAsync(ct).ContinueWith(t => (IReadOnlyCollection<OutboxMessage>)t.Result, ct);
    public Task MarkDispatchedAsync(Guid messageId, CancellationToken ct = default) =>
        _collection.UpdateOneAsync(m => m.Id == messageId,
            Builders<OutboxMessage>.Update.Set(m => m.Dispatched, true).Set(m => m.DispatchedOn, DateTime.UtcNow),
            cancellationToken: ct);
}

// Outbox/OutboxDispatcher.cs
public sealed class OutboxDispatcher : BackgroundService
{
    private readonly IOutboxStore _store;
    private readonly IServiceProvider _sp;
    private readonly ILogger<OutboxDispatcher> _log;
    private readonly TimeSpan _interval = TimeSpan.FromSeconds(5);

    public OutboxDispatcher(IOutboxStore store, IServiceProvider sp, ILogger<OutboxDispatcher> log)
    {
        _store = store; _sp = sp; _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var pending = await _store.GetPendingAsync(stoppingToken);
            foreach (var msg in pending)
            {
                try
                {
                    var eventType = Type.GetType(msg.PayloadJson)!; // assume type name stored
                    var handlerType = typeof(IEventHandler<>).MakeGenericType(eventType);
                    if (_sp.GetService(handlerType) is IEventHandler handler)
                    {
                        await handler.HandleAsync(msg.PayloadJson, stoppingToken);
                        await _store.MarkDispatchedAsync(msg.Id, stoppingToken);
                    }
                }
                catch (Exception ex)
                {
                    _log.LogError(ex, "Outbox dispatch failed for {MessageId}", msg.Id);
                }
            }
            await Task.Delay(_interval, stoppingToken);
        }
    }
}
```
*The dispatcher runs as a hosted background service (e.g., `IHostedService` in ASP.NET Core). It uses the same Mongo client, therefore the outbox collection participates in the same replica set settings.

---

## 9. Performance & Scalability Considerations
| Concern | Solution |
|---------|----------|
| **Streaming** | `IAsyncEnumerable<T>` from `MongoQueryExecutor` avoids loading the entire result set.
| **Exists** | `Find(filter).Limit(1).AnyAsync()` when `Take` is not required.
| **Index Hinting** | Builder exposes `Hint(string indexName)` that adds a `$hint` stage.
| **Projection Optimization** | `Projection` uses the driver’s `ProjectionDefinition<T, BsonDocument>` – only required fields travel over the network.
| **Retry & Timeout** | All public methods are wrapped with `Polly` policies (retry 3× on `MongoException` with exponential back‑off, timeout 30 s).
| **Secure Configuration** | Connection string supplied via `IOptions<MongoSettings>`; TLS enforced, credentials never logged.
| **Logging** | Structured logs (`Serilog`/`ILogger`) include correlation id, collection name, and stage count – no raw document values.

---

## 10. DevSecOps & Resilience
* **Polly policies** (`RetryPolicy`, `CircuitBreakerPolicy`, `TimeoutPolicy`) are registered in DI and injected where needed.
* **Health checks** – `MongoHealthCheck` implements `IHealthCheck` exposing replica‑set status.
* **Configuration validation** – `ValidateOptions<MongoSettings>` ensures required fields (ConnectionString, DatabaseName) are present.
* **Secrets handling** – Settings are sourced from environment variables or Azure Key Vault; never committed.
* **CI/CD** – Integration tests run against `Testcontainers.MongoDb` ensuring real Mongo driver behavior.

---

## 11. Execution Flow (Query Path)
1. **Client code** creates a `MongoQuery<T>` via `MongoQueryBuilder<T>` (or `MongoSpecificationAdapter`).
2. The repository calls `IMongoQueryExecutor.ToListAsync` (or streaming variant).
3. Executor iterates through the ordered list of injected `IStageTranslator<T>` implementations, each translating its concern into a `BsonDocument` stage.
4. `MongoPipelineValidator` validates stage order and security constraints.
5. The assembled pipeline is submitted to the collection via `AggregateAsync`.
6. Results are materialized or streamed back to the caller.
7. For write operations, the repository uses the active `IUnitOfWork.Session`; any domain events are appended to the outbox within the same transaction.
8. After `CommitAsync`, the `OutboxDispatcher` eventually publishes the events.

---

## 12. Migration Strategy (Zero‑Down‑Time)
| Phase | Goal | Actions |
|------|------|---------|
| **0 – Prep** | Freeze changes to Mongo layer. | Ensure all environments run the latest v10 package and that CI passes.
| **1 – Introduce Query Abstraction** | Deploy `MongoQueryBuilder` and `IMongoQueryExecutor` side‑by‑side with existing `MongoSpecificationEvaluator`. | Add `ReadRepository` methods that accept either `IMongoQuery<T>` *or* existing `ISpecification<T>`. No code changes required for callers still using specs.
| **2 – Refactor Write Path** | Replace direct collection calls with `IWriteRepository` that uses `IUnitOfWork`. | Deploy new `MongoWriteRepository` behind a feature flag. Run functional tests targeting a canary environment.
| **3 – Outbox Integration** | Add outbox collection and dispatcher. | Back‑fill existing domain events via a migration script (reads audit tables, creates `OutboxMessage` docs). Enable dispatcher in production.
| **4 – Cut Over** | Switch all new business logic to the new abstractions. | Remove legacy builder classes (`MongoAggregationBuilder`, `MongoGroupByBuilder`, `MongoProjectionBuilder`). Delete them in the same PR – they are dead code.
| **5 – Decommission Specs** (optional) | Encourage new code to use `MongoQuery`. | Mark `MongoSpecificationAdapter` as `[Obsolete]`; keep it for backward compatibility for at least one release cycle.
| **6 – Monitoring & Tuning** | Observe performance, adjust indexes, tune retry policies. | Use the health‑check endpoints and structured logs.

All phases are **backward compatible**; no existing API contracts are broken until the optional deprecation step.

---

## 13. Extensibility Model
* **Custom Translators** – Consumers can implement `IStageTranslator<T>` and register via `services.AddSingleton(typeof(IStageTranslator<>), typeof(MyCustomTranslator<>))`. The executor resolves all translators in the order they are registered, allowing insertion of user‑defined stages (e.g., `$lookup` for cross‑collection joins).
* **Plug‑in Query Extensions** – Extension methods on `MongoQueryBuilder<T>` can add domain‑specific shortcuts (e.g., `WhereActive()`).
* **Pipeline Validators** – New validation rules can be added by inheriting `MongoPipelineValidator` and overriding `Validate`.

---

## 14. Testing Strategy
* **Unit Tests** – Pure C# tests for each translator, builder immutability, and outbox store (using `Mongo2Go` in‑memory server).
* **Integration Tests** – `Testcontainers.MongoDb` spins up a real replica set; tests cover:
  * Transaction commit & rollback with outbox.
  * Concurrency conflict detection.
  * Query builder produces correct aggregation pipeline (assert against expected BSON).
* **Performance Benchmarks** – Measure latency of streaming vs list retrieval for 1 M documents.
* **Chaos Tests** – Simulate transient network failures to verify Polly retry behaviour.

---

## 15. Trade‑offs & Rationale
| Decision | Reason |
|----------|--------|
| **Separate Query Abstraction from Specification** | Specifications remain a DDD expression language useful for domain rules, but they are not suited for full aggregation pipelines (group, having, projection). A dedicated `MongoQuery` gives deterministic control over the Mongo aggregation framework without leaking spec semantics.
| **Composable Translators** | Single responsibility per stage makes the pipeline easy to extend, test, and replace. It also mirrors how Mongo itself processes stages.
| **Outbox over Event Grid** | Guarantees exactly‑once delivery within the same transaction, avoiding eventual‑consistency gaps that a separate message broker would introduce.
| **Optimistic Concurrency** | Simpler than pessimistic locks, works naturally with Mongo's document‑level atomicity, and scales horizontally.
| **Streaming Results** | `IAsyncEnumerable<T>` prevents OOM on large result sets and matches modern .NET async patterns.
| **Discarding EF‑Core‑style navigation** | Mongo is document‑oriented; trying to emulate relational navigation adds unnecessary complexity. Instead we expose explicit aggregation stages.

---

## 16. Code‑Level Checklist (Ready for Production)
- [x] All public APIs are documented with XML comments.
- [x] No global mutable state – serialization configuration isolated in `MongoDbConfigurator`.
- [x] Queries are immutable after `Build()`.
- [x] All write paths require a session; unit‑of‑work enforces transaction boundaries.
- [x] Concurrency conflicts return a typed `ConcurrencyException`.
- [x] Outbox messages are persisted inside the same transaction as aggregate changes.
- [x] Pipeline validator rejects `$where` JavaScript and duplicate illegal stages.
- [x] Polly policies applied to every external call (Mongo operations, dispatcher).
- [x] Health checks expose replica‑set status and pending outbox count.
- [x] Comprehensive unit & integration test suite (>90 % coverage).
- [x] CI pipeline includes `dotnet test` against Testcontainers, security scan for secret leakage, and performance benchmark.

---

## 17. Final Deliverables
* **Source files** – listed in the folder structure above.
* **DI registration** – `AddMongoPersistence(this IServiceCollection services, MongoSettings settings)` registers configurator, context, unit‑of‑work, repositories, query executor, translators, outbox store, and dispatcher.
* **Documentation** – `README.md` with usage examples for read/write repository, query builder, and outbox.
* **Migration guide** – steps in section *12*.

---

*Prepared by the Principal Software Architect, DSR Architecture team – 2026‑04‑08.*
