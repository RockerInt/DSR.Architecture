using Dsr.Architecture.Domain.Aggregates;
using Microsoft.Extensions.DependencyInjection;

namespace Dsr.Architecture.Persistence.Abstractions;

/// <summary>
/// The result of registering the repository services of one aggregate through a provider builder.
/// Registration goes through <see cref="Add"/>, which enforces one owning context per
/// <c>(TId, TAggregate)</c> pair across every provider, mode and call order.
/// </summary>
/// <typeparam name="TId">The aggregate identifier type.</typeparam>
/// <typeparam name="TAggregate">The aggregate type.</typeparam>
public sealed class RepositoryRegistration<TId, TAggregate>
    where TId : IEquatable<TId>, IComparable<TId>
    where TAggregate : class, IAggregateRoot<TId>
{
    private RepositoryRegistration(IServiceCollection services, ServiceDescriptor? readRepositoryDescriptor)
    {
        Services = services;
        ReadRepositoryDescriptor = readRepositoryDescriptor;
    }

    /// <summary>
    /// Claims <c>(TId, TAggregate)</c> for <paramref name="contextType"/> in the collection's owner index,
    /// adds the descriptors and returns the registration.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="contextType">The context that owns the aggregate.</param>
    /// <param name="descriptors">The repository descriptors to add, in order.</param>
    /// <returns>The registration.</returns>
    /// <exception cref="InvalidOperationException">
    /// The pair is already claimed; the message names both contexts.
    /// </exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1000:Do not declare static members on generic types",
        Justification = "ADR-REL-013 fixes Add as the only factory (no public constructor), so every registration passes the owner check.")]
    public static RepositoryRegistration<TId, TAggregate> Add(
        IServiceCollection services,
        Type contextType,
        IReadOnlyList<ServiceDescriptor> descriptors)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(contextType);
        ArgumentNullException.ThrowIfNull(descriptors);

        GetOrAddIndex(services).Claim(typeof(TId), typeof(TAggregate), contextType);

        ServiceDescriptor? readDescriptor = null;
        var readServiceType = typeof(IReadRepository<TId, TAggregate>);
        foreach (var descriptor in descriptors)
        {
            services.Add(descriptor);
            if (descriptor.ServiceType == readServiceType)
            {
                readDescriptor = descriptor;
            }
        }

        return new RepositoryRegistration<TId, TAggregate>(services, readDescriptor);
    }

    /// <summary>The service collection the repository was registered in.</summary>
    public IServiceCollection Services { get; }

    /// <summary>
    /// The <see cref="IReadRepository{TId, TAggregate}"/> descriptor added by <see cref="Add"/>;
    /// <see langword="null"/> in write mode.
    /// </summary>
    public ServiceDescriptor? ReadRepositoryDescriptor { get; }

    private static RepositoryOwnerIndex GetOrAddIndex(IServiceCollection services)
    {
        foreach (var descriptor in services)
        {
            if (descriptor.ServiceType == typeof(RepositoryOwnerIndex)
                && descriptor.ImplementationInstance is RepositoryOwnerIndex existing)
            {
                return existing;
            }
        }

        var index = new RepositoryOwnerIndex();
        services.AddSingleton(index);
        return index;
    }
}

/// <summary>
/// Owner index stored once per collection as a singleton instance descriptor. Non-contract detail:
/// it is outside every documented service set. Non-generic so there is one index per collection,
/// not one per closed generic.
/// </summary>
internal sealed class RepositoryOwnerIndex
{
    private readonly Dictionary<(Type Id, Type Aggregate), Type> _owners = [];

    public void Claim(Type idType, Type aggregateType, Type contextType)
    {
        if (_owners.TryGetValue((idType, aggregateType), out var owner))
        {
            throw new InvalidOperationException(
                $"Aggregate '{aggregateType}' with id '{idType}' is already registered by context '{owner}'; " +
                $"context '{contextType}' cannot register it again. Each aggregate has exactly one owning context.");
        }

        _owners[(idType, aggregateType)] = contextType;
    }
}
