namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;

/// <summary>
/// Frozen, value-semantic record of the resolved NATS transport capabilities
/// along the three dimensions the provider enforces at Phase 2:
/// <see cref="Durability"/>, <see cref="RetrySupport"/>, and
/// <see cref="OrderingGuarantee"/>.
/// </summary>
/// <remarks>
/// <para>
/// Contract (Macro Plan vNext+3 §1.Capability Model, Micro Plan vNext+6 Step 8):
/// <list type="bullet">
///   <item><description>Resolved once at Phase 2 by <c>NatsCapabilityResolver</c> and <strong>frozen</strong> thereafter.</description></item>
///   <item><description>Used ONLY by startup components (<c>NatsCapabilityValidator</c>, <c>NatsBindingMaterializer</c>).</description></item>
///   <item><description>MUST NOT be consumed by any hot-path file under <c>Bus/</c>, <c>Subscriptions/</c>, or <c>Connection/</c>. Runtime branching on capability values is a design error.</description></item>
///   <item><description>Materialized into pre-bound artifacts on <c>NatsTransportBindings</c>; hot paths consume those artifacts, never this type.</description></item>
/// </list>
/// </para>
/// <para>
/// The record shape provides value-semantic equality and an immutable-by-
/// construction guarantee (init-only positional properties). No mutator
/// exists at any visibility.
/// </para>
/// </remarks>
/// <param name="Durability">Whether the bound transport persists messages across broker restarts.</param>
/// <param name="RetrySupport">Whether the bound transport provides server-driven redelivery.</param>
/// <param name="OrderingGuarantee">The strongest per-consumer ordering the bound transport can offer.</param>
internal sealed record NatsCapabilitySet(
    Durability Durability,
    RetrySupport RetrySupport,
    OrderingGuarantee OrderingGuarantee);

/// <summary>
/// Durability dimension. Characterizes whether the bound transport survives
/// broker restarts for messages in flight.
/// </summary>
internal enum Durability
{
    /// <summary>Core NATS — messages are not persisted; subscribers must be connected to receive.</summary>
    None,

    /// <summary>JetStream — messages persist in a stream until acked by a durable consumer.</summary>
    Persistent,
}

/// <summary>
/// Retry-support dimension. Characterizes whether the transport itself
/// schedules redelivery after a negative acknowledgement.
/// </summary>
internal enum RetrySupport
{
    /// <summary>Core NATS — no server-driven retry; retry is purely client-side or via the consumer pipeline.</summary>
    None,

    /// <summary>JetStream — server-driven redelivery via <c>nak</c> / ack-wait expiration, bounded by <c>MaxDeliver</c>.</summary>
    ServerDriven,
}

/// <summary>
/// Ordering dimension. Characterizes the strongest per-consumer ordering
/// guarantee the bound transport can offer.
/// </summary>
internal enum OrderingGuarantee
{
    /// <summary>Core NATS queue-group fan-out — no ordering guarantee across consumers; arrival order is best-effort.</summary>
    None,

    /// <summary>JetStream ordered consumer — strict per-subject order per consumer instance.</summary>
    PerSubjectPerConsumer,
}
