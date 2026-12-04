using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Messaging;

/// <summary>
/// Internal command adapter for inbound integration events. Produced by the
/// consumer dispatcher and routed through <c>IUseCaseDispatcher.SendAsync</c>. Flows
/// through every pipeline behavior — validation, authorization, logging,
/// metrics, exception handling, idempotency, transaction, domain event
/// dispatch — identical to an HTTP-originated command.
/// </summary>
public sealed record MessageEnvelope<TMessage>(
    TMessage        Message,
    IMessageContext Context)
    : ICommand<Outcome<MessageDispatchResult>>,
      IIdempotentCommand
    where TMessage : IIntegrationEvent
{
    public string    IdempotencyKey => Context.MessageId;
    public TimeSpan? IdempotencyTtl => TimeSpan.FromDays(7);
}
