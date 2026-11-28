using Dsr.Architecture.Domain.Aggregates;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper;

/// <summary>
/// Base class for Dapper entities with ID and audit fields.
/// Inherits from AggregateRoot to maintain consistency with other persistence implementations.
/// </summary>
/// <typeparam name="TId">The type of the entity's unique identifier.</typeparam>
public abstract class DapperEntity<TId> : AggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DapperEntity{TId}"/> class.
    /// Provides a parameterless constructor for Dapper mapping.
    /// </summary>
    protected DapperEntity() : base(default!)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DapperEntity{TId}"/> class with the specified identifier.
    /// </summary>
    /// <param name="id">The unique identifier for the entity.</param>
    protected DapperEntity(TId id) : base(id)
    {
    }
}
