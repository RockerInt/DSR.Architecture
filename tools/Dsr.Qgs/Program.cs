using Dsr.Qgs.Cli;
using Dsr.Qgs.Core;
using Dsr.Qgs.Debt;
using Dsr.Qgs.Diff;
using Dsr.Qgs.Gate;
using Dsr.Qgs.Recommendations;
using Dsr.Qgs.Trend;

namespace Dsr.Qgs;

internal static class Program
{
    private const string DefaultReport = "docs/Claude/IEGv2-report.json";
    private const string DefaultQgsDir = ".qgs";

    // Exit codes. 2 means "evaluated and failed" (gate FAIL, anti-drift refusal);
    // 3 means "could not evaluate" (bad args, missing/unreadable input, crash).
    internal const int ExitFail = 2;
    internal const int ExitConfigError = 3;

    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintHelp();
            return 0;
        }

        try
        {
            var verb = args[0];
            var subArgs = args.Skip(1).ToArray();

            return verb switch
            {
                "baseline" => await HandleBaseline(subArgs),
                "pr" => await HandlePr(subArgs),
                "gate" => await HandleGate(subArgs),
                "dashboard" => await HandleDashboard(subArgs),
                "debt" => await HandleDebt(subArgs),
                "suppress" => await HandleSuppress(subArgs),
                _ => Fail($"Unknown verb '{verb}'. Try --help.")
            };
        }
        catch (FileNotFoundException ex)
        {
            await Console.Error.WriteLineAsync($"qgs: {ex.Message}");
            return ExitConfigError;
        }
        catch (ArgumentException ex)
        {
            await Console.Error.WriteLineAsync($"qgs: {ex.Message}");
            return ExitConfigError;
        }
        catch (Exception ex)
        {
            await Console.Error.WriteLineAsync($"qgs: unhandled error: {ex.Message}");
            return ExitConfigError;
        }
    }

    // ---------------- baseline ----------------

    private static async Task<int> HandleBaseline(string[] args)
    {
        if (args.Length == 0) return Fail("baseline requires a noun: create | update | diff | show");
        var noun = args[0];
        var ctx = await Context.LoadAsync(args.Skip(1).ToArray());

        switch (noun)
        {
            case "create":
                return await CreateOrUpdateBaseline(ctx, isCreate: true, force: ctx.Args.HasFlag("force"));
            case "update":
                return await CreateOrUpdateBaseline(ctx, isCreate: false, force: ctx.Args.HasFlag("force"));
            case "diff":
                return await BaselineDiff(ctx);
            case "show":
                return await BaselineShow(ctx);
            default:
                return Fail($"baseline: unknown noun '{noun}'");
        }
    }

    private static async Task<int> CreateOrUpdateBaseline(Context ctx, bool isCreate, bool force)
    {
        var existing = await ctx.BaselineStore.LoadAsync(ctx.QgsDir, ctx.Ct);
        var existingMeta = await BaselineMetaIo.LoadAsync(ctx.QgsDir, ctx.Ct);

        if (isCreate && existing != null && !force)
            throw new ArgumentException($"baseline already exists at {ctx.BaselineStore.PathFor(ctx.QgsDir)}; use --force or 'baseline update'");

        var read = await ctx.Reader.ReadWithExclusionsAsync(ctx.ReportPath, ctx.Ct);
        var report = read.Report;
        Console.WriteLine($"qgs baseline: {IegReportExclusions.Describe(read)}");
        var (genuine, suppressed) = SplitFailures(report.Failures, ctx.Suppressions);
        var counts = IegCountsExtensions.Tally(report.Files, report.Failures.Count);
        var sha = await ctx.Git.CurrentShaAsync(ctx.RepoRoot, ctx.Ct);

        // v1.1 anti-drift: 'baseline update' is gated by BaselineDriftRule.
        // 'baseline create' bypasses (used to bootstrap a brand-new install).
        // --force overrides the guard with an explicit operator decision.
        ScoredSetMembership? membership = null;
        if (!isCreate && existing is not null && !force)
        {
            var detector = new RegressionDetector();
            var regressions = detector.Detect(existing, report, ctx.Suppressions);

            // The prior side of the comparison is the per-file map of the prior baseline, never the
            // sidecar score. The global scores are printed for continuity only.
            var proposedScore = BaselineScore.SelfScore(report.Files);
            membership = ScoredSetMembership.Compute(existing, report, ctx.Suppressions);
            PrintMembershipReport(existingMeta, proposedScore, membership);

            var decision = BaselineDriftRule.Evaluate(
                existingMeta,
                regressions.NewNone.Count,
                regressions.Downgrades.Count,
                regressions.NewGenuineFailures.Count,
                proposedScore,
                membership);

            if (!decision.Allow)
            {
                await Console.Error.WriteLineAsync("qgs baseline update REFUSED (anti-drift):");
                foreach (var r in decision.Reasons) await Console.Error.WriteLineAsync($"  {r}");
                await Console.Error.WriteLineAsync("  → use 'baseline create --force' if this is intentional.");
                return ExitFail;
            }

            Console.WriteLine("qgs baseline update: anti-drift checks passed");
            foreach (var r in decision.Reasons) Console.WriteLine($"  {r}");
        }

        var baseline = new Baseline(
            SchemaVersion: BaselineStore.CurrentSchemaVersion,
            Sha: string.IsNullOrEmpty(sha) ? "0000000" : sha,
            CapturedAt: ctx.Clock.UtcNow,
            TierByFile: report.Files.ToDictionary(f => f.Source, f => f.Tier, StringComparer.Ordinal),
            ConfidenceByFile: report.Files.ToDictionary(f => f.Source, f => f.Confidence, StringComparer.Ordinal),
            SuppressedFailures: suppressed,
            GenuineFailures: genuine,
            Counts: counts);

        await ctx.BaselineStore.SaveAsync(ctx.QgsDir, baseline, ctx.Ct);

        var meta = new BaselineMeta(
            SchemaVersion: BaselineMetaIo.CurrentSchemaVersion,
            CommitSha: baseline.Sha,
            LastUpdated: baseline.CapturedAt,
            LastScore: BaselineScore.SelfScore(report.Files),
            LastHigh: counts.High,
            LastMedium: counts.Medium,
            LastLow: counts.Low,
            LastNone: counts.None,
            LastGenuineFailures: genuine.Count,
            LikeForLikeScore: membership is { IntersectionCount: > 0 } sm
                ? BaselineScore.DisplayScore(sm.ProposedIntersectionTenths, sm.IntersectionCount)
                : null,
            EnteringCount: membership?.EnteringCount,
            LeavingCount: membership?.LeavingCount);
        await BaselineMetaIo.SaveAsync(ctx.QgsDir, meta, ctx.Ct);

        Console.WriteLine($"qgs: baseline written → {ctx.BaselineStore.PathFor(ctx.QgsDir)}");
        Console.WriteLine($"  HIGH={counts.High} MEDIUM={counts.Medium} LOW={counts.Low} NONE={counts.None} failures(genuine={genuine.Count}, suppressed={suppressed.Count})");
        Console.WriteLine($"  meta: lastScore={meta.LastScore.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)} commitSha={meta.CommitSha[..Math.Min(8, meta.CommitSha.Length)]}");
        return 0;
    }

    private static void PrintMembershipReport(BaselineMeta? priorMeta, double proposedScore, ScoredSetMembership m)
    {
        var priorGlobal = priorMeta is null ? "n/a" : priorMeta.LastScore.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        Console.WriteLine($"qgs baseline update: global score prior {priorGlobal} -> proposed {proposedScore.ToString("F2", inv)}");
        if (m.IntersectionCount > 0)
            Console.WriteLine($"qgs baseline update: like-for-like score prior {BaselineScore.DisplayScore(m.PriorIntersectionTenths, m.IntersectionCount).ToString("F2", inv)} -> proposed {BaselineScore.DisplayScore(m.ProposedIntersectionTenths, m.IntersectionCount).ToString("F2", inv)} over {m.IntersectionCount} common file(s)");
        else
            Console.WriteLine("qgs baseline update: like-for-like score n/a (no common files)");
        Console.WriteLine($"qgs baseline update: scored set prior {m.PriorScoredCount}, proposed {m.ProposedScoredCount}, intersection {m.IntersectionCount}, entering {m.EnteringCount} (NONE {m.EnteringNoneCount}), leaving {m.LeavingCount}, net growth {m.NetGrowth}");
        foreach (var l in m.Leaving)
            Console.WriteLine($"  leaving: {ReportRenderer.Rel(l.Source)} ({LeavingCauseText(l.Cause)})");
    }

    private static string LeavingCauseText(LeavingCause cause) => cause switch
    {
        LeavingCause.Deleted => "deleted",
        LeavingCause.Suppressed => "suppressed",
        _ => "became a failure"
    };

    private static async Task<int> BaselineDiff(Context ctx)
    {
        var baseline = await ctx.BaselineStore.LoadAsync(ctx.QgsDir, ctx.Ct);
        if (baseline is null) return Fail("baseline not found; run 'qgs baseline create' first.");
        var read = await ctx.Reader.ReadWithExclusionsAsync(ctx.ReportPath, ctx.Ct);
        var report = read.Report;

        var detector = new RegressionDetector();
        var regressions = detector.Detect(baseline, report, ctx.Suppressions);

        if (ctx.Args.HasFlag("json"))
        {
            Console.WriteLine(ReportRenderer.ToJson(new
            {
                newNone = regressions.NewNone,
                downgrades = regressions.Downgrades.Select(d => new { source = d.Source, from = d.From, to = d.To }),
                newGenuineFailures = regressions.NewGenuineFailures.Select(f => new { source = f.Source, kind = f.Kind, detail = f.Detail }),
                newEnvironmentalFailures = regressions.NewEnvironmentalFailures.Select(f => new { source = f.Source, kind = f.Kind, detail = f.Detail })
            }));
        }
        else
        {
            Console.WriteLine($"qgs baseline diff (baseline sha={baseline.Sha}, captured={baseline.CapturedAt.ToString("u", System.Globalization.CultureInfo.InvariantCulture)})");
            Console.WriteLine($"  {IegReportExclusions.Describe(read)}");
            Console.WriteLine($"  new NONE:                  {regressions.NewNone.Count}");
            Console.WriteLine($"  tier downgrades:           {regressions.Downgrades.Count}");
            Console.WriteLine($"  new genuine failures:      {regressions.NewGenuineFailures.Count}");
            Console.WriteLine($"  new environmental (suppr): {regressions.NewEnvironmentalFailures.Count}");
            foreach (var f in regressions.NewNone.Take(10)) Console.WriteLine($"    NEW NONE: {ReportRenderer.Rel(f)}");
            foreach (var d in regressions.Downgrades.Take(10)) Console.WriteLine($"    DOWNGRADE: {ReportRenderer.Rel(d.Source)} {d.From}→{d.To}");
        }
        return 0;
    }

    private static async Task<int> BaselineShow(Context ctx)
    {
        var b = await ctx.BaselineStore.LoadAsync(ctx.QgsDir, ctx.Ct);
        if (b is null) return Fail("baseline not found.");
        Console.WriteLine($"baseline schemaVersion={b.SchemaVersion} sha={b.Sha} capturedAt={b.CapturedAt.ToString("u", System.Globalization.CultureInfo.InvariantCulture)}");
        Console.WriteLine($"  HIGH={b.Counts.High} MEDIUM={b.Counts.Medium} LOW={b.Counts.Low} NONE={b.Counts.None}");
        Console.WriteLine($"  genuine failures={b.GenuineFailures.Count}, suppressed={b.SuppressedFailures.Count}");
        Console.WriteLine($"  files tracked={b.TierByFile.Count}");

        var meta = await BaselineMetaIo.LoadAsync(ctx.QgsDir, ctx.Ct);
        if (meta is not null)
        {
            Console.WriteLine($"  meta: lastScore={meta.LastScore.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)} commitSha={meta.CommitSha[..Math.Min(8, meta.CommitSha.Length)]} lastUpdated={meta.LastUpdated.ToString("u", System.Globalization.CultureInfo.InvariantCulture)}");
        }
        else
        {
            Console.WriteLine("  meta: <not present — pre-v1.1 baseline>");
        }
        return 0;
    }

    // ---------------- pr ----------------

    private static async Task<int> HandlePr(string[] args)
    {
        // Two forms supported (pragmatic):
        //   qgs pr score --base <ref> [--head <ref>]
        //   qgs pr --diff <ref>          (shorthand: --diff origin/main or HEAD~1)
        var ctx = await Context.LoadAsync(args);
        var noun = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : "score";

        string baseRef =
            ctx.Args.Get("base")
            ?? ctx.Args.Get("diff")
            ?? "HEAD~1";
        string? headRef = ctx.Args.Get("head"); // null → working tree (handled by 3-dot fallback)

        var report = await ctx.Reader.ReadAsync(ctx.ReportPath, ctx.Ct);
        var baseline = await ctx.BaselineStore.LoadAsync(ctx.QgsDir, ctx.Ct);

        var changed = await ctx.Git.ChangedCSharpFilesAsync(baseRef, headRef, ctx.RepoRoot, ctx.Ct);
        var detector = new RegressionDetector();
        var regressions = baseline is null
            ? new RegressionReport(Array.Empty<string>(), Array.Empty<TierDowngrade>(),
                                   Array.Empty<IegFailure>(), Array.Empty<IegFailure>())
            : detector.Detect(baseline, report, ctx.Suppressions);

        // v1.1: gather impact signals (churn) + diff-size for the engine.
        var diffSizes = await new GitDiffSizeProvider().LinesChangedAsync(baseRef, headRef, ctx.RepoRoot, ctx.Ct);
        var churn = await new ChurnScorer().ComputeAsync(ctx.RepoRoot, days: 90, ctx.Ct);
        var impact = new ImpactSignals(
            Centrality: new Dictionary<string, double>(StringComparer.Ordinal), // M1 not yet shipped → fallback 0.5
            Churn: churn);

        var engine = new PrScoringEngine();
        var pr = engine.Score(changed, report, baseline, regressions, diffSizes, impact);

        // v1.1: build per-file recommendations for changed NONE/LOW/UNKNOWN files.
        var recommender = new RecommendationEngine();
        var recommendations = recommender.RecommendForFiles(
            pr.Files
                .Where(f => f.Tier is TierConstants.None or TierConstants.Low
                           or TierConstants.Unknown or TierConstants.UnknownNew)
                .Select(f => new RecommendationContext(f.Source, f.Tier, RuleId: null)));

        var headSha = await ctx.Git.CurrentShaAsync(ctx.RepoRoot, ctx.Ct);
        var outputDir = Path.Combine(ctx.QgsDir, "reports");
        Directory.CreateDirectory(outputDir);

        var jsonPath = ctx.Args.Get("output") ?? Path.Combine(outputDir, "pr.json");
        var mdPath = Path.ChangeExtension(jsonPath, ".md");
        await File.WriteAllTextAsync(jsonPath, ReportRenderer.PrJson(pr, baseRef, headSha, ctx.Clock.UtcNow, recommendations), ctx.Ct);
        await File.WriteAllTextAsync(mdPath, ReportRenderer.PrMarkdown(pr, baseRef, headSha, GateMode.NonStrict, recommendations), ctx.Ct);

        if (ctx.Args.HasFlag("json"))
        {
            Console.WriteLine(ReportRenderer.PrJson(pr, baseRef, headSha, ctx.Clock.UtcNow, recommendations));
        }
        else
        {
            Console.WriteLine($"qgs pr score (base={baseRef}, head={headRef ?? "<workdir>"})");
            Console.WriteLine($"  changed .cs files: {changed.Count}");
            Console.WriteLine($"  score: {pr.ScoreOutOf100} / 100  (impact-weighted)");
            Console.WriteLine($"  risk:  {pr.Risk.ToString().ToUpperInvariant()}");
            Console.WriteLine($"  hist:  HIGH={pr.TierHistogram["HIGH"]} MEDIUM={pr.TierHistogram["MEDIUM"]} LOW={pr.TierHistogram["LOW"]} NONE={pr.TierHistogram["NONE"]} UNKNOWN={pr.TierHistogram.GetValueOrDefault("UNKNOWN")} UNKNOWN_NEW={pr.TierHistogram.GetValueOrDefault("UNKNOWN_NEW")}");
            Console.WriteLine($"  regressions: newNone={pr.Regressions.NewNone.Count}, downgrades={pr.Regressions.Downgrades.Count}, genuine={pr.Regressions.NewGenuineFailures.Count}, env={pr.Regressions.NewEnvironmentalFailures.Count}");
            foreach (var w in pr.Warnings) Console.WriteLine($"  ⚠  {w}");
            if (recommendations.Count > 0)
                Console.WriteLine($"  recommendations: {recommendations.Count} (see {mdPath})");
            Console.WriteLine($"  → wrote {jsonPath}");
            Console.WriteLine($"  → wrote {mdPath}");
        }

        // PR command never blocks — it scores. Use 'gate' to fail.
        return 0;
    }

    // ---------------- gate ----------------

    private static async Task<int> HandleGate(string[] args)
    {
        var ctx = await Context.LoadAsync(args);
        var modeArg = ctx.Args.Get("mode") ?? "non-strict";
        var mode = modeArg.Equals("strict", StringComparison.OrdinalIgnoreCase) ? GateMode.Strict : GateMode.NonStrict;

        var read = await ctx.Reader.ReadWithExclusionsAsync(ctx.ReportPath, ctx.Ct);
        var report = read.Report;
        var baseline = await ctx.BaselineStore.LoadAsync(ctx.QgsDir, ctx.Ct);

        if (baseline is null)
        {
            // Fail-closed if baseline missing per spec.
            await Console.Error.WriteLineAsync("qgs gate: baseline missing — fail-closed. Run 'qgs baseline create'.");
            return ExitConfigError;
        }

        var detector = new RegressionDetector();
        var regressions = detector.Detect(baseline, report, ctx.Suppressions);

        var evaluator = new GateEvaluator();
        var decision = evaluator.Evaluate(regressions, mode, report);

        // --no-persist: read-only run (no trend append, no reports/gate.json); use --json for output.
        if (!ctx.Args.HasFlag("no-persist"))
        {
            // Persist trend on every gate run (advisory; main pipeline can git-add it).
            var sha = await ctx.Git.CurrentShaAsync(ctx.RepoRoot, ctx.Ct);
            var counts = IegCountsExtensions.Tally(report.Files, report.Failures.Count);
            var trendWriter = new TrendWriter();
            await trendWriter.AppendAsync(ctx.QgsDir, new TrendRecord(
                sha, ctx.Clock.UtcNow, counts, decision.Outcome, decision.Mode), ctx.Ct);

            // Persist gate JSON for CI consumption.
            var outputDir = Path.Combine(ctx.QgsDir, "reports");
            Directory.CreateDirectory(outputDir);
            await File.WriteAllTextAsync(Path.Combine(outputDir, "gate.json"),
                ReportRenderer.GateJson(decision, report), ctx.Ct);
        }

        if (ctx.Args.HasFlag("json"))
        {
            // stdout stays pure JSON; the exclusion count goes to stderr.
            await Console.Error.WriteLineAsync($"qgs gate: {IegReportExclusions.Describe(read)}");
            Console.WriteLine(ReportRenderer.GateJson(decision, report));
        }
        else
        {
            Console.WriteLine($"qgs gate ({mode}) → {decision.Outcome.ToString().ToUpperInvariant()}");
            Console.WriteLine($"  {IegReportExclusions.Describe(read)}");
            foreach (var reason in decision.Reasons) Console.WriteLine($"  {reason}");
        }

        return ExitCodeMapper.Map(decision.Outcome);
    }

    // ---------------- dashboard ----------------

    private static async Task<int> HandleDashboard(string[] args)
    {
        var ctx = await Context.LoadAsync(args);
        var report = await ctx.Reader.ReadAsync(ctx.ReportPath, ctx.Ct);
        var trendWriter = new TrendWriter();
        var trend = await trendWriter.ReadAllAsync(ctx.QgsDir, ctx.Ct);
        var outputDir = ctx.Args.Get("output-dir") ?? Path.Combine(ctx.QgsDir, "reports");
        var builder = new DashboardBuilder(ctx.Clock);
        await builder.BuildAsync(outputDir, report, trend, ctx.Ct);
        Console.WriteLine($"qgs dashboard → {Path.Combine(outputDir, "dashboard.json")}");
        Console.WriteLine($"qgs dashboard → {Path.Combine(outputDir, "dashboard.md")}");
        return 0;
    }

    // ---------------- debt ----------------

    private static async Task<int> HandleDebt(string[] args)
    {
        if (args.Length == 0 || args[0] is "--help") return Fail("debt requires a noun: top | rank");
        var noun = args[0];
        if (noun is not ("top" or "rank")) return Fail($"debt: unknown noun '{noun}'");

        var ctx = await Context.LoadAsync(args.Skip(1).ToArray());
        int top = int.TryParse(ctx.Args.Get("n") ?? ctx.Args.Get("top"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 25;

        var report = await ctx.Reader.ReadAsync(ctx.ReportPath, ctx.Ct);
        var churnScorer = new ChurnScorer();
        var churn = await churnScorer.ComputeAsync(ctx.RepoRoot, days: 90, ctx.Ct);

        var signals = new DebtSignals(
            Centrality: new Dictionary<string, double>(StringComparer.Ordinal),
            Criticality: new Dictionary<string, double>(StringComparer.Ordinal),
            Churn: churn);

        var prioritizer = new DebtPrioritizer();
        var ranked = prioritizer.Rank(report, signals, top);

        if (ctx.Args.HasFlag("json"))
        {
            Console.WriteLine(ReportRenderer.ToJson(new
            {
                generatedAt = ctx.Clock.UtcNow.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
                count = ranked.Count,
                items = ranked.Select(d => new
                {
                    source = d.Source,
                    tier = d.Tier,
                    score = d.Score,
                    suggestedAction = d.SuggestedAction,
                    breakdown = new
                    {
                        tierWeight = d.Breakdown.TierWeight,
                        criticality = d.Breakdown.Criticality,
                        centrality = d.Breakdown.Centrality,
                        churn = d.Breakdown.Churn
                    }
                })
            }));
        }
        else
        {
            Console.WriteLine($"qgs debt {noun} (n={top})");
            int rank = 1;
            foreach (var d in ranked)
            {
                Console.WriteLine($"  {rank,2}. [{d.Tier,6}] score={d.Score.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)}  {ReportRenderer.Rel(d.Source)}");
                Console.WriteLine($"        action: {d.SuggestedAction}");
                rank++;
            }
        }

        var outDir = ctx.Args.Get("output-dir") ?? Path.Combine(ctx.QgsDir, "reports");
        Directory.CreateDirectory(outDir);
        await File.WriteAllTextAsync(Path.Combine(outDir, "debt.json"),
            ReportRenderer.ToJson(ranked.Select(d => new
            {
                source = d.Source,
                tier = d.Tier,
                score = d.Score,
                suggestedAction = d.SuggestedAction
            })), ctx.Ct);

        return 0;
    }

    // ---------------- suppress ----------------

    private static async Task<int> HandleSuppress(string[] args)
    {
        if (args.Length == 0) return Fail("suppress requires a noun: add | remove | list");
        var noun = args[0];
        var ctx = await Context.LoadAsync(args.Skip(1).ToArray(), loadSuppressions: false);

        var existing = await SuppressionIo.LoadAsync(ctx.QgsDir, ctx.Ct);

        switch (noun)
        {
            case "list":
                Console.WriteLine($"qgs suppress list ({existing.Count} rules)");
                foreach (var r in existing)
                {
                    var status = r.ExpiresAt > ctx.Clock.UtcNow ? "active" : "expired";
                    Console.WriteLine($"  [{status}] {r.Id} {r.Kind} {r.SourcePattern} expires={r.ExpiresAt:yyyy-MM-dd}  reason={r.Reason}");
                }
                return 0;

            case "audit":
                {
                    // v1.1: explain which rule matched which failures, surface unused rules and
                    // ones expiring within 30 days. Uses the live IEG report.
                    var report = await ctx.Reader.ReadAsync(ctx.ReportPath, ctx.Ct);
                    // Use the *real* registry so an Audit reflects the rules currently in force.
                    var live = await SuppressionIo.LoadAsync(ctx.QgsDir, ctx.Ct);
                    var registry = new SuppressionRegistry(live, ctx.Clock);
                    var horizon = TimeSpan.FromDays(30);
                    var audit = registry.Audit(report.Failures, horizon);

                    Console.WriteLine($"qgs suppress audit (rules={audit.Entries.Count}, horizon={horizon.Days}d)");
                    Console.WriteLine();
                    Console.WriteLine("Per-rule match counts:");
                    foreach (var e in audit.Entries.OrderByDescending(x => x.MatchCount))
                    {
                        var status = e.Rule.ExpiresAt > ctx.Clock.UtcNow ? "active" : "expired";
                        Console.WriteLine($"  [{status}] hits={e.MatchCount,4}  {e.Rule.Kind,-18} {e.Rule.SourcePattern}");
                        foreach (var s in e.Sample.Take(2))
                            Console.WriteLine($"      • {ReportRenderer.Rel(s.Source)} :: {Trim(s.Detail, 80)}");
                    }

                    Console.WriteLine();
                    Console.WriteLine($"Unused active rules: {audit.UnusedActive.Count}");
                    foreach (var r in audit.UnusedActive)
                        Console.WriteLine($"  • {r.Kind} {r.SourcePattern}  (expires {r.ExpiresAt:yyyy-MM-dd})");

                    Console.WriteLine($"Expiring within {horizon.Days} days: {audit.ExpiringSoon.Count}");
                    foreach (var r in audit.ExpiringSoon)
                        Console.WriteLine($"  • {r.Kind} {r.SourcePattern}  (expires {r.ExpiresAt:yyyy-MM-dd})");

                    Console.WriteLine($"Already expired: {audit.AlreadyExpired.Count}");
                    foreach (var r in audit.AlreadyExpired)
                        Console.WriteLine($"  • {r.Kind} {r.SourcePattern}  (expired {r.ExpiresAt:yyyy-MM-dd})");

                    return 0;
                }

            case "remove":
                {
                    var id = ctx.Args.Require("id");
                    var pruned = existing.Where(r => r.Id != id).ToList();
                    await SuppressionIo.SaveAsync(ctx.QgsDir, pruned, ctx.Ct);
                    Console.WriteLine($"qgs suppress remove → {existing.Count - pruned.Count} rule(s) removed");
                    return 0;
                }

            case "add":
                {
                    // Two argument styles supported:
                    //   --pattern <ruleId|kind>   (per task prompt)
                    //   --kind <NO_TEST_PROJECT|...>  (per design doc)
                    //   --path / --source <glob>
                    var kind = ctx.Args.Get("kind") ?? ctx.Args.Get("pattern")
                        ?? throw new ArgumentException("--kind (or --pattern) is required");
                    var sourcePattern = ctx.Args.Get("path") ?? ctx.Args.Get("source") ?? "**/*.cs";
                    var detailPattern = ctx.Args.Get("detail") ?? ".*";
                    var reason = ctx.Args.Get("reason") ?? "(unspecified)";
                    var expires = ctx.Args.Require("expires");
                    if (!DateTimeOffset.TryParse(expires, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var expiresAt))
                        throw new ArgumentException("--expires must be ISO 8601 / yyyy-MM-dd");

                    var rule = new Suppression(
                        Id: Guid.NewGuid().ToString(),
                        Kind: kind,
                        SourcePattern: sourcePattern,
                        DetailPattern: detailPattern,
                        Reason: reason,
                        CreatedAt: ctx.Clock.UtcNow,
                        ExpiresAt: expiresAt,
                        CreatedBy: Environment.UserName);

                    var combined = existing.Concat(new[] { rule }).ToList();
                    await SuppressionIo.SaveAsync(ctx.QgsDir, combined, ctx.Ct);
                    Console.WriteLine($"qgs suppress add → id={rule.Id} kind={rule.Kind} pattern={rule.SourcePattern}");
                    return 0;
                }
            default:
                return Fail($"suppress: unknown noun '{noun}'");
        }
    }

    // ---------------- helpers ----------------

    private static (List<IegFailure> Genuine, List<IegFailure> Suppressed) SplitFailures(
        IReadOnlyList<IegFailure> failures, ISuppressionRegistry suppressions)
    {
        var g = new List<IegFailure>();
        var s = new List<IegFailure>();
        foreach (var f in failures)
        {
            if (suppressions.Classify(f) == SuppressionVerdict.Environmental) s.Add(f);
            else g.Add(f);
        }
        return (g, s);
    }

    private static int Fail(string msg)
    {
        Console.Error.WriteLine($"qgs: {msg}");
        return ExitConfigError;
    }

    private static string Trim(string s, int max)
        => string.IsNullOrEmpty(s) ? "" : (s.Length <= max ? s : s[..max] + "…");

    private static void PrintHelp()
    {
        Console.WriteLine("Dsr.Qgs — Quality Governance System v1");
        Console.WriteLine();
        Console.WriteLine("Usage: dsr-qgs <command> [options]");
        Console.WriteLine();
        Console.WriteLine("Commands:");
        Console.WriteLine("  baseline create [--force]");
        Console.WriteLine("  baseline update");
        Console.WriteLine("  baseline diff [--json]");
        Console.WriteLine("  baseline show");
        Console.WriteLine("  pr [--base <ref> | --diff <ref>] [--head <ref>] [--output <path>] [--json]");
        Console.WriteLine("  gate --mode strict|non-strict [--json] [--no-persist]");
        Console.WriteLine("  dashboard [--output-dir <dir>]");
        Console.WriteLine("  debt top --n <N> [--json]");
        Console.WriteLine("  suppress add --pattern <kind> --path <glob> --expires <yyyy-MM-dd> [--reason <text>]");
        Console.WriteLine("  suppress list");
        Console.WriteLine("  suppress audit              (v1.1: per-rule hits, unused, expiring soon)");
        Console.WriteLine("  suppress remove --id <guid>");
        Console.WriteLine();
        Console.WriteLine("Global options:");
        Console.WriteLine($"  --report <path>      (default: {DefaultReport})");
        Console.WriteLine($"  --qgs-dir <dir>      (default: {DefaultQgsDir})");
        Console.WriteLine("  --repo-root <dir>    (default: .)");
        Console.WriteLine();
        Console.WriteLine("Exit codes: PASS=0, WARN=0, FAIL=2 (gate fail, anti-drift refusal), ConfigError=3 (bad args, missing/unreadable input, internal error)");
    }

    // ---------------- shared context ----------------

    private sealed class Context
    {
        public CliArgs Args { get; init; } = default!;
        public string ReportPath { get; init; } = default!;
        public string QgsDir { get; init; } = default!;
        public string RepoRoot { get; init; } = default!;
        public IClock Clock { get; init; } = default!;
        public IIegReportReader Reader { get; init; } = default!;
        public IBaselineStore BaselineStore { get; init; } = default!;
        public IGitDiffProvider Git { get; init; } = default!;
        public ISuppressionRegistry Suppressions { get; init; } = default!;
        public CancellationToken Ct { get; init; } = CancellationToken.None;

        public static async Task<Context> LoadAsync(string[] args, bool loadSuppressions = true)
        {
            var parsed = CliArgs.Parse(args);
            var repoRoot = parsed.Get("repo-root") ?? Directory.GetCurrentDirectory();
            repoRoot = Path.GetFullPath(repoRoot);
            var reportPath = parsed.Get("report") ?? Path.Combine(repoRoot, DefaultReport);
            reportPath = Path.GetFullPath(reportPath);
            var qgsDir = parsed.Get("qgs-dir") ?? Path.Combine(repoRoot, DefaultQgsDir);
            qgsDir = Path.GetFullPath(qgsDir);

            var clock = new SystemClock();
            ISuppressionRegistry suppressions;
            if (loadSuppressions)
            {
                var rules = await SuppressionIo.LoadAsync(qgsDir, CancellationToken.None);
                suppressions = new SuppressionRegistry(rules, clock);
            }
            else
            {
                suppressions = new SuppressionRegistry(Array.Empty<Suppression>(), clock);
            }

            return new Context
            {
                Args = parsed,
                ReportPath = reportPath,
                QgsDir = qgsDir,
                RepoRoot = repoRoot,
                Clock = clock,
                Reader = new IegReportReader(clock, repoRoot),
                BaselineStore = new BaselineStore(),
                Git = new GitDiffProvider(),
                Suppressions = suppressions
            };
        }
    }
}
