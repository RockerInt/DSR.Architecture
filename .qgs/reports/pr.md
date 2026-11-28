## QGS PR Report

**Score:** 27,25 / 100 — **Risk:** `BLOCK`
**Base:** `HEAD~1`  •  **Head:** `4f0ed2bac135ec26b7aa56d7a8f8ebcf9ea0e09b`  •  **Mode:** `NonStrict`

### Tier histogram (changed files)

| HIGH | MEDIUM | LOW | NONE | UNKNOWN | UNKNOWN_NEW | %UNKNOWN |
|-----:|-------:|----:|-----:|--------:|------------:|---------:|
| 1 | 12 | 19 | 38 | 0 | 22 | 23,9% |

### Per-file

| File | Tier | Weight | Penalty | LinesΔ | ImpactW |
|------|------|------:|-------:|------:|-------:|
| `src/Dsr.Architecture.Analyzers/DiagnosticDescriptors.cs` | NONE | 0,00 | 0,00 | 67 | 0,38 |
| `src/Dsr.Architecture.Application/Abstractions/IErrorPolicy.cs` | NONE | 0,00 | 0,00 | 20 | 0,65 |
| `src/Dsr.Architecture.Application/Abstractions/IIdempotencyReservation.cs` | MEDIUM | 0,60 | 0,00 | 12 | 0,58 |
| `src/Dsr.Architecture.Application/Abstractions/IIdempotencyStore.cs` | MEDIUM | 0,60 | 0,00 | 2 | 0,65 |
| `src/Dsr.Architecture.Application/Abstractions/IUseCaseAuthorizer.cs` | NONE | 0,00 | 0,00 | 12 | 0,65 |
| `src/Dsr.Architecture.Application/Abstractions/IUseCaseMetrics.cs` | NONE | 0,00 | 0,00 | 7 | 0,65 |
| `src/Dsr.Architecture.Application/Behaviors/AuthorizationBehavior.cs` | NONE | 0,00 | 0,00 | 48 | 0,65 |
| `src/Dsr.Architecture.Application/Behaviors/DomainEventDispatchBehavior.cs` | LOW | 0,30 | 0,00 | 31 | 0,58 |
| `src/Dsr.Architecture.Application/Behaviors/ExceptionHandlingBehavior.cs` | LOW | 0,30 | 0,00 | 63 | 0,65 |
| `src/Dsr.Architecture.Application/Behaviors/IdempotencyBehavior.cs` | MEDIUM | 0,60 | 0,00 | 54 | 0,65 |
| `src/Dsr.Architecture.Application/Behaviors/LoggingBehavior.cs` | LOW | 0,30 | 0,00 | 75 | 0,65 |
| `src/Dsr.Architecture.Application/Behaviors/MetricsBehavior.cs` | LOW | 0,30 | 0,00 | 34 | 0,65 |
| `src/Dsr.Architecture.Application/Behaviors/PipelineInstanceCache.cs` | LOW | 0,30 | 0,00 | 30 | 0,58 |
| `src/Dsr.Architecture.Application/Behaviors/TransactionBehavior.cs` | MEDIUM | 0,60 | 0,00 | 100 | 0,65 |
| `src/Dsr.Architecture.Application/Behaviors/ValidationBehavior.cs` | LOW | 0,30 | 0,00 | 43 | 0,65 |
| `src/Dsr.Architecture.Application/DependencyInjection.cs` | MEDIUM | 0,60 | 0,00 | 100 | 0,62 |
| `src/Dsr.Architecture.Application/Messaging/IIntegrationEventHandler.cs` | NONE | 0,00 | 0,00 | 7 | 0,58 |
| `src/Dsr.Architecture.Application/Messaging/MessageEnvelope.cs` | NONE | 0,00 | 0,00 | 8 | 0,58 |
| `src/Dsr.Architecture.Application/Settings/ApplicationPipelineOptions.cs` | NONE | 0,00 | 0,00 | 20 | 0,62 |
| `src/Dsr.Architecture.Application/Telemetry/ApplicationTelemetry.cs` | MEDIUM | 0,60 | 0,00 | 1 | 0,58 |
| `src/Dsr.Architecture.Application/UseCases/ICommand.cs` | NONE | 0,00 | 0,00 | 5 | 0,65 |
| `src/Dsr.Architecture.Application/UseCases/IQuery.cs` | NONE | 0,00 | 0,00 | 4 | 0,65 |
| `src/Dsr.Architecture.Application/UseCases/IUseCase.cs` | NONE | 0,00 | 0,00 | 4 | 0,65 |
| `src/Dsr.Architecture.Domain/Aggregates/AggregateRoot.cs` | NONE | 0,00 | 0,00 | 79 | 0,72 |
| `src/Dsr.Architecture.Domain/Exceptions/DomainException.cs` | LOW | 0,30 | 0,00 | 19 | 0,72 |
| `src/Dsr.Architecture.EventSourcing/Abstractions/Repositories/IEventSourcedRepository.cs` | NONE | 0,00 | 0,00 | 4 | 0,42 |
| `src/Dsr.Architecture.EventSourcing/IEventStore.cs` | NONE | 0,00 | 0,00 | 4 | 0,42 |
| `src/Dsr.Architecture.Infrastructure.Caching/Integration/CachedReadRepositoryDecorator.cs` | HIGH | 1,00 | 0,00 | 34 | 0,52 |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Bus/IEventBus.cs` | LOW | 0,30 | 0,00 | 14 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Bus/IEventPublisher.cs` | NONE | 0,00 | 0,00 | 23 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Configuration/EdaOptions.cs` | NONE | 0,00 | 0,00 | 5 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Configuration/IEdaBuilder.cs` | NONE | 0,00 | 0,00 | 7 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Consumers/IConsumerDispositionResolver.cs` | NONE | 0,00 | 0,00 | 14 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Consumers/IEventConsumer.cs` | NONE | 0,00 | 0,00 | 14 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Inbox/IInboxStore.cs` | NONE | 0,00 | 0,00 | 19 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Outbox/IOutboxStore.cs` | NONE | 0,00 | 0,00 | 46 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Pipeline/ConsumerDelegate.cs` | NONE | 0,00 | 0,00 | 15 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Pipeline/IConsumerMiddleware.cs` | NONE | 0,00 | 0,00 | 18 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Reliability/IPoisonClassifier.cs` | NONE | 0,00 | 0,00 | 15 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA.InMemory/InMemoryConsumerHost.cs` | LOW | 0,30 | 0,00 | 10 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA.InMemory/InMemoryPublisher.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 43 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/EfOutboxStore.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 103 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/Bus/KafkaDeadLetterWriter.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 78 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/Bus/KafkaEventPublisher.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 141 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/Consumers/KafkaConsumerHost.cs` | LOW | 0,30 | 0,00 | 13 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA/Bus/EventBus.cs` | LOW | 0,30 | 0,00 | 72 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA/Configuration/EdaBuilder.cs` | LOW | 0,30 | 0,00 | 8 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA/Configuration/EdaOptionsValidator.cs` | NONE | 0,00 | 0,00 | 20 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA/Configuration/EdaServiceCollectionExtensions.cs` | NONE | 0,00 | 0,00 | 7 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA/Consumers/MediatorConsumerDispatcher.cs` | LOW | 0,30 | 0,00 | 57 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA/Dispatch/OutboxDispatcher.cs` | NONE | 0,00 | 0,00 | 29 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA/Pipeline/ConsumerPipelineFactory.cs` | NONE | 0,00 | 0,00 | 81 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA/Pipeline/Middleware/ConsumerObservabilityMiddleware.cs` | NONE | 0,00 | 0,00 | 7 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA/Pipeline/Middleware/InboxIdempotencyMiddleware.cs` | NONE | 0,00 | 0,00 | 28 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA/Pipeline/Middleware/RetryClassifierMiddleware.cs` | NONE | 0,00 | 0,00 | 55 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA/Reliability/DefaultConsumerDispositionResolver.cs` | NONE | 0,00 | 0,00 | 21 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.EDA/Reliability/DefaultPoisonClassifier.cs` | NONE | 0,00 | 0,00 | 43 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperReadRepository.cs` | LOW | 0,30 | 0,00 | 221 | 0,52 |
| `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperRepository.cs` | NONE | 0,00 | 0,00 | 48 | 0,52 |
| `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/DapperWriteRepository.cs` | NONE | 0,00 | 0,00 | 159 | 0,52 |
| `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/EFRepository.cs` | LOW | 0,30 | 0,00 | 149 | 0,58 |
| `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/Observability/TranslationGuard.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 12 | 0,52 |
| `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/ReadEFRepository.cs` | LOW | 0,30 | 0,00 | 319 | 0,62 |
| `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/WriteEFRepository.cs` | NONE | 0,00 | 0,00 | 324 | 0,55 |
| `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Outbox/IOutboxRepository.cs` | MEDIUM | 0,60 | 0,00 | 38 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Outbox/MongoOutboxRepository.cs` | MEDIUM | 0,60 | 0,00 | 187 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Outbox/OutboxDispatcher.cs` | LOW | 0,30 | 0,00 | 84 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Repositories/MongoReadRepository.cs` | MEDIUM | 0,60 | 0,00 | 313 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Repositories/MongoWriteRepository.cs` | MEDIUM | 0,60 | 0,00 | 299 | 0,48 |
| `src/Dsr.Architecture.Infrastructure.Provider/Client.cs` | LOW | 0,30 | 0,00 | 24 | 0,55 |
| `src/Dsr.Architecture.Infrastructure.Provider/Interfaces/IClient.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 12 | 0,52 |
| `src/Dsr.Architecture.Persistence.Abstractions/IEventSourcedRepository.cs` | NONE | 0,00 | 0,00 | 17 | 0,45 |
| `src/Dsr.Architecture.Persistence.Abstractions/IReadRepository.cs` | MEDIUM | 0,60 | 0,00 | 59 | 0,55 |
| `src/Dsr.Architecture.Persistence.Abstractions/IWriteRepository.cs` | LOW | 0,30 | 0,00 | 46 | 0,48 |
| `src/Dsr.Architecture.Result/IResult.cs` | MEDIUM | 0,60 | 0,00 | 38 | 0,38 |
| `src/Dsr.Architecture.Result/Validation/ValidationCollector.cs` | NONE | 0,00 | 0,00 | 140 | 0,38 |
| `tests/Dsr.Architecture.Application.Tests/Runtime/IdempotencyDoubleDisposeTests.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 10 | 0,58 |
| `tests/Dsr.Architecture.Application.Tests/Runtime/TransactionRollbackTests.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 20 | 0,58 |
| `tests/Dsr.Architecture.Application.Tests/Samples/CreateOrder.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 2 | 0,58 |
| `tests/Dsr.Architecture.Application.Tests/Samples/CreateOrderHandler.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 6 | 0,58 |
| `tests/Dsr.Architecture.Application.Tests/Samples/GetOrderById.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 2 | 0,58 |
| `tests/Dsr.Architecture.Application.Tests/Samples/GetOrderByIdHandler.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 6 | 0,58 |
| `tests/Dsr.Architecture.Application.Tests/Samples/OrderPlacedHandler.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 4 | 0,58 |
| `tests/Dsr.Architecture.Eda.Tests/Idempotency/IdempotencyBehaviorTests.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 24 | 0,42 |
| `tests/Dsr.Architecture.Eda.Tests/Infrastructure/InMemoryEventStore.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 17 | 0,48 |
| `tests/Dsr.Architecture.Infrastructure.Caching.Tests/Integration/CachedReadRepositoryTests.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 36 | 0,52 |
| `tests/Dsr.Architecture.Infrastructure.Caching.Tests/Observability/CachedRepositoryTelemetryTests.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 34 | 0,48 |
| `tests/Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests/Concurrency/OptimisticConcurrencyTests.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 49 | 0,48 |
| `tests/Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests/EdgeCases/EdgeCaseTests.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 4 | 0,48 |
| `tests/Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests/Integration/DataConsistencyTests.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 12 | 0,48 |
| `tests/Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests/Outbox/OutboxLifecycleTests.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 4 | 0,48 |
| `tests/Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests/Queries/ScalarQueryTests.cs` | UNKNOWN_NEW | 0,50 | 0,00 | 4 | 0,48 |

### Regressions

- new NONE: 0
- tier downgrades: 0
- new genuine failures: 0
- environmental failures (suppressed): 42

### Recommendations (deterministic)

| File | Confidence | Action | Reason |
|------|------------|--------|--------|
| `src/Dsr.Architecture.Analyzers/DiagnosticDescriptors.cs` | MEDIUM | Add direct tests for DiagnosticDescriptors | File in NONE tier |
| `src/Dsr.Architecture.Application/Abstractions/IErrorPolicy.cs` | HIGH | Add direct test for IErrorPolicy in tests/Dsr.Architecture.Application.Tests/ | File in NONE tier in Application layer |
| `src/Dsr.Architecture.Application/Abstractions/IUseCaseAuthorizer.cs` | HIGH | Add direct test for IUseCaseAuthorizer in tests/Dsr.Architecture.Application.Tests/ | File in NONE tier in Application layer |
| `src/Dsr.Architecture.Application/Abstractions/IUseCaseMetrics.cs` | HIGH | Add direct test for IUseCaseMetrics in tests/Dsr.Architecture.Application.Tests/ | File in NONE tier in Application layer |
| `src/Dsr.Architecture.Application/Behaviors/AuthorizationBehavior.cs` | HIGH | Add direct test for AuthorizationBehavior in tests/Dsr.Architecture.Application.Tests/ | File in NONE tier in Application layer |
| `src/Dsr.Architecture.Application/Behaviors/DomainEventDispatchBehavior.cs` | MEDIUM | Improve mapping: rename test class to DomainEventDispatchBehaviorTests, align namespace, or remove helper indirection | File in LOW tier — IEG could not bind tests with high confidence |
| `src/Dsr.Architecture.Application/Behaviors/ExceptionHandlingBehavior.cs` | MEDIUM | Improve mapping: rename test class to ExceptionHandlingBehaviorTests, align namespace, or remove helper indirection | File in LOW tier — IEG could not bind tests with high confidence |
| `src/Dsr.Architecture.Application/Behaviors/LoggingBehavior.cs` | MEDIUM | Improve mapping: rename test class to LoggingBehaviorTests, align namespace, or remove helper indirection | File in LOW tier — IEG could not bind tests with high confidence |
| `src/Dsr.Architecture.Application/Behaviors/MetricsBehavior.cs` | MEDIUM | Improve mapping: rename test class to MetricsBehaviorTests, align namespace, or remove helper indirection | File in LOW tier — IEG could not bind tests with high confidence |
| `src/Dsr.Architecture.Application/Behaviors/PipelineInstanceCache.cs` | MEDIUM | Improve mapping: rename test class to PipelineInstanceCacheTests, align namespace, or remove helper indirection | File in LOW tier — IEG could not bind tests with high confidence |
| `src/Dsr.Architecture.Application/Behaviors/ValidationBehavior.cs` | MEDIUM | Improve mapping: rename test class to ValidationBehaviorTests, align namespace, or remove helper indirection | File in LOW tier — IEG could not bind tests with high confidence |
| `src/Dsr.Architecture.Application/Messaging/IIntegrationEventHandler.cs` | HIGH | Add direct test for IIntegrationEventHandler in tests/Dsr.Architecture.Application.Tests/ | File in NONE tier in Application layer |
| `src/Dsr.Architecture.Application/Messaging/MessageEnvelope.cs` | HIGH | Add direct test for MessageEnvelope in tests/Dsr.Architecture.Application.Tests/ | File in NONE tier in Application layer |
| `src/Dsr.Architecture.Application/Settings/ApplicationPipelineOptions.cs` | HIGH | Add direct test for ApplicationPipelineOptions in tests/Dsr.Architecture.Application.Tests/ | File in NONE tier in Application layer |
| `src/Dsr.Architecture.Application/UseCases/ICommand.cs` | HIGH | Add direct test for ICommand in tests/Dsr.Architecture.Application.Tests/ | File in NONE tier in Application layer |
| `src/Dsr.Architecture.Application/UseCases/IQuery.cs` | HIGH | Add direct test for IQuery in tests/Dsr.Architecture.Application.Tests/ | File in NONE tier in Application layer |
| `src/Dsr.Architecture.Application/UseCases/IUseCase.cs` | HIGH | Add direct test for IUseCase in tests/Dsr.Architecture.Application.Tests/ | File in NONE tier in Application layer |
| `src/Dsr.Architecture.Domain/Aggregates/AggregateRoot.cs` | HIGH | Add unit tests for AggregateRoot in tests/Dsr.Architecture.Domain.Tests/AggregateRootTests.cs | File in NONE tier in Domain layer (highest criticality) |
| `src/Dsr.Architecture.Domain/Exceptions/DomainException.cs` | MEDIUM | Improve mapping: rename test class to DomainExceptionTests, align namespace, or remove helper indirection | File in LOW tier — IEG could not bind tests with high confidence |
| `src/Dsr.Architecture.EventSourcing/Abstractions/Repositories/IEventSourcedRepository.cs` | MEDIUM | Add direct tests for IEventSourcedRepository | File in NONE tier |
| `src/Dsr.Architecture.EventSourcing/IEventStore.cs` | MEDIUM | Add direct tests for IEventStore | File in NONE tier |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Bus/IEventBus.cs` | MEDIUM | Improve mapping: rename test class to IEventBusTests, align namespace, or remove helper indirection | File in LOW tier — IEG could not bind tests with high confidence |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Bus/IEventPublisher.cs` | MEDIUM | Add integration test for IEventPublisher via Testcontainers (per CLAUDE.md K.2.10) | Infrastructure file at NONE tier |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Configuration/EdaOptions.cs` | MEDIUM | Add integration test for EdaOptions via Testcontainers (per CLAUDE.md K.2.10) | Infrastructure file at NONE tier |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Configuration/IEdaBuilder.cs` | MEDIUM | Add integration test for IEdaBuilder via Testcontainers (per CLAUDE.md K.2.10) | Infrastructure file at NONE tier |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Consumers/IConsumerDispositionResolver.cs` | MEDIUM | Add integration test for IConsumerDispositionResolver via Testcontainers (per CLAUDE.md K.2.10) | Infrastructure file at NONE tier |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Consumers/IEventConsumer.cs` | MEDIUM | Add integration test for IEventConsumer via Testcontainers (per CLAUDE.md K.2.10) | Infrastructure file at NONE tier |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Inbox/IInboxStore.cs` | MEDIUM | Add integration test for IInboxStore via Testcontainers (per CLAUDE.md K.2.10) | Infrastructure file at NONE tier |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Outbox/IOutboxStore.cs` | MEDIUM | Add integration test for IOutboxStore via Testcontainers (per CLAUDE.md K.2.10) | Infrastructure file at NONE tier |
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Pipeline/ConsumerDelegate.cs` | MEDIUM | Add integration test for ConsumerDelegate via Testcontainers (per CLAUDE.md K.2.10) | Infrastructure file at NONE tier |

_Generated by Dsr.Qgs v1.1._
