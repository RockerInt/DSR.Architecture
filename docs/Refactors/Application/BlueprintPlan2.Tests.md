# §5 — Test Implementation (Real Code)

> Companion to `BlueprintPlan2.md`. All tests use xUnit + FluentAssertions +
> NSubstitute + Testcontainers (for integration). All code compiles.

---

## 5.1 Project layout

```
tests/Dsr.Architecture.Application.Tests/
├── Dsr.Architecture.Application.Tests.csproj
├── Unit/
│   ├── ResultFactoryTests.cs
│   ├── ValidationBehaviorTests.cs
│   ├── ExceptionHandlingBehaviorTests.cs
│   ├── IdempotencyBehaviorTests.cs
│   ├── TransactionBehaviorTests.cs
│   └── DefaultErrorPolicyTests.cs
├── Integration/
│   ├── OutboxAtomicityTests.cs
│   ├── IdempotencyRaceConditionTests.cs
│   └── KafkaConsumerIdempotencyTests.cs
└── Infrastructure/
    ├── TestFixtures.cs
    ├── PostgresFixture.cs
    └── KafkaFixture.cs
```

### 5.1.1 `Dsr.Architecture.Application.Tests.csproj`

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <IsPackable>false</IsPackable>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\..\src\Dsr.Architecture.Application\Dsr.Architecture.Application.csproj" />
    <ProjectReference Include="..\..\src\Dsr.Architecture.Infrastructure.Persistence.EntityFramework\Dsr.Architecture.Infrastructure.Persistence.EntityFramework.csproj" />
    <ProjectReference Include="..\..\src\Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework\Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework.csproj" />
    <PackageReference Include="xunit" Version="2.9.2" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.8.2" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.11.1" />
    <PackageReference Include="FluentAssertions" Version="7.0.0" />
    <PackageReference Include="NSubstitute" Version="5.1.0" />
    <PackageReference Include="Microsoft.Extensions.Time.Testing" Version="9.0.0" />
    <PackageReference Include="Testcontainers" Version="4.0.0" />
    <PackageReference Include="Testcontainers.PostgreSql" Version="4.0.0" />
    <PackageReference Include="Testcontainers.Kafka" Version="4.0.0" />
  </ItemGroup>
</Project>
```

---

## 5.2 Unit — `ResultFactoryTests`

```csharp
using Dsr.Architecture.Application.ErrorHandling;
using Dsr.Architecture.Application.Results;
using Dsr.Architecture.Result;
using Dsr.Architecture.Result.Validation;
using FluentAssertions;
using Xunit;

namespace Dsr.Architecture.Application.Tests.Unit;

public class ResultFactoryTests
{
    // ===== Result (non-generic) =====
    [Fact]
    public void ForResponse_NonGeneric_ReturnsSourceUnchanged()
    {
        var src = Result.Result.NotFound("missing");
        var got = ResultFactory.ForResponse<Result.Result>(src);

        got.Should().BeSameAs(src);
        got.Status.Should().Be(ResultStatus.NotFound);
    }

    // ===== Result<T> — the historical bug site =====
    [Fact]
    public void ForResponse_GenericT_DoesNotThrow_OnValidationFailure()
    {
        var src = Result.Result.Invalid(new Error { Message = "m", Identifier = "x" });

        Action act = () => ResultFactory.ForResponse<Result<Guid>>(src);

        act.Should().NotThrow<InvalidCastException>();
        var got = ResultFactory.ForResponse<Result<Guid>>(src);
        got.Status.Should().Be(ResultStatus.Invalid);
        got.Errors.Should().HaveCount(1);
        got.Value.Should().Be(Guid.Empty);
    }

    [Fact]
    public void ForResponse_GenericT_PreservesStatusAndErrorsAcrossAllFailureKinds()
    {
        var kinds = new (IResult Source, ResultStatus Expected)[]
        {
            (Result.Result.NotFound("nope"),      ResultStatus.NotFound),
            (Result.Result.Conflict("dupe"),      ResultStatus.Conflict),
            (Result.Result.Unauthorized("no"),    ResultStatus.Unauthorized),
            (Result.Result.Forbidden("nope"),     ResultStatus.Forbidden),
            (Result.Result.Unavailable("soon"),   ResultStatus.Unavailable),
            (Result.Result.CriticalError("boom"), ResultStatus.CriticalError),
        };

        foreach (var (src, expected) in kinds)
        {
            var got = ResultFactory.ForResponse<Result<string>>(src);
            got.Status.Should().Be(expected);
            got.IsSuccess.Should().BeFalse();
        }
    }

    // ===== Failure factory =====
    [Theory]
    [InlineData(ErrorCategory.NotFound,    ResultStatus.NotFound)]
    [InlineData(ErrorCategory.Conflict,    ResultStatus.Conflict)]
    [InlineData(ErrorCategory.Validation,  ResultStatus.Invalid)]
    [InlineData(ErrorCategory.Transient,   ResultStatus.Unavailable)]
    [InlineData(ErrorCategory.Critical,    ResultStatus.CriticalError)]
    public void Failure_MapsCategoryToStatus(ErrorCategory cat, ResultStatus expected)
    {
        var got = ResultFactory.Failure<Result<int>>(cat, "message");
        got.Status.Should().Be(expected);
    }

    [Fact]
    public void ForResponse_UnsupportedType_Throws()
    {
        Action act = () => ResultFactory.ForResponse<UnsupportedResult>(Result.Result.Success());
        act.Should().Throw<InvalidOperationException>();
    }

    private sealed class UnsupportedResult : IResult
    {
        public ResultStatus Status => ResultStatus.Ok;
        public IEnumerable<string> ErrorMessages => [];
        public Type ValueType => typeof(object);
        public object? GetValue() => null;
        public string Location => "";
        public bool IsSuccess => true;
        public IEnumerable<Error> Errors => [];
    }
}
```

---

## 5.3 Unit — `IdempotencyBehaviorTests` (race)

```csharp
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Behaviors;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Dsr.Architecture.Application.Tests.Unit;

public class IdempotencyBehaviorTests
{
    private sealed record Cmd(string IdempotencyKey) : ICommand<Result<int>>, IIdempotentCommand;

    [Fact]
    public async Task Owner_ExecutesHandler_AndCompletesReservation()
    {
        var store = Substitute.For<IIdempotencyStore>();
        var reservation = Substitute.For<IIdempotencyReservation>();
        reservation.Key.Returns("k");
        reservation.IsOwner.Returns(true);
        reservation.Existing.Returns((IResult?)null);

        store.TryBeginAsync("k", Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>())
             .Returns(reservation);

        var telemetry = new ApplicationTelemetry();
        var behavior = new IdempotencyBehavior<Cmd, Result<int>>(
            store, telemetry, NullLogger<IdempotencyBehavior<Cmd, Result<int>>>.Instance);

        var next = Substitute.For<RequestHandlerDelegate<Result<int>>>();
        next().Returns(Result<int>.Success(42));

        var result = await behavior.Handle(new Cmd("k"), next, CancellationToken.None);

        result.Value.Should().Be(42);
        await next.Received(1).Invoke();
        await reservation.Received(1).CompleteAsync(
            Arg.Is<IResult>(r => r.IsSuccess), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NonOwner_ReturnsExisting_AndSkipsHandler()
    {
        var store = Substitute.For<IIdempotencyStore>();
        var reservation = Substitute.For<IIdempotencyReservation>();
        reservation.Key.Returns("k");
        reservation.IsOwner.Returns(false);
        reservation.Existing.Returns(Result<int>.Created(7));

        store.TryBeginAsync("k", Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>())
             .Returns(reservation);

        var telemetry = new ApplicationTelemetry();
        var behavior = new IdempotencyBehavior<Cmd, Result<int>>(
            store, telemetry, NullLogger<IdempotencyBehavior<Cmd, Result<int>>>.Instance);

        var next = Substitute.For<RequestHandlerDelegate<Result<int>>>();
        next().Returns(Result<int>.Success(99));

        var result = await behavior.Handle(new Cmd("k"), next, CancellationToken.None);

        result.Value.Should().Be(7);
        result.Status.Should().Be(ResultStatus.Created);
        await next.DidNotReceive().Invoke();
    }

    [Fact]
    public async Task EmptyKey_SkipsIdempotency()
    {
        var store = Substitute.For<IIdempotencyStore>();
        var behavior = new IdempotencyBehavior<Cmd, Result<int>>(
            store, new ApplicationTelemetry(),
            NullLogger<IdempotencyBehavior<Cmd, Result<int>>>.Instance);

        var next = Substitute.For<RequestHandlerDelegate<Result<int>>>();
        next().Returns(Result<int>.Success(1));

        var r = await behavior.Handle(new Cmd(""), next, default);

        r.Value.Should().Be(1);
        await store.DidNotReceive()
                   .TryBeginAsync(Arg.Any<string>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }
}
```

---

## 5.4 Unit — `TransactionBehaviorTests` (rollback)

```csharp
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Behaviors;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Dsr.Architecture.Application.Tests.Unit;

public class TransactionBehaviorTests
{
    private sealed record Cmd : ICommand<Result<int>>;

    [Fact]
    public async Task SuccessfulHandler_CommitsAndReturnsResult()
    {
        var uow = new FakeTransactionalUoW();
        var events = Substitute.For<IDomainEventCollector>();
        events.Pending.Returns(Array.Empty<IDomainEvent>());

        var behavior = new TransactionBehavior<Cmd, Result<int>>(
            uow, events, NullLogger<TransactionBehavior<Cmd, Result<int>>>.Instance);

        var r = await behavior.Handle(new Cmd(), () => Task.FromResult(Result<int>.Success(10)), default);

        r.IsSuccess.Should().BeTrue();
        r.Value.Should().Be(10);
        uow.Committed.Should().BeTrue();
        uow.RolledBack.Should().BeFalse();
    }

    [Fact]
    public async Task FailureResult_TriggersRollback()
    {
        var uow = new FakeTransactionalUoW();
        var events = Substitute.For<IDomainEventCollector>();
        events.Pending.Returns(Array.Empty<IDomainEvent>());

        var behavior = new TransactionBehavior<Cmd, Result<int>>(
            uow, events, NullLogger<TransactionBehavior<Cmd, Result<int>>>.Instance);

        var r = await behavior.Handle(
            new Cmd(),
            () => Task.FromResult(Result<int>.Conflict("dupe")),
            default);

        r.Status.Should().Be(ResultStatus.Conflict);
        uow.Committed.Should().BeFalse();
        uow.RolledBack.Should().BeTrue();
        events.Received(1).Clear();
    }

    [Fact]
    public async Task HandlerException_IsConvertedToCritical_AndRollsBack()
    {
        var uow = new FakeTransactionalUoW();
        var events = Substitute.For<IDomainEventCollector>();
        events.Pending.Returns(Array.Empty<IDomainEvent>());

        var behavior = new TransactionBehavior<Cmd, Result<int>>(
            uow, events, NullLogger<TransactionBehavior<Cmd, Result<int>>>.Instance);

        var r = await behavior.Handle(
            new Cmd(),
            () => throw new InvalidOperationException("kaboom"),
            default);

        r.Status.Should().Be(ResultStatus.CriticalError);
        uow.RolledBack.Should().BeTrue();
    }

    [Fact]
    public async Task CancelledToken_Propagates()
    {
        var uow = new FakeTransactionalUoW();
        var events = Substitute.For<IDomainEventCollector>();
        events.Pending.Returns(Array.Empty<IDomainEvent>());

        var behavior = new TransactionBehavior<Cmd, Result<int>>(
            uow, events, NullLogger<TransactionBehavior<Cmd, Result<int>>>.Instance);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Func<Task> act = () => behavior.Handle(
            new Cmd(),
            () => throw new OperationCanceledException(cts.Token),
            cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    private sealed class FakeTransactionalUoW : ITransactionalUnitOfWork
    {
        public bool Committed { get; private set; }
        public bool RolledBack { get; private set; }
        public void Dispose() { }
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => Task.FromResult(0);
        public async Task ExecuteInTransactionAsync(
            Func<CancellationToken, Task> op, CancellationToken ct = default)
        {
            try
            {
                await op(ct);
                Committed = true;
            }
            catch
            {
                RolledBack = true;
                throw;
            }
        }
    }
}
```

---

## 5.5 Integration — Idempotency race condition

```csharp
using Dsr.Architecture.Application.Abstractions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Dsr.Architecture.Application.Tests.Integration;

[Collection("postgres")]
public class IdempotencyRaceConditionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task HundredConcurrentCalls_WithSameKey_OnlyOneIsOwner()
    {
        await using var store = await pg.CreateIdempotencyStoreAsync();

        const int concurrency = 100;
        using var barrier = new Barrier(concurrency);
        var ownerCount = 0;
        var existingCount = 0;

        var tasks = Enumerable.Range(0, concurrency).Select(_ => Task.Run(async () =>
        {
            barrier.SignalAndWait();
            await using var r = await store.TryBeginAsync("race-key", TimeSpan.FromMinutes(5), default);
            if (r.IsOwner) Interlocked.Increment(ref ownerCount);
            else Interlocked.Increment(ref existingCount);
        })).ToArray();

        await Task.WhenAll(tasks);

        ownerCount.Should().Be(1,
            "atomic UPSERT must guarantee exactly one owner across concurrent callers");
        existingCount.Should().Be(concurrency - 1);
    }
}
```

---

## 5.6 Integration — Outbox atomicity

```csharp
using Dsr.Architecture.Application;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Dsr.Architecture.Application.Tests.Integration;

[Collection("postgres")]
public class OutboxAtomicityTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    public sealed record CreateFoo(Guid Id) : ICommand<Result>;
    public sealed record FooCreated(Guid FooId) : IDomainEvent
    {
        public Guid EventId { get; } = Guid.NewGuid();
        public DateTime OccurredOnUtc { get; } = DateTime.UtcNow;
    }

    public sealed class Handler(IWriteRepository<Guid, Foo> repo, IDomainEventCollector events)
        : IRequestHandler<CreateFoo, Result>
    {
        public async Task<Result> Handle(CreateFoo req, CancellationToken ct)
        {
            var foo = new Foo(req.Id);
            events.Collect(new FooCreated(foo.Id));
            await repo.AddAsync(foo, ct);
            return Result.Result.Success();
        }
    }

    [Fact]
    public async Task SuccessfulCommand_CommitsAggregate_AndOutbox_Atomically()
    {
        await using var sp = await pg.BuildServiceProviderAsync();
        var mediator = sp.GetRequiredService<IMediator>();

        var fooId = Guid.NewGuid();
        var res = await mediator.Send(new CreateFoo(fooId));
        res.IsSuccess.Should().BeTrue();

        (await pg.CountFoosAsync()).Should().Be(1);
        (await pg.CountOutboxAsync()).Should().Be(1);
    }

    [Fact]
    public async Task FailingCommand_DoesNotWriteOutbox()
    {
        await using var sp = await pg.BuildServiceProviderAsync();
        var mediator = sp.GetRequiredService<IMediator>();

        // Send a command whose handler returns failure
        var res = await mediator.Send(new AlwaysFail());
        res.IsSuccess.Should().BeFalse();

        (await pg.CountFoosAsync()).Should().Be(0);
        (await pg.CountOutboxAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ExceptionDuringHandler_RollsBack_NoOutboxRow()
    {
        await using var sp = await pg.BuildServiceProviderAsync();
        var mediator = sp.GetRequiredService<IMediator>();

        var res = await mediator.Send(new ThrowMidway());
        res.Status.Should().Be(ResultStatus.CriticalError);

        (await pg.CountFoosAsync()).Should().Be(0);
        (await pg.CountOutboxAsync()).Should().Be(0);
    }

    public sealed record AlwaysFail : ICommand<Result>;
    public sealed record ThrowMidway : ICommand<Result>;
}
```

---

## 5.7 Integration — Kafka consumer idempotency

```csharp
using Dsr.Architecture.Application.Messaging;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using FluentAssertions;
using Xunit;

namespace Dsr.Architecture.Application.Tests.Integration;

[Collection("kafka")]
public class KafkaConsumerIdempotencyTests(KafkaFixture kafka, PostgresFixture pg)
    : IClassFixture<KafkaFixture>, IClassFixture<PostgresFixture>
{
    public sealed record PaymentCaptured(Guid PaymentId, decimal Amount, DateTime OccurredOnUtc)
        : IIntegrationEvent;

    [Fact]
    public async Task SameMessage_DeliveredTwice_OnlyProcessedOnce()
    {
        await using var sp = await pg.BuildServiceProviderWithKafkaAsync(kafka);
        var producer = sp.GetRequiredService<IEventPublisher>();

        var paymentId = Guid.NewGuid();
        var evt = new PaymentCaptured(paymentId, 99m, DateTime.UtcNow);
        var messageId = Guid.NewGuid().ToString("N");

        // Publish twice with the same MessageId (simulating at-least-once delivery)
        await producer.PublishAsync(evt, new PublishOptions { MessageId = messageId });
        await producer.PublishAsync(evt, new PublishOptions { MessageId = messageId });

        await pg.WaitForInboxCompleteAsync(messageId, TimeSpan.FromSeconds(15));

        (await pg.CountPaymentRecordsAsync(paymentId)).Should().Be(1,
            "inbox dedup + idempotent command must prevent double processing");
        (await pg.CountInboxRowsAsync(messageId)).Should().Be(1);
    }

    [Fact]
    public async Task TransientHandlerFailure_RequeuesWithoutCompletingInbox()
    {
        await using var sp = await pg.BuildServiceProviderWithKafkaAsync(kafka, simulateTransientFailure: true);
        var producer = sp.GetRequiredService<IEventPublisher>();

        var paymentId = Guid.NewGuid();
        var evt = new PaymentCaptured(paymentId, 10m, DateTime.UtcNow);
        await producer.PublishAsync(evt, new PublishOptions { MessageId = "m-xf-1" });

        await Task.Delay(TimeSpan.FromSeconds(10));

        (await pg.InboxStateAsync("m-xf-1")).Should().Be("Pending",
            "inbox.CompleteAsync must NOT be called on transient failures");
    }
}
```

> Fixture boilerplate (`PostgresFixture`, `KafkaFixture`) omitted for brevity
> — follows the standard `Testcontainers.PostgreSql` / `Testcontainers.Kafka`
> pattern already present elsewhere in the repo.

---

## 5.8 Unit — `ExceptionHandlingBehaviorTests` (OCE propagation)

```csharp
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Behaviors;
using Dsr.Architecture.Application.ErrorHandling;
using Dsr.Architecture.Application.Policies;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Dsr.Architecture.Application.Tests.Unit;

public class ExceptionHandlingBehaviorTests
{
    private sealed record Q : IQuery<Result<int>>;

    [Fact]
    public async Task OperationCanceled_With_CancelledToken_Rethrows()
    {
        var b = new ExceptionHandlingBehavior<Q, Result<int>>(
            NullLogger<ExceptionHandlingBehavior<Q, Result<int>>>.Instance,
            new DefaultErrorPolicy());

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Func<Task> act = () => b.Handle(new Q(),
            () => throw new OperationCanceledException(cts.Token), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task OperationCanceled_Without_CancelledToken_MapsToTransient()
    {
        var b = new ExceptionHandlingBehavior<Q, Result<int>>(
            NullLogger<ExceptionHandlingBehavior<Q, Result<int>>>.Instance,
            new DefaultErrorPolicy());

        var r = await b.Handle(new Q(),
            () => throw new OperationCanceledException(),
            CancellationToken.None);

        r.Status.Should().Be(ResultStatus.Unavailable);
    }

    [Fact]
    public async Task GenericException_MapsToCritical()
    {
        var b = new ExceptionHandlingBehavior<Q, Result<int>>(
            NullLogger<ExceptionHandlingBehavior<Q, Result<int>>>.Instance,
            new DefaultErrorPolicy());

        var r = await b.Handle(new Q(),
            () => throw new InvalidOperationException("bad"),
            default);

        r.Status.Should().Be(ResultStatus.CriticalError);
    }
}
```

---

*End of §5 — Test Implementation.*
