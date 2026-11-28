namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;

/// <summary>
/// Hosting contract for a provider's consumer side. Exactly one instance
/// per (provider, bus). Implementations typically also implement
/// <c>IHostedService</c> so the .NET host auto-manages their lifecycle.
/// </summary>
public interface IConsumerHost
{
    /// <summary>Stable provider identifier (e.g. "kafka", "rabbitmq", "inmemory").</summary>
    string ProviderName { get; }

    /// <summary>Logical bus this host belongs to (e.g. "orders", "billing").</summary>
    string BusName { get; }

    /// <summary>Begins consuming. Idempotent; subsequent calls are no-ops while running.</summary>
    Task StartAsync(CancellationToken cancellationToken);

    /// <summary>Stops consuming and drains in-flight work. Idempotent.</summary>
    Task StopAsync(CancellationToken cancellationToken);
}
