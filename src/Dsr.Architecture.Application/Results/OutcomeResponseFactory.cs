using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Results;

/// <summary>
/// Canonical construction path for pipeline responses when the behavior
/// knows only the generic <c>TResponse</c> constraint (<see cref="IResult"/>).
/// Reflects to the concrete type's static <c>Failure</c> factory once, then
/// caches a delegate.
/// </summary>
public static class OutcomeResponseFactory
{
    private static readonly ConcurrentDictionary<Type, FailureFactory> _failureFactories = new();
    private delegate IResult FailureFactory(IReadOnlyList<Error> errors, string correlationId);

    /// <summary>Builds a failure <typeparamref name="TResponse"/> with a single <paramref name="error"/>.</summary>
    public static TResponse Failure<TResponse>(Error error, string correlationId = "")
        where TResponse : IResult
        => Failure<TResponse>(new[] { error ?? throw new ArgumentNullException(nameof(error)) }, correlationId);

    /// <summary>Builds a failure <typeparamref name="TResponse"/> with the supplied error collection.</summary>
    public static TResponse Failure<TResponse>(IReadOnlyList<Error> errors, string correlationId = "")
        where TResponse : IResult
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Count == 0)
            throw new ArgumentException("Failure requires at least one Error.", nameof(errors));

        var factory = _failureFactories.GetOrAdd(typeof(TResponse), BuildFailureFactory);
        return (TResponse)factory(errors, correlationId);
    }

    /// <summary>
    /// Projects an <see cref="IResult"/> onto <typeparamref name="TResponse"/>.
    /// Fast-path if the source is already the right shape; otherwise rebuilds
    /// via the cached factory.
    /// </summary>
    public static TResponse ForResponse<TResponse>(IResult source)
        where TResponse : IResult
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source is TResponse direct) return direct;
        return Failure<TResponse>(source.Errors, source.CorrelationId);
    }

    [UnconditionalSuppressMessage(
        "Trimming", "IL2070",
        Justification = "Response types flow from IUseCase<TResponse> closed generics and are " +
                        "preserved by the framework's hard contract; consumers that trim them cannot " +
                        "use the pipeline at all.")]
    private static FailureFactory BuildFailureFactory(Type tresponse)
    {
        var method = tresponse.GetMethod(
            name: "Failure",
            bindingAttr: BindingFlags.Public | BindingFlags.Static,
            binder: null,
            types: new[] { typeof(IReadOnlyList<Error>), typeof(string) },
            modifiers: null);

        if (method is null)
            throw new InvalidOperationException(
                $"Type '{tresponse.FullName}' has no public static " +
                "Failure(IReadOnlyList<Error>, string) factory. Every response type " +
                "that flows through the use-case pipeline must expose one.");

        return (errs, cid) => (IResult)method.Invoke(null, [errs, cid])!;
    }
}
