using System.Collections.Concurrent;
using Dsr.Architecture.Conformance.Core.Tests.Infrastructure;
using Dsr.Architecture.Utilities.TryCatch;
using FluentAssertions;

namespace Dsr.Architecture.Conformance.Core.Tests.TryCatch;

[Collection(ConsoleCaptureCollection.Name)]
public sealed class TryCatchReproTests
{
    private static Task Mark(ConcurrentQueue<string> log, string entry)
    {
        log.Enqueue(entry);
        return Task.CompletedTask;
    }

    // Try is gated on a TaskCompletionSource, so ordering is observed without timing thresholds (K.2.2).
    private static async Task GatedTry(ConcurrentQueue<string> log, Task gate)
    {
        log.Enqueue("try:start");
        await gate;
        log.Enqueue("try:end");
    }

    [Fact]
    [Trait("Category", "Contract")]
    public async Task Apply_ShouldRunCatchFunc_WhenTryFails()
    {
        var caught = new List<string>();
        var originalOut = Console.Out;
        Console.SetOut(TextWriter.Null);
        try
        {
            await new object()
                .Try(Task.FromException(new InvalidOperationException("boom")))
                .Catch(ex => { caught.Add(ex.Message); return Task.CompletedTask; })
                .Apply();
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        caught.Should().Equal("boom");
    }

    [Fact]
    [Trait("KnownDefect", "REL-067")]
    public async Task Apply_ShouldNotRunCatchTask_WhenTryCompletesSuccessfully()
    {
        var log = new ConcurrentQueue<string>();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tryCatch = new object().Try(GatedTry(log, gate.Task)).Catch(Mark(log, "catch"));
        gate.SetResult();
        await tryCatch.Apply();

        log.Should().NotContain("catch", "the catch block must not run when Try succeeds");
    }

    [Fact]
    [Trait("KnownDefect", "REL-067")]
    public async Task Apply_ShouldNotStartFinallyTask_BeforeTryCompletes()
    {
        var log = new ConcurrentQueue<string>();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tryCatch = new object().Try(GatedTry(log, gate.Task)).Finally(Mark(log, "finally"));
        var beforeTryCompletes = log.ToArray();
        gate.SetResult();
        await tryCatch.Apply();

        beforeTryCompletes.Should().NotContain("finally", "finally must not start while Try is still running");
        log.Should().Equal("try:start", "try:end", "finally");
    }

    [Fact]
    [Trait("KnownDefect", "REL-049")]
    public async Task Apply_ShouldWriteNothingToConsole_WhenTryFails()
    {
        var captured = new StringWriter();
        var originalOut = Console.Out;
        Console.SetOut(captured);
        try
        {
            await new object().Try(Task.FromException(new InvalidOperationException("secret-connection-string"))).Apply();
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        captured.ToString().Should().BeEmpty("library code must not write exceptions to Console.Out");
    }

    [Fact]
    [Trait("KnownDefect", "REL-049")]
    public async Task ApplyOfT_ShouldWriteNothingToConsole_WhenTryFails()
    {
        var captured = new StringWriter();
        var originalOut = Console.Out;
        Console.SetOut(captured);
        try
        {
            await new object().Try(Task.FromException<string?>(new InvalidOperationException("secret-connection-string"))).Apply();
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        captured.ToString().Should().BeEmpty("library code must not write exceptions to Console.Out");
    }
}
