# Gate 5 run

- verdict: READY
- reason: WARN accepted: only environmental (suppressed) failures
- test filter: `KnownDefect!~REL-` (KnownDefect repro tests excluded, CLAUDE.md §R.5)
- microPlan: 1a6938c7f6a2d2c3a7780326de1f74efa856ef6243b6d2462b3abb2d892fb571

| step | command | exit |
|---|---|---|
| restore | `dotnet restore src/Dsr.Architecture.sln` | 0 |
| build | `dotnet build src/Dsr.Architecture.sln -c Release --no-restore -p:TreatWarningsAsErrors=true` | 0 |
| test | `dotnet test src/Dsr.Architecture.sln -c Release --no-build --filter KnownDefect!~REL-` | 0 |
| test tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests | `dotnet test tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests -c Release --filter KnownDefect!~REL-` | 0 |
| changeset | `git ls-files -- src/*.cs` | 0 |
| ieg | `dotnet run -c Release --project tools/Dsr.Ieg -- guard --solution src/Dsr.Architecture.sln --changeset /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-xtsleeom/changeset.txt --report /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-xtsleeom/ieg.json` | 2 |
| qgs | `dotnet run -c Release --project tools/Dsr.Qgs -- gate --mode strict --report /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-xtsleeom/ieg.json --qgs-dir /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-xtsleeom/qgs --no-persist --json` | 0 |

## ieg output (last 200 lines)

```
[ieg] changeset: 422 added/modified, 0 deleted
[ieg] workspace loaded with 6 non-benign diagnostic(s):
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Analyzers.Tests/Dsr.Architecture.Analyzers.Tests.csproj" con el mensaje: El paquete "Microsoft.CodeAnalysis.CSharp.Workspaces 1.0.1" se restauró con ".NETFramework,Version=v4.6.1, .NETFramework,Version=v4.6.2, .NETFramework,Version=v4.7, .NETFramework,Version=v4.7.1, .NETFramework,Version=v4.7.2, .NETFramework,Version=v4.8, .NETFramework,Version=v4.8.1" en lugar de la plataforma de destino del proyecto "net10.0". Puede que el paquete no sea totalmente compatible con el proyecto.
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Analyzers.Tests/Dsr.Architecture.Analyzers.Tests.csproj" con el mensaje: El paquete "Microsoft.CodeAnalysis.Workspaces.Common 1.0.1" se restauró con ".NETFramework,Version=v4.6.1, .NETFramework,Version=v4.6.2, .NETFramework,Version=v4.7, .NETFramework,Version=v4.7.1, .NETFramework,Version=v4.7.2, .NETFramework,Version=v4.8, .NETFramework,Version=v4.8.1" en lugar de la plataforma de destino del proyecto "net10.0". Puede que el paquete no sea totalmente compatible con el proyecto.
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Analyzers.Tests/Dsr.Architecture.Analyzers.Tests.csproj" con el mensaje: El paquete "Microsoft.Composition 1.0.27" se restauró con ".NETFramework,Version=v4.6.1, .NETFramework,Version=v4.6.2, .NETFramework,Version=v4.7, .NETFramework,Version=v4.7.1, .NETFramework,Version=v4.7.2, .NETFramework,Version=v4.8, .NETFramework,Version=v4.8.1" en lugar de la plataforma de destino del proyecto "net10.0". Puede que el paquete no sea totalmente compatible con el proyecto.
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Api.Tests/Dsr.Architecture.Api.Tests.csproj" con el mensaje: Dsr.Architecture.Api.Tests depende de Microsoft.NET.Test.Sdk (>= 17.15.0), pero no se encontró Microsoft.NET.Test.Sdk 17.15.0. Microsoft.NET.Test.Sdk 18.0.0 se resolvió en su lugar.
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Observability.Tests/Dsr.Architecture.Observability.Tests.csproj" con el mensaje: Dsr.Architecture.Observability.Tests depende de Microsoft.NET.Test.Sdk (>= 17.15.0), pero no se encontró Microsoft.NET.Test.Sdk 17.15.0. Microsoft.NET.Test.Sdk 18.0.0 se resolvió en su lugar.
  ... +1 more

IEG v2 verdict: FAIL
  summary: One or more sources have no traceable tests.
  changed C# files: 422
  mapped sources   : HIGH=42 MEDIUM=91 LOW=115 NONE=114
  failures         : 60 (NO_TEST_PROJECT=60)
  diagnostics      : sln=4,4s idx=11,8s di=0,1s disc=0,0s map=1,1s total=17,4s
  graph            : nodes=290 edges=662
  tests discovered : files=69 methods=591 asserted=588
```
