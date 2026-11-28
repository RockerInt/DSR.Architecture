namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Atomic reserve-or-observe for an idempotency key. Implementations MUST
/// use a single round-trip upsert-with-unique-constraint. No GetAsync. No
/// SaveAsync. No TOCTOU window.
/// </summary>
/// <remarks>
/// In-flight concurrency: if a row exists but has not been completed (another
/// request owns it), implementations MUST throw
/// <see cref="Persistence.Abstractions.Exceptions.ConcurrencyConflictException"/>.
/// Callers (the pipeline) map that to a bounded jittered retry.
/// </remarks>
public interface IIdempotencyStore
{
    Task<IIdempotencyReservation> TryBeginAsync(
        string key,
        TimeSpan? ttl,
        CancellationToken cancellationToken = default);
}
