using MediatR;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.UseCases;

/// <summary>
/// Marker base for every use case. Responses are V2
/// <see cref="IResult"/> values.
/// </summary>
public interface IUseCase<out TResponse> : IRequest<TResponse>
    where TResponse : IResult;
