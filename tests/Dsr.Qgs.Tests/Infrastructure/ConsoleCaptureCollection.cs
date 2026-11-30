using Xunit;

namespace Dsr.Qgs.Tests.Infrastructure;

// Tests that redirect the process-wide Console.Out / Console.Error join this collection.
// DisableParallelization makes it run alone, so no other test writes to the redirected
// writers or swaps them concurrently.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ConsoleCaptureCollection
{
    public const string Name = "ConsoleCapture";
}
