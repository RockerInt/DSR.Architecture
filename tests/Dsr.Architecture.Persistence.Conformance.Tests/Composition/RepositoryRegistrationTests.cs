using System.Reflection;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Composition;

/// <summary>
/// FS-REL-02a: the public surface and the one-owner rule of <see cref="RepositoryRegistration{TId, TAggregate}"/>.
/// A real <see cref="ServiceCollection"/> only; no container is built and no infrastructure is contacted.
/// </summary>
[Trait("Category", "Unit")]
public sealed class RepositoryRegistrationTests
{
    private sealed class FirstContext;

    private sealed class SecondContext;

    private static ServiceDescriptor ReadDescriptor() =>
        ServiceDescriptor.Scoped<IReadRepository<Guid, Order>>(_ => throw new InvalidOperationException("never resolved"));

    private static ServiceDescriptor WriteDescriptor() =>
        ServiceDescriptor.Scoped<IWriteRepository<Guid, Order>>(_ => throw new InvalidOperationException("never resolved"));

    private static ServiceDescriptor CounterReadDescriptor() =>
        ServiceDescriptor.Scoped<IReadRepository<int, Counter>>(_ => throw new InvalidOperationException("never resolved"));

    private static IReadOnlyList<ServiceDescriptor> Unified() => [ReadDescriptor(), WriteDescriptor()];

    private static IReadOnlyList<ServiceDescriptor> Read() => [ReadDescriptor()];

    private static IReadOnlyList<ServiceDescriptor> Write() => [WriteDescriptor()];

    private static List<ServiceDescriptor> IndexDescriptors(IServiceCollection services) =>
        [.. services.Where(d => d.ServiceType.Assembly == typeof(RepositoryRegistration<,>).Assembly
                                && !d.ServiceType.IsPublic
                                && !d.ServiceType.IsGenericType)];

    [Fact]
    public void PublicSurface_IsExactlyAddServicesAndReadRepositoryDescriptor_Sealed_WithoutPublicConstructor()
    {
        var type = typeof(RepositoryRegistration<,>);

        type.IsSealed.Should().BeTrue();
        type.IsPublic.Should().BeTrue();
        type.GetConstructors(BindingFlags.Public | BindingFlags.Instance).Should().BeEmpty();

        var publicMembers = type
            .GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(m => $"{m.MemberType}:{m.Name}")
            .Order(StringComparer.Ordinal)
            .ToArray();

        publicMembers.Should().Equal(
            "Method:Add",
            "Method:get_ReadRepositoryDescriptor",
            "Method:get_Services",
            "Property:ReadRepositoryDescriptor",
            "Property:Services");
    }

    [Fact]
    public void Add_AddsDescriptorsInOrder_AndReturnsServicesAndReadDescriptor()
    {
        var services = new ServiceCollection();
        var descriptors = Unified();

        var registration = RepositoryRegistration<Guid, Order>.Add(services, typeof(FirstContext), descriptors);

        registration.Services.Should().BeSameAs(services);
        registration.ReadRepositoryDescriptor.Should().BeSameAs(descriptors[0]);
        var added = services.Where(d => d.ServiceType != IndexDescriptors(services).Single().ServiceType).ToList();
        added.Should().HaveCount(2);
        added[0].Should().BeSameAs(descriptors[0]);
        added[1].Should().BeSameAs(descriptors[1]);
    }

    [Fact]
    public void Add_ReadRepositoryDescriptor_IsNull_WhenNoReadDescriptorIsAdded()
    {
        var services = new ServiceCollection();

        var registration = RepositoryRegistration<Guid, Order>.Add(services, typeof(FirstContext), Write());

        registration.ReadRepositoryDescriptor.Should().BeNull();
    }

    [Fact]
    public void Add_ReadRepositoryDescriptor_IsTheReadDescriptor_InReadMode()
    {
        var services = new ServiceCollection();
        var descriptors = Read();

        var registration = RepositoryRegistration<Guid, Order>.Add(services, typeof(FirstContext), descriptors);

        registration.ReadRepositoryDescriptor.Should().BeSameAs(descriptors[0]);
    }

    public static TheoryData<string, string> ModePairs => new()
    {
        { "unified", "unified" },
        { "unified", "read" },
        { "unified", "write" },
        { "read", "unified" },
        { "read", "read" },
        { "read", "write" },
        { "write", "unified" },
        { "write", "read" },
        { "write", "write" },
    };

    private static IReadOnlyList<ServiceDescriptor> ForMode(string mode) => mode switch
    {
        "unified" => Unified(),
        "read" => Read(),
        "write" => Write(),
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "unknown mode"),
    };

    [Theory, MemberData(nameof(ModePairs))]
    public void Add_SecondClaimOfSamePair_ThrowsNamingBothContexts_ForEveryModeCombination(string firstMode, string secondMode)
    {
        var services = new ServiceCollection();
        RepositoryRegistration<Guid, Order>.Add(services, typeof(FirstContext), ForMode(firstMode));
        var countBefore = services.Count;

        var act = () => RepositoryRegistration<Guid, Order>.Add(services, typeof(SecondContext), ForMode(secondMode));

        act.Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain(typeof(FirstContext).ToString())
            .And.Contain(typeof(SecondContext).ToString());
        services.Should().HaveCount(countBefore, "a rejected claim must not add descriptors");
    }

    [Fact]
    public void Add_SecondClaimFromSameContext_AlsoThrows()
    {
        var services = new ServiceCollection();
        RepositoryRegistration<Guid, Order>.Add(services, typeof(FirstContext), Read());

        var act = () => RepositoryRegistration<Guid, Order>.Add(services, typeof(FirstContext), Write());

        act.Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain(typeof(FirstContext).ToString());
    }

    [Fact]
    public void Add_OwnerRule_AppliesRegardlessOfCallOrder()
    {
        var forward = new ServiceCollection();
        RepositoryRegistration<Guid, Order>.Add(forward, typeof(FirstContext), Unified());
        var backward = new ServiceCollection();
        RepositoryRegistration<Guid, Order>.Add(backward, typeof(SecondContext), Unified());

        var forwardAct = () => RepositoryRegistration<Guid, Order>.Add(forward, typeof(SecondContext), Unified());
        var backwardAct = () => RepositoryRegistration<Guid, Order>.Add(backward, typeof(FirstContext), Unified());

        forwardAct.Should().Throw<InvalidOperationException>().Which.Message
            .Should().Contain(typeof(FirstContext).ToString()).And.Contain(typeof(SecondContext).ToString());
        backwardAct.Should().Throw<InvalidOperationException>().Which.Message
            .Should().Contain(typeof(FirstContext).ToString()).And.Contain(typeof(SecondContext).ToString());
    }

    [Fact]
    public void Add_DistinctPairs_CoexistAcrossContexts_WithExactlyOneIndexDescriptor()
    {
        var services = new ServiceCollection();

        RepositoryRegistration<Guid, Order>.Add(services, typeof(FirstContext), Unified());
        RepositoryRegistration<int, Counter>.Add(services, typeof(SecondContext), [CounterReadDescriptor()]);
        RepositoryRegistration<string, SqliteOrder>.Add(services, typeof(FirstContext), []);

        var index = IndexDescriptors(services);
        index.Should().ContainSingle();
        services.Should().HaveCount(2 + 1 + 1);
    }

    [Fact]
    public void Add_IndexDescriptor_IsSingletonInstance_NonPublicAndNonGeneric()
    {
        var services = new ServiceCollection();
        RepositoryRegistration<Guid, Order>.Add(services, typeof(FirstContext), Read());

        var index = IndexDescriptors(services).Single();

        index.ServiceType.IsPublic.Should().BeFalse();
        index.ServiceType.IsNestedPublic.Should().BeFalse();
        index.ServiceType.IsGenericType.Should().BeFalse();
        index.Lifetime.Should().Be(ServiceLifetime.Singleton);
        index.ImplementationInstance.Should().NotBeNull();
    }

    [Fact]
    public void Add_NullArguments_Throw()
    {
        var services = new ServiceCollection();

        var nullServices = () => RepositoryRegistration<Guid, Order>.Add(null!, typeof(FirstContext), Read());
        var nullContext = () => RepositoryRegistration<Guid, Order>.Add(services, null!, Read());
        var nullDescriptors = () => RepositoryRegistration<Guid, Order>.Add(services, typeof(FirstContext), null!);

        nullServices.Should().Throw<ArgumentNullException>();
        nullContext.Should().Throw<ArgumentNullException>();
        nullDescriptors.Should().Throw<ArgumentNullException>();
        services.Should().BeEmpty();
    }

    [Fact]
    public void Add_SeparateCollections_HaveIndependentIndexes()
    {
        var first = new ServiceCollection();
        var second = new ServiceCollection();

        RepositoryRegistration<Guid, Order>.Add(first, typeof(FirstContext), Read());
        var act = () => RepositoryRegistration<Guid, Order>.Add(second, typeof(SecondContext), Read());

        act.Should().NotThrow();
    }
}
