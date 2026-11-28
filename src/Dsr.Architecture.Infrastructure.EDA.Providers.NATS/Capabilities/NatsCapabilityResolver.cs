namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;

/// <summary>
/// Phase 2 capability resolver. Produces a frozen <see cref="NatsCapabilitySet"/>
/// from the registered transport mode. Invoked exactly once per registration
/// by <c>NatsStartupOrchestrator</c> after <c>NatsOptionsValidator</c> passes
/// and before <c>NatsCapabilityValidator</c> runs.
/// </summary>
/// <remarks>
/// <para>
/// Deterministic transformation over fully-materialized inputs — no I/O, no
/// time, no randomness, no DI container or global-registry access. Inputs
/// MUST be fully materialized by the caller before invocation; the resolver
/// does not consult <c>IOptions</c>, <c>IOptionsMonitor</c>, service locators,
/// or any mutable ambient state at execution time.
/// </para>
/// <para>
/// The capability set is a pure function of the bound transport mode:
/// core NATS implies <c>(None, None, None)</c>; JetStream implies
/// <c>(Persistent, ServerDriven, PerSubjectPerConsumer)</c>. Options and
/// registered event mappings do NOT influence the capability set — they are
/// reconciled against it by <c>NatsCapabilityValidator</c> at Step 10.
/// </para>
/// </remarks>
internal static class NatsCapabilityResolver
{
    /// <summary>Resolves the frozen <see cref="NatsCapabilitySet"/> for the given <paramref name="mode"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="mode"/> is not a known transport mode.</exception>
    public static NatsCapabilitySet Resolve(NatsTransportMode mode)
    {
        return mode switch
        {
            NatsTransportMode.CoreNats => new NatsCapabilitySet(
                Durability.None,
                RetrySupport.None,
                OrderingGuarantee.None),

            NatsTransportMode.JetStream => new NatsCapabilitySet(
                Durability.Persistent,
                RetrySupport.ServerDriven,
                OrderingGuarantee.PerSubjectPerConsumer),

            _ => throw new ArgumentOutOfRangeException(
                nameof(mode),
                mode,
                $"Unknown NATS transport mode: {mode}."),
        };
    }
}

/// <summary>
/// Transport mode selected at DI registration. Bound for the execution
/// lifetime per Macro Plan vNext+3 §1.Dual-mode selection. The provider
/// exposes one <c>IEdaBuilder</c> extension per mode; a single registration
/// call owns exactly one mode with no implicit mixing.
/// </summary>
internal enum NatsTransportMode
{
    /// <summary>Core NATS — fire-and-forget pub/sub with queue-group fan-out. At-most-once; no server-driven retry; no ordering guarantee.</summary>
    CoreNats,

    /// <summary>JetStream — persistent streams with durable consumers, server-driven redelivery, and per-subject-per-consumer ordering.</summary>
    JetStream,
}
