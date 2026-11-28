using Dsr.Architecture.Domain.Aggregates;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Abstractions;

/// <summary>
/// Base class for MongoDB entities with a generic identifier type.
/// Provides version tracking for optimistic concurrency and audit fields.
/// </summary>
/// <typeparam name="TId">The type of the entity identifier.</typeparam>
public abstract class MongoEntity<TId> : AggregateRoot<TId>, IMongoEntity<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    /// <summary>
    /// Initializes a new instance of the MongoEntity class.
    /// </summary>
    protected MongoEntity() : base(default!)
    {
        Version = 1;
        CreatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Initializes a new instance of the MongoEntity class with the specified identifier.
    /// </summary>
    /// <param name="id">The entity identifier.</param>
    protected MongoEntity(TId id) : base(id)
    {
        Version = 1;
        CreatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Gets or sets the entity identifier.
    /// </summary>
    [BsonId]
    [BsonRepresentation(BsonType.String)]
#pragma warning disable CS8767
    public new TId Id
    {
        get => base.Id!;
        set => base.Id = value!;
    }
#pragma warning restore CS8767

    /// <summary>
    /// Gets or sets the version number for optimistic concurrency control.
    /// Incremented on each update operation.
    /// </summary>
    [BsonElement("version")]
    public new int Version { get; set; }

    /// <summary>
    /// Gets or sets the date when the entity was created (UTC).
    /// </summary>
    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// Gets or sets the date when the entity was last modified (UTC).
    /// </summary>
    [BsonElement("modifiedAt")]
    public DateTime? ModifiedAt { get; set; }
}

/// <summary>
/// Base class for MongoDB entities with an ObjectId identifier.
/// </summary>
public abstract class MongoEntity : MongoEntity<ObjectId>
{
    /// <summary>
    /// Initializes a new instance of the MongoEntity class.
    /// </summary>
    protected MongoEntity()
    {
    }

    /// <summary>
    /// Initializes a new instance of the MongoEntity class with the specified identifier.
    /// </summary>
    /// <param name="id">The entity identifier. If null, a new ObjectId is generated.</param>
    protected MongoEntity(ObjectId? id = null) : base(id ?? ObjectId.GenerateNewId())
    {
    }
}
