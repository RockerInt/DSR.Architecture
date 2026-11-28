using System.Diagnostics;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Serialization;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Telemetry;
using Dsr.Architecture.Result;
using Error = Dsr.Architecture.Result.Error;
using NATS.Client.Core;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bus;

/// <summary>
/// Event publisher for <c>Durability = None</c> — core NATS, fire-and-forget
/// semantics (at-most-once). Bound to a single publish subject at Phase 2
/// by <c>NatsBindingMaterializer</c> via <c>IPublisherFactory.Create</c>.
/// </summary>
/// <remarks>
/// <para>
/// Design (Step 18 constraints):
/// <list type="bullet">
///   <item><description>Publish subject is bound at construction — no runtime branching on durability, no conditional selection.</description></item>
///   <item><description>No <c>NatsOptions</c> / <c>NatsCapabilitySet</c> reference; capability dimensions were materialized OUT into this publisher's concrete type at Phase 2.</description></item>
///   <item><description>Transport access is via <see cref="NatsConnectionManager.Connection"/> — the single shared handle opened at Phase 3.</description></item>
///   <item><description>Envelope serialization delegated to <c>NatsMessageMapper</c>; activity enrichment delegated to <c>NatsActivityEnrichment</c>.</description></item>
///   <item><description>Retry classification aligns with the Kafka reference: transport-level failures → <c>PersistenceTransient</c> (retriable); validation / state / unknown failures → <c>CriticalUnknown</c> (terminal).</description></item>
/// </list>
/// </para>
/// </remarks>
internal sealed class NatsCoreEventPublisher : IEventPublisher
{
    private readonly string _subject;
    private readonly NatsConnectionManager _connectionManager;

    public NatsCoreEventPublisher(string subject, NatsConnectionManager connectionManager)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentNullException.ThrowIfNull(connectionManager);

        _subject = subject;
        _connectionManager = connectionManager;
    }

    /// <summary>Exposed for tests: the bound publish subject.</summary>
    internal string Subject => _subject;

    public async Task<Outcome> PublishAsync(
        EventEnvelope envelope,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        var connection = _connectionManager.Connection;
        if (connection is null)
        {
            return Classify(new InvalidOperationException(
                "NATS connection is not open. Phase 3 did not call ConnectAsync before publishing."),
                cancellationToken);
        }

        try
        {
            var (headers, body) = NatsMessageMapper.ToNatsMessage(envelope);

            var activity = Activity.Current;
            if (activity is not null)
            {
                // Core NATS: no stream — publisher is Durability=None by construction.
                NatsActivityEnrichment.EnrichPublish(activity, _subject, stream: null);
            }

            await connection
                .PublishAsync(_subject, body, headers: headers, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            return Outcome.Success();
        }
        catch (Exception ex)
        {
            return Classify(ex, cancellationToken);
        }
    }

    public async Task<Outcome> PublishBatchAsync(
        IReadOnlyCollection<EventEnvelope> envelopes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);

        if (envelopes.Count == 0)
        {
            return Outcome.Success();
        }

        // Core NATS has no native batch API; issue sequential publishes. If any
        // one fails, short-circuit and surface the first failure's classification
        // — matches Kafka reference behavior on batch failure.
        foreach (var envelope in envelopes)
        {
            var outcome = await PublishAsync(envelope, cancellationToken).ConfigureAwait(false);
            if (outcome.Errors is { Count: > 0 })
            {
                return outcome;
            }
        }
        return Outcome.Success();
    }

    // ── Retry classification — aligned with Kafka reference semantics ────

    /// <summary>
    /// Deterministic exception → <see cref="Outcome"/> mapping. Pure function;
    /// exposed internally so tests can exercise both the transient and terminal
    /// paths without touching a real broker.
    /// </summary>
    /// <remarks>
    /// Mapping table:
    /// <list type="bullet">
    ///   <item><description><c>OperationCanceledException</c> (token cancelled) → transient <c>PersistenceTransient</c>.</description></item>
    ///   <item><description><c>NatsException</c> (transport-level) → transient <c>PersistenceTransient</c>.</description></item>
    ///   <item><description><c>ArgumentException</c> / <c>InvalidOperationException</c> (validation / state) → terminal <c>CriticalUnknown</c>.</description></item>
    ///   <item><description>Any other <see cref="Exception"/> → terminal <c>CriticalUnknown</c> (defensive; unknown errors must not silently retry).</description></item>
    /// </list>
    /// </remarks>
    internal static Outcome Classify(Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            OperationCanceledException when cancellationToken.IsCancellationRequested =>
                Outcome.Failure(new Error(
                    ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable,
                    "nats publish: cancelled")),

            NatsException natsEx =>
                Outcome.Failure(new Error(
                    ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable,
                    $"nats publish: {natsEx.Message}", natsEx)),

            ArgumentException or InvalidOperationException =>
                Outcome.Failure(new Error(
                    ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
                    $"nats publish: {exception.Message}", exception)),

            _ =>
                Outcome.Failure(new Error(
                    ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
                    $"nats publish: {exception.Message}", exception)),
        };
    }
}
