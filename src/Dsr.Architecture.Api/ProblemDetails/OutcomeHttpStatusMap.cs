using Dsr.Architecture.Result;

namespace Dsr.Architecture.Api.ProblemDetails;

/// <summary>
/// Pure mapping <see cref="ErrorCategory"/> → HTTP status code. The
/// only place this policy lives. Changing a row is a T3 change because
/// downstream consumers depend on the wire status code.
/// </summary>
public static class OutcomeHttpStatusMap
{
    public static int ToHttpStatus(ErrorCategory category) => category switch
    {
        ErrorCategory.Validation    => 400, // Bad Request
        ErrorCategory.BusinessRule  => 422, // Unprocessable Entity
        ErrorCategory.Conflict      => 409, // Conflict
        ErrorCategory.NotFound      => 404, // Not Found
        ErrorCategory.Unauthorized  => 401, // Unauthorized
        ErrorCategory.Forbidden     => 403, // Forbidden
        ErrorCategory.Concurrency   => 409, // Conflict (optimistic concurrency collision)
        ErrorCategory.Integration   => 502, // Bad Gateway
        ErrorCategory.Unavailable   => 503, // Service Unavailable
        ErrorCategory.Critical      => 500, // Internal Server Error
        _                           => 500,
    };

    public static string ToTitle(ErrorCategory category) => category switch
    {
        ErrorCategory.Validation    => "Validation failed",
        ErrorCategory.BusinessRule  => "Business rule violated",
        ErrorCategory.Conflict      => "Conflict",
        ErrorCategory.NotFound      => "Resource not found",
        ErrorCategory.Unauthorized  => "Unauthorized",
        ErrorCategory.Forbidden     => "Forbidden",
        ErrorCategory.Concurrency   => "Concurrency conflict",
        ErrorCategory.Integration   => "Upstream integration error",
        ErrorCategory.Unavailable   => "Service unavailable",
        ErrorCategory.Critical      => "Internal error",
        _                           => "Internal error",
    };
}
