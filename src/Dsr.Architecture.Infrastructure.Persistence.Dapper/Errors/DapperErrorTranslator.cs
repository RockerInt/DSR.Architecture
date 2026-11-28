using System.Data.Common;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper.Errors;

/// <summary>
/// Translates Dapper / ADO.NET exceptions (SQL Server-centric at Phase 1)
/// into catalog-backed V2 <see cref="Error"/> records. Dapper itself
/// doesn't wrap provider exceptions, so the translator operates directly
/// on the <see cref="DbException"/> chain surfaced by the driver.
/// Parity with the EF and Mongo translators is asserted by
/// <c>tests/Dsr.Architecture.Persistence.Conformance.Tests</c>.
/// Uses reflection to read <c>SqlException.Number</c> so the assertion
/// path works uniformly against the real driver and against test doubles
/// (same shape, no direct SqlClient type-match).
/// </summary>
public static class DapperErrorTranslator
{
    private static readonly HashSet<int> TransientSqlNumbers        = new() { -2, 1205, 49920, 40613, 10928, 10929, 4060 };
    private static readonly HashSet<int> UniqueViolationSqlNumbers  = new() { 2627, 2601 };

    public static Error Translate(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is OperationCanceledException)
            throw exception;

        switch (exception)
        {
            case DbException db when TryGetSqlNumber(db, out var number) && IsKnownSqlNumber(number):
                return ClassifyBySqlNumber(number, db);

            case DbException db:
                // Npgsql, Sqlite, and other providers surface DbException
                // without a uniform "error number" concept. Preserve the
                // cause and classify as unknown; providers that need richer
                // mapping extend this switch.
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
        return new Error(ErrorCatalog.PersistenceUnknown,             ErrorCategory.Critical,    cause.Message, cause);
    }

    private static bool IsKnownSqlNumber(int number) =>
        UniqueViolationSqlNumbers.Contains(number) || TransientSqlNumbers.Contains(number);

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
