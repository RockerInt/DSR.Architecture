namespace Dsr.Architecture.Infrastructure.EDA.Dispatch;

/// <summary>
/// Tunable parameters for <see cref="OutboxDispatcher"/>. Bound from
/// configuration via <c>IOptionsMonitor&lt;OutboxDispatcherOptions&gt;</c>;
/// changes are picked up on the next iteration without restart.
/// </summary>
public sealed class OutboxDispatcherOptions
{
    /// <summary>Sleep between iterations when a batch returned no work or completed normally.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Maximum records leased per iteration. Trade-off: throughput vs lock contention.</summary>
    public int BatchSize { get; set; } = 100;

    /// <summary>How long a leased record is hidden from other dispatcher instances. SHOULD exceed worst-case dispatch time.</summary>
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromSeconds(30);
}
