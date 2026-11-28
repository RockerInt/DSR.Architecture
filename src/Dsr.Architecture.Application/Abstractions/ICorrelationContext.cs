namespace Dsr.Architecture.Application.Abstractions;

/// <summary>Read-only correlation accessor consumed by behaviors.</summary>
public interface ICorrelationContext
{
    string? CorrelationId { get; }
}
