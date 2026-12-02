using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using Dsr.Architecture.Result;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Application;

/// <summary>
/// REL-054 and REL-059 repros through the real <c>AddDsrApplication</c> container (validation on) and the framework
/// <c>OutcomeIdempotencyStore</c>. Imported from the deep-review harness XCHK-A a3/a4 (commit 8149ea4).
/// </summary>
public sealed class IdempotencyReproTests(ITestOutputHelper output)
{
    // REL-054 (Expected: keys scoped by request type, with a conflict reported on mismatch).
    [Fact, Trait("KnownDefect", "REL-054")]
    public async Task Idempotency_CommandsOfDifferentTypesSharingKey_RunTheirOwnHandler()
    {
        using var provider = ApplicationPipelineHarness.Build();

        var a = await ApplicationPipelineHarness.SendAsync(provider, new CommandA("shared-key"));
        var b = await ApplicationPipelineHarness.SendAsync(provider, new CommandB("shared-key"));

        var probe = provider.GetRequiredService<HandlerProbe>();
        output.WriteLine($"[observed] A: {ApplicationPipelineHarness.Describe(a)} Value='{a.Value}'; B(same key): {ApplicationPipelineHarness.Describe(b)} Value='{b.Value}'; A runs={probe.Runs(nameof(CommandA))} B runs={probe.Runs(nameof(CommandB))}");

        probe.Runs(nameof(CommandB)).Should().Be(1, "Contract: a key reused by a different request type must not replay another command's result");
        b.IsSuccess.Should().BeTrue();
        b.Value.Should().Be("B-result", "Contract: command B gets its own result, not command A's cached value");
    }

    // REL-054: a type mismatch with a different response type is reported as a conflict, not Critical.
    // Either correct outcome is accepted: the command runs on its own scoped key, or a concurrency conflict is reported.
    [Fact, Trait("KnownDefect", "REL-054")]
    public async Task Idempotency_KeyReusedWithDifferentResponseType_IsNotCritical()
    {
        using var provider = ApplicationPipelineHarness.Build();

        await ApplicationPipelineHarness.SendAsync(provider, new CommandA("shared-key"));
        var c = await ApplicationPipelineHarness.SendAsync(provider, new CommandC("shared-key"));
        output.WriteLine($"[observed] C(Outcome<int>, same key): {ApplicationPipelineHarness.Describe(c)}");

        var ranOwnHandler = c.IsSuccess && c.Value == 42;
        var reportedConflict = !c.IsSuccess && c.PrimaryCategory == ErrorCategory.Concurrency;
        (ranOwnHandler || reportedConflict).Should().BeTrue(
            "Contract: a type mismatch on a reused key is a conflict or an independent run, never Critical ({0})", ApplicationPipelineHarness.Describe(c));
    }

    // REL-059 (Expected: store successes and deterministic failures only).
    [Fact, Trait("KnownDefect", "REL-059")]
    public async Task Idempotency_TransientUnavailableFailure_IsNotReplayedOnRetry()
    {
        using var provider = ApplicationPipelineHarness.Build();

        var first = await ApplicationPipelineHarness.SendAsync(provider, new FlakyCommand("k-flaky"));
        var retry = await ApplicationPipelineHarness.SendAsync(provider, new FlakyCommand("k-flaky"));

        var probe = provider.GetRequiredService<HandlerProbe>();
        output.WriteLine($"[observed] send#1: {ApplicationPipelineHarness.Describe(first)}; send#2: {ApplicationPipelineHarness.Describe(retry)}; handler runs={probe.Runs(nameof(FlakyCommand))}");

        first.IsSuccess.Should().BeFalse("the injected first run is a transient failure");
        probe.Runs(nameof(FlakyCommand)).Should().Be(2, "Contract: a transient failure is not stored, so the retry runs the handler");
        retry.IsSuccess.Should().BeTrue("Contract: the retry succeeds instead of replaying the stored transient failure ({0})", ApplicationPipelineHarness.Describe(retry));
    }
}
