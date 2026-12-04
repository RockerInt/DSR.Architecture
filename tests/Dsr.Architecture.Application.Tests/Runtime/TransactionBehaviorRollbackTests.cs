using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Behaviors;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Persistence.Abstractions.Exceptions;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Runtime;

/// <summary>
/// RESULT-2026-Q2 Phase 0 — exit criterion: commit iff <c>IsSuccess</c>.
/// Asserts the TransactionBehavior rolls back for every failure variety
/// a handler can produce and never commits a failed Result.
/// </summary>
public sealed class TransactionBehaviorRollbackTests
{
    [Theory]
    [Trait("Category", "Regression")]
    [MemberData(nameof(FailureResponses))]
    public async Task Rolls_Back_When_Handler_Returns_Failure(
        string scenario, Outcome<string> failure)
    {
        var uow       = new CountingUnitOfWork();
        var collector = new CountingCollector();
        var behavior  = Build(uow, collector);

        Func<CancellationToken, Task<Outcome<string>>> next = _ => Task.FromResult(failure);

        var response = await behavior
            .HandleAsync(new TestCmd(), next, default)
            .ConfigureAwait(false);

        response.Should().NotBeNull(scenario);
        response.IsSuccess.Should().BeFalse(scenario);
        uow.Commits.Should().Be(0, "commit must not be invoked when handler returns IsFailure");
        uow.Rollbacks.Should().Be(1, scenario);
        collector.Cleared.Should().Be(1,
            "domain events collected before failure must be discarded on rollback");
    }

    [Fact]
    [Trait("Category", "Regression")]
    public async Task Commits_When_Handler_Returns_Success()
    {
        var uow       = new CountingUnitOfWork();
        var collector = new CountingCollector();
        var behavior  = Build(uow, collector);

        Func<CancellationToken, Task<Outcome<string>>> next = _ =>
            Task.FromResult(Outcome<string>.Success("ok"));

        var response = await behavior
            .HandleAsync(new TestCmd(), next, default)
            .ConfigureAwait(false);

        response.IsSuccess.Should().BeTrue();
        uow.Commits.Should().Be(1);
        uow.Rollbacks.Should().Be(0);
        collector.Cleared.Should().Be(0);
    }

    [Fact]
    [Trait("Category", "Regression")]
    public async Task Rolls_Back_And_Rethrows_On_Cancellation()
    {
        var uow       = new CountingUnitOfWork();
        var collector = new CountingCollector();
        var behavior  = Build(uow, collector);

        using var cts = new CancellationTokenSource();
        Func<CancellationToken, Task<Outcome<string>>> next = _ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        };

        var act = async () => await behavior
            .HandleAsync(new TestCmd(), next, cts.Token)
            .ConfigureAwait(false);

        await act.Should().ThrowAsync<OperationCanceledException>();
        uow.Commits.Should().Be(0);
        collector.Cleared.Should().Be(1,
            "pending domain events must be cleared on cancellation");
    }

    [Fact]
    [Trait("Category", "Regression")]
    public async Task Maps_ConcurrencyConflict_To_Result_Not_Throw()
    {
        var uow       = new CountingUnitOfWork();
        var collector = new CountingCollector();
        var behavior  = Build(uow, collector);

        Func<CancellationToken, Task<Outcome<string>>> next = _ =>
            throw new ConcurrencyConflictException("optimistic-concurrency");

        var response = await behavior
            .HandleAsync(new TestCmd(), next, default)
            .ConfigureAwait(false);

        response.IsSuccess.Should().BeFalse();
        uow.Commits.Should().Be(0);
    }

    public static IEnumerable<object[]> FailureResponses()
    {
        yield return new object[]
        {
            "Result.Error",
            Outcome<string>.Failure(new Error(ErrorCatalog.CriticalUnknown, ErrorCategory.Critical, "err")),
        };
        yield return new object[]
        {
            "Result.Invalid",
            Outcome<string>.Failure(new Error(ErrorCatalog.ValidationFailed, ErrorCategory.Validation, "invalid")),
        };
        yield return new object[]
        {
            "Result.CriticalError",
            Outcome<string>.Failure(new Error(ErrorCatalog.CriticalUnknown, ErrorCategory.Critical, "err")),
        };
        yield return new object[]
        {
            "Result.Unavailable",
            Outcome<string>.Failure(new Error(ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable, "err")),
        };
    }

    private static TransactionBehavior<TestCmd, Outcome<string>> Build(
        CountingUnitOfWork uow,
        CountingCollector collector) =>
        new(uow, collector, new ApplicationTelemetry(), new StubCorrelationContext(),
            NullLogger<TransactionBehavior<TestCmd, Outcome<string>>>.Instance);

    private sealed record TestCmd : ICommand<Outcome<string>>;

    private sealed class TestCmdHandler : IUseCaseHandler<TestCmd, Outcome<string>>
    {
        public Task<Outcome<string>> HandleAsync(TestCmd useCase, CancellationToken cancellationToken) =>
            Task.FromResult(Outcome<string>.Success("ok"));
    }

    private sealed class CountingUnitOfWork : ITransactionalUnitOfWork
    {
        public int Commits   { get; private set; }
        public int Rollbacks { get; private set; }

        public async Task ExecuteInTransactionAsync(
            Func<CancellationToken, Task> operation,
            CancellationToken cancellationToken = default)
        {
            try
            {
                await operation(cancellationToken).ConfigureAwait(false);
                Commits++;
            }
            catch
            {
                Rollbacks++;
                throw;
            }
        }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(0);

        public void Dispose() { }
    }

    private sealed class CountingCollector : IDomainEventCollector
    {
        public int Cleared { get; private set; }
        public IReadOnlyCollection<IDomainEvent> Pending => [];
        public void Collect(IDomainEvent domainEvent) { }
        public void Clear() => Cleared++;
    }

    private sealed class StubCorrelationContext : ICorrelationContext
    {
        public string? CorrelationId => "test-correlation-id";
    }
}
