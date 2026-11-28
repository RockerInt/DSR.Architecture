using System.Globalization;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Serialization;
using Dsr.Architecture.Result;
using Error = Dsr.Architecture.Result.Error;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.Core;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bus;

/// <summary>
/// Writes a dead-letter record to the resolved DLQ subject. Provider-mapped
/// realization of the EDA core DLQ contract (Macro Plan v3 §R9/R13); no new
/// abstraction is introduced. Behavioral parity with
/// <c>KafkaDeadLetterWriter</c> is a ship criterion (Macro Plan v3 §C.4).
/// </summary>
/// <remarks>
/// <para>
/// Parity with Kafka reference:
/// <list type="bullet">
///   <item><description>Subject rule: <c>{originalSubject}.dlq</c> — deterministic, no randomness, no branching. Mirrors Kafka's <c>{topic}.dlq</c> fallback.</description></item>
///   <item><description>Body: byte-for-byte identical to the original inbound message.</description></item>
///   <item><description>Headers: all original headers copied; DLQ augmentation headers added via <c>NatsHeaderKeys</c>.</description></item>
///   <item><description>Observability: emits the same attribute set as <c>KafkaDeadLetterWriter</c> — currently none on the activity surface; structured log only. If Kafka's enrichment surface grows, NATS follows.</description></item>
/// </list>
/// </para>
/// <para>
/// This writer does not decide <i>whether</i> to DLQ; that is the caller's
/// responsibility (<c>ConsumerDisposition.DeadLetter</c> / poison verdict).
/// The writer is also not a retry loop — transient publish failures surface
/// as <see cref="Outcome"/> failures for the caller to reconsider.
/// </para>
/// </remarks>
internal sealed partial class NatsDeadLetterWriter
{
    private readonly NatsConnectionContext _context;
    private readonly ILogger<NatsDeadLetterWriter> _logger;

    /// <summary>
    /// Stage 5: ctor takes the connection context, not an
    /// <see cref="INatsConnection"/>. The connection is resolved at publish
    /// time via <see cref="NatsConnectionContext.GetManagerOrNull"/>; this
    /// lets the writer be DI-resolved before Phase 2 has populated the
    /// context, breaking the prior factory ⇄ manager ⇄ context cycle.
    /// </summary>
    public NatsDeadLetterWriter(
        NatsConnectionContext context,
        ILogger<NatsDeadLetterWriter> logger)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(logger);

        _context = context;
        _logger = logger;
    }

    /// <summary>Deterministic clock; defaults to system time. Override via init for tests.</summary>
    public TimeProvider TimeProvider { get; init; } = System.TimeProvider.System;

    /// <summary>
    /// Publishes a dead-letter record for a fully-parsed envelope. The
    /// payload is preserved byte-for-byte; DLQ augmentation headers are
    /// emitted via <see cref="NatsHeaderKeys"/>.
    /// </summary>
    public async Task<Outcome> WriteAsync(
        string originalSubject,
        NatsHeaders? originalHeaders,
        ReadOnlyMemory<byte> originalBody,
        EventEnvelope envelope,
        ConsumerRegistration registration,
        Outcome pipelineOutcome,
        string busName,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(originalSubject);
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentException.ThrowIfNullOrWhiteSpace(busName);

        var pipelineErrorCount = pipelineOutcome.Errors?.Count ?? 0;
        var reason = pipelineErrorCount > 0 ? pipelineOutcome.Errors![0].Message : "unknown";

        var dlqSubject = ComputeDlqSubject(originalSubject);
        var dlqHeaders = BuildDlqHeaders(
            originalHeaders,
            originalSubject,
            registration.ConsumerName,
            reason,
            TimeProvider.GetUtcNow().UtcDateTime);

        return await PublishAsync(busName, originalSubject, dlqSubject, originalBody, dlqHeaders, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Publishes a dead-letter record for an unparseable payload (mapper
    /// poison). Marks the consumer slot as <c>&lt;raw&gt;</c> for parity
    /// with <c>KafkaDeadLetterWriter.WriteRawAsync</c>.
    /// </summary>
    public async Task<Outcome> WriteRawAsync(
        string originalSubject,
        NatsHeaders? originalHeaders,
        ReadOnlyMemory<byte> originalBody,
        string reason,
        string busName,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(originalSubject);
        ArgumentException.ThrowIfNullOrWhiteSpace(busName);

        var dlqSubject = ComputeDlqSubject(originalSubject);
        var dlqHeaders = BuildRawDlqHeaders(
            originalHeaders,
            originalSubject,
            reason ?? "mapper-poison",
            TimeProvider.GetUtcNow().UtcDateTime);

        return await PublishAsync(busName, originalSubject, dlqSubject, originalBody, dlqHeaders, cancellationToken)
            .ConfigureAwait(false);
    }

    // ── Transport publish (isolated for testability boundary) ────────────

    private async Task<Outcome> PublishAsync(
        string busName,
        string originalSubject,
        string dlqSubject,
        ReadOnlyMemory<byte> body,
        NatsHeaders headers,
        CancellationToken cancellationToken)
    {
        var manager = _context.GetManagerOrNull()
            ?? throw new InvalidOperationException(
                "NATS connection manager has not been materialized yet. Phase 2 must run before DLQ publish.");
        var connection = manager.Connection
            ?? throw new InvalidOperationException(
                "NATS connection is not open. Call NatsConnectionManager.ConnectAsync before DLQ publish.");

        try
        {
            await connection
                .PublishAsync(dlqSubject, body.ToArray(), headers: headers, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            LogDlqPublished(_logger, busName, originalSubject, dlqSubject);
            return Outcome.Success();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable,
                "nats dlq: cancelled"));
        }
        catch (NatsException ex)
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable,
                $"nats dlq: {ex.Message}", ex));
        }
    }

    // ── Pure, testable helpers ───────────────────────────────────────────
    // Internal so unit tests in the tests assembly can call them directly.

    /// <summary>Deterministic DLQ subject rule; parity with Kafka's <c>{topic}.dlq</c> fallback.</summary>
    internal static string ComputeDlqSubject(string originalSubject) =>
        originalSubject + ".dlq";

    /// <summary>Builds the DLQ headers for a parsed-envelope path.</summary>
    internal static NatsHeaders BuildDlqHeaders(
        NatsHeaders? originalHeaders,
        string originalSubject,
        string consumerName,
        string reason,
        DateTime utcNow)
    {
        var headers = new NatsHeaders();
        CopyOriginalHeaders(originalHeaders, headers);

        headers.Add(NatsHeaderKeys.DeadLetterReason, reason);
        headers.Add(NatsHeaderKeys.DeadLetterOriginalSubject, originalSubject);
        headers.Add(NatsHeaderKeys.DeadLetterTimestamp, utcNow.ToString("O", CultureInfo.InvariantCulture));
        headers.Add(NatsHeaderKeys.DeadLetterConsumer, consumerName);

        return headers;
    }

    /// <summary>Builds the DLQ headers for a mapper-poison (raw) path.</summary>
    internal static NatsHeaders BuildRawDlqHeaders(
        NatsHeaders? originalHeaders,
        string originalSubject,
        string reason,
        DateTime utcNow)
    {
        var headers = new NatsHeaders();
        CopyOriginalHeaders(originalHeaders, headers);

        headers.Add(NatsHeaderKeys.DeadLetterReason, reason);
        headers.Add(NatsHeaderKeys.DeadLetterOriginalSubject, originalSubject);
        headers.Add(NatsHeaderKeys.DeadLetterTimestamp, utcNow.ToString("O", CultureInfo.InvariantCulture));
        headers.Add(NatsHeaderKeys.DeadLetterConsumer, "<raw>");

        return headers;
    }

    private static void CopyOriginalHeaders(NatsHeaders? source, NatsHeaders destination)
    {
        if (source is null)
        {
            return;
        }
        foreach (var kvp in source)
        {
            foreach (var value in kvp.Value)
            {
                destination.Add(kvp.Key, value);
            }
        }
    }

    [LoggerMessage(EventId = 309, Level = LogLevel.Warning,
        Message = "NATS[{bus}] DLQ published {originalSubject} -> {dlqSubject}")]
    private static partial void LogDlqPublished(
        ILogger logger, string bus, string originalSubject, string dlqSubject);
}
