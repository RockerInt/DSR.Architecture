# Gate 5 run

- verdict: NEEDS_REMEDIATION
- reason: test failed (exit 1)
- test filter: `KnownDefect!~REL-` (KnownDefect repro tests excluded, CLAUDE.md §R.5)
- microPlan: 646357504d2d006aa05442bcf4492e7f3786120a85cf9c97a726873831912d4f
- out-of-solution test projects run: `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj`, `tests/Dsr.Qgs.Tests/Dsr.Qgs.Tests.csproj`

| step | command | exit |
|---|---|---|
| discover tests | `dotnet sln src/Dsr.Architecture.sln list + git ls-files -- *.csproj` | 0 |
| restore | `dotnet restore src/Dsr.Architecture.sln` | 0 |
| build | `dotnet build src/Dsr.Architecture.sln -c Release --no-restore -p:TreatWarningsAsErrors=true` | 0 |
| test | `dotnet test src/Dsr.Architecture.sln -c Release --no-build --filter KnownDefect!~REL-` | 1 |

## test output (last 200 lines)

```
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(WaitStrategy waitStrategy, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 638
   at DotNet.Testcontainers.Configurations.WaitStrategy.<>c__DisplayClass24_0.<<WaitUntilAsync>g__UntilAsync|0>d.MoveNext() in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 184
--- End of stack trace from previous location ---
   at DotNet.Testcontainers.Configurations.WaitStrategy.WaitUntilAsync(Func`1 wait, TimeSpan interval, TimeSpan timeout, Int32 retries, CancellationToken ct) in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 213
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(IEnumerable`1 waitStrategies, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 656
   at DotNet.Testcontainers.Containers.DockerContainer.UnsafeStartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 518
   at DotNet.Testcontainers.Containers.DockerContainer.StartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 301
  Con error Dsr.Architecture.Persistence.Conformance.Tests.Composition.MongoPersistenceCompositionTests.Mongo_OneOwnerRule_MongoThenEf_ThrowsNamingBothContexts [1 ms]
  Mensaje de error:
   Docker.DotNet.DockerApiException : Docker API responded with status code=Conflict, response={"message":"container a431781be297b853b89981afb10191581a79d62c2092ab57f562d303356c21df is not running"}

  Seguimiento de la pila:
     at Docker.DotNet.DockerClient.HandleIfErrorResponseAsync(HttpStatusCode statusCode, HttpResponseMessage response, IEnumerable`1 handlers) in /_/src/Docker.DotNet/DockerClient.cs:line 492
   at Docker.DotNet.DockerClient.MakeRequestAsync[T](IEnumerable`1 errorHandlers, HttpMethod method, String path, IQueryString queryString, IRequestContent body, IDictionary`2 headers, TimeSpan timeout, CancellationToken token) in /_/src/Docker.DotNet/DockerClient.cs:line 257
   at Docker.DotNet.ExecOperations.ExecCreateContainerAsync(String id, ContainerExecCreateParameters parameters, CancellationToken cancellationToken) in /_/src/Docker.DotNet/Endpoints/ExecOperations.cs:line 40
   at DotNet.Testcontainers.Clients.DockerContainerOperations.ExecAsync(String id, IList`1 command, CancellationToken ct) in /_/src/Testcontainers/Clients/DockerContainerOperations.cs:line 162
   at Testcontainers.MongoDb.MongoDbContainer.ExecScriptAsync(String scriptContent, CancellationToken ct) in /_/src/Testcontainers.MongoDb/MongoDbContainer.cs:line 46
   at Testcontainers.MongoDb.MongoDbBuilder.WaitInitiateReplicaSet.UntilAsync(MongoDbContainer container) in /_/src/Testcontainers.MongoDb/MongoDbBuilder.cs:line 205
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(WaitStrategy waitStrategy, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 638
   at DotNet.Testcontainers.Configurations.WaitStrategy.<>c__DisplayClass24_0.<<WaitUntilAsync>g__UntilAsync|0>d.MoveNext() in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 184
--- End of stack trace from previous location ---
   at DotNet.Testcontainers.Configurations.WaitStrategy.WaitUntilAsync(Func`1 wait, TimeSpan interval, TimeSpan timeout, Int32 retries, CancellationToken ct) in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 213
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(IEnumerable`1 waitStrategies, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 656
   at DotNet.Testcontainers.Containers.DockerContainer.UnsafeStartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 518
   at DotNet.Testcontainers.Containers.DockerContainer.StartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 301
  Con error Dsr.Architecture.Persistence.Conformance.Tests.Composition.MongoPersistenceCompositionTests.Mongo_MissingDatabase_FailsAtHostStartNamingTheOption [1 ms]
  Mensaje de error:
   Docker.DotNet.DockerApiException : Docker API responded with status code=Conflict, response={"message":"container a431781be297b853b89981afb10191581a79d62c2092ab57f562d303356c21df is not running"}

  Seguimiento de la pila:
     at Docker.DotNet.DockerClient.HandleIfErrorResponseAsync(HttpStatusCode statusCode, HttpResponseMessage response, IEnumerable`1 handlers) in /_/src/Docker.DotNet/DockerClient.cs:line 492
   at Docker.DotNet.DockerClient.MakeRequestAsync[T](IEnumerable`1 errorHandlers, HttpMethod method, String path, IQueryString queryString, IRequestContent body, IDictionary`2 headers, TimeSpan timeout, CancellationToken token) in /_/src/Docker.DotNet/DockerClient.cs:line 257
   at Docker.DotNet.ExecOperations.ExecCreateContainerAsync(String id, ContainerExecCreateParameters parameters, CancellationToken cancellationToken) in /_/src/Docker.DotNet/Endpoints/ExecOperations.cs:line 40
   at DotNet.Testcontainers.Clients.DockerContainerOperations.ExecAsync(String id, IList`1 command, CancellationToken ct) in /_/src/Testcontainers/Clients/DockerContainerOperations.cs:line 162
   at Testcontainers.MongoDb.MongoDbContainer.ExecScriptAsync(String scriptContent, CancellationToken ct) in /_/src/Testcontainers.MongoDb/MongoDbContainer.cs:line 46
   at Testcontainers.MongoDb.MongoDbBuilder.WaitInitiateReplicaSet.UntilAsync(MongoDbContainer container) in /_/src/Testcontainers.MongoDb/MongoDbBuilder.cs:line 205
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(WaitStrategy waitStrategy, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 638
   at DotNet.Testcontainers.Configurations.WaitStrategy.<>c__DisplayClass24_0.<<WaitUntilAsync>g__UntilAsync|0>d.MoveNext() in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 184
--- End of stack trace from previous location ---
   at DotNet.Testcontainers.Configurations.WaitStrategy.WaitUntilAsync(Func`1 wait, TimeSpan interval, TimeSpan timeout, Int32 retries, CancellationToken ct) in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 213
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(IEnumerable`1 waitStrategies, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 656
   at DotNet.Testcontainers.Containers.DockerContainer.UnsafeStartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 518
   at DotNet.Testcontainers.Containers.DockerContainer.StartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 301
  Con error Dsr.Architecture.Persistence.Conformance.Tests.Composition.MongoPersistenceCompositionTests.Mongo_Host_StartsStopsAndDisposes_AgainstTheReplicaSetContainer [1 ms]
  Mensaje de error:
   Docker.DotNet.DockerApiException : Docker API responded with status code=Conflict, response={"message":"container a431781be297b853b89981afb10191581a79d62c2092ab57f562d303356c21df is not running"}

  Seguimiento de la pila:
     at Docker.DotNet.DockerClient.HandleIfErrorResponseAsync(HttpStatusCode statusCode, HttpResponseMessage response, IEnumerable`1 handlers) in /_/src/Docker.DotNet/DockerClient.cs:line 492
   at Docker.DotNet.DockerClient.MakeRequestAsync[T](IEnumerable`1 errorHandlers, HttpMethod method, String path, IQueryString queryString, IRequestContent body, IDictionary`2 headers, TimeSpan timeout, CancellationToken token) in /_/src/Docker.DotNet/DockerClient.cs:line 257
   at Docker.DotNet.ExecOperations.ExecCreateContainerAsync(String id, ContainerExecCreateParameters parameters, CancellationToken cancellationToken) in /_/src/Docker.DotNet/Endpoints/ExecOperations.cs:line 40
   at DotNet.Testcontainers.Clients.DockerContainerOperations.ExecAsync(String id, IList`1 command, CancellationToken ct) in /_/src/Testcontainers/Clients/DockerContainerOperations.cs:line 162
   at Testcontainers.MongoDb.MongoDbContainer.ExecScriptAsync(String scriptContent, CancellationToken ct) in /_/src/Testcontainers.MongoDb/MongoDbContainer.cs:line 46
   at Testcontainers.MongoDb.MongoDbBuilder.WaitInitiateReplicaSet.UntilAsync(MongoDbContainer container) in /_/src/Testcontainers.MongoDb/MongoDbBuilder.cs:line 205
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(WaitStrategy waitStrategy, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 638
   at DotNet.Testcontainers.Configurations.WaitStrategy.<>c__DisplayClass24_0.<<WaitUntilAsync>g__UntilAsync|0>d.MoveNext() in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 184
--- End of stack trace from previous location ---
   at DotNet.Testcontainers.Configurations.WaitStrategy.WaitUntilAsync(Func`1 wait, TimeSpan interval, TimeSpan timeout, Int32 retries, CancellationToken ct) in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 213
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(IEnumerable`1 waitStrategies, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 656
   at DotNet.Testcontainers.Containers.DockerContainer.UnsafeStartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 518
   at DotNet.Testcontainers.Containers.DockerContainer.StartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 301
[xUnit.net 00:00:49.03]     Dsr.Architecture.Persistence.Conformance.Tests.Composition.MongoPersistenceCompositionTests.Mongo_AddMongoPersistence_PerMode_BuildsValidatedAndResolvesEveryDocumentedService(mode: "write") [FAIL]
[xUnit.net 00:00:49.03]     Dsr.Architecture.Persistence.Conformance.Tests.Composition.MongoPersistenceCompositionTests.Mongo_AddMongoPersistence_PerMode_BuildsValidatedAndResolvesEveryDocumentedService(mode: "unified") [FAIL]
[xUnit.net 00:00:49.03]     Dsr.Architecture.Persistence.Conformance.Tests.Composition.MongoPersistenceCompositionTests.Mongo_AddMongoPersistence_PerMode_BuildsValidatedAndResolvesEveryDocumentedService(mode: "read") [FAIL]
[xUnit.net 00:00:49.03]     Dsr.Architecture.Persistence.Conformance.Tests.Composition.MongoPersistenceCompositionTests.Mongo_MissingConnectionString_FailsAtHostStartNamingTheOption [FAIL]
[xUnit.net 00:00:49.03]     Dsr.Architecture.Persistence.Conformance.Tests.Composition.MongoPersistenceCompositionTests.Mongo_OneOwnerRule_SameBuilderOtherMode_Throws [FAIL]
[xUnit.net 00:00:49.03]     Dsr.Architecture.Persistence.Conformance.Tests.Composition.MongoPersistenceCompositionTests.Mongo_ResolvingAnUnregisteredRepository_ThrowsTheStandardContainerError [FAIL]
  Con error Dsr.Architecture.Persistence.Conformance.Tests.Composition.MongoPersistenceCompositionTests.Mongo_AddMongoPersistence_PerMode_BuildsValidatedAndResolvesEveryDocumentedService(mode: "write") [1 ms]
  Mensaje de error:
   Docker.DotNet.DockerApiException : Docker API responded with status code=Conflict, response={"message":"container a431781be297b853b89981afb10191581a79d62c2092ab57f562d303356c21df is not running"}

  Seguimiento de la pila:
     at Docker.DotNet.DockerClient.HandleIfErrorResponseAsync(HttpStatusCode statusCode, HttpResponseMessage response, IEnumerable`1 handlers) in /_/src/Docker.DotNet/DockerClient.cs:line 492
   at Docker.DotNet.DockerClient.MakeRequestAsync[T](IEnumerable`1 errorHandlers, HttpMethod method, String path, IQueryString queryString, IRequestContent body, IDictionary`2 headers, TimeSpan timeout, CancellationToken token) in /_/src/Docker.DotNet/DockerClient.cs:line 257
   at Docker.DotNet.ExecOperations.ExecCreateContainerAsync(String id, ContainerExecCreateParameters parameters, CancellationToken cancellationToken) in /_/src/Docker.DotNet/Endpoints/ExecOperations.cs:line 40
   at DotNet.Testcontainers.Clients.DockerContainerOperations.ExecAsync(String id, IList`1 command, CancellationToken ct) in /_/src/Testcontainers/Clients/DockerContainerOperations.cs:line 162
   at Testcontainers.MongoDb.MongoDbContainer.ExecScriptAsync(String scriptContent, CancellationToken ct) in /_/src/Testcontainers.MongoDb/MongoDbContainer.cs:line 46
   at Testcontainers.MongoDb.MongoDbBuilder.WaitInitiateReplicaSet.UntilAsync(MongoDbContainer container) in /_/src/Testcontainers.MongoDb/MongoDbBuilder.cs:line 205
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(WaitStrategy waitStrategy, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 638
   at DotNet.Testcontainers.Configurations.WaitStrategy.<>c__DisplayClass24_0.<<WaitUntilAsync>g__UntilAsync|0>d.MoveNext() in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 184
--- End of stack trace from previous location ---
   at DotNet.Testcontainers.Configurations.WaitStrategy.WaitUntilAsync(Func`1 wait, TimeSpan interval, TimeSpan timeout, Int32 retries, CancellationToken ct) in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 213
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(IEnumerable`1 waitStrategies, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 656
   at DotNet.Testcontainers.Containers.DockerContainer.UnsafeStartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 518
   at DotNet.Testcontainers.Containers.DockerContainer.StartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 301
  Con error Dsr.Architecture.Persistence.Conformance.Tests.Composition.MongoPersistenceCompositionTests.Mongo_AddMongoPersistence_PerMode_BuildsValidatedAndResolvesEveryDocumentedService(mode: "unified") [1 ms]
  Mensaje de error:
   Docker.DotNet.DockerApiException : Docker API responded with status code=Conflict, response={"message":"container a431781be297b853b89981afb10191581a79d62c2092ab57f562d303356c21df is not running"}

  Seguimiento de la pila:
     at Docker.DotNet.DockerClient.HandleIfErrorResponseAsync(HttpStatusCode statusCode, HttpResponseMessage response, IEnumerable`1 handlers) in /_/src/Docker.DotNet/DockerClient.cs:line 492
   at Docker.DotNet.DockerClient.MakeRequestAsync[T](IEnumerable`1 errorHandlers, HttpMethod method, String path, IQueryString queryString, IRequestContent body, IDictionary`2 headers, TimeSpan timeout, CancellationToken token) in /_/src/Docker.DotNet/DockerClient.cs:line 257
   at Docker.DotNet.ExecOperations.ExecCreateContainerAsync(String id, ContainerExecCreateParameters parameters, CancellationToken cancellationToken) in /_/src/Docker.DotNet/Endpoints/ExecOperations.cs:line 40
   at DotNet.Testcontainers.Clients.DockerContainerOperations.ExecAsync(String id, IList`1 command, CancellationToken ct) in /_/src/Testcontainers/Clients/DockerContainerOperations.cs:line 162
   at Testcontainers.MongoDb.MongoDbContainer.ExecScriptAsync(String scriptContent, CancellationToken ct) in /_/src/Testcontainers.MongoDb/MongoDbContainer.cs:line 46
   at Testcontainers.MongoDb.MongoDbBuilder.WaitInitiateReplicaSet.UntilAsync(MongoDbContainer container) in /_/src/Testcontainers.MongoDb/MongoDbBuilder.cs:line 205
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(WaitStrategy waitStrategy, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 638
   at DotNet.Testcontainers.Configurations.WaitStrategy.<>c__DisplayClass24_0.<<WaitUntilAsync>g__UntilAsync|0>d.MoveNext() in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 184
--- End of stack trace from previous location ---
   at DotNet.Testcontainers.Configurations.WaitStrategy.WaitUntilAsync(Func`1 wait, TimeSpan interval, TimeSpan timeout, Int32 retries, CancellationToken ct) in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 213
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(IEnumerable`1 waitStrategies, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 656
   at DotNet.Testcontainers.Containers.DockerContainer.UnsafeStartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 518
   at DotNet.Testcontainers.Containers.DockerContainer.StartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 301
  Con error Dsr.Architecture.Persistence.Conformance.Tests.Composition.MongoPersistenceCompositionTests.Mongo_AddMongoPersistence_PerMode_BuildsValidatedAndResolvesEveryDocumentedService(mode: "read") [1 ms]
  Mensaje de error:
   Docker.DotNet.DockerApiException : Docker API responded with status code=Conflict, response={"message":"container a431781be297b853b89981afb10191581a79d62c2092ab57f562d303356c21df is not running"}

  Seguimiento de la pila:
     at Docker.DotNet.DockerClient.HandleIfErrorResponseAsync(HttpStatusCode statusCode, HttpResponseMessage response, IEnumerable`1 handlers) in /_/src/Docker.DotNet/DockerClient.cs:line 492
   at Docker.DotNet.DockerClient.MakeRequestAsync[T](IEnumerable`1 errorHandlers, HttpMethod method, String path, IQueryString queryString, IRequestContent body, IDictionary`2 headers, TimeSpan timeout, CancellationToken token) in /_/src/Docker.DotNet/DockerClient.cs:line 257
   at Docker.DotNet.ExecOperations.ExecCreateContainerAsync(String id, ContainerExecCreateParameters parameters, CancellationToken cancellationToken) in /_/src/Docker.DotNet/Endpoints/ExecOperations.cs:line 40
   at DotNet.Testcontainers.Clients.DockerContainerOperations.ExecAsync(String id, IList`1 command, CancellationToken ct) in /_/src/Testcontainers/Clients/DockerContainerOperations.cs:line 162
   at Testcontainers.MongoDb.MongoDbContainer.ExecScriptAsync(String scriptContent, CancellationToken ct) in /_/src/Testcontainers.MongoDb/MongoDbContainer.cs:line 46
   at Testcontainers.MongoDb.MongoDbBuilder.WaitInitiateReplicaSet.UntilAsync(MongoDbContainer container) in /_/src/Testcontainers.MongoDb/MongoDbBuilder.cs:line 205
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(WaitStrategy waitStrategy, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 638
   at DotNet.Testcontainers.Configurations.WaitStrategy.<>c__DisplayClass24_0.<<WaitUntilAsync>g__UntilAsync|0>d.MoveNext() in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 184
--- End of stack trace from previous location ---
   at DotNet.Testcontainers.Configurations.WaitStrategy.WaitUntilAsync(Func`1 wait, TimeSpan interval, TimeSpan timeout, Int32 retries, CancellationToken ct) in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 213
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(IEnumerable`1 waitStrategies, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 656
   at DotNet.Testcontainers.Containers.DockerContainer.UnsafeStartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 518
   at DotNet.Testcontainers.Containers.DockerContainer.StartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 301
  Con error Dsr.Architecture.Persistence.Conformance.Tests.Composition.MongoPersistenceCompositionTests.Mongo_MissingConnectionString_FailsAtHostStartNamingTheOption [1 ms]
  Mensaje de error:
   Docker.DotNet.DockerApiException : Docker API responded with status code=Conflict, response={"message":"container a431781be297b853b89981afb10191581a79d62c2092ab57f562d303356c21df is not running"}

  Seguimiento de la pila:
     at Docker.DotNet.DockerClient.HandleIfErrorResponseAsync(HttpStatusCode statusCode, HttpResponseMessage response, IEnumerable`1 handlers) in /_/src/Docker.DotNet/DockerClient.cs:line 492
   at Docker.DotNet.DockerClient.MakeRequestAsync[T](IEnumerable`1 errorHandlers, HttpMethod method, String path, IQueryString queryString, IRequestContent body, IDictionary`2 headers, TimeSpan timeout, CancellationToken token) in /_/src/Docker.DotNet/DockerClient.cs:line 257
   at Docker.DotNet.ExecOperations.ExecCreateContainerAsync(String id, ContainerExecCreateParameters parameters, CancellationToken cancellationToken) in /_/src/Docker.DotNet/Endpoints/ExecOperations.cs:line 40
   at DotNet.Testcontainers.Clients.DockerContainerOperations.ExecAsync(String id, IList`1 command, CancellationToken ct) in /_/src/Testcontainers/Clients/DockerContainerOperations.cs:line 162
   at Testcontainers.MongoDb.MongoDbContainer.ExecScriptAsync(String scriptContent, CancellationToken ct) in /_/src/Testcontainers.MongoDb/MongoDbContainer.cs:line 46
   at Testcontainers.MongoDb.MongoDbBuilder.WaitInitiateReplicaSet.UntilAsync(MongoDbContainer container) in /_/src/Testcontainers.MongoDb/MongoDbBuilder.cs:line 205
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(WaitStrategy waitStrategy, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 638
   at DotNet.Testcontainers.Configurations.WaitStrategy.<>c__DisplayClass24_0.<<WaitUntilAsync>g__UntilAsync|0>d.MoveNext() in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 184
--- End of stack trace from previous location ---
   at DotNet.Testcontainers.Configurations.WaitStrategy.WaitUntilAsync(Func`1 wait, TimeSpan interval, TimeSpan timeout, Int32 retries, CancellationToken ct) in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 213
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(IEnumerable`1 waitStrategies, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 656
   at DotNet.Testcontainers.Containers.DockerContainer.UnsafeStartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 518
   at DotNet.Testcontainers.Containers.DockerContainer.StartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 301
  Con error Dsr.Architecture.Persistence.Conformance.Tests.Composition.MongoPersistenceCompositionTests.Mongo_OneOwnerRule_SameBuilderOtherMode_Throws [1 ms]
  Mensaje de error:
   Docker.DotNet.DockerApiException : Docker API responded with status code=Conflict, response={"message":"container a431781be297b853b89981afb10191581a79d62c2092ab57f562d303356c21df is not running"}

  Seguimiento de la pila:
     at Docker.DotNet.DockerClient.HandleIfErrorResponseAsync(HttpStatusCode statusCode, HttpResponseMessage response, IEnumerable`1 handlers) in /_/src/Docker.DotNet/DockerClient.cs:line 492
   at Docker.DotNet.DockerClient.MakeRequestAsync[T](IEnumerable`1 errorHandlers, HttpMethod method, String path, IQueryString queryString, IRequestContent body, IDictionary`2 headers, TimeSpan timeout, CancellationToken token) in /_/src/Docker.DotNet/DockerClient.cs:line 257
   at Docker.DotNet.ExecOperations.ExecCreateContainerAsync(String id, ContainerExecCreateParameters parameters, CancellationToken cancellationToken) in /_/src/Docker.DotNet/Endpoints/ExecOperations.cs:line 40
   at DotNet.Testcontainers.Clients.DockerContainerOperations.ExecAsync(String id, IList`1 command, CancellationToken ct) in /_/src/Testcontainers/Clients/DockerContainerOperations.cs:line 162
   at Testcontainers.MongoDb.MongoDbContainer.ExecScriptAsync(String scriptContent, CancellationToken ct) in /_/src/Testcontainers.MongoDb/MongoDbContainer.cs:line 46
   at Testcontainers.MongoDb.MongoDbBuilder.WaitInitiateReplicaSet.UntilAsync(MongoDbContainer container) in /_/src/Testcontainers.MongoDb/MongoDbBuilder.cs:line 205
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(WaitStrategy waitStrategy, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 638
   at DotNet.Testcontainers.Configurations.WaitStrategy.<>c__DisplayClass24_0.<<WaitUntilAsync>g__UntilAsync|0>d.MoveNext() in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 184
--- End of stack trace from previous location ---
   at DotNet.Testcontainers.Configurations.WaitStrategy.WaitUntilAsync(Func`1 wait, TimeSpan interval, TimeSpan timeout, Int32 retries, CancellationToken ct) in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 213
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(IEnumerable`1 waitStrategies, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 656
   at DotNet.Testcontainers.Containers.DockerContainer.UnsafeStartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 518
   at DotNet.Testcontainers.Containers.DockerContainer.StartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 301
  Con error Dsr.Architecture.Persistence.Conformance.Tests.Composition.MongoPersistenceCompositionTests.Mongo_ResolvingAnUnregisteredRepository_ThrowsTheStandardContainerError [1 ms]
  Mensaje de error:
   Docker.DotNet.DockerApiException : Docker API responded with status code=Conflict, response={"message":"container a431781be297b853b89981afb10191581a79d62c2092ab57f562d303356c21df is not running"}

  Seguimiento de la pila:
     at Docker.DotNet.DockerClient.HandleIfErrorResponseAsync(HttpStatusCode statusCode, HttpResponseMessage response, IEnumerable`1 handlers) in /_/src/Docker.DotNet/DockerClient.cs:line 492
   at Docker.DotNet.DockerClient.MakeRequestAsync[T](IEnumerable`1 errorHandlers, HttpMethod method, String path, IQueryString queryString, IRequestContent body, IDictionary`2 headers, TimeSpan timeout, CancellationToken token) in /_/src/Docker.DotNet/DockerClient.cs:line 257
   at Docker.DotNet.ExecOperations.ExecCreateContainerAsync(String id, ContainerExecCreateParameters parameters, CancellationToken cancellationToken) in /_/src/Docker.DotNet/Endpoints/ExecOperations.cs:line 40
   at DotNet.Testcontainers.Clients.DockerContainerOperations.ExecAsync(String id, IList`1 command, CancellationToken ct) in /_/src/Testcontainers/Clients/DockerContainerOperations.cs:line 162
   at Testcontainers.MongoDb.MongoDbContainer.ExecScriptAsync(String scriptContent, CancellationToken ct) in /_/src/Testcontainers.MongoDb/MongoDbContainer.cs:line 46
   at Testcontainers.MongoDb.MongoDbBuilder.WaitInitiateReplicaSet.UntilAsync(MongoDbContainer container) in /_/src/Testcontainers.MongoDb/MongoDbBuilder.cs:line 205
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(WaitStrategy waitStrategy, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 638
   at DotNet.Testcontainers.Configurations.WaitStrategy.<>c__DisplayClass24_0.<<WaitUntilAsync>g__UntilAsync|0>d.MoveNext() in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 184
--- End of stack trace from previous location ---
   at DotNet.Testcontainers.Configurations.WaitStrategy.WaitUntilAsync(Func`1 wait, TimeSpan interval, TimeSpan timeout, Int32 retries, CancellationToken ct) in /_/src/Testcontainers/Configurations/WaitStrategies/WaitStrategy.cs:line 213
   at DotNet.Testcontainers.Containers.DockerContainer.CheckReadinessAsync(IEnumerable`1 waitStrategies, CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 656
   at DotNet.Testcontainers.Containers.DockerContainer.UnsafeStartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 518
   at DotNet.Testcontainers.Containers.DockerContainer.StartAsync(CancellationToken ct) in /_/src/Testcontainers/Containers/DockerContainer.cs:line 301

Correctas! - Con error:     0, Superado:   395, Omitido:     0, Total:   395, Duración: 1 m 3 s - Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.dll (net10.0)

Correctas! - Con error:     0, Superado:     1, Omitido:     0, Total:     1, Duración: 2 s - Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests.dll (net10.0)
[xUnit.net 00:02:04.14]     Dsr.Architecture.Persistence.Conformance.Tests.Composition.EfMultiContextCompositionReproTests.EF_EnlistInMultiContextUnitOfWork_TwoContexts_BuildsAndResolves [FAIL]
  Con error Dsr.Architecture.Persistence.Conformance.Tests.Composition.EfMultiContextCompositionReproTests.EF_EnlistInMultiContextUnitOfWork_TwoContexts_BuildsAndResolves [277 ms]
  Mensaje de error:
   Expected (scope.ServiceProvider.GetRequiredService<HarnessEfContext>().Database.CanConnectAsync()) to be True, but found False.
  Seguimiento de la pila:
     at FluentAssertions.Execution.LateBoundTestFramework.Throw(String message)
   at FluentAssertions.Execution.DefaultAssertionStrategy.HandleFailure(String message)
   at FluentAssertions.Execution.AssertionChain.FailWith(Func`1 getFailureReason)
   at FluentAssertions.Primitives.BooleanAssertions`1.BeTrue(String because, Object[] becauseArgs)
   at Dsr.Architecture.Persistence.Conformance.Tests.Composition.EfMultiContextCompositionReproTests.EF_EnlistInMultiContextUnitOfWork_TwoContexts_BuildsAndResolves() in /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/EfMultiContextCompositionReproTests.cs:line 86
   at Dsr.Architecture.Persistence.Conformance.Tests.Composition.EfMultiContextCompositionReproTests.EF_EnlistInMultiContextUnitOfWork_TwoContexts_BuildsAndResolves() in /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/EfMultiContextCompositionReproTests.cs:line 87
   at Dsr.Architecture.Persistence.Conformance.Tests.Composition.EfMultiContextCompositionReproTests.EF_EnlistInMultiContextUnitOfWork_TwoContexts_BuildsAndResolves() in /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Persistence.Conformance.Tests/Composition/EfMultiContextCompositionReproTests.cs:line 87
--- End of stack trace from previous location ---
  Mensajes de salida estándar:
 [observed] tracked contexts = [HarnessEfContext,HarnessReportingEfContext]



Correctas! - Con error:     0, Superado:     2, Omitido:     0, Total:     2, Duración: 13 s - Dsr.Architecture.Conformance.Eda.Tests.dll (net10.0)

Con error! - Con error:    16, Superado:   132, Omitido:     0, Total:   148, Duración: 2 m 25 s - Dsr.Architecture.Persistence.Conformance.Tests.dll (net10.0)
```
