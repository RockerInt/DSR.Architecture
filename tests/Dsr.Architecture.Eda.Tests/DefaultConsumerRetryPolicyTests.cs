using FluentAssertions;
using Xunit;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability.V2;
using Dsr.Architecture.Infrastructure.EDA.Retry.V2;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Eda.Tests;

/// <summary>
/// Asserts the <see cref="DefaultConsumerRetryPolicy"/> implements
/// the ratified retry-decision table from
/// <c>docs/Refactors/Application/ResultPhase1Ratification.md §2</c>.
/// </summary>
public sealed class DefaultConsumerRetryPolicyTests
{
    private static readonly DefaultConsumerRetryPolicy Policy = new();

    [Theory]
    [Trait("Category", "Conformance")]
    [InlineData(ErrorCategory.Validation)]
    [InlineData(ErrorCategory.BusinessRule)]
    [InlineData(ErrorCategory.NotFound)]
    [InlineData(ErrorCategory.Unauthorized)]
    [InlineData(ErrorCategory.Forbidden)]
    public void NonRetryable_Categories_Stop_Immediately(ErrorCategory category)
    {
        var outcome = MakeFailure(category);
        var decision = Policy.Classify(outcome, attempt: 1);
        decision.Action.Should().Be(RetryAction.DoNotRetry);
        decision.DelayHint.Should().BeNull();
    }

    [Fact]
    [Trait("Category", "Conformance")]
    public void Critical_Goes_Straight_To_DeadLetter()
    {
        var outcome = MakeFailure(ErrorCategory.Critical);
        var decision = Policy.Classify(outcome, attempt: 1);
        decision.Action.Should().Be(RetryAction.DeadLetter);
    }

    [Theory]
    [Trait("Category", "Conformance")]
    [InlineData(ErrorCategory.Conflict)]
    [InlineData(ErrorCategory.Concurrency)]
    [InlineData(ErrorCategory.Integration)]
    [InlineData(ErrorCategory.Unavailable)]
    public void Retryable_Categories_Retry_With_Backoff_Below_MaxAttempts(ErrorCategory category)
    {
        var outcome = MakeFailure(category);
        var decision = Policy.Classify(outcome, attempt: 1);
        decision.Action.Should().Be(RetryAction.RetryWithBackoff);
        decision.DelayHint.Should().NotBeNull();
        decision.DelayHint!.Value.Should().BeGreaterThan(TimeSpan.Zero);
    }

    [Theory]
    [Trait("Category", "Conformance")]
    [InlineData(ErrorCategory.Conflict)]
    [InlineData(ErrorCategory.Concurrency)]
    [InlineData(ErrorCategory.Integration)]
    [InlineData(ErrorCategory.Unavailable)]
    public void Retryable_Categories_DeadLetter_At_MaxAttempts(ErrorCategory category)
    {
        var outcome = MakeFailure(category);
        var decision = Policy.Classify(outcome, attempt: DefaultConsumerRetryPolicy.MaxAttempts);
        decision.Action.Should().Be(RetryAction.DeadLetter);
    }

    [Fact]
    public void Backoff_Is_Exponential_And_Capped()
    {
        var outcome = MakeFailure(ErrorCategory.Unavailable);

        var d1 = Policy.Classify(outcome, 1).DelayHint!.Value;
        var d2 = Policy.Classify(outcome, 2).DelayHint!.Value;
        var d3 = Policy.Classify(outcome, 3).DelayHint!.Value;

        d2.Should().BeGreaterThan(d1);
        d3.Should().BeGreaterThan(d2);
        d3.Should().BeLessThanOrEqualTo(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void Success_Outcome_Throws()
    {
        var act = () => Policy.Classify(Outcome<int>.Success(42), attempt: 1);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Attempt_Less_Than_One_Throws()
    {
        var outcome = MakeFailure(ErrorCategory.Unavailable);
        var act = () => Policy.Classify(outcome, attempt: 0);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    private static Outcome<int> MakeFailure(ErrorCategory category) =>
        Outcome<int>.Failure(new Error(
            category switch
            {
                ErrorCategory.Validation    => ErrorCatalog.ValidationFailed,
                ErrorCategory.BusinessRule  => ErrorCatalog.BusinessRuleViolated,
                ErrorCategory.Conflict      => ErrorCatalog.PersistenceUniqueViolation,
                ErrorCategory.NotFound      => ErrorCatalog.ResourceNotFound,
                ErrorCategory.Unauthorized  => ErrorCatalog.AuthzUnauthorized,
                ErrorCategory.Forbidden     => ErrorCatalog.AuthzForbidden,
                ErrorCategory.Concurrency   => ErrorCatalog.PersistenceConcurrency,
                ErrorCategory.Integration   => ErrorCatalog.IntegrationUpstreamError,
                ErrorCategory.Unavailable   => ErrorCatalog.PersistenceTransient,
                ErrorCategory.Critical      => ErrorCatalog.CriticalUnknown,
                _                           => ErrorCatalog.CriticalUnknown,
            },
            category,
            "x"));
}
