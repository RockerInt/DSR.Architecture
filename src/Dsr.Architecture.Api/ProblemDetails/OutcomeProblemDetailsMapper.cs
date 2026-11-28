using Microsoft.AspNetCore.Mvc;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Api.ProblemDetails;

/// <summary>
/// Maps a failure <see cref="IResult"/> onto an RFC 7807
/// <see cref="ProblemDetails"/>. Pure function — no DI, no allocations
/// beyond the returned <see cref="ProblemDetails"/>.
/// Validation failures return <see cref="ValidationProblemDetails"/> so
/// ASP.NET's standard validation response shape is preserved.
/// </summary>
public static class OutcomeProblemDetailsMapper
{
    /// <summary>Maps the first-error's category to status + title; surfaces all errors as extensions.</summary>
    public static Microsoft.AspNetCore.Mvc.ProblemDetails ToProblemDetails(IResult outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (outcome.IsSuccess)
            throw new InvalidOperationException(
                "OutcomeProblemDetailsMapper was invoked with a successful outcome.");

        var errorCount = outcome.Errors?.Count ?? 0;
        var primary = errorCount > 0
            ? outcome.Errors![0]
            : new Error(ErrorCatalog.CriticalUnknown, ErrorCategory.Critical, "Unclassified failure.");
        var category = primary.Category;
        var status   = OutcomeHttpStatusMap.ToHttpStatus(category);
        var title    = OutcomeHttpStatusMap.ToTitle(category);

        if (category == ErrorCategory.Validation)
            return BuildValidationProblemDetails(outcome, title, status);

        var problem = new Microsoft.AspNetCore.Mvc.ProblemDetails
        {
            Type   = "about:blank",
            Title  = title,
            Status = status,
            Detail = primary.Message,
        };

        WriteExtensions(problem, outcome);
        return problem;
    }

    private static Microsoft.AspNetCore.Mvc.ValidationProblemDetails BuildValidationProblemDetails(
        IResult outcome, string title, int status)
    {
        // Group validation errors by property. FluentValidation formats the
        // message as "{Property}: {Error}"; the adapter (FluentValidationAdapter)
        // preserves that shape. Split on the first ": " to recover the property.
        var grouped = outcome.Errors
            .Select(e => SplitPropertyAndMessage(e.Message))
            .GroupBy(x => x.property, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(x => x.message).ToArray(), StringComparer.Ordinal);

        var problem = new ValidationProblemDetails(grouped)
        {
            Type   = "about:blank",
            Title  = title,
            Status = status,
        };

        WriteExtensions(problem, outcome);
        return problem;
    }

    private static (string property, string message) SplitPropertyAndMessage(string errorMessage)
    {
        const string sep = ": ";
        var idx = errorMessage.IndexOf(sep, StringComparison.Ordinal);
        return idx <= 0
            ? (string.Empty, errorMessage)
            : (errorMessage[..idx], errorMessage[(idx + sep.Length)..]);
    }

    private static void WriteExtensions(
        Microsoft.AspNetCore.Mvc.ProblemDetails problem,
        IResult outcome)
    {
        // Stable extensions surface — documented in OutcomeTelemetrySchema.md
        // so consumer dashboards/SDKs can index by code/correlationId.
        var errorCount = outcome.Errors?.Count ?? 0;
        problem.Extensions["code"]          = errorCount > 0
            ? outcome.Errors![0].Code.ToString()
            : ErrorCatalog.CriticalUnknown.ToString();
        problem.Extensions["category"]      = outcome.PrimaryCategory?.ToString() ?? "none";
        if (!string.IsNullOrEmpty(outcome.CorrelationId))
            problem.Extensions["correlationId"] = outcome.CorrelationId;

        if (errorCount > 1)
        {
            problem.Extensions["errors"] = outcome.Errors!
                .Select(e => new
                {
                    code     = e.Code.ToString(),
                    category = e.Category.ToString(),
                    message  = e.Message,
                })
                .ToArray();
        }
    }
}
