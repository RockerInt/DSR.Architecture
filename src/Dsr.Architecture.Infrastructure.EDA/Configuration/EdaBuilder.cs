using System.Reflection;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Inbox;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Routing;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Serialization;
using Dsr.Architecture.Infrastructure.EDA.Pipeline;
using Dsr.Architecture.Infrastructure.EDA.Pipeline.Middleware;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Dsr.Architecture.Infrastructure.EDA.Configuration;

/// <summary>
/// Concrete <see cref="IEdaBuilder"/>. Single instance per
/// <c>AddEda</c> call. Each fluent method either swaps a singleton
/// registration (<c>Use*</c>), appends a registration (<c>Add*</c>),
/// or captures a per-event/per-consumer mapping (<c>Map*</c>).
/// </summary>
/// <remarks>
/// Holds a private reference to the per-bus <see cref="EventMappingRegistry"/>
/// so <see cref="MapEvent{TEvent}"/> can populate the registry instance that
/// is also resolved by the runtime <c>ITopicResolver</c> via DI. The
/// registry is registered as both <see cref="EventMappingRegistry"/>
/// (concrete, for the builder) and <see cref="IEventMappingRegistry"/>
/// (read-only contract, for runtime consumers).
/// </remarks>
internal sealed class EdaBuilder : IEdaBuilder
{
    private readonly EventMappingRegistry _eventMappings;
    private readonly EventTypeRegistry _eventTypes;
    private readonly ConsumerRegistry _consumers;

    public EdaBuilder(
        string busName,
        IServiceCollection services,
        EventMappingRegistry eventMappings,
        EventTypeRegistry eventTypes,
        ConsumerRegistry consumers)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(busName);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(eventMappings);
        ArgumentNullException.ThrowIfNull(eventTypes);
        ArgumentNullException.ThrowIfNull(consumers);
        BusName = busName;
        Services = services;
        _eventMappings = eventMappings;
        _eventTypes = eventTypes;
        _consumers = consumers;
    }

    public string BusName { get; }

    public IServiceCollection Services { get; }

    public IEdaBuilder UseSerializer<TSerializer>()
        where TSerializer : class, IEventSerializer
    {
        Services.RemoveAll<IEventSerializer>();
        Services.AddSingleton<IEventSerializer, TSerializer>();
        return this;
    }

    public IEdaBuilder UseTopicResolver<TResolver>()
        where TResolver : class, ITopicResolver
    {
        Services.RemoveAll<ITopicResolver>();
        Services.AddSingleton<ITopicResolver, TResolver>();
        return this;
    }

    public IEdaBuilder ConfigureConsumerPipeline(Action<EdaConsumerPipelineOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        Services.Configure(configure);
        return this;
    }

    public IEdaBuilder AddTransport<TTransport>(Action<TTransport> configure)
        where TTransport : EdaTransportBuilder, new()
    {
        ArgumentNullException.ThrowIfNull(configure);
        var transport = new TTransport();
        configure(transport);
        transport.Build(this);
        return this;
    }

    public IEdaBuilder AddOutbox<TOutboxStore>()
        where TOutboxStore : class, IOutboxStore
    {
        Services.AddScoped<IOutboxStore, TOutboxStore>();
        return this;
    }

    public IEdaBuilder AddInbox<TInboxStore>()
        where TInboxStore : class, IInboxStore
    {
        Services.AddScoped<IInboxStore, TInboxStore>();
        return this;
    }

    public IEdaBuilder MapEvent<TEvent>(Action<EventMappingBuilder<TEvent>>? configure = null)
        where TEvent : IIntegrationEvent
    {
        var mapping = new EventMappingBuilder<TEvent>();
        configure?.Invoke(mapping);
        // RULE 3 — NO DEAD APIs: persist the captured mapping into the
        // shared registry so DefaultTopicResolver / EnvelopeFactory honor
        // the override at publish time.
        _eventMappings.Register(typeof(TEvent), new EventMapping(mapping.Topic, mapping.SchemaVersion));

        // Step 36: populate the bidirectional Type↔MessageType registry so
        // the consumer terminal can resolve incoming Headers.MessageType
        // back to TEvent without per-message reflection. The MessageType
        // value comes from the event itself — no duplication at this site.
        var messageType = EventTypeRegistry.ExtractMessageType<TEvent>();
        _eventTypes.Register(typeof(TEvent), messageType);

        return this;
    }

    public IEdaBuilder MapConsumer<TEvent, TConsumer>(Action<ConsumerMappingBuilder>? configure = null)
        where TEvent : IIntegrationEvent
        where TConsumer : class, IEventConsumer<TEvent>
    {
        var mapping = new ConsumerMappingBuilder();
        configure?.Invoke(mapping);

        // Register the typed consumer; the per-envelope scope inside the
        // pipeline terminal resolves it via IServiceProvider.
        Services.AddScoped<IEventConsumer<TEvent>, TConsumer>();

        // Idempotent middleware registration — multiple MapConsumer calls
        // share the same scoped instance per scope.
        Services.TryAddScoped<InboxIdempotencyMiddleware>();
        Services.TryAddScoped<RetryClassifierMiddleware>();
        Services.TryAddScoped<ConsumerObservabilityMiddleware>();

        // Auto-populate the type registry so MapConsumer is usable without
        // an explicit MapEvent (Idempotent on the (Type, MessageType) pair).
        var messageType = EventTypeRegistry.ExtractMessageType<TEvent>();
        _eventTypes.Register(typeof(TEvent), messageType);

        var topic = ResolveTopicForType(typeof(TEvent), messageType, _eventMappings);
        var consumerName = mapping.ConsumerName ?? typeof(TConsumer).Name;

        // Step 39: snapshot the pipeline shape at composition so ops /
        // health endpoints can introspect what middleware fires per
        // consumer without rebuilding the chain. Reads the configured
        // options via the side-effect-free replay helper shared with the
        // composition validator.
        var pipelineOptions = EdaPipelineOptionsResolver.Resolve(Services);
        var pipelineShape = ConsumerPipelineFactory.DescribePipelineShape(
            pipelineOptions, typeof(TEvent));

        var registration = new ConsumerRegistration(
            ConsumerName: consumerName,
            Topic: topic,
            MessageType: messageType,
            EventType: typeof(TEvent),
            ConsumerType: typeof(TConsumer),
            PipelineFactory: ConsumerPipelineFactory.CreatePipelineFactory<TEvent>())
        {
            PipelineShape = pipelineShape,
        };

        _consumers.Register(registration);
        return this;
    }

    /// <summary>
    /// Composition-time topic resolution. Mirrors
    /// <c>DefaultTopicResolver.Resolve(IIntegrationEvent)</c>'s priority but
    /// is callable without DI: 1) <c>EventMappingBuilder.WithTopic</c>
    /// override, 2) <c>[Topic]</c> attribute, 3) URN convention from
    /// <paramref name="messageType"/> (<c>urn:dsr:ctx:evt</c> →
    /// <c>dsr.ctx.evt</c>; non-URN strings pass through unchanged).
    /// </summary>
    private static string ResolveTopicForType(
        Type eventType,
        string messageType,
        EventMappingRegistry mappings)
    {
        if (mappings.TryGet(eventType, out var mapping)
            && mapping.TopicOverride is { Length: > 0 } topicOverride)
        {
            return topicOverride;
        }

        var attr = eventType.GetCustomAttribute<TopicAttribute>(inherit: false);
        if (attr is not null) return attr.Topic;

        return messageType.StartsWith("urn:", StringComparison.Ordinal)
            ? messageType[4..].Replace(':', '.')
            : messageType;
    }
}
