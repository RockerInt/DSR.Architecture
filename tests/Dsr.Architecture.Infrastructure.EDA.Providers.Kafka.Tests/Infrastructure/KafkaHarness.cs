using System.Collections.Concurrent;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Dispatch;
using Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework;
using Dsr.Architecture.Result;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit.Abstractions;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests.Infrastructure;

internal sealed record OrderPlaced(Guid MessageId, DateTime OccurredAtUtc, int N) : IIntegrationEvent
{
    public string MessageType => "urn:dsr:harness:order-placed";
    public int SchemaVersion => 1;
}

internal sealed class OutboxDb(DbContextOptions<OutboxDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyEdaOutboxConfiguration();
}

/// <summary>
/// WORKAROUND REL-036 (removed by FS-REL-02-COMPOSITION): the framework ships no IEventContextAccessor
/// implementation (required by IEventBus). Harness-supplied; used only by the quarantined Kafka repros (a2).
/// This file duplicates the EDA conformance harness on purpose: K.7 forbids test-project references.
/// </summary>
internal sealed class HarnessEventContextAccessor : IEventContextAccessor
{
    public EventMetadata GetCurrent() => new(Guid.NewGuid(), null, "harness", "harness");
}

internal static class Probe
{
    public static readonly ConcurrentDictionary<string, ConcurrentBag<Guid>> Handled = new();
    public static readonly ConcurrentDictionary<string, int> FailFirst = new();
    public static ConcurrentBag<Guid> For(string run) => Handled.GetOrAdd(run, _ => []);
}

/// <summary>Records handled messages per run (Run = topic). Fails the first delivery of a message when FailFirst[run] is set.</summary>
internal sealed class RecordingConsumer : IEventConsumer<OrderPlaced>
{
    public Task<Outcome> HandleAsync(EventEnvelope<OrderPlaced> envelope, ConsumerContext context, CancellationToken cancellationToken)
    {
        var run = envelope.Headers.Topic;
        Probe.For(run).Add(envelope.Body.MessageId);
        if (Probe.FailFirst.TryGetValue(run, out var n) && n > 0 && Probe.FailFirst.TryUpdate(run, n - 1, n))
            return Task.FromResult(Outcome.Failure(new Error(ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable, "harness: first attempt fails")));
        return Task.FromResult(Outcome.Success());
    }
}

internal enum Db { PostgreSql }

internal static class KafkaHarness
{
    public static void UseDb(IServiceCollection s, Db db, string cs)
    {
        s.AddDbContext<OutboxDb>(o => o.UseNpgsql(cs));
    }

    public static async Task EnsureSchemaAsync(Db db, string cs)
    {
        var s = new ServiceCollection(); UseDb(s, db, cs);
        await using var sp = s.BuildServiceProvider();
        using var scope = sp.CreateScope();
        await scope.ServiceProvider.GetRequiredService<OutboxDb>().Database.EnsureCreatedAsync();
    }

    /// <summary>Publishes through the framework path: IEventBus (outbox-only) + DbContext.SaveChangesAsync.</summary>
    public static async Task<List<Guid>> PublishViaBusAsync(IServiceProvider sp, int count)
    {
        var ids = new List<Guid>();
        using var scope = sp.CreateScope();
        var bus = scope.ServiceProvider.GetRequiredService<IEventBus>();
        for (var i = 0; i < count; i++)
        {
            var e = new OrderPlaced(Guid.NewGuid(), TimeProvider.System.GetUtcNow().UtcDateTime, i);
            var r = await bus.PublishAsync(e);
            if (!r.IsSuccess) throw new InvalidOperationException("IEventBus.PublishAsync failed: " + string.Join(";", r.Errors.Select(x => x.Message)));
            ids.Add(e.MessageId);
        }
        await scope.ServiceProvider.GetRequiredService<OutboxDb>().SaveChangesAsync();
        return ids;
    }

    public static async Task<List<(int Status, int Attempts)>> OutboxRowsAsync(Db db, string cs)
    {
        await using var c = new Npgsql.NpgsqlConnection(cs);
        const string sql = "SELECT \"Status\", \"DeliveryAttempt\" FROM eda_outbox";
        // Plain ADO.NET instead of Dapper: this project does not reference Dapper (csproj is outside the tester scope).
        await c.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(sql, c);
        await using var reader = await cmd.ExecuteReaderAsync();
        var rows = new List<(int Status, int Attempts)>();
        while (await reader.ReadAsync()) rows.Add((reader.GetInt32(0), reader.GetInt32(1)));
        return rows;
    }

    /// <summary>
    /// Bounded polling (K.2.15): checks the condition every 200ms until it holds or the timeout elapses. A timeout is reported
    /// to the test output (diagnostic) and returned as false; the caller's assertion decides the verdict, as in the imported harness.
    /// </summary>
    public static async Task<bool> WaitAsync(Func<Task<bool>> cond, TimeSpan timeout, ITestOutputHelper output, string description)
    {
        var interval = TimeSpan.FromMilliseconds(200);
        var started = TimeProvider.System.GetTimestamp();
        while (TimeProvider.System.GetElapsedTime(started) < timeout)
        {
            if (await cond()) return true;
            await Task.Delay(interval);
        }
        output.WriteLine($"[wait timeout] '{description}' not satisfied within {timeout.TotalSeconds:F0}s (polled every {interval.TotalMilliseconds:F0}ms)");
        return false;
    }
}

internal sealed class XunitLoggerProvider(ITestOutputHelper output) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new L(output, categoryName);
    public void Dispose() { }
    private sealed class L(ITestOutputHelper o, string c) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            // ITestOutputHelper throws InvalidOperationException when a background log arrives after its test finished;
            // that one type is expected and ignored (any other exception propagates).
            try { o.WriteLine($"[log {logLevel}] {c.Split('.').Last()}: {formatter(state, exception)} {exception?.GetType().Name}: {exception?.Message}"); }
            catch (InvalidOperationException) { }
        }
    }
}
