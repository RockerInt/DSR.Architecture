using System.Collections.Immutable;
using FluentValidation.Results;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Validation;

/// <summary>
/// Converts a FluentValidation <see cref="ValidationResult"/> into a V2
/// <see cref="Error"/> collection carrying catalog codes.
/// </summary>
internal static class FluentValidationAdapter
{
    public static IReadOnlyList<Error> ToErrors(ValidationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.IsValid) return ImmutableArray<Error>.Empty;

        var builder = ImmutableArray.CreateBuilder<Error>(result.Errors.Count);
        foreach (var failure in result.Errors)
        {
            builder.Add(new Error(
                ErrorCatalog.ValidationFailed,
                ErrorCategory.Validation,
                $"{failure.PropertyName}: {failure.ErrorMessage}"));
        }
        return builder.MoveToImmutable();
    }
}
