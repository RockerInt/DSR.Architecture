using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Behaviors;

/// <summary>
/// Logging behavior. Emits start/end log records with outcome and primary
/// error category derived from <see cref="IResult.PrimaryCategory"/>.
/// </summary>
public sealed class LoggingBehavior<TRequest, TResponse>(
    ILogger<LoggingBehavior<TRequest, TResponse>> logger,
    ApplicationTelemetry telemetry,
    IRequestSanitizer sanitizer,
    ICorrelationContext correlation)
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
        var sw = Stopwatch.StartNew();
        var correlationId = correlation.CorrelationId ?? string.Empty;

        if (logger.IsEnabled(LogLevel.Information))
            logger.LogInformation(
                "→ {Request} correlationId={CorrelationId} payload={Payload}",
                typeof(TRequest).Name, correlationId, sanitizer.Redact(useCase));

        using var activity = telemetry.Source.StartActivity($"usecase.{typeof(TRequest).Name}");
        activity?.SetTag("usecase.name", typeof(TRequest).Name);
        if (!string.IsNullOrEmpty(correlationId))
            activity?.SetTag("correlation.id", correlationId);

        try
        {
            var response = await next(cancellationToken).ConfigureAwait(false);
            sw.Stop();

            var outcome  = response.IsSuccess ? "success" : "failure";
            var category = response.PrimaryCategory?.ToString() ?? "none";
            activity?.SetTag("usecase.outcome", outcome);
            activity?.SetTag("usecase.category", category);

            if (logger.IsEnabled(LogLevel.Information))
                logger.LogInformation(
                    "← {Request} outcome={Outcome} category={Category} correlationId={CorrelationId} durationMs={Duration}",
                    typeof(TRequest).Name, outcome, category, correlationId, sw.ElapsedMilliseconds);

            return response;
        }
        catch
        {
            sw.Stop();
            activity?.SetStatus(ActivityStatusCode.Error);
            if (logger.IsEnabled(LogLevel.Error))
                logger.LogError(
                    "✕ {Request} threw after {Duration}ms correlationId={CorrelationId}",
                    typeof(TRequest).Name, sw.ElapsedMilliseconds, correlationId);
            throw;
        }
    }
}
