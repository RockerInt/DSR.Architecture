# Gate 5 run

- verdict: READY
- reason: WARN accepted: only environmental (suppressed) failures
- microPlan: bfcff461541d1c076c4fb4190202b7f3449e152d92e6ea0166ac3b2533fa3f08

| step | command | exit |
|---|---|---|
| restore | `dotnet restore src/Dsr.Architecture.sln` | 0 |
| build | `dotnet build src/Dsr.Architecture.sln -c Release --no-restore -p:TreatWarningsAsErrors=true` | 0 |
| test | `dotnet test src/Dsr.Architecture.sln -c Release --no-build` | 0 |
| changeset | `git ls-files -- src/*.cs` | 0 |
| ieg | `dotnet run -c Release --project tools/Dsr.Ieg -- guard --solution src/Dsr.Architecture.sln --changeset /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-5gj92tph/changeset.txt --report /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-5gj92tph/ieg.json` | 2 |
| qgs | `dotnet run -c Release --project tools/Dsr.Qgs -- gate --mode strict --report /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-5gj92tph/ieg.json --qgs-dir /var/folders/c6/ynl03h31021crlnqyp9_wp140000gp/T/qgs-gate-5gj92tph/qgs --no-persist --json` | 0 |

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
  diagnostics      : sln=4,7s idx=12,5s di=0,3s disc=0,1s map=1,1s total=18,6s
  graph            : nodes=290 edges=662
  tests discovered : files=69 methods=591 asserted=588
```
