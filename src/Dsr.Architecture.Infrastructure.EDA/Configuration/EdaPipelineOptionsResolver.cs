using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.EDA.Configuration;

/// <summary>
/// Side-effect-free helper that replays all
/// <see cref="IConfigureOptions{TOptions}"/> and
/// <see cref="IPostConfigureOptions{TOptions}"/> registrations for
/// <see cref="EdaConsumerPipelineOptions"/> against a fresh options
/// instance. Used by composition-time consumers (validator + builder)
/// that need to know the configured pipeline shape without building a
/// temporary <see cref="IServiceProvider"/>.
/// </summary>
/// <remarks>
/// Factory-registered configurators (those whose value depends on a
/// resolved <see cref="IServiceProvider"/>) are skipped — they cannot be
/// invoked without provider construction. Composition-time validators
/// degrade to "assume defaults" in that case; the runtime
/// middleware-resolution failure remains the definitive signal.
/// </remarks>
internal static class EdaPipelineOptionsResolver
{
    /// <summary>
    /// Returns the configured <see cref="EdaConsumerPipelineOptions"/>
    /// snapshot reachable without a <see cref="IServiceProvider"/>.
    /// </summary>
    public static EdaConsumerPipelineOptions Resolve(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = new EdaConsumerPipelineOptions();

        foreach (var descriptor in services)
        {
            if (descriptor.ServiceType != typeof(IConfigureOptions<EdaConsumerPipelineOptions>))
                continue;

            if (descriptor.ImplementationInstance is IConfigureOptions<EdaConsumerPipelineOptions> instance)
            {
                instance.Configure(options);
            }
            // Factory-registered configurators are intentionally skipped;
            // see remarks on the type.
        }

        foreach (var descriptor in services)
        {
            if (descriptor.ServiceType != typeof(IPostConfigureOptions<EdaConsumerPipelineOptions>))
                continue;

            if (descriptor.ImplementationInstance is IPostConfigureOptions<EdaConsumerPipelineOptions> instance)
            {
                instance.PostConfigure(name: Options.DefaultName, options);
            }
        }

        return options;
    }
}
