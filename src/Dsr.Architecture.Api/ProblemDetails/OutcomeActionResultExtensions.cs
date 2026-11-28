using Microsoft.AspNetCore.Mvc;
using Dsr.Architecture.Result;
using Dsr.Architecture.Result.Paging;

namespace Dsr.Architecture.Api.ProblemDetails;

/// <summary>
/// MVC extension methods — convert an <see cref="Outcome{T}"/> to an
/// <see cref="IActionResult"/>. Lives in <c>Dsr.Architecture.Api</c> and
/// nowhere else (Cardinal Rule: HTTP concerns confined to the edge).
/// </summary>
public static class OutcomeActionResultExtensions
{
    /// <summary>
    /// Projects a generic outcome onto an <see cref="IActionResult"/>.
    /// Success → <see cref="OkObjectResult"/> with the value (or
    /// <c>NoContent</c> when the value is null); failure →
    /// <see cref="ObjectResult"/> with a <see cref="ProblemDetails"/> body
    /// and the policy-mapped status.
    /// </summary>
    public static IActionResult ToActionResult<T>(this Outcome<T> outcome)
    {
        if (outcome.IsSuccess)
            return outcome.Value is null
                ? new NoContentResult()
                : new OkObjectResult(outcome.Value);

        return ToFailureResult(outcome);
    }

    /// <summary>Non-generic overload.</summary>
    public static IActionResult ToActionResult(this Outcome outcome)
    {
        if (outcome.IsSuccess) return new NoContentResult();
        return ToFailureResult(outcome);
    }

    /// <summary>Projects a paged outcome onto an <see cref="IActionResult"/>.</summary>
    public static IActionResult ToActionResult<T>(this PagedOutcome<T> outcome)
    {
        if (outcome.IsSuccess)
            return new OkObjectResult(new { items = outcome.Items, page = outcome.Page });
        return ToFailureResult(outcome);
    }

    private static ObjectResult ToFailureResult(Dsr.Architecture.Result.IResult outcome)
    {
        var problem = OutcomeProblemDetailsMapper.ToProblemDetails(outcome);
        return new ObjectResult(problem)
        {
            StatusCode  = problem.Status,
            ContentTypes = { "application/problem+json" },
        };
    }
}
