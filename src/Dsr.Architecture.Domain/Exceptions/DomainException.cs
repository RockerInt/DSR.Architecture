using Dsr.Architecture.Result;

namespace Dsr.Architecture.Domain.Exceptions;

/// <summary>
/// Base class for exceptions that occur within the domain layer. Carries an
/// optional catalog-backed <see cref="Error"/> so the exception-handling
/// pipeline can translate the failure into an <see cref="Outcome"/> without
/// losing domain-specific classification.
/// </summary>
public abstract class DomainException(string message, Error? domainError = null) : Exception(message)
{
    /// <summary>
    /// Catalog-backed error describing the domain-layer failure that caused
    /// this exception. <c>null</c> if the exception is thrown without a
    /// classifier — the default error policy then maps the exception type.
    /// </summary>
    public Error? DomainError { get; } = domainError;
}
