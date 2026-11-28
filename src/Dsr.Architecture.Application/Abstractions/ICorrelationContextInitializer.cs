namespace Dsr.Architecture.Application.Abstractions;

/// <summary>Write-side owned by transport middleware / consumer hosts.</summary>
public interface ICorrelationContextInitializer
{
    void Set(string? correlationId);
}
