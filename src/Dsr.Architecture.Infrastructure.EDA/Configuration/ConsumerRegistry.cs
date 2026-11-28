using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;

namespace Dsr.Architecture.Infrastructure.EDA.Configuration;

/// <summary>
/// Default <see cref="IConsumerRegistry"/>. Mutable from composition
/// (populated by <c>EdaBuilder.MapConsumer&lt;TEvent, TConsumer&gt;</c>);
/// snapshot-only on the read path so concurrent host startups never observe
/// a torn list.
/// </summary>
/// <remarks>
/// Collision policy: a (Topic, ConsumerName) pair is unique. Re-registering
/// the same logical consumer on the same topic throws — silent overwrite
/// would shadow the previous binding and produce a single-handler
/// dispatch that hides duplicate registrations until production observes
/// the missing handler invocation.
/// </remarks>
internal sealed class ConsumerRegistry : IConsumerRegistry
{
    private readonly object _writeLock = new();
    private readonly List<ConsumerRegistration> _registrations = [];

    /// <summary>
    /// Composition-time registration. Throws on (Topic, ConsumerName)
    /// collisions so misconfiguration fails at boot.
    /// </summary>
    public void Register(ConsumerRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);

        lock (_writeLock)
        {
            for (var i = 0; i < _registrations.Count; i++)
            {
                var existing = _registrations[i];
                if (string.Equals(existing.Topic, registration.Topic, StringComparison.Ordinal)
                    && string.Equals(existing.ConsumerName, registration.ConsumerName, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Consumer collision: ('{registration.Topic}', '{registration.ConsumerName}') " +
                        $"is already registered to handle {existing.EventType.FullName} via " +
                        $"{existing.ConsumerType.FullName}; cannot rebind to {registration.EventType.FullName} " +
                        $"via {registration.ConsumerType.FullName}.");
                }
            }
            _registrations.Add(registration);
        }
    }

    /// <inheritdoc />
    public IReadOnlyCollection<ConsumerRegistration> Registrations
    {
        get
        {
            lock (_writeLock)
            {
                return [.. _registrations];
            }
        }
    }
}
