using Dsr.Architecture.Infrastructure.Persistence.EntityFramework;
using Dsr.Architecture.Persistence.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;

/// <summary>
/// Builds an EF container through the framework's own registration extensions: AddCompiledQueriesPersistence
/// (default flags, or the given configuration) and AddEfPersistence with a unified repository.
/// ValidateOnBuild and ValidateScopes are both on.
/// </summary>
internal static class EfHarness
{
    public static async Task<ServiceProvider> BuildAsync(string connectionString, IDictionary<string, string?>? flags = null, CommandCounter? counter = null)
    {
        var services = new ServiceCollection().AddLogging();
        var config = flags is null ? null : new ConfigurationBuilder().AddInMemoryCollection(flags).Build();
        services.AddCompiledQueriesPersistence(config);
        services.AddEfPersistence<HarnessEfContext>(o => { o.UseSqlServer(connectionString); if (counter is not null) o.AddInterceptors(counter); })
            .AddRepository<Guid, Order>();
        var sp = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        using var scope = sp.CreateScope();
        await scope.ServiceProvider.GetRequiredService<HarnessEfContext>().Database.EnsureCreatedAsync();
        return sp;
    }

    public static readonly IDictionary<string, string?> CanaryFlags = new Dictionary<string, string?>
    {
        ["FeatureFlags:Persistence:UseNewSpecificationEvaluator"] = "true",
    };

    public static async Task SeedAsync(ServiceProvider sp, params Order[] orders)
    {
        using var scope = sp.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<HarnessEfContext>();
        ctx.Orders.AddRange(orders);
        await ctx.SaveChangesAsync();
    }

    public static Order[] StandardSeed() =>
    [
        new(new Guid("00000000-0000-0000-0000-000000000001"), "A", 10, true, 1.5m),
        new(new Guid("00000000-0000-0000-0000-000000000002"), "A", 20, false, null),
        new(new Guid("00000000-0000-0000-0000-000000000003"), "B", 30, true, 2.5m),
        new(new Guid("00000000-0000-0000-0000-000000000004"), "B", 5, false, null),
    ];
}
