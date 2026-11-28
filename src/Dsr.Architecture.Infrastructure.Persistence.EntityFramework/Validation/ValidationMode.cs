using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation;

/// <summary>
/// Controls whether and how validation is performed after query execution.
/// Zero overhead when disabled: <see cref="ValidateIfActiveAsync{T}"/> returns immediately.
/// </summary>
internal sealed class ValidationMode
{
    private readonly IValidationStrategy? _strategy;
    private readonly double _sampleRate;
    private readonly ILogger<ValidationMode> _logger;

    // Thread-safe counter for reservoir sampling
    private long _requestCount;

    public ValidationMode(
        PersistenceFeatureFlags flags,
        IValidationStrategy? strategy,
        ILogger<ValidationMode> logger)
    {
        _strategy = flags.EnableValidationMode ? strategy : null;
        _sampleRate = flags.ShadowSampleRate;
        _logger = logger;
    }

    public bool IsActive => _strategy is not null;

    public async Task ValidateIfActiveAsync<T>(
        QueryPlan.QueryPlan plan,
        T newResult,
        CancellationToken ct) where T : class
    {
        if (_strategy is null)
            return;

        if (!ShouldSample())
            return;

        try
        {
            await _strategy.ValidateAsync(plan, newResult, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not MigrationMismatchException)
        {
            // Validation failures must not break the primary execution path
            _logger.LogWarning(ex,
                "Validation failed for {SpecType} ({QueryKind}) — suppressed",
                plan.SpecificationType.Name, plan.Kind);
        }
    }

    private bool ShouldSample()
    {
        if (_sampleRate >= 1.0)
            return true;
        if (_sampleRate <= 0.0)
            return false;

        var count = Interlocked.Increment(ref _requestCount);
        return (count % (long)(1.0 / _sampleRate)) == 0;
    }
}
