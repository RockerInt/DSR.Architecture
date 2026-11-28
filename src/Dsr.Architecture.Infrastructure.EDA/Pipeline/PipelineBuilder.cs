using Dsr.Architecture.Infrastructure.EDA.Abstractions.Pipeline;

namespace Dsr.Architecture.Infrastructure.EDA.Pipeline;

/// <summary>
/// Composes a chain of middleware factories into a single
/// <see cref="ConsumerDelegate"/>. Built once per consumer at startup; the
/// resulting delegate is a closed-over chain — no allocations, no LINQ,
/// no reflection on the hot path. Mirrors ASP.NET Core's
/// <c>RequestDelegate</c> builder shape so LLMs and humans recognise it.
/// </summary>
internal sealed class PipelineBuilder
{
    private readonly List<Func<ConsumerDelegate, ConsumerDelegate>> _components = [];

    /// <summary>
    /// Appends a middleware factory. The factory receives the next
    /// delegate in the chain and returns a wrapping delegate. Order of
    /// <c>Use</c> calls = outer-to-inner execution order.
    /// </summary>
    public PipelineBuilder Use(Func<ConsumerDelegate, ConsumerDelegate> middleware)
    {
        ArgumentNullException.ThrowIfNull(middleware);
        _components.Add(middleware);
        return this;
    }

    /// <summary>
    /// Builds the closed-over delegate chain. <paramref name="terminal"/>
    /// is the innermost call (typically the typed
    /// <c>IEventConsumer&lt;TEvent&gt;.HandleAsync</c> invocation).
    /// </summary>
    public ConsumerDelegate Build(ConsumerDelegate terminal)
    {
        ArgumentNullException.ThrowIfNull(terminal);
        var pipeline = terminal;
        for (var i = _components.Count - 1; i >= 0; i--)
        {
            pipeline = _components[i](pipeline);
        }
        return pipeline;
    }
}
