namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;

/// <summary>
/// Lifecycle surface of a single pre-bound NATS subscription. Concrete
/// implementations (Steps 20–21) are produced by <c>NatsBindingMaterializer</c>
/// at Phase 2 and invoked by the subscription host at startup / shutdown.
/// Runtime hot-path code (under <c>Bus/</c>, <c>Subscriptions/</c>) consumes
/// only instances of this type — never <c>NatsCapabilitySet</c>.
/// </summary>
/// <remarks>
/// Capability is embedded in the concrete instance identity: a core-NATS
/// subscription and a JetStream subscription both implement this interface
/// but have different types. Hot-path code does not inspect the concrete
/// type; it invokes the lifecycle methods uniformly.
/// </remarks>
internal interface IBoundSubscription
{
    /// <summary>Begin consuming messages. Idempotent across repeat calls.</summary>
    Task StartAsync(CancellationToken cancellationToken);

    /// <summary>Stop accepting new messages and flush in-flight work; preserves the underlying transport state for a clean stop.</summary>
    Task DrainAsync(CancellationToken cancellationToken);

    /// <summary>Release all transport resources. Safe to call after <see cref="DrainAsync"/>.</summary>
    Task StopAsync(CancellationToken cancellationToken);
}
