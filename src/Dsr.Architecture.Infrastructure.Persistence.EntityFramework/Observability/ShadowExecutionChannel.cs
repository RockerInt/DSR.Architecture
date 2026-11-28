using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;

/// <summary>
/// Bounded work queue for shadow execution. Provides backpressure when shadow
/// work exceeds capacity — excess items are dropped (not blocked), preserving
/// primary query latency.
///
/// V12 Fix #1: Replaces fire-and-forget pattern in ShadowSpecificationExecutor
/// to prevent thread pool starvation and connection exhaustion under load.
///
/// V13 Fix: Removed stoppingToken from Task.Run to prevent semaphore leak.
/// When Task.Run(delegate, ct) throws OperationCanceledException BEFORE the
/// delegate begins executing, the finally block never runs and the semaphore
/// slot is permanently lost. This causes progressive deadlock under shutdown.
/// </summary>
internal sealed class ShadowExecutionChannel : BackgroundService
{
    private readonly Channel<Func<CancellationToken, Task>> _channel;
    private readonly ILogger<ShadowExecutionChannel> _logger;
    private readonly int _maxConcurrency;
    private long _droppedCount;
    private long _enqueuedCount;
    private long _executedCount;
    private long _failedCount;

    // Observability metrics (System.Diagnostics.Metrics). One Meter per channel instance,
    // under the same name, so exporters see the same instruments while each instance's
    // measurements stay attributable. The channel is a DI singleton, so production has one.
    internal const string MeterName = "Dsr.Architecture.Persistence.Shadow";
    private readonly Meter _meter;
    private readonly Counter<long> _enqueuedCounter;
    private readonly Counter<long> _droppedCounter;
    private readonly Counter<long> _executedCounter;
    private readonly Counter<long> _failedCounter;

    public ShadowExecutionChannel(
        ILogger<ShadowExecutionChannel> logger,
        int capacity = 64,
        int maxConcurrency = 4)
    {
        _logger = logger;
        _maxConcurrency = maxConcurrency;
        _meter = new Meter(MeterName, "1.0.0");
        _enqueuedCounter = _meter.CreateCounter<long>("shadow_tasks_enqueued", description: "Total shadow tasks enqueued");
        _droppedCounter = _meter.CreateCounter<long>("shadow_tasks_dropped", description: "Total shadow tasks dropped due to backpressure");
        _executedCounter = _meter.CreateCounter<long>("shadow_tasks_executed", description: "Total shadow tasks executed successfully");
        _failedCounter = _meter.CreateCounter<long>("shadow_tasks_failed", description: "Total shadow tasks that failed with exceptions");
        _channel = Channel.CreateBounded<Func<CancellationToken, Task>>(
            new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = false,
                SingleWriter = false
            });
    }

    public bool TryEnqueue(Func<CancellationToken, Task> work)
    {
        if (_channel.Writer.TryWrite(work))
        {
            Interlocked.Increment(ref _enqueuedCount);
            _enqueuedCounter.Add(1);
            return true;
        }

        Interlocked.Increment(ref _droppedCount);
        _droppedCounter.Add(1);
        return false;
    }

    public long DroppedCount => Interlocked.Read(ref _droppedCount);
    public long EnqueuedCount => Interlocked.Read(ref _enqueuedCount);
    public long ExecutedCount => Interlocked.Read(ref _executedCount);
    public long FailedCount => Interlocked.Read(ref _failedCount);

    /// <summary>This instance's meter; lets tests listen to one channel only.</summary>
    internal Meter Meter => _meter;

    public override void Dispose()
    {
        _meter.Dispose();
        base.Dispose();
    }
    internal int MaxConcurrency => _maxConcurrency;

    [SuppressMessage("Reliability", "CA2016:Forward the CancellationToken parameter to methods that take one", Justification = "Temporary: forwarding stoppingToken to Task.Run changes cancellation behaviour. Tracked as FS-ARCH-C-04, expires 2027-02-28.")]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var semaphore = new SemaphoreSlim(_maxConcurrency);

        await foreach (var work in _channel.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            await semaphore.WaitAsync(stoppingToken).ConfigureAwait(false);

            // V13 CRITICAL FIX: Do NOT pass stoppingToken to Task.Run.
            //
            // If stoppingToken is cancelled between WaitAsync returning and
            // Task.Run scheduling the delegate, Task.Run throws
            // OperationCanceledException WITHOUT ever entering the delegate.
            // The finally { semaphore.Release() } never runs → permanent
            // semaphore slot leak → progressive deadlock → host shutdown timeout.
            //
            // Instead, pass stoppingToken INTO the work delegate so cancellation
            // is cooperative inside the try/catch/finally block.
            _ = Task.Run(async () =>
            {
                try
                {
                    await work(stoppingToken).ConfigureAwait(false);
                    Interlocked.Increment(ref _executedCount);
                    _executedCounter.Add(1);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    // Host shutting down — expected, not a failure
                }
                catch (Exception ex)
                {
                    Interlocked.Increment(ref _failedCount);
                    _failedCounter.Add(1);
                    _logger.LogError(ex, "Shadow execution failed");
                }
                finally
                {
                    semaphore.Release();
                }
            });
        }
    }
}
