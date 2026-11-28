namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;

/// <summary>
/// Resolved mapping overrides for one integration event type, captured at
/// composition time via <c>IEdaBuilder.MapEvent&lt;TEvent&gt;</c>. Consumed
/// at runtime by <c>ITopicResolver</c> (for topic overrides) and by the
/// publish path (for schema-version overrides).
/// </summary>
/// <param name="TopicOverride">Explicit topic; null falls through to <c>[Topic]</c> attribute or URN convention.</param>
/// <param name="SchemaVersionOverride">Explicit schema version; null falls through to the event's own <c>SchemaVersion</c>.</param>
public sealed record EventMapping(
    string? TopicOverride,
    int? SchemaVersionOverride);
