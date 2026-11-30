using System.Text.Json;

namespace Dsr.Qgs.Core;

public interface IIegReportReader
{
    // The report with IegReportExclusions applied.
    Task<IegReport> ReadAsync(string path, CancellationToken ct);

    // Same report, plus how many entries the exclusions dropped (for CLI output).
    Task<IegReadResult> ReadWithExclusionsAsync(string path, CancellationToken ct);
}

public sealed record IegReadResult(IegReport Report, int ExcludedFiles, int ExcludedFailures);

// Files QGS leaves out of its analysis, matched on the exact (ordinal) file name.
// GlobalSuppressions.cs holds only assembly-level [SuppressMessage] attributes: no
// behavior to test, so IEG always rates it NONE. Applied here, the single read point,
// so gate, pr, baseline, dashboard and debt all see the same file set. IEG's own report
// and verdict are unchanged (FS-QGS-FORMULA).
public static class IegReportExclusions
{
    public static readonly IReadOnlyList<string> ExcludedFileNames = new[] { "GlobalSuppressions.cs" };

    public static bool IsExcluded(string source)
    {
        int slash = source.LastIndexOfAny(new[] { '/', '\\' });
        var fileName = slash >= 0 ? source[(slash + 1)..] : source;
        return ExcludedFileNames.Contains(fileName, StringComparer.Ordinal);
    }

    public static string Describe(IegReadResult result) =>
        $"excluded: {result.ExcludedFiles} file entries, {result.ExcludedFailures} failures ({string.Join(", ", ExcludedFileNames)})";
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
        => (await ReadWithExclusionsAsync(path, ct).ConfigureAwait(false)).Report;

    public async Task<IegReadResult> ReadWithExclusionsAsync(string path, CancellationToken ct)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"IEG report not found: {path}");

        await using var stream = File.OpenRead(path);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

        var root = doc.RootElement;

        string status = root.TryGetProperty("status", out var s) ? s.GetString() ?? "" : "";
        string summary = root.TryGetProperty("summary", out var su) ? su.GetString() ?? "" : "";

        var files = new List<IegFile>();
        int excludedFiles = 0;
        if (root.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in details.EnumerateArray())
            {
                var source = Norm(d.TryGetProperty("source", out var src) ? src.GetString() : "");
                if (IegReportExclusions.IsExcluded(source))
                {
                    excludedFiles++;
                    continue;
                }
                files.Add(new IegFile(
                    Source: source,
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
        int excludedFailures = 0;
        if (root.TryGetProperty("failures", out var f) && f.ValueKind == JsonValueKind.Array)
        {
            foreach (var x in f.EnumerateArray())
            {
                var source = Norm(x.TryGetProperty("source", out var fs) ? fs.GetString() : "");
                if (IegReportExclusions.IsExcluded(source))
                {
                    excludedFailures++;
                    continue;
                }
                failures.Add(new IegFailure(
                    Source: source,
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

        return new IegReadResult(
            new IegReport(status, summary, files, failures, diag, sha, generatedAt),
            excludedFiles,
            excludedFailures);
    }

    private static int GetInt(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
}
