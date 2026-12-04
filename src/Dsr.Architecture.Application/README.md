# DSR.Architecture.Application

![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.Application?style=flat-square)

This project contains the Application layer for the DSR.Architecture solution, designed with **Clean Architecture** principles. It is responsible for implementing use cases, application services, and orchestration of domain logic. By promoting **observability**, **centralized error handling**, and **structured validation** through dedicated behaviors, this layer significantly enhances **testability** and maintains the **Single Responsibility Principle (SRP)**. The Application layer acts as a bridge between the domain model and external interfaces, coordinating business processes in a modular and scalable enterprise architecture.

## Features

- **Use Cases**: Encapsulates business scenarios and workflows, now with enhanced separation of concerns.
- **CQRS markers**: `ICommand<TResponse>` and `IQuery<TResponse>` for explicit command/query separation (write vs read).
- **Transaction behavior**: Commits `IUnitOfWork` after successful command execution (applies only to `ICommand`).
- **Application Services**: Provides services for interacting with the domain layer.
- **Validation Behaviors**: Integrates FluentValidation for input and business rule validation, applied as a behavior to UseCases.
- **Logging Behaviors**: Provides structured logging for UseCase execution.
- **Exception Handling Behaviors**: Centralized exception handling for UseCases, ensuring consistent error responses.
- **Result Handling**: Uses the Domain `Result` / `Result<T>` for consistent and explicit handling of operation outcomes (success, errors, warnings).
- **Orchestration**: Coordinates domain logic and external interactions.
- **Abstractions**: `ICurrentUserService` and `ITimeProviderService` for user context and testable time (implemented by the host).

## Usage

Reference this package in your projects to access application services and use case orchestration for DSR.Architecture-based solutions.

When using **TransactionBehavior** (for `ICommand` use cases), register `IUnitOfWork` in your composition root (e.g. in the Infrastructure or API project). Implement `ICurrentUserService` and `ITimeProviderService` in the host if you need user context or testable time in handlers.

For more patterns and best practices (authorization, idempotency, correlation ID, domain events), see [Application Layer Patterns](../../docs/Application-Layer-Patterns.md) in the repository docs.

## Use cases, handlers and dispatch

A use case is a request type that derives from `IUseCase<TResponse>` (or `ICommand<TResponse>` / `IQuery<TResponse>`). Exactly one `IUseCaseHandler<TUseCase, TResponse>` handles it.

<!-- dsr:release-notes-snippet -->
```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Contoso.Billing;

public sealed record InvoiceDto(Guid Id, decimal Total);

public sealed record GetInvoice(Guid InvoiceId) : IQuery<Outcome<InvoiceDto>>;

public sealed class GetInvoiceHandler : IUseCaseHandler<GetInvoice, Outcome<InvoiceDto>>
{
    public Task<Outcome<InvoiceDto>> HandleAsync(GetInvoice useCase, CancellationToken cancellationToken) =>
        Task.FromResult(Outcome<InvoiceDto>.Success(new InvoiceDto(useCase.InvoiceId, 10m)));
}
```

Send a use case through `IUseCaseDispatcher.SendAsync`. The dispatcher finds handlers only through the assembly scan of `AddDsrApplication`; a handler you register by hand is not dispatched.

<!-- dsr:release-notes-snippet -->
```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Contoso.Billing;

public sealed class InvoiceService(IUseCaseDispatcher dispatcher)
{
    public Task<Outcome<InvoiceDto>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        dispatcher.SendAsync(new GetInvoice(id), cancellationToken);
}
```

Add a custom behavior by implementing `IUseCaseBehavior<TUseCase, TResponse>`. Pass the cancellation token to `next`.

<!-- dsr:release-notes-snippet -->
```csharp
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Contoso.Billing;

public sealed class TimingBehavior<TUseCase, TResponse> : IUseCaseBehavior<TUseCase, TResponse>
    where TUseCase : IUseCase<TResponse>
    where TResponse : IResult
{
    public async Task<TResponse> HandleAsync(
        TUseCase useCase, Func<CancellationToken, Task<TResponse>> next, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            return await next(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Console.WriteLine(Stopwatch.GetElapsedTime(started));
        }
    }
}
```

**Behavior order: before and after `AddDsrApplication`.**

`AddDsrApplication` registers eight default behaviors in a pinned order (Validation, Authorization, Logging, Metrics, ExceptionHandling, Idempotency, Transaction, DomainEventDispatch). Behaviors run outermost-first in registration order, so where you register yours decides where it runs:

- A behavior registered **before** `AddDsrApplication` runs **outermost**, before Validation.
- A behavior registered **after** `AddDsrApplication` runs **innermost**, after DomainEventDispatch and just before the handler.

<!-- dsr:release-notes-snippet -->
```csharp
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Dsr.Architecture.Application;
using Dsr.Architecture.Application.UseCases;

namespace Contoso.Billing;

public static class BillingRegistration
{
    public static IServiceCollection AddBilling(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddTransient(typeof(IUseCaseBehavior<,>), typeof(TimingBehavior<,>)); // outermost
        services.AddDsrApplication(configuration, typeof(BillingRegistration).Assembly);
        return services;
    }
}
```

**Startup checks.**
Exactly one handler per use case is required, counted across every scanned assembly of every `AddDsrApplication` call on the same container. A duplicate handler throws `InvalidOperationException` at the `AddDsrApplication` call that introduces it.
A use case without a handler throws `OptionsValidationException` at host start (before any hosted service starts), or `InvalidOperationException` with the same text at the first resolution of `IUseCaseDispatcher` when there is no host.
`ValidateOnBuild` alone does not run the missing-handler check. `AddDsrApplication` carries `RequiresUnreferencedCode` and `RequiresDynamicCode` because the scan uses reflection.

## Installation

Once published, install via NuGet:

```bash
dotnet add package DSR.Architecture.Application
```

## Dependencies

- [Dsr.Architecture.Domain](https://github.com/RockerInt/DSR.Architecture/tree/main/src/Dsr.Architecture.Domain) (project reference)
- [FluentValidation](https://fluentvalidation.net/)
- [Microsoft.Extensions.Logging.Abstractions](https://learn.microsoft.com/en-us/dotnet/api/microsoft.extensions.logging.abstractions)

## Contributing

Contributions are welcome! Please submit issues or pull requests via [GitHub](https://github.com/RockerInt/DSR.Architecture).

## License

This project is licensed under the MIT License. See the [LICENSE](https://github.com/RockerInt/DSR.Architecture/blob/main/LICENSE) for details.

## Authors

- Jonathan Jimenez

## Tags

application-layer, use-cases, services, validation, orchestration, architecture, enterprise, modular
