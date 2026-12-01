using Dsr.Architecture.Infrastructure.Persistence.Mongo;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Outbox;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Composition;

/// <summary>
/// REL-042 registration repro (IOutboxMessageHandler part), descriptor level. A container-level repro is masked by REL-001:
/// AddMongoPersistenceWithOutbox calls AddUnifiedMongoPersistence, so ValidateOnBuild=true fails on the open-generic arity
/// first, and relaxing validation is forbidden here (a2). The captive IndexInitializer part (ValidateScopes) cannot be isolated
/// from REL-001 and is not asserted. Nothing is built or contacted.
/// </summary>
// K.5.4 note: the connection string targets the unreachable 127.0.0.1:1 and is never connected; no secret.
public sealed class MongoOutboxCompositionReproTests(ITestOutputHelper output)
{
    // REL-042: IOutboxMessageHandler has no implementation (Outbox/OutboxDispatcher.cs:59,156).
    [Fact, Trait("KnownDefect", "REL-042")]
    public void Mongo_AddMongoPersistenceWithOutbox_RegistersOutboxMessageHandler()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddMongoPersistenceWithOutbox<HarnessMongoContext>(o => { o.ConnectionString = "mongodb://127.0.0.1:1"; o.Database = "x"; });

        var registered = services.Any(d => d.ServiceType == typeof(IOutboxMessageHandler));
        output.WriteLine($"[observed] IOutboxMessageHandler registered = {registered}; OutboxDispatcher registered = {services.Any(d => d.ServiceType == typeof(OutboxDispatcher))}");

        registered.Should().BeTrue("Contract: the outbox registration composes the IOutboxMessageHandler the dispatcher requires");
    }
}
