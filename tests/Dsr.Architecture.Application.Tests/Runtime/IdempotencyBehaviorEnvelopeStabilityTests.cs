using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Behaviors;
using Dsr.Architecture.Application.Settings;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Runtime;

/// <summary>
/// RESULT-2026-Q2 Phase 0 — exit criterion: replay byte-equality.
/// Asserts that the idempotency replay path returns a response that is
/// byte-equal to the first owner's response when serialized through the
/// interim canonical-string envelope. Phase 1 replaces the interim
/// strategy with a source-gen JSON context.
/// </summary>
public sealed class IdempotencyBehaviorEnvelopeStabilityTests
{
    private static readonly JsonSerializerOptions CanonicalJson = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = null,
    };

    [Fact]
    [Trait("Category", "Regression")]
    public async Task Replay_Byte_Exact_Equal_To_Owner_Response()
    {
        var store     = new CapturingStore();
        var telemetry = new ApplicationTelemetry();
        var behavior  = new IdempotencyBehavior<TestCmd, Outcome<string>>(
            store, telemetry,
            NullLogger<IdempotencyBehavior<TestCmd, Outcome<string>>>.Instance,
            Options.Create(new LoggingRedactionOptions()));

        Func<CancellationToken, Task<Outcome<string>>> ownerNext = _ =>
            Task.FromResult(Outcome<string>.Success("order-42"));

        // First delivery — owner path.
        var owner = await behavior
            .HandleAsync(new TestCmd("key-A"), ownerNext, default)
            .ConfigureAwait(false);

        // Flip store to serve the captured response as a replay.
        store.FlipToReplay();

        // Second delivery — replay path. Handler MUST NOT be invoked.
        bool handlerCalled = false;
        Func<CancellationToken, Task<Outcome<string>>> replayNext = _ =>
        {
            handlerCalled = true;
            return Task.FromResult(Outcome<string>.Success("should-not-run"));
        };

        var replay = await behavior
            .HandleAsync(new TestCmd("key-A"), replayNext, default)
            .ConfigureAwait(false);

        handlerCalled.Should().BeFalse(
            "replay path MUST NOT re-execute the handler");

        var ownerBytes  = JsonSerializer.SerializeToUtf8Bytes((object)owner,  CanonicalJson);
        var replayBytes = JsonSerializer.SerializeToUtf8Bytes((object)replay, CanonicalJson);

        replayBytes.Should().Equal(ownerBytes,
            "replay serialization must be byte-exact equal to the owner response");
    }

    [Fact]
    [Trait("Category", "Regression")]
    public async Task Replay_Is_Stable_Across_Multiple_Invocations()
    {
        var store     = new CapturingStore();
        var telemetry = new ApplicationTelemetry();
        var behavior  = new IdempotencyBehavior<TestCmd, Outcome<string>>(
            store, telemetry,
            NullLogger<IdempotencyBehavior<TestCmd, Outcome<string>>>.Instance,
            Options.Create(new LoggingRedactionOptions()));

        Func<CancellationToken, Task<Outcome<string>>> ownerNext = _ =>
            Task.FromResult(Outcome<string>.Success("payload"));

        _ = await behavior.HandleAsync(new TestCmd("k"), ownerNext, default).ConfigureAwait(false);
        store.FlipToReplay();

        byte[]? baseline = null;
        for (var i = 0; i < 5; i++)
        {
            var response = await behavior
                .HandleAsync(new TestCmd("k"), _ => throw new InvalidOperationException("handler must not run on replay"), default)
                .ConfigureAwait(false);

            var bytes = JsonSerializer.SerializeToUtf8Bytes((object)response, CanonicalJson);
            baseline ??= bytes;
            bytes.Should().Equal(baseline,
                "every replay must be byte-exact equal across invocations");
        }
    }

    private sealed record TestCmd(string IdempotencyKey)
        : ICommand<Outcome<string>>, IIdempotentCommand;

    private sealed class TestCmdHandler : IUseCaseHandler<TestCmd, Outcome<string>>
    {
        public Task<Outcome<string>> HandleAsync(TestCmd useCase, CancellationToken cancellationToken) =>
            Task.FromResult(Outcome<string>.Success("ok"));
    }

    private sealed class CapturingStore : IIdempotencyStore
    {
        private IResult? _captured;
        private bool _replay;

        public void FlipToReplay() => _replay = true;

        public Task<IIdempotencyReservation> TryBeginAsync(
            string key,
            TimeSpan? ttl,
            CancellationToken cancellationToken = default)
        {
            if (_replay)
                return Task.FromResult<IIdempotencyReservation>(
                    new Reservation(key, isOwner: false, existing: _captured, this));

            return Task.FromResult<IIdempotencyReservation>(
                new Reservation(key, isOwner: true, existing: null, this));
        }

        internal void Capture(IResult result) => _captured = result;
    }

    private sealed class Reservation : IIdempotencyReservation
    {
        private readonly CapturingStore _store;
        public Reservation(string key, bool isOwner, IResult? existing, CapturingStore store)
        {
            Key      = key;
            IsOwner  = isOwner;
            Existing = existing;
            _store   = store;
        }

        public string Key { get; }
        public bool IsOwner { get; }
        public IResult? Existing { get; }

        public Task CompleteAsync(IResult result, CancellationToken cancellationToken = default)
        {
            _store.Capture(result);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
