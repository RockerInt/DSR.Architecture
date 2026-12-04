using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Behaviors;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Runtime;

/// <summary>
/// Fix H-2 regression guard. The previous V3 implementation stored the
/// response in an outer local initialized to <c>default!</c>; any future
/// refactor that moved the assignment after the rollback signal would have
/// silently returned <c>null</c> to the dispatcher. The new signal carries the
/// response across the UoW boundary so the outer <c>catch</c> cannot return
/// <c>default(TResponse)</c>.
/// </summary>
public sealed class TransactionRollbackTests
{
    [Fact]
    [Trait("Category", "Regression")]
    public async Task Rollback_Returns_The_Handler_Failure_Response_Not_Default()
    {
        var uow         = new FakeUnitOfWork();
        var collector   = new NoopCollector();
        var telemetry   = new ApplicationTelemetry();
        var correlation = new StubCorrelationContext();
        var behavior    = new TransactionBehavior<TestCmd, Outcome<string>>(
            uow, collector, telemetry, correlation,
            NullLogger<TransactionBehavior<TestCmd, Outcome<string>>>.Instance);

        var failureFromHandler = Outcome<string>.Failure(new Error(ErrorCatalog.BusinessRuleViolated, ErrorCategory.BusinessRule, "domain-rule-violated"));
        Func<CancellationToken, Task<Outcome<string>>> next = _ => Task.FromResult(failureFromHandler);

        var response = await behavior.HandleAsync(new TestCmd(), next, default).ConfigureAwait(false);

        response.Should().NotBeNull();
        response.IsSuccess.Should().BeFalse();
        response.Errors.Select(e => e.Message).Should().ContainSingle()
            .Which.Should().Be("domain-rule-violated",
                "the rollback path must preserve the handler's failure response verbatim, " +
                "not substitute default(TResponse).");
    }

    [Fact]
    [Trait("Category", "Regression")]
    public async Task Successful_Handler_Returns_Response_Unchanged()
    {
        var uow         = new FakeUnitOfWork();
        var collector   = new NoopCollector();
        var telemetry   = new ApplicationTelemetry();
        var correlation = new StubCorrelationContext();
        var behavior    = new TransactionBehavior<TestCmd, Outcome<string>>(
            uow, collector, telemetry, correlation,
            NullLogger<TransactionBehavior<TestCmd, Outcome<string>>>.Instance);

        Func<CancellationToken, Task<Outcome<string>>> next = _ =>
            Task.FromResult(Outcome<string>.Success("ok"));

        var response = await behavior.HandleAsync(new TestCmd(), next, default).ConfigureAwait(false);

        response.IsSuccess.Should().BeTrue();
        response.Value.Should().Be("ok");
    }

    private sealed record TestCmd : ICommand<Outcome<string>>;

    private sealed class TestCmdHandler : IUseCaseHandler<TestCmd, Outcome<string>>
    {
        public Task<Outcome<string>> HandleAsync(TestCmd useCase, CancellationToken cancellationToken) =>
            Task.FromResult(Outcome<string>.Success("ok"));
    }

    private sealed class FakeUnitOfWork : ITransactionalUnitOfWork
    {
        public async Task ExecuteInTransactionAsync(
            Func<CancellationToken, Task> operation,
            CancellationToken cancellationToken = default)
        {
            await operation(cancellationToken).ConfigureAwait(false);
        }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(0);

        public void Dispose() { }
    }

    private sealed class NoopCollector : IDomainEventCollector
    {
        public IReadOnlyCollection<IDomainEvent> Pending => [];
        public void Collect(IDomainEvent domainEvent) { }
        public void Clear() { }
    }

    private sealed class StubCorrelationContext : ICorrelationContext
    {
        public string? CorrelationId => null;
    }
}
