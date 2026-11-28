using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.UseCases;

/// <summary>
/// Query marker — bypasses command-only behaviors (Idempotency,
/// Transaction, DomainEventDispatch). A query that writes is a bug.
/// </summary>
public interface IQuery<out TResponse> : IUseCase<TResponse>
    where TResponse : IResult;
