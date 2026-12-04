using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Dsr.Architecture.Application.Abstractions;

namespace Dsr.Architecture.Application.Behaviors;

/// <summary>
/// Per-request-type cache of the concrete FluentValidation validators.
/// Registered as scoped so the cache is built once per request scope
/// instead of on every use-case pipeline behavior construction.
/// </summary>
public sealed class ValidatorCache<TRequest>
{
    public IReadOnlyList<IValidator<TRequest>> Validators { get; }

    public ValidatorCache(IEnumerable<IValidator<TRequest>> validators)
        => Validators = validators.ToArray();
}

/// <summary>
/// Per-request-type cache of the optional authorizer. Registered as scoped
/// so the lookup happens once per request.
/// </summary>
public sealed class AuthorizerCache<TRequest>
{
    public IUseCaseAuthorizer<TRequest>? Authorizer { get; }

    public AuthorizerCache(IServiceProvider sp)
        => Authorizer = sp.GetService<IUseCaseAuthorizer<TRequest>>();
}

/// <summary>
/// Pre-materialized metrics sink array. Request-type-agnostic and registered
/// as singleton.
/// </summary>
public sealed class MetricsSinkCache
{
    public IUseCaseMetrics[] Items { get; }

    public MetricsSinkCache(IEnumerable<IUseCaseMetrics> sinks)
        => Items = sinks as IUseCaseMetrics[] ?? [.. sinks];
}
