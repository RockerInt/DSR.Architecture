# DSR.Architecture.EventSourcing

![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.EventSourcing?style=flat-square)

Event-sourcing abstractions for the DSR.Architecture solution. Defines the event store contract and event-sourced repository interface so aggregates can be loaded from and saved as streams of domain events with optimistic concurrency control.

## Features

- **IEventStore**: Persist and load domain events by aggregate ID. `LoadAsync` returns the event history for an aggregate; `AppendAsync` appends new events with an expected version for optimistic concurrency.
- **IEventSourcedRepository<T, TId>**: Repository for event-sourced aggregates. `LoadAsync` reconstructs an aggregate from its event stream; `SaveAsync` persists uncommitted events with a version check.

Implementations typically depend on **Dsr.Architecture.Domain** (for `IDomainEvent`, `Result`, `AggregateRoot`) and provide storage-specific event store and repository implementations.

## Usage

Reference this package when building event-sourced aggregates and need a generic event store and repository abstraction. Implement `IEventStore` and `IEventSourcedRepository<T, TId>` in your infrastructure layer (e.g. SQL, Event Store, or other event storage).

## Installation

Once published, install via NuGet:

```bash
dotnet add package Dsr.Architecture.EventSourcing
```

## Dependencies

- Dsr.Architecture.Domain (project or package reference) for domain events, result types, and aggregate root.

## Contributing

Contributions are welcome! Please submit issues or pull requests via [GitHub](https://github.com/RockerInt/DSR.Architecture).

## License

This project is licensed under the MIT License. See the [LICENSE](https://github.com/RockerInt/DSR.Architecture/blob/main/LICENSE) for details.

## Authors

- Jonathan Jimenez

## Tags

event-sourcing, event-store, aggregates, architecture, modular, enterprise, dsr-architecture
