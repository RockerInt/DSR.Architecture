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

System to build (E2, microservice with reliable messaging): an "Orders" service. Placing an order (aggregate Order) persists it with EF Core on PostgreSQL and, in the same transaction, writes an OrderPlaced integration event to the framework transactional outbox; a dispatcher publishes it to Kafka (NATS is acceptable if Kafka is not workable, say why). A consumer in the same process handles OrderPlaced idempotently (inbox / dedup: delivering the same message twice must have exactly one effect, e.g. one row in a "Shipments" table). Reads of an order by id go through the framework Redis cache. Use the framework packages for outbox, messaging, idempotency and caching wherever they exist. Write integration tests with real PostgreSQL, Kafka and Redis containers that prove: order persisted + event published; duplicate delivery has a single effect; second read is served from cache. Run them.
