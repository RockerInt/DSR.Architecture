using System.Linq.Expressions;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Resilience;

/// <summary>
/// Decorator over <see cref="ISpecificationEvaluator"/> that guards every query
/// through the <see cref="IQueryCircuitBreaker"/>.
///
/// When the circuit is open, all query methods throw <see cref="CircuitOpenException"/>
/// immediately — no database call is made.
/// When the circuit is closed or half-open, the inner evaluator is called normally
/// and success/failure is recorded on the breaker.
/// </summary>
internal sealed class CircuitBreakerSpecificationEvaluator : ISpecificationEvaluator
{
    private readonly ISpecificationEvaluator _inner;
    private readonly IQueryCircuitBreaker _breaker;
    private readonly ILogger<CircuitBreakerSpecificationEvaluator> _logger;

    public CircuitBreakerSpecificationEvaluator(
        ISpecificationEvaluator inner,
        IQueryCircuitBreaker breaker,
        ILogger<CircuitBreakerSpecificationEvaluator> logger)
    {
        _inner = inner;
        _breaker = breaker;
        _logger = logger;
    }

    public IQueryable<TAggregate> Apply<TId, TAggregate>(
        IQueryable<TAggregate> source,
        ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        // Apply is pure expression composition — no database call, circuit not involved
        => _inner.Apply(source, spec);

    public Task<IReadOnlyList<TAggregate>> ExecuteListAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => ExecuteGuarded(() => _inner.ExecuteListAsync(context, spec, ct));

    public Task<TProjected?> ExecuteProjectedAsync<TId, TAggregate, TProjected>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => ExecuteGuarded(() => _inner.ExecuteProjectedAsync(context, spec, projection, ct));

    public Task<TAggregate?> ExecuteSingleAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => ExecuteGuarded(() => _inner.ExecuteSingleAsync(context, spec, ct));

    public Task<T> ExecuteScalarAsync<T, TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct = default)
        where T : struct
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => ExecuteGuarded(() => _inner.ExecuteScalarAsync<T, TId, TAggregate>(context, spec, ct));

    public Task<IReadOnlyList<dynamic>> ExecuteAnalyticsAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => ExecuteGuarded(() => _inner.ExecuteAnalyticsAsync(context, spec, ct));

    private async Task<T> ExecuteGuarded<T>(Func<Task<T>> operation)
    {
        if (!_breaker.IsAllowed())
        {
            _logger.LogWarning(
                "QueryCircuitBreaker is OPEN — rejecting query to prevent cascade failure");
            throw new CircuitOpenException(
                "The persistence circuit breaker is open. The database may be degraded. Retry after a short delay.");
        }

        try
        {
            var result = await operation().ConfigureAwait(false);
            _breaker.RecordSuccess();
            return result;
        }
        catch (Exception ex) when (ex is not CircuitOpenException)
        {
            _breaker.RecordFailure(ex);
            throw;
        }
    }
}
