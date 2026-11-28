using System.Diagnostics;
using System.Linq.Expressions;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Enums;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;

/// <summary>
/// Shadow mode executor: runs both old and new pipelines concurrently,
/// returns the old pipeline result to the caller, and compares results in background.
///
/// This is the CORE migration safety mechanism. Zero behavioral change to users
/// while the new pipeline is validated against production traffic.
///
/// V13 Fixes:
/// - CRIT-02: Removed fire-and-forget fallback. ShadowExecutionChannel is now REQUIRED
///   when ShadowModeEnabled=true. Fail-fast at construction prevents misconfiguration.
/// - CRIT-03: Replaced instance Random with Random.Shared for thread-safety.
/// </summary>
internal sealed class ShadowSpecificationExecutor : ICompiledSpecificationExecutor
{
    private readonly ICompiledSpecificationExecutor _primary;    // OLD pipeline (returned to caller)
    private readonly ISpecificationEvaluator _candidate;          // NEW pipeline (compared in background)
    private readonly ILogger<ShadowSpecificationExecutor> _logger;
    private readonly PersistenceFeatureFlags _flags;
    private readonly IServiceProvider _serviceProvider;
    private readonly ShadowExecutionChannel? _shadowChannel;

    public ShadowSpecificationExecutor(
        ICompiledSpecificationExecutor primary,
        ISpecificationEvaluator candidate,
        ILogger<ShadowSpecificationExecutor> logger,
        PersistenceFeatureFlags flags,
        IServiceProvider serviceProvider,
        ShadowExecutionChannel? shadowChannel = null)
    {
        _primary = primary;
        _candidate = candidate;
        _logger = logger;
        _flags = flags;
        _serviceProvider = serviceProvider;
        _shadowChannel = shadowChannel;

        // V13 FAIL-FAST GUARDRAIL: Prevent misconfiguration that would silently
        // disable shadow mode in production. If shadow mode is enabled but the
        // channel is not registered, this is a DI wiring bug that must be caught
        // at startup — not discovered via missing observability data weeks later.
        if (_flags.ShadowModeEnabled && _shadowChannel is null)
        {
            throw new InvalidOperationException(
                "ShadowModeEnabled requires ShadowExecutionChannel to be registered. " +
                "Call AddCompiledQueriesPersistence() with ShadowModeEnabled=true to register " +
                "the channel, or disable ShadowModeEnabled.");
        }
    }

    // V13 Fix CRIT-03: Use Random.Shared instead of instance Random.
    // System.Random is NOT thread-safe. Under concurrent access, internal state
    // corruption causes NextDouble() to return 0.0 permanently, silently
    // disabling all shadow sampling. Random.Shared is thread-safe in .NET 6+.
    private bool ShouldSample()
    {
        if (!_flags.ShadowModeEnabled) return false;
        return Random.Shared.NextDouble() < _flags.ShadowSampleRate;
    }

    public async Task<List<TAggregate>> ExecuteAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken cancellationToken)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var primaryResult = await _primary.ExecuteAsync(context, spec, cancellationToken).ConfigureAwait(false);

        if (ShouldSample())
        {
            var contextType = context.GetType();
            EnqueueShadowWork(async shadowCt =>
            {
                await ExecuteShadowListAsync(contextType, spec, primaryResult, typeof(TAggregate).Name, spec.GetType().Name, spec.SpecCardinality, shadowCt).ConfigureAwait(false);
            });
        }

        return primaryResult;
    }

    public async Task<List<TProjected>> ExecuteAsync<TId, TAggregate, TProjected>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken cancellationToken)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var primaryResult = await _primary.ExecuteAsync(context, spec, projection, cancellationToken).ConfigureAwait(false);

        if (ShouldSample())
        {
            var contextType = context.GetType();
            EnqueueShadowWork(async shadowCt =>
            {
                await ExecuteShadowProjectedAsync(contextType, spec, projection, primaryResult, typeof(TAggregate).Name, spec.GetType().Name, spec.SpecCardinality, shadowCt).ConfigureAwait(false);
            });
        }

        return primaryResult;
    }

    public async Task<T> ExecuteScalarAsync<T, TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken cancellationToken)
        where T : struct
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var primaryResult = await _primary.ExecuteScalarAsync<T, TId, TAggregate>(context, spec, cancellationToken).ConfigureAwait(false);

        if (ShouldSample())
        {
            var contextType = context.GetType();
            EnqueueShadowWork(async shadowCt =>
            {
                await ExecuteShadowScalarAsync(contextType, spec, primaryResult, typeof(TAggregate).Name, spec.GetType().Name, shadowCt).ConfigureAwait(false);
            });
        }

        return primaryResult;
    }

    public async Task<List<dynamic>> ExecuteDynamicAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken cancellationToken)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var primaryResult = await _primary.ExecuteDynamicAsync(context, spec, cancellationToken).ConfigureAwait(false);

        if (ShouldSample())
        {
            var contextType = context.GetType();
            EnqueueShadowWork(async shadowCt =>
            {
                await ExecuteShadowDynamicAsync(contextType, spec, primaryResult, typeof(TAggregate).Name, spec.GetType().Name, shadowCt).ConfigureAwait(false);
            });
        }

        return primaryResult;
    }

    public async Task<dynamic> ExecuteDynamicSingleAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken cancellationToken)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        return await _primary.ExecuteDynamicSingleAsync(context, spec, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TAggregate?> ExecuteSingleAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken cancellationToken)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var primaryResult = await _primary.ExecuteSingleAsync(context, spec, cancellationToken).ConfigureAwait(false);

        if (ShouldSample())
        {
            var contextType = context.GetType();
            EnqueueShadowWork(async shadowCt =>
            {
                await ExecuteShadowSingleAsync(contextType, spec, primaryResult, typeof(TAggregate).Name, spec.GetType().Name, shadowCt).ConfigureAwait(false);
            });
        }

        return primaryResult;
    }

    public async Task<TProjected> ExecuteSingleAsync<TId, TAggregate, TProjected>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken cancellationToken)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var primaryResult = await _primary.ExecuteSingleAsync(context, spec, projection, cancellationToken).ConfigureAwait(false);

        if (ShouldSample())
        {
            var contextType = context.GetType();
            EnqueueShadowWork(async shadowCt =>
            {
                await ExecuteShadowSingleProjectedAsync(contextType, spec, projection, primaryResult, typeof(TAggregate).Name, spec.GetType().Name, shadowCt).ConfigureAwait(false);
            });
        }

        return primaryResult;
    }

    // ===== HELPERS =====

    // V13 Fix CRIT-02: NO fire-and-forget fallback allowed.
    // The fail-fast guardrail in the constructor ensures _shadowChannel is never
    // null when ShadowModeEnabled=true. This method drops work if the channel
    // is full (bounded backpressure) and logs appropriately.
    private void EnqueueShadowWork(Func<CancellationToken, Task> work)
    {
        if (_shadowChannel is null)
        {
            _logger.LogWarning("ShadowExecutionChannel not available — shadow work dropped.");
            return;
        }

        if (!_shadowChannel.TryEnqueue(work))
        {
            _logger.LogDebug("Shadow channel full — work dropped.");
        }
    }

    private static bool ScalarValuesMatch<T>(T primary, T candidate) where T : struct
    {
        if (primary.Equals(candidate)) return true;

        if (primary is double dp && candidate is double dc)
            return Math.Abs(dp - dc) <= Math.Max(Math.Abs(dp), Math.Abs(dc)) * 1e-9;

        if (primary is float fp && candidate is float fc)
            return Math.Abs(fp - fc) <= Math.Max(Math.Abs(fp), Math.Abs(fc)) * 1e-6f;

        if (primary is decimal mp && candidate is decimal mc)
            return mp == mc;

        // All other structs (int, long, DateTime, Guid, etc.): exact equality only
        return false;
    }

    // ===== SHADOW EXECUTION METHODS =====

    private async Task ExecuteShadowListAsync<TId, TAggregate>(
        Type contextType,
        ISpecification<TId, TAggregate> spec,
        List<TAggregate> primaryResult,
        string aggregateType,
        string specType,
        SpecificationResultCardinality cardinality,
        CancellationToken ct)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        try
        {
#pragma warning disable CA2007 // await using: ConfigureAwait would lose AsyncServiceScope/DbContext typed references
            await using var scope = _serviceProvider.CreateAsyncScope();
            await using var shadowContext = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
#pragma warning restore CA2007

            var sw = Stopwatch.StartNew();
            var candidateResult = await _candidate.ExecuteListAsync(shadowContext, spec, ct).ConfigureAwait(false);
            sw.Stop();

            LogComparison(primaryResult.Count, candidateResult.Count, aggregateType, specType, cardinality, sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "SHADOW ERROR: Candidate pipeline failed for {AggregateType}/{SpecType}",
                aggregateType, specType);
        }
    }

    private async Task ExecuteShadowProjectedAsync<TId, TAggregate, TProjected>(
        Type contextType,
        ISpecification<TId, TAggregate> spec,
        Expression<Func<TAggregate, TProjected>> projection,
        List<TProjected> primaryResult,
        string aggregateType,
        string specType,
        SpecificationResultCardinality cardinality,
        CancellationToken ct)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        try
        {
#pragma warning disable CA2007 // await using: ConfigureAwait would lose AsyncServiceScope/DbContext typed references
            await using var scope = _serviceProvider.CreateAsyncScope();
            await using var shadowContext = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
#pragma warning restore CA2007

            var sw = Stopwatch.StartNew();
            // V12 Fix #12: Use Apply + Select + ToList to get a list matching the primary path
            var query = _candidate.Apply(shadowContext.Set<TAggregate>(), spec);
            var candidateResult = await query.Select(projection).ToListAsync(ct).ConfigureAwait(false);
            sw.Stop();

            LogComparison(primaryResult.Count, candidateResult.Count, aggregateType, specType, cardinality, sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "SHADOW ERROR: Candidate projected pipeline failed for {AggregateType}/{SpecType}",
                aggregateType, specType);
        }
    }

    private async Task ExecuteShadowScalarAsync<T, TId, TAggregate>(
        Type contextType,
        ISpecification<TId, TAggregate> spec,
        T primaryResult,
        string aggregateType,
        string specType,
        CancellationToken ct)
        where T : struct
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        try
        {
#pragma warning disable CA2007 // await using: ConfigureAwait would lose AsyncServiceScope/DbContext typed references
            await using var scope = _serviceProvider.CreateAsyncScope();
            await using var shadowContext = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
#pragma warning restore CA2007

            var sw = Stopwatch.StartNew();
            var candidateResult = await _candidate.ExecuteScalarAsync<T, TId, TAggregate>(shadowContext, spec, ct).ConfigureAwait(false);
            sw.Stop();

            // V12 Fix #7: Type-aware scalar comparison instead of Convert.ToDouble
            if (!ScalarValuesMatch(primaryResult, candidateResult))
            {
                _logger.LogWarning(
                    "SHADOW MISMATCH (Scalar): {AggregateType}/{SpecType} — Primary={Primary}, Candidate={Candidate}, ElapsedMs={ElapsedMs}",
                    aggregateType, specType, primaryResult, candidateResult, sw.ElapsedMilliseconds);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "SHADOW ERROR: Candidate scalar pipeline failed for {AggregateType}/{SpecType}",
                aggregateType, specType);
        }
    }

    private async Task ExecuteShadowDynamicAsync<TId, TAggregate>(
        Type contextType,
        ISpecification<TId, TAggregate> spec,
        List<dynamic> primaryResult,
        string aggregateType,
        string specType,
        CancellationToken ct)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        try
        {
#pragma warning disable CA2007 // await using: ConfigureAwait would lose AsyncServiceScope/DbContext typed references
            await using var scope = _serviceProvider.CreateAsyncScope();
            await using var shadowContext = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
#pragma warning restore CA2007

            var sw = Stopwatch.StartNew();
            var candidateResult = await _candidate.ExecuteAnalyticsAsync(shadowContext, spec, ct).ConfigureAwait(false);
            sw.Stop();

            LogComparison(primaryResult.Count, candidateResult.Count, aggregateType, specType, SpecificationResultCardinality.List, sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "SHADOW ERROR: Candidate dynamic pipeline failed for {AggregateType}/{SpecType}",
                aggregateType, specType);
        }
    }

    private async Task ExecuteShadowSingleAsync<TId, TAggregate>(
        Type contextType,
        ISpecification<TId, TAggregate> spec,
        TAggregate? primaryResult,
        string aggregateType,
        string specType,
        CancellationToken ct)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        try
        {
#pragma warning disable CA2007 // await using: ConfigureAwait would lose AsyncServiceScope/DbContext typed references
            await using var scope = _serviceProvider.CreateAsyncScope();
            await using var shadowContext = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
#pragma warning restore CA2007

            var sw = Stopwatch.StartNew();
            var candidateResult = await _candidate.ExecuteSingleAsync(shadowContext, spec, ct).ConfigureAwait(false);
            sw.Stop();

            var match = primaryResult == null ? candidateResult == null
                : candidateResult != null && CollectionComparer.AreEqual([primaryResult], [candidateResult]);

            if (!match)
            {
                _logger.LogWarning(
                    "SHADOW MISMATCH (Single): {AggregateType}/{SpecType} — PrimaryFound={PrimaryFound}, CandidateFound={CandidateFound}, ElapsedMs={ElapsedMs}",
                    aggregateType, specType, primaryResult != null, candidateResult != null, sw.ElapsedMilliseconds);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "SHADOW ERROR: Candidate single pipeline failed for {AggregateType}/{SpecType}",
                aggregateType, specType);
        }
    }

    private async Task ExecuteShadowSingleProjectedAsync<TId, TAggregate, TProjected>(
        Type contextType,
        ISpecification<TId, TAggregate> spec,
        Expression<Func<TAggregate, TProjected>> projection,
        TProjected primaryResult,
        string aggregateType,
        string specType,
        CancellationToken ct)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        try
        {
#pragma warning disable CA2007 // await using: ConfigureAwait would lose AsyncServiceScope/DbContext typed references
            await using var scope = _serviceProvider.CreateAsyncScope();
            await using var shadowContext = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
#pragma warning restore CA2007

            var sw = Stopwatch.StartNew();
            var candidateResult = await _candidate.ExecuteProjectedAsync(shadowContext, spec, projection, ct).ConfigureAwait(false);
            sw.Stop();

            var match = primaryResult == null ? candidateResult == null
                : candidateResult != null && CollectionComparer.AreEqual(
                    new object?[] { primaryResult },
                    new object?[] { candidateResult });

            if (!match)
            {
                _logger.LogWarning(
                    "SHADOW MISMATCH (SingleProjected): {AggregateType}/{SpecType} — ElapsedMs={ElapsedMs}",
                    aggregateType, specType, sw.ElapsedMilliseconds);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "SHADOW ERROR: Candidate single projected pipeline failed for {AggregateType}/{SpecType}",
                aggregateType, specType);
        }
    }

    private void LogComparison(int primaryCount, int candidateCount, string aggregateType, string specType, SpecificationResultCardinality cardinality, long elapsedMs)
    {
        if (primaryCount != candidateCount)
        {
            _logger.LogWarning(
                "SHADOW MISMATCH: {AggregateType}/{SpecType} — PrimaryCount={PrimaryCount}, CandidateCount={CandidateCount}, Cardinality={Cardinality}, CandidateElapsedMs={ElapsedMs}",
                aggregateType, specType, primaryCount, candidateCount, cardinality, elapsedMs);
        }
        else
        {
            _logger.LogDebug(
                "SHADOW MATCH: {AggregateType}/{SpecType} — Count={Count}, CandidateElapsedMs={ElapsedMs}",
                aggregateType, specType, primaryCount, elapsedMs);
        }
    }
}
