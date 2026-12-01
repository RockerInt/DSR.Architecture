using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;

/// <summary>Counts synchronous vs asynchronous DB commands executed by EF (async-purity evidence).</summary>
internal sealed class CommandCounter : DbCommandInterceptor
{
    private int _sync, _async;
    public int Sync => _sync;
    public int Async => _async;
    public List<string> SyncSql { get; } = [];

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    { Interlocked.Increment(ref _sync); lock (SyncSql) SyncSql.Add(command.CommandText); return result; }
    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    { Interlocked.Increment(ref _sync); lock (SyncSql) SyncSql.Add(command.CommandText); return result; }
    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    { Interlocked.Increment(ref _sync); lock (SyncSql) SyncSql.Add(command.CommandText); return result; }
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    { Interlocked.Increment(ref _async); return ValueTask.FromResult(result); }
    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    { Interlocked.Increment(ref _async); return ValueTask.FromResult(result); }
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    { Interlocked.Increment(ref _async); return ValueTask.FromResult(result); }
}
