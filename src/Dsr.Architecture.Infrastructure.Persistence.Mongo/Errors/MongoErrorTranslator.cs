using MongoDB.Driver;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Concurrency;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Errors;

/// <summary>
/// Translates MongoDB driver exceptions into catalog-backed V2
/// <see cref="Error"/> records. Parity with
/// <c>EfErrorTranslator</c> / <c>DapperErrorTranslator</c> is asserted by
/// <c>tests/Dsr.Architecture.Persistence.Conformance.Tests</c>.
/// <see cref="OperationCanceledException"/> is rethrown — cancellation is
/// never a translated outcome.
/// </summary>
public static class MongoErrorTranslator
{
    /// <summary>Server-assigned Mongo error code for a duplicate-key violation.</summary>
    private const int DuplicateKeyServerCode = 11000;

    /// <summary>Server codes indicating a transient operation.</summary>
    private static readonly HashSet<int> TransientServerCodes = new()
    {
        // 11600 InterruptedAtShutdown, 11602 InterruptedDueToReplStateChange,
        // 189 PrimarySteppedDown, 91 ShutdownInProgress,
        // 7, 6 HostUnreachable/HostNotFound, 89 NetworkTimeout,
        // 64 WriteConcernFailed, 133 FailedToSatisfyReadPreference
        11600, 11602, 189, 91, 7, 6, 89, 64, 133
    };

    public static Error Translate(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is OperationCanceledException)
            throw exception;

        switch (exception)
        {
            // Framework-level concurrency wrapper (see Concurrency/ConcurrencyConflictException.cs).
            case ConcurrencyConflictException concurrency:
                return new Error(
                    ErrorCatalog.PersistenceConcurrency,
                    ErrorCategory.Concurrency,
                    concurrency.Message,
                    concurrency);

            case MongoWriteException write when write.WriteError?.Code == DuplicateKeyServerCode:
                return new Error(
                    ErrorCatalog.PersistenceUniqueViolation,
                    ErrorCategory.Conflict,
                    write.Message,
                    write);

            case MongoBulkWriteException bulk when bulk.WriteErrors.Any(e => e.Code == DuplicateKeyServerCode):
                return new Error(
                    ErrorCatalog.PersistenceUniqueViolation,
                    ErrorCategory.Conflict,
                    bulk.Message,
                    bulk);

            case MongoConnectionException conn:
                return new Error(
                    ErrorCatalog.PersistenceTransient,
                    ErrorCategory.Unavailable,
                    conn.Message,
                    conn);

            case MongoExecutionTimeoutException timeout:
                return new Error(
                    ErrorCatalog.PersistenceTransient,
                    ErrorCategory.Unavailable,
                    timeout.Message,
                    timeout);

            case MongoCommandException command when TransientServerCodes.Contains(command.Code):
                return new Error(
                    ErrorCatalog.PersistenceTransient,
                    ErrorCategory.Unavailable,
                    command.Message,
                    command);

            case MongoException mongo:
                return new Error(
                    ErrorCatalog.PersistenceUnknown,
                    ErrorCategory.Critical,
                    mongo.Message,
                    mongo);

            default:
                return new Error(
                    ErrorCatalog.PersistenceUnknown,
                    ErrorCategory.Critical,
                    exception.Message,
                    exception);
        }
    }
}
