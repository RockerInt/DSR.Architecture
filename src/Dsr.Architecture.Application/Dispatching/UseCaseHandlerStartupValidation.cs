using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Application.Dispatching;

/// <summary>
/// Dedicated options marker for the missing-handler startup validation. It
/// carries no data and is never bound to configuration.
/// </summary>
internal sealed class UseCaseHandlerStartupOptions;

/// <summary>
/// Runs the shared missing-handler routine at host start (registered once with
/// <c>ValidateOnStart</c>), so a missing handler surfaces as an
/// <see cref="OptionsValidationException"/> before any hosted service starts.
/// Never resolves a handler.
/// </summary>
internal sealed class UseCaseHandlerStartupValidation(UseCaseRegistrationState state)
    : IValidateOptions<UseCaseHandlerStartupOptions>
{
    public ValidateOptionsResult Validate(string? name, UseCaseHandlerStartupOptions options)
    {
        var message = state.FindMissingHandlers();
        if (message is not null) return ValidateOptionsResult.Fail(message);

        state.MarkValidated();
        return ValidateOptionsResult.Success;
    }
}
