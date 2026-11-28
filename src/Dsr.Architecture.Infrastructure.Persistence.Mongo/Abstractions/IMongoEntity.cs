using Dsr.Architecture.Domain.Aggregates;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Abstractions;

/// <summary>
/// Represents a MongoDB entity with a generic identifier type.
/// </summary>
/// <typeparam name="TId">The type of the entity identifier.</typeparam>
public interface IMongoEntity<TId> : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    /// <summary>
    /// Gets or sets the entity identifier.
    /// </summary>
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    new TId Id { get; set; }

    /// <summary>
    /// Gets or sets the version number for optimistic concurrency control.
    /// </summary>
    new int Version { get; set; }

    /// <summary>
    /// Gets or sets the date when the entity was created.
    /// </summary>
    DateTime CreatedAt { get; set; }

    /// <summary>
    /// Gets or sets the date when the entity was last modified.
    /// </summary>
    DateTime? ModifiedAt { get; set; }
}

/// <summary>
/// Represents a MongoDB entity with an ObjectId as the identifier.
/// </summary>
public interface IMongoEntity : IMongoEntity<ObjectId>
{
}
