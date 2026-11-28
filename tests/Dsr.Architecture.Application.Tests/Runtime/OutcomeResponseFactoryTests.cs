using FluentAssertions;
using Xunit;
using Dsr.Architecture.Application.Results;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Runtime;

/// <summary>
/// RESULT-2026-Q2 Phase 1 — unit coverage for <see cref="OutcomeResponseFactory"/>.
/// Validates reflection-cached construction of both generic and non-generic
/// V2 <see cref="IResult"/> shapes.
/// </summary>
public sealed class OutcomeResponseFactoryTests
{
    [Fact]
    public void Failure_Generic_Projects_To_Outcome_Of_T()
    {
        var error = new Error(ErrorCatalog.ValidationFailed, ErrorCategory.Validation, "bad");
        var response = OutcomeResponseFactory.Failure<Outcome<string>>(error, "cid");

        response.IsFailure.Should().BeTrue();
        response.Errors.Should().HaveCount(1);
        response.Errors[0].Code.Should().Be(ErrorCatalog.ValidationFailed);
        response.CorrelationId.Should().Be("cid");
    }

    [Fact]
    public void Failure_NonGeneric_Projects_To_Outcome()
    {
        var error = new Error(ErrorCatalog.BusinessRuleViolated, ErrorCategory.BusinessRule, "rule");
        var response = OutcomeResponseFactory.Failure<Outcome>(error);
        response.IsFailure.Should().BeTrue();
        response.PrimaryCategory.Should().Be(ErrorCategory.BusinessRule);
    }

    [Fact]
    public void ForResponse_Fast_Path_When_Source_Already_TResponse()
    {
        var already = Outcome<int>.Failure(new Error(ErrorCatalog.CriticalUnknown, ErrorCategory.Critical, "x"));
        var projected = OutcomeResponseFactory.ForResponse<Outcome<int>>(already);
        projected.Should().Be(already);
    }

    [Fact]
    public void Failure_With_Empty_Errors_Throws()
    {
        var act = () => OutcomeResponseFactory.Failure<Outcome<int>>(Array.Empty<Error>());
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Failure_With_Null_Error_Throws()
    {
        var act = () => OutcomeResponseFactory.Failure<Outcome<int>>(error: null!);
        act.Should().Throw<ArgumentNullException>();
    }
}
