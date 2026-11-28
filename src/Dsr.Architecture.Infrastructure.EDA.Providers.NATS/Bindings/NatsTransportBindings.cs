using System.Collections.Frozen;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;

/// <summary>
/// Immutable registry of pre-bound publisher instances and pre-bound
/// subscription handlers, owned and materialized by the provider at Phase 2.
/// The sole source of runtime behavior for hot-path components under
/// <c>Bus/</c> and <c>Subscriptions/</c>. Capability dimensions are
/// materialized OUT into the bound artifacts' concrete types; no readable
/// dimension fields are exposed on this type (Micro Plan vNext+7 Patch 2).
/// </summary>
/// <remarks>
/// <para>
/// Contract (Micro Plan vNext+6 Step 12 + vNext+7 Patch 2 + vNext+8 Patch 2):
/// <list type="bullet">
///   <item><description>Owned and materialized by <c>NatsBindingMaterializer</c> at Phase 2.</description></item>
///   <item><description>Not exposed as a configurable artifact; no <c>Set*</c>, <c>Replace*</c>, <c>Recompute*</c>, <c>Add*</c> members at any visibility.</description></item>
///   <item><description>No publicly readable <c>Durability</c> / <c>RetrySupport</c> / <c>OrderingGuarantee</c> fields.</description></item>
///   <item><description>Keyed-only total lookup: <see cref="GetPublisher"/> and <see cref="GetSubscription"/> throw <see cref="KeyNotFoundException"/> on unknown keys. No <c>Try*</c> surface is exposed to the hot path.</description></item>
///   <item><description>Binding key space is closed at Phase 2: every runtime key has a binding; missing keys are Phase 2 failures, not recoverable runtime conditions.</description></item>
/// </list>
/// </para>
/// </remarks>
internal sealed class NatsTransportBindings
{
    private readonly FrozenDictionary<string, IEventPublisher> _publishers;
    private readonly FrozenDictionary<string, IBoundSubscription> _subscriptions;

    /// <summary>
    /// Constructs the registry from <paramref name="publishers"/> and
    /// <paramref name="subscriptions"/>. The inputs are frozen into
    /// <see cref="FrozenDictionary{TKey, TValue}"/> for O(1) lookup; the
    /// caller is expected to have already closed the key space at Phase 2.
    /// </summary>
    public NatsTransportBindings(
        IReadOnlyDictionary<string, IEventPublisher> publishers,
        IReadOnlyDictionary<string, IBoundSubscription> subscriptions)
    {
        ArgumentNullException.ThrowIfNull(publishers);
        ArgumentNullException.ThrowIfNull(subscriptions);

        _publishers = publishers.ToFrozenDictionary(StringComparer.Ordinal);
        _subscriptions = subscriptions.ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>
    /// Total keyed lookup for a pre-bound publisher. Throws if
    /// <paramref name="key"/> is not present — missing keys are Phase 2
    /// invariant violations and must not be handled as runtime conditions.
    /// </summary>
    public IEventPublisher GetPublisher(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!_publishers.TryGetValue(key, out var publisher))
        {
            throw new KeyNotFoundException(
                $"No publisher binding for key '{key}'. The binding key space is closed at Phase 2; " +
                "missing keys indicate a Phase 2 invariant violation (vNext+8 Patch 2).");
        }
        return publisher;
    }

    /// <summary>
    /// Total keyed lookup for a pre-bound subscription. Throws if
    /// <paramref name="key"/> is not present — missing keys are Phase 2
    /// invariant violations and must not be handled as runtime conditions.
    /// </summary>
    public IBoundSubscription GetSubscription(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!_subscriptions.TryGetValue(key, out var subscription))
        {
            throw new KeyNotFoundException(
                $"No subscription binding for key '{key}'. The binding key space is closed at Phase 2; " +
                "missing keys indicate a Phase 2 invariant violation (vNext+8 Patch 2).");
        }
        return subscription;
    }

    /// <summary>
    /// Enumerates every pre-bound subscription. Used by the subscription
    /// host at startup to iterate and invoke <see cref="IBoundSubscription.StartAsync"/>
    /// on each binding. Order is non-deterministic; consumers must not rely
    /// on it for correctness.
    /// </summary>
    public IEnumerable<IBoundSubscription> AllSubscriptions => _subscriptions.Values;
}
