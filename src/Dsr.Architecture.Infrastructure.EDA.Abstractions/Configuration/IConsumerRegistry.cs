namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;

/// <summary>
/// Read-only enumeration of <see cref="ConsumerRegistration"/> entries
/// produced at composition time by <c>IEdaBuilder.MapConsumer</c>.
/// Consumed at startup by each provider's <c>IConsumerHost</c> to decide
/// which topics to subscribe to and which pipelines to invoke per envelope.
/// </summary>
/// <remarks>
/// Single-instance per bus, registered as a singleton in DI. The host MUST
/// snapshot the collection at <c>StartAsync</c>; subsequent runtime
/// additions are not supported by the in-process providers and are
/// considered configuration errors.
/// </remarks>
public interface IConsumerRegistry
{
    /// <summary>Defensive snapshot of all declared consumer registrations.</summary>
    IReadOnlyCollection<ConsumerRegistration> Registrations { get; }
}
