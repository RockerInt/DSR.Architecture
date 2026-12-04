using BenchmarkDotNet.Attributes;
using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Dsr.Architecture.Application;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Benchmarks;

/// <summary>
/// Sends one command and one query through <see cref="IUseCaseDispatcher"/> and the
/// eight default behaviors registered by <c>AddDsrApplication</c>, with in-memory seams.
/// Each Send runs in its own scope, as a request would. The same scenario (types, seams,
/// scope per Send) ran against the previous dispatcher on the parent commit to produce the baseline.
/// </summary>
[MemoryDiagnoser]
public class UseCaseDispatchBenchmarks
{
    private ServiceProvider _provider = null!;
    private readonly BenchCommand _command = new("bench-key");
    private readonly BenchQuery _query = new();

    [GlobalSetup]
    public void Setup()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IUseCaseMetrics, NoOpMetrics>();
        services.AddSingleton<IIdempotencyStore, InMemoryIdempotencyStore>();
        services.AddScoped<ITransactionalUnitOfWork, InlineUnitOfWork>();
        services.AddScoped<IDomainEventCollector, InMemoryEventCollector>();
        services.AddScoped<Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher, NoOpEventDispatcher>();
        services.AddScoped<IUseCaseAuthorizer<BenchCommand>, AllowAuthorizer<BenchCommand>>();
        services.AddScoped<IUseCaseAuthorizer<BenchQuery>, AllowAuthorizer<BenchQuery>>();

        services.AddDsrApplication(new ConfigurationBuilder().Build(), typeof(UseCaseDispatchBenchmarks).Assembly);
        _provider = services.BuildServiceProvider();
    }

    [GlobalCleanup]
    public void Cleanup() => _provider.Dispose();

    [Benchmark]
    public async Task<Outcome<string>> SendCommand()
    {
        using var scope = _provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>()
            .SendAsync(_command).ConfigureAwait(false);
    }

    [Benchmark]
    public async Task<Outcome<string>> SendQuery()
    {
        using var scope = _provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>()
            .SendAsync(_query).ConfigureAwait(false);
    }
}

public sealed record BenchCommand(string IdempotencyKey) : ICommand<Outcome<string>>, IIdempotentCommand;

public sealed record BenchQuery : IQuery<Outcome<string>>;

public sealed class BenchCommandHandler(IDomainEventCollector collector)
    : IUseCaseHandler<BenchCommand, Outcome<string>>
{
    public Task<Outcome<string>> HandleAsync(BenchCommand useCase, CancellationToken cancellationToken)
    {
        collector.Collect(new BenchDomainEvent(new EventMetadata(Guid.Empty, null)));
        return Task.FromResult(Outcome<string>.Success("handled"));
    }
}

public sealed class BenchQueryHandler : IUseCaseHandler<BenchQuery, Outcome<string>>
{
    public Task<Outcome<string>> HandleAsync(BenchQuery useCase, CancellationToken cancellationToken) =>
        Task.FromResult(Outcome<string>.Success("handled"));
}

public sealed record BenchDomainEvent(EventMetadata Metadata) : DomainEvent(Metadata);

public sealed class BenchCommandValidator : AbstractValidator<BenchCommand>;

public sealed class BenchQueryValidator : AbstractValidator<BenchQuery>;

public sealed class AllowAuthorizer<T> : IUseCaseAuthorizer<T>
{
    public Task<Outcome> AuthorizeAsync(T request, CancellationToken cancellationToken) =>
        Task.FromResult(Outcome.Success());
}

public sealed class NoOpMetrics : IUseCaseMetrics
{
    public void RecordExecution(string useCaseName, IResult result, long elapsedMilliseconds)
    {
    }
}

public sealed class InMemoryIdempotencyStore : IIdempotencyStore
{
    public Task<IIdempotencyReservation> TryBeginAsync(
        string key, TimeSpan? ttl, CancellationToken cancellationToken = default) =>
        Task.FromResult<IIdempotencyReservation>(new OwnerReservation(key));

    private sealed class OwnerReservation(string key) : IIdempotencyReservation
    {
        public string Key { get; } = key;
        public bool IsOwner => true;
        public IResult? Existing => null;
        public Task CompleteAsync(IResult result, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

public sealed class InlineUnitOfWork : ITransactionalUnitOfWork
{
    public Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default) =>
        operation(cancellationToken);

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);

    public void Dispose()
    {
    }
}

public sealed class InMemoryEventCollector : IDomainEventCollector
{
    private readonly List<IDomainEvent> _pending = [];

    public IReadOnlyCollection<IDomainEvent> Pending => _pending;
    public void Collect(IDomainEvent domainEvent) => _pending.Add(domainEvent);
    public void Clear() => _pending.Clear();
}

public sealed class NoOpEventDispatcher : Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher
{
    public Task DispatchAsync(IReadOnlyCollection<IDomainEvent> events, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
