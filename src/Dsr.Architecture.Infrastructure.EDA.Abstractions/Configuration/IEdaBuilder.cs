using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Inbox;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Routing;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Serialization;
using Microsoft.Extensions.DependencyInjection;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;

/// <summary>
/// Composition-root fluent API for a single EDA bus. Returned by
/// <c>AddEda(name, b => ...)</c>. Verb grammar mirrors ASP.NET Core:
/// <c>Use*</c> = singletons, <c>Add*</c> = collections, <c>Map*</c> =
/// declarations, <c>Configure*</c> = option mutation.
/// </summary>
/// <remarks>
/// <para>
/// Internal grouping (used as the seam for the future V2 split):
/// </para>
/// <list type="bullet">
///   <item><description><b>Core</b> — <see cref="BusName"/>, <see cref="Services"/>.</description></item>
///   <item><description><b>Serialization</b> — <see cref="UseSerializer{TSerializer}"/>.</description></item>
///   <item><description><b>Routing / Mapping</b> — <see cref="UseTopicResolver{TResolver}"/>, <see cref="MapEvent{TEvent}"/>.</description></item>
///   <item><description><b>Pipeline</b> — <see cref="ConfigureConsumerPipeline"/>.</description></item>
///   <item><description><b>Transport</b> — <see cref="AddTransport{TTransport}"/>.</description></item>
///   <item><description><b>Persistence (outbox / inbox)</b> — <see cref="AddOutbox{TOutboxStore}"/>, <see cref="AddInbox{TInboxStore}"/>.</description></item>
///   <item><description><b>Consumers</b> — <see cref="MapConsumer{TEvent, TConsumer}"/>.</description></item>
/// </list>
/// <para>
/// V2 will split these concerns into per-area builders (e.g.
/// <c>IEdaTransportRegistration</c>, <c>IEdaPipelineRegistration</c>,
/// <c>IEdaPersistenceRegistration</c>) accessed via accessor properties on
/// <c>IEdaBuilder</c>. The split is non-breaking: today's surface stays;
/// the new accessors are additive. Do not add new top-level methods here
/// without an accompanying entry in the future split plan.
/// </para>
/// </remarks>
public interface IEdaBuilder
{
    // ── Core ──────────────────────────────────────────────────────────────

    /// <summary>Bus name passed to <c>AddEda(name, ...)</c>.</summary>
    string BusName { get; }

    /// <summary>Underlying service collection; providers wire their DI here.</summary>
    IServiceCollection Services { get; }

    // ── Serialization ─────────────────────────────────────────────────────

    /// <summary>Registers <typeparamref name="TSerializer"/> as the default serializer.</summary>
    IEdaBuilder UseSerializer<TSerializer>()
        where TSerializer : class, IEventSerializer;

    // ── Routing / Mapping ─────────────────────────────────────────────────

    /// <summary>Replaces the default URN-to-topic resolver.</summary>
    IEdaBuilder UseTopicResolver<TResolver>()
        where TResolver : class, ITopicResolver;

    /// <summary>Declares an integration event and (optionally) its mapping overrides.</summary>
    IEdaBuilder MapEvent<TEvent>(Action<EventMappingBuilder<TEvent>>? configure = null)
        where TEvent : IIntegrationEvent;

    // ── Pipeline ──────────────────────────────────────────────────────────

    /// <summary>Mutates the consumer pipeline middleware toggles.</summary>
    IEdaBuilder ConfigureConsumerPipeline(Action<EdaConsumerPipelineOptions> configure);

    // ── Transport ─────────────────────────────────────────────────────────

    /// <summary>Wires a transport provider via its <see cref="EdaTransportBuilder"/> subclass.</summary>
    IEdaBuilder AddTransport<TTransport>(Action<TTransport> configure)
        where TTransport : EdaTransportBuilder, new();

    // ── Persistence (outbox / inbox) ──────────────────────────────────────

    /// <summary>Registers <typeparamref name="TOutboxStore"/> as <see cref="IOutboxStore"/>.</summary>
    IEdaBuilder AddOutbox<TOutboxStore>()
        where TOutboxStore : class, IOutboxStore;

    /// <summary>Registers <typeparamref name="TInboxStore"/> as <see cref="IInboxStore"/>.</summary>
    IEdaBuilder AddInbox<TInboxStore>()
        where TInboxStore : class, IInboxStore;

    // ── Consumers ─────────────────────────────────────────────────────────

    /// <summary>Maps a typed consumer to an integration event.</summary>
    IEdaBuilder MapConsumer<TEvent, TConsumer>(Action<ConsumerMappingBuilder>? configure = null)
        where TEvent : IIntegrationEvent
        where TConsumer : class, IEventConsumer<TEvent>;
}
