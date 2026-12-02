using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using Dsr.Architecture.Result;
using Dsr.Architecture.Result.Paging;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Application;

/// <summary>
/// REL-061, REL-062 and REL-064 repros plus a Contract control, through the real <c>AddDsrApplication</c> container
/// (validation on). Imported from the deep-review harness XCHK-A a7/a8/a8b/a9 (commit 8149ea4).
/// </summary>
public sealed class PipelineBehaviorReproTests(ITestOutputHelper output)
{
    // The control proves the in-process composition works, so the repros below fail for the defect, not for a broken harness.
    [Fact, Trait("Category", "Contract")]
    public async Task Pipeline_ValidCommand_SucceedsThroughSameComposition()
    {
        using var provider = ApplicationPipelineHarness.Build();

        var result = await ApplicationPipelineHarness.SendAsync(provider, new ValidatedCommand(5));

        output.WriteLine($"[observed] {ApplicationPipelineHarness.Describe(result)}");
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be("handled");
        provider.GetRequiredService<HandlerProbe>().Commits.Should().Be(1, "the command runs inside the transaction behavior");
    }

    // REL-061 (Expected: a failing paged query returns a failure instead of throwing out of Send).
    [Fact, Trait("KnownDefect", "REL-061")]
    public async Task Pipeline_FailingPagedOutcomeQuery_ReturnsValidationFailureWithoutThrowing()
    {
        using var provider = ApplicationPipelineHarness.Build();
        var returned = false;
        PagedOutcome<int> result = default;

        var act = async () => { result = await ApplicationPipelineHarness.SendAsync(provider, new PagedQuery(0)); returned = true; };

        await act.Should().NotThrowAsync("Contract: a failing PagedOutcome query is reported as an Outcome failure");
        output.WriteLine($"[observed] {(returned ? ApplicationPipelineHarness.Describe(result) : "no result")}");
        returned.Should().BeTrue();
        result.IsSuccess.Should().BeFalse();
        result.PrimaryCategory.Should().Be(ErrorCategory.Validation);
    }

    // REL-062 (a8): UseValidation=false must make validation inert.
    [Fact, Trait("KnownDefect", "REL-062")]
    public async Task Pipeline_UseValidationFalse_DoesNotRunValidation()
    {
        using var provider = ApplicationPipelineHarness.Build(new Dictionary<string, string?> { ["Application:Pipeline:UseValidation"] = "false" });

        var result = await ApplicationPipelineHarness.SendAsync(provider, new ValidatedCommand(0));

        output.WriteLine($"[observed] ValidatedCommand(0) with UseValidation=false: {ApplicationPipelineHarness.Describe(result)}");
        result.PrimaryCategory.Should().NotBe(ErrorCategory.Validation, "Contract: UseValidation=false skips the validation behavior");
        result.IsSuccess.Should().BeTrue();
    }

    // REL-062 (a8): UseTransaction=false must not enlist the unit of work.
    [Fact, Trait("KnownDefect", "REL-062")]
    public async Task Pipeline_UseTransactionFalse_DoesNotOpenTransaction()
    {
        using var provider = ApplicationPipelineHarness.Build(new Dictionary<string, string?> { ["Application:Pipeline:UseTransaction"] = "false" });

        var result = await ApplicationPipelineHarness.SendAsync(provider, new ValidatedCommand(5));

        var commits = provider.GetRequiredService<HandlerProbe>().Commits;
        output.WriteLine($"[observed] {ApplicationPipelineHarness.Describe(result)} unit-of-work commits={commits}");
        commits.Should().Be(0, "Contract: UseTransaction=false skips the transaction behavior");
    }

    // REL-062 (a8): with UseTransaction=false the unit of work dependency is not required.
    [Fact, Trait("KnownDefect", "REL-062")]
    public async Task Pipeline_UseTransactionFalse_DoesNotRequireUnitOfWork()
    {
        using var provider = ApplicationPipelineHarness.Build(new Dictionary<string, string?> { ["Application:Pipeline:UseTransaction"] = "false" },
            withUnitOfWork: false, withIdempotencyStore: false);

        var act = () => ApplicationPipelineHarness.SendAsync(provider, new ValidatedCommand(5));

        await act.Should().NotThrowAsync("Contract: a disabled behavior does not require its dependencies");
    }

    // REL-062 (a8b): with UseIdempotency=false the idempotency store dependency is not required.
    [Fact, Trait("KnownDefect", "REL-062")]
    public async Task Pipeline_UseIdempotencyFalse_DoesNotRequireIdempotencyStore()
    {
        using var provider = ApplicationPipelineHarness.Build(new Dictionary<string, string?> { ["Application:Pipeline:UseIdempotency"] = "false" },
            withUnitOfWork: true, withIdempotencyStore: false);

        var act = () => ApplicationPipelineHarness.SendAsync(provider, new CommandA("k-no-store"));

        await act.Should().NotThrowAsync("Contract: UseIdempotency=false skips the idempotency behavior and its store");
    }

    // REL-064 (Expected: the same handler exception maps through IErrorPolicy for a command and a query).
    [Fact, Trait("KnownDefect", "REL-064")]
    public async Task Pipeline_HandlerTimeoutException_MapsEquallyForCommandAndQuery()
    {
        using var provider = ApplicationPipelineHarness.Build();

        var command = await ApplicationPipelineHarness.SendAsync(provider, new ThrowingCommand("upstream timed out"));
        var query = await ApplicationPipelineHarness.SendAsync(provider, new ThrowingQuery("upstream timed out"));

        output.WriteLine($"[observed] command: {ApplicationPipelineHarness.Describe(command)}; query: {ApplicationPipelineHarness.Describe(query)}");
        command.PrimaryCategory.Should().Be(query.PrimaryCategory, "Contract: IErrorPolicy maps the same exception the same way for a command and a query");
    }

    [Fact, Trait("KnownDefect", "REL-064")]
    public async Task Pipeline_CustomErrorPolicy_AppliesToCommandHandlerExceptions()
    {
        using var provider = ApplicationPipelineHarness.Build(extra: s => s.AddSingleton<IErrorPolicy, ConflictEverythingPolicy>());

        var command = await ApplicationPipelineHarness.SendAsync(provider, new ThrowingCommand("x"));
        var query = await ApplicationPipelineHarness.SendAsync(provider, new ThrowingQuery("x"));

        output.WriteLine($"[observed] custom policy command: {ApplicationPipelineHarness.Describe(command)}; query: {ApplicationPipelineHarness.Describe(query)}");
        query.PrimaryCategory.Should().Be(ErrorCategory.Concurrency, "the custom policy applies to queries");
        command.PrimaryCategory.Should().Be(ErrorCategory.Concurrency, "Contract: the custom IErrorPolicy also applies to command handler exceptions");
    }
}
