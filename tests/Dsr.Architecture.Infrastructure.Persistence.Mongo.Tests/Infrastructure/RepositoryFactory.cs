namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.Infrastructure;

/// <summary>
/// Creates fully-wired repository instances against a real MongoDbContext.
/// Simulates what the DI container would produce in production, but without
/// ServiceProvider overhead so each test can create independent scopes easily.
/// </summary>
internal static class RepositoryFactory
{
    // ── Main factory — unique DB per test ─────────────────────────────────────

    /// <summary>
    /// Creates a context, UoW, and both repositories backed by a fresh, unique database.
    /// Suitable for tests that need full isolation (most unit-style integration tests).
    /// </summary>
    public static (
        UnitOfWork<TestMongoDbContext> UoW,
        MongoWriteRepository<TestMongoDbContext, ObjectId, TAggregate> WriteRepo,
        MongoReadRepository<TestMongoDbContext, ObjectId, TAggregate> ReadRepo
        ) Create<TAggregate>(MongoTestFixture fixture)
        where TAggregate : AggregateRoot<ObjectId>, IAggregateRoot<ObjectId>, IMongoEntity<ObjectId>
    {
        var dbName = fixture.CreateUniqueDatabase();
        return CreateWithSharedDb<TAggregate>(fixture.ConnectionString, dbName);
    }

    /// <summary>
    /// Creates a context, UoW, and repositories pointing to an EXISTING database.
    /// Used in concurrency tests where multiple independent scopes must share state.
    /// </summary>
    public static (
        UnitOfWork<TestMongoDbContext> UoW,
        MongoWriteRepository<TestMongoDbContext, ObjectId, TAggregate> WriteRepo,
        MongoReadRepository<TestMongoDbContext, ObjectId, TAggregate> ReadRepo
        ) CreateWithSharedDb<TAggregate>(string connectionString, string databaseName)
        where TAggregate : AggregateRoot<ObjectId>, IAggregateRoot<ObjectId>, IMongoEntity<ObjectId>
    {
        var ctx = new TestMongoDbContext(connectionString, databaseName);
        var uow = new UnitOfWork<TestMongoDbContext>(ctx);
        var policy = Policy.NoOpAsync();
        var concurrency = new FailFastConcurrencyStrategy();

        var writeRepo = new MongoWriteRepository<TestMongoDbContext, ObjectId, TAggregate>(
            uow,
            NullLogger<MongoWriteRepository<TestMongoDbContext, ObjectId, TAggregate>>.Instance,
            concurrency,
            policy);

        var readRepo = new MongoReadRepository<TestMongoDbContext, ObjectId, TAggregate>(
            uow,
            NullLogger<MongoReadRepository<TestMongoDbContext, ObjectId, TAggregate>>.Instance,
            policy);

        return (uow, writeRepo, readRepo);
    }

    // ── Write + Outbox factory (atomicity tests) ───────────────────────────────

    /// <summary>
    /// Creates a context, UoW, write repository, AND outbox repository sharing the same
    /// UoW/context. Required for transactional atomicity tests where both domain and outbox
    /// writes must participate in the same transaction.
    /// </summary>
    public static (
        UnitOfWork<TestMongoDbContext> UoW,
        MongoWriteRepository<TestMongoDbContext, ObjectId, TAggregate> WriteRepo,
        MongoOutboxRepository<TestMongoDbContext> OutboxRepo,
        TestMongoDbContext Context
        ) CreateWithWriteAndOutbox<TAggregate>(MongoTestFixture fixture)
        where TAggregate : AggregateRoot<ObjectId>, IAggregateRoot<ObjectId>, IMongoEntity<ObjectId>
    {
        var dbName = fixture.CreateUniqueDatabase();
        return CreateWithWriteAndOutboxSharedDb<TAggregate>(fixture.ConnectionString, dbName);
    }

    /// <summary>Creates write + outbox repos against an existing database (for concurrency tests).</summary>
    public static (
        UnitOfWork<TestMongoDbContext> UoW,
        MongoWriteRepository<TestMongoDbContext, ObjectId, TAggregate> WriteRepo,
        MongoOutboxRepository<TestMongoDbContext> OutboxRepo,
        TestMongoDbContext Context
        ) CreateWithWriteAndOutboxSharedDb<TAggregate>(string connectionString, string databaseName)
        where TAggregate : AggregateRoot<ObjectId>, IAggregateRoot<ObjectId>, IMongoEntity<ObjectId>
    {
        var ctx = new TestMongoDbContext(connectionString, databaseName);
        var uow = new UnitOfWork<TestMongoDbContext>(ctx);
        var policy = Policy.NoOpAsync();
        var concurrency = new FailFastConcurrencyStrategy();

        var writeRepo = new MongoWriteRepository<TestMongoDbContext, ObjectId, TAggregate>(
            uow,
            NullLogger<MongoWriteRepository<TestMongoDbContext, ObjectId, TAggregate>>.Instance,
            concurrency,
            policy);

        var outboxRepo = new MongoOutboxRepository<TestMongoDbContext>(
            ctx,
            NullLogger<MongoOutboxRepository<TestMongoDbContext>>.Instance);

        return (uow, writeRepo, outboxRepo, ctx);
    }

    // ── Outbox factory ────────────────────────────────────────────────────────

    /// <summary>Creates a context + UoW + outbox repository with a unique database.</summary>
    public static (
        UnitOfWork<TestMongoDbContext> UoW,
        MongoOutboxRepository<TestMongoDbContext> OutboxRepo,
        TestMongoDbContext Context
        ) CreateOutbox(MongoTestFixture fixture)
    {
        var dbName = fixture.CreateUniqueDatabase();
        return CreateOutboxWithSharedDb(fixture.ConnectionString, dbName);
    }

    /// <summary>Creates an outbox repo against an existing database (for concurrency tests).</summary>
    public static (
        UnitOfWork<TestMongoDbContext> UoW,
        MongoOutboxRepository<TestMongoDbContext> OutboxRepo,
        TestMongoDbContext Context
        ) CreateOutboxWithSharedDb(string connectionString, string databaseName)
    {
        var ctx = new TestMongoDbContext(connectionString, databaseName);
        var uow = new UnitOfWork<TestMongoDbContext>(ctx);
        var outboxRepo = new MongoOutboxRepository<TestMongoDbContext>(
            ctx,
            NullLogger<MongoOutboxRepository<TestMongoDbContext>>.Instance);
        return (uow, outboxRepo, ctx);
    }
}
