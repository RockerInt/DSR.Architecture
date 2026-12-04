using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.UseCases;

/// <summary>
/// A pipeline behavior that wraps the handler of a use case. Behaviors run
/// outermost-first in registration order; each decides whether and when to
/// call <c>next</c>.
/// </summary>
/// <typeparam name="TUseCase">The use case type the behavior applies to.</typeparam>
/// <typeparam name="TResponse">The response type produced.</typeparam>
public interface IUseCaseBehavior<TUseCase, TResponse>
    where TUseCase : IUseCase<TResponse>
    where TResponse : IResult
{
    /// <summary>Runs the behavior around the rest of the pipeline.</summary>
    /// <param name="useCase">The use case being dispatched.</param>
    /// <param name="next">Continuation that runs the next behavior, or the handler; pass the cancellation token to it.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The response of the pipeline, or a short-circuit response.</returns>
    Task<TResponse> HandleAsync(
        TUseCase useCase,
        Func<CancellationToken, Task<TResponse>> next,
        CancellationToken cancellationToken);
}
