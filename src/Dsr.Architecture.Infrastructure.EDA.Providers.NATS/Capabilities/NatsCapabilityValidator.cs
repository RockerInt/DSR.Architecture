using System.Diagnostics.CodeAnalysis;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;

/// <summary>
/// Phase 2 capability contract enforcement. Reconciles a declared
/// <see cref="NatsDeclaredIntent"/> against the resolved
/// <see cref="NatsCapabilitySet"/> produced by
/// <see cref="NatsCapabilityResolver"/>. A declared requirement that the
/// bound transport cannot satisfy is a startup failure — always —
/// per Macro Plan vNext+3 R11. There is no diagnostic-mode bypass.
/// </summary>
/// <remarks>
/// <para>
/// Deterministic; no I/O; no time; no randomness. Failures are reported with
/// a single diagnostic naming the mapping id, the offending dimension, the
/// declared requirement, and the bound transport's actual value. The
/// diagnostic shape is stable so downstream log/metric consumers can pattern
/// on it.
/// </para>
/// <para>
/// Dimension evaluation order is fixed: Durability → RetrySupport →
/// OrderingGuarantee → outbox eligibility. Evaluation short-circuits on the
/// first failure; callers aggregating across multiple intents iterate and
/// collect per-intent diagnostics.
/// </para>
/// </remarks>
internal static class NatsCapabilityValidator
{
    /// <summary>
    /// Validates <paramref name="intent"/> against <paramref name="capabilities"/>.
    /// </summary>
    /// <returns><c>true</c> when every declared requirement is satisfied; otherwise sets <paramref name="error"/> to a descriptive message.</returns>
    public static bool Validate(
        NatsDeclaredIntent intent,
        NatsCapabilitySet capabilities,
        [NotNullWhen(false)] out string? error)
    {
        ArgumentNullException.ThrowIfNull(intent);
        ArgumentNullException.ThrowIfNull(capabilities);

        // ── Dimension: Durability ────────────────────────────────────────
        if (intent.RequiresDurability && capabilities.Durability != Durability.Persistent)
        {
            error = Format(
                intent.Id,
                dimension: nameof(Durability),
                declaredNeed: "Persistent (RequiresDurability = true)",
                boundValue: capabilities.Durability.ToString());
            return false;
        }

        // ── Dimension: RetrySupport ──────────────────────────────────────
        if (intent.RequiresServerDrivenRetry && capabilities.RetrySupport != RetrySupport.ServerDriven)
        {
            error = Format(
                intent.Id,
                dimension: nameof(RetrySupport),
                declaredNeed: "ServerDriven (RequiresServerDrivenRetry = true)",
                boundValue: capabilities.RetrySupport.ToString());
            return false;
        }

        // ── Dimension: OrderingGuarantee ─────────────────────────────────
        if (intent.RequiresPerSubjectOrdering && capabilities.OrderingGuarantee != OrderingGuarantee.PerSubjectPerConsumer)
        {
            error = Format(
                intent.Id,
                dimension: nameof(OrderingGuarantee),
                declaredNeed: "PerSubjectPerConsumer (RequiresPerSubjectOrdering = true)",
                boundValue: capabilities.OrderingGuarantee.ToString());
            return false;
        }

        // ── Outbox eligibility (vNext+3 R6) ──────────────────────────────
        // Outbox-driven delivery requires Durability = Persistent. At-most-once
        // subscriptions (core NATS) are INELIGIBLE for outbox-driven delivery.
        if (intent.OutboxDriven && capabilities.Durability != Durability.Persistent)
        {
            error =
                $"NATS capability mismatch: mapping '{intent.Id}' is OutboxDriven which requires " +
                $"Durability = Persistent; bound transport provides Durability = {capabilities.Durability}. " +
                "At-most-once subscriptions are ineligible for outbox-driven delivery (vNext+3 R6).";
            return false;
        }

        error = null;
        return true;
    }

    private static string Format(string mappingId, string dimension, string declaredNeed, string boundValue)
        => $"NATS capability mismatch: mapping '{mappingId}' declares {dimension} = {declaredNeed} " +
           $"but bound transport provides {dimension} = {boundValue}.";
}
