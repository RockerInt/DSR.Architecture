using MediatR;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Samples;

public sealed class GetOrderByIdHandler : IRequestHandler<GetOrderById, Outcome<OrderDto>>
{
    public Task<Outcome<OrderDto>> Handle(GetOrderById request, CancellationToken cancellationToken)
    {
        // Read-only path — IReadRepository + ISpecification in real consumers.
        var dto = new OrderDto(request.OrderId, "SKU-123", 1);
        return Task.FromResult(Outcome<OrderDto>.Success(dto));
    }
}
