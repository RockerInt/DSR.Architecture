namespace Dsr.Architecture.Eda.Tests.Infrastructure;

/// <summary>
/// In-process retry executor for testing retry chains without a real broker.
/// Retries only on <see cref="TransientEventException"/>. Permanent failures are not retried.
/// Supports exponential backoff simulation via recorded attempt timestamps.
/// </summary>
internal sealed class InProcessRetryExecutor
{
    private readonly int _maxAttempts;
    private readonly TimeSpan _initialDelay;
    private readonly List<(int Attempt, DateTime Timestamp, bool Succeeded, Exception? Exception)> _log = [];

    public IReadOnlyList<(int Attempt, DateTime Timestamp, bool Succeeded, Exception? Exception)> AttemptLog =>
        _log.AsReadOnly();

    public int TotalAttempts => _log.Count;
    public int SuccessfulAttempts => _log.Count(a => a.Succeeded);
    public int FailedAttempts => _log.Count(a => !a.Succeeded);

    public InProcessRetryExecutor(int maxAttempts, TimeSpan? initialDelay = null)
    {
        _maxAttempts = maxAttempts;
        _initialDelay = initialDelay ?? TimeSpan.FromMilliseconds(10);
    }

    public async Task<bool> ExecuteWithRetryAsync<TEvent>(
        TEvent @event,
        Func<TEvent, CancellationToken, Task> handler,
        CancellationToken cancellationToken = default)
        where TEvent : IDomainEvent
    {
        for (var attempt = 1; attempt <= _maxAttempts; attempt++)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                await handler(@event, cancellationToken).ConfigureAwait(false);
                _log.Add((attempt, DateTime.UtcNow, true, null));
                return true;
            }
            catch (PermanentEventException ex)
            {
                _log.Add((attempt, DateTime.UtcNow, false, ex));
                return false; // Do not retry permanent failures
            }
            catch (TransientEventException ex)
            {
                _log.Add((attempt, DateTime.UtcNow, false, ex));

                if (attempt < _maxAttempts)
                {
                    var delay = TimeSpan.FromTicks(_initialDelay.Ticks * (1L << (attempt - 1)));
                    if (delay > TimeSpan.FromSeconds(5))
                        delay = TimeSpan.FromSeconds(5);

                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return false;
    }
}
