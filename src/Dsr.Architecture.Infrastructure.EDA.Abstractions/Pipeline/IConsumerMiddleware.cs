using System.Diagnostics.CodeAnalysis;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Pipeline;

/// <summary>
/// One link in the consumer pipeline chain. Implementations MUST call
/// <paramref name="next"/> exactly once unless they intentionally
/// short-circuit. Operates on the non-generic transport
/// <see cref="EventEnvelope"/>.
/// </summary>
public interface IConsumerMiddleware
{
    [SuppressMessage("Naming", "CA1716:Identifiers should not match keywords",
        Justification = "'next' is the universally recognised middleware parameter name.")]
    Task<Outcome> InvokeAsync(
        EventEnvelope envelope,
        ConsumerContext context,
        ConsumerDelegate next,
        CancellationToken cancellationToken);
}
