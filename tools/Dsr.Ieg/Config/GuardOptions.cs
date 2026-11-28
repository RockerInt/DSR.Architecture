namespace Dsr.Ieg.Config;

public sealed class GuardOptions
{
    public string SolutionPath { get; init; } = "";
    public string ChangeSetPath { get; init; } = "";
    public bool StrictMode { get; init; } = false;
    public int MaxGraphDepth { get; init; } = 6;
    public int DotnetTestTimeoutSec { get; init; } = 1800;
    public string? TestFilterTemplate { get; init; } = null;
    public bool FailOnAmbiguous { get; init; } = false;
    public string ReportPath { get; init; } = "ieg-report.json";
    public bool SkipTestRun { get; init; } = false;
}
