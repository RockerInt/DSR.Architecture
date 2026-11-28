using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Startup;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Subscriptions;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Infrastructure;

/// <summary>
/// Descriptor fixture shared by the end-to-end classes. Internal so that the
/// internal descriptor type never appears in a public signature.
/// </summary>
internal static class NatsE2eDescriptors
{
    public static NatsConnectionDescriptor Build(NatsOptions options)
    {
        var capabilities = NatsCapabilityResolver.Resolve(NatsTransportMode.JetStream);
        var (_, descriptor) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.JetStream, options, capabilities,
            Array.Empty<PublishMappingDeclaration>(),
            Array.Empty<SubscriptionDeclaration>(),
            new NoopPublisherFactory(),
            new NoopSubscriptionFactory());
        return descriptor;
    }

    private sealed class NoopPublisherFactory : IPublisherFactory
    {
        public Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus.IEventPublisher Create(
            PublishMappingDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no publish declarations expected in e2e fixture");
    }

    private sealed class NoopSubscriptionFactory : ISubscriptionFactory
    {
        public IBoundSubscription Create(
            SubscriptionDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no subscription declarations expected in e2e fixture");
    }
}
