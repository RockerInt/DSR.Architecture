// Dsr.Architecture.Infrastructure.Caching/Abstractions/RetryOutcome.cs
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Outcome of a retry attempt.
/// Replaces boolean success parameter for call-site clarity.
/// </summary>
public enum RetryOutcome
{
    /// <summary>
    /// The retry attempt failed.
    /// </summary>
    Failed = 0,

    /// <summary>
    /// The retry attempt succeeded.
    /// </summary>
    Succeeded = 1
}
