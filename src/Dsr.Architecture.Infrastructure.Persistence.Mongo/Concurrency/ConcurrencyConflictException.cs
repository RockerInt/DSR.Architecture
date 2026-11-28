namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Concurrency;

/// <summary>
/// Exception thrown when a concurrency conflict is detected during an update operation.
/// This occurs when the entity version in the database differs from the version being updated.
/// </summary>
public class ConcurrencyConflictException : Exception
{
    /// <summary>
    /// Gets the ID of the entity that had the concurrency conflict.
    /// </summary>
    public object? EntityId { get; }

    /// <summary>
    /// Gets the type of the entity that had the concurrency conflict.
    /// </summary>
    public Type? EntityType { get; }

    /// <summary>
    /// Initializes a new instance of the ConcurrencyConflictException class.
    /// </summary>
    public ConcurrencyConflictException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the ConcurrencyConflictException class with a specified error message.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    public ConcurrencyConflictException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the ConcurrencyConflictException class with a specified error message
    /// and entity information.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="entityId">The ID of the entity that had the conflict.</param>
    /// <param name="entityType">The type of the entity.</param>
    public ConcurrencyConflictException(string message, object? entityId, Type? entityType)
        : base(message)
    {
        EntityId = entityId;
        EntityType = entityType;
    }

    /// <summary>
    /// Initializes a new instance of the ConcurrencyConflictException class with a specified error message
    /// and a reference to the inner exception that is the cause of this exception.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of this exception.</param>
    public ConcurrencyConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
