using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;
using Dsr.Architecture.Application.Tests.Infrastructure;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Dispatching;

/// <summary>
/// C-1 regressions: the one-handler guarantee holds across repeated
/// <c>AddDsrApplication</c> calls on one container. Duplicates fail at the
/// introducing call, missing handlers fail at host start (or at first dispatcher
/// resolution without a host). Real MS.DI (ValidateOnBuild, ValidateScopes) and a
/// real generic host (§R.5). Broken fixtures are compiled in memory only.
/// </summary>
public sealed class UseCaseCrossCallCompositionTests
{
    private const string Header = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;
        using Dsr.Architecture.Application.UseCases;
        using Dsr.Architecture.Result;
        """;

    private static readonly ServiceProviderOptions StrictProvider =
        new() { ValidateOnBuild = true, ValidateScopes = true };

    [Fact]
    [Trait("Category", "Integration")]
    public void Duplicate_Handlers_Across_Calls_Fail_At_The_Introducing_Call_Naming_Both_Handlers_And_Both_Sources()
    {
        using var first = CompiledAssembly.Compile("Fx.DupA", Header + """

            namespace Fx.Dup;

            public sealed record Twice() : IQuery<Outcome<string>>;

            public sealed class FirstHandler : IUseCaseHandler<Twice, Outcome<string>>
            {
                public Task<Outcome<string>> HandleAsync(Twice useCase, CancellationToken cancellationToken) =>
                    Task.FromResult(Outcome<string>.Success("1"));
            }
            """);
        using var second = CompiledAssembly.Compile("Fx.DupB", Header + """

            namespace Fx.Dup;

            public sealed class SecondHandler : IUseCaseHandler<Twice, Outcome<string>>
            {
                public Task<Outcome<string>> HandleAsync(Twice useCase, CancellationToken cancellationToken) =>
                    Task.FromResult(Outcome<string>.Success("2"));
            }
            """, [first]);

        var services = NewServices();
        services.AddDsrApplication(new ConfigurationBuilder().Build(), first.Assembly);

        var act = () => services.AddDsrApplication(new ConfigurationBuilder().Build(), second.Assembly);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Fx.Dup.Twice*")
            .WithMessage("*Fx.Dup.FirstHandler*")
            .WithMessage("*Fx.Dup.SecondHandler*")
            .WithMessage("*Fx.DupA*")
            .WithMessage("*Fx.DupB*");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Use_Case_And_Handler_Split_Across_Calls_Pass_Host_Start_And_Dispatch()
    {
        using var useCases = CompiledAssembly.Compile("Fx.SplitUc", Header + """

            namespace Fx.Split;

            public sealed record Ping(string Text) : IQuery<Outcome<string>>;
            """);
        using var handlers = CompiledAssembly.Compile("Fx.SplitHandlers", Header + """

            namespace Fx.Split;

            public sealed class PingHandler : IUseCaseHandler<Ping, Outcome<string>>
            {
                public Task<Outcome<string>> HandleAsync(Ping useCase, CancellationToken cancellationToken) =>
                    Task.FromResult(Outcome<string>.Success("pong:" + useCase.Text));
            }
            """, [useCases]);

        var builder = NewHostBuilder();
        builder.Services.AddDsrApplication(new ConfigurationBuilder().Build(), useCases.Assembly);
        builder.Services.AddDsrApplication(new ConfigurationBuilder().Build(), handlers.Assembly);

        using var host = builder.Build();
        await host.StartAsync().ConfigureAwait(false);
        try
        {
            using var scope = host.Services.CreateScope();
            var ping = (IUseCase<Outcome<string>>)Activator.CreateInstance(useCases.GetType("Fx.Split.Ping"), "x")!;

            var result = await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>()
                .SendAsync(ping).ConfigureAwait(false);

            result.Value.Should().Be("pong:x");
        }
        finally
        {
            await host.StopAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Missing_Handler_Fails_At_Host_Start_Before_Any_Hosted_Service_Starts()
    {
        using var fixture = CompiledAssembly.Compile("Fx.MissingHost", OrphanSource("Fx.MissingHostNs"));
        var recorder = new StartRecorder();

        var builder = NewHostBuilder();
        builder.Services.AddHostedService(_ => new RecordingHostedService("normal", recorder));
        builder.Services.AddDsrApplication(new ConfigurationBuilder().Build(), fixture.Assembly);
        builder.Services.Insert(0, ServiceDescriptor.Singleton<IHostedService>(
            new RecordingHostedService("index0", recorder)));
        builder.Services.Insert(0, ServiceDescriptor.Singleton<IHostedService>(
            new RecordingLifecycleHostedService("lifecycle-first", recorder)));

        using var host = builder.Build();

        var act = () => host.StartAsync();

        var thrown = await act.Should().ThrowAsync<OptionsValidationException>().ConfigureAwait(false);
        thrown.Which.Message.Should().Contain("Fx.MissingHostNs.Orphan").And.Contain("Fx.MissingHost");
        recorder.Events.Should().BeEmpty("no hosted service may start before the handler validation runs");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Missing_Handler_Across_Repeated_Calls_Is_Reported_Once_At_Host_Start()
    {
        using var orphan = CompiledAssembly.Compile("Fx.RepeatA", OrphanSource("Fx.RepeatNs"));
        using var other = CompiledAssembly.Compile("Fx.RepeatB", Header + """

            namespace Fx.RepeatOther;

            public sealed record Ok() : IQuery<Outcome<string>>;

            public sealed class OkHandler : IUseCaseHandler<Ok, Outcome<string>>
            {
                public Task<Outcome<string>> HandleAsync(Ok useCase, CancellationToken cancellationToken) =>
                    Task.FromResult(Outcome<string>.Success("ok"));
            }
            """);

        var builder = NewHostBuilder();
        builder.Services.AddDsrApplication(new ConfigurationBuilder().Build(), orphan.Assembly);
        builder.Services.AddDsrApplication(new ConfigurationBuilder().Build(), other.Assembly);
        using var host = builder.Build();

        var act = () => host.StartAsync();

        var thrown = await act.Should().ThrowAsync<OptionsValidationException>().ConfigureAwait(false);
        var message = thrown.Which.Message;
        message.Should().Contain("Fx.RepeatNs.Orphan");
        message.Should().Contain("Fx.RepeatA").And.Contain("Fx.RepeatB");
        CountOccurrences(message, "Fx.RepeatNs.Orphan").Should().Be(1);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Missing_Handler_Without_A_Host_Fails_At_First_Dispatcher_Resolution()
    {
        using var fixture = CompiledAssembly.Compile("Fx.MissingNoHost", OrphanSource("Fx.NoHostNs"));
        var services = NewServices();

        var register = () => services.AddDsrApplication(new ConfigurationBuilder().Build(), fixture.Assembly);
        register.Should().NotThrow("the missing-handler check no longer runs inside AddDsrApplication");

        ServiceProvider? provider = null;
        var build = () => provider = services.BuildServiceProvider(StrictProvider);
        build.Should().NotThrow("ValidateOnBuild does not run the handler check");

        using (provider)
        {
            using var scope = provider!.CreateScope();
            var resolve = () => scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>();

            resolve.Should().Throw<InvalidOperationException>()
                .WithMessage("*Fx.NoHostNs.Orphan*")
                .WithMessage("*Fx.MissingNoHost*");
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Single_Call_Valid_Registration_Passes_Host_Start_And_Dispatches()
    {
        using var fixture = CompiledAssembly.Compile("Fx.Single", Header + """

            namespace Fx.Single;

            public sealed record Ping(string Text) : IQuery<Outcome<string>>;

            public sealed class PingHandler : IUseCaseHandler<Ping, Outcome<string>>
            {
                public Task<Outcome<string>> HandleAsync(Ping useCase, CancellationToken cancellationToken) =>
                    Task.FromResult(Outcome<string>.Success("pong:" + useCase.Text));
            }
            """);

        var builder = NewHostBuilder();
        builder.Services.AddDsrApplication(new ConfigurationBuilder().Build(), fixture.Assembly);
        using var host = builder.Build();
        await host.StartAsync().ConfigureAwait(false);
        try
        {
            using var scope = host.Services.CreateScope();
            var ping = (IUseCase<Outcome<string>>)Activator.CreateInstance(fixture.GetType("Fx.Single.Ping"), "s")!;

            var result = await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>()
                .SendAsync(ping).ConfigureAwait(false);

            result.Value.Should().Be("pong:s");
        }
        finally
        {
            await host.StopAsync().ConfigureAwait(false);
        }
    }

    private static string OrphanSource(string ns) => Header + $$"""

        namespace {{ns}};

        public sealed record Orphan() : IQuery<Outcome<string>>;
        """;

    private static ServiceCollection NewServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        return services;
    }

    private static HostApplicationBuilder NewHostBuilder()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddLogging();
        builder.ConfigureContainer(new DefaultServiceProviderFactory(StrictProvider));
        return builder;
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }

    private sealed class StartRecorder
    {
        private readonly List<string> _events = [];

        public IReadOnlyList<string> Events
        {
            get { lock (_events) return _events.ToArray(); }
        }

        public void Record(string name)
        {
            lock (_events) _events.Add(name);
        }
    }

    private sealed class RecordingHostedService(string name, StartRecorder recorder) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            recorder.Record(name + ":start");
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class RecordingLifecycleHostedService(string name, StartRecorder recorder)
        : IHostedService, IHostedLifecycleService
    {
        public Task StartingAsync(CancellationToken cancellationToken) => Mark(":starting");

        public Task StartAsync(CancellationToken cancellationToken) => Mark(":start");

        public Task StartedAsync(CancellationToken cancellationToken) => Mark(":started");

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        private Task Mark(string suffix)
        {
            recorder.Record(name + suffix);
            return Task.CompletedTask;
        }
    }
}
