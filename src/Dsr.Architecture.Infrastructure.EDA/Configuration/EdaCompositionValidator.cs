using System.Globalization;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Inbox;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox;
using Dsr.Architecture.Infrastructure.EDA.Pipeline.Middleware;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.EDA.Configuration;

/// <summary>
/// Composition-time validator invoked at the tail of
/// <see cref="EdaServiceCollectionExtensions.AddEda(IServiceCollection, string, Action{IEdaBuilder})"/>.
/// Aggregates all detected misconfigurations into a single
/// <see cref="InvalidOperationException"/> so misconfigured boots surface
/// every violation at once rather than one error per re-run.
/// </summary>
/// <remarks>
/// <para>
/// Side-effect-free: does not build a temporary <see cref="IServiceProvider"/>
/// nor instantiate any registered singleton. Reads only the
/// <see cref="IServiceCollection"/> shape, the
/// <see cref="ConsumerRegistry"/> snapshot, and a synthetic
/// <see cref="EdaConsumerPipelineOptions"/> computed by replaying any
/// <see cref="IConfigureOptions{TOptions}"/> registrations against a fresh
/// instance.
/// </para>
/// <para>
/// Checks performed (Step 38):
/// </para>
/// <list type="number">
///   <item><description><b>R1</b> — <see cref="IOutboxStore"/> is registered (production publish path requires the outbox).</description></item>
///   <item><description><b>R2</b> — when an <see cref="IConsumerHost"/> is registered, the consumer registry is non-empty (no dead host).</description></item>
///   <item><description><b>R3</b> — when any consumer is registered and <see cref="EdaConsumerPipelineOptions.UseInboxIdempotency"/> is on, an <see cref="IInboxStore"/> MUST be registered.</description></item>
///   <item><description><b>R4</b> — every <see cref="ConsumerRegistration.MessageType"/> resolves via the type registry (defensive — always true after Step 37 auto-registration).</description></item>
/// </list>
/// </remarks>
internal static class EdaCompositionValidator
{
    /// <summary>
    /// Runs all checks and throws an aggregated
    /// <see cref="InvalidOperationException"/> if any violation is found.
    /// </summary>
    public static void Validate(
        string busName,
        IServiceCollection services,
        ConsumerRegistry consumers,
        EventTypeRegistry eventTypes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(busName);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(consumers);
        ArgumentNullException.ThrowIfNull(eventTypes);

        var violations = new List<string>();

        // R1 — outbox is mandatory on the production publish path.
        if (!services.Any(d => d.ServiceType == typeof(IOutboxStore)))
        {
            violations.Add(
                "R1: AddEda requires an outbox store. Call b.AddOutbox<TStore>() inside " +
                "the configurator (e.g. b.AddEfOutboxStore<TContext>() from the " +
                "EDA.Outbox.EntityFramework package).");
        }

        var registrations = consumers.Registrations;
        var hasConsumerHost = services.Any(d => d.ServiceType == typeof(IConsumerHost));

        // R2 — no dead consumer host.
        if (hasConsumerHost && registrations.Count == 0)
        {
            violations.Add(
                "R2: An IConsumerHost is registered but no consumers are mapped. " +
                "Either remove the host registration or add at least one " +
                "b.MapConsumer<TEvent, TConsumer>() inside the configurator.");
        }

        // R3 — InboxIdempotency middleware needs an inbox store.
        if (registrations.Count > 0)
        {
            var pipelineOptions = ResolveConfiguredOptions(services);
            var hasInbox = services.Any(d => d.ServiceType == typeof(IInboxStore));

            if (pipelineOptions.UseInboxIdempotency && !hasInbox)
            {
                violations.Add(
                    "R3: EdaConsumerPipelineOptions.UseInboxIdempotency is enabled " +
                    "(default) but no IInboxStore is registered. Either call " +
                    "b.AddInbox<TStore>() inside the configurator or disable the " +
                    "middleware via b.ConfigureConsumerPipeline(o => o.UseInboxIdempotency = false).");
            }
        }

        // R4 — defensive: every consumer registration's MessageType is in the
        // type registry. Always true after Step 37's auto-registration; the
        // check guards against externally-built registrations bypassing the
        // composition path.
        foreach (var reg in registrations)
        {
            if (!eventTypes.TryResolveType(reg.MessageType, out _))
            {
                violations.Add(
                    $"R4: Consumer '{reg.ConsumerName}' on topic '{reg.Topic}' " +
                    $"declares MessageType '{reg.MessageType}' but no event " +
                    $"is registered for that URN in IEventTypeRegistry.");
            }
        }

        // R5 — Step 39: every consumer pipeline MUST include the mandatory
        // RetryClassifierMiddleware as its innermost wrapper. Absence is a
        // silent reliability hole — handler failures would propagate as raw
        // exceptions to the host with no retry / DLQ classification.
        foreach (var reg in registrations)
        {
            if (reg.PipelineShape.Count == 0)
            {
                // Externally-built registration with no shape information;
                // R5 is unverifiable, treat as PASS to avoid false positives.
                continue;
            }

            if (!reg.PipelineShape.Contains(nameof(RetryClassifierMiddleware), StringComparer.Ordinal))
            {
                violations.Add(
                    $"R5: Consumer '{reg.ConsumerName}' on topic '{reg.Topic}' " +
                    $"has a pipeline shape [{string.Join(" → ", reg.PipelineShape)}] that " +
                    "does not include the mandatory RetryClassifierMiddleware. " +
                    "Use the framework's ConsumerPipelineFactory.CreatePipelineFactory<TEvent> " +
                    "or include RetryClassifierMiddleware as the innermost wrapper before the terminal.");
            }
        }

        if (violations.Count == 0) return;

        var message = new System.Text.StringBuilder();
        message.AppendLine(
            CultureInfo.InvariantCulture,
            $"EDA[{busName}]: composition validation failed with {violations.Count} violation(s):");
        for (var i = 0; i < violations.Count; i++)
        {
            message.Append("  ")
                .Append(CultureInfo.InvariantCulture, $"{i + 1}")
                .Append(". ")
                .AppendLine(violations[i]);
        }
        throw new InvalidOperationException(message.ToString().TrimEnd());
    }

    /// <summary>
    /// Delegates to the shared <see cref="EdaPipelineOptionsResolver"/>.
    /// Kept as a thin wrapper so the validator remains the single
    /// composition-path entry point even though the replay logic is shared
    /// with <c>EdaBuilder.MapConsumer</c>.
    /// </summary>
    private static EdaConsumerPipelineOptions ResolveConfiguredOptions(IServiceCollection services)
        => EdaPipelineOptionsResolver.Resolve(services);
}
