# Gate 5 run

- verdict: NEEDS_REMEDIATION
- reason: test tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj failed (exit 1)
- test filter: `KnownDefect!~REL-` (KnownDefect repro tests excluded, CLAUDE.md §R.5)
- microPlan: ddd2703cba865812d459b637ed4e81715df012d9a325f4458eafe5318e5547b5
- out-of-solution test projects run: `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj`, `tests/Dsr.Qgs.Tests/Dsr.Qgs.Tests.csproj`

| step | command | exit |
|---|---|---|
| discover tests | `dotnet sln src/Dsr.Architecture.sln list + git ls-files -- *.csproj` | 0 |
| restore | `dotnet restore src/Dsr.Architecture.sln` | 0 |
| build | `dotnet build src/Dsr.Architecture.sln -c Release --no-restore -p:TreatWarningsAsErrors=true` | 0 |
| test | `dotnet test src/Dsr.Architecture.sln -c Release --no-build --filter KnownDefect!~REL-` | 0 |
| test tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj | `dotnet test tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj -c Release --filter KnownDefect!~REL-` | 1 |

## test tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj output (last 200 lines)

```
  Determinando los proyectos que se van a restaurar...
/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj : warning NU1603: Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests depende de Microsoft.NET.Test.Sdk (>= 17.15.0), pero no se encontró Microsoft.NET.Test.Sdk 17.15.0. Microsoft.NET.Test.Sdk 18.0.0 se resolvió en su lugar.
  Todos los proyectos están actualizados para la restauración.
/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj : warning NU1603: Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests depende de Microsoft.NET.Test.Sdk (>= 17.15.0), pero no se encontró Microsoft.NET.Test.Sdk 17.15.0. Microsoft.NET.Test.Sdk 18.0.0 se resolvió en su lugar.
  Dsr.Architecture.Result -> /Users/jjimenez/Code/DSR.Architecture/src/Dsr.Architecture.Result/bin/Release/net10.0/Dsr.Architecture.Result.dll
  Dsr.Architecture.Domain -> /Users/jjimenez/Code/DSR.Architecture/src/Dsr.Architecture.Domain/bin/Release/net10.0/Dsr.Architecture.Domain.dll
  Dsr.Architecture.Domain.Specifications -> /Users/jjimenez/Code/DSR.Architecture/src/Dsr.Architecture.Domain.Specifications/bin/Release/net10.0/Dsr.Architecture.Domain.Specifications.dll
  Dsr.Architecture.Persistence.Abstractions -> /Users/jjimenez/Code/DSR.Architecture/src/Dsr.Architecture.Persistence.Abstractions/bin/Release/net10.0/Dsr.Architecture.Persistence.Abstractions.dll
  Dsr.Architecture.Infrastructure.Persistence.EntityFramework -> /Users/jjimenez/Code/DSR.Architecture/src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/bin/Release/net10.0/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.dll
/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Infrastructure/TestEntities.cs(133,71): warning CS0618: 'IAnalyticsSpecification<int, TestAggregate>' está obsoleto: 'Use IAggregationSpecification<TId, TAggregate, TResult> or IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult> instead. Will be removed in V15.' [/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj]
/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Infrastructure/TestEntities.cs(149,12): warning CS0618: 'IAnalyticsSpecification<int, TestAggregate>' está obsoleto: 'Use IAggregationSpecification<TId, TAggregate, TResult> or IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult> instead. Will be removed in V15.' [/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj]
/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Infrastructure/TestEntities.cs(155,12): warning CS0618: 'IAnalyticsSpecification<int, TestAggregate>' está obsoleto: 'Use IAggregationSpecification<TId, TAggregate, TResult> or IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult> instead. Will be removed in V15.' [/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj]
/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Infrastructure/TestEntities.cs(161,12): warning CS0618: 'IAnalyticsSpecification<int, TestAggregate>' está obsoleto: 'Use IAggregationSpecification<TId, TAggregate, TResult> or IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult> instead. Will be removed in V15.' [/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj]
/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Infrastructure/TestEntities.cs(166,12): warning CS0618: 'IAnalyticsSpecification<int, TestAggregate>' está obsoleto: 'Use IAggregationSpecification<TId, TAggregate, TResult> or IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult> instead. Will be removed in V15.' [/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj]
/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FitnessFunctions/TestingGovernanceFitnessTests.cs(206,13): warning CS0162: Se detectó código inaccesible [/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj]
  Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests -> /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/bin/Release/net10.0/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.dll
Serie de pruebas para /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/bin/Release/net10.0/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.dll (.NETCoreApp,Version=v10.0)
Versión 18.0.1 (arm64) de VSTest

Iniciando la ejecución de pruebas, espere...
1 archivos de prueba en total coincidieron con el patrón especificado.
[xUnit.net 00:00:00.38]     FF-T01: No public types in test infrastructure (K.2.3 / testing/harness) [FAIL]
[xUnit.net 00:00:00.44]     FF-T07: No static mutable fields in test classes (K.2.6 / testing/concurrency) [FAIL]
  Con error FF-T01: No public types in test infrastructure (K.2.3 / testing/harness) [36 ms]
  Mensaje de error:
   [FF-T01] No public types in test infrastructure: 40 violation(s).

Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:28  →  public sealed class Item : IAggregateRoot<Guid>
Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:45  →  public sealed class Customer : AggregateRoot<Guid>
Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:52  →  public sealed class ItemsByCustomer : CacheableSpecification<Guid, Item>
Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:57  →  public sealed class AllItems : CacheableSpecification<Guid, Item> { }
Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:59  →  public sealed class AllCustomers : CacheableSpecification<Guid, Customer> { }
Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:67  →  public sealed class CountingSource<T> : IReadRepository<Guid, T> where T : class, IAggregateRoot<Guid>
Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:94  →  public static class CachingHarness
Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs:18  →  public sealed record OrderPlaced(Guid MessageId, DateTime OccurredAtUtc, int N) : IIntegrationEvent
Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs:24  →  public sealed class OutboxDb(DbContextOptions<OutboxDb> o) : DbContext(o)
Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs:34  →  public sealed class HarnessEventContextAccessor : IEventContextAccessor
Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs:39  →  public static class Probe
Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs:47  →  public sealed class RecordingConsumer : IEventConsumer<OrderPlaced>
Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs:59  →  public enum Db { PostgreSql }
Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs:61  →  public static class KafkaHarness
Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs:124  →  public sealed class XunitLoggerProvider(ITestOutputHelper output) : ILoggerProvider
Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/OutcomeText.cs:5  →  public static class OutcomeText
Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/MongoOrder.cs:7  →  public sealed class MongoOrder : MongoEntity
Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/MongoOrder.cs:19  →  public sealed class GuidMongoOrder : MongoEntity<Guid>
Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Order.cs:7  →  public sealed class Order : AggregateRoot<Guid>
Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Order.cs:25  →  public sealed class Counter : AggregateRoot<int>
Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Order.cs:34  →  public sealed class SqliteOrder : AggregateRoot<string>
Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/CommandCounter.cs:7  →  public sealed class CommandCounter : DbCommandInterceptor
Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/EfHarness.cs:16  →  public static class EfHarness
Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Contexts.cs:9  →  public sealed class HarnessEfContext(DbContextOptions<HarnessEfContext> options) : DbContext(options)
Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Contexts.cs:27  →  public sealed class HarnessSqlServerDapperContext(string connectionString) : SqlServerDapperDbContext(connectionString);
Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Contexts.cs:29  →  public sealed class HarnessPostgresDapperContext(string connectionString) : PostgreSqlDapperDbContext(connectionString);
Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Contexts.cs:31  →  public sealed class HarnessSqliteDapperContext(string cs) : SqliteDapperDbContext(cs);
Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Contexts.cs:33  →  public sealed class HarnessMongoContext : MongoDbContext
Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/DapperHarness.cs:11  →  public enum Dialect { SqlServer, PostgreSql }
Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/DapperHarness.cs:17  →  public static class DapperHarness
Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/XunitLoggerProvider.cs:6  →  public sealed class XunitLoggerProvider(ITestOutputHelper output) : ILoggerProvider
Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:19  →  public sealed record OrderPlaced(Guid MessageId, DateTime OccurredAtUtc, int N) : IIntegrationEvent
Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:25  →  public sealed class OutboxDb(DbContextOptions<OutboxDb> o) : DbContext(o)
Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:34  →  public sealed class HarnessEventContextAccessor : IEventContextAccessor
Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:39  →  public static class Probe
Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:47  →  public sealed class RecordingConsumer : IEventConsumer<OrderPlaced>
Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:63  →  public sealed class RecordingInboxStore : IInboxStore
Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:76  →  public sealed class RecordingPublisher : IEventPublisher
Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:95  →  public enum Db { PostgreSql, SqlServer }
Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:97  →  public static class EdaHarness

Rule: CLAUDE.md §K.2 Constraint 3 — testing/harness
Remedy:
  Change 'public' to 'internal' for each listed declaration.
  xUnit resolves fixtures, factories, and helpers within the same assembly;
  they do not need to be public. Public visibility creates accidental contracts
  and enables cross-project imports that violate K structural rule §K.7.
  Exception: types implementing IAsyncLifetime (xUnit fixtures) may be public
  when consumed via IClassFixture<T> on public test classes (CS0051 / xUnit1000).
  Seguimiento de la pila:
     at Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.FitnessFunctions.TestingGovernancePhase4Tests.Enforce(String ffId, String ruleName, IReadOnlyList`1 violations, String rule, String remedy) in /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FitnessFunctions/TestingGovernancePhase4Tests.cs:line 320
   at Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.FitnessFunctions.TestingGovernancePhase4Tests.TestInfrastructure_MustNotContainPublicTypes() in /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FitnessFunctions/TestingGovernancePhase4Tests.cs:line 99
   at System.Reflection.MethodBaseInvoker.InterpretedInvoke_Method(Object obj, IntPtr* args)
   at System.Reflection.MethodBaseInvoker.InvokeWithNoArgs(Object obj, BindingFlags invokeAttr)
  Mensajes de salida estándar:

 [FF-T01] No public types in test infrastructure
 ────────────────────────────────────────────────────────────────────────
   FAIL — 40 violation(s):

     Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:28  →  public sealed class Item : IAggregateRoot<Guid>
     Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:45  →  public sealed class Customer : AggregateRoot<Guid>
     Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:52  →  public sealed class ItemsByCustomer : CacheableSpecification<Guid, Item>
     Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:57  →  public sealed class AllItems : CacheableSpecification<Guid, Item> { }
     Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:59  →  public sealed class AllCustomers : CacheableSpecification<Guid, Customer> { }
     Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:67  →  public sealed class CountingSource<T> : IReadRepository<Guid, T> where T : class, IAggregateRoot<Guid>
     Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:94  →  public static class CachingHarness
     Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs:18  →  public sealed record OrderPlaced(Guid MessageId, DateTime OccurredAtUtc, int N) : IIntegrationEvent
     Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs:24  →  public sealed class OutboxDb(DbContextOptions<OutboxDb> o) : DbContext(o)
     Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs:34  →  public sealed class HarnessEventContextAccessor : IEventContextAccessor
     Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs:39  →  public static class Probe
     Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs:47  →  public sealed class RecordingConsumer : IEventConsumer<OrderPlaced>
     Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs:59  →  public enum Db { PostgreSql }
     Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs:61  →  public static class KafkaHarness
     Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs:124  →  public sealed class XunitLoggerProvider(ITestOutputHelper output) : ILoggerProvider
     Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/OutcomeText.cs:5  →  public static class OutcomeText
     Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/MongoOrder.cs:7  →  public sealed class MongoOrder : MongoEntity
     Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/MongoOrder.cs:19  →  public sealed class GuidMongoOrder : MongoEntity<Guid>
     Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Order.cs:7  →  public sealed class Order : AggregateRoot<Guid>
     Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Order.cs:25  →  public sealed class Counter : AggregateRoot<int>
     Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Order.cs:34  →  public sealed class SqliteOrder : AggregateRoot<string>
     Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/CommandCounter.cs:7  →  public sealed class CommandCounter : DbCommandInterceptor
     Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/EfHarness.cs:16  →  public static class EfHarness
     Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Contexts.cs:9  →  public sealed class HarnessEfContext(DbContextOptions<HarnessEfContext> options) : DbContext(options)
     Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Contexts.cs:27  →  public sealed class HarnessSqlServerDapperContext(string connectionString) : SqlServerDapperDbContext(connectionString);
     Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Contexts.cs:29  →  public sealed class HarnessPostgresDapperContext(string connectionString) : PostgreSqlDapperDbContext(connectionString);
     Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Contexts.cs:31  →  public sealed class HarnessSqliteDapperContext(string cs) : SqliteDapperDbContext(cs);
     Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/Contexts.cs:33  →  public sealed class HarnessMongoContext : MongoDbContext
     Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/DapperHarness.cs:11  →  public enum Dialect { SqlServer, PostgreSql }
     Dsr.Architecture.Persistence.Conformance.Tests/Infrastructure/DapperHarness.cs:17  →  public static class DapperHarness
     Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/XunitLoggerProvider.cs:6  →  public sealed class XunitLoggerProvider(ITestOutputHelper output) : ILoggerProvider
     Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:19  →  public sealed record OrderPlaced(Guid MessageId, DateTime OccurredAtUtc, int N) : IIntegrationEvent
     Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:25  →  public sealed class OutboxDb(DbContextOptions<OutboxDb> o) : DbContext(o)
     Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:34  →  public sealed class HarnessEventContextAccessor : IEventContextAccessor
     Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:39  →  public static class Probe
     Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:47  →  public sealed class RecordingConsumer : IEventConsumer<OrderPlaced>
     Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:63  →  public sealed class RecordingInboxStore : IInboxStore
     Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:76  →  public sealed class RecordingPublisher : IEventPublisher
     Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:95  →  public enum Db { PostgreSql, SqlServer }
     Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:97  →  public static class EdaHarness

   Rule:    CLAUDE.md §K.2 Constraint 3 — testing/harness
   Remedy:  Change 'public' to 'internal' for each listed declaration.
            xUnit resolves fixtures, factories, and helpers within the same assembly;
            they do not need to be public. Public visibility creates accidental contracts
            and enables cross-project imports that violate K structural rule §K.7.
            Exception: types implementing IAsyncLifetime (xUnit fixtures) may be public
            when consumed via IClassFixture<T> on public test classes (CS0051 / xUnit1000).
 ────────────────────────────────────────────────────────────────────────


  Con error FF-T07: No static mutable fields in test classes (K.2.6 / testing/concurrency) [59 ms]
  Mensaje de error:
   [FF-T07] No static mutable fields in test classes: 3 violation(s).

Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:70  →  public static int ListCalls, CountCalls, AnyCalls, GetByIdCalls;
Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:71  →  public static TimeSpan Delay = TimeSpan.Zero;
Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:79  →  public static volatile bool AlwaysFail;

Rule: CLAUDE.md §K.2.6 — testing/concurrency
Remedy:
  Add 'readonly' to each field, convert to 'const' if the value is a
  compile-time constant, or convert to an instance field.
  Static mutable state is shared across parallel test runs and causes
  non-deterministic failures. See CLAUDE.md §K.1.2 (Isolation of Shared State).
  Seguimiento de la pila:
     at Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.FitnessFunctions.TestingGovernancePhase4Tests.Enforce(String ffId, String ruleName, IReadOnlyList`1 violations, String rule, String remedy) in /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FitnessFunctions/TestingGovernancePhase4Tests.cs:line 320
   at Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.FitnessFunctions.TestingGovernancePhase4Tests.TestClasses_MustNotHaveStaticMutableFields() in /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FitnessFunctions/TestingGovernancePhase4Tests.cs:line 190
   at System.Reflection.MethodBaseInvoker.InterpretedInvoke_Method(Object obj, IntPtr* args)
   at System.Reflection.MethodBaseInvoker.InvokeWithNoArgs(Object obj, BindingFlags invokeAttr)
  Mensajes de salida estándar:

 [FF-T07] No static mutable fields in test classes
 ────────────────────────────────────────────────────────────────────────
   FAIL — 3 violation(s):

     Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:70  →  public static int ListCalls, CountCalls, AnyCalls, GetByIdCalls;
     Dsr.Architecture.Infrastructure.Caching.Tests/Infrastructure/CachingConformanceHarness.cs:71  →  public static TimeSpan Delay = TimeSpan.Zero;
     Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs:79  →  public static volatile bool AlwaysFail;

   Rule:    CLAUDE.md §K.2.6 — testing/concurrency
   Remedy:  Add 'readonly' to each field, convert to 'const' if the value is a
            compile-time constant, or convert to an instance field.
            Static mutable state is shared across parallel test runs and causes
            non-deterministic failures. See CLAUDE.md §K.1.2 (Isolation of Shared State).
 ────────────────────────────────────────────────────────────────────────



Con error! - Con error:     2, Superado:   106, Omitido:     0, Total:   108, Duración: 17 s - Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.dll (net10.0)
```
