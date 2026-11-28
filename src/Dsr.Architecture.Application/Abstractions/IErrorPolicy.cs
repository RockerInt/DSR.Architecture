using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Error policy — translates exceptions into V2 <see cref="Error"/>
/// records. Single source of truth for catalog-backed exception mapping
/// consumed by the pipeline's exception-handling behavior.
/// </summary>
public interface IErrorPolicy
{
    /// <summary>Translates any thrown exception into a catalog-backed <see cref="Error"/>.</summary>
    Error HandleException(Exception exception);

    /// <summary>
    /// Optional hook: inspect an outcome before the pipeline returns it to
    /// the caller (e.g. enrich log scope, mark metrics). Must not mutate.
    /// </summary>
    void OnOutcome(IResult outcome) { }
}
