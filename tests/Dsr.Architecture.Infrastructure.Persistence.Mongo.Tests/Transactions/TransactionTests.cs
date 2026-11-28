namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.Transactions;

/// <summary>
/// Regression tests for transaction bugs:
///   BUG-03 — Session not propagated from UoW to MongoDbContext
///   BUG-04 — SaveChangesAsync commits nothing (session always null)
///   ISSUE-B6 — SaveChangesAsync commits transaction (double-commit crash)
///   ISSUE-C4 — Reads inside transaction run outside the transaction scope
/// </summary>
[Trait("Category", "Integration")]
public class TransactionTests : IClassFixture<MongoTestFixture>
{
    private readonly MongoTestFixture _fixture;

    public TransactionTests(MongoTestFixture fixture) => _fixture = fixture;

    // ── BUG-03: Session MUST propagate to MongoDbContext ─────────────────────

    [Fact]
    public async Task BeginTransactionAsync_ShouldPropagateSessionToContext()
    {
        var ctx = new TestMongoDbContext(_fixture.ConnectionString, _fixture.CreateUniqueDatabase());
        await using var uow = new UnitOfWork<TestMongoDbContext>(ctx);

        // Before transaction
        ctx.Session.Should().BeNull("no session before BeginTransactionAsync");
        ctx.HasActiveSession.Should().BeFalse();

        // After beginning transaction
        await uow.BeginTransactionAsync();

        ctx.Session.Should().NotBeNull("session must be set on the context (BUG-03)");
        ctx.HasActiveSession.Should().BeTrue("must be in an active transaction");
        uow.Session.Should().BeSameAs(ctx.Session,
            "UoW.Session and Context.Session must be the same object");

        await uow.RollbackAsync();
    }

    // ── BUG-04: Commit actually persists data ─────────────────────────────────

    [Fact]
    public async Task CommitAsync_ShouldPersistData_WhenTransactionCommitted()
    {
        var dbName = _fixture.CreateUniqueDatabase();

        // Scope 1: write inside a transaction and commit
        var (uow1, writeRepo1, _) = RepositoryFactory.CreateWithSharedDb<TestOrder>(_fixture.ConnectionString, dbName);
        await using (uow1)
        {
            await uow1.BeginTransactionAsync();
            var order = TestOrder.Create("TxnCommit-Alice", 500m);
            await writeRepo1.AddAsync(order);
            await uow1.CommitAsync();
        }

        // Scope 2: separate context must see the committed data
        var (uow2, _, readRepo2) = RepositoryFactory.CreateWithSharedDb<TestOrder>(_fixture.ConnectionString, dbName);
        await using (uow2)
        {
            var spec = new OrderByCustomerSpec("TxnCommit-Alice");
            var result = await readRepo2.ListAsync(spec);
            result.IsSuccess.Should().BeTrue();
            result.Value.Should().HaveCount(1, "committed data must be visible outside the transaction (BUG-04)");
            result.Value.First().TotalAmount.Should().Be(500m);
        }
    }

    // ── BUG-03/04: Rollback discards data ────────────────────────────────────

    [Fact]
    public async Task RollbackAsync_ShouldDiscardData_WhenTransactionAborted()
    {
        var dbName = _fixture.CreateUniqueDatabase();

        // Scope 1: write inside a transaction then rollback
        var (uow1, writeRepo1, _) = RepositoryFactory.CreateWithSharedDb<TestOrder>(_fixture.ConnectionString, dbName);
        await using (uow1)
        {
            await uow1.BeginTransactionAsync();
            var order = TestOrder.Create("TxnRollback-Bob", 500m);
            await writeRepo1.AddAsync(order);
            await uow1.RollbackAsync();
        }

        // Scope 2: separate context must NOT see the rolled-back data
        var (uow2, _, readRepo2) = RepositoryFactory.CreateWithSharedDb<TestOrder>(_fixture.ConnectionString, dbName);
        await using (uow2)
        {
            var spec = new OrderByCustomerSpec("TxnRollback-Bob");
            var result = await readRepo2.ListAsync(spec);
            result.IsSuccess.Should().BeTrue();
            result.Value.Should().BeEmpty("rolled-back data must NOT be visible (BUG-03/04)");
        }
    }

    // ── ISSUE-B6: SaveChangesAsync must NOT commit the transaction ────────────

    [Fact]
    public async Task SaveChangesAsync_ShouldNotCommitTransaction_AndReturnOne()
    {
        var dbName = _fixture.CreateUniqueDatabase();

        var (uow, writeRepo, _) = RepositoryFactory.CreateWithSharedDb<TestOrder>(_fixture.ConnectionString, dbName);
        await using (uow)
        {
            await uow.BeginTransactionAsync();
            var order = TestOrder.Create("SaveChanges-Carol", 100m);
            await writeRepo.AddAsync(order);

            // SaveChangesAsync should return 1 (active session) but NOT commit
            var saveResult = await uow.SaveChangesAsync();
            saveResult.Should().Be(1, "returns 1 when a session is active (not 0)");

            // Rollback should still work — transaction is still open
            await uow.RollbackAsync();
        }

        // Verify data was NOT persisted (rollback after SaveChanges worked)
        var (uow2, _, readRepo2) = RepositoryFactory.CreateWithSharedDb<TestOrder>(_fixture.ConnectionString, dbName);
        await using (uow2)
        {
            var spec = new OrderByCustomerSpec("SaveChanges-Carol");
            var result = await readRepo2.ListAsync(spec);
            result.Value.Should().BeEmpty(
                "SaveChangesAsync must not commit — rollback after it must still discard data (ISSUE-B6)");
        }
    }

    [Fact]
    public async Task SaveChangesAsync_ShouldReturnZero_WhenNoActiveSession()
    {
        var ctx = new TestMongoDbContext(_fixture.ConnectionString, _fixture.CreateUniqueDatabase());
        await using var uow = new UnitOfWork<TestMongoDbContext>(ctx);

        // No transaction started
        var result = await uow.SaveChangesAsync();
        result.Should().Be(0, "returns 0 when no session is active");
    }

    // ── ISSUE-B6: CommitAsync after SaveChangesAsync must NOT crash ──────────

    [Fact]
    public async Task CommitAsync_ShouldNotThrow_WhenCalledAfterSaveChangesAsync()
    {
        var dbName = _fixture.CreateUniqueDatabase();
        var (uow, writeRepo, _) = RepositoryFactory.CreateWithSharedDb<TestOrder>(_fixture.ConnectionString, dbName);
        await using (uow)
        {
            await uow.BeginTransactionAsync();
            var order = TestOrder.Create("DoubleCommit-Dave", 100m);
            await writeRepo.AddAsync(order);

            await uow.SaveChangesAsync();

            // Must NOT throw "no active transaction" (ISSUE-B6 regression)
            var act = () => uow.CommitAsync();
            await act.Should().NotThrowAsync(
                "CommitAsync after SaveChangesAsync must work — SaveChanges must not have committed");
        }
    }

    // ── ISSUE-C4: Reads within transaction must see uncommitted writes ─────────

    [Fact]
    public async Task ReadWithinTransaction_ShouldSeeUncommittedWrites_InSameSession()
    {
        var dbName = _fixture.CreateUniqueDatabase();
        var (uow, writeRepo, readRepo) = RepositoryFactory.CreateWithSharedDb<TestOrder>(_fixture.ConnectionString, dbName);
        await using (uow)
        {
            await uow.BeginTransactionAsync();

            var order = TestOrder.Create("TxnRead-Eve", 200m);
            await writeRepo.AddAsync(order);

            // Read WITHIN the same transaction — must see the uncommitted write (snapshot isolation)
            var spec = new OrderByCustomerSpec("TxnRead-Eve");
            var result = await readRepo.ListAsync(spec);

            result.IsSuccess.Should().BeTrue();
            result.Value.Should().HaveCount(1,
                "reads inside a transaction must enlist in the session and see uncommitted writes (ISSUE-C4)");

            await uow.RollbackAsync();
        }
    }

    // ── ExecuteInTransactionAsync convenience method ──────────────────────────

    [Fact]
    public async Task ExecuteInTransactionAsync_ShouldCommitOnSuccess()
    {
        var dbName = _fixture.CreateUniqueDatabase();
        var (uow, writeRepo, _) = RepositoryFactory.CreateWithSharedDb<TestOrder>(_fixture.ConnectionString, dbName);
        await using (uow)
        {
            await uow.ExecuteInTransactionAsync(async ct =>
            {
                var order = TestOrder.Create("AutoTxn-Frank", 777m);
                await writeRepo.AddAsync(order, ct);
            });
        }

        var (uow2, _, readRepo2) = RepositoryFactory.CreateWithSharedDb<TestOrder>(_fixture.ConnectionString, dbName);
        await using (uow2)
        {
            var spec = new OrderByCustomerSpec("AutoTxn-Frank");
            var result = await readRepo2.ListAsync(spec);
            result.Value.Should().HaveCount(1, "ExecuteInTransactionAsync must commit on success");
        }
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_ShouldRollbackOnException()
    {
        var dbName = _fixture.CreateUniqueDatabase();
        var (uow, writeRepo, _) = RepositoryFactory.CreateWithSharedDb<TestOrder>(_fixture.ConnectionString, dbName);
        await using (uow)
        {
            var act = () => uow.ExecuteInTransactionAsync(async ct =>
            {
                var order = TestOrder.Create("AutoRollback-Grace", 777m);
                await writeRepo.AddAsync(order, ct);
                throw new InvalidOperationException("simulated failure");
            });

            await act.Should().ThrowAsync<InvalidOperationException>();
        }

        var (uow2, _, readRepo2) = RepositoryFactory.CreateWithSharedDb<TestOrder>(_fixture.ConnectionString, dbName);
        await using (uow2)
        {
            var spec = new OrderByCustomerSpec("AutoRollback-Grace");
            var result = await readRepo2.ListAsync(spec);
            result.Value.Should().BeEmpty("ExecuteInTransactionAsync must rollback on exception");
        }
    }
}
