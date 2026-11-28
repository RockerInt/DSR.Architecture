namespace Dsr.Architecture.Application.Abstractions;

public interface IRequestSanitizer
{
    /// <summary>Returns a projection of <paramref name="payload"/> safe to log.</summary>
    object? Redact(object? payload);
}
