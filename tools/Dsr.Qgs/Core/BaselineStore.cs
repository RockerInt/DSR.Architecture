using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dsr.Qgs.Core;

public interface IBaselineStore
{
    Task<Baseline?> LoadAsync(string qgsDir, CancellationToken ct);
    Task SaveAsync(string qgsDir, Baseline baseline, CancellationToken ct);
    string PathFor(string qgsDir);
}

public sealed class BaselineStore : IBaselineStore
{
    public const int CurrentSchemaVersion = 1;

    // Stable, deterministic JSON. Indented for human review (file is git-tracked).
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public string PathFor(string qgsDir) => Path.Combine(qgsDir, "baseline.json");

    public async Task<Baseline?> LoadAsync(string qgsDir, CancellationToken ct)
    {
        var path = PathFor(qgsDir);
        if (!File.Exists(path)) return null;

        await using var stream = File.OpenRead(path);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        var root = doc.RootElement;

        int sv = root.GetProperty("schemaVersion").GetInt32();
        if (sv != CurrentSchemaVersion)
            throw new InvalidOperationException(
                $"Unsupported baseline schemaVersion={sv}, expected {CurrentSchemaVersion}.");

        string sha = root.GetProperty("sha").GetString() ?? "";
        var capturedAt = root.GetProperty("capturedAt").GetDateTimeOffset();

        var tiers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in root.GetProperty("tiers").EnumerateObject())
            tiers[RepoPath.Normalize(p.Name)] = p.Value.GetString() ?? TierConstants.Unknown;

        var conf = new Dictionary<string, double>(StringComparer.Ordinal);
        if (root.TryGetProperty("confidence", out var confEl))
        {
            foreach (var p in confEl.EnumerateObject())
                conf[RepoPath.Normalize(p.Name)] = p.Value.GetDouble();
        }

        var failuresObj = root.GetProperty("failures");
        var genuine = ReadFailures(failuresObj.GetProperty("genuine"));
        var suppressed = ReadFailures(failuresObj.GetProperty("suppressed"));

        var c = root.GetProperty("counts");
        var counts = new IegCounts(
            High: c.GetProperty("high").GetInt32(),
            Medium: c.GetProperty("medium").GetInt32(),
            Low: c.GetProperty("low").GetInt32(),
            None: c.GetProperty("none").GetInt32(),
            Failures: c.GetProperty("failures").GetInt32());

        return new Baseline(sv, sha, capturedAt, tiers, conf, suppressed, genuine, counts);
    }

    public async Task SaveAsync(string qgsDir, Baseline baseline, CancellationToken ct)
    {
        Directory.CreateDirectory(qgsDir);
        var path = PathFor(qgsDir);

        // Atomic write via temp + replace — prevents partial baseline on crash.
        var tmp = path + ".tmp";

        // Serialize via a deterministic shape (sorted keys).
        var payload = new
        {
            schemaVersion = baseline.SchemaVersion,
            sha = baseline.Sha,
            capturedAt = baseline.CapturedAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            counts = new
            {
                high = baseline.Counts.High,
                medium = baseline.Counts.Medium,
                low = baseline.Counts.Low,
                none = baseline.Counts.None,
                failures = baseline.Counts.Failures
            },
            tiers = baseline.TierByFile
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .ToDictionary(kv => kv.Key, kv => kv.Value),
            confidence = baseline.ConfidenceByFile
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .ToDictionary(kv => kv.Key, kv => Math.Round(kv.Value, 4)),
            failures = new
            {
                genuine = baseline.GenuineFailures
                    .OrderBy(f => f.Source, StringComparer.Ordinal)
                    .ThenBy(f => f.Kind, StringComparer.Ordinal)
                    .Select(f => new { source = f.Source, kind = f.Kind, detail = f.Detail }),
                suppressed = baseline.SuppressedFailures
                    .OrderBy(f => f.Source, StringComparer.Ordinal)
                    .ThenBy(f => f.Kind, StringComparer.Ordinal)
                    .Select(f => new { source = f.Source, kind = f.Kind, detail = f.Detail })
            }
        };

        await using (var stream = File.Create(tmp))
            await JsonSerializer.SerializeAsync(stream, payload, JsonOptions, ct).ConfigureAwait(false);

        if (File.Exists(path)) File.Replace(tmp, path, destinationBackupFileName: null);
        else File.Move(tmp, path);
    }

    private static IReadOnlyList<IegFailure> ReadFailures(JsonElement arr)
    {
        var list = new List<IegFailure>();
        foreach (var x in arr.EnumerateArray())
        {
            list.Add(new IegFailure(
                RepoPath.Normalize(x.GetProperty("source").GetString() ?? ""),
                x.GetProperty("kind").GetString() ?? "",
                x.GetProperty("detail").GetString() ?? ""));
        }
        return list;
    }
}
