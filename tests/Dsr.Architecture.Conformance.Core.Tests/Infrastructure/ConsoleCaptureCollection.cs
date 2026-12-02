namespace Dsr.Architecture.Conformance.Core.Tests.Infrastructure;

/// <summary>
/// K.2.3 justification: the shared resource is the process-global <see cref="Console.Out"/>. TryCatch writes caught
/// exceptions to it (REL-049), and the tests that redirect it must not overlap with any other test that runs TryCatch.
/// This type stays public because xUnit requires collection definitions to be public (xUnit1027); FF-T01 exempts it through the <c>[CollectionDefinition]</c> rule.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ConsoleCaptureCollection
{
    public const string Name = "Console.Out capture";
}
