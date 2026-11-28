using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Errors;

/// <summary>
/// Translates Entity Framework Core / SQL Server exceptions into catalog-backed
/// V2 <see cref="Error"/> records. Single public entry point is
/// <see cref="Translate"/>. Mapping is ratified in
/// <c>docs/Refactors/Application/ResultPhase1Ratification.md §3</c> and the
/// conformance matrix in
/// <c>docs/Refactors/Application/OutcomeConformanceMatrix.md</c>.
/// The translator reaches into SQL-specific exception types via reflection
/// so the EF provider project does not take a hard dependency on
/// <c>Microsoft.Data.SqlClient</c>.
/// </summary>
public static class EfErrorTranslator
{
    // Microsoft-recommended transient SQL error numbers.
    private static readonly HashSet<int> TransientSqlNumbers = new() { -2, 1205, 49920, 40613, 10928, 10929, 4060 };

    // SQL Server unique-index / primary-key violation numbers.
    private static readonly HashSet<int> UniqueViolationSqlNumbers = new() { 2627, 2601 };

    public static Error Translate(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is OperationCanceledException)
            throw exception;

        switch (exception)
        {
            case DbUpdateConcurrencyException concurrency:
                return new Error(
                    ErrorCatalog.PersistenceConcurrency,
                    ErrorCategory.Concurrency,
                    concurrency.Message,
                    concurrency);

            case DbUpdateException dbUpdate when TryExtractSqlNumber(dbUpdate, out var number):
                return ClassifyBySqlNumber(number, dbUpdate);

            case DbException db when TryGetSqlNumber(db, out var number) && IsKnownSqlNumber(number):
                return ClassifyBySqlNumber(number, db);

            case DbException db:
                return new Error(
                    ErrorCatalog.PersistenceUnknown,
                    ErrorCategory.Critical,
                    db.Message,
                    db);

            default:
                return new Error(
                    ErrorCatalog.PersistenceUnknown,
                    ErrorCategory.Critical,
                    exception.Message,
                    exception);
        }
    }

    private static Error ClassifyBySqlNumber(int number, Exception cause)
    {
        if (UniqueViolationSqlNumbers.Contains(number))
            return new Error(ErrorCatalog.PersistenceUniqueViolation, ErrorCategory.Conflict,    cause.Message, cause);
        if (TransientSqlNumbers.Contains(number))
            return new Error(ErrorCatalog.PersistenceTransient,       ErrorCategory.Unavailable, cause.Message, cause);

        return new Error(ErrorCatalog.PersistenceUnknown, ErrorCategory.Critical, cause.Message, cause);
    }

    private static bool IsKnownSqlNumber(int number) =>
        UniqueViolationSqlNumbers.Contains(number) || TransientSqlNumbers.Contains(number);

    private static bool TryExtractSqlNumber(DbUpdateException ex, out int number)
    {
        for (var inner = ex.InnerException; inner is not null; inner = inner.InnerException)
        {
            if (inner is DbException db && TryGetSqlNumber(db, out number))
                return true;
        }
        number = 0;
        return false;
    }

    /// <summary>
    /// Reads an <c>int Number</c> property if present. Works against
    /// <c>Microsoft.Data.SqlClient.SqlException</c> (new and legacy
    /// namespaces) without a hard package reference. Classification only
    /// fires when the number matches a known bucket
    /// (see <see cref="IsKnownSqlNumber"/>) so non-SQL-Server providers
    /// that happen to expose an unrelated int property do not get
    /// misclassified.
    /// </summary>
    private static bool TryGetSqlNumber(Exception candidate, out int number)
    {
        var prop = candidate.GetType().GetProperty("Number");
        if (prop is not null && prop.PropertyType == typeof(int))
        {
            number = (int)prop.GetValue(candidate)!;
            return true;
        }
        number = 0;
        return false;
    }
}
