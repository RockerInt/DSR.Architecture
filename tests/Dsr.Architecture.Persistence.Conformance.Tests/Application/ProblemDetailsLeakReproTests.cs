using Dsr.Architecture.Api.ProblemDetails;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Http.HttpResults;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Application;

/// <summary>
/// REL-060 repro: an exception thrown by a query handler travels through the real pipeline (ExceptionHandlingBehavior,
/// DefaultErrorPolicy) and the Api mapper. Imported from the deep-review harness XCHK-A a6 (commit 8149ea4).
/// </summary>
public sealed class ProblemDetailsLeakReproTests(ITestOutputHelper output)
{
    // Constant literal, not a real credential.
    private const string Secret = "Sup3rS3cret";
    private const string LeakyMessage = "Npgsql: password authentication failed for user 'admin' Host=10.0.3.7;Password=" + Secret;

    // REL-060 (Expected: generic client text; detail in logs only).
    [Fact, Trait("KnownDefect", "REL-060")]
    public async Task ProblemDetails_HandlerExceptionMessage_IsNotReturnedToClient()
    {
        using var provider = ApplicationPipelineHarness.Build();

        var outcome = await ApplicationPipelineHarness.SendAsync(provider, new LeakingQuery(LeakyMessage));
        var problem = OutcomeProblemDetailsMapper.ToProblemDetails(outcome);
        var http = outcome.ToHttpResult();

        output.WriteLine($"[observed] outcome: {ApplicationPipelineHarness.Describe(outcome)}; detail='{problem.Detail}'; result type={http.GetType().Name}");
        problem.Detail.Should().NotContain(Secret, "Contract: exception text never reaches ProblemDetails.Detail");
        problem.Detail.Should().NotContain("password authentication failed");
        var httpProblem = http.Should().BeOfType<ProblemHttpResult>().Subject;
        httpProblem.ProblemDetails.Detail.Should().NotContain(Secret, "Contract: the HTTP result carries a generic detail");
    }
}
