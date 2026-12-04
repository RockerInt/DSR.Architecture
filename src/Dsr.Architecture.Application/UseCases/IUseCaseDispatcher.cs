using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.UseCases;

/// <summary>
/// Dispatches a use case through the behavior pipeline to its handler.
/// </summary>
public interface IUseCaseDispatcher
{
    /// <summary>Sends <paramref name="useCase"/> through the pipeline.</summary>
    /// <typeparam name="TResponse">The response type of the use case.</typeparam>
    /// <param name="useCase">The use case to dispatch.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The pipeline response.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="useCase"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// No handler was registered for the use case type through
    /// <c>AddDsrApplication(configuration, assemblies)</c> (for example the
    /// handler lives in an assembly that was not scanned, or was registered
    /// by hand). The message names the use case type and the registration call to use.
    /// </exception>
    Task<TResponse> SendAsync<TResponse>(
        IUseCase<TResponse> useCase,
        CancellationToken cancellationToken = default)
        where TResponse : IResult;
}
