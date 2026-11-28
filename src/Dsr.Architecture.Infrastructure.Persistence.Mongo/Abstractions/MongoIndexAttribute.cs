namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Abstractions;

/// <summary>
/// Specifies an index to be created on a MongoDB collection.
/// Can be applied multiple times to define multiple indexes on a single entity.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public class MongoIndexAttribute : Attribute
{
    /// <summary>
    /// Gets the fields that make up the index key.
    /// </summary>
    public string[] Fields { get; }

    /// <summary>
    /// Gets or sets whether the index is unique.
    /// </summary>
    public bool Unique { get; set; }

    /// <summary>
    /// Gets or sets whether the index is sparse (excludes documents without the indexed field).
    /// </summary>
    public bool Sparse { get; set; }

    /// <summary>
    /// Gets or sets the name of the index. If not specified, MongoDB generates a default name.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets the TTL (time-to-live) in seconds for documents in the collection.
    /// Set to -1 (default) to disable TTL. Requires the indexed field to be a date type.
    /// </summary>
    public int ExpireAfterSeconds { get; set; } = -1;

    /// <summary>
    /// Gets or sets whether the index should be created in the background.
    /// </summary>
    public bool Background { get; set; }

    /// <summary>
    /// Gets or sets whether the index is case-insensitive for string comparisons.
    /// </summary>
    public bool CaseInsensitive { get; set; }

    /// <summary>
    /// Initializes a new instance of the MongoIndexAttribute class.
    /// </summary>
    /// <param name="fields">The field names to include in the index key.</param>
    public MongoIndexAttribute(params string[] fields)
    {
        Fields = fields;
    }
}
