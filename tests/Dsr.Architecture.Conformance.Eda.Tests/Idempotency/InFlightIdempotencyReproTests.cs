using Dsr.Architecture.Application;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Conformance.Eda.Tests.Infrastructure;
using Dsr.Architecture.Infrastructure.EDA.Idempotency;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Conformance.Eda.Tests.Idempotency;

/// <summary>
/// REL-063 repro. Real <c>AddDsrApplication</c> pipeline over the framework <see cref="OutcomeIdempotencyStore"/>, real DI
/// container with ValidateOnBuild and ValidateScopes. Command K is held in flight by a gate; a duplicate with the same key
/// is sent meanwhile. <see cref="IIdempotencyStore"/> says an in-flight key must surface a concurrency conflict.
/// </summary>
public sealed class InFlightIdempotencyReproTests(ITestOutputHelper output)
{
    private const string Key = "rel-063-in-flight-key";

    // REL-063: OutcomeIdempotencyStore returns a non-owner reservation with Existing=null for an in-flight key and the
    // behavior dereferences Existing!, so the duplicate becomes Critical "Value cannot be null".
    [Fact, Trait("KnownDefect", "REL-063")]
    public async Task Idempotency_DuplicateWhileInFlight_ReturnsConcurrencyConflict()
    {
        await using var provider = BuildProvider();
        var probe = provider.GetRequiredService<InFlightGateProbe>();

        var original = SendAsync(provider);
        try
        {
            await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));

            var duplicate = await SendAsync(provider);
            output.WriteLine($"[observed] duplicate while in flight: IsSuccess={duplicate.IsSuccess} Category={duplicate.PrimaryCategory} " +
                $"Errors=[{string.Join(" | ", (duplicate.Errors ?? []).Select(e => $"{e.Code}/{e.Category}/'{e.Message}'"))}] handlerRuns={probe.HandlerRuns}");

            duplicate.IsSuccess.Should().BeFalse("an in-flight key must not report success for the duplicate");
            duplicate.PrimaryCategory.Should().Be(ErrorCategory.Concurrency,
                "Contract: IIdempotencyStore says an in-flight key surfaces a ConcurrencyConflictException, mapped to a concurrency conflict, not Critical");
            probe.HandlerRuns.Should().Be(1, "the duplicate must not run the handler a second time");
        }
        finally
        {
            probe.Release.TrySetResult();
            var result = await original;
            output.WriteLine($"[observed] original: IsSuccess={result.IsSuccess}");
        }
    }

    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
        // Scans this test assembly for the handler declared in Infrastructure/ApplicationPipelineSeams.cs.
        services.AddDsrApplication(config, typeof(InFlightIdempotencyReproTests).Assembly);

        services.AddSingleton<InFlightGateProbe>();
        services.AddScoped<IDomainEventCollector, StubDomainEventCollector>();
        services.AddScoped<Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher, NoOpDomainEventDispatcher>();
        services.AddScoped<ITransactionalUnitOfWork, InProcessUnitOfWork>();
        services.AddSingleton<IIdempotencyStore, OutcomeIdempotencyStore>();

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    private static async Task<Outcome<string>> SendAsync(ServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>().SendAsync(new InFlightCommand(Key)).ConfigureAwait(false);
    }
}
