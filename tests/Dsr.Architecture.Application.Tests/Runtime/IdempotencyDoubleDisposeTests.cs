using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Behaviors;
using Dsr.Architecture.Application.Settings;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Persistence.Abstractions.Exceptions;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Runtime;

/// <summary>
/// Fix H-1 regression guard. Counts <c>DisposeAsync</c> calls per reservation
/// across the in-flight-contention retry path and asserts each reservation is
/// disposed EXACTLY ONCE. Removes the unenforced "dispose is idempotent"
/// hidden contract from <see cref="IIdempotencyReservation"/>.
/// </summary>
public sealed class IdempotencyDoubleDisposeTests
{
    [Fact]
    [Trait("Category", "Regression")]
    public async Task Each_Reservation_Disposed_Exactly_Once_On_Contention_Retry()
    {
        // Arrange: store returns a fresh reservation on every call, the
        // handler raises ConcurrencyConflictException on the first two
        // invocations (forcing the behavior's retry path), then succeeds.
        // Each issued reservation tracks its own DisposeAsync count.
        var store     = new IssuingStore();
        var telemetry = new ApplicationTelemetry();
        var behavior  = new IdempotencyBehavior<TestCmd, Outcome<string>>(
            store, telemetry,
            NullLogger<IdempotencyBehavior<TestCmd, Outcome<string>>>.Instance,
            Options.Create(new LoggingRedactionOptions()));

        int call = 0;
        Func<CancellationToken, Task<Outcome<string>>> next = _ =>
        {
            call++;
            if (call <= 2)
                throw new ConcurrencyConflictException($"handler contention #{call}");
            return Task.FromResult(Outcome<string>.Success("ok"));
        };

        // Act
        var result = await behavior.HandleAsync(new TestCmd("key-1"), next, default);

        // Assert
        result.IsSuccess.Should().BeTrue();
        store.Issued.Should().HaveCount(3, "three reservations should be issued (2 contended + 1 successful)");
        foreach (var r in store.Issued)
        {
            r.DisposeCount.Should().Be(1,
                "every issued reservation must be disposed exactly once — double-dispose " +
                "breaks store implementations that do not guarantee idempotent dispose.");
        }
    }

    private sealed record TestCmd(string IdempotencyKey)
        : ICommand<Outcome<string>>, IIdempotentCommand;

    private sealed class TestCmdHandler : IUseCaseHandler<TestCmd, Outcome<string>>
    {
        public Task<Outcome<string>> HandleAsync(TestCmd useCase, CancellationToken cancellationToken) =>
            Task.FromResult(Outcome<string>.Success("ok"));
    }

    private sealed class IssuingStore : IIdempotencyStore
    {
        public List<CountingReservation> Issued { get; } = [];

        public Task<IIdempotencyReservation> TryBeginAsync(
            string key,
            TimeSpan? ttl,
            CancellationToken cancellationToken = default)
        {
            var reservation = new CountingReservation(key, isOwner: true, existing: null);
            Issued.Add(reservation);
            return Task.FromResult<IIdempotencyReservation>(reservation);
        }
    }

    private sealed class CountingReservation : IIdempotencyReservation
    {
        public CountingReservation(string key, bool isOwner, IResult? existing)
        {
            Key      = key;
            IsOwner  = isOwner;
            Existing = existing;
        }

        public string Key { get; }
        public bool IsOwner { get; }
        public IResult? Existing { get; }
        public int DisposeCount { get; private set; }

        public Task CompleteAsync(IResult result, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            return ValueTask.CompletedTask;
        }
    }
}
