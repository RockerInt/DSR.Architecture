using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

namespace Dsr.Architecture.Application.Messaging;

public interface IMessageContext
{
    string          MessageId       { get; }
    string          CorrelationId   { get; }
    EnvelopeHeaders Headers         { get; }
    int             DeliveryAttempt { get; }
}
