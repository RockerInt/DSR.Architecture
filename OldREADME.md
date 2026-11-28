# DSR.Architecture

Modular .NET solution for building enterprise applications with **Clean Architecture** and **Domain-Driven Design**. It provides reusable libraries for domain modeling, application use cases, persistence, event sourcing, and cross-cutting utilities.

## Solution structure

The main solution is located under `src/`:

```bash
dotnet build src/Dsr.Architecture.sln
```

### Projects

| Layer | Project | Description |
|-------|---------|-------------|
| **Domain** | [Dsr.Architecture.Domain](src/Dsr.Architecture.Domain) | Entities, value objects, domain events, aggregates, result types, validation, specifications, repository abstractions |
| **Domain** | [Dsr.Architecture.Domain.Specifications](src/Dsr.Architecture.Domain.Specifications) | Specification pattern for query composition (criteria, includes, ordering, paging) |
| **Application** | [Dsr.Architecture.Application](src/Dsr.Architecture.Application) | Use cases, validation/logging/exception behaviors, orchestration |
| **Infrastructure** | [Dsr.Architecture.Infrastructure.Persistence](src/Dsr.Architecture.Infrastructure.Persistence) | Persistence implementations and Unit of Work base |
| **Infrastructure** | [Dsr.Architecture.Infrastructure.Persistence.EntityFramework](src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework) | EF Core–based persistence support |
| **Infrastructure** | [Dsr.Architecture.Infrastructure.Persistence.SqlServer](src/Dsr.Architecture.Infrastructure.Persistence.SqlServer) | SQL Server persistence |
| **Infrastructure** | [Dsr.Architecture.Infrastructure.Persistence.SqlLite](src/Dsr.Architecture.Infrastructure.Persistence.SqlLite) | SQLite persistence |
| **Infrastructure** | [Dsr.Architecture.Infrastructure.Persistence.Mongo](src/Dsr.Architecture.Infrastructure.Persistence.Mongo) | MongoDB persistence |
| **Infrastructure** | [Dsr.Architecture.Infrastructure.Provider](src/Dsr.Architecture.Infrastructure.Provider) | REST client for external APIs |
| **Domain** | [Dsr.Architecture.EventSourcing](src/Dsr.Architecture.EventSourcing) | Event store and event-sourced repository abstractions |
| **Domain** | [Dsr.Architecture.Outbox](src/Dsr.Architecture.Outbox) | Outbox pattern for reliable event publishing |
| **Utilities** | [Dsr.Architecture.Utilities](src/Dsr.Architecture.Utilities) | HTTP, JSON, and general-purpose helpers |
| **Utilities** | [Dsr.Architecture.TryCatch](src/Dsr.Architecture.TryCatch) | Fluent try/catch/finally API |

## Getting started

1. **Clone and build**

   ```bash
   git clone https://github.com/RockerInt/DSR.Architecture.git
   cd DSR.Architecture
   dotnet build src/Dsr.Architecture.sln
   ```

2. **Reference packages** (when published to NuGet)

   ```bash
   dotnet add package Dsr.Architecture.Domain
   dotnet add package Dsr.Architecture.Application
   # Add persistence and other packages as needed
   ```

Each project under `src/` includes its own README with features, usage, and dependencies.

## License

This project is licensed under the MIT License. See the [LICENSE](LICENSE) file for details.

## Authors

- Jonathan Jimenez

## Contributing

Contributions are welcome. Please open issues or submit pull requests via [GitHub](https://github.com/RockerInt/DSR.Architecture).
