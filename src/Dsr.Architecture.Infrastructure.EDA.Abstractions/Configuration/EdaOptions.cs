namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;

/// <summary>
/// Per-bus configuration. Bound from the <c>Dsr:Eda:&lt;BusName&gt;</c>
/// configuration section. Default values match SSOT §6.3.
/// </summary>
public sealed class EdaOptions
{
    /// <summary>Logical bus name; matches the key passed to <c>AddEda</c>.</summary>
    public string BusName { get; set; } = "default";

    /// <summary>Default content type used by the publisher path. Default: "application/json".</summary>
    public string DefaultContentType { get; set; } = "application/json";

    /// <summary>Whether the publisher path runs FluentValidation against the event. Default: true.</summary>
    public bool ValidateOnPublish { get; set; } = true;

    /// <summary>Hard ceiling on the EnqueueAsync call. Default: 30 seconds.</summary>
    public TimeSpan PublishTimeout { get; set; } = TimeSpan.FromSeconds(30);
}
