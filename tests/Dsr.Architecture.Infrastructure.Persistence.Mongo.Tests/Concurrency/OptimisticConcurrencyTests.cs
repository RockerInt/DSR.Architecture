namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.Concurrency;

/// <summary>
/// Regression tests for optimistic concurrency under the Outcome model:
///   - Concurrency conflicts surface as an <see cref="Outcome{T}"/> failure
///     with <see cref="ErrorCategory.Concurrency"/>; the repository no longer
///     rethrows <c>ConcurrencyConflictException</c> — the category is the
///     signal.
///   - Version must NOT be incremented when the write fails.
/// </summary>
[Trait("Category", "Integration")]
public class OptimisticConcurrencyTests : IClassFixture<MongoTestFixture>
{
    private readonly MongoTestFixture _fixture;

    public OptimisticConcurrencyTests(MongoTestFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task UpdateAsync_ShouldReturnConcurrencyFailure_WhenVersionIsStale()
    {
        var (uow, writeRepo, _) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var order = TestOrder.Create("Stale-Alice", 100m);
            await writeRepo.AddAsync(order);
            order.Version.Should().Be(1, "AddAsync sets Version=1");

            // Simulate stale in-memory state: DB is at version=1, we claim version=0
            order.Version = 0;

            var outcome = await writeRepo.UpdateAsync(order);

            outcome.IsSuccess.Should().BeFalse(
                "stale-version write must surface as a failure outcome");
            outcome.PrimaryCategory.Should().Be(ErrorCategory.Concurrency,
                "concurrency conflicts are now carried via ErrorCategory, not a thrown exception");
        }
    }

    [Fact]
    public async Task UpdateAsync_ShouldNotIncrementVersion_WhenConcurrencyConflictOccurs()
    {
        var (uow, writeRepo, _) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var order = TestOrder.Create("NoIncrement-Alice", 100m);
            await writeRepo.AddAsync(order);

            order.Version = 0; // stale

            var outcome = await writeRepo.UpdateAsync(order);
            outcome.IsSuccess.Should().BeFalse();
            outcome.PrimaryCategory.Should().Be(ErrorCategory.Concurrency);

            order.Version.Should().Be(0,
                "version must NOT be incremented when the write did not succeed");
        }
    }

    // ── Parallel write race: exactly one writer wins ───────────────────────────

    [Fact]
    public async Task UpdateAsync_ShouldHaveExactlyOneWinner_WhenMultipleWritersRaceOnSameEntity()
    {
        var dbName = _fixture.CreateUniqueDatabase();

        var (setupUow, setupWrite, _) = RepositoryFactory.CreateWithSharedDb<TestOrder>(
            _fixture.ConnectionString, dbName);
        TestOrder order;
        await using (setupUow)
        {
            order = TestOrder.Create("Race-Alice", 100m);
            await setupWrite.AddAsync(order);
            order.Version.Should().Be(1);
        }

        int successCount  = 0;
        int conflictCount = 0;

        var tasks = Enumerable.Range(0, 5).Select(async i =>
        {
            var (taskUow, taskWrite, _) = RepositoryFactory.CreateWithSharedDb<TestOrder>(
                _fixture.ConnectionString, dbName);
            await using (taskUow)
            {
                var snapshot = TestOrder.Create($"Race-Update-{i}", (i + 2) * 100m);
                snapshot.Id      = order.Id;
                snapshot.Version = 1; // stale for all but the first writer to succeed

                var outcome = await taskWrite.UpdateAsync(snapshot);
                if (outcome.IsSuccess)
                    Interlocked.Increment(ref successCount);
                else if (outcome.PrimaryCategory == ErrorCategory.Concurrency)
                    Interlocked.Increment(ref conflictCount);
            }
        }).ToArray();

        await Task.WhenAll(tasks);

        successCount.Should().Be(1,
            "exactly one writer must win the version=1 → version=2 race");
        conflictCount.Should().Be(4,
            "all other 4 writers must surface ErrorCategory.Concurrency");
        (successCount + conflictCount).Should().Be(5);
    }

    // ── Version increments correctly after successful update ──────────────────

    [Fact]
    public async Task UpdateAsync_ShouldIncrementVersion_WhenWriteSucceeds()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var order = TestOrder.Create("Increment-Alice", 100m);
            await writeRepo.AddAsync(order);
            order.Version.Should().Be(1);

            order.Status = "Updated";
            await writeRepo.UpdateAsync(order);

            order.Version.Should().Be(2, "in-memory version incremented after successful write");

            var persisted = await readRepo.GetByIdAsync(order.Id);
            persisted.Value!.Version.Should().Be(2, "DB version also incremented");
        }
    }
}
