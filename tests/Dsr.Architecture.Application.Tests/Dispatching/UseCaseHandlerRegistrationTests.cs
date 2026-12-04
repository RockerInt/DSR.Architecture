using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Dsr.Architecture.Application.Tests.Infrastructure;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Dispatching;

/// <summary>
/// Registration behavior of <c>AddDsrApplication</c>: fail-fast scan, transient
/// handlers, the unchanged no-assemblies fallback, and the clear
/// <c>SendAsync</c> failure for a use case whose handler was not scanned.
/// Faulty fixtures are compiled in memory and never join this assembly, which
/// other tests scan.
/// </summary>
public sealed class UseCaseHandlerRegistrationTests
{
    private const string Header = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;
        using Dsr.Architecture.Application.UseCases;
        using Dsr.Architecture.Result;
        namespace Fx;
        """;

    private const string GoodHandlers = Header + """

        public sealed record Ping(string Text) : IQuery<Outcome<string>>;

        internal sealed class PingHandler : IUseCaseHandler<Ping, Outcome<string>>
        {
            public Task<Outcome<string>> HandleAsync(Ping useCase, CancellationToken cancellationToken) =>
                Task.FromResult(Outcome<string>.Success("pong:" + useCase.Text));
        }

        public static class Holder
        {
            public sealed record Nested(string Text) : IQuery<Outcome<string>>;

            private sealed class NestedHandler : IUseCaseHandler<Nested, Outcome<string>>
            {
                public Task<Outcome<string>> HandleAsync(Nested useCase, CancellationToken cancellationToken) =>
                    Task.FromResult(Outcome<string>.Success("nested:" + useCase.Text));
            }
        }
        """;

    [Fact]
    [Trait("Category", "Integration")]
    public void Missing_Handler_Fails_At_Startup_And_Names_The_Use_Case()
    {
        using var fixture = CompiledAssembly.Compile("Fx.Missing", Header + """

            public sealed record Orphan() : IQuery<Outcome<string>>;
            """);

        ServiceCollection? services = null;
        var register = () => services = Register(fixture.Assembly);
        register.Should().NotThrow("the missing-handler check runs at provider build/first resolve, not in AddDsrApplication");

        var act = () =>
        {
            using var provider = services!.BuildServiceProvider(
                new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
            provider.GetRequiredService<IUseCaseDispatcher>();
        };

        act.Should().Throw<InvalidOperationException>().WithMessage("*Fx.Orphan*");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Duplicate_Handlers_Fail_At_Startup_And_Name_Both_Handlers()
    {
        using var fixture = CompiledAssembly.Compile("Fx.Duplicate", Header + """

            public sealed record Twice() : IQuery<Outcome<string>>;

            public sealed class FirstHandler : IUseCaseHandler<Twice, Outcome<string>>
            {
                public Task<Outcome<string>> HandleAsync(Twice useCase, CancellationToken cancellationToken) =>
                    Task.FromResult(Outcome<string>.Success("1"));
            }

            public sealed class SecondHandler : IUseCaseHandler<Twice, Outcome<string>>
            {
                public Task<Outcome<string>> HandleAsync(Twice useCase, CancellationToken cancellationToken) =>
                    Task.FromResult(Outcome<string>.Success("2"));
            }
            """);

        var act = () => Register(fixture.Assembly);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Fx.Twice*Fx.FirstHandler*Fx.SecondHandler*");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Internal_And_Nested_Handlers_Register_As_Transient_And_Dispatch()
    {
        using var fixture = CompiledAssembly.Compile("Fx.Good", GoodHandlers);
        var services = Register(fixture.Assembly);

        var handlerDescriptors = services
            .Where(d => d.ServiceType.IsGenericType
                && d.ServiceType.GetGenericTypeDefinition() == typeof(IUseCaseHandler<,>)
                && d.ServiceType.Assembly != typeof(UseCaseHandlerRegistrationTests).Assembly
                && d.ImplementationType?.Assembly == fixture.Assembly)
            .ToArray();

        handlerDescriptors.Should().HaveCount(2, "the internal and the nested private handler are both found");
        handlerDescriptors.Should().OnlyContain(d => d.Lifetime == ServiceLifetime.Transient);

        using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>();

        var ping = (IUseCase<Outcome<string>>)Activator.CreateInstance(fixture.GetType("Fx.Ping"), "a")!;
        var nested = (IUseCase<Outcome<string>>)Activator.CreateInstance(fixture.GetType("Fx.Holder+Nested"), "b")!;

        (await dispatcher.SendAsync(ping).ConfigureAwait(false)).Value.Should().Be("pong:a");
        (await dispatcher.SendAsync(nested).ConfigureAwait(false)).Value.Should().Be("nested:b");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Use_Case_Outside_The_Scanned_Assemblies_Fails_On_SendAsync_Naming_Its_Type()
    {
        using var fixture = CompiledAssembly.Compile("Fx.Unscanned", GoodHandlers);
        var services = Register(typeof(DependencyInjection).Assembly);
        using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        using var scope = provider.CreateScope();
        var ping = (IUseCase<Outcome<string>>)Activator.CreateInstance(fixture.GetType("Fx.Ping"), "a")!;

        var act = () => scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>().SendAsync(ping);

        (await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false))
            .WithMessage("*Fx.Ping*AddDsrApplication*");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Handler_Registered_By_Hand_Outside_The_Scan_Is_Not_Dispatched()
    {
        // Decision 14: only the scan builds the invoker registry. Registering the
        // closed handler interface by hand is not enough, and SendAsync says so.
        using var fixture = CompiledAssembly.Compile("Fx.ByHand", GoodHandlers);
        var services = Register(typeof(DependencyInjection).Assembly);
        var handlerType = fixture.GetType("Fx.PingHandler");
        var handlerInterface = typeof(IUseCaseHandler<,>).MakeGenericType(
            fixture.GetType("Fx.Ping"), typeof(Outcome<string>));
        services.AddTransient(handlerInterface, handlerType);
        using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        using var scope = provider.CreateScope();
        var ping = (IUseCase<Outcome<string>>)Activator.CreateInstance(fixture.GetType("Fx.Ping"), "a")!;

        var act = () => scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>().SendAsync(ping);

        (await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false))
            .WithMessage("*Fx.Ping*AddDsrApplication*");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Repeated_Registration_Merges_The_Dispatch_Tables()
    {
        using var fixture = CompiledAssembly.Compile("Fx.Merged", GoodHandlers);
        using var second = CompiledAssembly.Compile("Fy.Merged", GoodHandlers.Replace("namespace Fx;", "namespace Fy;"));
        var services = Register(second.Assembly);
        services.AddDsrApplication(new ConfigurationBuilder().Build(), fixture.Assembly);
        using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>();

        var ping = (IUseCase<Outcome<string>>)Activator.CreateInstance(fixture.GetType("Fx.Ping"), "m")!;
        var other = (IUseCase<Outcome<string>>)Activator.CreateInstance(second.GetType("Fy.Ping"), "n")!;

        (await dispatcher.SendAsync(ping).ConfigureAwait(false)).Value.Should().Be("pong:m");
        (await dispatcher.SendAsync(other).ConfigureAwait(false)).Value.Should().Be("pong:n");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void No_Assemblies_Falls_Back_To_The_Application_Assembly_Without_Throwing()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        var act = () => services.AddDsrApplication(new ConfigurationBuilder().Build());

        act.Should().NotThrow();
        services.Should().Contain(d => d.ServiceType == typeof(IUseCaseDispatcher));
    }

    private static ServiceCollection Register(params System.Reflection.Assembly[] assemblies)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDsrApplication(new ConfigurationBuilder().Build(), assemblies);
        return services;
    }
}
