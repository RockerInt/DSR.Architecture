using MediatR;
using Microsoft.AspNetCore.Mvc;
using Dsr.Architecture.Api.DependencyInjection;
using Dsr.Architecture.Api.ProblemDetails;
using Dsr.Architecture.Application;
using Dsr.Architecture.Application.Abstractions;
using AppIDomainEventDispatcher = Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Infrastructure.EDA.Idempotency;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using GreenfieldOutcomeService.Orders;

var builder = WebApplication.CreateBuilder(args);

// 1) Application pipeline — V2 flag flipped on via appsettings.json.
builder.Services.AddDsrApplication(builder.Configuration, typeof(Program).Assembly);

// 2) Edge ProblemDetails enrichment (correlation id + traceId).
builder.Services.AddOutcomeProblemDetails();

// 3) Minimal binds that the V2 behaviors rely on. Real hosts supply
//    these from a persistence provider; the sample ships in-memory
//    stubs so the pipeline is fully runnable.
builder.Services.AddSingleton<ITransactionalUnitOfWork, InMemoryUnitOfWork>();
builder.Services.AddSingleton<IDomainEventCollector, InMemoryDomainEventCollector>();
builder.Services.AddSingleton<AppIDomainEventDispatcher, NoopDomainEventDispatcher>();

// 4) V2 idempotency store — reference in-memory implementation.
builder.Services.AddSingleton<IIdempotencyStore, OutcomeIdempotencyStore>();

var app = builder.Build();
app.UseStatusCodePages();

// ---- Endpoints ------------------------------------------------------
//
// Single GET endpoint exercising Validation → Logging → Metrics →
// ExceptionHandling behaviors on the V2 query path. Success / NotFound /
// exception paths demonstrate the three outcome shapes the mapper handles.
// Command-path behaviors (Idempotency / Transaction / DomainEventDispatch)
// are registered and resolvable; exercising them requires an ICommand
// handler — out of scope for this 20-line sample.

app.MapGet("/orders/{id}", async ([FromRoute] string id, IMediator mediator, CancellationToken ct) =>
{
    var outcome = await mediator.Send(new GetOrderById(id), ct);
    return outcome.ToHttpResult();
});

app.Run();

// ---- In-process stubs for the V2 command path -----------------------
//
// NOT production code. Real hosts bind real persistence + event dispatch
// providers. The stubs exist so an operator can verify the V2 pipeline
// composes end-to-end without provisioning SQL / Kafka locally.

internal sealed class InMemoryUnitOfWork : ITransactionalUnitOfWork
{
    public Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken = default) =>
        operation(cancellationToken);

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(0);

    public void Dispose() { }
}

internal sealed class InMemoryDomainEventCollector : IDomainEventCollector
{
    private readonly List<IDomainEvent> _events = new();
    public IReadOnlyCollection<IDomainEvent> Pending => _events;
    public void Collect(IDomainEvent domainEvent) => _events.Add(domainEvent);
    public void Clear() => _events.Clear();
}

internal sealed class NoopDomainEventDispatcher : AppIDomainEventDispatcher
{
    public Task DispatchAsync(
        IReadOnlyCollection<IDomainEvent> events,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

/// <summary>Marker for the top-level program — exposed so the test host can reference this assembly.</summary>
public partial class Program;
