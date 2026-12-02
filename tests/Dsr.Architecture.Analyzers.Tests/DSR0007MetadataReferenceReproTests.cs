using FluentAssertions;
using Dsr.Architecture.Analyzers.Tests.Infrastructure;
using Xunit;

namespace Dsr.Architecture.Analyzers.Tests;

/// <summary>
/// REL-066: DSR0007 allow-lists the assembly name "Dsr.Architecture.Application.Abstractions",
/// which does not exist (the types live in Dsr.Architecture.Application). The existing harness
/// compiles stubs into the same assembly and masks this. These tests compile consumer source
/// against metadata references of the built framework assemblies, with no stubs.
/// The dispatcher base type is fully qualified because the Domain assembly also declares an
/// IDomainEventDispatcher in Dsr.Architecture.Domain.Events (the simple name is ambiguous).
/// </summary>
public sealed class DSR0007MetadataReferenceReproTests
{
    [Fact]
    [Trait("KnownDefect", "REL-066")]
    public void Allows_OutboxOnly_Dispatcher_Compiled_Against_Built_Framework_Assemblies()
    {
        const string source = """
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;
            using Dsr.Architecture.Application.Abstractions;
            using Dsr.Architecture.Domain.Events;

            namespace Consumer
            {
                public sealed class OutboxOnlyDispatcher : Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher
                {
                    private readonly IOutboxWriter _writer;
                    public OutboxOnlyDispatcher(IOutboxWriter writer) => _writer = writer;

                    public Task DispatchAsync(IReadOnlyCollection<IDomainEvent> events, CancellationToken cancellationToken = default)
                        => _writer.WriteAsync(events, cancellationToken);
                }
            }
            """;

        var diagnostics = MetadataReferenceAnalyzerRunner.Run(
            new DSR0007_DomainEventDispatcherBoundaryAnalyzer(), source);

        diagnostics.Where(d => d.Id == "DSR0007").Should().BeEmpty(
            "a dispatcher that only calls IOutboxWriter is the shape the DSR0007 message recommends");
    }

    [Fact]
    [Trait("Category", "Contract")]
    public void Flags_Dispatcher_That_Uses_IEventPublisher_Compiled_Against_Built_Framework_Assemblies()
    {
        const string source = """
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;
            using Dsr.Architecture.Application.Abstractions;
            using Dsr.Architecture.Domain.Events;
            using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

            namespace Consumer
            {
                public sealed class PublishingDispatcher : Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher
                {
                    private readonly IEventPublisher _publisher;
                    public PublishingDispatcher(IEventPublisher publisher) => _publisher = publisher;

                    public Task DispatchAsync(IReadOnlyCollection<IDomainEvent> events, CancellationToken cancellationToken = default)
                        => _publisher.PublishAsync((IIntegrationEvent)null!, cancellationToken);
                }
            }
            """;

        var diagnostics = MetadataReferenceAnalyzerRunner.Run(
            new DSR0007_DomainEventDispatcherBoundaryAnalyzer(), source);

        diagnostics.Should().Contain(d => d.Id == "DSR0007",
            "bypassing the outbox through IEventPublisher is a real boundary violation");
    }
}
