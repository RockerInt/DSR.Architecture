using System.Diagnostics.CodeAnalysis;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Pipeline;

/// <summary>
/// Pre-composed consumer pipeline call. Built once at startup by the EDA
/// core; provider hosts invoke this delegate per message. Always returns an
/// <see cref="Outcome"/>; never throws on expected failure modes.
/// </summary>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix",
    Justification = "Mirrors ASP.NET Core's RequestDelegate naming convention.")]
public delegate Task<Outcome> ConsumerDelegate(
    EventEnvelope envelope,
    ConsumerContext context,
    CancellationToken cancellationToken);
