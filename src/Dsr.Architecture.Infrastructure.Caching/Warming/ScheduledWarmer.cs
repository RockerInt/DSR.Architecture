// Dsr.Architecture.Infrastructure.Caching/Warming/ScheduledWarmer.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Caching.Warming;

/// <summary>
/// Background service that periodically executes scheduled warm entries.
/// Each entry is refreshed on its configured interval independently.
/// </summary>
public class ScheduledWarmer : BackgroundService
{
    private readonly ICacheWarmer _cacheWarmer;
    private readonly IEnumerable<ScheduledWarmEntry> _scheduledEntries;
    private readonly ILogger<ScheduledWarmer>? _logger;

    public ScheduledWarmer(
        ICacheWarmer cacheWarmer,
        IEnumerable<ScheduledWarmEntry> scheduledEntries,
        ILogger<ScheduledWarmer>? logger = null)
    {
        _cacheWarmer = cacheWarmer;
        _scheduledEntries = scheduledEntries;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_scheduledEntries.Any())
        {
            _logger?.LogInformation("No scheduled warm entries configured; ScheduledWarmer is idle");
            return;
        }

        _logger?.LogInformation(
            "ScheduledWarmer started with {Count} scheduled entries",
            _scheduledEntries.Count());

        // Execute once immediately on startup
        await WarmAllAsync(stoppingToken).ConfigureAwait(false);

        while (!stoppingToken.IsCancellationRequested)
        {
            // Sleep until the next entry is due
            var nextRun = GetNextRunInterval();
            _logger?.LogDebug("Next scheduled warming in {Interval:g}", nextRun);

            try
            {
                await Task.Delay(nextRun, stoppingToken).ConfigureAwait(false);
            }
            catch (TaskCanceledException)
            {
                break;
            }

            await WarmAllAsync(stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task WarmAllAsync(CancellationToken cancellationToken)
    {
        var entries = _scheduledEntries.Select(s => s.Entry).ToArray();
        await _cacheWarmer.WarmAsync(entries, cancellationToken).ConfigureAwait(false);
    }

    private TimeSpan GetNextRunInterval()
    {
        // Use the shortest interval across all scheduled entries
        // so no entry stays stale longer than its configured interval
        var intervals = _scheduledEntries.Select(s => s.Interval).ToList();
        return intervals.Count > 0 ? intervals.Min() : TimeSpan.FromMinutes(30);
    }
}
