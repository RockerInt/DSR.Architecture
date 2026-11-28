using System.Text.Json;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox;
using Dsr.Architecture.Result;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework;

/// <summary>
/// EF Core <see cref="IOutboxStore"/>. Co-transactional with the caller's
/// <c>DbContext</c>: <see cref="EnqueueAsync"/> only adds to the change
/// tracker — the caller's existing <c>SaveChangesAsync</c> commits the row
/// alongside the aggregate. Dispatcher-side methods own their own
/// SaveChanges. RowVersion concurrency token prevents duplicate leases.
/// </summary>
internal sealed partial class EfOutboxStore : IOutboxStore
{
    private readonly DbContext _context;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<EfOutboxStore> _logger;
    private readonly DbSet<OutboxMessageEntity> _set;

    public EfOutboxStore(
        DbContext context,
        TimeProvider timeProvider,
        ILogger<EfOutboxStore> logger)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _context = context;
        _timeProvider = timeProvider;
        _logger = logger;
        _set = context.Set<OutboxMessageEntity>();
    }

    public async Task<Outcome> EnqueueAsync(
        EventEnvelope envelope,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        try
        {
            var headers = envelope.Headers;

            string headersJson;
            try
            {
                headersJson = JsonSerializer.Serialize(
                    headers, EnvelopeHeadersJsonContext.Default.EnvelopeHeaders);
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException(
                    $"EDA outbox: header serialization failed for message " +
                    $"{headers.MessageId}. This is a programmer error — ensure " +
                    $"EnvelopeHeaders.Extensions contains only serializable values. " +
                    $"The caller's unit of work MUST be rolled back.",
                    ex);
            }

            var entity = new OutboxMessageEntity
            {
                MessageId = headers.MessageId,
                MessageType = headers.MessageType,
                SchemaVersion = headers.SchemaVersion,
                Topic = headers.Topic,
                ContentType = headers.ContentType,
                Payload = envelope.Body.ToArray(),
                HeadersJson = headersJson,
                Status = OutboxMessageStatus.Pending,
                DeliveryAttempt = 0,
                CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
                IdempotencyKey = headers.IdempotencyKey,
            };

            await _set.AddAsync(entity, cancellationToken).ConfigureAwait(false);
            return Outcome.Success();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.PersistenceTransient,
                ErrorCategory.Unavailable,
                "Outbox enqueue cancelled."));
        }
    }

    public async Task<Outcome<IReadOnlyList<OutboxRecord>>> LeasePendingAsync(
        int batchSize,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default)
    {
        if (batchSize <= 0)
            return Outcome<IReadOnlyList<OutboxRecord>>.Failure(new Error(
                ErrorCatalog.ValidationFailed,
                ErrorCategory.Validation,
                "Batch size must be positive."));

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var leaseEnd = now + leaseDuration;

        try
        {
            var candidates = await _set
                .Where(e => e.Status == OutboxMessageStatus.Pending
                    || (e.Status == OutboxMessageStatus.Failed
                        && e.NextAttemptAtUtc != null
                        && e.NextAttemptAtUtc <= now)
                    || (e.Status == OutboxMessageStatus.InProgress
                        && e.LeasedUntilUtc != null
                        && e.LeasedUntilUtc <= now))
                .OrderBy(e => e.CreatedAtUtc)
                .Take(batchSize)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var leased = new List<OutboxRecord>(candidates.Count);
            foreach (var entity in candidates)
            {
                entity.Status = OutboxMessageStatus.InProgress;
                entity.LeasedUntilUtc = leaseEnd;
                entity.DeliveryAttempt++;
                entity.LastAttemptAtUtc = now;

                try
                {
                    await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (DbUpdateConcurrencyException)
                {
                    _context.Entry(entity).State = EntityState.Detached;
                    continue;
                }

                try
                {
                    leased.Add(BuildRecord(entity));
                }
                catch (OutboxHeaderDeserializationException ex)
                {
                    LogHeaderDeserializationFailed(_logger, ex, entity.MessageId);
                    _context.Entry(entity).State = EntityState.Detached;
                }
            }

            return Outcome<IReadOnlyList<OutboxRecord>>.Success(leased);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Outcome<IReadOnlyList<OutboxRecord>>.Failure(new Error(
                ErrorCatalog.PersistenceTransient,
                ErrorCategory.Unavailable,
                "Outbox lease cancelled."));
        }
    }

    public async Task<Outcome> MarkSentAsync(
        Guid messageId,
        CancellationToken cancellationToken = default)
    {
        var entity = await _set.FindAsync([messageId], cancellationToken).ConfigureAwait(false);
        if (entity is null)
        {
            LogEntityMissing(_logger, messageId, nameof(MarkSentAsync));
            return Outcome.Failure(new Error(
                ErrorCatalog.ResourceNotFound,
                ErrorCategory.NotFound,
                $"Outbox message {messageId} not found."));
        }

        entity.Status = OutboxMessageStatus.Completed;
        entity.LeasedUntilUtc = null;
        entity.LastError = null;

        return await SaveAndMapAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Outcome> MarkFailedAsync(
        Guid messageId,
        string errorMessage,
        DateTime nextAttemptAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorMessage);

        var entity = await _set.FindAsync([messageId], cancellationToken).ConfigureAwait(false);
        if (entity is null)
        {
            LogEntityMissing(_logger, messageId, nameof(MarkFailedAsync));
            return Outcome.Failure(new Error(
                ErrorCatalog.ResourceNotFound,
                ErrorCategory.NotFound,
                $"Outbox message {messageId} not found."));
        }

        entity.Status = OutboxMessageStatus.Failed;
        entity.LeasedUntilUtc = null;
        entity.LastError = Truncate(errorMessage, 4096);
        entity.NextAttemptAtUtc = nextAttemptAtUtc;

        return await SaveAndMapAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Outcome> MoveToDeadLetterAsync(
        Guid messageId,
        string errorMessage,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorMessage);

        var entity = await _set.FindAsync([messageId], cancellationToken).ConfigureAwait(false);
        if (entity is null)
        {
            LogEntityMissing(_logger, messageId, nameof(MoveToDeadLetterAsync));
            return Outcome.Failure(new Error(
                ErrorCatalog.ResourceNotFound,
                ErrorCategory.NotFound,
                $"Outbox message {messageId} not found."));
        }

        entity.Status = OutboxMessageStatus.DeadLetter;
        entity.LeasedUntilUtc = null;
        entity.NextAttemptAtUtc = null;
        entity.LastError = Truncate(errorMessage, 4096);

        return await SaveAndMapAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Outcome<int>> PurgeProcessedAsync(
        DateTime olderThanUtc,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var count = await _set
                .Where(e => e.Status == OutboxMessageStatus.Completed
                    && e.CreatedAtUtc < olderThanUtc)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
            return Outcome<int>.Success(count);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Outcome<int>.Failure(new Error(
                ErrorCatalog.PersistenceTransient,
                ErrorCategory.Unavailable,
                "Outbox purge cancelled."));
        }
    }

    private async Task<Outcome> SaveAndMapAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return Outcome.Success();
        }
        catch (DbUpdateConcurrencyException ex)
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.PersistenceConcurrency,
                ErrorCategory.Concurrency,
                $"Outbox row was modified concurrently: {ex.Message}",
                ex));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.PersistenceTransient,
                ErrorCategory.Unavailable,
                "Outbox save cancelled."));
        }
    }

    private static string? Truncate(string? value, int maxLength)
        => value is null || value.Length <= maxLength ? value : value[..maxLength];

    private static OutboxRecord BuildRecord(OutboxMessageEntity entity)
    {
        EnvelopeHeaders headers;
        try
        {
            headers = JsonSerializer.Deserialize(
                entity.HeadersJson, EnvelopeHeadersJsonContext.Default.EnvelopeHeaders)
                ?? throw new OutboxHeaderDeserializationException(
                    entity.MessageId,
                    $"Deserializer returned null for headers of message {entity.MessageId}.",
                    inner: null);
        }
        catch (JsonException ex)
        {
            throw new OutboxHeaderDeserializationException(
                entity.MessageId,
                $"Headers JSON for message {entity.MessageId} is malformed and cannot be " +
                $"deserialized. Row is poisoned and must be manually dead-lettered.",
                ex);
        }

        var envelope = new EventEnvelope(headers, entity.Payload);

        return new OutboxRecord(
            MessageId: entity.MessageId,
            Envelope: envelope,
            DeliveryAttempt: entity.DeliveryAttempt,
            CreatedAtUtc: entity.CreatedAtUtc,
            LastAttemptAtUtc: entity.LastAttemptAtUtc,
            LastError: entity.LastError);
    }

    [LoggerMessage(EventId = 300, Level = LogLevel.Warning,
        Message = "EDA EF outbox: entity {messageId} not found in {operation}")]
    private static partial void LogEntityMissing(
        ILogger logger, Guid messageId, string operation);

    [LoggerMessage(EventId = 301, Level = LogLevel.Critical,
        Message = "EDA EF outbox: header deserialization failed for {messageId} — row skipped and will be re-leased on lease expiry until an operator manually dead-letters it")]
    private static partial void LogHeaderDeserializationFailed(
        ILogger logger, Exception exception, Guid messageId);
}
