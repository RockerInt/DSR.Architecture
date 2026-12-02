using System.Net;
using Dsr.Architecture.Conformance.Core.Tests.Infrastructure;
using Dsr.Architecture.Infrastructure.Provider;
using FluentAssertions;

namespace Dsr.Architecture.Conformance.Core.Tests.Provider;

internal sealed class WidgetDto
{
    public int Id { get; set; }
    public string? Name { get; set; }
}

public sealed class ProviderClientReproTests
{
    private const string BaseAddress = "http://stub.test/";

    // K.3.3 justification: Client has no DI registration extension; its public constructor is the only consumer path.
    private static (Client Client, StubHttpMessageHandler Stub) CreateClient()
    {
        var stub = new StubHttpMessageHandler();
        var http = new HttpClient(stub) { BaseAddress = new Uri(BaseAddress) };
        return (new Client(http, BaseAddress), stub);
    }

    [Fact]
    [Trait("Category", "Contract")]
    public async Task Get_ShouldReturnPopulatedDto_WhenJsonIsPascalCase()
    {
        var (client, _) = CreateClient();

        var outcome = await client.Get<WidgetDto>("pascal");

        outcome.IsSuccess.Should().BeTrue();
        outcome.Value.Should().NotBeNull();
        outcome.Value!.Id.Should().Be(7);
        outcome.Value.Name.Should().Be("widget");
    }

    [Fact]
    [Trait("KnownDefect", "REL-055")]
    public async Task Get_ShouldReturnPopulatedDto_WhenJsonIsCamelCase()
    {
        var (client, _) = CreateClient();

        var outcome = await client.Get<WidgetDto>("camel");

        outcome.IsSuccess.Should().BeTrue();
        outcome.Value.Should().NotBeNull();
        outcome.Value!.Id.Should().Be(7, "ASP.NET Core default casing must bind (Web defaults)");
        outcome.Value.Name.Should().Be("widget");
    }

    [Fact]
    [Trait("KnownDefect", "REL-055")]
    public async Task Get_ShouldReturnFailureOutcomeWithoutThrowing_WhenServerRespondsNon2xx()
    {
        var (client, _) = CreateClient();

        var act = async () => await client.Get<WidgetDto>("fail");

        var outcome = (await act.Should().NotThrowAsync("failures are reported as Outcome.Failure")).Subject;
        outcome.IsFailure.Should().BeTrue();
        outcome.Errors.Select(e => e.Message).Should().NotContain(m => m.Contains(StubHttpMessageHandler.SecretInErrorBody),
            "a server-side secret in the response body must not be copied into the outcome");
    }
}
