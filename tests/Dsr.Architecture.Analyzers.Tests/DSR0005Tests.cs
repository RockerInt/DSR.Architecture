using Dsr.Architecture.Analyzers.Tests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace Dsr.Architecture.Analyzers.Tests;

/// <summary>
/// DSR0005 tests compile consumer source against metadata references of the built framework
/// assemblies (framework <c>IUseCaseBehavior</c> resolves in the real Application assembly).
/// The MediatR interface is supplied by a separately compiled in-memory stub assembly named
/// "MediatR", never a package: no project references MediatR.
/// </summary>
public sealed class DSR0005Tests
{
    private const string MediatRStubAssemblyName = "MediatR";

    private const string MediatRStubSource = """
        namespace MediatR
        {
            using System.Threading;
            using System.Threading.Tasks;

            public delegate Task<TResponse> RequestHandlerDelegate<TResponse>(CancellationToken ct = default);

            public interface IPipelineBehavior<TRequest, TResponse>
            {
                Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken);
            }
        }
        """;

    private static readonly IReadOnlyDictionary<string, string> MediatRStub =
        new Dictionary<string, string> { [MediatRStubAssemblyName] = MediatRStubSource };

    private static System.Collections.Immutable.ImmutableArray<Microsoft.CodeAnalysis.Diagnostic> RunWithMediatR(string source)
        => MetadataReferenceAnalyzerRunner.Run(new DSR0005_EventPublisherInPipelineBehaviorAnalyzer(), source, MediatRStub);

    private static System.Collections.Immutable.ImmutableArray<Microsoft.CodeAnalysis.Diagnostic> RunFrameworkOnly(string source)
        => MetadataReferenceAnalyzerRunner.Run(new DSR0005_EventPublisherInPipelineBehaviorAnalyzer(), source);

    // ---- MediatR IPipelineBehavior (stub assembly) -------------------------------------------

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

        var diags = RunWithMediatR(source);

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

        var diags = RunWithMediatR(source);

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

        var diags = RunWithMediatR(source);

        diags.Should().BeEmpty("IEventPublisher is legal outside the use-case pipeline surface.");
    }

    // ---- Framework IUseCaseBehavior (real built Application assembly) ------------------------

    [Fact]
    public void Flags_IEventPublisher_CtorInjection_In_UseCaseBehavior()
    {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using Dsr.Architecture.Application.Abstractions;
            using Dsr.Architecture.Application.UseCases;
            using Dsr.Architecture.Result;

            namespace App.Behaviors
            {
                public sealed class LeakingUseCaseBehavior<TUseCase, TResponse> : IUseCaseBehavior<TUseCase, TResponse>
                    where TUseCase : IUseCase<TResponse>
                    where TResponse : IResult
                {
                    private readonly IEventPublisher _publisher;
                    public LeakingUseCaseBehavior(IEventPublisher publisher) => _publisher = publisher;

                    public Task<TResponse> HandleAsync(
                        TUseCase useCase, Func<CancellationToken, Task<TResponse>> next, CancellationToken cancellationToken)
                        => next(cancellationToken);
                }
            }
            """;

        var diags = RunFrameworkOnly(source);

        diags.Should().Contain(d => d.Id == "DSR0005");
    }

    [Fact]
    public void Flags_IEventPublisher_Used_In_UseCaseBehavior_Method_Body()
    {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using Dsr.Architecture.Application.Abstractions;
            using Dsr.Architecture.Application.UseCases;
            using Dsr.Architecture.Result;

            namespace App.Behaviors
            {
                public sealed class BodyLeakingUseCaseBehavior<TUseCase, TResponse> : IUseCaseBehavior<TUseCase, TResponse>
                    where TUseCase : IUseCase<TResponse>
                    where TResponse : IResult
                {
                    public async Task<TResponse> HandleAsync(
                        TUseCase useCase, Func<CancellationToken, Task<TResponse>> next, CancellationToken cancellationToken)
                    {
                        IEventPublisher? p = null; // Reference inside a behavior body is still a leak.
                        return await next(cancellationToken);
                    }
                }
            }
            """;

        var diags = RunFrameworkOnly(source);

        diags.Should().Contain(d => d.Id == "DSR0005");
    }

    [Fact]
    public void Flags_UseCaseBehavior_When_MediatR_Is_Absent_From_Compilation()
    {
        // Guards the REL-066 masking class: the analyzer must stay active when MediatR is gone.
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using Dsr.Architecture.Application.Abstractions;
            using Dsr.Architecture.Application.UseCases;
            using Dsr.Architecture.Result;

            namespace App.Behaviors
            {
                public sealed class NoMediatRBehavior<TUseCase, TResponse> : IUseCaseBehavior<TUseCase, TResponse>
                    where TUseCase : IUseCase<TResponse>
                    where TResponse : IResult
                {
                    public NoMediatRBehavior(IEventPublisher publisher) { }

                    public Task<TResponse> HandleAsync(
                        TUseCase useCase, Func<CancellationToken, Task<TResponse>> next, CancellationToken cancellationToken)
                        => next(cancellationToken);
                }
            }
            """;

        var diags = MetadataReferenceAnalyzerRunner.Run(
            new DSR0005_EventPublisherInPipelineBehaviorAnalyzer(),
            source,
            new Dictionary<string, string> { [MediatRStubAssemblyName] = "namespace Unrelated { public sealed class Marker { } }" });

        diags.Should().Contain(d => d.Id == "DSR0005");
    }

    // ---- Controls ----------------------------------------------------------------------------

    [Fact]
    public void Ignores_UseCaseBehavior_Without_IEventPublisher()
    {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using Dsr.Architecture.Application.UseCases;
            using Dsr.Architecture.Result;

            namespace App.Behaviors
            {
                public sealed class CleanBehavior<TUseCase, TResponse> : IUseCaseBehavior<TUseCase, TResponse>
                    where TUseCase : IUseCase<TResponse>
                    where TResponse : IResult
                {
                    public Task<TResponse> HandleAsync(
                        TUseCase useCase, Func<CancellationToken, Task<TResponse>> next, CancellationToken cancellationToken)
                        => next(cancellationToken);
                }
            }
            """;

        var diags = RunFrameworkOnly(source);

        diags.Should().BeEmpty("a behavior that does not touch IEventPublisher is legal");
    }

    [Fact]
    public void Ignores_IEventPublisher_In_NonBehavior_Compiled_Against_Built_Framework_Assemblies()
    {
        const string source = """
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

        var diags = RunFrameworkOnly(source);

        diags.Should().BeEmpty("IEventPublisher is legal outside the use-case pipeline surface.");
    }

    // ---- Descriptor --------------------------------------------------------------------------

    [Fact]
    public void Descriptor_Text_Does_Not_Name_MediatR_And_Id_Is_Unchanged()
    {
        var descriptor = new DSR0005_EventPublisherInPipelineBehaviorAnalyzer().SupportedDiagnostics.Single();

        descriptor.Id.Should().Be("DSR0005");
        descriptor.Title.ToString().Should().NotContain("MediatR");
        descriptor.MessageFormat.ToString().Should().NotContain("MediatR");
    }
}
