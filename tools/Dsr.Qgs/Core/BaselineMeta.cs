using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dsr.Qgs.Core;

// Sidecar metadata for the baseline. Kept separate from baseline.json so the
// baseline contract remains stable; meta can evolve independently.
public sealed record BaselineMeta(
    int SchemaVersion,
    string CommitSha,
    DateTimeOffset LastUpdated,
    double LastScore,
    int LastHigh,
    int LastMedium,
    int LastLow,
    int LastNone,
    int LastGenuineFailures);

public static class BaselineMetaIo
{
    public const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    public static string PathFor(string qgsDir) => Path.Combine(qgsDir, "baseline.meta.json");

    public static async Task<BaselineMeta?> LoadAsync(string qgsDir, CancellationToken ct)
    {
        var path = PathFor(qgsDir);
        if (!File.Exists(path)) return null;
        await using var s = File.OpenRead(path);
        using var doc = await JsonDocument.ParseAsync(s, cancellationToken: ct).ConfigureAwait(false);
        var root = doc.RootElement;
        int sv = root.GetProperty("schemaVersion").GetInt32();
        if (sv != CurrentSchemaVersion)
            throw new InvalidOperationException($"Unsupported baseline.meta schemaVersion={sv}");
        return new BaselineMeta(
            SchemaVersion: sv,
            CommitSha: root.GetProperty("commitSha").GetString() ?? "",
            LastUpdated: root.GetProperty("lastUpdated").GetDateTimeOffset(),
            LastScore: root.GetProperty("lastScore").GetDouble(),
            LastHigh: root.GetProperty("lastHigh").GetInt32(),
            LastMedium: root.GetProperty("lastMedium").GetInt32(),
            LastLow: root.GetProperty("lastLow").GetInt32(),
            LastNone: root.GetProperty("lastNone").GetInt32(),
            LastGenuineFailures: root.GetProperty("lastGenuineFailures").GetInt32());
    }

    public static async Task SaveAsync(string qgsDir, BaselineMeta meta, CancellationToken ct)
    {
        Directory.CreateDirectory(qgsDir);
        var path = PathFor(qgsDir);
        var tmp = path + ".tmp";
        var payload = new
        {
            schemaVersion = meta.SchemaVersion,
            commitSha = meta.CommitSha,
            lastUpdated = meta.LastUpdated.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            lastScore = Math.Round(meta.LastScore, 2),
            lastHigh = meta.LastHigh,
            lastMedium = meta.LastMedium,
            lastLow = meta.LastLow,
            lastNone = meta.LastNone,
            lastGenuineFailures = meta.LastGenuineFailures
        };
        await using (var s = File.Create(tmp))
            await JsonSerializer.SerializeAsync(s, payload, JsonOptions, ct).ConfigureAwait(false);
        if (File.Exists(path)) File.Replace(tmp, path, destinationBackupFileName: null);
        else File.Move(tmp, path);
    }
}

// Pure decision: given the prior meta and the proposed new state, should we
// allow the baseline to be updated? Encapsulated so tests can pin the rule.
public static class BaselineDriftRule
{
    public sealed record Decision(bool Allow, IReadOnlyList<string> Reasons);

    public static Decision Evaluate(
        BaselineMeta? prior,
        int newNoneCount,
        int downgradeCount,
        double proposedScore)
    {
        var reasons = new List<string>();
        bool allow = true;

        if (newNoneCount > 0)
        {
            allow = false;
            reasons.Add($"refusing update: {newNoneCount} new NONE file(s) vs baseline");
        }
        if (downgradeCount > 0)
        {
            allow = false;
            reasons.Add($"refusing update: {downgradeCount} tier downgrade(s) vs baseline");
        }
        if (prior is not null && proposedScore < prior.LastScore)
        {
            allow = false;
            reasons.Add($"refusing update: proposed score {proposedScore:F2} < prior {prior.LastScore:F2}");
        }

        if (allow && reasons.Count == 0)
            reasons.Add("allow update: no regressions vs prior baseline");

        return new Decision(allow, reasons);
    }
}
