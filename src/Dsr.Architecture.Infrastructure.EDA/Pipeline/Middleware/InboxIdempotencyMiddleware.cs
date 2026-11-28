using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Inbox;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Pipeline;
using Dsr.Architecture.Infrastructure.EDA.Telemetry;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Pipeline.Middleware;

/// <summary>
/// Layer-3 idempotency: turns at-least-once delivery into effective
/// exactly-once handler invocation per <c>(consumer, messageId)</c>.
/// On duplicate: short-circuit to success (host acks, handler skipped).
/// On inbox-down: fail-closed — return Unavailable so the host nacks +
/// requeues; never silently invoke the handler when dedup state is uncertain.
/// </summary>
internal sealed class InboxIdempotencyMiddleware(IInboxStore inboxStore) : IConsumerMiddleware
{
    private readonly IInboxStore _inboxStore = inboxStore
        ?? throw new ArgumentNullException(nameof(inboxStore));

    public async Task<Outcome> InvokeAsync(
        EventEnvelope envelope,
        ConsumerContext context,
        ConsumerDelegate next,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var dedup = await _inboxStore
            .TryRecordProcessedAsync(envelope.Headers.MessageId, context.ConsumerName, cancellationToken)
            .ConfigureAwait(false);

        if (!dedup.IsSuccess)
        {
            var dedupErrorCount = dedup.Errors?.Count ?? 0;
            var reason = dedupErrorCount > 0 ? dedup.Errors![0].Message : "inbox unavailable";
            return Outcome.Failure(new Error(
                ErrorCatalog.PersistenceTransient,
                ErrorCategory.Unavailable,
                $"Inbox unavailable for consumer '{context.ConsumerName}', message {envelope.Headers.MessageId}: {reason}"));
        }

        if (dedup.Value != true)
        {
            EdaMeters.InboxDedupHits.Add(1,
                new KeyValuePair<string, object?>("topic", envelope.Headers.Topic),
                new KeyValuePair<string, object?>("consumer", context.ConsumerName));
            return Outcome.Success();
        }

        return await next(envelope, context, cancellationToken).ConfigureAwait(false);
    }
}
