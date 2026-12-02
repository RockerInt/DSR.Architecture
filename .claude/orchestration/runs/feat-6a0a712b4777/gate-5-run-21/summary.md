# Gate 5 run

- verdict: NEEDS_REMEDIATION
- reason: test failed (exit 1)
- test filter: `KnownDefect!~REL-` (KnownDefect repro tests excluded, CLAUDE.md §R.5)
- microPlan: 95c2e823c409eda5534c0b083a38e0213f75bdda2a92114836daa87c5a320029
- out-of-solution test projects run: `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj`, `tests/Dsr.Qgs.Tests/Dsr.Qgs.Tests.csproj`

| step | command | exit | full log |
|---|---|---|---|
| discover tests | `dotnet sln src/Dsr.Architecture.sln list + git ls-files -- *.csproj` | 0 | - |
| restore | `dotnet restore src/Dsr.Architecture.sln` | 0 | `01-restore.log` |
| build | `dotnet build src/Dsr.Architecture.sln -c Release --no-restore -p:TreatWarningsAsErrors=true` | 0 | `02-build.log` |
| test | `dotnet test src/Dsr.Architecture.sln -c Release --no-build --filter KnownDefect!~REL- --blame-hang --blame-hang-timeout 10m --blame-hang-dump-type none` | 1 | `03-test.log` |

## test output (last 200 lines; full log in the table above)

```
Serie de pruebas para /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Caching.Tests/bin/Release/net10.0/Dsr.Architecture.Infrastructure.Caching.Tests.dll (.NETCoreApp,Version=v10.0)
Versión 18.0.1 (arm64) de VSTest

Serie de pruebas para /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests/bin/Release/net10.0/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.dll (.NETCoreApp,Version=v10.0)
Serie de pruebas para /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Eda.Tests/bin/Release/net10.0/Dsr.Architecture.Eda.Tests.dll (.NETCoreApp,Version=v10.0)
Iniciando la ejecución de pruebas, espere...
Serie de pruebas para /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests/bin/Release/net10.0/Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.dll (.NETCoreApp,Version=v10.0)
Versión 18.0.1 (arm64) de VSTest

Serie de pruebas para /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Analyzers.Tests/bin/Release/net10.0/Dsr.Architecture.Analyzers.Tests.dll (.NETCoreApp,Version=v10.0)
Iniciando la ejecución de pruebas, espere...
1 archivos de prueba en total coincidieron con el patrón especificado.
Serie de pruebas para /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Api.Tests/bin/Release/net10.0/Dsr.Architecture.Api.Tests.dll (.NETCoreApp,Version=v10.0)
1 archivos de prueba en total coincidieron con el patrón especificado.
Serie de pruebas para /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Application.Tests/bin/Release/net10.0/Dsr.Architecture.Application.Tests.dll (.NETCoreApp,Version=v10.0)
Versión 18.0.1 (arm64) de VSTest

Versión 18.0.1 (arm64) de VSTest

Versión 18.0.1 (arm64) de VSTest

Iniciando la ejecución de pruebas, espere...
Versión 18.0.1 (arm64) de VSTest

1 archivos de prueba en total coincidieron con el patrón especificado.
Iniciando la ejecución de pruebas, espere...
Serie de pruebas para /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Observability.Tests/bin/Release/net10.0/Dsr.Architecture.Observability.Tests.dll (.NETCoreApp,Version=v10.0)
Iniciando la ejecución de pruebas, espere...
Versión 18.0.1 (arm64) de VSTest

1 archivos de prueba en total coincidieron con el patrón especificado.
1 archivos de prueba en total coincidieron con el patrón especificado.
Serie de pruebas para /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Samples.Greenfield.Tests/bin/Release/net10.0/Dsr.Architecture.Samples.Greenfield.Tests.dll (.NETCoreApp,Version=v10.0)
Iniciando la ejecución de pruebas, espere...
Versión 18.0.1 (arm64) de VSTest

Iniciando la ejecución de pruebas, espere...
1 archivos de prueba en total coincidieron con el patrón especificado.
Serie de pruebas para /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Persistence.Conformance.Tests/bin/Release/net10.0/Dsr.Architecture.Persistence.Conformance.Tests.dll (.NETCoreApp,Version=v10.0)
Iniciando la ejecución de pruebas, espere...
1 archivos de prueba en total coincidieron con el patrón especificado.
Versión 18.0.1 (arm64) de VSTest

1 archivos de prueba en total coincidieron con el patrón especificado.
Iniciando la ejecución de pruebas, espere...
1 archivos de prueba en total coincidieron con el patrón especificado.
Versión 18.0.1 (arm64) de VSTest

Iniciando la ejecución de pruebas, espere...
1 archivos de prueba en total coincidieron con el patrón especificado.
Mensaje del recopilador de datos "Blame": Todas las pruebas han terminado de ejecutarse; no se generará el archivo Sequence..
Mensaje del recopilador de datos "Blame": Todas las pruebas han terminado de ejecutarse; no se generará el archivo Sequence..

Correctas! - Con error:     0, Superado:    25, Omitido:     0, Total:    25, Duración: 531 ms - Dsr.Architecture.Application.Tests.dll (net10.0)

Correctas! - Con error:     0, Superado:    52, Omitido:     0, Total:    52, Duración: 832 ms - Dsr.Architecture.Eda.Tests.dll (net10.0)
Mensaje del recopilador de datos "Blame": Todas las pruebas han terminado de ejecutarse; no se generará el archivo Sequence..

Correctas! - Con error:     0, Superado:     9, Omitido:     0, Total:     9, Duración: 69 ms - Dsr.Architecture.Observability.Tests.dll (net10.0)
Mensaje del recopilador de datos "Blame": Todas las pruebas han terminado de ejecutarse; no se generará el archivo Sequence..
Serie de pruebas para /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Conformance.Eda.Tests/bin/Release/net10.0/Dsr.Architecture.Conformance.Eda.Tests.dll (.NETCoreApp,Version=v10.0)
Serie de pruebas para /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Conformance.Core.Tests/bin/Release/net10.0/Dsr.Architecture.Conformance.Core.Tests.dll (.NETCoreApp,Version=v10.0)

Correctas! - Con error:     0, Superado:    19, Omitido:     0, Total:    19, Duración: 366 ms - Dsr.Architecture.Api.Tests.dll (net10.0)
Versión 18.0.1 (arm64) de VSTest

Versión 18.0.1 (arm64) de VSTest

Serie de pruebas para /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/bin/Release/net10.0/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests.dll (.NETCoreApp,Version=v10.0)
Mensaje del recopilador de datos "Blame": Todas las pruebas han terminado de ejecutarse; no se generará el archivo Sequence..
Iniciando la ejecución de pruebas, espere...
Iniciando la ejecución de pruebas, espere...
1 archivos de prueba en total coincidieron con el patrón especificado.
1 archivos de prueba en total coincidieron con el patrón especificado.
Versión 18.0.1 (arm64) de VSTest


Correctas! - Con error:     0, Superado:     3, Omitido:     0, Total:     3, Duración: 690 ms - Dsr.Architecture.Samples.Greenfield.Tests.dll (net10.0)
Iniciando la ejecución de pruebas, espere...
1 archivos de prueba en total coincidieron con el patrón especificado.
Mensaje del recopilador de datos "Blame": Todas las pruebas han terminado de ejecutarse; no se generará el archivo Sequence..

Correctas! - Con error:     0, Superado:     6, Omitido:     0, Total:     6, Duración: 2 s - Dsr.Architecture.Analyzers.Tests.dll (net10.0)
Mensaje del recopilador de datos "Blame": Todas las pruebas han terminado de ejecutarse; no se generará el archivo Sequence..

Correctas! - Con error:     0, Superado:     6, Omitido:     0, Total:     6, Duración: 132 ms - Dsr.Architecture.Conformance.Core.Tests.dll (net10.0)
[xUnit.net 00:00:12.25] Dsr.Architecture.Infrastructure.Caching.Tests: Catastrophic failure: System.NullReferenceException: Object reference not set to an instance of an object.
   at Microsoft.VisualStudio.TestPlatform.ObjectModel.Navigation.PortableSymbolReader.Dispose() in /_/src/Microsoft.TestPlatform.ObjectModel/Navigation/PortableSymbolReader.cs:line 48
   at Microsoft.VisualStudio.TestPlatform.ObjectModel.DiaSession.Dispose(Boolean disposing) in /_/src/Microsoft.TestPlatform.ObjectModel/Navigation/DiaSession.cs:line 80
   at Microsoft.VisualStudio.TestPlatform.ObjectModel.DiaSession.Dispose() in /_/src/Microsoft.TestPlatform.ObjectModel/Navigation/DiaSession.cs:line 69
   at Xunit.Runner.VisualStudio.DiaSessionWrapper.Dispose()
   at Xunit.Runner.VisualStudio.VisualStudioSourceInformationProvider.DisposeAsync()
   at Xunit.Runner.VisualStudio.VsTestRunner.RunTestsInAssembly(IRunContext runContext, IFrameworkHandle frameworkHandle, LoggerHelper logger, TestPlatformContext testPlatformContext, RunSettings runSettings, IMessageSink reporterMessageHandler, AssemblyRunInfo runInfo)
Mensaje del recopilador de datos "Blame": Todas las pruebas han terminado de ejecutarse; no se generará el archivo Sequence..

Correctas! - Con error:     0, Superado:   110, Omitido:     0, Total:   110, Duración: 10 s - Dsr.Architecture.Infrastructure.Caching.Tests.dll (net10.0)
Mensaje del recopilador de datos "Blame": Todas las pruebas han terminado de ejecutarse; no se generará el archivo Sequence..

Correctas! - Con error:     0, Superado:    78, Omitido:     0, Total:    78, Duración: 18 s - Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.dll (net10.0)
Mensaje del recopilador de datos "Blame": Todas las pruebas han terminado de ejecutarse; no se generará el archivo Sequence..

Correctas! - Con error:     0, Superado:   395, Omitido:     0, Total:   395, Duración: 22 s - Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.dll (net10.0)
Mensaje del recopilador de datos "Blame": Todas las pruebas han terminado de ejecutarse; no se generará el archivo Sequence..

Correctas! - Con error:     0, Superado:     1, Omitido:     0, Total:     1, Duración: 1 s - Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests.dll (net10.0)
Mensaje del recopilador de datos "Blame": Todas las pruebas han terminado de ejecutarse; no se generará el archivo Sequence..

Correctas! - Con error:     0, Superado:     2, Omitido:     0, Total:     2, Duración: 3 s - Dsr.Architecture.Conformance.Eda.Tests.dll (net10.0)
Mensaje del recopilador de datos "Blame": Todas las pruebas han terminado de ejecutarse; no se generará el archivo Sequence..

Correctas! - Con error:     0, Superado:   151, Omitido:     0, Total:   151, Duración: 40 s - Dsr.Architecture.Persistence.Conformance.Tests.dll (net10.0)
```
