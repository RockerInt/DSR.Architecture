namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

/// <summary>
/// Temporary, dated exceptions to the reflection fitness functions, mirroring the
/// FF-002 workflow scan (.github/workflows/architecture-gates.yml). Each entry
/// matches one current call site, so new reflection in the same file still fails.
/// Tracked in docs/Claude/featurespecs/FS-ARCH-C.json.
/// </summary>
internal static class ArchitectureExceptions
{
    /// <summary>After this date the exceptions stop applying and the fitness tests fail.</summary>
    internal static readonly DateTimeOffset FsArchCExpiresUtc = new(2027, 2, 28, 23, 59, 59, TimeSpan.Zero);

    /// <summary>
    /// FS-ARCH-C-02: EfErrorTranslator.TryGetSqlNumber reads SqlException.Number by
    /// reflection to avoid a SqlClient package reference.
    /// </summary>
    private static bool IsFsArchC02(string violation)
        => violation.StartsWith("EfErrorTranslator.cs:", StringComparison.Ordinal)
           && violation.Contains("candidate.GetType().GetProperty(\"Number\")", StringComparison.Ordinal);

    /// <summary>
    /// Removes the FS-ARCH-C reflection exceptions from <paramref name="violations"/>
    /// while they are in force, as of <paramref name="timeProvider"/>.
    /// </summary>
    internal static List<string> WithoutReflectionExceptions(IEnumerable<string> violations, TimeProvider timeProvider)
        => timeProvider.GetUtcNow() > FsArchCExpiresUtc
            ? violations.ToList()
            : violations.Where(v => !IsFsArchC02(v)).ToList();
}
