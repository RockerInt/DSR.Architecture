using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Dsr.Architecture.Application;
using Dsr.Architecture.Application.Messaging;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability.V2;
using Dsr.Architecture.Infrastructure.EDA.Consumers;
using Dsr.Architecture.Persistence.Abstractions;

namespace Dsr.Architecture.Eda.Tests.Consumers;

/// <summary>
/// Behavioral checks of <see cref="UseCaseConsumerDispatcher"/> against a dispatcher and
/// integration-event handlers composed by the real DI container (<c>AddDsrApplication</c> over this
/// assembly, ValidateOnBuild + ValidateScopes). The bridge is built from the container-resolved
/// <see cref="IUseCaseDispatcher"/>; it has no framework registration (FS-REL-02d).
/// Only the retry policy and persistence seams are test doubles.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Category", "EDA")]
public sealed class UseCaseConsumerDispatcherTests
{
    private static readonly Guid FixedMessageId = new("0198f0a0-0000-7000-8000-000000000001");
    private static readonly Guid FixedCorrelationId = new("0198f0a0-0000-7000-8000-0000000000c1");
    private static readonly DateTime FixedOccurredAtUtc = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    [Fact]
    public async Task DispatchAsync_ShouldReturnHandlerResult_WhenHandlerSucceeds()
    {
        var script = new HandlerScript { Behavior = (_, _) => Task.FromResult(Outcome<MessageDispatchResult>.Success(MessageDispatchResult.Ok())) };
        var policy = new RecordingRetryPolicy(RetryDecision.DeadLetter);
        await using var provider = BuildProvider(script, policy);
        using var scope = provider.CreateScope();
        var bridge = CreateBridge(scope.ServiceProvider);

        var result = await bridge.DispatchAsync(NewEvent(), NewContext("msg-success"), CancellationToken.None).ConfigureAwait(false);

        result.Success.Should().BeTrue();
        script.Invocations.Should().Be(1);
        policy.Outcomes.Should().BeEmpty("a successful outcome is never routed through the retry policy");
    }

    [Fact]
    public async Task DispatchAsync_ShouldReturnHandlerResultOnce_WhenSameMessageDeliveredTwice()
    {
        // K.2.13: same message delivered twice; the idempotency behavior replays the stored outcome.
        var script = new HandlerScript { Behavior = (_, _) => Task.FromResult(Outcome<MessageDispatchResult>.Success(MessageDispatchResult.Ok())) };
        var policy = new RecordingRetryPolicy(RetryDecision.DeadLetter);
        await using var provider = BuildProvider(script, policy);

        MessageDispatchResult first;
        MessageDispatchResult second;
        using (var scope = provider.CreateScope())
        {
            first = await CreateBridge(scope.ServiceProvider)
                .DispatchAsync(NewEvent(), NewContext("msg-dup"), CancellationToken.None).ConfigureAwait(false);
        }

        using (var scope = provider.CreateScope())
        {
            second = await CreateBridge(scope.ServiceProvider)
                .DispatchAsync(NewEvent(), NewContext("msg-dup"), CancellationToken.None).ConfigureAwait(false);
        }

        first.Success.Should().BeTrue();
        second.Should().BeEquivalentTo(first);
        script.Invocations.Should().Be(1, "the handler must not run again for a duplicate delivery");
    }

    [Fact]
    public async Task DispatchAsync_ShouldRouteFailureThroughRetryPolicy_WhenHandlerReturnsFailure()
    {
        var failure = new Error(new ErrorCode("test", "failure"), ErrorCategory.Unavailable, "transient failure");
        var script = new HandlerScript { Behavior = (_, _) => Task.FromResult(Outcome<MessageDispatchResult>.Failure(failure)) };
        var delay = TimeSpan.FromSeconds(7);
        var policy = new RecordingRetryPolicy(RetryDecision.Retry(delay, "retry-me"));
        await using var provider = BuildProvider(script, policy);
        using var scope = provider.CreateScope();

        var result = await CreateBridge(scope.ServiceProvider)
            .DispatchAsync(NewEvent(), NewContext("msg-failure", deliveryAttempt: 3), CancellationToken.None).ConfigureAwait(false);

        result.Success.Should().BeFalse();
        result.Retry.Should().BeTrue();
        result.RetryDelay.Should().Be(delay);
        result.Reason.Should().Contain("test.failure").And.Contain("retry-me");
        policy.Attempts.Should().ContainSingle().Which.Should().Be(3);
        policy.Outcomes.Should().ContainSingle();
    }

    [Fact]
    public async Task DispatchAsync_ShouldDeadLetter_WhenPolicyDecidesNotToRetry()
    {
        var failure = new Error(new ErrorCode("test", "permanent"), ErrorCategory.Validation, "permanent failure");
        var script = new HandlerScript { Behavior = (_, _) => Task.FromResult(Outcome<MessageDispatchResult>.Failure(failure)) };
        var policy = new RecordingRetryPolicy(RetryDecision.Stop);
        await using var provider = BuildProvider(script, policy);
        using var scope = provider.CreateScope();

        var result = await CreateBridge(scope.ServiceProvider)
            .DispatchAsync(NewEvent(), NewContext("msg-permanent"), CancellationToken.None).ConfigureAwait(false);

        result.Success.Should().BeFalse();
        result.Retry.Should().BeFalse();
        result.Reason.Should().Contain("test.permanent");
        policy.Attempts.Should().ContainSingle().Which.Should().Be(1, "a non-positive delivery attempt is classified as attempt 1");
    }

    [Fact]
    public async Task DispatchAsync_ShouldClassifyAsCritical_WhenHandlerThrows()
    {
        var script = new HandlerScript { Behavior = (_, _) => throw new InvalidOperationException("handler boom") };
        var policy = new RecordingRetryPolicy(RetryDecision.DeadLetter);
        await using var provider = BuildProvider(script, policy);
        using var scope = provider.CreateScope();

        var result = await CreateBridge(scope.ServiceProvider)
            .DispatchAsync(NewEvent(), NewContext("msg-throw"), CancellationToken.None).ConfigureAwait(false);

        result.Success.Should().BeFalse();
        result.Retry.Should().BeFalse();
        var classified = policy.Outcomes.Should().ContainSingle().Subject;
        classified.IsFailure.Should().BeTrue();
        classified.Errors.Should().NotBeNullOrEmpty();
        classified.Errors![0].Category.Should().Be(ErrorCategory.Critical);
    }

    [Fact]
    public async Task DispatchAsync_ShouldRethrow_WhenCallerCancels()
    {
        var script = new HandlerScript
        {
            Behavior = (_, token) =>
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult(Outcome<MessageDispatchResult>.Success(MessageDispatchResult.Ok()));
            },
        };
        var policy = new RecordingRetryPolicy(RetryDecision.DeadLetter);
        await using var provider = BuildProvider(script, policy);
        using var scope = provider.CreateScope();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync().ConfigureAwait(false);

        var act = () => CreateBridge(scope.ServiceProvider)
            .DispatchAsync(NewEvent(), NewContext("msg-cancel"), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
        policy.Outcomes.Should().BeEmpty("cancellation is never classified as a delivery failure");
    }

    [Fact]
    public void InfrastructureEda_ShouldNotReferenceMediatR_WhenInspectingReferencedAssemblies()
    {
        var referenced = typeof(UseCaseConsumerDispatcher).Assembly.GetReferencedAssemblies();

        referenced.Select(a => a.Name).Should().NotContain(
            name => name != null && name.StartsWith("MediatR", StringComparison.OrdinalIgnoreCase));
    }

    private static UseCaseConsumerDispatcher CreateBridge(IServiceProvider scopedProvider) =>
        ActivatorUtilities.CreateInstance<UseCaseConsumerDispatcher>(scopedProvider);

    private static ServiceProvider BuildProvider(HandlerScript script, RecordingRetryPolicy policy)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(script);
        services.AddSingleton<IConsumerRetryPolicy>(policy);
        services.AddSingleton<IIdempotencyStore, InMemoryIdempotencyStore>();
        services.AddScoped<ITransactionalUnitOfWork, PassThroughUnitOfWork>();
        services.AddScoped<IDomainEventCollector, EmptyDomainEventCollector>();
        services.AddScoped<Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher, NoOpDomainEventDispatcher>();

        var configuration = new ConfigurationBuilder().Build();
#pragma warning disable IL2026, IL3050 // test composition: the scan is the behavior under test
        services.AddDsrApplication(configuration, typeof(UseCaseConsumerDispatcherTests).Assembly);
#pragma warning restore IL2026, IL3050

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });
    }

    private static TestIntegrationEvent NewEvent() => new(FixedMessageId, FixedOccurredAtUtc);

    private static TestMessageContext NewContext(string messageId, int deliveryAttempt = 0) =>
        new(messageId, deliveryAttempt);

    internal sealed record TestIntegrationEvent(Guid MessageId, DateTime OccurredAtUtc) : IIntegrationEvent
    {
        public string MessageType => "urn:dsr:tests:consumer-bridge";
        public int SchemaVersion => 1;
    }

    internal sealed class TestMessageContext(string messageId, int deliveryAttempt) : IMessageContext
    {
        public string MessageId { get; } = messageId;
        public string CorrelationId { get; } = FixedCorrelationId.ToString();
        public int DeliveryAttempt { get; } = deliveryAttempt;

        public EnvelopeHeaders Headers { get; } = new()
        {
            MessageId = FixedMessageId,
            MessageType = "urn:dsr:tests:consumer-bridge",
            SchemaVersion = 1,
            CorrelationId = FixedCorrelationId,
            Topic = "tests.consumer-bridge",
            ContentType = "application/json",
            OccurredAtUtc = FixedOccurredAtUtc,
        };
    }

    /// <summary>Per-test script driving the container-composed handler. Registered per container, never shared.</summary>
    internal sealed class HandlerScript
    {
        private int _invocations;

        public required Func<MessageEnvelope<TestIntegrationEvent>, CancellationToken, Task<Outcome<MessageDispatchResult>>> Behavior { get; init; }

        public int Invocations => Volatile.Read(ref _invocations);

        public Task<Outcome<MessageDispatchResult>> RunAsync(MessageEnvelope<TestIntegrationEvent> envelope, CancellationToken token)
        {
            Interlocked.Increment(ref _invocations);
            return Behavior(envelope, token);
        }
    }

    /// <summary>Found by the <c>AddDsrApplication</c> assembly scan.</summary>
    internal sealed class ScriptedIntegrationEventHandler(HandlerScript script) : IIntegrationEventHandler<TestIntegrationEvent>
    {
        public Task<Outcome<MessageDispatchResult>> HandleAsync(
            MessageEnvelope<TestIntegrationEvent> useCase,
            CancellationToken cancellationToken) =>
            script.RunAsync(useCase, cancellationToken);
    }

    internal sealed class RecordingRetryPolicy(RetryDecision decision) : IConsumerRetryPolicy
    {
        private readonly List<IResult> _outcomes = [];
        private readonly List<int> _attempts = [];

        public IReadOnlyList<Outcome<MessageDispatchResult>> Outcomes =>
            _outcomes.OfType<Outcome<MessageDispatchResult>>().ToArray();

        public IReadOnlyList<int> Attempts => _attempts;

        public RetryDecision Classify(IResult outcome, int attempt)
        {
            _outcomes.Add(outcome);
            _attempts.Add(attempt);
            return decision;
        }
    }

    internal sealed class PassThroughUnitOfWork : ITransactionalUnitOfWork
    {
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default) =>
            operation(cancellationToken);

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);

        public void Dispose()
        {
        }
    }

    internal sealed class EmptyDomainEventCollector : IDomainEventCollector
    {
        private readonly List<IDomainEvent> _pending = [];
        public IReadOnlyCollection<IDomainEvent> Pending => _pending;
        public void Collect(IDomainEvent domainEvent) => _pending.Add(domainEvent);
        public void Clear() => _pending.Clear();
    }

    internal sealed class NoOpDomainEventDispatcher : Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher
    {
        public Task DispatchAsync(IReadOnlyCollection<IDomainEvent> events, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
