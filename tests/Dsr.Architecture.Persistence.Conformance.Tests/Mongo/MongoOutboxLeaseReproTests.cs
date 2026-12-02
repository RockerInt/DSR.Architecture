using System.Security.Cryptography;
using System.Text;
using Dsr.Architecture.Infrastructure.Persistence.Mongo;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Outbox;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Mongo;

/// <summary>
/// REL-070 repro on a MongoDB replica set: a dispatcher claims a batch and abandons it (simulated crash, no Mark* call);
/// a second dispatcher must eventually be able to claim those messages. Imported from the deep-review harness XCHK-B B10
/// (commit 8149ea4). The register has no explicit Expected line; the assertion is the inverse of the Observed line.
/// </summary>
public sealed class MongoOutboxLeaseReproTests(MongoFixture mongo, ITestOutputHelper output) : IClassFixture<MongoFixture>
{
    private const int MessageCount = 3;
    private static readonly TimeSpan PollTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    // K.2.5 with K.2.1: unique database per test method, named deterministically from the test name.
    private static string DatabaseName(string test) =>
        "h_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(test)))[..24].ToLowerInvariant();

    private ServiceProvider Build(string database)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddMongoPersistence<HarnessMongoContext>(o => { o.ConnectionString = mongo.ConnectionString; o.Database = database; });
        // WORKAROUND REL-001 / REL-042: AddMongoPersistenceWithOutbox does not compose a valid container, so the repository is
        // registered directly on top of the public AddMongoPersistence registration.
        services.AddScoped<IOutboxRepository, MongoOutboxRepository<HarnessMongoContext>>();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    // REL-070 (inverse of Observed: abandoned in-progress messages are eventually reclaimable).
    [Fact, Trait("KnownDefect", "REL-070")]
    public async Task MongoOutbox_AbandonedBatch_BecomesClaimableBySecondDispatcher()
    {
        using var provider = Build(DatabaseName(nameof(MongoOutbox_AbandonedBatch_BecomesClaimableBySecondDispatcher)));

        using (var first = provider.CreateScope())
        {
            var outbox = first.ServiceProvider.GetRequiredService<IOutboxRepository>();
            for (var i = 0; i < MessageCount; i++)
            {
                var added = await outbox.AddAsync(new OutboxMessage { MessageType = "T", Payload = "{}" });
                added.IsSuccess.Should().BeTrue("seeding the outbox");
            }

            var claimed = await outbox.GetPendingAsync(10);
            claimed.IsSuccess.Should().BeTrue();
            claimed.Value!.Should().HaveCount(MessageCount, "dispatcher A claims the whole batch, then crashes without a Mark* call");
        }

        var reclaimed = 0;
        using var pollCancellation = new CancellationTokenSource(PollTimeout + PollTimeout);
        using var second = provider.CreateScope();
        var secondOutbox = second.ServiceProvider.GetRequiredService<IOutboxRepository>();
        var started = TimeProvider.System.GetTimestamp();
        while (reclaimed == 0 && TimeProvider.System.GetElapsedTime(started) < PollTimeout)
        {
            var again = await secondOutbox.GetPendingAsync(10);
            again.IsSuccess.Should().BeTrue();
            reclaimed = again.Value!.Count;
            if (reclaimed == 0)
                await Task.Delay(PollInterval, pollCancellation.Token);
        }

        output.WriteLine($"[observed] dispatcher B reclaimed {reclaimed} of {MessageCount} abandoned messages within {PollTimeout.TotalSeconds:F0}s (polled every {PollInterval.TotalMilliseconds:F0}ms)");
        reclaimed.Should().Be(MessageCount, $"Contract: messages left InProgress by a crashed dispatcher are not stranded (bounded poll {PollTimeout.TotalSeconds:F0}s)");
    }
}
