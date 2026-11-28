namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Routing;

/// <summary>
/// Overrides the conventional topic derived from <c>MessageType</c> for a
/// specific integration event record. Applied to the event's CLR type;
/// inheritance is off so consumers cannot silently retarget.
/// </summary>
/// <param name="topic">The destination topic to use for this event type.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = false)]
public sealed class TopicAttribute(string topic) : Attribute
{
    /// <summary>The explicit topic override.</summary>
    public string Topic { get; } = topic;
}
