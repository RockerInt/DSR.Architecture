using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Samples;

public sealed record CreateOrder(
    Guid   CustomerId,
    string Sku,
    int    Quantity,
    string IdempotencyKey)
    : ICommand<Outcome<Guid>>, IIdempotentCommand
{
    public TimeSpan? IdempotencyTtl => TimeSpan.FromHours(1);
}
