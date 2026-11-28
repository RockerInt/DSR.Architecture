using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Result;
using System.Linq.Expressions;

namespace Dsr.Architecture.Persistence.Abstractions;

/// <summary>
/// Defines a generic repository interface for common data access read operations on aggregates.
/// Provides methods for searching and retrieving aggregates.
/// </summary>
/// <typeparam name="TId">The type of the aggregate's unique identifier.</typeparam>
/// <typeparam name="TAggregate">The type of the aggregate managed by this repository.</typeparam>
public interface IReadRepository<TId, TAggregate>
    where TId : IEquatable<TId>, IComparable<TId>
    where TAggregate : IAggregateRoot<TId>
{
    /// <summary>
    /// Asynchronously retrieves aggregates that match the specified specification.
    /// </summary>
    Task<Outcome<IEnumerable<TAggregate>>> ListAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asynchronously retrieves and projects aggregates that match the specified specification to a different type.
    /// </summary>
    Task<Outcome<IEnumerable<TProjected>>> ListAsync<TProjected>(
        ISpecification<TId, TAggregate> specification,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asynchronously retrieves a list of dynamic results based on an analytics specification.
    /// </summary>
    Task<Outcome<IEnumerable<dynamic>>> ListDynamicAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asynchronously finds the aggregate that matches the given specification.
    /// </summary>
    Task<Outcome<TAggregate>> GetAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asynchronously retrieves an aggregate by its unique identifier.
    /// </summary>
    Task<Outcome<TAggregate>> GetByIdAsync(
        TId id,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asynchronously retrieves a scalar value based on the given specification.
    /// </summary>
    Task<Outcome<T>> GetScalarAsync<T>(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default) where T : struct;

    /// <summary>
    /// Asynchronously checks if any aggregate matches the given specification.
    /// </summary>
    Task<Outcome<bool>> AnyAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asynchronously counts the number of aggregates that match the given specification.
    /// </summary>
    Task<Outcome<int>> CountAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default);
}
