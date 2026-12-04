using System.Collections.Immutable;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Logging;
using Dsr.Architecture.Application.Results;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Application.Validation;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Behaviors;

/// <summary>
/// Validation behavior. Runs every registered <see cref="IValidator{T}"/>
/// for <typeparamref name="TRequest"/>; on failure builds a failure
/// <typeparamref name="TResponse"/> carrying catalog-backed
/// <see cref="Error"/> records. No exceptions as control flow.
/// </summary>
public sealed class ValidationBehavior<TRequest, TResponse>(
    ValidatorCache<TRequest> validatorCache,
    ILogger<ValidationBehavior<TRequest, TResponse>> logger)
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
        var validators = validatorCache.Validators;
        if (validators.Count == 0)
            return await next(cancellationToken).ConfigureAwait(false);

        var ctx = new ValidationContext<TRequest>(useCase);
        var failures = ImmutableArray.CreateBuilder<ValidationFailure>();
        foreach (var validator in validators)
        {
            var result = await validator.ValidateAsync(ctx, cancellationToken).ConfigureAwait(false);
            if (!result.IsValid) failures.AddRange(result.Errors);
        }

        if (failures.Count == 0)
            return await next(cancellationToken).ConfigureAwait(false);

        var errors = FluentValidationAdapter.ToErrors(new ValidationResult(failures));
        if (logger.IsEnabled(LogLevel.Debug))
            logger.LogDebug("{Request} failed validation with {Count} error(s).",
                typeof(TRequest).Name, errors.Count);

        return OutcomeResponseFactory.Failure<TResponse>(errors);
    }
}
