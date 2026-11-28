namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Default in-process correlation store. Implements both the read side
/// (<see cref="ICorrelationContext"/>) and the write side
/// (<see cref="ICorrelationContextInitializer"/>) backed by a single
/// <see cref="AsyncLocal{T}"/>, so that a correlation id assigned by
/// transport middleware (HTTP/EDA consumer) flows into pipeline behaviors
/// within the same logical execution context.
/// </summary>
/// <remarks>
/// Register as a singleton bound to BOTH interfaces — the instance is
/// thread-safe via <see cref="AsyncLocal{T}"/>. Hosts that want a custom
/// accessor (e.g. <c>IHttpContextAccessor</c>-backed) replace this binding.
/// </remarks>
internal sealed class DefaultCorrelationContext : ICorrelationContext, ICorrelationContextInitializer
{
    private readonly AsyncLocal<string?> _current = new();

    public string? CorrelationId => _current.Value;

    public void Set(string? correlationId) => _current.Value = correlationId;
}
