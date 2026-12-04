using System.Reflection;
using FluentAssertions;
using Xunit;
using Dsr.Architecture.Application.Behaviors;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Dispatching;

/// <summary>
/// Fitness functions that lock the use-case dispatcher contract recorded in
/// ADR-REL-020: the shapes of <see cref="IUseCase{TResponse}"/>,
/// <see cref="IUseCaseHandler{TUseCase, TResponse}"/>,
/// <see cref="IUseCaseBehavior{TUseCase, TResponse}"/> and
/// <see cref="IUseCaseDispatcher"/>, and the absence of MediatR.
/// </summary>
public sealed class UseCaseContractFitnessTests
{
    private static readonly Type[] ContractTypes =
        [typeof(IUseCaseHandler<,>), typeof(IUseCaseBehavior<,>), typeof(IUseCaseDispatcher)];

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void IUseCase_Has_No_Base_Interface_And_Is_Covariant_With_IResult_Constraint()
    {
        var useCase = typeof(IUseCase<>);
        var response = useCase.GetGenericArguments().Single();

        useCase.GetInterfaces().Should().BeEmpty("IUseCase<> must not inherit a dispatcher library interface");
        (response.GenericParameterAttributes & GenericParameterAttributes.VarianceMask)
            .Should().Be(GenericParameterAttributes.Covariant);
        response.GetGenericParameterConstraints().Should().BeEquivalentTo([typeof(IResult)]);
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void IUseCaseHandler_Is_Invariant_Constrained_With_A_Single_HandleAsync()
    {
        var handler = typeof(IUseCaseHandler<,>);

        AssertInvariantAndConstrained(handler);
        var method = SingleMethod(handler, "HandleAsync");
        var parameters = method.GetParameters();

        parameters.Select(p => p.ParameterType).Should().Equal(
            handler.GetGenericArguments()[0], typeof(CancellationToken));
        parameters[^1].HasDefaultValue.Should().BeFalse("the handler token is required, never defaulted");
        method.ReturnType.Should().Be(typeof(Task<>).MakeGenericType(handler.GetGenericArguments()[1]));
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void IUseCaseBehavior_Is_Invariant_Constrained_With_A_Func_Continuation()
    {
        var behavior = typeof(IUseCaseBehavior<,>);
        var arguments = behavior.GetGenericArguments();

        AssertInvariantAndConstrained(behavior);
        var method = SingleMethod(behavior, "HandleAsync");
        var parameters = method.GetParameters();

        parameters.Select(p => p.ParameterType).Should().Equal(
            arguments[0],
            typeof(Func<,>).MakeGenericType(
                typeof(CancellationToken), typeof(Task<>).MakeGenericType(arguments[1])),
            typeof(CancellationToken));
        parameters[^1].HasDefaultValue.Should().BeFalse("the behavior token is required, never defaulted");
        method.ReturnType.Should().Be(typeof(Task<>).MakeGenericType(arguments[1]));
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void IUseCaseDispatcher_Declares_Exactly_One_SendAsync_With_A_Defaulted_Token()
    {
        var method = SingleMethod(typeof(IUseCaseDispatcher), "SendAsync");
        var response = method.GetGenericArguments().Single();
        var parameters = method.GetParameters();

        parameters.Select(p => p.ParameterType).Should().Equal(
            typeof(IUseCase<>).MakeGenericType(response), typeof(CancellationToken));
        parameters[^1].HasDefaultValue.Should().BeTrue("the dispatcher token defaults to CancellationToken.None");
        method.ReturnType.Should().Be(typeof(Task<>).MakeGenericType(response));

        // IUseCase<> is constrained to IResult, so the compiler requires the same
        // constraint on SendAsync<TResponse>.
        response.GetGenericParameterConstraints().Should().BeEquivalentTo([typeof(IResult)]);
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Contract_Types_Expose_No_Container_Types()
    {
        foreach (var contract in ContractTypes)
        {
            var exposed = contract.GetMethods()
                .SelectMany(m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType))
                .SelectMany(Flatten);

            exposed.Should().NotContain(typeof(IServiceProvider),
                $"{contract.Name} must not expose the service provider");
        }
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void All_Default_Behaviors_Implement_IUseCaseBehavior()
    {
        var implementers = typeof(IdempotencyBehavior<,>).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false }
                && t.GetInterfaces().Any(i =>
                    i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IUseCaseBehavior<,>)))
            .ToArray();

        implementers.Should().BeEquivalentTo(
        [
            typeof(ValidationBehavior<,>),
            typeof(AuthorizationBehavior<,>),
            typeof(LoggingBehavior<,>),
            typeof(MetricsBehavior<,>),
            typeof(ExceptionHandlingBehavior<,>),
            typeof(IdempotencyBehavior<,>),
            typeof(TransactionBehavior<,>),
            typeof(DomainEventDispatchBehavior<,>),
        ]);
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Application_Assembly_References_No_MediatR_Assembly()
    {
        var references = typeof(IUseCaseDispatcher).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name)
            .Where(n => n!.StartsWith("MediatR", StringComparison.OrdinalIgnoreCase));

        references.Should().BeEmpty("ADR-REL-020 removes MediatR from the Application surface");
    }

    private static void AssertInvariantAndConstrained(Type contract)
    {
        var arguments = contract.GetGenericArguments();

        arguments.Select(a => a.GenericParameterAttributes & GenericParameterAttributes.VarianceMask)
            .Should().OnlyContain(v => v == GenericParameterAttributes.None, $"{contract.Name} is invariant");
        arguments[0].GetGenericParameterConstraints().Should().BeEquivalentTo(
            [typeof(IUseCase<>).MakeGenericType(arguments[1])]);
        arguments[1].GetGenericParameterConstraints().Should().BeEquivalentTo([typeof(IResult)]);
    }

    private static MethodInfo SingleMethod(Type contract, string name)
    {
        contract.GetMethods().Should().ContainSingle().Which.Name.Should().Be(name);
        return contract.GetMethods().Single();
    }

    private static IEnumerable<Type> Flatten(Type type)
    {
        yield return type;
        if (!type.IsGenericType) yield break;
        foreach (var argument in type.GetGenericArguments().SelectMany(Flatten))
            yield return argument;
    }
}
