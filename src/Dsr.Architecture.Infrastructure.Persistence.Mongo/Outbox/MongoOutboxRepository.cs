using Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Errors;
using Dsr.Architecture.Result;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Outbox;

/// <summary>
/// MongoDB implementation of the outbox repository.
/// </summary>
public class MongoOutboxRepository<TContext> : IOutboxRepository
    where TContext : MongoDbContext
{
    private readonly IMongoCollection<OutboxMessage> _collection;
    private readonly ILogger<MongoOutboxRepository<TContext>> _logger;

    public MongoOutboxRepository(TContext context, ILogger<MongoOutboxRepository<TContext>> logger)
    {
        _collection = context.GetCollection<OutboxMessage>("outbox");
        _logger = logger;
    }

    public async Task<Outcome> AddAsync(
        OutboxMessage message,
        IClientSessionHandle? session = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (session is not null)
                await _collection.InsertOneAsync(session, message, cancellationToken: cancellationToken).ConfigureAwait(false);
            else
                await _collection.InsertOneAsync(message, cancellationToken: cancellationToken).ConfigureAwait(false);

            return Outcome.Success();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add outbox message.");
            return Outcome.Failure(MongoErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<IReadOnlyList<OutboxMessage>>> GetPendingAsync(
        int maxCount,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var filter = Builders<OutboxMessage>.Filter.And(
                Builders<OutboxMessage>.Filter.Eq(m => m.Status, OutboxMessageStatus.Pending),
                Builders<OutboxMessage>.Filter.Or(
                    Builders<OutboxMessage>.Filter.Lte(m => m.ScheduledAt, DateTime.UtcNow),
                    Builders<OutboxMessage>.Filter.Eq(m => m.ScheduledAt, (DateTime?)null),
                    Builders<OutboxMessage>.Filter.Exists(m => m.ScheduledAt, false)
                )
            );

            var update = Builders<OutboxMessage>.Update
                .Set(m => m.Status, OutboxMessageStatus.InProgress)
                .Set(m => m.LastAttemptAt, DateTime.UtcNow);

            var options = new FindOneAndUpdateOptions<OutboxMessage>
            {
                ReturnDocument = ReturnDocument.After,
                Sort = Builders<OutboxMessage>.Sort.Ascending(m => m.CreatedAt)
            };

            var claimed = new List<OutboxMessage>(maxCount);
            for (var i = 0; i < maxCount; i++)
            {
                var msg = await _collection.FindOneAndUpdateAsync(filter, update, options, cancellationToken).ConfigureAwait(false);
                if (msg is null)
                    break;

                claimed.Add(msg);
            }

            return Outcome<IReadOnlyList<OutboxMessage>>.Success(claimed);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get pending outbox messages.");
            return Outcome<IReadOnlyList<OutboxMessage>>.Failure(MongoErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome> MarkCompletedAsync(
        ObjectId messageId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var filter = Builders<OutboxMessage>.Filter.Eq(m => m.Id, messageId);
            var update = Builders<OutboxMessage>.Update
                .Set(m => m.Status, OutboxMessageStatus.Completed)
                .Set(m => m.LastAttemptAt, DateTime.UtcNow);

            var result = await _collection.UpdateOneAsync(filter, update, cancellationToken: cancellationToken).ConfigureAwait(false);

            if (result.ModifiedCount == 0)
            {
                return Outcome.Failure(new Error(
                    ErrorCatalog.ResourceNotFound,
                    ErrorCategory.NotFound,
                    "Message not found or already in a terminal state."));
            }

            return Outcome.Success();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to mark outbox message as completed.");
            return Outcome.Failure(MongoErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome> MarkFailedAsync(
        ObjectId messageId,
        string error,
        DateTime scheduledAt,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var filter = Builders<OutboxMessage>.Filter.Eq(m => m.Id, messageId);
            var update = Builders<OutboxMessage>.Update
                .Set(m => m.Status, OutboxMessageStatus.Pending)
                .Set(m => m.ScheduledAt, scheduledAt)
                .Set(m => m.LastAttemptAt, DateTime.UtcNow)
                .Set(m => m.LastError, error)
                .Inc(m => m.RetryCount, 1);

            var result = await _collection.UpdateOneAsync(filter, update, cancellationToken: cancellationToken).ConfigureAwait(false);

            if (result.ModifiedCount == 0)
            {
                return Outcome.Failure(new Error(
                    ErrorCatalog.ResourceNotFound,
                    ErrorCategory.NotFound,
                    "Message not found."));
            }

            return Outcome.Success();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to mark outbox message as failed.");
            return Outcome.Failure(MongoErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome> MarkDeadLetterAsync(
        ObjectId messageId,
        string error,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var filter = Builders<OutboxMessage>.Filter.Eq(m => m.Id, messageId);
            var update = Builders<OutboxMessage>.Update
                .Set(m => m.Status, OutboxMessageStatus.DeadLetter)
                .Set(m => m.LastAttemptAt, DateTime.UtcNow)
                .Set(m => m.LastError, error);

            var result = await _collection.UpdateOneAsync(filter, update, cancellationToken: cancellationToken).ConfigureAwait(false);

            if (result.ModifiedCount == 0)
            {
                return Outcome.Failure(new Error(
                    ErrorCatalog.ResourceNotFound,
                    ErrorCategory.NotFound,
                    "Message not found."));
            }

            _logger.LogWarning(
                "Message {MessageId} moved to dead letter queue: {Error}", messageId, error);

            return Outcome.Success();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to mark outbox message as dead letter.");
            return Outcome.Failure(MongoErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<int>> DeleteProcessedAsync(
        DateTime olderThan,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var filter = Builders<OutboxMessage>.Filter.And(
                Builders<OutboxMessage>.Filter.In(
                    m => m.Status,
                    new[] { OutboxMessageStatus.Completed, OutboxMessageStatus.DeadLetter }),
                Builders<OutboxMessage>.Filter.Lt(m => m.LastAttemptAt, (DateTime?)olderThan)
            );

            var result = await _collection.DeleteManyAsync(filter, cancellationToken).ConfigureAwait(false);
            return Outcome<int>.Success((int)result.DeletedCount);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete processed outbox messages.");
            return Outcome<int>.Failure(MongoErrorTranslator.Translate(ex));
        }
    }
}
