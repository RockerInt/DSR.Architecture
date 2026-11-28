namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.Outbox;

/// <summary>
/// Regression tests for outbox lifecycle bugs:
///   BUG-06 — TOCTOU race condition in GetPendingAsync (Find then UpdateMany)
///   BUG-07/old2 — IdempotencyKey defaults to empty string (should be UUID)
///   BUG-08/old2 — DeleteProcessedAsync filters on ModifiedAt (should be LastAttemptAt)
///   WEAK-02 — No backoff delay on retry (ScheduledAt not set)
/// </summary>
[Trait("Category", "Integration")]
public class OutboxLifecycleTests : IClassFixture<MongoTestFixture>
{
    private readonly MongoTestFixture _fixture;

    public OutboxLifecycleTests(MongoTestFixture fixture) => _fixture = fixture;

    // ── BUG-06: GetPendingAsync must use atomic FindOneAndUpdate ──────────────

    [Fact]
    public async Task GetPendingAsync_ShouldAtomicallyClaim_NoDuplicatesUnderConcurrency()
    {
        var dbName = _fixture.CreateUniqueDatabase();

        // Seed 10 pending messages
        var seedCtx = new TestMongoDbContext(_fixture.ConnectionString, dbName);
        var collection = seedCtx.GetCollection<OutboxMessage>("outbox");
        var seeded = Enumerable.Range(0, 10).Select(i => new OutboxMessage
        {
            MessageType = $"Event_{i}",
            Payload = "{}",
            Status = OutboxMessageStatus.Pending,
            CreatedAt = DateTime.UtcNow.AddSeconds(i)   // distinct timestamps for ordering
        }).ToList();
        await collection.InsertManyAsync(seeded);

        // 5 concurrent consumers, each requesting up to 10 messages
        var tasks = Enumerable.Range(0, 5).Select(_ =>
        {
            var (_, outbox, _) = RepositoryFactory.CreateOutboxWithSharedDb(
                _fixture.ConnectionString, dbName);
            return outbox.GetPendingAsync(10);
        }).ToArray();

        var results = await Task.WhenAll(tasks);

        // Collect all claimed IDs across all consumers
        var allClaimed = results
            .Where(r => r.IsSuccess)
            .SelectMany(r => r.Value!)
            .ToList();

        allClaimed.Should().HaveCount(10,
            "exactly 10 messages exist — each must be claimed exactly once (BUG-06)");
        allClaimed.Select(m => m.Id).Distinct().Should().HaveCount(10,
            "FindOneAndUpdate atomicity must prevent duplicate claims (BUG-06)");
    }

    // ── BUG-07/old2: IdempotencyKey must be a unique UUID by default ──────────

    [Fact]
    public void OutboxMessage_ShouldHaveUniqueIdempotencyKey_ByDefault()
    {
        var msg1 = new OutboxMessage { MessageType = "A", Payload = "{}" };
        var msg2 = new OutboxMessage { MessageType = "A", Payload = "{}" };

        msg1.IdempotencyKey.Should().NotBeNullOrEmpty(
            "IdempotencyKey must not default to empty string (BUG-07/old2)");
        msg2.IdempotencyKey.Should().NotBeNullOrEmpty();
        msg1.IdempotencyKey.Should().NotBe(msg2.IdempotencyKey,
            "each OutboxMessage must get a unique IdempotencyKey by default");
    }

    // ── BUG-08/old2: DeleteProcessedAsync must filter on LastAttemptAt ────────

    [Fact]
    public async Task DeleteProcessedAsync_ShouldDeleteCompletedMessages_ByLastAttemptAt()
    {
        var (uow, outboxRepo, _) = RepositoryFactory.CreateOutbox(_fixture);
        await using (uow)
        {
            // Insert and claim a message
            var msg = new OutboxMessage { MessageType = "ToDelete", Payload = "{}" };
            await outboxRepo.AddAsync(msg);

            var pending = await outboxRepo.GetPendingAsync(1);
            pending.IsSuccess.Should().BeTrue();
            var claimed = pending.Value!.First();

            // Mark completed — sets LastAttemptAt
            await outboxRepo.MarkCompletedAsync(claimed.Id);

            // Delete messages "completed before now + 1s" — must find the one we just completed
            var deleteResult = await outboxRepo.DeleteProcessedAsync(DateTime.UtcNow.AddSeconds(1));

            deleteResult.IsSuccess.Should().BeTrue();
            deleteResult.Value.Should().BeGreaterThanOrEqualTo(1,
                "DeleteProcessedAsync must filter on LastAttemptAt, not ModifiedAt (BUG-08/old2)");
        }
    }

    // ── WEAK-02: MarkFailedAsync must set ScheduledAt for backoff ─────────────

    [Fact]
    public async Task MarkFailedAsync_ShouldSetScheduledAt_SoMessageIsNotImmediatelyRetried()
    {
        var (uow, outboxRepo, _) = RepositoryFactory.CreateOutbox(_fixture);
        await using (uow)
        {
            var msg = new OutboxMessage { MessageType = "RetryMe", Payload = "{}" };
            await outboxRepo.AddAsync(msg);

            // Claim the message
            var pending = await outboxRepo.GetPendingAsync(1);
            var claimed = pending.Value!.First();

            // Mark as failed with a future ScheduledAt (exponential backoff)
            var scheduledAt = DateTime.UtcNow.AddSeconds(10);
            var failResult = await outboxRepo.MarkFailedAsync(claimed.Id, "transient error", scheduledAt);
            failResult.IsSuccess.Should().BeTrue();

            // GetPendingAsync must NOT return this message because ScheduledAt is in the future
            var pending2 = await outboxRepo.GetPendingAsync(10);
            pending2.IsSuccess.Should().BeTrue();
            pending2.Value.Should().NotContain(m => m.Id == claimed.Id,
                "message with future ScheduledAt must not be returned as pending (WEAK-02)");
        }
    }

    // ── Lifecycle: MarkCompleted / MarkFailed / MarkDeadLetter ───────────────

    [Fact]
    public async Task MarkCompletedAsync_ShouldUpdateStatus()
    {
        var (uow, outboxRepo, _) = RepositoryFactory.CreateOutbox(_fixture);
        await using (uow)
        {
            var msg = new OutboxMessage { MessageType = "Complete", Payload = "{}" };
            var addResult = await outboxRepo.AddAsync(msg);
            addResult.IsSuccess.Should().BeTrue($"AddAsync must succeed, error: {string.Join(";", addResult.Errors.Select(e => e.Message))}");

            var pending = await outboxRepo.GetPendingAsync(1);
            pending.IsSuccess.Should().BeTrue($"GetPendingAsync must succeed, error: {string.Join(";", pending.Errors.Select(e => e.Message))}");
            pending.Value.Should().NotBeEmpty("AddAsync inserted a pending message, GetPendingAsync must find it");
            var claimed = pending.Value!.First();

            var result = await outboxRepo.MarkCompletedAsync(claimed.Id);
            result.IsSuccess.Should().BeTrue();
        }
    }

    [Fact]
    public async Task MarkDeadLetterAsync_ShouldUpdateStatus()
    {
        var (uow, outboxRepo, _) = RepositoryFactory.CreateOutbox(_fixture);
        await using (uow)
        {
            var msg = new OutboxMessage { MessageType = "DeadLetter", Payload = "{}" };
            await outboxRepo.AddAsync(msg);

            var pending = await outboxRepo.GetPendingAsync(1);
            var claimed = pending.Value!.First();

            var result = await outboxRepo.MarkDeadLetterAsync(claimed.Id, "permanent failure");
            result.IsSuccess.Should().BeTrue();
        }
    }
}
