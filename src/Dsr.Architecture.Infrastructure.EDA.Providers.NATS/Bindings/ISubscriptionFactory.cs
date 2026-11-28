using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;

/// <summary>
/// Factory producing a concrete <see cref="IBoundSubscription"/> for a single
/// <see cref="SubscriptionDeclaration"/>. Invoked by
/// <see cref="NatsBindingMaterializer"/> exactly once per declaration at
/// Phase 2. Concrete implementations (Steps 20–21) branch internally on
/// <see cref="NatsTransportMode"/> to select between core-NATS queue-group
/// subscriptions and JetStream durable consumers.
/// </summary>
internal interface ISubscriptionFactory
{
    /// <summary>Produces the bound subscription for <paramref name="declaration"/>. MUST NOT return <see langword="null"/>.</summary>
    IBoundSubscription Create(
        SubscriptionDeclaration declaration,
        NatsTransportMode mode,
        NatsConnectionDescriptor descriptor);
}
