namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Abstractions;

/// <summary>
/// Specifies the MongoDB collection name for an entity type.
/// <para>
/// BUG-14 FIX: Added <see cref="CollectionName"/> as a computed alias for <see cref="Name"/>
/// so that code accessing either property (root and Abstractions variants) finds a valid value.
/// MongoDbContext.GetCollection&lt;T&gt;() checks for both property names via reflection to
/// support entities decorated with either attribute variant.
/// </para>
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public class BsonCollectionAttribute : Attribute
{
    /// <summary>Gets the name of the MongoDB collection.</summary>
    public string Name { get; }

    /// <summary>
    /// Gets the name of the MongoDB collection.
    /// Alias for <see cref="Name"/> — provided for compatibility with code that accesses
    /// the root-namespace BsonCollectionAttribute.CollectionName property.
    /// </summary>
    public string CollectionName => Name;

    /// <summary>
    /// Initializes a new instance of <see cref="BsonCollectionAttribute"/>.
    /// </summary>
    /// <param name="name">The MongoDB collection name.</param>
    public BsonCollectionAttribute(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Collection name must not be null or whitespace.", nameof(name));

        Name = name;
    }
}
