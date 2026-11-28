using Microsoft.Build.Locator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;

namespace Dsr.Ieg.Analysis;

public sealed class IegWorkspaceException : Exception
{
    public IegWorkspaceException(string message) : base(message) { }
}

public static class WorkspaceLoader
{
    private static readonly string[] BenignCodes = { "NU1701", "NU1603", "MSB3277" };
    private static bool _registered;

    public static async Task<Solution> LoadAsync(string path, CancellationToken ct)
    {
        if (!_registered)
        {
            if (!MSBuildLocator.IsRegistered)
            {
                MSBuildLocator.RegisterDefaults();
            }
            _registered = true;
        }

        var ws = MSBuildWorkspace.Create();
        var hardErrors = new List<string>();
        ws.WorkspaceFailed += (_, e) =>
        {
            if (e.Diagnostic.Kind == WorkspaceDiagnosticKind.Failure)
            {
                var msg = e.Diagnostic.Message ?? "";
                if (!BenignCodes.Any(c => msg.Contains(c, StringComparison.Ordinal)))
                {
                    hardErrors.Add(msg);
                }
            }
        };

        var sol = await ws.OpenSolutionAsync(path, cancellationToken: ct).ConfigureAwait(false);
        // Don't throw on hard errors — they can be partial project failures that still
        // leave most of the solution usable. Surface count via console.
        if (hardErrors.Count > 0)
        {
            Console.Error.WriteLine($"[ieg] workspace loaded with {hardErrors.Count} non-benign diagnostic(s):");
            foreach (var m in hardErrors.Take(5))
                Console.Error.WriteLine($"  - {m}");
            if (hardErrors.Count > 5)
                Console.Error.WriteLine($"  ... +{hardErrors.Count - 5} more");
        }
        return sol;
    }
}
