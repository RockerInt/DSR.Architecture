using Dsr.Architecture.Result;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Outbox;

/// <summary>
/// Background service that processes outbox messages.
/// Uses IServiceScopeFactory to resolve scoped dependencies per batch, preventing
/// the captive-dependency problem (singleton holding a scoped IOutboxRepository).
/// </summary>
public class OutboxDispatcher : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly OutboxDispatcherOptions _options;
    private readonly ILogger<OutboxDispatcher> _logger;

    public OutboxDispatcher(
        IServiceScopeFactory scopeFactory,
        IOptions<OutboxDispatcherOptions> options,
        ILogger<OutboxDispatcher> logger)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Outbox dispatcher started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessBatchAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled error in outbox dispatcher loop.");
            }

            await Task.Delay(_options.PollInterval, stoppingToken).ConfigureAwait(false);
        }

        _logger.LogInformation("Outbox dispatcher stopped.");
    }

    private async Task ProcessBatchAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IOutboxRepository>();
        var handler = scope.ServiceProvider.GetRequiredService<IOutboxMessageHandler>();

        var pending = await repository.GetPendingAsync(_options.BatchSize, cancellationToken).ConfigureAwait(false);

        if (!pending.IsSuccess || pending.Value is null || pending.Value.Count == 0)
            return;

        _logger.LogDebug("Processing {Count} outbox messages.", pending.Value.Count);

        foreach (var message in pending.Value)
            await ProcessMessageAsync(message, repository, handler, cancellationToken).ConfigureAwait(false);
    }

    private async Task ProcessMessageAsync(
        OutboxMessage message,
        IOutboxRepository repository,
        IOutboxMessageHandler handler,
        CancellationToken cancellationToken)
    {
        try
        {
            _logger.LogDebug("Processing outbox message {Id} ({Type}).", message.Id, message.MessageType);

            var handlerOutcome = await handler.HandleAsync(message, cancellationToken).ConfigureAwait(false);

            if (handlerOutcome.IsSuccess)
            {
                await repository.MarkCompletedAsync(message.Id, cancellationToken).ConfigureAwait(false);
                _logger.LogDebug("Outbox message {Id} completed successfully.", message.Id);
            }
            else
            {
                var errorMessage = string.Join(", ", handlerOutcome.Errors.Select(e => e.Message));
                await HandleFailureAsync(message, errorMessage, repository, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await HandleFailureAsync(message, ex.Message, repository, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task HandleFailureAsync(
        OutboxMessage message,
        string error,
        IOutboxRepository repository,
        CancellationToken cancellationToken)
    {
        var newRetryCount = message.RetryCount + 1;

        if (newRetryCount >= _options.MaxRetryAttempts)
        {
            await repository.MarkDeadLetterAsync(message.Id, error, cancellationToken).ConfigureAwait(false);
            _logger.LogError(
                "Message {Id} moved to dead letter after {RetryCount} failed attempts.",
                message.Id, newRetryCount);
        }
        else
        {
            var backoffSeconds = (int)Math.Pow(_options.BaseRetryDelaySeconds, message.RetryCount);
            var scheduledAt = DateTime.UtcNow.AddSeconds(backoffSeconds);

            await repository.MarkFailedAsync(message.Id, error, scheduledAt, cancellationToken).ConfigureAwait(false);
            _logger.LogWarning(
                "Message {Id} failed (attempt {RetryCount}/{MaxRetries}), retry at {ScheduledAt}: {Error}",
                message.Id, newRetryCount, _options.MaxRetryAttempts, scheduledAt, error);
        }
    }
}

// ──────────────────────────────────────────────────────────────────────────────
// Options
// ──────────────────────────────────────────────────────────────────────────────

public class OutboxDispatcherOptions
{
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

    public int BatchSize { get; set; } = 100;

    public int MaxRetryAttempts { get; set; } = 5;

    public int BaseRetryDelaySeconds { get; set; } = 2;
}

// ──────────────────────────────────────────────────────────────────────────────
// Handler contract
// ──────────────────────────────────────────────────────────────────────────────

/// <summary>
/// Defines the interface for handling outbox messages.
/// Implementations MUST be idempotent — a message may be delivered more than once.
/// </summary>
public interface IOutboxMessageHandler
{
    Task<Outcome> HandleAsync(OutboxMessage message, CancellationToken cancellationToken = default);
}
