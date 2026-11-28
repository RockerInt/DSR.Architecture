using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.EDA.Configuration;

/// <summary>
/// Fail-fast validator for <see cref="EdaOptions"/>. Detected on first
/// resolution of <c>IOptions&lt;EdaOptions&gt;</c>; the resulting
/// <see cref="OptionsValidationException"/> propagates to the host's
/// startup, preventing a process from going live with bad config.
/// </summary>
internal sealed class EdaOptionsValidator : IValidateOptions<EdaOptions>
{
    public ValidateOptionsResult Validate(string? name, EdaOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.BusName))
        {
            failures.Add("EdaOptions.BusName is required.");
        }

        if (string.IsNullOrWhiteSpace(options.DefaultContentType))
        {
            failures.Add("EdaOptions.DefaultContentType is required (e.g. \"application/json\").");
        }

        if (options.PublishTimeout <= TimeSpan.Zero)
        {
            failures.Add("EdaOptions.PublishTimeout must be > 0.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
