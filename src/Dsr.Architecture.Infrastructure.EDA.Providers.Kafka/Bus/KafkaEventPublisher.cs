using System.Diagnostics;
using Confluent.Kafka;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Internal;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Serialization;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Telemetry;
using Dsr.Architecture.Result;
using Error = Dsr.Architecture.Result.Error;
using ErrorCode = Dsr.Architecture.Result.ErrorCode;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using KafkaError = Confluent.Kafka.Error;
using KafkaErrorCode = Confluent.Kafka.ErrorCode;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Bus;

/// <summary>
/// <see cref="IEventPublisher"/> over Confluent Kafka. Invoked exclusively by
/// the outbox dispatcher; operates on the binary <see cref="EventEnvelope"/>.
/// Maps transport outcomes onto <see cref="Outcome"/>.
/// </summary>
internal sealed partial class KafkaEventPublisher : IEventPublisher
{
    private readonly KafkaProducerFactory _factory;
    private readonly IOptionsMonitor<KafkaOptions> _optionsMonitor;
    private readonly ILogger<KafkaEventPublisher> _logger;

    public KafkaEventPublisher(
        KafkaProducerFactory factory,
        IOptionsMonitor<KafkaOptions> optionsMonitor,
        ILogger<KafkaEventPublisher> logger)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(optionsMonitor);
        ArgumentNullException.ThrowIfNull(logger);

        _factory = factory;
        _optionsMonitor = optionsMonitor;
        _logger = logger;
    }

    public async Task<Outcome> PublishAsync(
        EventEnvelope envelope,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        var message = KafkaMessageMapper.ToKafkaMessage(envelope);
        var producer = _factory.GetOrCreate();
        var topic = envelope.Headers.Topic;

        try
        {
            var dr = await producer.ProduceAsync(topic, message, cancellationToken).ConfigureAwait(false);

            KafkaActivityEnrichment.EnrichProducer(
                Activity.Current,
                topic,
                dr.Partition.Value,
                dr.Offset.Value,
                _optionsMonitor.CurrentValue.ClientId);

            LogProducerPublished(_logger, topic, dr.Partition.Value, dr.Offset.Value);
            return MapDeliveryStatus(dr.Status);
        }
        catch (ProduceException<byte[], byte[]> ex)
        {
            return HandleProduceException(ex, producer, topic, envelope.Headers.MessageId);
        }
        catch (KafkaException ex)
        {
            return MapKafkaException(ex);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable, "kafka: cancelled"));
        }
    }

    public async Task<Outcome> PublishBatchAsync(
        IReadOnlyCollection<EventEnvelope> envelopes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);
        if (envelopes.Count == 0) return Outcome.Success();

        var producer = _factory.GetOrCreate();
        var results = new Outcome?[envelopes.Count];
        var index = 0;
        var index0 = 0;

        foreach (var envelope in envelopes)
        {
            if (envelope is null)
            {
                return Outcome.Failure(new Error(
                    ErrorCatalog.ValidationFailed, ErrorCategory.Validation,
                    $"envelopes[{index0}]: batch contains a null envelope."));
            }
            index0++;
        }

        foreach (var envelope in envelopes)
        {
            var currentIndex = index++;
            var message = KafkaMessageMapper.ToKafkaMessage(envelope);
            var topic = envelope.Headers.Topic;
            var messageId = envelope.Headers.MessageId;

            try
            {
                producer.Produce(topic, message, dr =>
                {
                    results[currentIndex] = dr.Error.IsError
                        ? MapError(dr.Error, producer)
                        : MapDeliveryStatus(dr.Status);
                });
            }
            catch (ProduceException<byte[], byte[]> ex)
            {
                results[currentIndex] = HandleProduceException(ex, producer, topic, messageId);
            }
            catch (KafkaException ex)
            {
                results[currentIndex] = MapKafkaException(ex);
            }
        }

        try
        {
            var flushTimeout = _optionsMonitor.CurrentValue.ProducerFlushTimeout;
            if (flushTimeout > TimeSpan.Zero)
                producer.Flush(flushTimeout);
            else
                producer.Flush(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable, "kafka: cancelled"));
        }
        catch (KafkaException ex)
        {
            return MapKafkaException(ex);
        }

        foreach (var r in results)
        {
            if (r is null) continue;
            if (!r.Value.IsSuccess) return r.Value;
        }
        return Outcome.Success();
    }

    private static Outcome MapDeliveryStatus(PersistenceStatus status) => status switch
    {
        PersistenceStatus.Persisted => Outcome.Success(),
        PersistenceStatus.NotPersisted => Outcome.Failure(new Error(
            ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable, "kafka: not persisted")),
        PersistenceStatus.PossiblyPersisted => Outcome.Failure(new Error(
            ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable, "kafka: possibly persisted")),
        _ => Outcome.Failure(new Error(
            ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable,
            $"kafka: unknown persistence status {status}")),
    };

    private Outcome HandleProduceException(
        ProduceException<byte[], byte[]> ex,
        IProducer<byte[], byte[]> producer,
        string topic,
        Guid messageId)
    {
        if (ex.Error.IsFatal)
        {
            _factory.MarkFaulted(producer);
            return Outcome.Failure(new Error(
                ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
                $"kafka: fatal ({ex.Error.Code}) {ex.Error.Reason}", ex));
        }

        if (ex.Error.Code == KafkaErrorCode.MsgSizeTooLarge)
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.BusinessRuleViolated, ErrorCategory.BusinessRule,
                $"POISON: message too large for topic {topic} (messageId={messageId:D})", ex));
        }

        if (IsAuthorizationError(ex.Error.Code))
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.AuthzForbidden, ErrorCategory.Forbidden,
                $"kafka: authorization denied ({ex.Error.Code}) {ex.Error.Reason}", ex));
        }

        return Outcome.Failure(new Error(
            ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable,
            $"kafka: {ex.Error.Reason}", ex));
    }

    private Outcome MapError(KafkaError error, IProducer<byte[], byte[]> producer)
    {
        if (error.IsFatal)
        {
            _factory.MarkFaulted(producer);
            return Outcome.Failure(new Error(
                ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
                $"kafka: fatal ({error.Code}) {error.Reason}"));
        }

        if (error.Code == KafkaErrorCode.MsgSizeTooLarge)
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.BusinessRuleViolated, ErrorCategory.BusinessRule,
                "POISON: message too large"));
        }

        if (IsAuthorizationError(error.Code))
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.AuthzForbidden, ErrorCategory.Forbidden,
                $"kafka: authorization denied ({error.Code}) {error.Reason}"));
        }

        return Outcome.Failure(new Error(
            ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable,
            $"kafka: {error.Reason}"));
    }

    private static Outcome MapKafkaException(KafkaException ex) =>
        ex.Error.IsFatal
            ? Outcome.Failure(new Error(
                ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
                $"kafka: fatal ({ex.Error.Code}) {ex.Error.Reason}", ex))
            : Outcome.Failure(new Error(
                ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable,
                $"kafka: {ex.Error.Reason}", ex));

    private static bool IsAuthorizationError(KafkaErrorCode code) =>
        code == KafkaErrorCode.TopicAuthorizationFailed ||
        code == KafkaErrorCode.GroupAuthorizationFailed ||
        code == KafkaErrorCode.ClusterAuthorizationFailed ||
        code == KafkaErrorCode.SaslAuthenticationFailed;

    [LoggerMessage(EventId = 301, Level = LogLevel.Debug,
        Message = "Kafka producer published {topic}/{partition}@{offset}")]
    private static partial void LogProducerPublished(
        ILogger logger, string topic, int partition, long offset);
}
