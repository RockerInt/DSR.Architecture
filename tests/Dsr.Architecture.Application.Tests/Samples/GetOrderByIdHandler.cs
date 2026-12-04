using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Samples;

public sealed class GetOrderByIdHandler : IUseCaseHandler<GetOrderById, Outcome<OrderDto>>
{
    public Task<Outcome<OrderDto>> HandleAsync(GetOrderById useCase, CancellationToken cancellationToken)
    {
        // Read-only path — IReadRepository + ISpecification in real consumers.
        var dto = new OrderDto(useCase.OrderId, "SKU-123", 1);
        return Task.FromResult(Outcome<OrderDto>.Success(dto));
    }
}
