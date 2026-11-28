using System.Diagnostics;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Serialization;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Telemetry;
using Dsr.Architecture.Result;
using Error = Dsr.Architecture.Result.Error;
using NATS.Client.Core;
using NATS.Client.JetStream;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bus;

/// <summary>
/// Event publisher for <c>Durability = Persistent</c> — JetStream,
/// at-least-once semantics with publish-ack confirmation. Bound to a single
/// publish subject at Phase 2 by <c>NatsBindingMaterializer</c> via
/// <c>IPublisherFactory.Create</c>.
/// </summary>
/// <remarks>
/// <para>
/// Design (Step 19 — strict parity with Step 18):
/// <list type="bullet">
///   <item><description>Publish subject is bound at construction — no runtime branching, no conditional selection.</description></item>
///   <item><description>No <c>NatsOptions</c> / <c>NatsCapabilitySet</c> reference; capability is materialized OUT into this concrete type at Phase 2.</description></item>
///   <item><description>Transport access is via <see cref="NatsConnectionManager.Connection"/>; the JetStream context is constructed once per publish (cheap stateless wrapper around the connection).</description></item>
///   <item><description>Publish-ack handling: awaits server ack and inspects <see cref="PubAckResponse.Error"/>. An ack response with an error is classified as terminal (protocol/validation). Ack-timeouts and transport faults surface as exceptions and are classified as transient.</description></item>
///   <item><description>Retry classification matches <c>NatsCoreEventPublisher.Classify</c> exactly for shared exception types — same verdict for the same input.</description></item>
/// </list>
/// </para>
/// </remarks>
internal sealed class JetStreamEventPublisher : IEventPublisher
{
    private readonly string _subject;
    private readonly NatsConnectionManager _connectionManager;

    public JetStreamEventPublisher(string subject, NatsConnectionManager connectionManager)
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
                // Stream is unknown until ack returns; leave null at this site
                // and amend the activity with the stream name post-ack.
                NatsActivityEnrichment.EnrichPublish(activity, _subject, stream: null);
            }

            var js = new NatsJSContext(connection);
            var ack = await js
                .PublishAsync(_subject, body, headers: headers, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            // Server-reported protocol/validation error in the ack envelope
            // is a terminal failure — never retry. Treating ack absence as
            // success is forbidden by the Step 19 "common failure traps"
            // checklist; we explicitly check ack.Error.
            if (ack.Error is not null)
            {
                return Outcome.Failure(new Error(
                    ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
                    $"jetstream publish: ack error code={ack.Error.Code} desc={ack.Error.Description ?? "<none>"}"));
            }

            // Successful ack — surface stream identity on the activity for
            // downstream observability. Done after enrichment so the stream
            // tag reflects the server-resolved binding.
            if (activity is not null && !string.IsNullOrEmpty(ack.Stream))
            {
                activity.SetTag(NatsActivityEnrichment.NatsStream, ack.Stream);
            }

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

        // JetStream supports per-message ack only; a batch is N sequential
        // publishes, short-circuiting on first failure. Matches Step-18
        // batch semantics.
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

    // ── Retry classification — strict parity with Step 18 ────────────────

    /// <summary>
    /// Deterministic exception → <see cref="Outcome"/> mapping. Pure function;
    /// exposed internally so tests exercise every branch without a broker.
    /// </summary>
    /// <remarks>
    /// Mapping table (Step-19 contract; identical verdicts to Step 18 for shared exception types):
    /// <list type="bullet">
    ///   <item><description><c>OperationCanceledException</c> (token cancelled) → transient <c>PersistenceTransient</c>.</description></item>
    ///   <item><description><c>NatsJSException</c> (JetStream protocol/validation) → terminal <c>CriticalUnknown</c>.</description></item>
    ///   <item><description><c>NatsException</c> (transport, including ack-timeout when surfaced as a transport fault) → transient <c>PersistenceTransient</c>.</description></item>
    ///   <item><description><c>ArgumentException</c> / <c>InvalidOperationException</c> → terminal <c>CriticalUnknown</c>.</description></item>
    ///   <item><description>Any other <see cref="Exception"/> → terminal <c>CriticalUnknown</c>.</description></item>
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
                    "jetstream publish: cancelled")),

            NatsJSException jsEx =>
                Outcome.Failure(new Error(
                    ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
                    $"jetstream publish: protocol error ({jsEx.Message})", jsEx)),

            NatsException natsEx =>
                Outcome.Failure(new Error(
                    ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable,
                    $"jetstream publish: {natsEx.Message}", natsEx)),

            ArgumentException or InvalidOperationException =>
                Outcome.Failure(new Error(
                    ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
                    $"jetstream publish: {exception.Message}", exception)),

            _ =>
                Outcome.Failure(new Error(
                    ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
                    $"jetstream publish: {exception.Message}", exception)),
        };
    }
}
