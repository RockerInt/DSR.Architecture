using MediatR;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Samples;

public sealed class CreateOrderHandler : IRequestHandler<CreateOrder, Outcome<Guid>>
{
    public Task<Outcome<Guid>> Handle(CreateOrder request, CancellationToken cancellationToken)
    {
        // In a real consumer: load aggregate via repository, mutate, persist
        // — all inside the ambient ITransactionalUnitOfWork opened by
        // TransactionBehavior. Repositories raise domain events via the
        // collector; the outbox writer persists them atomically.
        var orderId = Guid.CreateVersion7();
        return Task.FromResult(Outcome<Guid>.Success(orderId));
    }
}
