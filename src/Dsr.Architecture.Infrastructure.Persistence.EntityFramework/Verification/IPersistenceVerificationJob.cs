namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Verification;

/// <summary>
/// Marker interface for a single, focused persistence verification job.
/// Each implementation checks one aspect of the persistence layer's health.
/// Jobs are discovered automatically by <see cref="PersistenceVerificationHostedService"/>
/// when registered in DI.
/// </summary>
public interface IPersistenceVerificationJob
{
    /// <summary>A short human-readable name used in logs and metrics.</summary>
    string Name { get; }

    /// <summary>How often this job should run.</summary>
    TimeSpan Interval { get; }

    /// <summary>
    /// Executes the verification check.
    /// Implementations must be read-only and must not affect production write paths.
    /// </summary>
    Task ExecuteAsync(CancellationToken ct);
}
