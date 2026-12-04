using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.UseCases;

/// <summary>
/// Handles one use case type. Exactly one handler must exist per use case
/// type in the assemblies passed to <c>AddDsrApplication</c>; registration
/// fails at startup otherwise.
/// </summary>
/// <typeparam name="TUseCase">The use case type handled.</typeparam>
/// <typeparam name="TResponse">The response type produced.</typeparam>
public interface IUseCaseHandler<TUseCase, TResponse>
    where TUseCase : IUseCase<TResponse>
    where TResponse : IResult
{
    /// <summary>Handles <paramref name="useCase"/>.</summary>
    /// <param name="useCase">The use case to handle.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The handler response.</returns>
    Task<TResponse> HandleAsync(TUseCase useCase, CancellationToken cancellationToken);
}
