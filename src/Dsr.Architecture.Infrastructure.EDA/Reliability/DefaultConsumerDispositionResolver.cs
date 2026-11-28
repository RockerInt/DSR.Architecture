using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Reliability;

/// <summary>
/// Default <see cref="IConsumerDispositionResolver"/>. Consults the
/// registered <see cref="IPoisonClassifier"/> to decide between
/// <see cref="ConsumerDisposition.DeadLetter"/> and
/// <see cref="ConsumerDisposition.Retry"/>; success short-circuits to
/// <see cref="ConsumerDisposition.Ack"/>.
/// </summary>
internal sealed class DefaultConsumerDispositionResolver(
    IPoisonClassifier poisonClassifier) : IConsumerDispositionResolver
{
    private readonly IPoisonClassifier _poisonClassifier = poisonClassifier
        ?? throw new ArgumentNullException(nameof(poisonClassifier));

    public ConsumerDisposition Resolve(EventEnvelope envelope, Outcome outcome)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        if (outcome.IsSuccess)
            return ConsumerDisposition.Ack;

        var verdict = _poisonClassifier.Classify(envelope, exception: null, outcome);
        return verdict.IsPoison ? ConsumerDisposition.DeadLetter : ConsumerDisposition.Retry;
    }
}
