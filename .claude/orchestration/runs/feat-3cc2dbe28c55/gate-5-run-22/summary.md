# Gate 5 run

- verdict: READY
- reason: PASS: no regressions vs baseline
- test filter: `KnownDefect!~REL-` (KnownDefect repro tests excluded, CLAUDE.md §R.5)
- microPlan: 67a4c58a5e7b4b067c56fc0d99fd41618aa665b401de0d445b616224016f27f1
- out-of-solution test projects run: `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj`, `tests/Dsr.Qgs.Tests/Dsr.Qgs.Tests.csproj`

| step | command | exit | full log |
|---|---|---|---|
| discover tests | `dotnet sln src/Dsr.Architecture.sln list + git ls-files -- *.csproj` | 0 | - |
| restore | `dotnet restore src/Dsr.Architecture.sln` | 0 | `01-restore.log` |
| build | `dotnet build src/Dsr.Architecture.sln -c Release --no-restore -p:TreatWarningsAsErrors=true` | 0 | `02-build.log` |
| test | `dotnet test src/Dsr.Architecture.sln -c Release --no-build --filter KnownDefect!~REL- --blame-hang --blame-hang-timeout 10m --blame-hang-dump-type none` | 0 | `03-test.log` |
| test tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj | `dotnet test tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj -c Release --filter KnownDefect!~REL- --blame-hang --blame-hang-timeout 10m --blame-hang-dump-type none` | 0 | `04-test-tests-Dsr-Architecture-Infrastructure-Persistence-Entit.log` |
| test tests/Dsr.Qgs.Tests/Dsr.Qgs.Tests.csproj | `dotnet test tests/Dsr.Qgs.Tests/Dsr.Qgs.Tests.csproj -c Release --filter KnownDefect!~REL- --blame-hang --blame-hang-timeout 10m --blame-hang-dump-type none` | 0 | `05-test-tests-Dsr-Qgs-Tests-Dsr-Qgs-Tests-csproj.log` |
| changeset | `git ls-files -- src/*.cs` | 0 | - |
| ieg | `dotnet run -c Release --project tools/Dsr.Ieg -- guard --solution src/Dsr.Architecture.sln --changeset /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-ikcyf10_/changeset.txt --report /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-ikcyf10_/ieg.json` | 2 | `06-ieg.log` |
| qgs | `dotnet run -c Release --project tools/Dsr.Qgs -- gate --mode strict --report /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-ikcyf10_/ieg.json --qgs-dir /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-ikcyf10_/qgs --no-persist --json` | 0 | `07-qgs.log` |

## ieg output (last 200 lines; full log in the table above)

```
[ieg] changeset: 433 added/modified, 0 deleted
[ieg] workspace loaded with 8 non-benign diagnostic(s):
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Analyzers.Tests/Dsr.Architecture.Analyzers.Tests.csproj" con el mensaje: El paquete "Microsoft.CodeAnalysis.CSharp.Workspaces 1.0.1" se restauró con ".NETFramework,Version=v4.6.1, .NETFramework,Version=v4.6.2, .NETFramework,Version=v4.7, .NETFramework,Version=v4.7.1, .NETFramework,Version=v4.7.2, .NETFramework,Version=v4.8, .NETFramework,Version=v4.8.1" en lugar de la plataforma de destino del proyecto "net10.0". Puede que el paquete no sea totalmente compatible con el proyecto.
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Analyzers.Tests/Dsr.Architecture.Analyzers.Tests.csproj" con el mensaje: El paquete "Microsoft.CodeAnalysis.Workspaces.Common 1.0.1" se restauró con ".NETFramework,Version=v4.6.1, .NETFramework,Version=v4.6.2, .NETFramework,Version=v4.7, .NETFramework,Version=v4.7.1, .NETFramework,Version=v4.7.2, .NETFramework,Version=v4.8, .NETFramework,Version=v4.8.1" en lugar de la plataforma de destino del proyecto "net10.0". Puede que el paquete no sea totalmente compatible con el proyecto.
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Analyzers.Tests/Dsr.Architecture.Analyzers.Tests.csproj" con el mensaje: El paquete "Microsoft.Composition 1.0.27" se restauró con ".NETFramework,Version=v4.6.1, .NETFramework,Version=v4.6.2, .NETFramework,Version=v4.7, .NETFramework,Version=v4.7.1, .NETFramework,Version=v4.7.2, .NETFramework,Version=v4.8, .NETFramework,Version=v4.8.1" en lugar de la plataforma de destino del proyecto "net10.0". Puede que el paquete no sea totalmente compatible con el proyecto.
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Api.Tests/Dsr.Architecture.Api.Tests.csproj" con el mensaje: Dsr.Architecture.Api.Tests depende de Microsoft.NET.Test.Sdk (>= 17.15.0), pero no se encontró Microsoft.NET.Test.Sdk 17.15.0. Microsoft.NET.Test.Sdk 18.0.0 se resolvió en su lugar.
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Observability.Tests/Dsr.Architecture.Observability.Tests.csproj" con el mensaje: Dsr.Architecture.Observability.Tests depende de Microsoft.NET.Test.Sdk (>= 17.15.0), pero no se encontró Microsoft.NET.Test.Sdk 17.15.0. Microsoft.NET.Test.Sdk 18.0.0 se resolvió en su lugar.
  ... +3 more

IEG v2 verdict: FAIL
  summary: Some mappings scored below LOW threshold.
  changed C# files: 433
  mapped sources   : HIGH=42 MEDIUM=154 LOW=94 NONE=143
  failures         : 0 ()
  diagnostics      : sln=6,1s idx=13,4s di=0,2s disc=0,1s map=2,0s total=21,7s
  graph            : nodes=440 edges=931
  tests discovered : files=124 methods=847 asserted=837
```
