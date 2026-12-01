using Microsoft.Extensions.Logging;
using Xunit.Abstractions;

namespace Dsr.Architecture.Conformance.Eda.Tests.Infrastructure;

internal sealed class XunitLoggerProvider(ITestOutputHelper output) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new L(output, categoryName);
    public void Dispose() { }
    private sealed class L(ITestOutputHelper o, string c) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            // ITestOutputHelper throws InvalidOperationException when a background log arrives after its test finished;
            // that one type is expected and ignored (any other exception propagates).
            try { o.WriteLine($"[log {logLevel}] {c.Split('.').Last()}: {formatter(state, exception)} {exception?.GetType().Name}: {exception?.Message}"); }
            catch (InvalidOperationException) { }
        }
    }
}
