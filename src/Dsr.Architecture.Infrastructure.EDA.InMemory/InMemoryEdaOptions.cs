namespace Dsr.Architecture.Infrastructure.EDA.InMemory;

/// <summary>
/// Configuration shape consumed by
/// <see cref="InMemoryEdaExtensions.AddInMemoryEda"/>. The bus name is
/// passed to <c>ConsumerContext.BusName</c>; consumer subscriptions are
/// resolved from the composition-time <c>IConsumerRegistry</c> populated
/// by <c>IEdaBuilder.MapConsumer</c> (no manual subscription wiring).
/// </summary>
public sealed class InMemoryEdaOptions
{
    /// <summary>Logical bus name. Default: "default".</summary>
    public string BusName { get; set; } = "default";
}
