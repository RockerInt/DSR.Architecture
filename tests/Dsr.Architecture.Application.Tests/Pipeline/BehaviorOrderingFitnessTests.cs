using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Dsr.Architecture.Application;
using Dsr.Architecture.Application.Behaviors;
using Dsr.Architecture.Application.UseCases;

namespace Dsr.Architecture.Application.Tests.Pipeline;

public sealed class BehaviorOrderingFitnessTests
{
    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Pipeline_Registers_Behaviors_In_Constitutional_Order()
    {
        var services = new ServiceCollection();
        var config   = new ConfigurationBuilder().Build();

        services.AddDsrApplication(config, typeof(BehaviorOrderingFitnessTests).Assembly);

        var openBehaviors = services
            .Where(d => d.ServiceType == typeof(IUseCaseBehavior<,>))
            .Select(d => d.ImplementationType!)
            .ToArray();

        openBehaviors.Should().Equal(new[]
        {
            typeof(ValidationBehavior<,>),
            typeof(AuthorizationBehavior<,>),
            typeof(LoggingBehavior<,>),
            typeof(MetricsBehavior<,>),
            typeof(ExceptionHandlingBehavior<,>),
            typeof(IdempotencyBehavior<,>),
            typeof(TransactionBehavior<,>),
            typeof(DomainEventDispatchBehavior<,>),
        });
    }
}
