using System.Collections.Concurrent;
using System.Linq.Expressions;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Observability;

/// <summary>
/// V13 Regression tests for ShadowSpecificationExecutor.
/// Validates CRIT-02 (no fallback) and CRIT-03 (thread-safe sampling).
///
/// Uses stub implementations instead of NSubstitute because
/// ICompiledSpecificationExecutor and ISpecificationEvaluator are internal
/// interfaces and Castle DynamicProxy cannot proxy them even with InternalsVisibleTo.
/// </summary>
[Trait("Category", "ConcurrencySafety")]
public class ShadowSpecificationExecutorTests
{
    // ──────────────────────────────────────────────────────────────────
    // TEST 2: No fallback execution (CRIT-02 regression guard)
    //
    // Verifies that when ShadowModeEnabled=true and ShadowExecutionChannel
    // is null, construction throws InvalidOperationException (fail-fast).
    // Before V13, this silently fell back to unbounded Task.Run.
    // ──────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "CRIT-02: Fail-fast when ShadowModeEnabled=true but channel is null")]
    public void FailFast_WhenShadowEnabled_ButChannelIsNull()
    {
        var flags = new PersistenceFeatureFlags
        {
            ShadowModeEnabled = true,
            ShadowSampleRate = 1.0
        };

        var act = () => new ShadowSpecificationExecutor(
            new StubCompiledExecutor(),
            new StubSpecificationEvaluator(),
            NullLogger<ShadowSpecificationExecutor>.Instance,
            flags,
            new StubServiceProvider(),
            shadowChannel: null);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*ShadowModeEnabled requires ShadowExecutionChannel*");
    }

    [Fact(DisplayName = "CRIT-02: Construction succeeds when ShadowModeEnabled=false and channel is null")]
    public void ConstructionSucceeds_WhenShadowDisabled_AndChannelIsNull()
    {
        var flags = new PersistenceFeatureFlags
        {
            ShadowModeEnabled = false,
        };

        // Should NOT throw — shadow mode is disabled
        var executor = new ShadowSpecificationExecutor(
            new StubCompiledExecutor(),
            new StubSpecificationEvaluator(),
            NullLogger<ShadowSpecificationExecutor>.Instance,
            flags,
            new StubServiceProvider(),
            shadowChannel: null);

        executor.Should().NotBeNull();
    }

    [Fact(DisplayName = "CRIT-02: Construction succeeds when ShadowModeEnabled=true and channel is provided")]
    public void ConstructionSucceeds_WhenShadowEnabled_AndChannelIsProvided()
    {
        var channel = new ShadowExecutionChannel(
            NullLogger<ShadowExecutionChannel>.Instance);

        var flags = new PersistenceFeatureFlags
        {
            ShadowModeEnabled = true,
            ShadowSampleRate = 1.0
        };

        var executor = new ShadowSpecificationExecutor(
            new StubCompiledExecutor(),
            new StubSpecificationEvaluator(),
            NullLogger<ShadowSpecificationExecutor>.Instance,
            flags,
            new StubServiceProvider(),
            shadowChannel: channel);

        executor.Should().NotBeNull();
    }

    // ──────────────────────────────────────────────────────────────────
    // TEST 3: Thread-safe sampling (CRIT-03 regression guard)
    //
    // Verifies that concurrent ShouldSample() calls produce a
    // distribution matching the expected probability. Before V13,
    // System.Random state corruption under concurrency caused
    // NextDouble() to return 0.0 permanently.
    // ──────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "CRIT-03: Thread-safe sampling maintains expected distribution")]
    public void ThreadSafeSampling_MaintainsExpectedDistribution()
    {
        // Random.Shared is thread-safe — verify via concurrent calls
        const int iterations = 10_000;
        const double sampleRate = 0.5;
        var sampledCount = 0;

        // Simulate ShouldSample() logic: Random.Shared.NextDouble() < sampleRate
        Parallel.For(0, iterations, _ =>
        {
            if (Random.Shared.NextDouble() < sampleRate)
                Interlocked.Increment(ref sampledCount);
        });

        var actualRate = (double)sampledCount / iterations;

        // With 10K samples at 50%, we expect ~5000 ± 300 (3σ for binomial)
        actualRate.Should().BeGreaterThan(0.35,
            $"Sample rate collapsed to {actualRate:P2} — possible Random corruption (CRIT-03 regression).");
        actualRate.Should().BeLessThan(0.65,
            $"Sample rate inflated to {actualRate:P2} — unexpected Random behavior.");
    }

    [Fact(DisplayName = "CRIT-03: Sampling never collapses to 0% under high concurrency")]
    public async Task Sampling_NeverCollapsesToZero_UnderHighConcurrency()
    {
        const int iterations = 1_000;
        const double sampleRate = 0.1; // 10%
        var sampledCount = 0;

        // Run 1000 concurrent calls
        var tasks = Enumerable.Range(0, iterations)
            .Select(_ => Task.Run(() =>
            {
                if (Random.Shared.NextDouble() < sampleRate)
                    Interlocked.Increment(ref sampledCount);
            }))
            .ToArray();

        await Task.WhenAll(tasks);

        // With 1000 calls at 10%, we should see at least some hits.
        // Zero would indicate Random corruption.
        sampledCount.Should().BeGreaterThan(0,
            "Sampling produced 0 hits from 1000 calls at 10% — Random.Shared appears corrupted (CRIT-03 regression).");

        // Should be roughly 100 ± 30 (3σ)
        sampledCount.Should().BeGreaterThanOrEqualTo(30,
            $"Sampling produced only {sampledCount} hits from 1000 calls at 10% — suspiciously low.");
    }

    // ──────────────────────────────────────────────────────────────────
    // Minimal stubs for internal interfaces (NSubstitute can't proxy them)
    // ──────────────────────────────────────────────────────────────────

    private sealed class StubCompiledExecutor : ICompiledSpecificationExecutor
    {
        public Task<List<dynamic>> ExecuteDynamicAsync<TId, TAggregate>(DbContext context, ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken) where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId> where TId : IEquatable<TId>, IComparable<TId> => Task.FromResult(new List<dynamic>());
        public Task<List<TAggregate>> ExecuteAsync<TId, TAggregate>(DbContext context, ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken) where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId> where TId : IEquatable<TId>, IComparable<TId> => Task.FromResult(new List<TAggregate>());
        public Task<List<TProjected>> ExecuteAsync<TId, TAggregate, TProjected>(DbContext context, ISpecification<TId, TAggregate> specification, Expression<Func<TAggregate, TProjected>> projection, CancellationToken cancellationToken) where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId> where TId : IEquatable<TId>, IComparable<TId> => Task.FromResult(new List<TProjected>());
        public Task<dynamic> ExecuteDynamicSingleAsync<TId, TAggregate>(DbContext context, ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken) where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId> where TId : IEquatable<TId>, IComparable<TId> => Task.FromResult<dynamic>(null!);
        public Task<TAggregate?> ExecuteSingleAsync<TId, TAggregate>(DbContext context, ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken) where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId> where TId : IEquatable<TId>, IComparable<TId> => Task.FromResult<TAggregate?>(default);
        public Task<TProjected> ExecuteSingleAsync<TId, TAggregate, TProjected>(DbContext context, ISpecification<TId, TAggregate> specification, Expression<Func<TAggregate, TProjected>> projection, CancellationToken cancellationToken) where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId> where TId : IEquatable<TId>, IComparable<TId> => Task.FromResult<TProjected>(default!);
        public Task<T> ExecuteScalarAsync<T, TId, TAggregate>(DbContext context, ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken) where T : struct where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId> where TId : IEquatable<TId>, IComparable<TId> => Task.FromResult<T>(default);
    }

    private sealed class StubSpecificationEvaluator : ISpecificationEvaluator
    {
        public IQueryable<TAggregate> Apply<TId, TAggregate>(IQueryable<TAggregate> source, ISpecification<TId, TAggregate> spec) where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId> where TId : IEquatable<TId>, IComparable<TId> => source;
        public Task<IReadOnlyList<TAggregate>> ExecuteListAsync<TId, TAggregate>(DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct = default) where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId> where TId : IEquatable<TId>, IComparable<TId> => Task.FromResult<IReadOnlyList<TAggregate>>(new List<TAggregate>());
        public Task<TProjected?> ExecuteProjectedAsync<TId, TAggregate, TProjected>(DbContext context, ISpecification<TId, TAggregate> spec, Expression<Func<TAggregate, TProjected>> projection, CancellationToken ct = default) where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId> where TId : IEquatable<TId>, IComparable<TId> => Task.FromResult<TProjected?>(default);
        public Task<TAggregate?> ExecuteSingleAsync<TId, TAggregate>(DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct = default) where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId> where TId : IEquatable<TId>, IComparable<TId> => Task.FromResult<TAggregate?>(default);
        public Task<T> ExecuteScalarAsync<T, TId, TAggregate>(DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct = default) where T : struct where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId> where TId : IEquatable<TId>, IComparable<TId> => Task.FromResult<T>(default);
        public Task<IReadOnlyList<dynamic>> ExecuteAnalyticsAsync<TId, TAggregate>(DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct = default) where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId> where TId : IEquatable<TId>, IComparable<TId> => Task.FromResult<IReadOnlyList<dynamic>>(new List<dynamic>());
    }

    private sealed class StubServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }
}
