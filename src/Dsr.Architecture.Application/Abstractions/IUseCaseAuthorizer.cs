using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Authorization entry point. Returns an <see cref="Outcome"/>:
/// <c>Success</c> for permitted, a failure carrying
/// <see cref="ErrorCatalog.AuthzUnauthorized"/> or
/// <see cref="ErrorCatalog.AuthzForbidden"/> otherwise.
/// </summary>
public interface IUseCaseAuthorizer<in TRequest>
{
    Task<Outcome> AuthorizeAsync(TRequest request, CancellationToken cancellationToken);
}
