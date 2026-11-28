using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;

/// <summary>
/// Declared publish mapping — a single entry in the closed publish-side key
/// space materialized at Phase 2 by <see cref="NatsBindingMaterializer"/>.
/// Consumed by <see cref="IPublisherFactory"/> to produce the bound
/// <c>IEventPublisher</c> instance stored in <see cref="NatsTransportBindings"/>.
/// </summary>
/// <remarks>
/// Immutable value record. Aggregated from user-facing registration calls
/// upstream of Phase 2; supplied to the materializer as a fully-materialized
/// collection. The materializer does not reach back into DI to discover
/// additional declarations.
/// </remarks>
/// <param name="Key">Unique mapping id within the publish key space (e.g. event-type URN).</param>
/// <param name="Subject">NATS subject to publish on. Must satisfy the subject-rule contract when validated by the enforcer.</param>
/// <param name="Intent">Declared intent reconciled against the capability set at Step 10.</param>
internal sealed record PublishMappingDeclaration(
    string Key,
    string Subject,
    NatsDeclaredIntent Intent);
