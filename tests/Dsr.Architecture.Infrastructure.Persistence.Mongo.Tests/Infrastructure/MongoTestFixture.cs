using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.Infrastructure;

/// <summary>
/// Shared test fixture that spins up a single-node MongoDB replica-set container.
/// One instance per test class (IClassFixture); each test method gets a unique
/// database via <see cref="CreateUniqueDatabase"/> to ensure complete isolation
/// without restarting the container.
///
/// Replica set is required because:
///  - Multi-document transactions require a replica set (BUG-03/04/05/06 tests)
///  - IClientSessionHandle.StartTransaction() throws on standalone mongod
///
/// Uses ContainerBuilder (not MongoDbBuilder) to avoid the default root username/password
/// environment variables that MongoDbBuilder sets. Those env-vars enable authentication,
/// which requires a --keyFile when combined with --replSet — causing exit code 2.
/// </summary>
public sealed class MongoTestFixture : IAsyncLifetime
{
    private IContainer _container = null!;
    private IMongoClient _client = null!;
    private readonly List<string> _createdDatabases = [];

    /// <summary>Connection string pointing to the container's mapped port.</summary>
    public string ConnectionString { get; private set; } = null!;

    /// <summary>Shared MongoClient (one connection pool for the fixture lifetime).</summary>
    public IMongoClient Client => _client;

    public async Task InitializeAsync()
    {
        // Use ContainerBuilder directly (not MongoDbBuilder) so no MONGO_INITDB_ROOT_*
        // env vars are set. Those vars enable auth, which requires --keyFile with --replSet.
        _container = new ContainerBuilder()
            .WithImage("mongo:7")
            .WithPortBinding(27017, assignRandomHostPort: true)
            // --replSet: enables multi-document transactions
            // --bind_ip_all: accept connections from outside the container
            .WithCommand("--replSet", "rs0", "--bind_ip_all")
            .WithWaitStrategy(
                Wait.ForUnixContainer()
                    .UntilPortIsAvailable(27017))
            .Build();

        await _container.StartAsync();

        var hostPort = _container.GetMappedPublicPort(27017);
        // directConnection=true: embedded in the URI so every MongoClient created from
        // this string (including those inside MongoDbContext) bypasses replica-set
        // re-resolution and connects directly to the mapped host port.
        ConnectionString = $"mongodb://localhost:{hostPort}/?directConnection=true";

        // DirectConnection=true: bypass replica-set discovery.
        // The replica set member is advertised as "localhost:27017" (container-internal),
        // but we reach it via the mapped host port. DirectConnection avoids re-resolution.
        var settings = MongoClientSettings.FromConnectionString(ConnectionString);
        settings.DirectConnection = true;
        settings.ServerSelectionTimeout = TimeSpan.FromSeconds(30);
        _client = new MongoClient(settings);

        // Initialize the replica set with the container's internal listening address.
        // Must use the internal port (27017) here — that is how the member advertises itself.
        var admin = _client.GetDatabase("admin");
        await admin.RunCommandAsync<BsonDocument>(
            new BsonDocument("replSetInitiate",
                new BsonDocument
                {
                    { "_id", "rs0" },
                    {
                        "members", new BsonArray
                        {
                            new BsonDocument { { "_id", 0 }, { "host", "localhost:27017" } }
                        }
                    }
                }));

        await WaitForPrimaryAsync();

        // After PRIMARY is elected, verify the node actually accepts writes.
        // There is a brief window where replSetGetStatus reports PRIMARY but the node
        // still rejects writes with MongoNotPrimaryException.
        await WaitForWriteReadinessAsync();
    }

    /// <summary>
    /// Creates a unique database name and registers it for cleanup in DisposeAsync.
    /// Every test method should call this to get an isolated namespace.
    /// </summary>
    public string CreateUniqueDatabase()
    {
        var name = $"test_{Guid.NewGuid():N}";
        _createdDatabases.Add(name);
        return name;
    }

    public async Task DisposeAsync()
    {
        // Best-effort cleanup of test databases
        foreach (var db in _createdDatabases)
        {
            try { await _client.DropDatabaseAsync(db); }
            catch { /* ignore cleanup errors */ }
        }

        await _container.DisposeAsync();
    }

    // ── private helpers ──────────────────────────────────────────────────────────

    private async Task WaitForWriteReadinessAsync(CancellationToken ct = default)
    {
        var testDb = _client.GetDatabase("__write_readiness_probe");
        var testCol = testDb.GetCollection<BsonDocument>("probe");

        for (var attempt = 0; attempt < 30; attempt++)
        {
            try
            {
                await testCol.InsertOneAsync(new BsonDocument("ts", DateTime.UtcNow), cancellationToken: ct);
                await _client.DropDatabaseAsync("__write_readiness_probe", ct);
                return;
            }
            catch
            {
                await Task.Delay(500, ct);
            }
        }

        throw new TimeoutException(
            "MongoDB node became PRIMARY but still rejects writes after 15 seconds.");
    }

    private async Task WaitForPrimaryAsync(CancellationToken ct = default)
    {
        var admin = _client.GetDatabase("admin");

        for (var attempt = 0; attempt < 60; attempt++)
        {
            try
            {
                var status = await admin.RunCommandAsync<BsonDocument>(
                    new BsonDocument("replSetGetStatus", 1), cancellationToken: ct);

                if (status.TryGetValue("members", out var membersValue))
                {
                    var hasPrimary = membersValue.AsBsonArray
                        .Any(m => m["stateStr"].AsString == "PRIMARY");

                    if (hasPrimary) return;
                }
            }
            catch
            {
                // Not ready yet — swallow and retry
            }

            await Task.Delay(1_000, ct);
        }

        throw new TimeoutException(
            "MongoDB replica set did not elect a PRIMARY within 60 seconds.");
    }
}
