using System.Diagnostics.CodeAnalysis;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.EDA.Configuration;

/// <summary>
/// Hosted service that validates DI-resolvable EDA invariants at boot,
/// before any other hosted service (dispatcher, consumer host) starts.
/// Complements <see cref="EdaCompositionValidator"/> (which runs at
/// composition time on the <c>IServiceCollection</c> shape only) by
/// exercising the actual <see cref="IServiceProvider"/>.
/// </summary>
/// <remarks>
/// <para>Checks performed (all throwing on failure):</para>
/// <list type="number">
///   <item><description>
///     <b>V1 — Default serializer.</b> <c>EdaOptions.DefaultContentType</c>
///     MUST resolve via <see cref="IEventSerializerRegistry.ForContentType"/>.
///     Without a matching serializer the publish path fails on first
///     <c>PublishAsync</c>; surfacing at boot is strictly preferable.
///   </description></item>
///   <item><description>
///     <b>V2 — Consumer resolution.</b> Each
///     <see cref="ConsumerRegistration"/> MUST resolve its typed
///     <see cref="IEventConsumer{TEvent}"/> through a fresh scope.
///     Catches missing <c>AddScoped&lt;IEventConsumer&lt;TEvent&gt;, TConsumer&gt;</c>
///     registrations that the composition-time validator cannot see (e.g.
///     when a consumer was registered externally without going through
///     <c>MapConsumer</c>).
///   </description></item>
///   <item><description>
///     <b>V3 — Summary log.</b> On success, emits a structured line
///     listing bus name, consumer count, and per-consumer pipeline
///     shape so ops see the resolved topology at boot.
///   </description></item>
/// </list>
/// <para>
/// Registered via <c>services.Insert(0, …)</c> in
/// <see cref="EdaServiceCollectionExtensions.AddEda(IServiceCollection, string, Action{IEdaBuilder})"/>
/// so it runs before <c>OutboxDispatcher</c> and any provider host.
/// </para>
/// </remarks>
internal sealed partial class EdaStartupValidator(
    IServiceScopeFactory scopeFactory,
    IEventSerializerRegistry serializerRegistry,
    IOptions<EdaOptions> edaOptions,
    IConsumerRegistry consumerRegistry,
    ILogger<EdaStartupValidator> logger) : IHostedService
{
    private readonly IServiceScopeFactory _scopeFactory = scopeFactory
        ?? throw new ArgumentNullException(nameof(scopeFactory));
    private readonly IEventSerializerRegistry _serializerRegistry = serializerRegistry
        ?? throw new ArgumentNullException(nameof(serializerRegistry));
    private readonly EdaOptions _edaOptions = (edaOptions ?? throw new ArgumentNullException(nameof(edaOptions))).Value;
    private readonly IConsumerRegistry _consumerRegistry = consumerRegistry
        ?? throw new ArgumentNullException(nameof(consumerRegistry));
    private readonly ILogger<EdaStartupValidator> _logger = logger
        ?? throw new ArgumentNullException(nameof(logger));

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // V1 — default serializer is reachable.
        try
        {
            _ = _serializerRegistry.ForContentType(_edaOptions.DefaultContentType);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"EDA[{_edaOptions.BusName}] startup validation V1 failed: " +
                $"no IEventSerializer registered for EdaOptions.DefaultContentType " +
                $"'{_edaOptions.DefaultContentType}'. Register one via " +
                $"b.UseSerializer<TSerializer>() or accept the built-in JSON default. " +
                $"Inner: {ex.Message}", ex);
        }

        // V2 — every consumer's typed IEventConsumer<TEvent> resolves.
        var registrations = _consumerRegistry.Registrations;
        foreach (var reg in registrations)
        {
            var consumerInterfaceType = typeof(IEventConsumer<>).MakeGenericType(reg.EventType);
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var consumer = scope.ServiceProvider.GetService(consumerInterfaceType);
                if (consumer is null)
                {
                    throw new InvalidOperationException(
                        $"EDA[{_edaOptions.BusName}] startup validation V2 failed: " +
                        $"consumer '{reg.ConsumerName}' on topic '{reg.Topic}' declares " +
                        $"ConsumerType={reg.ConsumerType.FullName} for EventType={reg.EventType.FullName}, " +
                        $"but {consumerInterfaceType.FullName} is not registered in DI. " +
                        "Ensure MapConsumer<TEvent, TConsumer>() was called for this pair.");
                }
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                throw new InvalidOperationException(
                    $"EDA[{_edaOptions.BusName}] startup validation V2 failed: " +
                    $"resolving {consumerInterfaceType.FullName} for consumer '{reg.ConsumerName}' threw. " +
                    $"Inner: {ex.Message}", ex);
            }
        }

        // V3 — summary log (single line + one line per consumer).
        LogReady(_logger, _edaOptions.BusName, registrations.Count, _edaOptions.DefaultContentType);
        EmitConsumerLines(registrations);
        return Task.CompletedTask;
    }

    [SuppressMessage("Performance", "CA1873:Avoid potentially expensive log message arguments",
        Justification = "Guarded by ILogger.IsEnabled(Information); the analyzer cannot trace the guard across the source-generated LoggerMessage call. The string.Join cost is paid only when Information is on.")]
    private void EmitConsumerLines(IReadOnlyCollection<ConsumerRegistration> registrations)
    {
        if (!_logger.IsEnabled(LogLevel.Information)) return;
        foreach (var reg in registrations)
        {
            LogConsumer(_logger, _edaOptions.BusName, reg.ConsumerName, reg.Topic,
                reg.MessageType, string.Join(" → ", reg.PipelineShape));
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 400, Level = LogLevel.Information,
        Message = "EDA[{busName}] startup validation OK: {consumerCount} consumer(s), default content-type {contentType}")]
    private static partial void LogReady(
        ILogger logger, string busName, int consumerCount, string contentType);

    [LoggerMessage(EventId = 401, Level = LogLevel.Information,
        Message = "EDA[{busName}] consumer resolved: {consumerName} @ {topic} ({messageType}) pipeline=[{shape}]")]
    private static partial void LogConsumer(
        ILogger logger, string busName, string consumerName, string topic,
        string messageType, string shape);
}
