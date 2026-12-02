using System.Text.Json;
using Dsr.Architecture.Result;
using FluentAssertions;
using FluentAssertions.Execution;

namespace Dsr.Architecture.Conformance.Core.Tests.Result;

public sealed class OutcomeSerializationReproTests
{
    private static Outcome<string> FailedOutcome() =>
        Outcome<string>.Failure(new Error(ErrorCatalog.ValidationFailed, ErrorCategory.Validation, "name required"), "corr-1");

    [Fact]
    [Trait("Category", "Contract")]
    public void Serialize_ShouldWriteSuccessShape_WhenOutcomeSucceeds()
    {
        var json = JsonSerializer.Serialize(Outcome<string>.Success("ok", "corr-1"));

        using var doc = JsonDocument.Parse(json);
        doc.RootElement.GetProperty("Value").GetString().Should().Be("ok");
        doc.RootElement.GetProperty("Errors").GetArrayLength().Should().Be(0);
        doc.RootElement.GetProperty("CorrelationId").GetString().Should().Be("corr-1");
    }

    [Fact]
    [Trait("Category", "Contract")]
    public void RoundTrip_ShouldRemainSuccess_WhenOutcomeSucceeds()
    {
        var json = JsonSerializer.Serialize(Outcome<string>.Success("ok", "corr-1"));

        var back = JsonSerializer.Deserialize<Outcome<string>>(json);

        back.IsSuccess.Should().BeTrue();
    }

    // Expected (register): a lossless round-trip, or a loud failure. Either is accepted; only a silent success is rejected.
    [Fact]
    [Trait("KnownDefect", "REL-053")]
    public void RoundTrip_ShouldBeLosslessOrFailLoudly_WhenOutcomeFailed()
    {
        var json = JsonSerializer.Serialize(FailedOutcome());

        using var scope = new AssertionScope();
        AssertLosslessOrLoud("reflection", () => JsonSerializer.Deserialize<Outcome<string>>(json));
        AssertLosslessOrLoud("OutcomeJsonSerializerContext",
            () => JsonSerializer.Deserialize(json, OutcomeJsonSerializerContext.Default.OutcomeString));
    }

    private static void AssertLosslessOrLoud(string path, Func<Outcome<string>> deserialize)
    {
        Outcome<string> back = default;
        var loud = Record.Exception(() => back = deserialize());
        if (loud is not null)
            return; // a loud failure satisfies the contract

        back.IsFailure.Should().BeTrue("a failed Outcome must not read back as success ({0})", path);
        back.Errors.Should().ContainSingle("the error must survive the round-trip ({0})", path);
    }
}
