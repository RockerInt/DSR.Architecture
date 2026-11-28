namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.Integration;

/// <summary>
/// Regression tests for data consistency bugs:
///   BUG-01 — Audit fields set AFTER insert (should be BEFORE)
///   BUG-02 — BuildPartialUpdate stub loses all domain fields
///   ISSUE-B7 — Version incremented even when write failed
///   ISSUE-D1 — ModifiedAt timestamp skew between DB and in-memory
/// </summary>
[Collection("MongoIntegration")]
[Trait("Category", "Integration")]
public class DataConsistencyTests : IClassFixture<MongoTestFixture>, IAsyncLifetime
{
    private readonly MongoTestFixture _fixture;
    private UnitOfWork<TestMongoDbContext> _uow = null!;
    private MongoWriteRepository<TestMongoDbContext, ObjectId, TestOrder> _writeRepo = null!;
    private MongoReadRepository<TestMongoDbContext, ObjectId, TestOrder> _readRepo = null!;

    public DataConsistencyTests(MongoTestFixture fixture) => _fixture = fixture;

    public Task InitializeAsync()
    {
        (_uow, _writeRepo, _readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _uow.DisposeAsync();

    // ── BUG-01: Audit fields MUST be set BEFORE insert ────────────────────────

    [Fact]
    public async Task AddAsync_ShouldSetCreatedAtAndVersionBeforeInsert()
    {
        // Arrange
        var order = TestOrder.Create("BUG01-Alice", 100m, "ItemA");
        var beforeInsert = DateTime.UtcNow.AddSeconds(-1);

        // Act
        var result = await _writeRepo.AddAsync(order);

        // Assert — in-memory entity has audit fields set
        result.IsSuccess.Should().BeTrue();
        order.CreatedAt.Should().BeAfter(beforeInsert);
        order.Version.Should().Be(1);

        // Assert — DB document matches in-memory values (BSON Date has ms precision)
        var persisted = await _readRepo.GetByIdAsync(order.Id);
        persisted.IsSuccess.Should().BeTrue();
        persisted.Value!.CreatedAt.Should().BeCloseTo(order.CreatedAt, TimeSpan.FromMilliseconds(1));
        persisted.Value.Version.Should().Be(1);
    }

    [Fact]
    public async Task AddRangeAsync_ShouldSetAuditFieldsBeforeInsert_ForAllEntities()
    {
        // Arrange
        var orders = new List<TestOrder>
        {
            TestOrder.Create("BUG01-Alice", 100m),
            TestOrder.Create("BUG01-Bob",   200m),
            TestOrder.Create("BUG01-Carol", 300m),
        };

        // Act
        var result = await _writeRepo.AddRangeAsync(orders);

        // Assert
        result.IsSuccess.Should().BeTrue();
        foreach (var order in orders)
        {
            order.Version.Should().Be(1, $"{order.CustomerName} should have version 1");
            order.CreatedAt.Should().NotBe(default(DateTime));

            var persisted = await _readRepo.GetByIdAsync(order.Id);
            persisted.Value!.CreatedAt.Should().BeCloseTo(order.CreatedAt, TimeSpan.FromMilliseconds(1));
            persisted.Value.Version.Should().Be(1);
        }
    }

    // ── BUG-02: UpdateAsync MUST persist ALL domain fields ───────────────────

    [Fact]
    public async Task UpdateAsync_ShouldPersistAllDomainFields_WhenMultipleFieldsModified()
    {
        // Arrange — insert with initial values
        var order = TestOrder.Create("BUG02-Alice", 100m, "OriginalItem");
        await _writeRepo.AddAsync(order);

        // Act — modify EVERY domain field
        order.CustomerName = "BUG02-UpdatedName";
        order.TotalAmount = 999.99m;
        order.Status = "Shipped";
        order.OrderDate = new DateTime(2025, 6, 15, 12, 0, 0, DateTimeKind.Utc);
        order.Items = ["NewItem1", "NewItem2", "NewItem3"];
        order.Priority = 7;
        order.Discount = 15.50m;

        var updateResult = await _writeRepo.UpdateAsync(order);

        // Assert — ALL fields persisted (no data loss)
        updateResult.IsSuccess.Should().BeTrue("update should succeed");

        var persisted = await _readRepo.GetByIdAsync(order.Id);
        persisted.IsSuccess.Should().BeTrue();
        var p = persisted.Value!;

        p.CustomerName.Should().Be("BUG02-UpdatedName");
        p.TotalAmount.Should().Be(999.99m);
        p.Status.Should().Be("Shipped");
        p.OrderDate.Should().Be(new DateTime(2025, 6, 15, 12, 0, 0, DateTimeKind.Utc));
        p.Items.Should().BeEquivalentTo(["NewItem1", "NewItem2", "NewItem3"]);
        p.Priority.Should().Be(7);
        p.Discount.Should().Be(15.50m);
    }

    [Fact]
    public async Task UpdateAsync_ShouldNotLoseUnmodifiedFields_OnSecondUpdate()
    {
        // Arrange
        var order = TestOrder.Create("BUG02-Multi", 500m);
        await _writeRepo.AddAsync(order);

        // First update — only change name
        order.CustomerName = "UpdatedOnce";
        await _writeRepo.UpdateAsync(order);

        // Second update — only change status; CustomerName must survive
        order.Status = "Completed";
        await _writeRepo.UpdateAsync(order);

        // Assert — both fields survive the two-step update
        var persisted = await _readRepo.GetByIdAsync(order.Id);
        persisted.Value!.CustomerName.Should().Be("UpdatedOnce",
            "CustomerName changed in first update must survive second update");
        persisted.Value.Status.Should().Be("Completed");
    }

    // ── BUG-02: Version increments correctly ─────────────────────────────────

    [Fact]
    public async Task UpdateAsync_ShouldIncrementVersionOnEachSuccessfulUpdate()
    {
        var order = TestOrder.Create("BUG02-Version", 100m);
        await _writeRepo.AddAsync(order);
        order.Version.Should().Be(1);

        order.Status = "Step1";
        await _writeRepo.UpdateAsync(order);
        order.Version.Should().Be(2);

        order.Status = "Step2";
        await _writeRepo.UpdateAsync(order);
        order.Version.Should().Be(3);

        var persisted = await _readRepo.GetByIdAsync(order.Id);
        persisted.Value!.Version.Should().Be(3);
    }

    // ── ISSUE-D1: ModifiedAt must be identical between DB and in-memory ───────

    [Fact]
    public async Task UpdateAsync_ShouldHaveConsistentModifiedAt_BetweenDbAndMemory()
    {
        var order = TestOrder.Create("ISSUED1-Alice", 100m);
        await _writeRepo.AddAsync(order);

        order.Status = "Modified";
        await _writeRepo.UpdateAsync(order);

        var persisted = await _readRepo.GetByIdAsync(order.Id);

        // Same captured DateTime.UtcNow — must match within BSON Date ms precision
        persisted.Value!.ModifiedAt.Should().BeCloseTo(order.ModifiedAt!.Value, TimeSpan.FromMilliseconds(1),
            "DB ModifiedAt and in-memory ModifiedAt must be captured from the same DateTime.UtcNow call");
    }

    // ── ISSUE-B7: Version NOT incremented when concurrency conflict occurs ────

    [Fact]
    public async Task UpdateAsync_ShouldNotIncrementVersion_WhenConcurrencyConflictOccurs()
    {
        var order = TestOrder.Create("ISSUEB7-Alice", 100m);
        await _writeRepo.AddAsync(order);
        order.Version.Should().Be(1);

        // Simulate a stale in-memory version — the DB still has version=1 but we claim version=99
        order.Version = 99; // stale — DB version filter will find no match

        // Act — concurrency conflicts now surface as a failure outcome
        // with ErrorCategory.Concurrency, not a thrown exception.
        var outcome = await _writeRepo.UpdateAsync(order);
        outcome.IsSuccess.Should().BeFalse();
        outcome.PrimaryCategory.Should().Be(ErrorCategory.Concurrency,
            "version mismatch must surface as a concurrency-category outcome");

        // Assert — in-memory version was NOT changed during the failed update
        order.Version.Should().Be(99,
            "version must not be incremented when the write did not succeed");
    }
}
