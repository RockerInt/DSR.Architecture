using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Messaging;

/// <summary>
/// Marker alias for the only allowed integration-event handler shape.
/// Consumers implement this instead of <c>IMessageHandler&lt;T&gt;</c>
/// (which does not exist in this framework).
/// </summary>
public interface IIntegrationEventHandler<TMessage>
    : IUseCaseHandler<MessageEnvelope<TMessage>, Outcome<MessageDispatchResult>>
    where TMessage : IIntegrationEvent;
