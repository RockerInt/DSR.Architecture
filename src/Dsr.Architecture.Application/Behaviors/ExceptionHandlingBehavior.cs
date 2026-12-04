using Microsoft.Extensions.Logging;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Results;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Behaviors;

/// <summary>
/// Exception-handling behavior. Routes every non-cancellation exception
/// through <see cref="IErrorPolicy"/> and returns a failure
/// <typeparamref name="TResponse"/> with the translated <see cref="Error"/>.
/// <see cref="OperationCanceledException"/> is always rethrown — cancellation
/// is a propagation event, not an outcome.
/// </summary>
public sealed class ExceptionHandlingBehavior<TRequest, TResponse>(
    ILogger<ExceptionHandlingBehavior<TRequest, TResponse>> logger,
    IErrorPolicy errorPolicy,
    ApplicationTelemetry telemetry)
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
        try
        {
            return await next(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            telemetry.PipelineExceptions.Add(1,
                new KeyValuePair<string, object?>("request",   typeof(TRequest).Name),
                new KeyValuePair<string, object?>("exception", ex.GetType().Name));

            var error = errorPolicy.HandleException(ex);

            if (logger.IsEnabled(LogLevel.Error))
                logger.LogError(ex,
                    "{Request} threw; translated to {Code}/{Category}.",
                    typeof(TRequest).Name, error.Code, error.Category);

            return OutcomeResponseFactory.Failure<TResponse>(error);
        }
    }
}
