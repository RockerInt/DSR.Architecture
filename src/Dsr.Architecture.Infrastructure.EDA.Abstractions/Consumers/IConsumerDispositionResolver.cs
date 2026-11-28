using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;

/// <summary>
/// Maps a pipeline <see cref="Outcome"/> (post-RetryClassifier) into a
/// transport-agnostic <see cref="ConsumerDisposition"/>.
/// </summary>
public interface IConsumerDispositionResolver
{
    ConsumerDisposition Resolve(EventEnvelope envelope, Outcome outcome);
}
