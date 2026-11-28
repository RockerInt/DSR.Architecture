using FluentValidation;
using MediatR;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace GreenfieldOutcomeService.Orders;

/// <summary>Query with a single validated input.</summary>
public sealed record GetOrderById(string OrderId) : IQuery<Outcome<OrderDto>>;

public sealed record OrderDto(string OrderId, string CustomerId, int Quantity);

public sealed class GetOrderByIdValidator : AbstractValidator<GetOrderById>
{
    public GetOrderByIdValidator()
    {
        RuleFor(x => x.OrderId)
            .NotEmpty()
            .WithMessage("OrderId: must not be empty");
    }
}

/// <summary>
/// Toy handler — returns a canned order for most ids; returns a
/// NotFound outcome for id "missing"; throws for id "boom" to exercise
/// ExceptionHandlingBehavior.
/// </summary>
public sealed class GetOrderByIdHandler : IRequestHandler<GetOrderById, Outcome<OrderDto>>
{
    public Task<Outcome<OrderDto>> Handle(GetOrderById request, CancellationToken cancellationToken)
    {
        if (request.OrderId == "missing")
            return Task.FromResult(Outcome<OrderDto>.Failure(
                new Error(ErrorCatalog.ResourceNotFound, ErrorCategory.NotFound, "order does not exist")));

        if (request.OrderId == "boom")
            throw new InvalidOperationException("synthetic handler failure");

        var dto = new OrderDto(request.OrderId, "cust-1", 1);
        return Task.FromResult(Outcome<OrderDto>.Success(dto));
    }
}
