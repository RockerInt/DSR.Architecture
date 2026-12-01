using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Dsr.Architecture.Infrastructure.Caching.Tests.Infrastructure;
using Dsr.Architecture.Infrastructure.Caching.Resilience;
using Dsr.Architecture.Persistence.Abstractions;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Infrastructure.Caching.Tests.Conformance;

/// <summary>All caching repros in ONE class: each test owns its CountingSourceState (instance-scoped).</summary>
public sealed class CachingReproTests(RedisFixture redis, ITestOutputHelper output) : IClassFixture<RedisFixture>
{
    private static Item I(string c, int q) => new() { Id = Guid.NewGuid(), CustomerId = c, Qty = q };
    private string Inst() => $"h{Guid.NewGuid():N}_";

    // REL-019 (C1/H1): distinct queries must not share cache keys.
    [Fact, Trait("KnownDefect", "REL-019"), Trait("Category", "Conformance")]
    public async Task Cache_DistinctCustomers_DoNotShareEntries()
    {
        var items = new CountingSourceState<Item>(); var customers = new CountingSourceState<Customer>();
        items.Reset([I("A", 1), I("A", 2), I("B", 3)]);
        await using var sp = CachingHarness.Build(redis.ConnectionString, instance: Inst(), items: items, customers: customers);
        var a = await CachingHarness.ListAsync(sp, new ItemsByCustomer("A"));
        var b = await CachingHarness.ListAsync(sp, new ItemsByCustomer("B"));
        output.WriteLine($"[observed] A={CachingHarness.Describe(a)} [{string.Join(",", a.Value?.Select(x => x.CustomerId) ?? [])}] B={CachingHarness.Describe(b)} [{string.Join(",", b.Value?.Select(x => x.CustomerId) ?? [])}] innerListCalls={items.ListCalls}");
        b.IsSuccess.Should().BeTrue();
        b.Value!.Should().OnlyContain(x => x.CustomerId == "B", "Contract: customer B never receives customer A's cached data");
    }

    // REL-020 (C2): Count/Any never answered without a source.
    [Fact, Trait("KnownDefect", "REL-020"), Trait("Category", "Conformance")]
    public async Task Cache_CountAndAny_QuerySourceOnMiss()
    {
        var items = new CountingSourceState<Item>(); var customers = new CountingSourceState<Customer>();
        items.Reset([I("A", 1), I("A", 2), I("B", 3)]);
        await using var sp = CachingHarness.Build(redis.ConnectionString, instance: Inst(), items: items, customers: customers);
        using var scope = sp.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IReadRepository<Guid, Item>>();
        var count = await repo.CountAsync(new AllItems());
        var any = await repo.AnyAsync(new AllItems());
        output.WriteLine($"[observed] Count={CachingHarness.Describe(count)}:{count.Value} Any={CachingHarness.Describe(any)}:{any.Value} innerCount={items.CountCalls} innerAny={items.AnyCalls}");
        count.Value.Should().Be(3);
        any.Value.Should().BeTrue();
    }

    // REL-021 (C3): concurrent misses coalesced.
    [Fact, Trait("KnownDefect", "REL-021"), Trait("Category", "Conformance")]
    public async Task Cache_50ConcurrentMisses_HitSourceOnce()
    {
        var items = new CountingSourceState<Item>(); var customers = new CountingSourceState<Customer>();
        items.Reset([I("A", 1)]);
        items.Delay = TimeSpan.FromMilliseconds(200);
        await using var sp = CachingHarness.Build(redis.ConnectionString, instance: Inst(), items: items, customers: customers);
        var results = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => CachingHarness.ListAsync(sp, new AllItems())));
        output.WriteLine($"[observed] successes={results.Count(r => r.IsSuccess)}/50 innerListCalls={items.ListCalls}");
        items.ListCalls.Should().Be(1, "Contract (proposed ADR-REL cache): concurrent misses for one key are coalesced");
    }

    // REL-022 (C6): AggregateRoot<T> types can be read through the cache, and a serialization problem does not trip the shared breaker.
    [Fact, Trait("KnownDefect", "REL-022"), Trait("Category", "Conformance")]
    public async Task Cache_AggregateRootType_ReadSucceeds_AndDoesNotDisableOtherCaches()
    {
        var items = new CountingSourceState<Item>(); var customers = new CountingSourceState<Customer>();
        customers.Reset([new Customer(Guid.NewGuid(), "c1")]);
        items.Reset([I("A", 1)]);
        await using var sp = CachingHarness.Build(redis.ConnectionString, instance: Inst(), items: items, customers: customers);
        var first = await CachingHarness.ListAsync(sp, new AllCustomers());
        output.WriteLine($"[observed] Customer#1={CachingHarness.Describe(first)} innerCustomerCalls={customers.ListCalls}");
        for (var i = 0; i < 6; i++) await CachingHarness.ListAsync(sp, new AllCustomers());
        var state = sp.GetRequiredService<ICacheResiliencePolicy>().GetCircuitState();
        var item = await CachingHarness.ListAsync(sp, new AllItems());
        output.WriteLine($"[observed] after 7 Customer reads: breaker={state} innerCustomerCalls={customers.ListCalls}; Item read={CachingHarness.Describe(item)} innerItemCalls={items.ListCalls}");
        first.IsSuccess.Should().BeTrue("Contract: a successful source read is never turned into a failure by the cache");
        item.IsSuccess.Should().BeTrue("Contract: one entry's serialization error does not disable unrelated cached reads");
    }

    // REL-023 (C4): Redis down -> reads fall back to the source; recovery is prompt.
    [Fact, Trait("KnownDefect", "REL-023"), Trait("Category", "Conformance")]
    public async Task Cache_RedisDown_FallsBackToSource_AndRecovers()
    {
        var items = new CountingSourceState<Item>(); var customers = new CountingSourceState<Customer>();
        items.Reset([I("A", 1)]);
        await using var sp = CachingHarness.Build(redis.ConnectionString, o => o.ResilienceOptions.CircuitBreakDuration = TimeSpan.FromSeconds(10), Inst(), items, customers);
        (await CachingHarness.ListAsync(sp, new AllItems())).IsSuccess.Should().BeTrue("warm-up with Redis healthy");
        await redis.Container.PauseAsync();
        var down = new List<string>();
        try
        {
            for (var i = 0; i < 6; i++)
            {
                var r = await CachingHarness.ListAsync(sp, new ItemsByCustomer("A"));
                down.Add(CachingHarness.Describe(r));
            }
        }
        finally { await redis.Container.UnpauseAsync(); }
        var state = sp.GetRequiredService<ICacheResiliencePolicy>().GetCircuitState();
        var callsBefore = items.ListCalls;
        var afterRecovery = await CachingHarness.ListAsync(sp, new ItemsByCustomer("A"));
        output.WriteLine($"[observed] while down: [{string.Join(" | ", down)}] breaker={state}");
        output.WriteLine($"[observed] immediately after unpause: {CachingHarness.Describe(afterRecovery)} innerCallsDelta={items.ListCalls - callsBefore}");
        down.Should().AllBe("Success", "Contract (proposed ADR-REL cache failure mode): fail-open to the source when Redis is unavailable");
        afterRecovery.IsSuccess.Should().BeTrue();
    }

    // REL-024 (C5): pattern invalidation crosses instances.
    [Fact, Trait("KnownDefect", "REL-024"), Trait("Category", "Conformance")]
    public async Task Cache_PatternInvalidation_ReachesOtherInstance()
    {
        var items = new CountingSourceState<Item>(); var customers = new CountingSourceState<Customer>();
        items.Reset([I("A", 1)]);
        void Opts(Dsr.Architecture.Infrastructure.Caching.CachingInfrastructureOptions o) { o.EnableDistributedInvalidation = true; o.VersionOptions.UseDistributedVersion = true; }
        var shared = Inst();
        await using var a = CachingHarness.Build(redis.ConnectionString, Opts, shared, items, customers);
        await using var b = CachingHarness.Build(redis.ConnectionString, Opts, shared, items, customers);
        foreach (var hs in a.GetServices<IHostedService>().Concat(b.GetServices<IHostedService>())) await hs.StartAsync(default);
        await CachingHarness.ListAsync(a, new AllItems());
        await CachingHarness.ListAsync(b, new AllItems());
        var callsAfterWarm = items.ListCalls;
        lock (items.Data) items.Data.Add(I("A", 2));
        await a.GetRequiredService<ICacheService>().InvalidateByPatternAsync("*");
        // Propagation window (K.2.15 bounded polling instead of a fixed 1s delay): re-read through instance B until it sees
        // the invalidation (2 items) or the window elapses; the assertion below is unchanged.
        var rb = await CachingHarness.ListAsync(b, new AllItems());
        await CachingHarness.WaitAsync(async () => { rb = await CachingHarness.ListAsync(b, new AllItems()); return rb.Value?.Count() == 2; }, TimeSpan.FromSeconds(1), output, "instance B observes A's pattern invalidation");
        var va = a.GetRequiredService<ICacheVersionProvider>().CurrentVersion;
        var vb = b.GetRequiredService<ICacheVersionProvider>().CurrentVersion;
        output.WriteLine($"[observed] warmCalls={callsAfterWarm} B after A's pattern invalidation: count={rb.Value?.Count()} innerCallsDelta={items.ListCalls - callsAfterWarm} versionA={va} versionB={vb}");
        foreach (var hs in a.GetServices<IHostedService>().Concat(b.GetServices<IHostedService>())) await hs.StopAsync(default);
        rb.Value!.Should().HaveCount(2, "Contract: pattern invalidation on one instance invalidates every instance");
    }
}
