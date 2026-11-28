using System.Diagnostics;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;

/// <summary>
/// Per-invocation context passed to <see cref="IEventConsumer{TEvent}"/>.
/// Carries provider-set runtime data without coupling the handler to any
/// transport. Anything the handler needs that is not in this record MUST
/// be obtained via constructor injection — no service-locator lookups.
/// </summary>
/// <param name="ConsumerName">Logical consumer name as registered (e.g. "send-order-confirmation").</param>
/// <param name="BusName">Logical bus name the message arrived on (e.g. "orders").</param>
/// <param name="DeliveryAttempt">1-based attempt counter for this consumer.</param>
/// <param name="DequeuedAtUtc">UTC timestamp when the host pulled the message off the transport.</param>
/// <param name="Activity">Current OTEL <see cref="Activity"/> scoped to handler execution; null if tracing is disabled.</param>
public sealed record ConsumerContext(
    string ConsumerName,
    string BusName,
    int DeliveryAttempt,
    DateTime DequeuedAtUtc,
    Activity? Activity);
