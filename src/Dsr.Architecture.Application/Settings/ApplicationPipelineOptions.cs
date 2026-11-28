namespace Dsr.Architecture.Application.Settings;

/// <summary>
/// Feature toggles — one per behavior. Disable only for deliberate isolation
/// in tests or host-specific hosts.
/// </summary>
public sealed class ApplicationPipelineOptions
{
    public const string SectionName = "Application:Pipeline";

    public bool UseValidation          { get; init; } = true;
    public bool UseAuthorization       { get; init; } = true;
    public bool UseLogging             { get; init; } = true;
    public bool UseMetrics             { get; init; } = true;
    public bool UseExceptionHandling   { get; init; } = true;
    public bool UseIdempotency         { get; init; } = true;
    public bool UseTransaction         { get; init; } = true;
    public bool UseDomainEventDispatch { get; init; } = true;
}
