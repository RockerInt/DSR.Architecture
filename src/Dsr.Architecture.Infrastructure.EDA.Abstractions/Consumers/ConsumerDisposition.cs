namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;

/// <summary>
/// Host-actionable verdict produced by <see cref="IConsumerDispositionResolver"/>
/// after the consumer pipeline returns. The single contract every transport
/// (InMemory, Kafka, RabbitMQ, …) translates into its native disposition
/// primitive (commit/nack/DLQ-publish). Decouples handler semantics from
/// transport vocabulary.
/// </summary>
public enum ConsumerDisposition
{
    /// <summary>
    /// Handler succeeded (or the message was intentionally short-circuited
    /// via inbox dedup). The host MUST acknowledge / commit the offset.
    /// </summary>
    Ack = 0,

    /// <summary>
    /// Transient failure. The host MUST request redelivery via its native
    /// retry primitive (Kafka: do not commit; RabbitMQ: nack with requeue;
    /// InMemory: log + drop — no broker-side retry exists).
    /// </summary>
    Retry = 1,

    /// <summary>
    /// Terminal failure (poison, validation error, exhausted retries).
    /// The host MUST move the message to the dead-letter destination via
    /// its native DLQ primitive and acknowledge the original delivery so
    /// it is not redelivered.
    /// </summary>
    DeadLetter = 2,
}
