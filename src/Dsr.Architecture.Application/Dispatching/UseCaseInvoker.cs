using Microsoft.Extensions.DependencyInjection;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Dispatching;

/// <summary>
/// Per-response-type view of a closed invoker, so the dispatcher can call it
/// without reflection.
/// </summary>
internal abstract class UseCaseInvoker<TResponse>
    where TResponse : IResult
{
    public abstract Task<TResponse> InvokeAsync(
        IUseCase<TResponse> useCase,
        IServiceProvider services,
        CancellationToken cancellationToken);
}

/// <summary>
/// Composes the behavior chain of one closed use case type and runs it. The
/// handler is resolved only at the innermost step, after every behavior has
/// run, so it is constructed inside the transaction's unit of work.
/// </summary>
internal sealed class UseCaseInvoker<TUseCase, TResponse> : UseCaseInvoker<TResponse>
    where TUseCase : IUseCase<TResponse>
    where TResponse : IResult
{
    public override Task<TResponse> InvokeAsync(
        IUseCase<TResponse> useCase,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var resolved = services.GetServices<IUseCaseBehavior<TUseCase, TResponse>>();
        var behaviors = resolved as IUseCaseBehavior<TUseCase, TResponse>[] ?? resolved.ToArray();
        return new Step(behaviors, (TUseCase)useCase, services, 0).RunAsync(cancellationToken);
    }

    private sealed class Step(
        IUseCaseBehavior<TUseCase, TResponse>[] behaviors,
        TUseCase useCase,
        IServiceProvider services,
        int index)
    {
        public Task<TResponse> RunAsync(CancellationToken cancellationToken)
        {
            if (index == behaviors.Length)
            {
                // Defensive guard: unreachable by construction. The missing-handler
                // check (host-start validation, or first dispatcher resolution) has
                // already run. Resolution stays here so the handler is constructed
                // inside the transaction's unit of work.
                var handler = services.GetRequiredService<IUseCaseHandler<TUseCase, TResponse>>();
                return handler.HandleAsync(useCase, cancellationToken);
            }

            var next = new Step(behaviors, useCase, services, index + 1);
            return behaviors[index].HandleAsync(useCase, next.RunAsync, cancellationToken);
        }
    }
}

/// <summary>
/// Frozen map from a concrete use case type to its closed invoker, built at
/// registration. <c>SendAsync</c> only looks up.
/// </summary>
internal sealed class UseCaseInvokerRegistry(IReadOnlyDictionary<Type, object> invokers)
{
    public IReadOnlyDictionary<Type, object> Invokers { get; } = invokers;

    public bool TryGet(Type useCaseType, out object? invoker)
    {
        if (Invokers.TryGetValue(useCaseType, out var found))
        {
            invoker = found;
            return true;
        }

        invoker = null;
        return false;
    }
}
