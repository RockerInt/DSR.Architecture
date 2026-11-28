using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Xunit;
using Dsr.Architecture.Api.ProblemDetails;
using Dsr.Architecture.Result;
using Dsr.Architecture.Result.Paging;

namespace Dsr.Architecture.Api.Tests;

public sealed class OutcomeActionResultExtensionsTests
{
    [Fact]
    public void Success_With_Value_Maps_To_OkObjectResult()
    {
        var result = Outcome<string>.Success("payload").ToActionResult();
        result.Should().BeOfType<OkObjectResult>()
            .Which.Value.Should().Be("payload");
    }

    [Fact]
    public void Success_With_Null_Value_Maps_To_NoContent()
    {
        var result = Outcome<string>.Success(null!).ToActionResult();
        result.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public void NonGeneric_Success_Maps_To_NoContent()
    {
        var result = Outcome.Success().ToActionResult();
        result.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public void Failure_Maps_To_ObjectResult_With_ProblemDetails_Body()
    {
        var outcome = Outcome<int>.Failure(
            new Error(ErrorCatalog.ResourceNotFound, ErrorCategory.NotFound, "gone"));
        var result = outcome.ToActionResult();

        var obj = result.Should().BeOfType<ObjectResult>().Subject;
        obj.StatusCode.Should().Be(404);
        obj.ContentTypes.Should().Contain("application/problem+json");
        obj.Value.Should().BeAssignableTo<Microsoft.AspNetCore.Mvc.ProblemDetails>();
    }

    [Fact]
    public void Paged_Success_Maps_To_Ok_With_Envelope()
    {
        var paged = PagedOutcome<int>.Success(
            new[] { 1, 2, 3 },
            new PageInfo(1, 3, 3));
        var result = paged.ToActionResult();

        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().NotBeNull();
    }
}
