using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.UseCases;

/// <summary>
/// Marker base for every use case. Responses are V2
/// <see cref="IResult"/> values. A use case is dispatched through
/// <see cref="IUseCaseDispatcher"/> and handled by exactly one
/// <see cref="IUseCaseHandler{TUseCase, TResponse}"/>.
/// </summary>
/// <typeparam name="TResponse">The response type produced by the handler.</typeparam>
public interface IUseCase<out TResponse>
    where TResponse : IResult;
