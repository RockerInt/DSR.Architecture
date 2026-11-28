using System.Text.Json;
using Dsr.Qgs.Core;
using Dsr.Qgs.Gate;

namespace Dsr.Qgs.Trend;

public sealed record TrendRecord(
    string Sha,
    DateTimeOffset Timestamp,
    IegCounts Counts,
    GateOutcome Gate,
    GateMode Mode);

public interface ITrendWriter
{
    Task AppendAsync(string qgsDir, TrendRecord record, CancellationToken ct);
    Task<IReadOnlyList<TrendRecord>> ReadAllAsync(string qgsDir, CancellationToken ct);
    Task RotateAsync(string qgsDir, CancellationToken ct);
    string PathFor(string qgsDir);
}

public sealed class TrendWriter : ITrendWriter
{
    // v1.1: bounded history. Trend records older than MaxAgeDays AND beyond the
    // most recent MaxRecords are dropped. Both constraints apply (whichever is
    // more restrictive wins) to keep `git log` and CI artifact size predictable.
    public const int MaxRecords = 1000;
    public const int MaxAgeDays = 90;

    private readonly IClock _clock;

    public TrendWriter() : this(new SystemClock()) { }

    public TrendWriter(IClock clock) => _clock = clock;

    public string PathFor(string qgsDir) => Path.Combine(qgsDir, "trend.jsonl");

    public async Task AppendAsync(string qgsDir, TrendRecord r, CancellationToken ct)
    {
        Directory.CreateDirectory(qgsDir);
        var path = PathFor(qgsDir);

        var line = JsonSerializer.Serialize(new
        {
            sha = r.Sha,
            timestamp = r.Timestamp.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            counts = new
            {
                high = r.Counts.High,
                medium = r.Counts.Medium,
                low = r.Counts.Low,
                none = r.Counts.None,
                failures = r.Counts.Failures
            },
            gate = r.Gate.ToString().ToUpperInvariant(),
            mode = r.Mode == GateMode.Strict ? "strict" : "non-strict"
        });

        await File.AppendAllTextAsync(path, line + "\n", ct).ConfigureAwait(false);

        // Rotate after every append. Cheap O(N) on small files; bounded growth.
        await RotateAsync(qgsDir, ct).ConfigureAwait(false);
    }

    public async Task RotateAsync(string qgsDir, CancellationToken ct)
    {
        var path = PathFor(qgsDir);
        if (!File.Exists(path)) return;

        var lines = await File.ReadAllLinesAsync(path, ct).ConfigureAwait(false);
        if (lines.Length <= MaxRecords)
        {
            // Cheap path: still inside record cap. Apply only the age filter if needed.
            var cutoff = _clock.UtcNow - TimeSpan.FromDays(MaxAgeDays);
            var keepAll = !lines.Any(l => IsBefore(l, cutoff));
            if (keepAll) return;
        }

        var withinAge = new List<string>(lines.Length);
        var ageCutoff = _clock.UtcNow - TimeSpan.FromDays(MaxAgeDays);
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (!IsBefore(line, ageCutoff)) withinAge.Add(line);
        }

        // Then keep only the most recent MaxRecords by file order (append order).
        var pruned = withinAge.Count <= MaxRecords
            ? withinAge
            : withinAge.Skip(withinAge.Count - MaxRecords).ToList();

        var tmp = path + ".tmp";
        await File.WriteAllLinesAsync(tmp, pruned, ct).ConfigureAwait(false);
        if (File.Exists(path)) File.Replace(tmp, path, destinationBackupFileName: null);
        else File.Move(tmp, path);
    }

    private static bool IsBefore(string jsonLine, DateTimeOffset cutoff)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonLine);
            if (!doc.RootElement.TryGetProperty("timestamp", out var ts)) return false;
            return ts.GetDateTimeOffset() < cutoff;
        }
        catch
        {
            return false; // Malformed line is kept; never silently drop on a parse error.
        }
    }

    public async Task<IReadOnlyList<TrendRecord>> ReadAllAsync(string qgsDir, CancellationToken ct)
    {
        var path = PathFor(qgsDir);
        if (!File.Exists(path)) return Array.Empty<TrendRecord>();

        var list = new List<TrendRecord>();
        foreach (var line in await File.ReadAllLinesAsync(path, ct).ConfigureAwait(false))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            var c = root.GetProperty("counts");
            list.Add(new TrendRecord(
                Sha: root.GetProperty("sha").GetString() ?? "",
                Timestamp: root.GetProperty("timestamp").GetDateTimeOffset(),
                Counts: new IegCounts(
                    c.GetProperty("high").GetInt32(),
                    c.GetProperty("medium").GetInt32(),
                    c.GetProperty("low").GetInt32(),
                    c.GetProperty("none").GetInt32(),
                    c.GetProperty("failures").GetInt32()),
                Gate: Enum.TryParse<GateOutcome>(root.GetProperty("gate").GetString(), true, out var go) ? go : GateOutcome.Pass,
                Mode: string.Equals(root.GetProperty("mode").GetString(), "strict", StringComparison.OrdinalIgnoreCase)
                    ? GateMode.Strict : GateMode.NonStrict));
        }
        return list;
    }
}
