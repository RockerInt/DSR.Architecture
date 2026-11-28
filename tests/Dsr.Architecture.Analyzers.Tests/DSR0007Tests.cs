using FluentAssertions;
using Xunit;

namespace Dsr.Architecture.Analyzers.Tests;

public sealed class DSR0007Tests
{
    [Fact]
    public void Flags_Dispatcher_That_Uses_IEventPublisher()
    {
        const string source = """
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;
            using Dsr.Architecture.Application.Abstractions;
            using Dsr.Architecture.Domain.Events;

            namespace App.Bad
            {
                public sealed class BadDispatcher : IDomainEventDispatcher
                {
                    private readonly IEventPublisher _publisher;
                    public BadDispatcher(IEventPublisher publisher) => _publisher = publisher;

                    public Task DispatchAsync(IReadOnlyCollection<IDomainEvent> events, CancellationToken ct = default)
                        => _publisher.PublishAsync(events, ct);
                }
            }
            """;

        var diags = AnalyzerTestHarness.RunAnalyzer(
            new DSR0007_DomainEventDispatcherBoundaryAnalyzer(), source);

        diags.Should().Contain(d => d.Id == "DSR0007");
    }

    [Fact]
    public void Allows_Dispatcher_That_Uses_Only_OutboxWriter_And_System()
    {
        const string source = """
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;
            using Dsr.Architecture.Application.Abstractions;
            using Dsr.Architecture.Domain.Events;

            namespace App.Good
            {
                public sealed class GoodDispatcher : IDomainEventDispatcher
                {
                    private readonly IOutboxWriter _outbox;
                    public GoodDispatcher(IOutboxWriter outbox) => _outbox = outbox;

                    public Task DispatchAsync(IReadOnlyCollection<IDomainEvent> events, CancellationToken ct = default)
                        => _outbox.WriteAsync(events, ct);
                }
            }
            """;

        var diags = AnalyzerTestHarness.RunAnalyzer(
            new DSR0007_DomainEventDispatcherBoundaryAnalyzer(), source);

        diags.Should().NotContain(d => d.Id == "DSR0007",
            "a dispatcher that only uses IOutboxWriter + BCL is correct by construction.");
    }
}
