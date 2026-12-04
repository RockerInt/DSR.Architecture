using Dsr.Architecture.Application.Telemetry;

namespace Dsr.Architecture.Eda.Tests.Idempotency;

/// <summary>
/// Tests for the V3 <see cref="IdempotencyBehavior{TRequest, TResponse}"/>
/// pipeline behavior (atomic reserve-or-observe contract).
/// Per K.2.13: deliver same command at least 2x, assert state equivalence.
/// </summary>
[Trait("Category", "Unit")]
[Trait("Category", "EDA")]
public sealed class IdempotencyBehaviorTests
{
    private const string IdempotencyKey = "order-place-abc-123";
    private readonly InMemoryIdempotencyStore _store = new();
    private readonly ApplicationTelemetry _telemetry = new();

    private IdempotencyBehavior<TestIdempotentCommand, Outcome<string>> CreateBehavior() =>
        new(_store, _telemetry,
            NullLogger<IdempotencyBehavior<TestIdempotentCommand, Outcome<string>>>.Instance,
            Options.Create(new LoggingRedactionOptions()));

    [Fact]
    public async Task Handle_ShouldExecuteHandler_WhenNoStoredResult()
    {
        var behavior = CreateBehavior();
        var command = new TestIdempotentCommand(IdempotencyKey);
        var handlerCallCount = 0;

        Func<CancellationToken, Task<Outcome<string>>> next = _ =>
        {
            handlerCallCount++;
            return Task.FromResult(Outcome<string>.Success("order-created"));
        };

        var result = await behavior.HandleAsync(command, next, CancellationToken.None).ConfigureAwait(false);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be("order-created");
        handlerCallCount.Should().Be(1);
        _store.Count.Should().Be(1);
    }

    [Fact]
    public async Task Handle_ShouldReturnStoredResult_WhenDuplicateKeyDetected()
    {
        // K.2.13 canonical idempotency: deliver same command 2x.
        var behavior = CreateBehavior();
        var command = new TestIdempotentCommand(IdempotencyKey);
        var handlerCallCount = 0;

        Func<CancellationToken, Task<Outcome<string>>> next = _ =>
        {
            handlerCallCount++;
            return Task.FromResult(Outcome<string>.Success("order-created"));
        };

        var result1 = await behavior.HandleAsync(command, next, CancellationToken.None).ConfigureAwait(false);
        var result2 = await behavior.HandleAsync(command, next, CancellationToken.None).ConfigureAwait(false);

        result1.IsSuccess.Should().BeTrue();
        result2.IsSuccess.Should().BeTrue();
        result1.Value.Should().Be(result2.Value);
        handlerCallCount.Should().Be(1, "the handler must NOT execute on duplicate delivery");
        _store.Count.Should().Be(1, "only one entry should exist for the key");
    }

    [Fact]
    public async Task Handle_ShouldReturnStoredResult_WhenDeliveredThreeTimes()
    {
        // K.2.13 says "at least twice"; test with 3x for extra confidence.
        var behavior = CreateBehavior();
        var command = new TestIdempotentCommand(IdempotencyKey);
        var handlerCallCount = 0;

        Func<CancellationToken, Task<Outcome<string>>> next = _ =>
        {
            handlerCallCount++;
            return Task.FromResult(Outcome<string>.Success("order-created"));
        };

        var result1 = await behavior.HandleAsync(command, next, CancellationToken.None).ConfigureAwait(false);
        var result2 = await behavior.HandleAsync(command, next, CancellationToken.None).ConfigureAwait(false);
        var result3 = await behavior.HandleAsync(command, next, CancellationToken.None).ConfigureAwait(false);

        result1.Value.Should().Be("order-created");
        result2.Value.Should().Be("order-created");
        result3.Value.Should().Be("order-created");
        handlerCallCount.Should().Be(1);
    }

    [Fact]
    public async Task Handle_ShouldThrow_WhenIdempotencyKeyIsEmpty()
    {
        // V3 contract: empty key is a programmer error, not a silent passthrough.
        var behavior = CreateBehavior();
        var command = new TestIdempotentCommand(string.Empty);

        Func<CancellationToken, Task<Outcome<string>>> next = _ => Task.FromResult(Outcome<string>.Success("x"));

        await FluentActions
            .Awaiting(() => behavior.HandleAsync(command, next, CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>()
            .ConfigureAwait(false);
    }

    [Fact]
    public async Task Handle_ShouldIsolateByKey_WhenDifferentKeysUsed()
    {
        var behavior = CreateBehavior();
        var command1 = new TestIdempotentCommand("key-1");
        var command2 = new TestIdempotentCommand("key-2");
        var handlerCallCount = 0;

        Func<CancellationToken, Task<Outcome<string>>> next = _ =>
        {
            handlerCallCount++;
            return Task.FromResult(Outcome<string>.Success($"result-{handlerCallCount}"));
        };

        var result1 = await behavior.HandleAsync(command1, next, CancellationToken.None).ConfigureAwait(false);
        var result2 = await behavior.HandleAsync(command2, next, CancellationToken.None).ConfigureAwait(false);

        handlerCallCount.Should().Be(2);
        result1.Value.Should().Be("result-1");
        result2.Value.Should().Be("result-2");
        _store.Count.Should().Be(2);
    }
}

/// <summary>
/// Test command that implements <c>IIdempotentCommand</c> for pipeline
/// behavior testing. V3: no <c>dynamic Request</c> property.
/// </summary>
public sealed record TestIdempotentCommand(string IdempotencyKey)
    : ICommand<Outcome<string>>, IIdempotentCommand;

/// <summary>
/// Minimal handler for <see cref="TestIdempotentCommand"/>. Required because
/// <c>AddDsrApplication</c> scans this assembly (bridge tests) and fails fast on a use case without a handler.
/// The behavior tests above drive the behavior directly with their own continuation and never reach it.
/// </summary>
internal sealed class TestIdempotentCommandHandler : IUseCaseHandler<TestIdempotentCommand, Outcome<string>>
{
    public Task<Outcome<string>> HandleAsync(TestIdempotentCommand useCase, CancellationToken cancellationToken) =>
        Task.FromResult(Outcome<string>.Success(useCase.IdempotencyKey));
}
