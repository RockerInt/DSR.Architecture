using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Dsr.Architecture.Application.Abstractions;

namespace Dsr.Architecture.Application.Tests.Runtime;

/// <summary>
/// Fix H-4 regression guard. The V3 refactor wired the correlation WRITE side
/// (<see cref="ICorrelationContextInitializer.Set"/>) via transport middleware
/// but left the READ side (<see cref="ICorrelationContext.CorrelationId"/>)
/// unwired inside the Application pipeline — correlation disappeared across
/// the handler boundary. This test asserts the default binding routes both
/// sides to the same <see cref="AsyncLocal{T}"/>-backed instance so the id
/// assigned by the writer is observed by the reader.
/// </summary>
public sealed class CorrelationPropagationTests
{
    [Fact]
    [Trait("Category", "Regression")]
    public void Default_Correlation_Context_Shares_Value_Between_Reader_And_Writer()
    {
        var services = new ServiceCollection();
        var config   = new ConfigurationBuilder().Build();

        services.AddDsrApplication(config, typeof(CorrelationPropagationTests).Assembly);

        using var sp = services.BuildServiceProvider();

        var writer = sp.GetRequiredService<ICorrelationContextInitializer>();
        var reader = sp.GetRequiredService<ICorrelationContext>();

        writer.Set("corr-abc-123");

        reader.CorrelationId.Should().Be("corr-abc-123",
            "the default binding must route both interfaces to the same instance, " +
            "otherwise correlation written by transport middleware is invisible to behaviors.");
    }

    [Fact]
    [Trait("Category", "Regression")]
    public async Task Default_Correlation_Context_Isolates_Across_Async_Flows()
    {
        var services = new ServiceCollection();
        var config   = new ConfigurationBuilder().Build();

        services.AddDsrApplication(config, typeof(CorrelationPropagationTests).Assembly);

        using var sp = services.BuildServiceProvider();
        var writer = sp.GetRequiredService<ICorrelationContextInitializer>();
        var reader = sp.GetRequiredService<ICorrelationContext>();

        // Flow 1 writes "a"; a forked logical flow writes "b" — its write
        // MUST NOT mutate the parent flow's correlation id.
        writer.Set("a");
        reader.CorrelationId.Should().Be("a");

        var forkResult = await Task.Run(() =>
        {
            var scopedWriter = sp.GetRequiredService<ICorrelationContextInitializer>();
            var scopedReader = sp.GetRequiredService<ICorrelationContext>();
            scopedWriter.Set("b");
            return scopedReader.CorrelationId;
        });

        forkResult.Should().Be("b");
        reader.CorrelationId.Should().Be("a",
            "AsyncLocal must not allow a child flow's write to mutate the parent flow.");
    }
}
