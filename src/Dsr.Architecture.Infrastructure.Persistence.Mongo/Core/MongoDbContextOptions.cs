namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;

/// <summary>
/// Configuration options for MongoDB context.
/// </summary>
public class MongoDbContextOptions
{
    /// <summary>
    /// Gets or sets the connection string for the MongoDB database.
    /// </summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the name of the MongoDB database to connect to.
    /// </summary>
    public string Database { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the connection timeout in milliseconds. Default is 30000 (30 seconds).
    /// </summary>
    public int ConnectionTimeoutMs { get; set; } = 30000;

    /// <summary>
    /// Gets or sets the server selection timeout in milliseconds. Default is 30000 (30 seconds).
    /// </summary>
    public int ServerSelectionTimeoutMs { get; set; } = 30000;

    /// <summary>
    /// Gets or sets the socket timeout in milliseconds. Default is 0 (no timeout).
    /// </summary>
    public int SocketTimeoutMs { get; set; }

    /// <summary>
    /// Gets or sets whether retry reads are enabled. Default is true.
    /// </summary>
    public bool RetryReads { get; set; } = true;

    /// <summary>
    /// Gets or sets whether retry writes are enabled. Default is true.
    /// </summary>
    public bool RetryWrites { get; set; } = true;

    /// <summary>
    /// Gets or sets the maximum number of connections in the pool. Default is 100.
    /// </summary>
    public int MaxConnectionPoolSize { get; set; } = 100;

    /// <summary>
    /// Gets or sets the minimum number of connections in the pool. Default is 0.
    /// </summary>
    public int MinConnectionPoolSize { get; set; }

    /// <summary>
    /// Gets or sets the maximum time a connection can remain idle in the pool in milliseconds. Default is 600000 (10 minutes).
    /// </summary>
    public int MaxIdleTimeMs { get; set; } = 600000;

    /// <summary>
    /// Gets or sets the maximum time to wait for a connection to become available in milliseconds. Default is 30000 (30 seconds).
    /// </summary>
    public int WaitQueueTimeMs { get; set; } = 30000;

    /// <summary>
    /// Gets or sets whether to use strict mode for serialization. In strict mode, unknown fields will cause deserialization errors.
    /// </summary>
    public bool StrictMode { get; set; }
}
