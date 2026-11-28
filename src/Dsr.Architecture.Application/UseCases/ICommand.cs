using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.UseCases;

/// <summary>
/// Command marker — routes through the command-only behaviors
/// (Idempotency, Transaction, DomainEventDispatch) in addition to the
/// use-case-wide pipeline.
/// </summary>
public interface ICommand<out TResponse> : IUseCase<TResponse>
    where TResponse : IResult;
