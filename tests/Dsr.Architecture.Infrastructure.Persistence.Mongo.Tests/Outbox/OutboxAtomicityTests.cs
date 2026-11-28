namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.Outbox;

/// <summary>
/// Regression tests for outbox atomicity:
///   BUG-05 — Outbox write not transaction-aware (atomicity guarantee broken)
/// </summary>
[Trait("Category", "Integration")]
public class OutboxAtomicityTests : IClassFixture<MongoTestFixture>
{
    private readonly MongoTestFixture _fixture;

    public OutboxAtomicityTests(MongoTestFixture fixture) => _fixture = fixture;

    // ── BUG-05: Outbox write MUST be atomic with the domain write ─────────────

    [Fact]
    public async Task AddAsync_WithSession_ShouldBeAtomic_WithDomainWrite()
    {
        var dbName = _fixture.CreateUniqueDatabase();
        var (uow, writeRepo, outboxRepo, ctx) =
            RepositoryFactory.CreateWithWriteAndOutboxSharedDb<TestOrder>(
                _fixture.ConnectionString, dbName);

        await using (uow)
        {
            // Begin transaction
            await uow.BeginTransactionAsync();

            // Domain write
            var order = TestOrder.Create("Outbox-Alice", 500m);
            await writeRepo.AddAsync(order);

            // Outbox write — session is passed for atomicity (BUG-05 regression)
            var message = new OutboxMessage
            {
                MessageType = "OrderCreated",
                Payload = $"{{\"orderId\":\"{order.Id}\"}}",
                AggregateId = order.Id.ToString(),
                AggregateType = nameof(TestOrder)
            };
            var outboxResult = await outboxRepo.AddAsync(message, ctx.Session);
            outboxResult.IsSuccess.Should().BeTrue();

            // Commit both atomically
            await uow.CommitAsync();

            // Verify: BOTH domain and outbox document persisted
            var verifyCtx = new TestMongoDbContext(_fixture.ConnectionString, dbName);
            var orders = await verifyCtx.GetCollection<TestOrder>()
                .Find(Builders<TestOrder>.Filter.Empty).ToListAsync();
            orders.Should().HaveCount(1, "domain write must be committed");

            var messages = await verifyCtx.GetCollection<OutboxMessage>("outbox")
                .Find(Builders<OutboxMessage>.Filter.Empty).ToListAsync();
            messages.Should().HaveCount(1, "outbox write must be committed atomically (BUG-05)");
            messages[0].MessageType.Should().Be("OrderCreated");
            messages[0].AggregateId.Should().Be(order.Id.ToString());
        }
    }

    [Fact]
    public async Task AddAsync_WithSession_ShouldRollbackBoth_WhenTransactionAborted()
    {
        var dbName = _fixture.CreateUniqueDatabase();
        var (uow, writeRepo, outboxRepo, ctx) =
            RepositoryFactory.CreateWithWriteAndOutboxSharedDb<TestOrder>(
                _fixture.ConnectionString, dbName);

        await using (uow)
        {
            await uow.BeginTransactionAsync();

            var order = TestOrder.Create("Outbox-Rollback-Bob", 500m);
            await writeRepo.AddAsync(order);

            var message = new OutboxMessage
            {
                MessageType = "OrderCreated",
                Payload = "{}",
            };
            await outboxRepo.AddAsync(message, ctx.Session);

            // Rollback — BOTH writes must be discarded
            await uow.RollbackAsync();

            var verifyCtx = new TestMongoDbContext(_fixture.ConnectionString, dbName);
            var orders = await verifyCtx.GetCollection<TestOrder>()
                .Find(Builders<TestOrder>.Filter.Empty).ToListAsync();
            orders.Should().BeEmpty("domain write must be rolled back");

            var messages = await verifyCtx.GetCollection<OutboxMessage>("outbox")
                .Find(Builders<OutboxMessage>.Filter.Empty).ToListAsync();
            messages.Should().BeEmpty("outbox write must be rolled back atomically with domain (BUG-05)");
        }
    }

    // ── BUG-05 contrast: without session, insert goes outside transaction ─────

    [Fact]
    public async Task AddAsync_WithoutSession_ShouldInsertOutsideTransaction()
    {
        // Verifies the interface still works without a session (non-transactional scenario)
        var (uow, outboxRepo, _) = RepositoryFactory.CreateOutbox(_fixture);
        await using (uow)
        {
            var message = new OutboxMessage
            {
                MessageType = "StandaloneEvent",
                Payload = "{}"
            };
            var result = await outboxRepo.AddAsync(message); // no session
            result.IsSuccess.Should().BeTrue("outbox AddAsync must work without a session");
        }
    }
}
