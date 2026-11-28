using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Verification;

/// <summary>
/// Background service that runs all registered <see cref="IPersistenceVerificationJob"/>
/// instances on their individual schedules.
///
/// Each job runs independently — a failure in one job does not affect others.
/// Jobs are read-only and designed to have zero impact on production write paths.
/// </summary>
internal sealed class PersistenceVerificationHostedService : BackgroundService
{
    private readonly IReadOnlyList<IPersistenceVerificationJob> _jobs;
    private readonly ILogger<PersistenceVerificationHostedService> _logger;

    public PersistenceVerificationHostedService(
        IEnumerable<IPersistenceVerificationJob> jobs,
        ILogger<PersistenceVerificationHostedService> logger)
    {
        _jobs = jobs.ToList();
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_jobs.Count == 0)
        {
            _logger.LogInformation(
                "PersistenceVerificationHostedService: no jobs registered — service idle.");
            return;
        }

        _logger.LogInformation(
            "PersistenceVerificationHostedService: starting {Count} verification job(s): {Jobs}",
            _jobs.Count,
            string.Join(", ", _jobs.Select(j => j.Name)));

        // Launch each job on its own independent timer loop
        var jobTasks = _jobs.Select(job => RunJobLoopAsync(job, stoppingToken));
        await Task.WhenAll(jobTasks).ConfigureAwait(false);
    }

    private async Task RunJobLoopAsync(IPersistenceVerificationJob job, CancellationToken ct)
    {
        // Stagger job starts to avoid thundering herd on service boot
        var stagger = TimeSpan.FromSeconds(Random.Shared.Next(0, 30));
        await Task.Delay(stagger, ct).ConfigureAwait(false);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                // V12 Fix #8: Per-job timeout to prevent hung jobs from blocking shutdown
                var timeout = TimeSpan.FromMilliseconds(
                    Math.Min(job.Interval.TotalMilliseconds * 2, 60_000));
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(timeout);

                await job.ExecuteAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (OperationCanceledException)
            {
                // Job timed out — log and continue
                _logger.LogWarning(
                    "PersistenceVerificationHostedService: job '{Job}' timed out and was cancelled.",
                    job.Name);
            }
            catch (Exception ex)
            {
                // A failing verification job must never crash the host
                _logger.LogError(ex,
                    "PersistenceVerificationHostedService: job '{Job}' threw an unhandled exception. " +
                    "It will be retried after its normal interval.",
                    job.Name);
            }

            try
            {
                await Task.Delay(job.Interval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
        }

        _logger.LogInformation(
            "PersistenceVerificationHostedService: job '{Job}' stopped.",
            job.Name);
    }
}
