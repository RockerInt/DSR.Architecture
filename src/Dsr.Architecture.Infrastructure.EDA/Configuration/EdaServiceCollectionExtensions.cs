using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability.V2;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Routing;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Serialization;
using Dsr.Architecture.Infrastructure.EDA.Bus;
using Dsr.Architecture.Infrastructure.EDA.Dispatch;
using Dsr.Architecture.Infrastructure.EDA.Reliability;
using Dsr.Architecture.Infrastructure.EDA.Retry.V2;
using Dsr.Architecture.Infrastructure.EDA.Routing;
using Dsr.Architecture.Infrastructure.EDA.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.EDA.Configuration;

/// <summary>
/// Single-discovery DI entry point for the EDA stack. <c>AddEda(name,
/// configure)</c> wires defaults (topic resolver, JSON serializer, retry,
/// poison classifier, event-mapping registry), the <c>EventBus</c> (scoped),
/// the <c>OutboxDispatcher</c> (hosted), and runs the caller's configurator
/// (which adds the transport, outbox, inbox, events, consumers).
/// </summary>
public static class EdaServiceCollectionExtensions
{
    /// <summary>
    /// Registers the EDA stack for a logical bus. Single-bus only in v1
    /// (multi-bus + keyed services deferred). Caller MUST register
    /// <c>IEventContextAccessor</c> separately (typically via
    /// <c>AddApplicationServices</c>).
    /// </summary>
    public static IServiceCollection AddEda(
        this IServiceCollection services,
        string busName,
        Action<IEdaBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(busName);
        ArgumentNullException.ThrowIfNull(configure);

        // ── Defaults (Try* — caller may override via builder Use* methods)
        services.TryAddSingleton(TimeProvider.System);

        // Event-mapping registry: shared between composition (EdaBuilder.MapEvent)
        // and runtime (DefaultTopicResolver / EnvelopeFactory). Single instance
        // per bus; registered as both concrete and read-only contract.
        var eventMappings = new EventMappingRegistry();
        services.TryAddSingleton(eventMappings);
        services.TryAddSingleton<IEventMappingRegistry>(sp => sp.GetRequiredService<EventMappingRegistry>());

        // Event-type registry (Step 36): bidirectional Type ↔ MessageType
        // lookup. Populated by EdaBuilder.MapEvent at composition time;
        // read by the consumer terminal (Step 37) to resolve incoming
        // Headers.MessageType to the typed deserialization target.
        var eventTypes = new EventTypeRegistry();
        services.TryAddSingleton(eventTypes);
        services.TryAddSingleton<IEventTypeRegistry>(sp => sp.GetRequiredService<EventTypeRegistry>());

        // Consumer registry (Step 37): one entry per MapConsumer<TEvent, TConsumer>
        // call. Each entry carries the resolved topic, the typed CLR identifiers,
        // and a pipeline factory whose returned ConsumerDelegate deserializes
        // the binary envelope and invokes IEventConsumer<TEvent>.HandleAsync
        // inside the per-envelope scope created by the provider host.
        var consumerRegistry = new ConsumerRegistry();
        services.TryAddSingleton(consumerRegistry);
        services.TryAddSingleton<IConsumerRegistry>(sp => sp.GetRequiredService<ConsumerRegistry>());

        services.TryAddSingleton<ITopicResolver, DefaultTopicResolver>();
        services.TryAddSingleton<IEventSerializer, SystemTextJsonEventSerializer>();
        services.TryAddSingleton<IEventSerializerRegistry>(sp =>
        {
            var serializers = sp.GetServices<IEventSerializer>().ToArray();
            var defaultSer = serializers.Length > 0
                ? serializers[0]
                : throw new InvalidOperationException("No IEventSerializer registered.");
            return new EventSerializerRegistry(serializers, defaultSer);
        });
        services.TryAddSingleton<IConsumerRetryPolicy, DefaultConsumerRetryPolicy>();
        services.TryAddSingleton<IPoisonClassifier, DefaultPoisonClassifier>();
        services.TryAddSingleton<IConsumerDispositionResolver, DefaultConsumerDispositionResolver>();

        // ── Options binding (caller may further configure via builder Configure* methods)
        services.AddOptions<EdaOptions>()
            .Configure(opts => opts.BusName = busName);
        services.AddOptions<EdaConsumerPipelineOptions>();
        services.AddOptions<OutboxDispatcherOptions>();

        // ── Fail-fast options validation
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<EdaOptions>, EdaOptionsValidator>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<OutboxDispatcherOptions>, OutboxDispatcherOptionsValidator>());

        // ── EventBus (scoped — depends on scoped IOutboxStore + IEventContextAccessor)
        services.AddScoped<IEventBus>(sp => new EventBus(
            busName,
            sp.GetRequiredService<ITopicResolver>(),
            sp.GetRequiredService<IEventSerializerRegistry>(),
            sp.GetRequiredService<IEventMappingRegistry>(),
            sp.GetRequiredService<IOutboxStore>(),
            sp.GetRequiredService<Domain.Events.IEventContextAccessor>(),
            sp,
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<EventBus>>(),
            sp.GetRequiredService<TimeProvider>()));

        // ── Outbox dispatcher (hosted; per-iteration scope)
        services.AddHostedService<OutboxDispatcher>();

        // ── Run user configurator (adds transport, outbox, inbox, events, consumers)
        var builder = new EdaBuilder(busName, services, eventMappings, eventTypes, consumerRegistry);
        configure(builder);

        // ── Composition-time validation (Step 38). Aggregates all detected
        // misconfigurations into a single InvalidOperationException so
        // misconfigured boots surface every violation at once.
        EdaCompositionValidator.Validate(busName, services, consumerRegistry, eventTypes);

        // ── Startup validation (Step 46). Inserted at the front of the
        // hosted-service list so it runs before OutboxDispatcher and any
        // provider consumer host — any resolve failure aborts boot before
        // an envelope can flow.
        services.Insert(0, ServiceDescriptor.Singleton<IHostedService, EdaStartupValidator>());

        return services;
    }

    /// <summary>Convenience overload: registers the bus named "default".</summary>
    public static IServiceCollection AddEda(
        this IServiceCollection services,
        Action<IEdaBuilder> configure)
        => AddEda(services, "default", configure);
}
