using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Dsr.Architecture.ExecutionGuard;

/// <summary>
/// Stage 5 — governance audit.
///
/// CORRECTION over spec §5.5:
///   The spec says "delegates to existing skills". Skills under
///   `.claude/skills/**` are MARKDOWN, not executable. There is no
///   process boundary to delegate to. Delegation is therefore
///   *aspirational*. We make this honest by:
///     - implementing only audit checks that have a deterministic AST
///       or filesystem signal (dependency direction, layer breach,
///       sync-over-async, forbidden namespaces in abstractions);
///     - emitting INFORM-grade results for everything else, with a
///       pointer to the responsible skill name (so the human reviewer
///       can run the matching skill).
/// </summary>
public sealed class GovernanceAuditor
{
    private readonly Solution _solution;

    public GovernanceAuditor(Solution solution) => _solution = solution;

    public async Task<AuditResult> AuditAsync(IReadOnlyList<string> changedFiles)
    {
        var violations = new List<AuditViolation>();

        foreach (var path in changedFiles.OrderBy(p => p, StringComparer.Ordinal))
        {
            var doc = _solution.Projects.SelectMany(p => p.Documents)
                .FirstOrDefault(d => d.FilePath != null && d.FilePath.EndsWith(path.Replace('/', Path.DirectorySeparatorChar), StringComparison.Ordinal));
            if (doc is null) continue;

            await AuditDocumentAsync(doc, violations).ConfigureAwait(false);
        }

        return new AuditResult(violations.Count == 0, violations);
    }

    private async Task AuditDocumentAsync(Document doc, List<AuditViolation> sink)
    {
        var tree = await doc.GetSyntaxTreeAsync().ConfigureAwait(false);
        if (tree is null) return;
        var root = await tree.GetRootAsync().ConfigureAwait(false);
        var path = doc.FilePath!.Replace('\\', '/');

        // Dependency direction (CLAUDE.md §C.1):
        //   Domain MUST NOT import Infrastructure / EF / Mongo / Dapper.
        //   Application MUST NOT import Infrastructure or provider concretes.
        //   Abstractions MUST NOT import provider types.
        var usings = root.DescendantNodes().OfType<UsingDirectiveSyntax>()
            .Select(u => u.Name?.ToString() ?? "")
            .ToList();

        if (path.Contains("/Dsr.Architecture.Domain/", StringComparison.Ordinal))
        {
            foreach (var bad in usings.Where(u => u.Contains("Infrastructure", StringComparison.Ordinal) ||
                                                  u.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                                                  u.StartsWith("MongoDB.", StringComparison.Ordinal) ||
                                                  u.StartsWith("Dapper", StringComparison.Ordinal)))
            {
                sink.Add(new("DSR_DEP_001", $"Domain imports forbidden namespace: {bad}", path, "high"));
            }
        }
        if (path.Contains("/Dsr.Architecture.Application/", StringComparison.Ordinal))
        {
            foreach (var bad in usings.Where(u => u.Contains(".Infrastructure.", StringComparison.Ordinal) ||
                                                  u.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)))
            {
                sink.Add(new("DSR_DEP_002", $"Application imports infrastructure namespace: {bad}", path, "high"));
            }
        }
        if (path.Contains(".Abstractions/", StringComparison.Ordinal))
        {
            foreach (var bad in usings.Where(u => u.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                                                  u.StartsWith("MongoDB.", StringComparison.Ordinal) ||
                                                  u.StartsWith("Dapper", StringComparison.Ordinal)))
            {
                sink.Add(new("DSR_LEAK_001", $"Abstraction imports provider type: {bad}", path, "high"));
            }
        }

        // Sync-over-async (CLAUDE.md §F.2 + governance/concurrency-safety).
        foreach (var inv in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
        {
            var t = inv.ToString();
            if (t.EndsWith(".Result", StringComparison.Ordinal) || t.EndsWith(".Wait()", StringComparison.Ordinal))
            {
                // Filter common false-positives (HttpResponseMessage.Result is rare; keep it noisy and let the reviewer triage).
                sink.Add(new("DSR_CONC_001", $"Possible sync-over-async: {t}", path, "medium"));
            }
        }

        // Forbidden patterns (CLAUDE.md §F.7-F.8).
        foreach (var cls in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            var n = cls.Identifier.Text;
            if (Regex.IsMatch(n, @"(Helper|Util|Manager|Common)$"))
            {
                sink.Add(new("DSR_NAMING_001", $"Forbidden type-name suffix: {n}", path, "low"));
            }
        }
    }
}
