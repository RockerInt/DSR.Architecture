# Gate 5 run

- verdict: READY
- reason: WARN accepted: only environmental (suppressed) failures
- microPlan: 9aaa561afe3f7381a6daf83fe69af8294e2a0cf01eb319d84f81e495c3f45951

| step | command | exit |
|---|---|---|
| restore | `dotnet restore src/Dsr.Architecture.sln` | 0 |
| build | `dotnet build src/Dsr.Architecture.sln -c Release --no-restore -p:TreatWarningsAsErrors=true` | 0 |
| test | `dotnet test src/Dsr.Architecture.sln -c Release --no-build` | 0 |
| test tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests | `dotnet test tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests -c Release` | 0 |
| changeset | `git ls-files -- src/*.cs` | 0 |
| ieg | `dotnet run -c Release --project tools/Dsr.Ieg -- guard --solution src/Dsr.Architecture.sln --changeset /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-dhh2avq5/changeset.txt --report /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-dhh2avq5/ieg.json` | 2 |
| qgs | `dotnet run -c Release --project tools/Dsr.Qgs -- gate --mode strict --report /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-dhh2avq5/ieg.json --qgs-dir /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-dhh2avq5/qgs --no-persist --json` | 0 |

## ieg output (last 200 lines)

```
[ieg] changeset: 422 added/modified, 0 deleted
[ieg] workspace loaded with 18 non-benign diagnostic(s):
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/src/Dsr.Architecture.Result/Dsr.Architecture.Result.csproj" con el mensaje: Dsr.Architecture.Result depende de Microsoft.CodeAnalysis.BannedApiAnalyzers (>= 3.11.0), pero no se encontró Microsoft.CodeAnalysis.BannedApiAnalyzers 3.11.0. Microsoft.CodeAnalysis.BannedApiAnalyzers 4.14.0 se resolvió en su lugar.
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Dsr.Architecture.Infrastructure.Persistence.Mongo.csproj" con el mensaje: El paquete "SharpCompress" 0.30.1 tiene una vulnerabilidad de gravedad moderada conocida, https://github.com/advisories/GHSA-6c8g-7p36-r338
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Dsr.Architecture.Infrastructure.Persistence.Mongo.csproj" con el mensaje: El paquete "Snappier" 1.0.0 tiene una vulnerabilidad de gravedad alta conocida, https://github.com/advisories/GHSA-pggp-6c3x-2xmx
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/src/Dsr.Architecture.Infrastructure.Persistence.Dapper/Dsr.Architecture.Infrastructure.Persistence.Dapper.csproj" con el mensaje: El paquete "SQLitePCLRaw.lib.e_sqlite3" 2.1.11 tiene una vulnerabilidad de gravedad alta conocida, https://github.com/advisories/GHSA-2m69-gcr7-jv3q
  - Error de MSBuild al procesar el archivo "/Users/jjimenez/Code/DSR.Architecture/src/Dsr.Architecture.Infrastructure.Persistence.Dapper/Dsr.Architecture.Infrastructure.Persistence.Dapper.csproj" con el mensaje: El paquete "System.Security.Cryptography.Pkcs" 9.0.4 tiene una vulnerabilidad de gravedad moderada conocida, https://github.com/advisories/GHSA-2fmv-rv2c-59x7
  ... +13 more

IEG v2 verdict: FAIL
  summary: One or more sources have no traceable tests.
  changed C# files: 422
  mapped sources   : HIGH=42 MEDIUM=91 LOW=115 NONE=114
  failures         : 60 (NO_TEST_PROJECT=60)
  diagnostics      : sln=4,5s idx=11,0s di=0,1s disc=0,0s map=1,0s total=16,6s
  graph            : nodes=290 edges=662
  tests discovered : files=69 methods=591 asserted=588
```
