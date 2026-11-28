using System.Collections.Concurrent;

namespace Dsr.Architecture.Eda.Tests.Idempotency;

/// <summary>
/// Tests event-level idempotency: delivering the same event (same EventId) multiple times
/// must produce identical aggregate state with no duplicate side-effects.
/// Per K.2.13 canonical pattern: create aggregate, process event, process same event again,
/// assert state equivalence and no duplicate domain events or outbox entries.
/// </summary>
[Trait("Category", "Unit")]
[Trait("Category", "EDA")]
public sealed class EventDeduplicationTests
{
    private static EventMetadata TestMetadata() =>
        new(Guid.Parse("00000000-0000-0000-0000-000000000099"), null, "test-user", "eda-test");

    [Fact]
    public async Task EventBus_ShouldTrackDeliveryCount_WhenSameEventDeliveredTwice()
    {
        // Arrange
        var bus = new InProcessEventBus();
        var processedEvents = new ConcurrentBag<Guid>();

        bus.Subscribe<OrderPlacedEvent>((@event, _) =>
        {
            processedEvents.Add(@event.EventId);
            return Task.CompletedTask;
        });

        var metadata = TestMetadata();
        var fixedEventId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var @event = new OrderPlacedEvent(Guid.NewGuid(), "Widget", 5, metadata)
        {
            EventId = fixedEventId,
            OccurredOnUtc = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };

        // Act — deliver same event twice (per K.2.13: at least 2x)
        await bus.DispatchAsync([@event]).ConfigureAwait(false);
        await bus.DispatchAsync([@event]).ConfigureAwait(false);

        // Assert
        bus.GetDeliveryCount(fixedEventId).Should().Be(2);
        processedEvents.Should().HaveCount(2);
        processedEvents.Should().AllSatisfy(id => id.Should().Be(fixedEventId));
    }

    [Fact]
    public async Task IdempotentHandler_ShouldProduceSameState_WhenEventDeliveredTwice()
    {
        // Arrange — handler with EventId-based dedup (simulates what consumers must do)
        var bus = new InProcessEventBus();
        var processedEventIds = new ConcurrentDictionary<Guid, bool>();
        var inventory = new ConcurrentDictionary<Guid, int>();

        bus.Subscribe<InventoryAdjustedEvent>((@event, _) =>
        {
            // Idempotent guard: skip if already processed
            if (!processedEventIds.TryAdd(@event.EventId, true))
                return Task.CompletedTask;

            inventory.AddOrUpdate(@event.ProductId, @event.Delta, (_, current) => current + @event.Delta);
            return Task.CompletedTask;
        });

        var metadata = TestMetadata();
        var productId = Guid.Parse("00000000-0000-0000-0000-000000000010");
        var fixedEventId = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var @event = new InventoryAdjustedEvent(productId, 10, metadata)
        {
            EventId = fixedEventId,
            OccurredOnUtc = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };

        // Act — deliver same event 3 times
        await bus.DispatchAsync([@event]).ConfigureAwait(false);
        var stateAfterFirst = inventory[productId];

        await bus.DispatchAsync([@event]).ConfigureAwait(false);
        var stateAfterSecond = inventory[productId];

        await bus.DispatchAsync([@event]).ConfigureAwait(false);
        var stateAfterThird = inventory[productId];

        // Assert — state is identical after all three deliveries
        stateAfterFirst.Should().Be(10);
        stateAfterSecond.Should().Be(10, "state must not change on duplicate delivery");
        stateAfterThird.Should().Be(10, "state must not change on triplicate delivery");

        // Assert — bus tracked all 3 deliveries, but handler only processed once
        bus.GetDeliveryCount(fixedEventId).Should().Be(3);
    }

    [Fact]
    public async Task IdempotentHandler_ShouldNotProduceDuplicateDomainEvents()
    {
        // Arrange — handler that raises a follow-up domain event, but only on first processing
        var bus = new InProcessEventBus();
        var processedEventIds = new ConcurrentDictionary<Guid, bool>();
        var followUpEvents = new ConcurrentBag<IDomainEvent>();

        bus.Subscribe<OrderPlacedEvent>((@event, _) =>
        {
            if (!processedEventIds.TryAdd(@event.EventId, true))
                return Task.CompletedTask;

            // Side-effect: emit a follow-up inventory adjustment
            var followUp = new InventoryAdjustedEvent(@event.OrderId, -@event.Quantity, @event.Metadata)
            {
                EventId = Guid.Parse("00000000-0000-0000-0000-000000000003"),
                OccurredOnUtc = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            };
            followUpEvents.Add(followUp);
            return Task.CompletedTask;
        });

        var metadata = TestMetadata();
        var fixedEventId = Guid.Parse("00000000-0000-0000-0000-000000000004");
        var @event = new OrderPlacedEvent(Guid.NewGuid(), "Gadget", 3, metadata)
        {
            EventId = fixedEventId,
            OccurredOnUtc = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };

        // Act — deliver twice
        await bus.DispatchAsync([@event]).ConfigureAwait(false);
        await bus.DispatchAsync([@event]).ConfigureAwait(false);

        // Assert — only one follow-up event produced (no duplicate side-effects per K.2.13)
        followUpEvents.Should().HaveCount(1, "duplicate delivery must NOT produce duplicate follow-up events");
    }

    [Fact]
    public async Task DifferentEvents_ShouldEachBeProcessedOnce()
    {
        // Arrange — two distinct events should both be processed
        var bus = new InProcessEventBus();
        var processedEventIds = new ConcurrentDictionary<Guid, bool>();
        var processedCount = 0;

        bus.Subscribe<OrderPlacedEvent>((@event, _) =>
        {
            if (processedEventIds.TryAdd(@event.EventId, true))
                Interlocked.Increment(ref processedCount);
            return Task.CompletedTask;
        });

        var metadata = TestMetadata();
        var event1 = new OrderPlacedEvent(Guid.NewGuid(), "A", 1, metadata)
        {
            EventId = Guid.Parse("00000000-0000-0000-0000-000000000005"),
            OccurredOnUtc = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        var event2 = new OrderPlacedEvent(Guid.NewGuid(), "B", 2, metadata)
        {
            EventId = Guid.Parse("00000000-0000-0000-0000-000000000006"),
            OccurredOnUtc = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };

        // Act
        await bus.DispatchAsync([event1, event2]).ConfigureAwait(false);
        await bus.DispatchAsync([event1, event2]).ConfigureAwait(false); // duplicate batch

        // Assert
        processedCount.Should().Be(2, "two distinct events should each be processed exactly once");
        bus.GetDeliveryCount(event1.EventId).Should().Be(2);
        bus.GetDeliveryCount(event2.EventId).Should().Be(2);
    }
}
