using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.JetStream;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Startup;

/// <summary>
/// Phase 3 — read-only infrastructure discovery. Verifies that expected
/// JetStream streams and consumers exist on the broker. NEVER modifies the
/// broker state; never creates, never updates, never deletes.
/// </summary>
/// <remarks>
/// <para>
/// Macro Plan v3 §3 Phase 3 contract: "Connection is established; streams
/// and durable consumers are discovered (read-only by default)." This
/// discoverer is the read-only side of that contract. Stream/consumer
/// creation, when ever permitted, is the responsibility of a separately
/// opted-in component — not this type.
/// </para>
/// <para>
/// Two reporting modes:
/// <list type="bullet">
///   <item><description><see cref="DiscoveryMode.LogOnly"/> — discrepancies are logged at <see cref="LogLevel.Warning"/>. The caller decides what to do next.</description></item>
///   <item><description><see cref="DiscoveryMode.Assert"/> — any discrepancy throws <see cref="InvalidOperationException"/>. Used to fail startup when broker state must match the declared configuration exactly.</description></item>
/// </list>
/// In neither mode does the discoverer attempt to fix the discrepancy.
/// </para>
/// </remarks>
internal sealed class NatsInfrastructureDiscoverer
{
    private readonly NatsConnectionContext _context;

    public NatsInfrastructureDiscoverer(NatsConnectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <summary>Test-visible: structural logger.</summary>
    public ILogger<NatsInfrastructureDiscoverer> Logger { get; init; } =
        NullLogger<NatsInfrastructureDiscoverer>.Instance;

    /// <summary>
    /// Probes the broker for the expected streams and consumers and
    /// reports the result according to <paramref name="mode"/>. Idempotent
    /// and side-effect-free against the broker.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <see cref="NatsConnectionManager.Connection"/> is not
    /// open, or when <paramref name="mode"/> is <see cref="DiscoveryMode.Assert"/>
    /// and any discrepancy is detected.
    /// </exception>
    public async Task<DiscoveryResult> DiscoverAsync(
        IReadOnlyCollection<string> expectedStreams,
        IReadOnlyCollection<ExpectedConsumer> expectedConsumers,
        DiscoveryMode mode,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedStreams);
        ArgumentNullException.ThrowIfNull(expectedConsumers);

        var manager = _context.GetManagerOrNull()
            ?? throw new InvalidOperationException(
                "NATS connection manager has not been materialized yet. Phase 2 must run before discovery.");
        var connection = manager.Connection
            ?? throw new InvalidOperationException(
                "NATS connection is not open. Call NatsConnectionManager.ConnectAsync before discovery.");

        var js = new NatsJSContext(connection);

        var presentStreams = new List<string>(expectedStreams.Count);
        foreach (var stream in expectedStreams)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await StreamExistsAsync(js, stream, cancellationToken).ConfigureAwait(false))
            {
                presentStreams.Add(stream);
            }
        }

        var presentConsumers = new List<ExpectedConsumer>(expectedConsumers.Count);
        foreach (var consumer in expectedConsumers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await ConsumerExistsAsync(js, consumer.StreamName, consumer.ConsumerName, cancellationToken).ConfigureAwait(false))
            {
                presentConsumers.Add(consumer);
            }
        }

        var result = Aggregate(expectedStreams, presentStreams, expectedConsumers, presentConsumers);
        ApplyMode(result, mode);
        return result;
    }

    // ── Pure helpers — internal for unit testing ─────────────────────────

    /// <summary>
    /// Computes the discovery result by set-difference. Pure function;
    /// exposed internally so tests exercise it without a broker.
    /// </summary>
    internal static DiscoveryResult Aggregate(
        IReadOnlyCollection<string> expectedStreams,
        IReadOnlyCollection<string> presentStreams,
        IReadOnlyCollection<ExpectedConsumer> expectedConsumers,
        IReadOnlyCollection<ExpectedConsumer> presentConsumers)
    {
        ArgumentNullException.ThrowIfNull(expectedStreams);
        ArgumentNullException.ThrowIfNull(presentStreams);
        ArgumentNullException.ThrowIfNull(expectedConsumers);
        ArgumentNullException.ThrowIfNull(presentConsumers);

        var presentStreamSet = new HashSet<string>(presentStreams, StringComparer.Ordinal);
        var presentConsumerSet = new HashSet<ExpectedConsumer>(presentConsumers);

        var missingStreams = expectedStreams
            .Where(s => !presentStreamSet.Contains(s))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var missingConsumers = expectedConsumers
            .Where(c => !presentConsumerSet.Contains(c))
            .Distinct()
            .ToList();

        return new DiscoveryResult(missingStreams, missingConsumers);
    }

    /// <summary>
    /// Applies the reporting policy. Pure side-effects: log or throw.
    /// Never modifies the broker.
    /// </summary>
    internal void ApplyMode(DiscoveryResult result, DiscoveryMode mode)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.IsEmpty)
        {
            return;
        }

        if (mode == DiscoveryMode.Assert)
        {
            throw new InvalidOperationException(
                "NATS infrastructure discovery: discrepancies detected " +
                $"(missing streams: [{string.Join(", ", result.MissingStreams)}]; " +
                $"missing consumers: [{string.Join(", ", result.MissingConsumers.Select(c => $"{c.StreamName}/{c.ConsumerName}"))}])");
        }

        foreach (var stream in result.MissingStreams)
        {
            LogMissingStream(Logger, stream, null);
        }
        foreach (var consumer in result.MissingConsumers)
        {
            LogMissingConsumer(Logger, consumer.StreamName, consumer.ConsumerName, null);
        }
    }

    // ── Existence probes — Get* only; never mutate ───────────────────────

    private static async Task<bool> StreamExistsAsync(NatsJSContext js, string streamName, CancellationToken cancellationToken)
    {
        try
        {
            _ = await js.GetStreamAsync(streamName, cancellationToken: cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (NatsJSException)
        {
            // "Not found" surfaces as a JetStream API exception. Catching to
            // record absence is the discovery's purpose, not a silent ignore.
            return false;
        }
    }

    private static async Task<bool> ConsumerExistsAsync(NatsJSContext js, string streamName, string consumerName, CancellationToken cancellationToken)
    {
        try
        {
            _ = await js.GetConsumerAsync(streamName, consumerName, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (NatsJSException)
        {
            return false;
        }
    }

    // ── Logging ──────────────────────────────────────────────────────────

    private static readonly Action<ILogger, string, Exception?> LogMissingStream =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(501, nameof(LogMissingStream)),
            "NATS infrastructure discovery: expected stream '{Stream}' not found on broker");

    private static readonly Action<ILogger, string, string, Exception?> LogMissingConsumer =
        LoggerMessage.Define<string, string>(
            LogLevel.Warning,
            new EventId(502, nameof(LogMissingConsumer)),
            "NATS infrastructure discovery: expected consumer '{Stream}/{Consumer}' not found on broker");
}

/// <summary>
/// Reporting mode for <see cref="NatsInfrastructureDiscoverer"/>. Internal
/// to the provider; not part of any abstraction surface.
/// </summary>
internal enum DiscoveryMode
{
    /// <summary>Log discrepancies as warnings; the caller decides what to do next.</summary>
    LogOnly = 0,

    /// <summary>Throw <see cref="InvalidOperationException"/> on any discrepancy.</summary>
    Assert = 1,
}

/// <summary>Identifies an expected JetStream durable consumer.</summary>
internal sealed record ExpectedConsumer(string StreamName, string ConsumerName);

/// <summary>
/// Outcome of a discovery run: which expected items are missing from the
/// broker. Both lists are empty when broker state matches expectations.
/// </summary>
internal sealed record DiscoveryResult(
    IReadOnlyList<string> MissingStreams,
    IReadOnlyList<ExpectedConsumer> MissingConsumers)
{
    /// <summary>True iff there are no missing streams or consumers.</summary>
    public bool IsEmpty => MissingStreams.Count == 0 && MissingConsumers.Count == 0;
}
