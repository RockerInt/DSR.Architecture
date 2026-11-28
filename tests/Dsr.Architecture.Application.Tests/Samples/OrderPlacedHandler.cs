using Microsoft.Extensions.Logging;
using Dsr.Architecture.Application.Messaging;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Samples;

/// <summary>
/// THE ONLY legal shape for inbound integration-event handling in V3.
/// No IMessageHandler&lt;T&gt; surface — handlers implement
/// IIntegrationEventHandler&lt;TMessage&gt; (which is a MediatR
/// IRequestHandler&lt;MessageEnvelope&lt;TMessage&gt;, Result&lt;MessageDispatchResult&gt;&gt;).
/// </summary>
public sealed class OrderPlacedHandler(ILogger<OrderPlacedHandler> logger)
    : IIntegrationEventHandler<OrderPlaced>
{
    public async Task<Outcome<MessageDispatchResult>> Handle(
        MessageEnvelope<OrderPlaced> envelope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        logger.LogInformation(
            "Processing OrderPlaced id={OrderId} message={MessageId} attempt={Attempt}",
            envelope.Message.OrderId,
            envelope.Context.MessageId,
            envelope.Context.DeliveryAttempt);

        // Apply side-effects via repositories — all inside the ambient UoW
        // opened by TransactionBehavior.
        await Task.CompletedTask.ConfigureAwait(false);

        return Outcome<MessageDispatchResult>.Success(MessageDispatchResult.Ok());
    }
}
