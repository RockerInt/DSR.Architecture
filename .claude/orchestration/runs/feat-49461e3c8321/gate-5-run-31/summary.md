# Gate 5 run

- verdict: NEEDS_REMEDIATION
- reason: QGS gate failed (exit 2)
- test filter: `KnownDefect!~REL-` (KnownDefect repro tests excluded, CLAUDE.md §R.5)
- microPlan: 646357504d2d006aa05442bcf4492e7f3786120a85cf9c97a726873831912d4f
- out-of-solution test projects run: `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj`, `tests/Dsr.Qgs.Tests/Dsr.Qgs.Tests.csproj`

| step | command | exit |
|---|---|---|
| discover tests | `dotnet sln src/Dsr.Architecture.sln list + git ls-files -- *.csproj` | 0 |
| restore | `dotnet restore src/Dsr.Architecture.sln` | 0 |
| build | `dotnet build src/Dsr.Architecture.sln -c Release --no-restore -p:TreatWarningsAsErrors=true` | 0 |
| test | `dotnet test src/Dsr.Architecture.sln -c Release --no-build --filter KnownDefect!~REL-` | 0 |
| test tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj | `dotnet test tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.csproj -c Release --filter KnownDefect!~REL-` | 0 |
| test tests/Dsr.Qgs.Tests/Dsr.Qgs.Tests.csproj | `dotnet test tests/Dsr.Qgs.Tests/Dsr.Qgs.Tests.csproj -c Release --filter KnownDefect!~REL-` | 0 |
| changeset | `git ls-files -- src/*.cs` | 0 |
| ieg | `dotnet run -c Release --project tools/Dsr.Ieg -- guard --solution src/Dsr.Architecture.sln --changeset /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-dmk5sb5v/changeset.txt --report /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-dmk5sb5v/ieg.json` | 2 |
| qgs | `dotnet run -c Release --project tools/Dsr.Qgs -- gate --mode strict --report /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-dmk5sb5v/ieg.json --qgs-dir /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-dmk5sb5v/qgs --no-persist --json` | 2 |

## ieg output (last 200 lines)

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
  mapped sources   : HIGH=42 MEDIUM=130 LOW=100 NONE=148
  failures         : 7 (NO_TEST_PROJECT=7)
  diagnostics      : sln=5,2s idx=14,0s di=0,2s disc=0,0s map=1,6s total=21,0s
  graph            : nodes=350 edges=769
  tests discovered : files=95 methods=715 asserted=708
```

## qgs output (last 200 lines)

```
qgs gate: excluded: 4 file entries, 0 failures (GlobalSuppressions.cs)
```
