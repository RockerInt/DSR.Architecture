using Microsoft.Extensions.Logging;
using Dsr.Architecture.Application.Results;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Behaviors;

/// <summary>
/// Authorization behavior. Resolves a <see cref="Abstractions.IUseCaseAuthorizer{TRequest}"/>
/// if one is registered; on failure short-circuits with an <see cref="Outcome"/>
/// carrying <see cref="ErrorCatalog.AuthzUnauthorized"/> or
/// <see cref="ErrorCatalog.AuthzForbidden"/>.
/// </summary>
public sealed class AuthorizationBehavior<TRequest, TResponse>(
    AuthorizerCache<TRequest> authorizerCache,
    ILogger<AuthorizationBehavior<TRequest, TResponse>> logger)
    : IUseCaseBehavior<TRequest, TResponse>
    where TRequest  : IUseCase<TResponse>
    where TResponse : IResult
{
    /// <inheritdoc />
    public async Task<TResponse> HandleAsync(
        TRequest useCase,
        Func<CancellationToken, Task<TResponse>> next,
        CancellationToken cancellationToken)
    {
        var authorizer = authorizerCache.Authorizer;
        if (authorizer is null)
            return await next(cancellationToken).ConfigureAwait(false);

        var outcome = await authorizer.AuthorizeAsync(useCase, cancellationToken).ConfigureAwait(false);
        if (outcome.IsSuccess)
            return await next(cancellationToken).ConfigureAwait(false);

        var errorCount = outcome.Errors?.Count ?? 0;
        if (errorCount == 0)
        {
            // default(Outcome) from a misbehaving authorizer — fail-closed
            // with a classified Forbidden so the caller never sees IsSuccess=false
            // with an unreadable failure.
            var fallback = new Error(ErrorCatalog.AuthzForbidden, ErrorCategory.Forbidden,
                "Authorization denied (authorizer returned uninitialized outcome).");
            if (logger.IsEnabled(LogLevel.Warning))
                logger.LogWarning(
                    "Authorizer for {Request} returned uninitialized outcome; defaulting to Forbidden.",
                    typeof(TRequest).Name);
            return OutcomeResponseFactory.Failure<TResponse>(fallback, outcome.CorrelationId);
        }

        if (logger.IsEnabled(LogLevel.Information))
            logger.LogInformation("Authorization denied for {Request}: {Code}",
                typeof(TRequest).Name, outcome.Errors![0].Code);

        return OutcomeResponseFactory.Failure<TResponse>(outcome.Errors!, outcome.CorrelationId);
    }
}
