using System.Text.Json;
using Microsoft.Build.Locator;

namespace Dsr.Architecture.ExecutionGuard;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        // MSBuild SDK resolution — required for MSBuildWorkspace.OpenSolutionAsync.
        if (!MSBuildLocator.IsRegistered)
            MSBuildLocator.RegisterDefaults();

        var argSet = new HashSet<string>(args, StringComparer.Ordinal);

        if (argSet.Contains("--self-validate"))
            return await SelfValidation.RunAsync().ConfigureAwait(false) ? 0 : 1;

        var repoRoot = GetArg(args, "--repo") ?? Directory.GetCurrentDirectory();
        var solution = GetArg(args, "--solution") ?? throw new ArgumentException("--solution <path>.sln required");
        var baseRef = GetArg(args, "--base") ?? "origin/main";
        var allowDirty = argSet.Contains("--allow-dirty");
        var skipTests = argSet.Contains("--no-test");

        var pipeline = new ExecutionGuardPipeline(repoRoot, solution);
        var verdict = await pipeline.RunAsync(baseRef, allowDirty, runTests: !skipTests).ConfigureAwait(false);

        var opts = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        };
        Console.WriteLine(JsonSerializer.Serialize(verdict, opts));
        return verdict.Result == "PASS" ? 0 : 1;
    }

    private static string? GetArg(string[] args, string key)
    {
        var i = Array.IndexOf(args, key);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
