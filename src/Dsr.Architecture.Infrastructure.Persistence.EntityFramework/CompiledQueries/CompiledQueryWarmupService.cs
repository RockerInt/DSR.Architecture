using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;

/// <summary>
/// Hosted service that preloads known specifications into the compiled query cache
/// at application startup to avoid cold-start latency on first request.
/// </summary>
public class CompiledQueryWarmupService : IHostedService
{
    private readonly CompiledQueryCache _cache;
    private readonly ILogger<CompiledQueryWarmupService> _logger;
    private readonly CompiledQueryWarmupOptions _options;

    public CompiledQueryWarmupService(
        CompiledQueryCache cache,
        ILogger<CompiledQueryWarmupService> logger,
        CompiledQueryWarmupOptions options)
    {
        _cache = cache;
        _logger = logger;
        _options = options;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("Compiled query warmup is disabled.");
            return Task.CompletedTask;
        }

        _logger.LogInformation(
            "Warming {Count} compiled query specifications...",
            _options.SpecificationFactories.Count);

        var sw = Stopwatch.StartNew();

        foreach (var factory in _options.SpecificationFactories)
        {
            try
            {
                factory.Invoke(_cache);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Failed to warm compiled query: {Factory}", factory.Method.Name);
            }
        }

        sw.Stop();
        _logger.LogInformation(
            "Compiled query warmup complete. {Count} queries warmed in {ElapsedMs}ms",
            _options.SpecificationFactories.Count, sw.ElapsedMilliseconds);

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// Configuration for compiled query warmup.
/// </summary>
public class CompiledQueryWarmupOptions
{
    /// <summary>
    /// Gets or sets whether warmup is enabled. Defaults to true.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets the list of factories that will pre-populate the compiled query cache.
    /// </summary>
    public List<Action<CompiledQueryCache>> SpecificationFactories { get; } = [];
}
