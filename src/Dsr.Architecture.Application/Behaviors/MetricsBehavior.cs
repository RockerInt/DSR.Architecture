using System.Diagnostics;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Observability.Outcome;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Behaviors;

/// <summary>
/// Metrics behavior. Emits the <c>dsr.application.outcome</c> meter via the
/// single observability seam (<see cref="OutcomeMetrics"/>) and annotates
/// the current activity span. Also fans out to any registered
/// <see cref="IUseCaseMetrics"/> sinks.
/// </summary>
public sealed class MetricsBehavior<TRequest, TResponse>(
    OutcomeMetrics outcomeMetrics,
    MetricsSinkCache sinkCache,
    ApplicationTelemetry telemetry)
    : IUseCaseBehavior<TRequest, TResponse>
    where TRequest  : IUseCase<TResponse>
    where TResponse : IResult
{
    private readonly IUseCaseMetrics[] _sinks = sinkCache.Items;

    /// <inheritdoc />
    public async Task<TResponse> HandleAsync(
        TRequest useCase,
        Func<CancellationToken, Task<TResponse>> next,
        CancellationToken cancellationToken)
    {
        var requestName = typeof(TRequest).Name;
        var sw = Stopwatch.StartNew();

        try
        {
            var response = await next(cancellationToken).ConfigureAwait(false);
            sw.Stop();

            outcomeMetrics.Record(requestName, response);
            OutcomeTelemetry.Annotate(Activity.Current, response);

            telemetry.UseCaseExecutions.Add(1,
                new KeyValuePair<string, object?>("name",     requestName),
                new KeyValuePair<string, object?>("outcome",  response.IsSuccess ? "success" : "failure"),
                new KeyValuePair<string, object?>("category", response.PrimaryCategory?.ToString() ?? "none"));

            telemetry.UseCaseDurationMs.Record(sw.Elapsed.TotalMilliseconds,
                new KeyValuePair<string, object?>("name", requestName));

            for (var i = 0; i < _sinks.Length; i++)
                _sinks[i].RecordExecution(requestName, response, (long)sw.Elapsed.TotalMilliseconds);

            return response;
        }
        catch
        {
            sw.Stop();
            telemetry.UseCaseExecutions.Add(1,
                new KeyValuePair<string, object?>("name",    requestName),
                new KeyValuePair<string, object?>("outcome", "exception"));
            throw;
        }
    }
}
