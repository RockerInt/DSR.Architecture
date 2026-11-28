using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.EDA.InMemory;

/// <summary>
/// DI registration for the in-memory EDA provider. Adds the broker
/// (singleton), the publisher (registered as <see cref="IEventPublisher"/>),
/// and the consumer host (registered as both <see cref="IConsumerHost"/>
/// and <see cref="IHostedService"/> — same instance). The host consumes
/// the composition-time <see cref="IConsumerRegistry"/> populated by
/// <c>IEdaBuilder.MapConsumer</c> calls inside the surrounding
/// <c>AddEda</c> configurator.
/// </summary>
public static class InMemoryEdaExtensions
{
    /// <summary>
    /// Registers the in-memory EDA provider against
    /// <paramref name="services"/>. Pass a configurator to set the bus
    /// name; consumer subscriptions are auto-resolved from
    /// <see cref="IConsumerRegistry"/>.
    /// </summary>
    public static IServiceCollection AddInMemoryEda(
        this IServiceCollection services,
        Action<InMemoryEdaOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new InMemoryEdaOptions();
        configure(options);

        services.AddSingleton<InMemoryBroker>();
        services.AddSingleton<IEventPublisher, InMemoryPublisher>();

        services.AddSingleton(sp => new InMemoryConsumerHost(
            options.BusName,
            sp.GetRequiredService<InMemoryBroker>(),
            sp.GetRequiredService<IConsumerRegistry>(),
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<IConsumerDispositionResolver>(),
            sp.GetRequiredService<ILogger<InMemoryConsumerHost>>(),
            sp.GetService<TimeProvider>() ?? TimeProvider.System));

        services.AddSingleton<IConsumerHost>(
            sp => sp.GetRequiredService<InMemoryConsumerHost>());

        services.AddSingleton<IHostedService>(
            sp => sp.GetRequiredService<InMemoryConsumerHost>());

        return services;
    }
}
