using System.Collections.Immutable;

namespace Dsr.Architecture.Result.Functional;

/// <summary>
/// Functional surface for <see cref="Outcome{T}"/>. Every operation
/// preserves the <c>IsSuccess ^ IsFailure</c> invariant — failures flow
/// through unchanged and success-path transforms are short-circuited.
/// </summary>
public static class OutcomeExtensions
{
    // -------- Map ---------------------------------------------------------
    public static Outcome<TOut> Map<TIn, TOut>(this Outcome<TIn> source, Func<TIn, TOut> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return source.IsSuccess
            ? Outcome<TOut>.Success(selector(source.Value!), source.CorrelationId)
            : Outcome<TOut>.Failure(source.Errors, source.CorrelationId);
    }

    // -------- Bind --------------------------------------------------------
    public static Outcome<TOut> Bind<TIn, TOut>(this Outcome<TIn> source, Func<TIn, Outcome<TOut>> binder)
    {
        ArgumentNullException.ThrowIfNull(binder);
        return source.IsSuccess
            ? binder(source.Value!)
            : Outcome<TOut>.Failure(source.Errors, source.CorrelationId);
    }

    // -------- Match -------------------------------------------------------
    public static TResult Match<T, TResult>(
        this Outcome<T> source,
        Func<T, TResult> onSuccess,
        Func<IReadOnlyList<Error>, TResult> onFailure)
    {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(onFailure);
        return source.IsSuccess ? onSuccess(source.Value!) : onFailure(source.Errors);
    }

    // -------- Ensure ------------------------------------------------------
    public static Outcome<T> Ensure<T>(this Outcome<T> source, Func<T, bool> predicate, Error onFalse)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(onFalse);
        if (!source.IsSuccess) return source;
        return predicate(source.Value!)
            ? source
            : Outcome<T>.Failure(onFalse, source.CorrelationId);
    }

    // -------- Tap / TapError ---------------------------------------------
    public static Outcome<T> Tap<T>(this Outcome<T> source, Action<T> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (source.IsSuccess) action(source.Value!);
        return source;
    }

    public static Outcome<T> TapError<T>(this Outcome<T> source, Action<IReadOnlyList<Error>> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!source.IsSuccess) action(source.Errors);
        return source;
    }

    // -------- Recover -----------------------------------------------------
    public static Outcome<T> Recover<T>(this Outcome<T> source, Func<IReadOnlyList<Error>, Outcome<T>> recover)
    {
        ArgumentNullException.ThrowIfNull(recover);
        return source.IsSuccess ? source : recover(source.Errors);
    }

    // -------- Try ---------------------------------------------------------
    /// <summary>
    /// Executes <paramref name="operation"/> and translates thrown exceptions
    /// via <paramref name="onException"/>. Never swallows
    /// <see cref="OperationCanceledException"/> — that rethrows per framework
    /// convention.
    /// </summary>
    public static Outcome<T> Try<T>(Func<T> operation, Func<Exception, Error> onException)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(onException);
        try
        {
            return Outcome<T>.Success(operation());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Outcome<T>.Failure(onException(ex));
        }
    }

    // -------- Combine (applicative) --------------------------------------
    /// <summary>
    /// Applicative combine — accumulates errors across all failing outcomes
    /// rather than short-circuiting on the first. Order is source-order.
    /// </summary>
    public static Outcome<IReadOnlyList<T>> Combine<T>(this IEnumerable<Outcome<T>> outcomes)
    {
        ArgumentNullException.ThrowIfNull(outcomes);

        var values = ImmutableArray.CreateBuilder<T>();
        var errors = ImmutableArray.CreateBuilder<Error>();
        string correlationId = string.Empty;

        foreach (var o in outcomes)
        {
            if (correlationId.Length == 0 && o.CorrelationId.Length > 0)
                correlationId = o.CorrelationId;

            if (o.IsSuccess)
                values.Add(o.Value!);
            else
                errors.AddRange(o.Errors);
        }

        return errors.Count == 0
            ? Outcome<IReadOnlyList<T>>.Success(values.ToImmutable(), correlationId)
            : Outcome<IReadOnlyList<T>>.Failure(errors.ToImmutable(), correlationId);
    }

    // -------- ValueTask bridge -------------------------------------------
    public static async ValueTask<Outcome<TOut>> MapAsync<TIn, TOut>(
        this ValueTask<Outcome<TIn>> source,
        Func<TIn, TOut> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        var outcome = await source.ConfigureAwait(false);
        return outcome.Map(selector);
    }

    public static async ValueTask<Outcome<TOut>> BindAsync<TIn, TOut>(
        this ValueTask<Outcome<TIn>> source,
        Func<TIn, ValueTask<Outcome<TOut>>> binder)
    {
        ArgumentNullException.ThrowIfNull(binder);
        var outcome = await source.ConfigureAwait(false);
        return outcome.IsSuccess
            ? await binder(outcome.Value!).ConfigureAwait(false)
            : Outcome<TOut>.Failure(outcome.Errors, outcome.CorrelationId);
    }
}
