using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;

/// <summary>
/// Abstract base for provider transport registrations. Each provider
/// package (Kafka, RabbitMQ, Azure Service Bus, In-Memory, …) ships a
/// concrete subclass that translates its options into DI registrations
/// against the <see cref="IEdaBuilder.Services"/> collection inside
/// <see cref="Build"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Provider adapter contract.</b> A subclass MUST register, at
/// minimum, the following services against <c>builder.Services</c>:
/// </para>
/// <list type="number">
///   <item><description>
///     <see cref="IEventPublisher"/> — concrete implementation that
///     sends an <see cref="Contracts.EventEnvelope"/> to the native
///     broker. The publisher receives the canonical binary envelope
///     and MUST send <c>envelope.Body</c> bytes verbatim (no
///     re-serialization). Lifetime: typically singleton; use scoped
///     only if the provider's native producer is scope-bound.
///   </description></item>
///   <item><description>
///     <see cref="IConsumerHost"/> — typically also registered as
///     <c>Microsoft.Extensions.Hosting.IHostedService</c> via the
///     same singleton instance so the .NET host auto-manages its
///     lifecycle. The host MUST consume <see cref="IConsumerRegistry"/>
///     to discover bindings, create a per-envelope scope via
///     <c>IServiceScopeFactory</c>, invoke
///     <c>ConsumerRegistration.PipelineFactory(scopedSp)</c> to obtain
///     the typed pipeline, and call
///     <c>IConsumerDispositionResolver.Resolve(envelope, result)</c>
///     to translate the pipeline outcome into the provider's native
///     ack / nack / DLQ-publish primitive.
///   </description></item>
/// </list>
/// <para>
/// <b>Provider adapter contract — recommended additions.</b>
/// </para>
/// <list type="bullet">
///   <item><description>
///     Provider-specific options class registered via
///     <c>builder.Services.AddOptions&lt;TProviderOptions&gt;</c> so
///     callers can configure broker connection strings, consumer
///     groups, etc. via the standard Options pattern.
///   </description></item>
///   <item><description>
///     Provider-specific health checks via
///     <c>Microsoft.Extensions.Diagnostics.HealthChecks</c>.
///   </description></item>
///   <item><description>
///     Emit telemetry on <c>Telemetry.EdaMeters</c> + <c>EdaActivitySource</c>
///     (in the EDA core package) so consumer/dispatcher dashboards
///     work uniformly across providers. The provider package may
///     reference the EDA core package for this purpose; otherwise
///     keep dependencies on Abstractions only.
///   </description></item>
/// </list>
/// <para>
/// <b>Provider adapter contract — invariants.</b>
/// </para>
/// <list type="bullet">
///   <item><description>
///     The publisher MUST NOT mutate the <see cref="Contracts.EnvelopeHeaders"/>
///     record (it is wire-format and immutable by design). Provider-
///     specific metadata that needs to round-trip on the broker
///     must be carried in <see cref="Contracts.EnvelopeHeaders.Extensions"/>
///     or in broker-native headers populated by the publisher and
///     consumed by the host.
///   </description></item>
///   <item><description>
///     The host MUST honor the
///     <see cref="ConsumerRegistration.PipelineFactory"/> contract:
///     create a fresh <c>IServiceScope</c> per envelope, invoke the
///     factory with that scope's <see cref="IServiceProvider"/>, and
///     dispose the scope after the pipeline returns. Reusing scopes
///     across envelopes breaks the scoped-middleware lifetime
///     contract (e.g., <c>IInboxStore</c>'s per-envelope state).
///   </description></item>
///   <item><description>
///     The host MUST translate the
///     <see cref="ConsumerDisposition"/> returned by
///     <see cref="IConsumerDispositionResolver"/> into the broker's
///     native primitive. Mappings: <c>Ack</c> → commit/ack,
///     <c>Retry</c> → nack-with-redelivery / no-commit,
///     <c>DeadLetter</c> → publish-to-DLQ + ack-original.
///   </description></item>
/// </list>
/// </remarks>
public abstract class EdaTransportBuilder
{
    /// <summary>
    /// Stable provider identifier (e.g. "kafka", "rabbitmq", "inmemory",
    /// "azureservicebus"). Surfaces in <see cref="IConsumerHost.ProviderName"/>
    /// and is consumed by ops dashboards / health endpoints to
    /// distinguish per-provider behaviour.
    /// </summary>
    public abstract string ProviderName { get; }

    /// <summary>
    /// Performs the provider's DI wiring against <paramref name="builder"/>.
    /// Invoked by <see cref="IEdaBuilder.AddTransport{TTransport}"/> after
    /// the caller's configurator has populated this instance. See the
    /// <see cref="EdaTransportBuilder"/> remarks for the minimum
    /// required registrations.
    /// </summary>
    protected internal abstract void Build(IEdaBuilder builder);
}
