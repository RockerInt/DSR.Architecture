using FluentAssertions;
using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Behaviors;
using Dsr.Architecture.Application.Tests.Infrastructure;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Dispatching;

/// <summary>
/// Composition tests: the real <c>AddDsrApplication</c> container (ValidateOnBuild
/// and ValidateScopes on) with recording seams for the persistence boundary.
/// Nothing in the dispatcher or the behaviors is mocked (§R.5).
/// </summary>
public sealed class UseCaseDispatcherCompositionTests
{
    private static readonly string[] ExpectedCommandOrder =
    [
        "Validation", "Authorization", "Logging:begin", "Idempotency:begin", "Transaction:begin",
        "HandlerCtor", "Handler", "DomainEventDispatch", "Transaction:end", "Idempotency:complete",
        "Metrics", "Logging:end",
    ];

    private static readonly string[] ExpectedQueryOrder =
    [
        "Validation", "Authorization", "Logging:begin", "HandlerCtor", "Handler", "Metrics", "Logging:end",
    ];

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Command_Reaches_Handler_Through_All_Behaviors_In_Pinned_Order()
    {
        using var host = Host.Build();
        using var scope = host.Provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>()
            .SendAsync(new ProbeCommand("key-1", ProbeMode.Succeed))
            .ConfigureAwait(false);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be("handled");
        host.Recorder.Names.Should().Equal(ExpectedCommandOrder);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Query_Sees_Only_The_Behaviors_That_Apply_To_Queries()
    {
        using var host = Host.Build();
        using var scope = host.Provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>()
            .SendAsync(new ProbeQuery(ProbeMode.Succeed))
            .ConfigureAwait(false);

        result.IsSuccess.Should().BeTrue();
        host.Recorder.Names.Should().Equal(ExpectedQueryOrder);
        host.Recorder.Names.Should().NotContain(["Idempotency:begin", "Transaction:begin", "DomainEventDispatch"]);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Handler_Is_Constructed_After_Every_Behavior_And_Inside_The_Unit_Of_Work()
    {
        // Decision 13: the handler is resolved at the innermost step, so a handler
        // that touches the unit of work in its constructor sees the active transaction.
        using var host = Host.Build();
        using var scope = host.Provider.CreateScope();

        await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>()
            .SendAsync(new ProbeCommand("key-2", ProbeMode.Succeed))
            .ConfigureAwait(false);

        var events = host.Recorder.Events;
        var ctorIndex = events.ToList().FindIndex(e => e.Name == "HandlerCtor");
        ctorIndex.Should().BeGreaterThan(0);
        events[ctorIndex].InTransaction.Should().BeTrue(
            "the handler must be constructed while ExecuteInTransactionAsync is active");
        events.Take(ctorIndex).Select(e => e.Name).Should().Equal(
            "Validation", "Authorization", "Logging:begin", "Idempotency:begin", "Transaction:begin");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Query_Handler_Exception_Reaches_ExceptionHandlingBehavior_Inside_Metrics_And_Logging()
    {
        using var host = Host.Build();
        using var scope = host.Provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>()
            .SendAsync(new ProbeQuery(ProbeMode.Throw))
            .ConfigureAwait(false);

        result.IsSuccess.Should().BeFalse();
        result.PrimaryCategory.Should().Be(ErrorCategory.Critical);
        host.Recorder.Names.Should().Equal(
            "Validation", "Authorization", "Logging:begin", "HandlerCtor", "Handler", "Metrics", "Logging:end");
        host.Metrics.Successes.Should().Equal(false);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Command_Handler_Exception_Is_Translated_To_A_Critical_Failure()
    {
        using var host = Host.Build();
        using var scope = host.Provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>()
            .SendAsync(new ProbeCommand("key-3", ProbeMode.Throw))
            .ConfigureAwait(false);

        result.IsSuccess.Should().BeFalse();
        result.PrimaryCategory.Should().Be(ErrorCategory.Critical);
        host.Recorder.Names.Should().Contain("Transaction:end").And.NotContain("DomainEventDispatch");
        host.Metrics.Successes.Should().Equal(false);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Cancellation_Token_Reaches_The_Handler_Through_Command_Pipeline()
    {
        using var host = Host.Build();
        using var scope = host.Provider.CreateScope();
        using var cts = new CancellationTokenSource();

        await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>()
            .SendAsync(new ProbeCommand("key-4", ProbeMode.Succeed), cts.Token)
            .ConfigureAwait(false);

        host.Recorder.HandlerToken.Should().Be(cts.Token);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Cancellation_Surfaces_As_OperationCanceledException_Not_A_Failure_Outcome()
    {
        using var host = Host.Build();
        using var scope = host.Provider.CreateScope();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync().ConfigureAwait(false);

        var act = () => scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>()
            .SendAsync(new ProbeQuery(ProbeMode.ObserveToken), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
        host.Recorder.HandlerToken.Should().Be(cts.Token);
        host.Recorder.Names.Should().Contain("Logging:threw");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SendAsync_Rejects_A_Null_Use_Case()
    {
        using var host = Host.Build();
        using var scope = host.Provider.CreateScope();

        var act = () => scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>()
            .SendAsync<Outcome<string>>(null!);

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void No_Service_Descriptor_Names_MediatR()
    {
        using var host = Host.Build();

        var offenders = host.Services
            .SelectMany(d => new[] { d.ServiceType, d.ImplementationType })
            .Where(t => t is not null)
            .Where(t => t!.FullName!.Contains("MediatR", StringComparison.OrdinalIgnoreCase)
                     || t.Assembly.GetName().Name!.Contains("MediatR", StringComparison.OrdinalIgnoreCase))
            .Select(t => t!.FullName)
            .ToArray();

        offenders.Should().BeEmpty("the dispatcher must not register or depend on any MediatR type");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Repeated_Registration_Registers_Each_Behavior_Once_In_Pinned_Order()
    {
        using var host = Host.Build(registrationCalls: 2);

        var behaviorTypes = host.Services
            .Where(d => d.ServiceType == typeof(IUseCaseBehavior<,>))
            .Select(d => d.ImplementationType)
            .ToArray();

        behaviorTypes.Should().Equal(
            typeof(ValidationBehavior<,>),
            typeof(AuthorizationBehavior<,>),
            typeof(LoggingBehavior<,>),
            typeof(MetricsBehavior<,>),
            typeof(ExceptionHandlingBehavior<,>),
            typeof(IdempotencyBehavior<,>),
            typeof(TransactionBehavior<,>),
            typeof(DomainEventDispatchBehavior<,>));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Repeated_Registration_Runs_Each_Behavior_Once_Per_Dispatch()
    {
        using var host = Host.Build(registrationCalls: 2);
        using var scope = host.Provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>()
            .SendAsync(new ProbeCommand("key-1", ProbeMode.Succeed))
            .ConfigureAwait(false);

        result.IsSuccess.Should().BeTrue();
        host.Recorder.Names.Should().Equal(ExpectedCommandOrder);
    }

    internal enum ProbeMode { Succeed, Throw, ObserveToken }

    internal sealed record ProbeCommand(string IdempotencyKey, ProbeMode Mode)
        : ICommand<Outcome<string>>, IIdempotentCommand;

    internal sealed record ProbeQuery(ProbeMode Mode) : IQuery<Outcome<string>>;

    internal sealed class ProbeCommandHandler : IUseCaseHandler<ProbeCommand, Outcome<string>>
    {
        private readonly PipelineOrderRecorder _recorder;
        private readonly IDomainEventCollector _collector;

        public ProbeCommandHandler(PipelineOrderRecorder recorder, IDomainEventCollector collector)
        {
            _recorder = recorder;
            _collector = collector;
            _recorder.Record("HandlerCtor");
        }

        public Task<Outcome<string>> HandleAsync(ProbeCommand useCase, CancellationToken cancellationToken)
        {
            _recorder.Record("Handler");
            _recorder.HandlerToken = cancellationToken;
            if (useCase.Mode == ProbeMode.Throw) throw new InvalidOperationException("probe failure");

            _collector.Collect(new ProbeDomainEvent(new EventMetadata(Guid.Empty, null)));
            return Task.FromResult(Outcome<string>.Success("handled"));
        }
    }

    internal sealed class ProbeQueryHandler : IUseCaseHandler<ProbeQuery, Outcome<string>>
    {
        private readonly PipelineOrderRecorder _recorder;

        public ProbeQueryHandler(PipelineOrderRecorder recorder)
        {
            _recorder = recorder;
            _recorder.Record("HandlerCtor");
        }

        public Task<Outcome<string>> HandleAsync(ProbeQuery useCase, CancellationToken cancellationToken)
        {
            _recorder.Record("Handler");
            _recorder.HandlerToken = cancellationToken;
            if (useCase.Mode == ProbeMode.Throw) throw new InvalidOperationException("probe failure");
            if (useCase.Mode == ProbeMode.ObserveToken) cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(Outcome<string>.Success("handled"));
        }
    }

    private sealed class Host : IDisposable
    {
        private Host(ServiceProvider provider, IServiceCollection services)
        {
            Provider = provider;
            Services = services;
        }

        public ServiceProvider Provider { get; }
        public IServiceCollection Services { get; }
        public PipelineOrderRecorder Recorder => Provider.GetRequiredService<PipelineOrderRecorder>();
        public RecordingMetricsSink Metrics => Provider.GetRequiredService<RecordingMetricsSink>();

        public static Host Build(int registrationCalls = 1)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<PipelineOrderRecorder>();
            services.AddSingleton<ILoggerProvider, RecordingLoggerProvider>();
            services.AddSingleton<RecordingMetricsSink>();
            services.AddSingleton<IUseCaseMetrics>(sp => sp.GetRequiredService<RecordingMetricsSink>());
            services.AddSingleton<IIdempotencyStore, RecordingIdempotencyStore>();
            services.AddScoped<ITransactionalUnitOfWork, RecordingUnitOfWork>();
            services.AddScoped<IDomainEventCollector, RecordingDomainEventCollector>();
            services.AddScoped<Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher, RecordingDomainEventDispatcher>();
            services.AddScoped<IValidator<ProbeCommand>, RecordingValidator<ProbeCommand>>();
            services.AddScoped<IValidator<ProbeQuery>, RecordingValidator<ProbeQuery>>();
            services.AddScoped<IUseCaseAuthorizer<ProbeCommand>, RecordingAuthorizer<ProbeCommand>>();
            services.AddScoped<IUseCaseAuthorizer<ProbeQuery>, RecordingAuthorizer<ProbeQuery>>();

            var configuration = new ConfigurationBuilder().Build();
            for (var call = 0; call < registrationCalls; call++)
            {
                services.AddDsrApplication(
                    configuration,
                    typeof(UseCaseDispatcherCompositionTests).Assembly);
            }

            var provider = services.BuildServiceProvider(
                new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
            return new Host(provider, services);
        }

        public void Dispose() => Provider.Dispose();
    }
}
