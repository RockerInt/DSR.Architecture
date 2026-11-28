using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Sink for use-case execution metrics. Receives the final
/// <see cref="IResult"/> so the sink can derive outcome and category from
/// the canonical V2 shape.
/// </summary>
public interface IUseCaseMetrics
{
    void RecordExecution(string useCaseName, IResult result, long elapsedMilliseconds);
}
