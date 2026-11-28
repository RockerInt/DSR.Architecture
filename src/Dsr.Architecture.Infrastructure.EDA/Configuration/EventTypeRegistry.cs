using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

namespace Dsr.Architecture.Infrastructure.EDA.Configuration;

/// <summary>
/// Default <see cref="IEventTypeRegistry"/>. Mutable from composition
/// (populated by <c>EdaBuilder.MapEvent&lt;TEvent&gt;</c>); read-only on
/// the hot path. Two <see cref="ConcurrentDictionary{TKey,TValue}"/>-backed
/// lookups support O(1) lock-free reads in both directions; a single lock
/// guards the (rare) compound write so Type↔URN bijection is preserved.
/// </summary>
/// <remarks>
/// Collision policy: registering the same (Type, MessageType) pair twice is
/// idempotent. Registering a different MessageType for an existing Type, or
/// a different Type for an existing MessageType, throws — silent overwrite
/// would route subsequent envelopes to the wrong typed handler at runtime.
/// </remarks>
internal sealed class EventTypeRegistry : IEventTypeRegistry
{
    private readonly object _writeLock = new();
    private readonly ConcurrentDictionary<Type, string> _typeToMessageType = new();
    private readonly ConcurrentDictionary<string, Type> _messageTypeToType =
        new(StringComparer.Ordinal);

    /// <summary>
    /// Composition-time registration. Idempotent on the same pair; throws on
    /// any conflicting (Type, MessageType) collision so boot fails fast.
    /// </summary>
    public void Register(Type eventType, string messageType)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        ArgumentException.ThrowIfNullOrWhiteSpace(messageType);

        if (!typeof(IIntegrationEvent).IsAssignableFrom(eventType))
        {
            throw new ArgumentException(
                $"Cannot register {eventType.FullName}: must implement IIntegrationEvent.",
                nameof(eventType));
        }

        lock (_writeLock)
        {
            if (_typeToMessageType.TryGetValue(eventType, out var existingMessageType))
            {
                if (string.Equals(existingMessageType, messageType, StringComparison.Ordinal))
                    return; // idempotent
                throw new InvalidOperationException(
                    $"Type {eventType.FullName} is already registered with " +
                    $"MessageType '{existingMessageType}'; cannot rebind to '{messageType}'.");
            }

            if (_messageTypeToType.TryGetValue(messageType, out var existingType))
            {
                // existingType != eventType (we already checked _typeToMessageType above).
                throw new InvalidOperationException(
                    $"MessageType '{messageType}' is already registered to " +
                    $"{existingType.FullName}; cannot rebind to {eventType.FullName}. " +
                    "Two CLR types cannot share the same wire URN.");
            }

            _typeToMessageType[eventType] = messageType;
            _messageTypeToType[messageType] = eventType;
        }
    }

    /// <inheritdoc />
    public bool TryResolveType(string messageType, out Type eventType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageType);
        if (_messageTypeToType.TryGetValue(messageType, out var found))
        {
            eventType = found;
            return true;
        }
        eventType = typeof(object); // sentinel; callers MUST honor the false return
        return false;
    }

    /// <inheritdoc />
    public bool TryResolveMessageType(Type eventType, out string messageType)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        if (_typeToMessageType.TryGetValue(eventType, out var found))
        {
            messageType = found;
            return true;
        }
        messageType = string.Empty;
        return false;
    }

    /// <inheritdoc />
    public IReadOnlyCollection<Type> RegisteredTypes => [.. _typeToMessageType.Keys];

    /// <summary>
    /// Extracts the wire <c>MessageType</c> URN from <typeparamref name="TEvent"/>
    /// without invoking its constructor. Relies on the canonical
    /// expression-bodied implementation
    /// <c>public override string MessageType =&gt; "urn:...";</c> which does not
    /// touch instance state. Throws a diagnostic exception when the implementation
    /// reads instance state and therefore fails on an uninitialized object.
    /// </summary>
    public static string ExtractMessageType<TEvent>()
        where TEvent : IIntegrationEvent
    {
        IIntegrationEvent instance;
        try
        {
            instance = (IIntegrationEvent)RuntimeHelpers.GetUninitializedObject(typeof(TEvent));
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Cannot allocate uninitialized {typeof(TEvent).FullName} to extract " +
                "its MessageType. Confirm the type is a concrete record/class " +
                "implementing IIntegrationEvent.", ex);
        }

        string messageType;
        try
        {
            messageType = instance.MessageType;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"{typeof(TEvent).FullName}.MessageType threw on an uninitialized " +
                "instance. MessageType MUST be implementable without reading instance " +
                "state — use the canonical pattern: " +
                "`public override string MessageType => \"urn:...\";`.", ex);
        }

        if (string.IsNullOrWhiteSpace(messageType))
        {
            throw new InvalidOperationException(
                $"{typeof(TEvent).FullName}.MessageType returned null or whitespace. " +
                "MessageType MUST be a non-empty stable URN " +
                "(e.g. \"urn:dsr:orders:order-placed\").");
        }

        return messageType;
    }
}
