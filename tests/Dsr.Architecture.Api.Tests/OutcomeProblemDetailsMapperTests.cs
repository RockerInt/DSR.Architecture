using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Xunit;
using Dsr.Architecture.Api.ProblemDetails;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Api.Tests;

/// <summary>
/// Exercises <see cref="OutcomeProblemDetailsMapper"/> on every
/// <see cref="ErrorCategory"/> row so the ratified HTTP policy in
/// <see cref="OutcomeHttpStatusMap"/> is asserted end-to-end.
/// </summary>
public sealed class OutcomeProblemDetailsMapperTests
{
    [Theory]
    [InlineData(ErrorCategory.Validation,   400)]
    [InlineData(ErrorCategory.BusinessRule, 422)]
    [InlineData(ErrorCategory.Conflict,     409)]
    [InlineData(ErrorCategory.NotFound,     404)]
    [InlineData(ErrorCategory.Unauthorized, 401)]
    [InlineData(ErrorCategory.Forbidden,    403)]
    [InlineData(ErrorCategory.Concurrency,  409)]
    [InlineData(ErrorCategory.Integration,  502)]
    [InlineData(ErrorCategory.Unavailable,  503)]
    [InlineData(ErrorCategory.Critical,     500)]
    [Trait("Category", "Conformance")]
    public void Maps_Every_Category_To_Expected_Status(ErrorCategory category, int expectedStatus)
    {
        var outcome = Outcome<int>.Failure(new Error(ErrorCatalog.CriticalUnknown, category, "x"));
        var problem = OutcomeProblemDetailsMapper.ToProblemDetails(outcome);

        problem.Status.Should().Be(expectedStatus);
        problem.Title.Should().Be(OutcomeHttpStatusMap.ToTitle(category));
    }

    [Fact]
    public void Validation_Failure_Produces_ValidationProblemDetails_Grouped_By_Property()
    {
        var outcome = Outcome<int>.Failure(new[]
        {
            new Error(ErrorCatalog.ValidationFailed, ErrorCategory.Validation, "Email: must be a valid email"),
            new Error(ErrorCatalog.ValidationFailed, ErrorCategory.Validation, "Email: must not be empty"),
            new Error(ErrorCatalog.ValidationFailed, ErrorCategory.Validation, "Age: must be positive"),
        });

        var problem = OutcomeProblemDetailsMapper.ToProblemDetails(outcome);

        problem.Should().BeOfType<ValidationProblemDetails>();
        var vp = (ValidationProblemDetails)problem;
        vp.Status.Should().Be(400);
        vp.Errors.Should().ContainKey("Email").WhoseValue.Should().HaveCount(2);
        vp.Errors.Should().ContainKey("Age").WhoseValue.Should().HaveCount(1);
    }

    [Fact]
    public void Writes_Code_Category_CorrelationId_Extensions()
    {
        var outcome = Outcome<int>.Failure(
            new Error(ErrorCatalog.BusinessRuleViolated, ErrorCategory.BusinessRule, "cart empty"),
            correlationId: "req-99");

        var problem = OutcomeProblemDetailsMapper.ToProblemDetails(outcome);

        problem.Extensions["code"].Should().Be("dsr.business_rule.violated");
        problem.Extensions["category"].Should().Be("BusinessRule");
        problem.Extensions["correlationId"].Should().Be("req-99");
    }

    [Fact]
    public void Multi_Error_Writes_Errors_Extension_Array()
    {
        var outcome = Outcome<int>.Failure(new[]
        {
            new Error(ErrorCatalog.BusinessRuleViolated,     ErrorCategory.BusinessRule, "first"),
            new Error(ErrorCatalog.IntegrationUpstreamError, ErrorCategory.Integration,  "second"),
        });

        var problem = OutcomeProblemDetailsMapper.ToProblemDetails(outcome);
        problem.Extensions.Should().ContainKey("errors");
    }

    [Fact]
    public void Success_Outcome_Throws()
    {
        var outcome = Outcome<int>.Success(42);
        var act = () => OutcomeProblemDetailsMapper.ToProblemDetails(outcome);
        act.Should().Throw<InvalidOperationException>();
    }
}
