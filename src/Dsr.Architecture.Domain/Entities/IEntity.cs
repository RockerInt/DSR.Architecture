namespace Dsr.Architecture.Domain.Entities;

/// TODO: Move a properties for audit to a interface IAuditable and make IEntity inherit from it. This way we can have entities that are not auditable if needed, and we can also have a clear separation of concerns between the entity properties and the audit properties.
/// <summary>
/// Defines a generic entity with a object identifier.
/// </summary>
public interface IEntity
{
    /// <summary>
    /// Gets or sets the object identifier of the entity.
    /// </summary>
    public object? Id { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the entity is enabled.
    /// </summary>
    public bool Enable { get; set; }

    /// <summary>
    /// Gets or sets the creation date and time of the entity.
    /// </summary>
    public DateTime CreateDate { get; set; }

    /// <summary>
    /// Gets or sets the last modification date and time of the entity.
    /// </summary>
    public DateTime? ModifyDate { get; set; }
}

/// <summary>
/// Defines a generic entity with a strongly-typed identifier.
/// </summary>
/// <typeparam name="TId">The type of the identifier.</typeparam>
public interface IEntity<TId> : IEntity
{
    /// <summary>
    /// Gets or sets the strongly-typed identifier of the entity.
    /// </summary>
    public new TId? Id { get; set; }
}
