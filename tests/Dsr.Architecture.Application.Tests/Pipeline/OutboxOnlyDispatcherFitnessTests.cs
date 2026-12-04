using FluentAssertions;
using Xunit;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Behaviors;
using Dsr.Architecture.Application.UseCases;

namespace Dsr.Architecture.Application.Tests.Pipeline;

/// <summary>
/// Reflection-based enforcement for invariants DSR0005 ("no IEventPublisher
/// inside a pipeline behavior") and DSR0007 ("IDomainEventDispatcher writes
/// only to IOutboxWriter / Domain / BCL"). These are the motivating
/// invariants of the V3 refactor; a maintainer who bypasses them erases the
/// property the whole refactor exists to establish.
///
/// Implemented as fitness tests until the Roslyn analyzers DSR0005/DSR0007
/// ship (tracked in ARCHITECTURE_BACKLOG.md).
/// </summary>
public sealed class OutboxOnlyDispatcherFitnessTests
{
    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void No_PipelineBehavior_References_IEventPublisher()
    {
        // DSR0005: pipeline behaviors must NEVER depend on IEventPublisher.
        // Integration event publishing is a post-commit outbox-relay concern,
        // never a pipeline concern.
        var behaviorAssembly = typeof(IdempotencyBehavior<,>).Assembly;

        var behaviorTypes = behaviorAssembly.GetTypes()
            .Where(t => t.GetInterfaces()
                .Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IUseCaseBehavior<,>)))
            .ToArray();

        behaviorTypes.Should().NotBeEmpty("the Application assembly must declare pipeline behaviors");

        foreach (var behavior in behaviorTypes)
        {
            var ctors = behavior.GetConstructors();
            foreach (var ctor in ctors)
            {
                var parameters = ctor.GetParameters().Select(p => p.ParameterType);
                parameters.Should().NotContain(typeof(IEventPublisher),
                    $"{behavior.Name} must not depend on IEventPublisher — DSR0005.");
            }
        }
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void IDomainEventDispatcher_Contract_Declares_OutboxOnly()
    {
        // DSR0007 seed: the IDomainEventDispatcher contract itself must not
        // expose any surface that encourages external publication. Specifically,
        // no method on the contract may accept or return an IEventPublisher.
        var contract = typeof(IDomainEventDispatcher);

        var violatingMembers = contract.GetMethods()
            .Where(m =>
                m.ReturnType == typeof(IEventPublisher) ||
                m.GetParameters().Any(p => p.ParameterType == typeof(IEventPublisher)))
            .ToArray();

        violatingMembers.Should().BeEmpty(
            "IDomainEventDispatcher must be outbox-only — no IEventPublisher surface.");
    }
}
