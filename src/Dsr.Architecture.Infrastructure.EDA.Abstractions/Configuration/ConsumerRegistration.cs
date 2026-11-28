using Dsr.Architecture.Infrastructure.EDA.Abstractions.Pipeline;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;

/// <summary>
/// One declared consumer binding produced by
/// <c>IEdaBuilder.MapConsumer&lt;TEvent, TConsumer&gt;</c> and consumed by
/// the provider's <c>IConsumerHost</c> at startup. Carries the routing
/// metadata (<see cref="Topic"/>, <see cref="MessageType"/>) plus the typed
/// CLR identifiers and a pipeline factory whose returned
/// <see cref="ConsumerDelegate"/> deserializes the binary envelope into
/// <see cref="EventType"/> and invokes the registered
/// <see cref="ConsumerType"/>.
/// </summary>
/// <param name="ConsumerName">Logical consumer name; used for inbox dedup keys, telemetry tags, and host-side worker identity.</param>
/// <param name="Topic">Resolved transport topic the host worker subscribes to.</param>
/// <param name="MessageType">Stable URN of the event this consumer handles; matches <c>Headers.MessageType</c>.</param>
/// <param name="EventType">CLR type implementing <c>IIntegrationEvent</c> that the terminal deserializes into.</param>
/// <param name="ConsumerType">CLR type implementing <c>IEventConsumer&lt;TEvent&gt;</c> that handles the typed event.</param>
/// <param name="PipelineFactory">Factory invoked once per envelope by the host with the per-envelope scope's <c>IServiceProvider</c>; returns the composed middleware chain ending in the typed terminal.</param>
public sealed record ConsumerRegistration(
    string ConsumerName,
    string Topic,
    string MessageType,
    Type EventType,
    Type ConsumerType,
    Func<IServiceProvider, ConsumerDelegate> PipelineFactory)
{
    /// <summary>
    /// Composition-time description of the middleware chain in
    /// outer-to-inner execution order, terminating with the typed
    /// deserialize+invoke step. Snapshot of the pipeline shape resolved
    /// from the configured <c>EdaConsumerPipelineOptions</c> at
    /// <c>MapConsumer</c> time. Intended for ops/health-endpoint
    /// introspection; not consulted on the hot path. Empty when the
    /// registration was constructed externally without composition-time
    /// shape resolution.
    /// </summary>
    public IReadOnlyList<string> PipelineShape { get; init; } = [];
}
