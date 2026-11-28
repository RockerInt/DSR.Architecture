using Microsoft.AspNetCore.Http;
using AspNetHttpResults = Microsoft.AspNetCore.Http.Results;
using OutcomeTypes = Dsr.Architecture.Result;

namespace Dsr.Architecture.Api.ProblemDetails;

/// <summary>
/// Minimal-API extension methods — convert an <see cref="OutcomeTypes.Outcome"/>
/// to an ASP.NET Core <see cref="IResult"/>. The <c>OutcomeTypes</c> alias
/// avoids the short-name collision with <c>Microsoft.AspNetCore.Http.IResult</c>
/// in this file.
/// </summary>
public static class OutcomeHttpResultExtensions
{
    /// <summary>
    /// Projects a generic outcome onto a Minimal-API
    /// <see cref="IResult"/>. Success with value → <c>Results.Ok(value)</c>;
    /// success without value → <c>Results.NoContent()</c>; failure →
    /// <c>Results.Problem(...)</c> with the policy-mapped status and
    /// ProblemDetails body.
    /// </summary>
    public static IResult ToHttpResult<T>(this OutcomeTypes.Outcome<T> outcome)
    {
        if (outcome.IsSuccess)
            return outcome.Value is null
                ? AspNetHttpResults.NoContent()
                : AspNetHttpResults.Ok(outcome.Value);
        return ToFailureHttpResult(outcome);
    }

    /// <summary>Non-generic overload.</summary>
    public static IResult ToHttpResult(this OutcomeTypes.Outcome outcome)
    {
        if (outcome.IsSuccess) return AspNetHttpResults.NoContent();
        return ToFailureHttpResult(outcome);
    }

    /// <summary>Projects a paged outcome onto an <see cref="IResult"/> envelope.</summary>
    public static IResult ToHttpResult<T>(this OutcomeTypes.Paging.PagedOutcome<T> outcome)
    {
        if (outcome.IsSuccess)
            return AspNetHttpResults.Ok(new { items = outcome.Items, page = outcome.Page });
        return ToFailureHttpResult(outcome);
    }

    private static IResult ToFailureHttpResult(OutcomeTypes.IResult outcome)
    {
        var problem = OutcomeProblemDetailsMapper.ToProblemDetails(outcome);
        return AspNetHttpResults.Problem(problem);
    }
}
