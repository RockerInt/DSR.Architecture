using Dsr.Architecture.Result;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;

/// <summary>
/// Catches EF Core translation failures and logs the full context for debugging.
/// </summary>
public static class TranslationGuard
{
    public static async Task<Outcome<T>> ExecuteWithGuard<T>(
        Func<Task<T>> operation,
        string description,
        ILogger logger)
    {
        try
        {
            var value = await operation().ConfigureAwait(false);
            return Outcome<T>.Success(value);
        }
        catch (InvalidOperationException ex)
            when (ex.Message.Contains("could not be translated", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogCritical(ex,
                "EF Core translation failed: {Description}. " +
                "This may indicate an Expression.Invoke or unsupported LINQ expression.",
                description);

            return Outcome<T>.Failure(new Error(
                ErrorCatalog.SpecTranslationFailed,
                ErrorCategory.Critical,
                $"EF Core translation failed: {description}",
                ex));
        }
    }
}
