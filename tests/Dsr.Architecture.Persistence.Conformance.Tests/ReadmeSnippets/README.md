# README registration snippets (FS-REL-02a)

The persistence package READMEs show registration code. That code is verified, not trusted
(`CLAUDE.md` §R.4): every marked snippet is compiled verbatim and executed by
`ReadmeSnippetTests.cs` in the required "Run Persistence Conformance Tests" step
(filter `KnownDefect!~REL-`).

This is framework verification, not consumer guidance.

## Marker

Put the line `<!-- dsr:registration-snippet -->` directly before a ` ```csharp ` fence (no blank line between them).

- A marker not directly followed by a csharp fence fails.
- An unmarked csharp block that contains `services.Add` fails, so a registration snippet cannot escape the check.
- Usage blocks (constructors, handlers) stay unmarked and must not contain `services.Add`.

## Snippet contract

A snippet is a list of statements, not a program. It is wrapped verbatim in
`static void Register(IServiceCollection services, string connectionString)` and may use only:

- the parameters `services` and `connectionString`
- the fixed using list: `System`, `System.Collections.Generic`, `System.Linq`, `System.Threading.Tasks`,
  `Microsoft.Extensions.DependencyInjection`, plus per provider:
  EF `Microsoft.EntityFrameworkCore` and `Dsr.Architecture.Infrastructure.Persistence.EntityFramework`;
  Mongo `MongoDB.Bson` and `Dsr.Architecture.Infrastructure.Persistence.Mongo`;
  Dapper `Dsr.Architecture.Infrastructure.Persistence.Dapper`
- the canonical sample set below

Any other consumer type fails compilation (CS0246). Any obsolete API use (CS0612, CS0618, CS0619) fails.

## Canonical sample set

The samples are C# source in `Infrastructure/ReadmeSnippets/ReadmeSampleSources.cs`, compiled together with each snippet.
They are never test-assembly types.

| Provider | Samples |
|----------|---------|
| EF | `AppDbContext`, `ReportingDbContext` (`DbContext` with a `DbContextOptions<T>` constructor), `Order`, `Report` (`AggregateRoot<Guid>`) |
| Mongo | `AppDbContext` (`MongoDbContext`, `IOptions<MongoDbContextOptions>` constructor), `Order` (`MongoEntity`, `ObjectId`) |
| Dapper | `AppDbContext` (`SqlServerDapperDbContext(string)`), `Order` (`DapperEntity<Guid>`) |

Parts b/c/d extend the set only through their own spec.

## Execution

1. Compile (Roslyn) against framework, BCL and provider assemblies, never the test assembly.
2. Run `Register` on a fresh `ServiceCollection().AddLogging()` baseline (the documented baseline).
3. Build with `ValidateOnBuild = true` and `ValidateScopes = true`.
4. Resolve, in a scope, every closed service the snippet registered. The non-public owner index descriptor is excluded as non-contract.

No I/O: the connection strings point to a closed local port (`127.0.0.1:1`), so no connection can be opened.
The Mongo client monitor may attempt a refused connect in the background; nothing is awaited on it.

## Scanned READMEs and expected snippet counts

| README | Marked snippets |
|--------|-----------------|
| `src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/README.md` | 4 |
| `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/README.md` | 1 |
| `src/Dsr.Architecture.Infrastructure.Persistence.Dapper/README.md` | 1 |
| `src/Dsr.Architecture.Persistence.Abstractions/README.md` | 0 |

The Abstractions README is scanned by the guard only: it documents `RepositoryRegistration<TId,TAggregate>` without a registration snippet.

## Adding a package README

Add a marker and snippet, add its row to the table above, extend the provider list in
`Infrastructure/ReadmeSnippets/ReadmeSampleSources.cs` and the data in `ReadmeSnippetTests.cs`.
