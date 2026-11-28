namespace Dsr.Architecture.Domain.Entities;

/// <summary>
/// Abstract base class for an entity with a object identifier.
/// </summary>
public abstract class Entity : IEntity
{
    /// <summary>
    /// Initializes a new entity with a object identifier.
    /// </summary>
    /// <param name="id">Dynamic identifier for the entity.</param>
    /// <param name="createDate">
    /// Creation timestamp. Defaults to <see cref="DateTime.UtcNow"/> when <see langword="null"/>.
    /// Pass an explicit value in aggregate factories or tests for deterministic behavior.
    /// </param>
    protected Entity(object? id, DateTime? createDate = null)
    {
        Id = id;
        CreateDate = createDate ?? DateTime.UtcNow;
    }

    /// <summary>
    /// Dynamic identifier for the entity.
    /// </summary>
    public object? Id { get; set; }

    /// <summary>
    /// Indicates whether the entity is enabled.
    /// </summary>
    public bool Enable { get; set; } = true;

    /// <summary>
    /// Date and time when the entity was created.
    /// </summary>
    public DateTime CreateDate { get; set; }

    /// <summary>
    /// Date and time when the entity was last modified.
    /// </summary>
    public DateTime? ModifyDate { get; set; }

    public override bool Equals(object? obj)
    {
        if (obj is not Entity other)
            return false;

        if (ReferenceEquals(this, other))
            return true;

        if (GetType() != other.GetType())
            return false;

        return Id?.Equals(other.Id) ?? other.Id == null;
    }

    public override int GetHashCode()
        => HashCode.Combine(GetType(), Id);
}

/// <summary>
/// Abstract base class for an entity with a strongly-typed identifier.
/// </summary>
/// <typeparam name="TId">Type of the identifier.</typeparam>
public abstract class Entity<TId> : Entity, IEntity<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    /// <summary>
    /// Initializes a new entity with a strongly-typed identifier.
    /// </summary>
    /// <param name="id">Strongly-typed identifier for the entity.</param>
    /// <param name="createDate">
    /// Creation timestamp. Defaults to <see cref="DateTime.UtcNow"/> when <see langword="null"/>.
    /// Pass an explicit value in aggregate factories or tests for deterministic behavior.
    /// </param>
    protected Entity(TId? id, DateTime? createDate = null)
        : base(id, createDate)
        => Id = id;

    /// <summary>
    /// Strongly-typed identifier for the entity.
    /// </summary>
    public new TId? Id
    {
        get => (TId?)base.Id;
        set => base.Id = value;
    }

    /// <summary>
    /// Determines whether the specified object is equal to the current entity based on the identifier.
    /// </summary>
    public override bool Equals(object? obj)
    {
        if (obj is not Entity<TId> other)
            return false;

        if (ReferenceEquals(this, other))
            return true;

        if (GetType() != other.GetType())
            return false;

        return Id?.Equals(other.Id) ?? other.Id == null;
    }

    /// <summary>
    /// Returns a hash code for the entity based on its type and identifier.
    /// </summary>
    public override int GetHashCode()
        => HashCode.Combine(GetType(), Id);
}
