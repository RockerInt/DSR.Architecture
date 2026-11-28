using Dsr.Architecture.Persistence.Abstractions.Exceptions;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Default <see cref="IErrorPolicy"/>. Maps common exception shapes to
/// catalog entries; everything else collapses to
/// <see cref="ErrorCatalog.CriticalUnknown"/>. Host applications may replace
/// this with a more specific implementation.
/// </summary>
public sealed class DefaultErrorPolicy : IErrorPolicy
{
    public Error HandleException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            ConcurrencyConflictException conflict =>
                new Error(ErrorCatalog.PersistenceConcurrency, ErrorCategory.Concurrency,
                    conflict.Message, conflict),

            UnauthorizedAccessException ua =>
                new Error(ErrorCatalog.AuthzUnauthorized, ErrorCategory.Unauthorized, ua.Message, ua),

            TimeoutException to =>
                new Error(ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable, to.Message, to),

            NotImplementedException _ =>
                new Error(ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
                    "Operation is not implemented.", exception),

            _ =>
                new Error(ErrorCatalog.CriticalUnknown, ErrorCategory.Critical, exception.Message, exception),
        };
    }
}
