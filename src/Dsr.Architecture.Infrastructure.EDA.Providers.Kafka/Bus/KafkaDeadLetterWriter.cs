using System.Globalization;
using System.Text;
using Confluent.Kafka;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Internal;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Serialization;
using Dsr.Architecture.Result;
using Error = Dsr.Architecture.Result.Error;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Bus;

/// <summary>
/// Writes a dead-letter record to the resolved DLQ topic.
/// </summary>
internal sealed partial class KafkaDeadLetterWriter
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    private readonly KafkaProducerFactory _factory;
    private readonly IOptionsMonitor<KafkaOptions> _optionsMonitor;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<KafkaDeadLetterWriter> _logger;

    public KafkaDeadLetterWriter(
        KafkaProducerFactory factory,
        IOptionsMonitor<KafkaOptions> optionsMonitor,
        TimeProvider timeProvider,
        ILogger<KafkaDeadLetterWriter> logger)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(optionsMonitor);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _factory = factory;
        _optionsMonitor = optionsMonitor;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<Outcome> WriteAsync(
        ConsumeResult<byte[], byte[]> cr,
        EventEnvelope envelope,
        ConsumerRegistration registration,
        Outcome pipelineOutcome,
        string busName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cr);
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(registration);

        var options = _optionsMonitor.Get(busName);
        var dlqTopic = options.DeadLetterTopic ?? $"{cr.Topic}.dlq";
        var pipelineErrorCount = pipelineOutcome.Errors?.Count ?? 0;
        var reason = pipelineErrorCount > 0 ? pipelineOutcome.Errors![0].Message : "unknown";

        var message = new Message<byte[], byte[]>
        {
            Key = cr.Message.Key,
            Value = cr.Message.Value,
            Headers = BuildDlqHeaders(cr, registration, reason),
            Timestamp = new Timestamp(_timeProvider.GetUtcNow().UtcDateTime, TimestampType.CreateTime),
        };

        var producer = _factory.GetOrCreate();
        try
        {
            var dr = await producer.ProduceAsync(dlqTopic, message, cancellationToken).ConfigureAwait(false);
            LogDlqPublished(_logger, busName, cr.Topic, dlqTopic, dr.Partition.Value, dr.Offset.Value);
            return Outcome.Success();
        }
        catch (ProduceException<byte[], byte[]> ex)
        {
            if (ex.Error.IsFatal)
            {
                _factory.MarkFaulted(producer);
                return Outcome.Failure(new Error(
                    ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
                    $"kafka dlq: fatal ({ex.Error.Code}) {ex.Error.Reason}", ex));
            }
            return Outcome.Failure(new Error(
                ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable,
                $"kafka dlq: {ex.Error.Reason}", ex));
        }
        catch (KafkaException ex)
        {
            return ex.Error.IsFatal
                ? Outcome.Failure(new Error(
                    ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
                    $"kafka dlq: fatal ({ex.Error.Code}) {ex.Error.Reason}", ex))
                : Outcome.Failure(new Error(
                    ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable,
                    $"kafka dlq: {ex.Error.Reason}", ex));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable,
                "kafka dlq: cancelled"));
        }
    }

    public async Task<Outcome> WriteRawAsync(
        ConsumeResult<byte[], byte[]> cr,
        string reason,
        string busName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cr);
        ArgumentException.ThrowIfNullOrWhiteSpace(busName);

        var options = _optionsMonitor.Get(busName);
        var dlqTopic = options.DeadLetterTopic ?? $"{cr.Topic}.dlq";

        var message = new Message<byte[], byte[]>
        {
            Key = cr.Message.Key,
            Value = cr.Message.Value,
            Headers = BuildRawDlqHeaders(cr, reason ?? "mapper-poison"),
            Timestamp = new Timestamp(_timeProvider.GetUtcNow().UtcDateTime, TimestampType.CreateTime),
        };

        var producer = _factory.GetOrCreate();
        try
        {
            var dr = await producer.ProduceAsync(dlqTopic, message, cancellationToken).ConfigureAwait(false);
            LogDlqPublished(_logger, busName, cr.Topic, dlqTopic, dr.Partition.Value, dr.Offset.Value);
            return Outcome.Success();
        }
        catch (ProduceException<byte[], byte[]> ex)
        {
            if (ex.Error.IsFatal)
            {
                _factory.MarkFaulted(producer);
                return Outcome.Failure(new Error(
                    ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
                    $"kafka dlq raw: fatal ({ex.Error.Code}) {ex.Error.Reason}", ex));
            }
            return Outcome.Failure(new Error(
                ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable,
                $"kafka dlq raw: {ex.Error.Reason}", ex));
        }
        catch (KafkaException ex)
        {
            return ex.Error.IsFatal
                ? Outcome.Failure(new Error(
                    ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
                    $"kafka dlq raw: fatal ({ex.Error.Code}) {ex.Error.Reason}", ex))
                : Outcome.Failure(new Error(
                    ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable,
                    $"kafka dlq raw: {ex.Error.Reason}", ex));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable,
                "kafka dlq raw: cancelled"));
        }
    }

    private Headers BuildRawDlqHeaders(ConsumeResult<byte[], byte[]> cr, string reason)
    {
        var headers = new Headers();

        if (cr.Message.Headers is not null)
        {
            foreach (var h in cr.Message.Headers)
            {
                headers.Add(h.Key, h.GetValueBytes());
            }
        }

        Add(headers, KafkaHeaderKeys.DeadLetterReason, reason);
        Add(headers, KafkaHeaderKeys.DeadLetterOriginalTopic, cr.Topic);
        Add(headers, KafkaHeaderKeys.DeadLetterOriginalPartition,
            cr.Partition.Value.ToString(CultureInfo.InvariantCulture));
        Add(headers, KafkaHeaderKeys.DeadLetterOriginalOffset,
            cr.Offset.Value.ToString(CultureInfo.InvariantCulture));
        Add(headers, KafkaHeaderKeys.DeadLetterTimestamp,
            _timeProvider.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        Add(headers, KafkaHeaderKeys.DeadLetterConsumer, "<raw>");

        return headers;
    }

    private static Headers BuildDlqHeaders(
        ConsumeResult<byte[], byte[]> cr,
        ConsumerRegistration registration,
        string reason)
    {
        var headers = new Headers();

        if (cr.Message.Headers is not null)
        {
            foreach (var h in cr.Message.Headers)
            {
                headers.Add(h.Key, h.GetValueBytes());
            }
        }

        Add(headers, KafkaHeaderKeys.DeadLetterReason, reason);
        Add(headers, KafkaHeaderKeys.DeadLetterOriginalTopic, cr.Topic);
        Add(headers, KafkaHeaderKeys.DeadLetterOriginalPartition,
            cr.Partition.Value.ToString(CultureInfo.InvariantCulture));
        Add(headers, KafkaHeaderKeys.DeadLetterOriginalOffset,
            cr.Offset.Value.ToString(CultureInfo.InvariantCulture));
        Add(headers, KafkaHeaderKeys.DeadLetterTimestamp,
            DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        Add(headers, KafkaHeaderKeys.DeadLetterConsumer, registration.ConsumerName);

        return headers;
    }

    private static void Add(Headers headers, string key, string value)
    {
        headers.Add(key, Utf8.GetBytes(value));
    }

    [LoggerMessage(EventId = 309, Level = LogLevel.Warning,
        Message = "Kafka[{bus}] DLQ published {originalTopic} → {dlqTopic} {partition}@{offset}")]
    private static partial void LogDlqPublished(
        ILogger logger, string bus, string originalTopic, string dlqTopic, int partition, long offset);
}
