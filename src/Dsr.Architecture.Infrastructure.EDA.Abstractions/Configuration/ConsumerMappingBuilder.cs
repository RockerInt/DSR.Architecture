namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;

/// <summary>
/// Fluent configuration for a typed consumer registered via
/// <c>IEdaBuilder.MapConsumer&lt;TEvent, TConsumer&gt;</c>. Captured at
/// composition time and applied to the host's subscription registry.
/// </summary>
public sealed class ConsumerMappingBuilder
{
    /// <summary>Logical consumer name used for telemetry tags and inbox dedup.</summary>
    public string? ConsumerName { get; private set; }

    /// <summary>Provider-native consumer-group identifier (Kafka group, RMQ queue, etc.).</summary>
    public string? ConsumerGroup { get; private set; }

    /// <summary>Per-partition concurrent worker count. Default: 1 until set.</summary>
    public int? Concurrency { get; private set; }

    /// <summary>True if the consumer requires per-partition ordering.</summary>
    public bool OrderingRequired { get; private set; }

    /// <summary>Sets the logical consumer name (used for tags and inbox dedup keys).</summary>
    public ConsumerMappingBuilder WithName(string consumerName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(consumerName);
        ConsumerName = consumerName;
        return this;
    }

    /// <summary>Sets the provider-native consumer-group identifier.</summary>
    public ConsumerMappingBuilder WithGroup(string consumerGroup)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(consumerGroup);
        ConsumerGroup = consumerGroup;
        return this;
    }

    /// <summary>Sets the per-partition concurrent worker count (must be ≥ 1).</summary>
    public ConsumerMappingBuilder WithConcurrency(int concurrency)
    {
        if (concurrency < 1)
            throw new ArgumentOutOfRangeException(nameof(concurrency), "Concurrency must be ≥ 1.");
        Concurrency = concurrency;
        return this;
    }

    /// <summary>Marks the consumer as ordering-sensitive; providers that cannot guarantee ordering MUST fail registration.</summary>
    public ConsumerMappingBuilder RequiresOrdering(bool required = true)
    {
        OrderingRequired = required;
        return this;
    }
}
