You are a .NET developer working in a brand-new repository: your current working directory. Your team has chosen the internal framework "Dsr.Architecture" (NuGet packages named Dsr.Architecture.*) and you must build the system below with it, the way the framework intends, applying Clean Architecture, DDD and CQRS.

What you have (and all you may use):
- The packages, available through ./nuget.config (local feed + nuget.org for third-party packages). Restore populates ../dsr-deep-review-scratch/nuget-cache; you may inspect package contents there.
- Their documentation: ../dsr-deep-review-scratch/consumer/_material/ (REPOSITORY-README.md = the framework repository README; package-docs/<package>/README.md = each package README as shipped; samples/ = the official sample).
- .NET SDK 10 and Docker (use Testcontainers or docker for real infrastructure; remove every container you start before finishing).
Rules: do not read or search any path outside ../dsr-deep-review-scratch/ (in particular never read any source repository of the framework). No web access. Do not ask questions: decide and continue.

Measurement protocol (mandatory, it is how your work is evaluated):
- Save the full output of EVERY `dotnet build` and `dotnet test` you run to logs/NN-build.txt or logs/NN-test.txt (NN = 01, 02, ... in order), e.g. `dotnet build 2>&1 | tee logs/03-build.txt`.
- Keep logs/journal.md: one entry per iteration: what you tried, the error, what you concluded, where you looked in the docs, and whether the docs were wrong, missing or misleading.
- Stop after at most 25 build/test iterations even if not finished.
- Finish with logs/REPORT.md containing: (1) does it build (yes/no), (2) do your tests pass (yes/no, counts), (3) every framework API you tried that did not exist or had a different shape than you expected (name, where you got the idea), (4) places where you had to work around or bypass the framework, and why, (5) where you got stuck, (6) number of iterations, (7) which packages you used, (8) any framework behavior that looked wrong at runtime (exact error/outcome text).

System to build (E3, modular monolith): one ASP.NET Core host with two modules, Ordering and Inventory. Each module has its own domain, application layer and its own EF Core DbContext/schema (PostgreSQL or SQLite), and must not reference the other module's internals. When an order is placed in Ordering, Inventory reserves stock by reacting to an in-process integration event (use the framework's in-process/in-memory messaging if it has one). Use the framework's specifications, Outcome and application pipeline. Add an automated check (test) that fails if one module references another module's internal project/namespace. Write integration tests for: place order -> stock reserved; place order for unknown product -> failure Outcome mapped to an HTTP 4xx. Run them.
