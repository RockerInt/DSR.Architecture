namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;

/// <summary>
/// Declared consumer or publisher intent as expressed at registration time.
/// Represents what a mapping <em>requires</em> from the bound transport along
/// the three capability dimensions (Macro Plan vNext+3 §1.Capability ↔
/// Consumer Intent link).
/// </summary>
/// <remarks>
/// <para>
/// Consumer intent is expressed through declared disposition expectations,
/// delivery guarantees, and ordering requirements (vNext+3 R14). This type
/// captures those requirements in a transport-agnostic shape so the
/// <see cref="NatsCapabilityValidator"/> can reconcile them against the
/// resolved <see cref="NatsCapabilitySet"/> at Phase 2.
/// </para>
/// <para>
/// Immutable value record. Produced by whichever startup component aggregates
/// mapping declarations; consumed only by the capability validator.
/// </para>
/// </remarks>
/// <param name="Id">Mapping id or consumer name, surfaced verbatim in validation diagnostics.</param>
/// <param name="RequiresDurability">The mapping requires transport-level durability (message survives broker restart). Implies <c>Durability = Persistent</c>.</param>
/// <param name="RequiresServerDrivenRetry">The mapping requires server-driven redelivery (nak / ack-wait). Implies <c>RetrySupport = ServerDriven</c>.</param>
/// <param name="RequiresPerSubjectOrdering">The mapping requires strict per-subject-per-consumer ordering. Implies <c>OrderingGuarantee = PerSubjectPerConsumer</c>.</param>
/// <param name="OutboxDriven">The mapping is fed by the EF outbox relay. Implies <c>Durability = Persistent</c> (vNext+3 R6); at-most-once subscriptions are ineligible for outbox-driven delivery.</param>
internal sealed record NatsDeclaredIntent(
    string Id,
    bool RequiresDurability,
    bool RequiresServerDrivenRetry,
    bool RequiresPerSubjectOrdering,
    bool OutboxDriven);
