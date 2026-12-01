using System.Linq.Expressions;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Entities;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Caching;
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Dsr.Architecture.Infrastructure.Caching.Integration;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.Redis;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Infrastructure.Caching.Tests.Infrastructure;

public sealed class RedisFixture : IAsyncLifetime
{
    public const string Image = "redis:7.4.1-alpine";
    public RedisContainer Container { get; } = new RedisBuilder().WithImage(Image).Build();
    public string ConnectionString => Container.GetConnectionString();
    public Task InitializeAsync() => Container.StartAsync();
    public Task DisposeAsync() => Container.DisposeAsync().AsTask();
}

/// <summary>Plain aggregate (NOT AggregateRoot&lt;T&gt;) so C1–C5 are isolated from the C6 serialization defect.</summary>
internal sealed class Item : IAggregateRoot<Guid>
{
    public Guid Id { get; set; }
    object? IEntity.Id { get => Id; set => Id = (Guid)value!; }
    public string CustomerId { get; set; } = string.Empty;
    public int Qty { get; set; }
    public bool Enable { get; set; } = true;
    // Fixed timestamp instead of DateTime.UtcNow (K.5.2); the value is never asserted.
    public DateTime CreateDate { get; set; } = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public DateTime? ModifyDate { get; set; }
    public int Version { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyCollection<IDomainEvent> DomainEvents => [];
    public void ClearDomainEvents() { }
}

/// <summary>Framework aggregate base — used for C6.</summary>
internal sealed class Customer : AggregateRoot<Guid>
{
    public Customer() : base(Guid.Empty) { }
    public Customer(Guid id, string name) : base(id) => Name = name;
    public string Name { get; set; } = string.Empty;
}

internal sealed class ItemsByCustomer : CacheableSpecification<Guid, Item>
{
    public ItemsByCustomer(string customerId) => Where(x => x.CustomerId == customerId);
}

internal sealed class AllItems : CacheableSpecification<Guid, Item> { }

internal sealed class AllCustomers : CacheableSpecification<Guid, Customer> { }

/// <summary>
/// Per-test state of <see cref="CountingSource{T}"/> (instance-scoped, K.2.6). The source is registered scoped (a new instance
/// per scope), so data, counters and latency live here; the test creates the state and passes it to <see cref="CachingHarness.Build"/>.
/// </summary>
internal sealed class CountingSourceState<T> where T : class, IAggregateRoot<Guid>
{
    public List<T> Data { get; } = [];
    public int ListCalls, CountCalls, AnyCalls, GetByIdCalls;
    public TimeSpan Delay = TimeSpan.Zero;
    public void Reset(IEnumerable<T> data) { lock (Data) { Data.Clear(); Data.AddRange(data); } ListCalls = CountCalls = AnyCalls = GetByIdCalls = 0; Delay = TimeSpan.Zero; }
}

/// <summary>
/// WORKAROUND REL-019..REL-024 (removed by the FeatureSpecs fixing those REL IDs): counting in-process source standing in for
/// the persistence provider behind the caching decorator. Filters by compiling the spec criteria (the source is NOT the SUT).
/// Data, counters and latency live in the per-test <see cref="CountingSourceState{T}"/> injected by the harness.
/// Used only by the quarantined repros (a2); the Control must not use it.
/// </summary>
internal sealed class CountingSource<T>(CountingSourceState<T> state) : IReadRepository<Guid, T> where T : class, IAggregateRoot<Guid>
{
    private IEnumerable<T> Filter(ISpecification<Guid, T> s) { lock (state.Data) return s.Criteria is null ? state.Data.ToList() : state.Data.Where(s.Criteria.Compile()).ToList(); }

    public async Task<Outcome<IEnumerable<T>>> ListAsync(ISpecification<Guid, T> specification, CancellationToken cancellationToken = default)
    { Interlocked.Increment(ref state.ListCalls); if (state.Delay > TimeSpan.Zero) await Task.Delay(state.Delay, cancellationToken) /* simulated source latency (REL-021 repro), not synchronization */; return Outcome<IEnumerable<T>>.Success(Filter(specification)); }
    public Task<Outcome<IEnumerable<TProjected>>> ListAsync<TProjected>(ISpecification<Guid, T> specification, Expression<Func<T, TProjected>> projection, CancellationToken cancellationToken = default)
        => Task.FromResult(Outcome<IEnumerable<TProjected>>.Success(Filter(specification).Select(projection.Compile()).ToList()));
    public Task<Outcome<IEnumerable<dynamic>>> ListDynamicAsync(ISpecification<Guid, T> specification, CancellationToken cancellationToken = default)
        => Task.FromResult(Outcome<IEnumerable<dynamic>>.Success(Filter(specification).Cast<dynamic>().ToList()));
    public Task<Outcome<T>> GetAsync(ISpecification<Guid, T> specification, CancellationToken cancellationToken = default)
        => Task.FromResult(Outcome<T>.Success(Filter(specification).First()));
    public Task<Outcome<T>> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    { Interlocked.Increment(ref state.GetByIdCalls); lock (state.Data) return Task.FromResult(Outcome<T>.Success(state.Data.First(d => d.Id == id))); }
    public Task<Outcome<TS>> GetScalarAsync<TS>(ISpecification<Guid, T> specification, CancellationToken cancellationToken = default) where TS : struct
        => Task.FromResult(Outcome<TS>.Success(default));
    public Task<Outcome<bool>> AnyAsync(ISpecification<Guid, T> specification, CancellationToken cancellationToken = default)
    { Interlocked.Increment(ref state.AnyCalls); return Task.FromResult(Outcome<bool>.Success(Filter(specification).Any())); }
    public Task<Outcome<int>> CountAsync(ISpecification<Guid, T> specification, CancellationToken cancellationToken = default)
    { Interlocked.Increment(ref state.CountCalls); return Task.FromResult(Outcome<int>.Success(Filter(specification).Count())); }
}

internal static class CachingHarness
{
    /// <summary>Consumer composition: AddCachingInfrastructure + closed IReadRepository + AddCachedReadRepository.</summary>
    public static ServiceProvider Build(string redis, Action<CachingInfrastructureOptions>? tweak = null, string instance = "h_",
        CountingSourceState<Item>? items = null, CountingSourceState<Customer>? customers = null)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddCachingInfrastructure(o =>
        {
            o.RedisConnectionString = redis;
            o.InstanceName = instance;
            o.VersionOptions.Source = Dsr.Architecture.Infrastructure.Caching.Abstractions.VersionSource.Manual;
            o.VersionOptions.ManualVersion = "1.0";
            tweak?.Invoke(o);
        });
        // WORKAROUND REL-019..024: CountingSource is the closed IReadRepository the cache decorator wraps; its per-test state is injected.
        services.AddSingleton(items ?? new CountingSourceState<Item>());
        services.AddSingleton(customers ?? new CountingSourceState<Customer>());
        services.AddScoped<IReadRepository<Guid, Item>, CountingSource<Item>>();
        services.AddScoped<IReadRepository<Guid, Customer>, CountingSource<Customer>>();
        services.AddCachedReadRepository<Guid, Item>();
        services.AddCachedReadRepository<Guid, Customer>();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public static async Task<Outcome<IEnumerable<T>>> ListAsync<T>(ServiceProvider sp, ISpecification<Guid, T> spec) where T : class, IAggregateRoot<Guid>
    {
        using var scope = sp.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IReadRepository<Guid, T>>().ListAsync(spec);
    }

    public static string Describe<T>(Outcome<T> o)
        => o.IsSuccess ? "Success" : $"Failure(Errors={(o.Errors is null ? "null" : o.Errors.Count.ToString())}{(o.Errors is { Count: > 0 } ? ": " + o.Errors[0].Code + "/" + o.Errors[0].Category + " " + o.Errors[0].Message : "")})";

    /// <summary>Bounded polling (K.2.15) with a diagnostic message on timeout; returns whether the condition held.</summary>
    public static async Task<bool> WaitAsync(Func<Task<bool>> cond, TimeSpan timeout, ITestOutputHelper output, string description)
    {
        var interval = TimeSpan.FromMilliseconds(100);
        var started = TimeProvider.System.GetTimestamp();
        while (TimeProvider.System.GetElapsedTime(started) < timeout)
        {
            if (await cond()) return true;
            await Task.Delay(interval);
        }
        output.WriteLine($"[wait timeout] '{description}' not satisfied within {timeout.TotalMilliseconds:F0}ms (polled every {interval.TotalMilliseconds:F0}ms)");
        return false;
    }
}
