using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.EDA.Dispatch;

/// <summary>
/// Fail-fast validator for <see cref="OutboxDispatcherOptions"/>. Detected
/// on first resolution of <c>IOptions&lt;OutboxDispatcherOptions&gt;</c>;
/// the resulting <see cref="OptionsValidationException"/> propagates to the
/// host's startup, preventing the dispatcher from running with bad config.
/// </summary>
internal sealed class OutboxDispatcherOptionsValidator : IValidateOptions<OutboxDispatcherOptions>
{
    public ValidateOptionsResult Validate(string? name, OutboxDispatcherOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (options.PollInterval <= TimeSpan.Zero)
        {
            failures.Add("OutboxDispatcherOptions.PollInterval must be > 0.");
        }

        if (options.BatchSize < 1)
        {
            failures.Add("OutboxDispatcherOptions.BatchSize must be >= 1.");
        }

        if (options.LeaseDuration <= TimeSpan.Zero)
        {
            failures.Add("OutboxDispatcherOptions.LeaseDuration must be > 0.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
