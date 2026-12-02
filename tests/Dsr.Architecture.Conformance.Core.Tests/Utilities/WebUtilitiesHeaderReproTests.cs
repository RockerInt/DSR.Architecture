using Dsr.Architecture.Conformance.Core.Tests.Infrastructure;
using Dsr.Architecture.Utilities;
using Dsr.Architecture.Utilities.Enums;
using FluentAssertions;

namespace Dsr.Architecture.Conformance.Core.Tests.Utilities;

public sealed class WebUtilitiesHeaderReproTests
{
    private static readonly Dictionary<string, string> AuthorizationHeader = new() { ["Authorization"] = "Bearer tenant-A" };

    private static (HttpClient Shared, StubHttpMessageHandler Stub) CreateSharedClient()
    {
        var stub = new StubHttpMessageHandler();
        return (new HttpClient(stub) { BaseAddress = new Uri("http://stub.test/") }, stub);
    }

    [Fact]
    [Trait("Category", "Contract")]
    public async Task ConectAsync_ShouldSendPerCallHeader_WhenHeadersAreSupplied()
    {
        var (shared, stub) = CreateSharedClient();

        using var response = await WebUtilities.ConectAsync(Method.Get, shared, "/ok", (string?)null, AuthorizationHeader);

        response.IsSuccessStatusCode.Should().BeTrue();
        stub.Requests.Should().ContainSingle().Which.HasHeader("Authorization").Should().BeTrue();
    }

    [Fact]
    [Trait("KnownDefect", "REL-047")]
    public async Task ConectAsync_ShouldNotSendEarlierAuthorization_WhenLaterCallHasNoHeaders()
    {
        var (shared, stub) = CreateSharedClient();

        using var first = await WebUtilities.ConectAsync(Method.Get, shared, "/ok", (string?)null, AuthorizationHeader);
        using var second = await WebUtilities.ConectAsync(Method.Get, shared, "/ok", (string?)null, null);

        stub.Requests.Should().HaveCount(2);
        stub.Requests[1].HasHeader("Authorization").Should().BeFalse("per-call headers belong to that call's request only");
    }

    [Fact]
    [Trait("KnownDefect", "REL-047")]
    public async Task ConectAsync_ShouldLeaveCallerDefaultRequestHeadersUnchanged_WhenHeadersAreSupplied()
    {
        var (shared, _) = CreateSharedClient();

        using var response = await WebUtilities.ConectAsync(Method.Get, shared, "/ok", (string?)null, AuthorizationHeader);

        shared.DefaultRequestHeaders.Contains("Authorization").Should().BeFalse("the caller's client must never be mutated");
    }

    [Fact]
    [Trait("KnownDefect", "REL-047")]
    public async Task ConectAsync_ShouldNotThrow_WhenSameHeaderIsSentTwiceThroughOneClient()
    {
        var (shared, _) = CreateSharedClient();
        using var first = await WebUtilities.ConectAsync(Method.Get, shared, "/ok", (string?)null, AuthorizationHeader);

        var act = async () => await WebUtilities.ConectAsync(Method.Get, shared, "/ok", (string?)null, AuthorizationHeader);

        await act.Should().NotThrowAsync();
    }
}
