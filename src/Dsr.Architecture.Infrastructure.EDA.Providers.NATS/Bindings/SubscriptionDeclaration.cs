using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;

/// <summary>
/// Declared subscription — a single entry in the closed subscription-side
/// key space materialized at Phase 2 by <see cref="NatsBindingMaterializer"/>.
/// Consumed by <see cref="ISubscriptionFactory"/> to produce the bound
/// <see cref="IBoundSubscription"/> instance stored in
/// <see cref="NatsTransportBindings"/>.
/// </summary>
/// <param name="Key">Unique subscription id within the subscription key space.</param>
/// <param name="Subject">NATS subject to subscribe on. May contain wildcards per the subject-rule contract.</param>
/// <param name="QueueGroup">Queue-group name for load-balanced fan-out (core NATS) or the equivalent JetStream durable-consumer context.</param>
/// <param name="Intent">Declared intent reconciled against the capability set at Step 10.</param>
internal sealed record SubscriptionDeclaration(
    string Key,
    string Subject,
    string QueueGroup,
    NatsDeclaredIntent Intent)
{
    /// <summary>
    /// JetStream stream name (init-only; non-positional). Required when the
    /// declaration's intent maps to a JetStream durable consumer; ignored
    /// for core-NATS subscriptions. Distinct from <see cref="Subject"/>:
    /// the subject is a NATS pattern (e.g. <c>orders.&gt;</c>); the stream
    /// is the JetStream stream identifier (e.g. <c>ORDERS</c>) under which
    /// the durable consumer is bound. Stage 5 FIX 1.
    /// </summary>
    public string? StreamName { get; init; }
}
