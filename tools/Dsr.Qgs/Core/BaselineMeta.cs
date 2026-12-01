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
    int LastGenuineFailures,
    double? LikeForLikeScore = null,
    int? EnteringCount = null,
    int? LeavingCount = null);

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
            LastGenuineFailures: root.GetProperty("lastGenuineFailures").GetInt32(),
            LikeForLikeScore: OptionalDouble(root, "likeForLikeScore"),
            EnteringCount: OptionalInt(root, "enteringCount"),
            LeavingCount: OptionalInt(root, "leavingCount"));
    }

    // Fields added after the first v1 sidecar are optional on read: absent or JSON null loads as null,
    // so the committed v1 file keeps loading (schemaVersion stays 1).
    private static double? OptionalDouble(JsonElement root, string name) =>
        root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number ? e.GetDouble() : null;

    private static int? OptionalInt(JsonElement root, string name) =>
        root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number ? e.GetInt32() : null;

    public static async Task SaveAsync(string qgsDir, BaselineMeta meta, CancellationToken ct)
    {
        Directory.CreateDirectory(qgsDir);
        var path = PathFor(qgsDir);
        var tmp = path + ".tmp";
        var payload = new
        {
            schemaVersion = meta.SchemaVersion,
            commitSha = meta.CommitSha,
            lastUpdated = meta.LastUpdated.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
            lastScore = Math.Round(meta.LastScore, 2),
            lastHigh = meta.LastHigh,
            lastMedium = meta.LastMedium,
            lastLow = meta.LastLow,
            lastNone = meta.LastNone,
            lastGenuineFailures = meta.LastGenuineFailures,
            likeForLikeScore = meta.LikeForLikeScore is { } l ? Math.Round(l, 2) : (double?)null,
            enteringCount = meta.EnteringCount,
            leavingCount = meta.LeavingCount
        };
        await using (var s = File.Create(tmp))
            await JsonSerializer.SerializeAsync(s, payload, JsonOptions, ct).ConfigureAwait(false);
        if (File.Exists(path)) File.Replace(tmp, path, destinationBackupFileName: null);
        else File.Move(tmp, path);
    }
}

// The single score used on both sides of the baseline ratchet: 'baseline create' and
// 'baseline update' store it in BaselineMeta.LastScore. Unweighted mean of per-file tier weights
// (HIGH 1.0, MEDIUM 0.6, LOW 0.3, anything else 0), times 100, rounded to 2 decimals.
// The weight definition is TenthsOf (10/6/3/0); SelfScore derives each weight as tenths/10.0, which
// yields the same doubles as the literals 1.0/0.6/0.3, so its output is unchanged. The like-for-like
// decision uses the integer tenths only. PR scoring ('qgs pr') keeps its impact-weighted
// PrScoringEngine; that score is never compared with LastScore (FS-QGS-FORMULA).
public static class BaselineScore
{
    public static int TenthsOf(string tier) => tier switch
    {
        TierConstants.High => 10,
        TierConstants.Medium => 6,
        TierConstants.Low => 3,
        _ => 0
    };

    public static double SelfScore(IReadOnlyList<IegFile> files)
    {
        if (files.Count == 0) return 100.0;
        double sum = 0;
        foreach (var f in files)
            sum += TenthsOf(f.Tier) / 10.0;
        return Math.Round((sum / files.Count) * 100.0, 2);
    }

    // Display only (never decides). sumTenths / (10 * count) * 100 = sumTenths * 10 / count.
    public static double DisplayScore(long sumTenths, long count) =>
        count == 0 ? 100.0 : Math.Round(sumTenths * 10.0 / count, 2);

    // Integer decision, no tolerance: proposedSum/proposedCount < priorSum/priorCount, by cross-multiplication.
    public static bool HasDropped(long priorSumTenths, long priorCount, long proposedSumTenths, long proposedCount) =>
        proposedSumTenths * priorCount < priorSumTenths * proposedCount;
}

// Pure decision: given the prior meta and the proposed new state, should we
// allow the baseline to be updated? Encapsulated so tests can pin the rule.
public static class BaselineDriftRule
{
    public sealed record Decision(bool Allow, IReadOnlyList<string> Reasons);

    // Order: comparability, downgrades, new NONE, new genuine failures, like-for-like.
    // 'membership' null means no scored-set information (no like-for-like or comparability check).
    // The global score is never compared with prior.LastScore: the set of scored files changes
    // between runs, so only the intersection is comparable. prior and proposedScore are display only.
    public static Decision Evaluate(
        BaselineMeta? prior,
        int newNoneCount,
        int downgradeCount,
        int newGenuineFailureCount,
        double proposedScore,
        ScoredSetMembership? membership = null)
    {
        var reasons = new List<string>();
        bool allow = true;

        if (membership is { IsBootstrap: false, IntersectionCount: 0 })
        {
            allow = false;
            reasons.Add($"refusing update: no comparable files (prior scored {membership.PriorScoredCount}, proposed scored {membership.ProposedScoredCount}, entering {membership.EnteringCount}, leaving {membership.LeavingCount})");
        }
        if (downgradeCount > 0)
        {
            allow = false;
            reasons.Add($"refusing update: {downgradeCount} tier downgrade(s) vs baseline");
        }
        if (newNoneCount > 0)
        {
            allow = false;
            reasons.Add($"refusing update: {newNoneCount} new NONE file(s) vs baseline");
        }
        if (newGenuineFailureCount > 0)
        {
            allow = false;
            reasons.Add($"refusing update: {newGenuineFailureCount} new genuine failure(s) vs baseline");
        }
        // Defence-in-depth invariant, not independent protection: rank and weight move in the same
        // direction and the downgrade refusal above already refuses every downgrade, so this cannot
        // refuse through the full rule. It guards against future changes to weights or rank order.
        if (membership is { IntersectionCount: > 0 } m
            && BaselineScore.HasDropped(m.PriorIntersectionTenths, m.IntersectionCount, m.ProposedIntersectionTenths, m.IntersectionCount))
        {
            allow = false;
            reasons.Add($"refusing update: like-for-like score dropped (proposed {BaselineScore.DisplayScore(m.ProposedIntersectionTenths, m.IntersectionCount).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)} < prior {BaselineScore.DisplayScore(m.PriorIntersectionTenths, m.IntersectionCount).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)} over {m.IntersectionCount} common file(s))");
        }

        if (allow && reasons.Count == 0)
        {
            if (membership is { IntersectionCount: > 0 } ok)
                reasons.Add($"allow update: no regressions vs prior baseline (like-for-like proposed {BaselineScore.DisplayScore(ok.ProposedIntersectionTenths, ok.IntersectionCount).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)} >= prior {BaselineScore.DisplayScore(ok.PriorIntersectionTenths, ok.IntersectionCount).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)} over {ok.IntersectionCount} common file(s))");
            else
                reasons.Add(prior is null || membership is { IsBootstrap: true }
                    ? "allow update: no regressions (no prior meta)"
                    : "allow update: no regressions vs prior baseline");
        }

        return new Decision(allow, reasons);
    }
}
