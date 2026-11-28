using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Samples;

public sealed record OrderDto(Guid Id, string Sku, int Quantity);

public sealed record GetOrderById(Guid OrderId) : IQuery<Outcome<OrderDto>>;
