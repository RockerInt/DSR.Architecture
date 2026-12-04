using System.Collections.Concurrent;
using Dsr.Architecture.Application;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Infrastructure.EDA.Idempotency;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using Dsr.Architecture.Result.Paging;
using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;

/// <summary>
/// Shared in-process composition for the Application pipeline repros (FS-REL-01c): the real
/// <c>AddDsrApplication</c> registration over the real <see cref="OutcomeIdempotencyStore"/>, with the consumer seams the
/// framework does not ship. Validation is on (<c>ValidateOnBuild</c>, <c>ValidateScopes</c>). The
/// <see cref="ITransactionalUnitOfWork"/> stand-in mocks persistence, not domain; it is not evidence of provider semantics.
/// All state is per provider instance (probe), never static (K.2.6).
/// </summary>
internal static class ApplicationPipelineHarness
{
    public static ServiceProvider Build(
        IReadOnlyDictionary<string, string?>? configuration = null,
        Action<IServiceCollection>? extra = null,
        bool withUnitOfWork = true,
        bool withIdempotencyStore = true)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var config = new ConfigurationBuilder().AddInMemoryCollection(configuration ?? new Dictionary<string, string?>()).Build();
        // Scans this test assembly for the handlers and validators declared below.
        services.AddDsrApplication(config, typeof(ApplicationPipelineHarness).Assembly);

        // WORKAROUND REL-037: no provider registers ITransactionalUnitOfWork; the consumer supplies a stand-in.
        // The collector and dispatcher seams are likewise consumer-supplied (no framework implementation exists).
        services.AddSingleton<HandlerProbe>();
        services.AddScoped<IDomainEventCollector, StubDomainEventCollector>();
        services.AddScoped<Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher, NoOpDomainEventDispatcher>();
        if (withUnitOfWork)
            services.AddScoped<ITransactionalUnitOfWork, InProcessUnitOfWork>();
        if (withIdempotencyStore)
            services.AddSingleton<IIdempotencyStore, OutcomeIdempotencyStore>();
        extra?.Invoke(services);

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    public static async Task<T> SendAsync<T>(ServiceProvider provider, IUseCase<T> request)
        where T : Dsr.Architecture.Result.IResult
    {
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>().SendAsync(request).ConfigureAwait(false);
    }

    public static string Describe(Dsr.Architecture.Result.IResult result) =>
        $"IsSuccess={result.IsSuccess} Category={result.PrimaryCategory} Errors=[{string.Join(" | ", (result.Errors ?? []).Select(e => $"{e.Code}/{e.Category}/'{e.Message}'"))}]";
}

/// <summary>Per-provider counters of handler executions (DI-registered; replaces the harness's static counters).</summary>
internal sealed class HandlerProbe
{
    private readonly ConcurrentDictionary<string, int> _runs = new();
    private int _commits;

    public int Runs(string name) => _runs.GetValueOrDefault(name);
    public int Increment(string name) => _runs.AddOrUpdate(name, 1, (_, n) => n + 1);
    public int Commits => Volatile.Read(ref _commits);
    public void Commit() => Interlocked.Increment(ref _commits);
}

internal sealed class StubDomainEventCollector : IDomainEventCollector
{
    private readonly List<IDomainEvent> _pending = [];
    public void Collect(IDomainEvent domainEvent) => _pending.Add(domainEvent);
    public IReadOnlyCollection<IDomainEvent> Pending => _pending;
    public void Clear() => _pending.Clear();
}

internal sealed class NoOpDomainEventDispatcher : Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher
{
    public Task DispatchAsync(IReadOnlyCollection<IDomainEvent> events, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

internal sealed class InProcessUnitOfWork(HandlerProbe probe) : ITransactionalUnitOfWork
{
    public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
    {
        await operation(cancellationToken).ConfigureAwait(false);
        probe.Commit();
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
    public void Dispose() { }
}

internal sealed class ConflictEverythingPolicy : IErrorPolicy
{
    public Error HandleException(Exception exception) =>
        new(ErrorCatalog.PersistenceConcurrency, ErrorCategory.Concurrency, "CUSTOM-POLICY", exception);
}

// ---------- requests and handlers (scanned by AddDsrApplication) ----------

internal sealed record FlakyCommand(string IdempotencyKey) : ICommand<Outcome<string>>, IIdempotentCommand;

internal sealed class FlakyCommandHandler(HandlerProbe probe) : IUseCaseHandler<FlakyCommand, Outcome<string>>
{
    // First run fails with a transient Unavailable error, later runs succeed (deterministic injection, K.2.14).
    public Task<Outcome<string>> HandleAsync(FlakyCommand request, CancellationToken cancellationToken)
    {
        var run = probe.Increment(nameof(FlakyCommand));
        return Task.FromResult(run == 1
            ? Outcome<string>.Failure(new Error(ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable, "db down (transient)"))
            : Outcome<string>.Success("ok-run-" + run));
    }
}

internal sealed record CommandA(string IdempotencyKey) : ICommand<Outcome<string>>, IIdempotentCommand;

internal sealed class CommandAHandler(HandlerProbe probe) : IUseCaseHandler<CommandA, Outcome<string>>
{
    public Task<Outcome<string>> HandleAsync(CommandA request, CancellationToken cancellationToken)
    {
        probe.Increment(nameof(CommandA));
        return Task.FromResult(Outcome<string>.Success("A-result"));
    }
}

internal sealed record CommandB(string IdempotencyKey) : ICommand<Outcome<string>>, IIdempotentCommand;

internal sealed class CommandBHandler(HandlerProbe probe) : IUseCaseHandler<CommandB, Outcome<string>>
{
    public Task<Outcome<string>> HandleAsync(CommandB request, CancellationToken cancellationToken)
    {
        probe.Increment(nameof(CommandB));
        return Task.FromResult(Outcome<string>.Success("B-result"));
    }
}

internal sealed record CommandC(string IdempotencyKey) : ICommand<Outcome<int>>, IIdempotentCommand;

internal sealed class CommandCHandler : IUseCaseHandler<CommandC, Outcome<int>>
{
    public Task<Outcome<int>> HandleAsync(CommandC request, CancellationToken cancellationToken) => Task.FromResult(Outcome<int>.Success(42));
}

internal sealed record PagedQuery(int Page) : IQuery<PagedOutcome<int>>;

internal sealed class PagedQueryValidator : AbstractValidator<PagedQuery>
{
    public PagedQueryValidator() => RuleFor(x => x.Page).GreaterThan(0);
}

internal sealed class PagedQueryHandler : IUseCaseHandler<PagedQuery, PagedOutcome<int>>
{
    public Task<PagedOutcome<int>> HandleAsync(PagedQuery request, CancellationToken cancellationToken) =>
        Task.FromResult(PagedOutcome<int>.Success([1, 2], new PageInfo(request.Page, 2, 2)));
}

internal sealed record ValidatedCommand(int Number) : ICommand<Outcome<string>>;

internal sealed class ValidatedCommandValidator : AbstractValidator<ValidatedCommand>
{
    public ValidatedCommandValidator() => RuleFor(x => x.Number).GreaterThan(0);
}

internal sealed class ValidatedCommandHandler : IUseCaseHandler<ValidatedCommand, Outcome<string>>
{
    public Task<Outcome<string>> HandleAsync(ValidatedCommand request, CancellationToken cancellationToken) =>
        Task.FromResult(Outcome<string>.Success("handled"));
}

internal sealed record ThrowingCommand(string Message) : ICommand<Outcome<string>>;

internal sealed class ThrowingCommandHandler : IUseCaseHandler<ThrowingCommand, Outcome<string>>
{
    public Task<Outcome<string>> HandleAsync(ThrowingCommand request, CancellationToken cancellationToken) =>
        throw new TimeoutException(request.Message);
}

internal sealed record ThrowingQuery(string Message) : IQuery<Outcome<string>>;

internal sealed class ThrowingQueryHandler : IUseCaseHandler<ThrowingQuery, Outcome<string>>
{
    public Task<Outcome<string>> HandleAsync(ThrowingQuery request, CancellationToken cancellationToken) =>
        throw new TimeoutException(request.Message);
}

internal sealed record LeakingQuery(string Message) : IQuery<Outcome<string>>;

internal sealed class LeakingQueryHandler : IUseCaseHandler<LeakingQuery, Outcome<string>>
{
    public Task<Outcome<string>> HandleAsync(LeakingQuery request, CancellationToken cancellationToken) =>
        throw new InvalidOperationException(request.Message);
}
