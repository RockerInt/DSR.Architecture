// Dsr.Architecture.Infrastructure.Caching/MultiLayer/LayerConfiguration.cs
namespace Dsr.Architecture.Infrastructure.Caching.MultiLayer;

/// <summary>
/// Configuration for multi-layer cache coordination.
/// </summary>
public class MultiLayerConfiguration
{
    /// <summary>
    /// Gets or sets a value indicating whether L1 (Memory) caching is enabled.
    /// </summary>
    public bool EnableL1 { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether L2 (Redis) caching is enabled.
    /// </summary>
    public bool EnableL2 { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether to repopulate L1 on L2 hit.
    /// </summary>
    public bool RepopulateL1OnL2Hit { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether to use write-through caching.
    /// When true, writes go to both layers simultaneously.
    /// When false, writes go to L2 only (write-behind).
    /// </summary>
    public bool WriteThrough { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether to use synchronous replication.
    /// When true, waits for both layers to confirm writes.
    /// When false, returns after L1 write (faster but less durable).
    /// </summary>
    public bool SynchronousReplication { get; set; } = false;

    /// <summary>
    /// Gets or sets the default L1 expiration time.
    /// </summary>
    public TimeSpan DefaultL1Expiration { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets or sets the default L2 expiration time.
    /// </summary>
    public TimeSpan DefaultL2Expiration { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Gets or sets the maximum L1 cache size (number of entries).
    /// </summary>
    public int? MaxL1Size { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to enable L1 size monitoring.
    /// </summary>
    public bool EnableL1SizeMonitoring { get; set; } = true;

    /// <summary>
    /// Gets or sets the L1 size threshold for triggering compaction.
    /// </summary>
    public double L1SizeThreshold { get; set; } = 0.8;

    /// <summary>
    /// Gets or sets the delay before repopulating L1 after L2 hit.
    /// </summary>
    public TimeSpan L1RepopulationDelay { get; set; } = TimeSpan.Zero;

    /// <summary>
    /// Gets or sets a value indicating whether to continue on L2 failure.
    /// </summary>
    public bool ContinueOnL2Failure { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether to continue on L1 failure.
    /// </summary>
    public bool ContinueOnL1Failure { get; set; } = true;
}

/// <summary>
/// Layer synchronization policy for multi-layer cache.
/// </summary>
public class LayerSynchronizationPolicy
{
    /// <summary>
    /// Gets or sets the synchronization mode.
    /// </summary>
    public SynchronizationMode Mode { get; set; } = SynchronizationMode.WriteThrough;

    /// <summary>
    /// Gets or sets a value indicating whether to use optimistic locking.
    /// </summary>
    public bool UseOptimisticLocking { get; set; } = false;

    /// <summary>
    /// Gets or sets the maximum number of retries for failed synchronizations.
    /// </summary>
    public int MaxSyncRetries { get; set; } = 3;

    /// <summary>
    /// Gets or sets the delay between sync retries.
    /// </summary>
    public TimeSpan SyncRetryDelay { get; set; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Gets or sets a value indicating whether to log synchronization failures.
    /// </summary>
    public bool LogSyncFailures { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether to continue on L2 failure.
    /// When true, L1 operations continue even if L2 is unavailable.
    /// </summary>
    public bool ContinueOnL2Failure { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether to continue on L1 failure.
    /// When true, L2 operations continue even if L1 is unavailable.
    /// </summary>
    public bool ContinueOnL1Failure { get; set; } = true;
}

/// <summary>
/// Synchronization mode for multi-layer cache.
/// </summary>
public enum SynchronizationMode
{
    /// <summary>
    /// Write to both layers simultaneously.
    /// </summary>
    WriteThrough,

    /// <summary>
    /// Write to L1 first, then asynchronously to L2.
    /// </summary>
    WriteBehind,

    /// <summary>
    /// Write to L2 first, then asynchronously to L1.
    /// </summary>
    ReadThrough,

    /// <summary>
    /// Only write to L2, L1 is read-only.
    /// </summary>
    L2Primary
}
