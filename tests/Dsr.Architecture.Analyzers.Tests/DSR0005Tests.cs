using FluentAssertions;
using Xunit;

namespace Dsr.Architecture.Analyzers.Tests;

public sealed class DSR0005Tests
{
    [Fact]
    public void Flags_IEventPublisher_CtorInjection_In_PipelineBehavior()
    {
        const string source = """
            using System.Threading;
            using System.Threading.Tasks;
            using Dsr.Architecture.Application.Abstractions;
            using MediatR;

            namespace App.Behaviors
            {
                public sealed class LeakingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
                {
                    private readonly IEventPublisher _publisher;
                    public LeakingBehavior(IEventPublisher publisher) => _publisher = publisher;

                    public Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
                        => next(ct);
                }
            }
            """;

        var diags = AnalyzerTestHarness.RunAnalyzer(
            new DSR0005_EventPublisherInPipelineBehaviorAnalyzer(), source);

        diags.Should().Contain(d => d.Id == "DSR0005");
    }

    [Fact]
    public void Flags_IEventPublisher_Used_In_Method_Body()
    {
        const string source = """
            using System.Threading;
            using System.Threading.Tasks;
            using Dsr.Architecture.Application.Abstractions;
            using MediatR;

            namespace App.Behaviors
            {
                public sealed class BodyLeakingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
                {
                    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
                    {
                        IEventPublisher? p = null; // Reference inside a behavior body is still a leak.
                        return await next(ct);
                    }
                }
            }
            """;

        var diags = AnalyzerTestHarness.RunAnalyzer(
            new DSR0005_EventPublisherInPipelineBehaviorAnalyzer(), source);

        diags.Should().Contain(d => d.Id == "DSR0005");
    }

    [Fact]
    public void Ignores_IEventPublisher_Outside_PipelineBehavior()
    {
        const string source = """
            using System.Threading;
            using System.Threading.Tasks;
            using Dsr.Architecture.Application.Abstractions;

            namespace App.Relays
            {
                public sealed class OutboxRelay
                {
                    private readonly IEventPublisher _publisher;
                    public OutboxRelay(IEventPublisher publisher) => _publisher = publisher;
                }
            }
            """;

        var diags = AnalyzerTestHarness.RunAnalyzer(
            new DSR0005_EventPublisherInPipelineBehaviorAnalyzer(), source);

        diags.Should().BeEmpty("IEventPublisher is legal outside MediatR's pipeline surface.");
    }
}
