using FluentAssertions;
using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Tests.Infrastructure;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Dispatching;

/// <summary>
/// Failure-path tests through <c>IUseCaseDispatcher.SendAsync</c> on the real
/// <c>AddDsrApplication</c> container (ValidateOnBuild, ValidateScopes). Only the
/// persistence seams are recording doubles; the dispatcher and behaviors are real (§R.5).
/// The QA-02 fixture is compiled in memory so the test assembly scan stays valid.
/// </summary>
public sealed class UseCaseDispatcherFailurePathTests
{
    private const string DualResponseSource = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;
        using Dsr.Architecture.Application.UseCases;
        using Dsr.Architecture.Result;

        namespace Fx.Dual;

        public sealed record DualResponse() : IUseCase<Outcome<string>>, IUseCase<Outcome<int>>;

        public sealed class DualResponseHandler : IUseCaseHandler<DualResponse, Outcome<string>>
        {
            public Task<Outcome<string>> HandleAsync(DualResponse useCase, CancellationToken cancellationToken) =>
                Task.FromResult(Outcome<string>.Success("handled"));
        }
        """;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Validation_Failure_Short_Circuits_Through_SendAsync_And_The_Handler_Is_Never_Constructed()
    {
        using var host = Host.Build(typeof(UseCaseDispatcherFailurePathTests).Assembly);
        using var scope = host.Provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>()
            .SendAsync(new InvalidQuery())
            .ConfigureAwait(false);

        result.IsSuccess.Should().BeFalse();
        result.PrimaryCategory.Should().Be(ErrorCategory.Validation);
        host.Recorder.Names.Should().BeEmpty(
            "validation fails first, so neither the handler constructor nor any later step may run");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Authorization_Failure_Short_Circuits_Through_SendAsync_And_The_Handler_Is_Never_Constructed()
    {
        using var host = Host.Build(typeof(UseCaseDispatcherFailurePathTests).Assembly);
        using var scope = host.Provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>()
            .SendAsync(new ForbiddenQuery())
            .ConfigureAwait(false);

        result.IsSuccess.Should().BeFalse();
        result.PrimaryCategory.Should().Be(ErrorCategory.Forbidden);
        host.Recorder.Names.Should().Equal(["Authorizer"],
            "only the authorizer ran; the handler constructor must not be reached");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SendAsync_With_A_Response_Type_Other_Than_The_Registered_One_Throws_Naming_Both_Types()
    {
        using var fixture = CompiledAssembly.Compile("Fx.DualResponse", DualResponseSource);
        using var host = Host.Build(fixture.Assembly);
        using var scope = host.Provider.CreateScope();
        var useCase = Activator.CreateInstance(fixture.GetType("Fx.Dual.DualResponse"))!;
        var dispatcher = scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>();

        var act = () => dispatcher.SendAsync((IUseCase<Outcome<int>>)useCase);

        var thrown = await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
        thrown.Which.Message.Should()
            .Contain("Fx.Dual.DualResponse")
            .And.Contain("different response type")
            .And.Contain(typeof(Outcome<int>).FullName!);
        host.Recorder.Names.Should().BeEmpty();
    }

    internal sealed record InvalidQuery : IQuery<Outcome<string>>;

    internal sealed record ForbiddenQuery : IQuery<Outcome<string>>;

    internal sealed class InvalidQueryHandler : IUseCaseHandler<InvalidQuery, Outcome<string>>
    {
        public InvalidQueryHandler(PipelineOrderRecorder recorder) => recorder.Record("HandlerCtor");

        public Task<Outcome<string>> HandleAsync(InvalidQuery useCase, CancellationToken cancellationToken) =>
            Task.FromResult(Outcome<string>.Success("handled"));
    }

    internal sealed class ForbiddenQueryHandler : IUseCaseHandler<ForbiddenQuery, Outcome<string>>
    {
        public ForbiddenQueryHandler(PipelineOrderRecorder recorder) => recorder.Record("HandlerCtor");

        public Task<Outcome<string>> HandleAsync(ForbiddenQuery useCase, CancellationToken cancellationToken) =>
            Task.FromResult(Outcome<string>.Success("handled"));
    }

    internal sealed class FailingValidator : AbstractValidator<InvalidQuery>
    {
        public FailingValidator() => RuleFor(_ => _).Must(_ => false).WithMessage("always invalid");
    }

    internal sealed class DenyingAuthorizer(PipelineOrderRecorder recorder) : IUseCaseAuthorizer<ForbiddenQuery>
    {
        public Task<Outcome> AuthorizeAsync(ForbiddenQuery request, CancellationToken cancellationToken)
        {
            recorder.Record("Authorizer");
            return Task.FromResult(Outcome.Failure(
                new Error(ErrorCatalog.AuthzForbidden, ErrorCategory.Forbidden, "denied")));
        }
    }

    private sealed class Host : IDisposable
    {
        private Host(ServiceProvider provider) => Provider = provider;

        public ServiceProvider Provider { get; }
        public PipelineOrderRecorder Recorder => Provider.GetRequiredService<PipelineOrderRecorder>();

        public static Host Build(System.Reflection.Assembly assembly)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<PipelineOrderRecorder>();
            services.AddSingleton<RecordingMetricsSink>();
            services.AddSingleton<IUseCaseMetrics>(sp => sp.GetRequiredService<RecordingMetricsSink>());
            services.AddSingleton<IIdempotencyStore, RecordingIdempotencyStore>();
            services.AddScoped<ITransactionalUnitOfWork, RecordingUnitOfWork>();
            services.AddScoped<IDomainEventCollector, RecordingDomainEventCollector>();
            services.AddScoped<Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher, RecordingDomainEventDispatcher>();
            services.AddScoped<IValidator<InvalidQuery>, FailingValidator>();
            services.AddScoped<IUseCaseAuthorizer<ForbiddenQuery>, DenyingAuthorizer>();

            services.AddDsrApplication(new ConfigurationBuilder().Build(), assembly);

            return new Host(services.BuildServiceProvider(
                new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }));
        }

        public void Dispose() => Provider.Dispose();
    }
}
