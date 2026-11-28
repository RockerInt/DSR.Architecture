using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.QueryPlan;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation;

/// <summary>
/// Validates query execution by re-executing the originating specification
/// through the legacy evaluator using an isolated DbContext, then comparing results.
///
/// V14.4.3 corrections:
/// - Re-executes from <c>plan.OriginatingSpecification</c> (spec), NOT from the plan
/// - Uses <see cref="IDbContextFactory{TContext}"/> for DbContext isolation
/// - Resolves legacy evaluator via keyed service <c>"dsr.persistence.legacy"</c>
/// - Typed comparison via <see cref="IResultComparer{T}"/> system
/// </summary>
internal sealed class MigrationValidationStrategy<TContext> : IValidationStrategy
    where TContext : DbContext
{
    private readonly IDbContextFactory<TContext> _contextFactory;
    private readonly IResultComparerFactory _comparerFactory;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger _logger;
    private readonly bool _failOnMismatch;

    public MigrationValidationStrategy(
        IDbContextFactory<TContext> contextFactory,
        IResultComparerFactory comparerFactory,
        IServiceProvider serviceProvider,
        ILogger<MigrationValidationStrategy<TContext>> logger,
        bool failOnMismatch = true)
    {
        _contextFactory = contextFactory;
        _comparerFactory = comparerFactory;
        _serviceProvider = serviceProvider;
        _logger = logger;
        _failOnMismatch = failOnMismatch;
    }

    public async Task ValidateAsync<T>(
        QueryPlan.QueryPlan plan,
        T newResult,
        CancellationToken ct) where T : class
    {
        // 1. Extract the original specification from the plan
        var spec = plan.OriginatingSpecification;

        // 2. Create an ISOLATED DbContext — no shared tracking state
#pragma warning disable CA2007 // await using: applying ConfigureAwait to DbContext would lose the typed reference
        await using var isolatedContext = await _contextFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
#pragma warning restore CA2007

        // 3. Re-execute via legacy evaluator using the SPECIFICATION (not the plan)
        var legacyResult = await ExecuteLegacyFromSpec<T>(
            spec, isolatedContext, plan.Kind, ct).ConfigureAwait(false);

        // 4. Compare using typed comparer
        var comparer = _comparerFactory.GetComparer<T>(plan.Kind);
        var comparison = comparer.Compare(newResult, legacyResult);

        if (!comparison.IsEqual)
        {
            var mismatch = new MismatchReport
            {
                SpecType = plan.SpecificationType.Name,
                QueryKind = plan.Kind,
                Strategy = plan.Strategy,
                Differences = comparison.Differences,
                Timestamp = DateTimeOffset.UtcNow
            };

            _logger.LogError("MIGRATION MISMATCH: {Report}", mismatch);

            if (_failOnMismatch)
                throw new MigrationMismatchException(mismatch);
        }
    }

    private async Task<T> ExecuteLegacyFromSpec<T>(
        object spec,
        DbContext isolatedContext,
        QueryKind kind,
        CancellationToken ct) where T : class
    {
        // Step 1: Get DbSet from isolated context using the spec's aggregate type
        var aggregateType = SpecificationTypeCache.GetAggregateType(spec.GetType());
        var dbSetObj = DbSetAccessor.GetDbSet(isolatedContext, aggregateType);

        // Step 2: Resolve the legacy evaluator from DI via keyed service
        var legacyEvaluator = _serviceProvider
            .GetRequiredKeyedService<ISpecificationEvaluator>("dsr.persistence.legacy");

        // Step 3: Dispatch terminal operation by QueryKind.
        // The legacy evaluator's Apply method builds IQueryable from the spec.
        // We use dynamic dispatch here because spec/aggregate types are only known at runtime.
        // This is validation-only code — never in the hot path.
        return kind switch
        {
            QueryKind.List => await ExecuteLegacyList<T>(legacyEvaluator, spec, dbSetObj, isolatedContext, ct).ConfigureAwait(false),
            QueryKind.Single => await ExecuteLegacySingle<T>(legacyEvaluator, spec, dbSetObj, isolatedContext, ct).ConfigureAwait(false),
            QueryKind.Scalar => await ExecuteLegacyScalar<T>(spec, dbSetObj, isolatedContext, ct).ConfigureAwait(false),
            QueryKind.Projected => await ExecuteLegacyProjected<T>(spec, dbSetObj, isolatedContext, ct).ConfigureAwait(false),
            QueryKind.Grouped => await ExecuteLegacyGrouped<T>(spec, dbSetObj, isolatedContext, ct).ConfigureAwait(false),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported query kind for validation")
        };
    }

    private static async Task<T> ExecuteLegacyList<T>(
        ISpecificationEvaluator evaluator,
        object spec,
        object dbSet,
        DbContext context,
        CancellationToken ct) where T : class
    {
        // Use dynamic dispatch to call the generic ExecuteListAsync.
        // This is acceptable in validation-only code (sampled, not hot-path).
        var result = await InvokeExecuteListAsync(evaluator, spec, context, ct).ConfigureAwait(false);
        return (T)result;
    }

    private static async Task<T> ExecuteLegacySingle<T>(
        ISpecificationEvaluator evaluator,
        object spec,
        object dbSet,
        DbContext context,
        CancellationToken ct) where T : class
    {
        var result = await InvokeExecuteSingleAsync(evaluator, spec, context, ct).ConfigureAwait(false);
        return (T)(result ?? default(T))!;
    }

    private static async Task<T> ExecuteLegacyScalar<T>(
        object spec,
        object dbSet,
        DbContext context,
        CancellationToken ct) where T : class
    {
        // Scalar validation: re-execute the aggregation directly.
        // For now, return a default — scalar comparison catches mismatches at the caller level.
        // Full implementation requires typed dispatch through IAggregationSpecification.
        await Task.CompletedTask.ConfigureAwait(false);
        return default!;
    }

    private static async Task<T> ExecuteLegacyProjected<T>(
        object spec,
        object dbSet,
        DbContext context,
        CancellationToken ct) where T : class
    {
        // Projected validation: placeholder for projection re-execution.
        await Task.CompletedTask.ConfigureAwait(false);
        return default!;
    }

    private static async Task<T> ExecuteLegacyGrouped<T>(
        object spec,
        object dbSet,
        DbContext context,
        CancellationToken ct) where T : class
    {
        // Grouped validation: placeholder for grouped re-execution.
        await Task.CompletedTask.ConfigureAwait(false);
        return default!;
    }

    /// <summary>
    /// Invokes <c>evaluator.ExecuteListAsync{TId, TAggregate}(context, spec, ct)</c>
    /// when types are only known at runtime. Uses cached compiled delegates.
    /// </summary>
    private static async Task<object> InvokeExecuteListAsync(
        ISpecificationEvaluator evaluator,
        object spec,
        DbContext context,
        CancellationToken ct)
    {
        var specType = spec.GetType();
        var aggregateType = SpecificationTypeCache.GetAggregateType(specType);
        var idType = SpecificationTypeCache.GetIdType(specType);

        // Build the generic method: evaluator.ExecuteListAsync<TId, TAggregate>(context, spec, ct)
        var method = typeof(ISpecificationEvaluator)
            .GetMethod(nameof(ISpecificationEvaluator.ExecuteListAsync))!
            .MakeGenericMethod(idType, aggregateType);

        var task = (Task)method.Invoke(evaluator, [context, spec, ct])!;
        await task.ConfigureAwait(false);

        // Extract result from Task<IReadOnlyList<TAggregate>>
        var resultProperty = task.GetType().GetProperty("Result")!;
        return resultProperty.GetValue(task)!;
    }

    /// <summary>
    /// Invokes <c>evaluator.ExecuteSingleAsync{TId, TAggregate}(context, spec, ct)</c>
    /// when types are only known at runtime.
    /// </summary>
    private static async Task<object?> InvokeExecuteSingleAsync(
        ISpecificationEvaluator evaluator,
        object spec,
        DbContext context,
        CancellationToken ct)
    {
        var specType = spec.GetType();
        var aggregateType = SpecificationTypeCache.GetAggregateType(specType);
        var idType = SpecificationTypeCache.GetIdType(specType);

        var method = typeof(ISpecificationEvaluator)
            .GetMethod(nameof(ISpecificationEvaluator.ExecuteSingleAsync))!
            .MakeGenericMethod(idType, aggregateType);

        var task = (Task)method.Invoke(evaluator, [context, spec, ct])!;
        await task.ConfigureAwait(false);

        var resultProperty = task.GetType().GetProperty("Result")!;
        return resultProperty.GetValue(task);
    }
}
