using System.Threading.Channels;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.InMemory;

/// <summary>
/// <see cref="IEventPublisher"/> backed by <see cref="InMemoryBroker"/>.
/// Maps cancellation and channel-closed conditions onto an
/// <see cref="ErrorCategory.Unavailable"/> outcome so the dispatcher's retry
/// policy applies.
/// </summary>
internal sealed class InMemoryPublisher(InMemoryBroker broker) : IEventPublisher
{
    private readonly InMemoryBroker _broker = broker
        ?? throw new ArgumentNullException(nameof(broker));

    public async Task<Outcome> PublishAsync(
        EventEnvelope envelope,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        try
        {
            await _broker.WriterFor(envelope.Headers.Topic)
                .WriteAsync(envelope, cancellationToken)
                .ConfigureAwait(false);
            return Outcome.Success();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.PersistenceTransient,
                ErrorCategory.Unavailable,
                "In-memory publish cancelled."));
        }
        catch (ChannelClosedException ex)
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.PersistenceTransient,
                ErrorCategory.Unavailable,
                $"In-memory channel closed: {ex.Message}",
                ex));
        }
    }

    public async Task<Outcome> PublishBatchAsync(
        IReadOnlyCollection<EventEnvelope> envelopes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);
        if (envelopes.Count == 0) return Outcome.Success();

        var index = 0;
        foreach (var envelope in envelopes)
        {
            if (envelope is null)
            {
                return Outcome.Failure(new Error(
                    ErrorCatalog.ValidationFailed,
                    ErrorCategory.Validation,
                    $"envelopes[{index}]: batch contains a null envelope."));
            }

            var outcome = await PublishAsync(envelope, cancellationToken).ConfigureAwait(false);
            if (!outcome.IsSuccess) return outcome;

            index++;
        }
        return Outcome.Success();
    }
}
