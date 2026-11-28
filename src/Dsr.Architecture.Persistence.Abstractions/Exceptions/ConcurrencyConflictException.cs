namespace Dsr.Architecture.Persistence.Abstractions.Exceptions;

/// <summary>Provider-translated concurrency conflict. Transport-free.</summary>
public sealed class ConcurrencyConflictException : Exception
{
    public ConcurrencyConflictException(string message) : base(message) { }
    public ConcurrencyConflictException(string message, Exception innerException)
        : base(message, innerException) { }
}
