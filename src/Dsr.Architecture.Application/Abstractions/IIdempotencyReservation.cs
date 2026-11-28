using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Single in-flight reservation for an idempotency key. The reservation's
/// completion MUST occur within the same transaction as the aggregate write.
/// Holds a V2 <see cref="IResult"/>.
/// </summary>
public interface IIdempotencyReservation : IAsyncDisposable
{
    string Key { get; }

    /// <summary>True when this caller created the row and must execute the handler.</summary>
    bool IsOwner { get; }

    /// <summary>The previously-committed outcome. Non-null iff <see cref="IsOwner"/> is false.</summary>
    IResult? Existing { get; }

    /// <summary>Writes the final outcome atomically on the owning transaction.</summary>
    Task CompleteAsync(IResult result, CancellationToken cancellationToken = default);
}
