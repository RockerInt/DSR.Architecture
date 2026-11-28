namespace Dsr.Architecture.Result;

/// <summary>
/// Two-part closed identifier for a catalogued failure. Consumers of
/// <c>Dsr.Architecture.*</c> are forbidden from constructing codes under
/// the <c>dsr.*</c> namespace — enforced by <c>DSR_RES_001</c>.
/// </summary>
/// <param name="Namespace">Owning namespace (e.g. <c>"dsr.persistence"</c>).</param>
/// <param name="Key">Stable key within the namespace (e.g. <c>"concurrency"</c>).</param>
public readonly record struct ErrorCode(string Namespace, string Key)
{
    /// <summary>Dotted full form for telemetry and log output.</summary>
    public override string ToString() => $"{Namespace}.{Key}";
}
