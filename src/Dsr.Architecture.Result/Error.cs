using System.Text.Json.Serialization;

namespace Dsr.Architecture.Result;

/// <summary>
/// A structured failure record carrying a catalog code, category, and a
/// human-readable message. <see cref="Cause"/> is retained for diagnostics
/// and is deliberately excluded from JSON serialization.
/// </summary>
public sealed record Error(
    ErrorCode     Code,
    ErrorCategory Category,
    string        Message,
    [property: JsonIgnore] Exception? Cause = null)
{
    /// <summary>Factory for catalog-backed errors; enforces catalog-first construction at call sites.</summary>
    public static Error From(ErrorCode code, ErrorCategory category, string message, Exception? cause = null)
        => new(code, category, message, cause);
}
