using System.Text.Json;

namespace Dsr.Qgs.Core;

public interface IIegReportReader
{
    Task<IegReport> ReadAsync(string path, CancellationToken ct);
}

public sealed class IegReportReader : IIegReportReader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly IClock _clock;
    private readonly string? _repoRoot;

    public IegReportReader(IClock clock, string? repoRoot = null)
    {
        _clock = clock;
        _repoRoot = repoRoot;
    }

    private string Norm(string? path) => RepoPath.Normalize(path ?? "", _repoRoot);

    public async Task<IegReport> ReadAsync(string path, CancellationToken ct)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"IEG report not found: {path}");

        await using var stream = File.OpenRead(path);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

        var root = doc.RootElement;

        string status = root.TryGetProperty("status", out var s) ? s.GetString() ?? "" : "";
        string summary = root.TryGetProperty("summary", out var su) ? su.GetString() ?? "" : "";

        var files = new List<IegFile>();
        if (root.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in details.EnumerateArray())
            {
                files.Add(new IegFile(
                    Source: Norm(d.TryGetProperty("source", out var src) ? src.GetString() : ""),
                    Tests: d.TryGetProperty("tests", out var t) && t.ValueKind == JsonValueKind.Array
                        ? t.EnumerateArray().Select(x => Norm(x.GetString())).ToList()
                        : Array.Empty<string>(),
                    Confidence: d.TryGetProperty("confidence", out var c) && c.ValueKind == JsonValueKind.Number
                        ? c.GetDouble() : 0,
                    Tier: d.TryGetProperty("tier", out var ti) ? (ti.GetString() ?? TierConstants.Unknown) : TierConstants.Unknown,
                    Signals: d.TryGetProperty("signals", out var sg) && sg.ValueKind == JsonValueKind.Array
                        ? sg.EnumerateArray().Select(x => x.GetString() ?? "").ToList()
                        : Array.Empty<string>()));
            }
        }

        var failures = new List<IegFailure>();
        if (root.TryGetProperty("failures", out var f) && f.ValueKind == JsonValueKind.Array)
        {
            foreach (var x in f.EnumerateArray())
            {
                failures.Add(new IegFailure(
                    Source: Norm(x.TryGetProperty("source", out var fs) ? fs.GetString() : ""),
                    Kind: x.TryGetProperty("kind", out var fk) ? fk.GetString() ?? "" : "",
                    Detail: x.TryGetProperty("detail", out var fd) ? fd.GetString() ?? "" : ""));
            }
        }

        IegDiagnostics diag;
        if (root.TryGetProperty("diagnostics", out var dg) && dg.ValueKind == JsonValueKind.Object)
        {
            diag = new IegDiagnostics(
                ProjectCount: GetInt(dg, "projectCount"),
                DocumentCount: GetInt(dg, "documentCount"),
                DiGraphNodes: GetInt(dg, "diGraphNodes"),
                DiGraphEdges: GetInt(dg, "diGraphEdges"),
                TestFileCount: GetInt(dg, "testFileCount"),
                TestMethodCount: GetInt(dg, "testMethodCount"),
                AssertedTestMethodCount: GetInt(dg, "assertedTestMethodCount"));
        }
        else
        {
            diag = new IegDiagnostics(0, 0, 0, 0, 0, 0, 0);
        }

        string sha = root.TryGetProperty("sha", out var sh) ? sh.GetString() ?? "" : "";
        DateTimeOffset generatedAt = root.TryGetProperty("generatedAt", out var ga) && ga.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(ga.GetString(), out var parsed)
            ? parsed
            : _clock.UtcNow;

        return new IegReport(status, summary, files, failures, diag, sha, generatedAt);
    }

    private static int GetInt(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
}
