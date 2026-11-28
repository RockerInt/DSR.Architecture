using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;

/// <summary>
/// Validates the named <see cref="NatsOptions"/> instance of one bus through
/// <see cref="NatsOptionsValidator"/> and surfaces the validator's reason in the
/// failure message, so an <see cref="OptionsValidationException"/> says why the
/// options were rejected.
/// </summary>
internal sealed class NatsOptionsValidation(string busName) : IValidateOptions<NatsOptions>
{
    public ValidateOptionsResult Validate(string? name, NatsOptions options)
    {
        if (!string.Equals(name, busName, StringComparison.Ordinal))
            return ValidateOptionsResult.Skip;

        return NatsOptionsValidator.Validate(options, out var error)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail($"NATS options invalid: {error}");
    }
}
