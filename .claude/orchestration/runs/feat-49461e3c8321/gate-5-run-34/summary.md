# Gate 5 run

- verdict: READY
- reason: PASS: no regressions vs baseline
- test filter: `KnownDefect!~REL-` (KnownDefect repro tests excluded, CLAUDE.md §R.5)
- microPlan: 646357504d2d006aa05442bcf4492e7f3786120a85cf9c97a726873831912d4f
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
| ieg | `dotnet run -c Release --project tools/Dsr.Ieg -- guard --solution src/Dsr.Architecture.sln --changeset /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-d9fsaov6/changeset.txt --report /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-d9fsaov6/ieg.json` | 2 | `06-ieg.log` |
| qgs | `dotnet run -c Release --project tools/Dsr.Qgs -- gate --mode strict --report /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-d9fsaov6/ieg.json --qgs-dir /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-d9fsaov6/qgs --no-persist --json` | 0 | `07-qgs.log` |

## ieg output (last 200 lines; full log in the table above)

```
[ieg] changeset: 427 added/modified, 0 deleted
[ieg] workspace loaded with 7 non-benign diagnostic(s):
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Analyzers.Tests/Dsr.Architecture.Analyzers.Tests.csproj" con el mensaje: El paquete "Microsoft.CodeAnalysis.CSharp.Workspaces 1.0.1" se restauró con ".NETFramework,Version=v4.6.1, .NETFramework,Version=v4.6.2, .NETFramework,Version=v4.7, .NETFramework,Version=v4.7.1, .NETFramework,Version=v4.7.2, .NETFramework,Version=v4.8, .NETFramework,Version=v4.8.1" en lugar de la plataforma de destino del proyecto "net10.0". Puede que el paquete no sea totalmente compatible con el proyecto.
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Analyzers.Tests/Dsr.Architecture.Analyzers.Tests.csproj" con el mensaje: El paquete "Microsoft.CodeAnalysis.Workspaces.Common 1.0.1" se restauró con ".NETFramework,Version=v4.6.1, .NETFramework,Version=v4.6.2, .NETFramework,Version=v4.7, .NETFramework,Version=v4.7.1, .NETFramework,Version=v4.7.2, .NETFramework,Version=v4.8, .NETFramework,Version=v4.8.1" en lugar de la plataforma de destino del proyecto "net10.0". Puede que el paquete no sea totalmente compatible con el proyecto.
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Analyzers.Tests/Dsr.Architecture.Analyzers.Tests.csproj" con el mensaje: El paquete "Microsoft.Composition 1.0.27" se restauró con ".NETFramework,Version=v4.6.1, .NETFramework,Version=v4.6.2, .NETFramework,Version=v4.7, .NETFramework,Version=v4.7.1, .NETFramework,Version=v4.7.2, .NETFramework,Version=v4.8, .NETFramework,Version=v4.8.1" en lugar de la plataforma de destino del proyecto "net10.0". Puede que el paquete no sea totalmente compatible con el proyecto.
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Api.Tests/Dsr.Architecture.Api.Tests.csproj" con el mensaje: Dsr.Architecture.Api.Tests depende de Microsoft.NET.Test.Sdk (>= 17.15.0), pero no se encontró Microsoft.NET.Test.Sdk 17.15.0. Microsoft.NET.Test.Sdk 18.0.0 se resolvió en su lugar.
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Observability.Tests/Dsr.Architecture.Observability.Tests.csproj" con el mensaje: Dsr.Architecture.Observability.Tests depende de Microsoft.NET.Test.Sdk (>= 17.15.0), pero no se encontró Microsoft.NET.Test.Sdk 17.15.0. Microsoft.NET.Test.Sdk 18.0.0 se resolvió en su lugar.
  ... +2 more

IEG v2 verdict: FAIL
  summary: One or more sources have no traceable tests.
  changed C# files: 427
  mapped sources   : HIGH=42 MEDIUM=131 LOW=100 NONE=147
  failures         : 7 (NO_TEST_PROJECT=7)
  diagnostics      : sln=7,5s idx=12,5s di=0,2s disc=0,1s map=1,5s total=21,8s
  graph            : nodes=350 edges=769
  tests discovered : files=95 methods=718 asserted=711
```
