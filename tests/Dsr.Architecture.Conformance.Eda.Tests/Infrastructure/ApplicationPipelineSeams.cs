using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using MediatR;

namespace Dsr.Architecture.Conformance.Eda.Tests.Infrastructure;

// Consumer-supplied Application seams the pipeline requires and the framework does not ship (FS-REL-01c, REL-063).
// Duplicated on purpose from the Persistence suite's harness: test projects must not reference each other (K.7).
// All state is per provider instance, never static (K.2.6).

/// <summary>WORKAROUND REL-037: the framework ships no <see cref="IDomainEventCollector"/> implementation.</summary>
internal sealed class StubDomainEventCollector : IDomainEventCollector
{
    private readonly List<IDomainEvent> _pending = [];
    public void Collect(IDomainEvent domainEvent) => _pending.Add(domainEvent);
    public IReadOnlyCollection<IDomainEvent> Pending => _pending;
    public void Clear() => _pending.Clear();
}

/// <summary>WORKAROUND REL-037: the framework ships no <see cref="IDomainEventDispatcher"/> implementation.</summary>
internal sealed class NoOpDomainEventDispatcher : Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher
{
    public Task DispatchAsync(IReadOnlyCollection<IDomainEvent> events, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

/// <summary>
/// WORKAROUND REL-037: no provider registers <see cref="ITransactionalUnitOfWork"/>. This in-process stand-in mocks
/// persistence, not the domain; it is not evidence of provider semantics.
/// </summary>
internal sealed class InProcessUnitOfWork : ITransactionalUnitOfWork
{
    public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default) =>
        await operation(cancellationToken).ConfigureAwait(false);

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
    public void Dispose() { }
}

/// <summary>
/// Per-provider probe for the REL-063 in-flight command. The handler signals <see cref="Entered"/> once it runs and then
/// waits on <see cref="Release"/>, so the test needs no timing (K.2.2, K.2.15).
/// </summary>
internal sealed class InFlightGateProbe
{
    private int _handlerRuns;

    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int HandlerRuns => Volatile.Read(ref _handlerRuns);
    public void RecordRun() => Interlocked.Increment(ref _handlerRuns);
}

internal sealed record InFlightCommand(string IdempotencyKey) : ICommand<Outcome<string>>, IIdempotentCommand;

internal sealed class InFlightCommandHandler(InFlightGateProbe probe) : IRequestHandler<InFlightCommand, Outcome<string>>
{
    public async Task<Outcome<string>> Handle(InFlightCommand request, CancellationToken cancellationToken)
    {
        probe.RecordRun();
        probe.Entered.TrySetResult();
        await probe.Release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        return Outcome<string>.Success("in-flight-done");
    }
}
