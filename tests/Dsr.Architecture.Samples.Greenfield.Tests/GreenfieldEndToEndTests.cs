using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Dsr.Architecture.Samples.Greenfield.Tests;

/// <summary>
/// End-to-end proof for RESULT-2026-Q2 Phase 1 exit §6.4.
/// Boots <see cref="Program"/> via <see cref="WebApplicationFactory{TEntryPoint}"/>
/// and exercises the three observable V2 outcome paths: success,
/// catalog-backed failure (NotFound), and exception-translated failure.
/// </summary>
public sealed class GreenfieldEndToEndTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public GreenfieldEndToEndTests(WebApplicationFactory<Program> factory) => _factory = factory;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Success_Path_Returns_200_With_OrderDto()
    {
        using var client = _factory.CreateClient();
        var response = await client.GetAsync("/orders/abc-123");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var dto = await response.Content.ReadFromJsonAsync<JsonElement>();
        dto.GetProperty("orderId").GetString().Should().Be("abc-123");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task NotFound_Path_Returns_404_ProblemDetails_With_Catalog_Code()
    {
        using var client = _factory.CreateClient();
        var response = await client.GetAsync("/orders/missing");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("status").GetInt32().Should().Be(404);
        // ASP.NET's ProblemDetails.Extensions flattens onto the JSON root
        // (it's the [JsonExtensionData] dictionary) — keys appear at the
        // top level, not nested under "extensions".
        problem.GetProperty("code").GetString()
            .Should().Be("dsr.resource.not_found");
        problem.GetProperty("category").GetString()
            .Should().Be("NotFound");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Exception_Path_Returns_500_ProblemDetails_With_Critical_Category()
    {
        using var client = _factory.CreateClient();
        var response = await client.GetAsync("/orders/boom");

        // ExceptionHandlingBehavior + DefaultErrorPolicy translate the
        // InvalidOperationException to dsr.critical.unknown; the mapper
        // surfaces that as a 500 ProblemDetails (NOT an unhandled 500 stack).
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("code").GetString()
            .Should().Be("dsr.critical.unknown");
        problem.GetProperty("category").GetString()
            .Should().Be("Critical");
    }
}
