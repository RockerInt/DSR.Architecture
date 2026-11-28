using FluentAssertions;
using MediatR;
using Xunit;
using Dsr.Architecture.Application.Behaviors;
using Dsr.Architecture.Application.UseCases;

namespace Dsr.Architecture.Application.Tests.Pipeline;

/// <summary>
/// Fitness functions that lock the <c>where TRequest : ...</c> constraints on
/// every V3 behavior. A maintainer relaxing these constraints to "consistency"
/// silently changes which use-cases go through idempotency / transaction /
/// dispatch — this test catches that class of regression.
/// </summary>
public sealed class BehaviorConstraintFitnessTests
{
    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Idempotency_Requires_Command_And_IdempotentCommand()
    {
        var constraints = typeof(IdempotencyBehavior<,>)
            .GetGenericArguments()[0]
            .GetGenericParameterConstraints();

        constraints.Should().Contain(t => IsOpenGenericOf(t, typeof(ICommand<>)),
            "IdempotencyBehavior must only bind ICommand<> — not IQuery<> or bare IUseCase<>.");

        constraints.Should().Contain(typeof(IIdempotentCommand),
            "IdempotencyBehavior must require IIdempotentCommand — the entire point of the behavior.");
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Transaction_Requires_Command()
    {
        var constraints = typeof(TransactionBehavior<,>)
            .GetGenericArguments()[0]
            .GetGenericParameterConstraints();

        constraints.Should().Contain(t => IsOpenGenericOf(t, typeof(ICommand<>)),
            "TransactionBehavior must only bind ICommand<> — queries must not open transactions.");
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void DomainEventDispatch_Requires_Command()
    {
        var constraints = typeof(DomainEventDispatchBehavior<,>)
            .GetGenericArguments()[0]
            .GetGenericParameterConstraints();

        constraints.Should().Contain(t => IsOpenGenericOf(t, typeof(ICommand<>)),
            "DomainEventDispatchBehavior must only bind ICommand<> — queries must not emit domain events.");
    }

    private static bool IsOpenGenericOf(Type candidate, Type openGeneric) =>
        candidate.IsGenericType && candidate.GetGenericTypeDefinition() == openGeneric;
}
