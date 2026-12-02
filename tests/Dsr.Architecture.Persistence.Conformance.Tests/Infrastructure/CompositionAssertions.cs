using Dsr.Architecture.Persistence.Abstractions;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;

/// <summary>
/// Shared composition helpers for the provider composition tests (FS-REL-02a). Real
/// Microsoft.Extensions.DependencyInjection container and real IHost only; nothing is mocked.
/// </summary>
internal static class CompositionAssertions
{
    public static readonly ServiceProviderOptions Strict = new() { ValidateOnBuild = true, ValidateScopes = true };

    /// <summary>Copy of the descriptors currently in the collection (the baseline).</summary>
    public static ServiceDescriptor[] Snapshot(IServiceCollection services) => [.. services];

    /// <summary>The descriptors added after <paramref name="baseline"/>, compared by reference.</summary>
    public static List<ServiceDescriptor> Added(IServiceCollection services, ServiceDescriptor[] baseline) =>
        [.. services.Where(d => !baseline.Any(b => ReferenceEquals(b, d)))];

    /// <summary>
    /// Asserts the added descriptors are exactly the documented service types plus ONE owner index descriptor
    /// (singleton instance, non-public, non-generic, declared in Persistence.Abstractions). The multiset of
    /// service types is compared, so a missing, an extra or a duplicated descriptor fails.
    /// </summary>
    public static void AssertDocumentedSetPlusOneIndex(IReadOnlyCollection<ServiceDescriptor> added, IEnumerable<Type> documented)
    {
        var index = added.Where(IsOwnerIndex).ToList();
        index.Should().ContainSingle("exactly one owner index descriptor is added over the baseline");
        index[0].Lifetime.Should().Be(ServiceLifetime.Singleton);
        index[0].ImplementationInstance.Should().NotBeNull();

        var actual = added.Where(d => !IsOwnerIndex(d)).Select(d => d.ServiceType.ToString()).Order(StringComparer.Ordinal).ToList();
        var expected = documented.Select(t => t.ToString()).Order(StringComparer.Ordinal).ToList();
        actual.Should().Equal(expected, "the added service types are exactly the documented set (plus the one index)");
    }

    public static bool IsOwnerIndex(ServiceDescriptor descriptor) =>
        descriptor.ServiceType.Assembly == typeof(RepositoryRegistration<,>).Assembly
        && !descriptor.ServiceType.IsPublic
        && !descriptor.ServiceType.IsGenericType;

    /// <summary>
    /// <c>IConfigureOptions&lt;StartupValidatorOptions&gt;</c>, which <c>ValidateOnStart</c> adds; the options type is
    /// not public, so it is found by name in Microsoft.Extensions.Options.
    /// </summary>
    public static Type StartupValidatorConfigure { get; } = typeof(Microsoft.Extensions.Options.IConfigureOptions<>).MakeGenericType(
        typeof(Microsoft.Extensions.Options.IOptions<>).Assembly.GetType("Microsoft.Extensions.Options.StartupValidatorOptions", throwOnError: true)!);

    /// <summary>Closes a generic type that is not public (declared in the framework package, e.g. an options holder) over <paramref name="arguments"/>.</summary>
    public static Type ClosedNonPublic(Type anchorInAssembly, string openGenericFullName, params Type[] arguments) =>
        (anchorInAssembly.Assembly.GetType(openGenericFullName, throwOnError: true)
            ?? throw new InvalidOperationException($"{openGenericFullName} not found"))
        .MakeGenericType(arguments);

    /// <summary>Builds with ValidateOnBuild and ValidateScopes, then resolves every closed service in a scope.</summary>
    public static ServiceProvider BuildAndResolveAll(IServiceCollection services, IEnumerable<Type> resolvable)
    {
        var provider = services.BuildServiceProvider(Strict);
        using var scope = provider.CreateScope();
        foreach (var type in resolvable)
        {
            scope.ServiceProvider.GetRequiredService(type).Should().NotBeNull("{0} must resolve", type);
        }

        return provider;
    }

    /// <summary>Builds a real host with the same validation options as <see cref="Strict"/>.</summary>
    public static IHost BuildHost(Action<IServiceCollection> configure) =>
        new HostBuilder()
            .UseDefaultServiceProvider(o => { o.ValidateOnBuild = true; o.ValidateScopes = true; })
            .ConfigureServices((_, services) => configure(services))
            .Build();

    /// <summary>Starts, runs <paramref name="duringRun"/> against the host services, stops and disposes a real host.</summary>
    public static async Task RunHostAsync(Action<IServiceCollection> configure, Func<IServiceProvider, Task>? duringRun = null)
    {
        var host = BuildHost(configure);
        try
        {
            await host.StartAsync();
            if (duringRun is not null)
            {
                await duringRun(host.Services);
            }

            await host.StopAsync();
        }
        finally
        {
            if (host is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync();
            }
            else
            {
                host.Dispose();
            }
        }
    }
}
