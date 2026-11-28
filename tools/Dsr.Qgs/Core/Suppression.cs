using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.FileSystemGlobbing;

namespace Dsr.Qgs.Core;

public enum SuppressionVerdict { Genuine, Environmental }

public sealed record Suppression(
    string Id,
    string Kind,
    string SourcePattern,
    string DetailPattern,
    string Reason,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    string CreatedBy);

public interface ISuppressionRegistry
{
    SuppressionVerdict Classify(IegFailure failure);
    IReadOnlyList<Suppression> All { get; }
    IReadOnlyList<Suppression> Active { get; }
    Suppression? Match(IegFailure failure);

    // v1.1: produce an audit record for the given failure stream. Tracks per-rule
    // hit counts, unused active rules, and rules expiring within `expiryHorizon`.
    SuppressionAudit Audit(IReadOnlyList<IegFailure> failures, TimeSpan expiryHorizon);
}

public sealed record SuppressionAudit(
    IReadOnlyList<SuppressionAuditEntry> Entries,
    IReadOnlyList<Suppression> UnusedActive,
    IReadOnlyList<Suppression> ExpiringSoon,
    IReadOnlyList<Suppression> AlreadyExpired);

public sealed record SuppressionAuditEntry(
    Suppression Rule,
    int MatchCount,
    IReadOnlyList<IegFailure> Sample);

public sealed class SuppressionRegistry : ISuppressionRegistry
{
    private readonly IClock _clock;
    private readonly List<Suppression> _all;
    private readonly List<(Suppression Rule, Matcher Matcher, Regex DetailRx)> _compiled;

    public SuppressionRegistry(IEnumerable<Suppression> rules, IClock clock)
    {
        _clock = clock;
        _all = rules.ToList();
        _compiled = _all.Select(r =>
        {
            var matcher = new Matcher(StringComparison.Ordinal);
            matcher.AddInclude(r.SourcePattern);
            var rx = new Regex(string.IsNullOrEmpty(r.DetailPattern) ? ".*" : r.DetailPattern,
                               RegexOptions.Compiled | RegexOptions.CultureInvariant);
            return (r, matcher, rx);
        }).ToList();
    }

    public IReadOnlyList<Suppression> All => _all;

    public IReadOnlyList<Suppression> Active
        => _all.Where(r => r.ExpiresAt > _clock.UtcNow).ToList();

    public Suppression? Match(IegFailure failure)
    {
        foreach (var (rule, matcher, rx) in _compiled)
        {
            if (rule.ExpiresAt <= _clock.UtcNow) continue;
            if (!string.Equals(rule.Kind, failure.Kind, StringComparison.Ordinal)) continue;
            if (!MatchesPath(matcher, failure.Source)) continue;
            if (!rx.IsMatch(failure.Detail ?? "")) continue;
            return rule;
        }
        return null;
    }

    public SuppressionVerdict Classify(IegFailure failure)
        => Match(failure) is null ? SuppressionVerdict.Genuine : SuppressionVerdict.Environmental;

    public SuppressionAudit Audit(IReadOnlyList<IegFailure> failures, TimeSpan expiryHorizon)
    {
        var hits = new Dictionary<string, List<IegFailure>>(StringComparer.Ordinal);
        foreach (var rule in _all) hits[rule.Id] = new List<IegFailure>();

        foreach (var failure in failures)
        {
            var match = Match(failure);
            if (match is not null) hits[match.Id].Add(failure);
        }

        var now = _clock.UtcNow;
        var horizon = now + expiryHorizon;

        var entries = _all
            .OrderBy(r => r.Kind, StringComparer.Ordinal)
            .ThenBy(r => r.SourcePattern, StringComparer.Ordinal)
            .Select(r => new SuppressionAuditEntry(
                Rule: r,
                MatchCount: hits[r.Id].Count,
                Sample: hits[r.Id].Take(3).ToList()))
            .ToList();

        var active = _all.Where(r => r.ExpiresAt > now).ToList();
        var unused = active.Where(r => hits[r.Id].Count == 0).ToList();
        var expiringSoon = active.Where(r => r.ExpiresAt <= horizon).ToList();
        var alreadyExpired = _all.Where(r => r.ExpiresAt <= now).ToList();

        return new SuppressionAudit(entries, unused, expiringSoon, alreadyExpired);
    }

    private static bool MatchesPath(Matcher m, string source)
    {
        // Microsoft.Extensions.FileSystemGlobbing matches *relative* paths. The
        // failure.source is absolute; convert to a candidate-relative form by
        // taking the path tail and also trying it as-is.
        var candidates = new List<string> { source };
        var idx = source.IndexOf("/src/", StringComparison.Ordinal);
        if (idx >= 0) candidates.Add(source[(idx + 1)..]);
        idx = source.IndexOf("/tests/", StringComparison.Ordinal);
        if (idx >= 0) candidates.Add(source[(idx + 1)..]);

        // Also try just the file name segment for very loose patterns.
        candidates.Add(Path.GetFileName(source));

        foreach (var c in candidates)
        {
            var result = m.Match(c.Replace('\\', '/'));
            if (result.HasMatches) return true;
        }
        return false;
    }
}

public static class SuppressionIo
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public const int CurrentSchemaVersion = 1;

    public static string PathFor(string qgsDir) => Path.Combine(qgsDir, "suppressions.json");

    public static async Task<List<Suppression>> LoadAsync(string qgsDir, CancellationToken ct)
    {
        var path = PathFor(qgsDir);
        if (!File.Exists(path)) return new();
        await using var s = File.OpenRead(path);
        using var doc = await JsonDocument.ParseAsync(s, cancellationToken: ct).ConfigureAwait(false);
        var root = doc.RootElement;
        int sv = root.GetProperty("schemaVersion").GetInt32();
        if (sv != CurrentSchemaVersion)
            throw new InvalidOperationException($"Unsupported suppressions schemaVersion={sv}");

        var list = new List<Suppression>();
        foreach (var r in root.GetProperty("rules").EnumerateArray())
        {
            list.Add(new Suppression(
                Id: r.GetProperty("id").GetString() ?? Guid.NewGuid().ToString(),
                Kind: r.GetProperty("kind").GetString() ?? "",
                SourcePattern: r.GetProperty("sourcePattern").GetString() ?? "**",
                DetailPattern: r.TryGetProperty("detailPattern", out var dp) ? dp.GetString() ?? ".*" : ".*",
                Reason: r.TryGetProperty("reason", out var rsn) ? rsn.GetString() ?? "" : "",
                CreatedAt: r.GetProperty("createdAt").GetDateTimeOffset(),
                ExpiresAt: r.GetProperty("expiresAt").GetDateTimeOffset(),
                CreatedBy: r.TryGetProperty("createdBy", out var cb) ? cb.GetString() ?? "" : ""));
        }
        return list;
    }

    public static async Task SaveAsync(string qgsDir, IReadOnlyList<Suppression> rules, CancellationToken ct)
    {
        Directory.CreateDirectory(qgsDir);
        var path = PathFor(qgsDir);
        var tmp = path + ".tmp";
        var payload = new
        {
            schemaVersion = CurrentSchemaVersion,
            rules = rules
                .OrderBy(r => r.Kind, StringComparer.Ordinal)
                .ThenBy(r => r.SourcePattern, StringComparer.Ordinal)
                .ThenBy(r => r.Id, StringComparer.Ordinal)
                .Select(r => new
                {
                    id = r.Id,
                    kind = r.Kind,
                    sourcePattern = r.SourcePattern,
                    detailPattern = r.DetailPattern,
                    reason = r.Reason,
                    createdAt = r.CreatedAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    expiresAt = r.ExpiresAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    createdBy = r.CreatedBy
                })
        };
        await using (var s = File.Create(tmp))
            await JsonSerializer.SerializeAsync(s, payload, JsonOptions, ct).ConfigureAwait(false);
        if (File.Exists(path)) File.Replace(tmp, path, destinationBackupFileName: null);
        else File.Move(tmp, path);
    }
}
