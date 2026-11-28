using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;

/// <summary>
/// Factory producing a concrete <see cref="IEventPublisher"/> for a single
/// <see cref="PublishMappingDeclaration"/>. Invoked by
/// <see cref="NatsBindingMaterializer"/> exactly once per declaration at
/// Phase 2. Concrete implementations (Steps 18–19) branch internally on
/// <see cref="NatsTransportMode"/> to select between core NATS and
/// JetStream publisher types; that branching is legitimate Phase 2 work
/// and is not a hot-path capability lookup.
/// </summary>
internal interface IPublisherFactory
{
    /// <summary>Produces the bound publisher for <paramref name="declaration"/>. MUST NOT return <see langword="null"/>.</summary>
    IEventPublisher Create(
        PublishMappingDeclaration declaration,
        NatsTransportMode mode,
        NatsConnectionDescriptor descriptor);
}
