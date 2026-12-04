using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Dispatching;

/// <summary>
/// Scope-bound <see cref="IUseCaseDispatcher"/>. Looks up the invoker that
/// registration built for the use case's runtime type and runs it with the
/// scope's provider.
/// </summary>
internal sealed class UseCaseDispatcher(
    IServiceProvider services,
    UseCaseInvokerRegistry registry) : IUseCaseDispatcher
{
    public Task<TResponse> SendAsync<TResponse>(
        IUseCase<TResponse> useCase,
        CancellationToken cancellationToken = default)
        where TResponse : IResult
    {
        ArgumentNullException.ThrowIfNull(useCase);

        var useCaseType = useCase.GetType();
        if (!registry.TryGet(useCaseType, out var invoker))
            throw new InvalidOperationException(
                $"No handler is registered for use case '{useCaseType.FullName}'. " +
                "Register its handler through AddDsrApplication(configuration, assemblies), " +
                "passing the assembly that contains the use case and its IUseCaseHandler. " +
                "Handlers registered by hand outside that scan are not dispatched.");

        if (invoker is not UseCaseInvoker<TResponse> typed)
            throw new InvalidOperationException(
                $"Use case '{useCaseType.FullName}' was registered with a different response type " +
                $"than the requested '{typeof(TResponse).FullName}'.");

        return typed.InvokeAsync(useCase, services, cancellationToken);
    }
}
