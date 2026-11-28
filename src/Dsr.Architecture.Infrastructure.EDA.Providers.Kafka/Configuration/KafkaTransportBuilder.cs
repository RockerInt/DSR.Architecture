using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Bus;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Configuration;

/// <summary>
/// Public entry point for wiring the Kafka transport into an
/// <see cref="IEdaBuilder"/> via <c>AddTransport&lt;KafkaTransportBuilder&gt;</c>.
/// Registers the six concrete types listed in §1.1 + the publisher +
/// consumer host (same singleton as <see cref="IHostedService"/>).
/// </summary>
public sealed class KafkaTransportBuilder : EdaTransportBuilder
{
    /// <summary>Stable provider identifier surfaced in <c>IConsumerHost.ProviderName</c>.</summary>
    public override string ProviderName => "kafka";

    /// <summary>Mutable options populated by the caller configurator; cloned into named options at <see cref="Build"/>.</summary>
    public KafkaOptions Options { get; } = new();

    /// <inheritdoc />
    protected override void Build(IEdaBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var services = builder.Services;
        var busName = builder.BusName;
        Options.BusName = busName;

        services.AddOptions<KafkaOptions>(busName)
            .Configure(o => KafkaOptionsCloner.CopyInto(Options, o))
            .Validate(o =>
            {
                return KafkaOptionsValidator.Validate(o, out _);
            }, "Kafka options invalid")
            .ValidateOnStart();

        // Named options → provide a CurrentValue-style accessor so singletons
        // can resolve the bus's options without stitching a named monitor.
        services.TryAddSingleton(sp =>
        {
            var snapshot = sp.GetRequiredService<IOptionsMonitor<KafkaOptions>>();
            return new NamedKafkaOptions(busName, snapshot);
        });

        services.TryAddSingleton<KafkaProducerFactory>();
        services.TryAddSingleton<KafkaConsumerFactory>();
        services.TryAddSingleton<KafkaRebalanceCoordinator>();
        services.TryAddSingleton<KafkaDeadLetterWriter>();

        services.AddSingleton<IEventPublisher, KafkaEventPublisher>();

        services.AddSingleton(sp => new KafkaConsumerHost(
            busName,
            sp.GetRequiredService<KafkaConsumerFactory>(),
            sp.GetRequiredService<KafkaRebalanceCoordinator>(),
            sp.GetRequiredService<KafkaDeadLetterWriter>(),
            sp.GetRequiredService<IConsumerRegistry>(),
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<IConsumerDispositionResolver>(),
            sp.GetRequiredService<IOptionsMonitor<KafkaOptions>>(),
            sp.GetRequiredService<ILogger<KafkaConsumerHost>>(),
            sp.GetService<TimeProvider>() ?? TimeProvider.System));

        services.AddSingleton<IConsumerHost>(sp => sp.GetRequiredService<KafkaConsumerHost>());
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<KafkaConsumerHost>());
    }
}

/// <summary>
/// Thin binder that captures the owning bus's name at composition time so
/// singleton collaborators (producer factory, publisher, DLQ writer) can
/// fetch their named <see cref="KafkaOptions"/> without threading the bus
/// identifier through every constructor.
/// </summary>
internal sealed class NamedKafkaOptions
{
    public NamedKafkaOptions(string busName, IOptionsMonitor<KafkaOptions> monitor)
    {
        BusName = busName;
        Monitor = monitor;
    }

    public string BusName { get; }
    public IOptionsMonitor<KafkaOptions> Monitor { get; }

    public KafkaOptions Current => Monitor.Get(BusName);
}
