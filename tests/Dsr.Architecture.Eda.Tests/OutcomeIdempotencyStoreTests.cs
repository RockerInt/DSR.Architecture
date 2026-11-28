using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using Dsr.Architecture.Infrastructure.EDA.Idempotency;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Eda.Tests;

/// <summary>
/// Owner/replay/contention semantics of <see cref="OutcomeIdempotencyStore"/>
/// plus byte-stability of the <see cref="OutcomeIdempotencyStore.Serialize"/>
/// probe (source-gen JSON envelope).
/// </summary>
public sealed class OutcomeIdempotencyStoreTests
{
    [Fact]
    public async Task First_Caller_Gets_Owner_Reservation()
    {
        var store = new OutcomeIdempotencyStore();
        await using var reservation = await store.TryBeginAsync("key-a", null, default);

        reservation.IsOwner.Should().BeTrue();
        reservation.Existing.Should().BeNull();
    }

    [Fact]
    public async Task Second_Caller_Sees_Completed_Result_As_Replay()
    {
        var store = new OutcomeIdempotencyStore();

        await using (var owner = await store.TryBeginAsync("key-b", null, default))
        {
            owner.IsOwner.Should().BeTrue();
            await owner.CompleteAsync(Outcome<string>.Success("payload"), default);
        }

        await using var replay = await store.TryBeginAsync("key-b", null, default);

        replay.IsOwner.Should().BeFalse();
        replay.Existing.Should().NotBeNull();
        replay.Existing!.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Owner_Release_Frees_Key_For_Next_Caller()
    {
        var store = new OutcomeIdempotencyStore();

        // First reservation disposed WITHOUT completing — simulates caller crash mid-flight.
        var first = await store.TryBeginAsync("key-c", null, default);
        first.IsOwner.Should().BeTrue();
        await first.DisposeAsync();

        // Second reservation should claim ownership (placeholder was released).
        await using var second = await store.TryBeginAsync("key-c", null, default);
        second.IsOwner.Should().BeTrue();
    }

    [Fact]
    public async Task Expired_Entry_Is_Reclaimed()
    {
        var time  = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var store = new OutcomeIdempotencyStore(time);

        await using (var owner = await store.TryBeginAsync("key-d", TimeSpan.FromSeconds(1), default))
        {
            await owner.CompleteAsync(Outcome<string>.Success("x"), default);
        }

        time.Advance(TimeSpan.FromSeconds(10));

        await using var fresh = await store.TryBeginAsync("key-d", null, default);
        fresh.IsOwner.Should().BeTrue();
        fresh.Existing.Should().BeNull();
    }

    [Fact]
    public async Task NonOwner_Complete_Throws()
    {
        var store = new OutcomeIdempotencyStore();
        await using var owner  = await store.TryBeginAsync("key-e", null, default);
        await using var rival  = await store.TryBeginAsync("key-e", null, default);

        rival.IsOwner.Should().BeFalse();
        var act = async () => await rival.CompleteAsync(Outcome<string>.Success("x"), default);
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    [Trait("Category", "Conformance")]
    public void Serialize_Probe_Is_Byte_Stable_Across_Invocations()
    {
        var outcome = Outcome<int>.Failure(
            new Error(ErrorCatalog.PersistenceConcurrency, ErrorCategory.Concurrency, "collision"),
            correlationId: "c-1");

        var bytes1 = OutcomeIdempotencyStore.Serialize(outcome);
        var bytes2 = OutcomeIdempotencyStore.Serialize(outcome);
        bytes2.Should().Equal(bytes1, "the source-gen envelope must be byte-identical on repeated serialization");
    }

    [Fact]
    [Trait("Category", "Conformance")]
    public void Serialize_Probe_Is_Byte_Stable_For_Success_Outcomes()
    {
        var outcome = Outcome<string>.Success("order-42", "c-2");
        var bytes1 = OutcomeIdempotencyStore.Serialize(outcome);
        var bytes2 = OutcomeIdempotencyStore.Serialize(outcome);
        bytes2.Should().Equal(bytes1);
    }
}
