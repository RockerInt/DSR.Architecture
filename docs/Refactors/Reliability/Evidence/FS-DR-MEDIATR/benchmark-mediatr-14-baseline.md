# FS-DR-MEDIATR: MediatR 14.0.0 baseline (local, outside the repository)

Evidence for ADR-REL-020 decision 2. Run on 2026-12-04. This run cannot be reproduced from the tree: the committed benchmark project has no MediatR
reference, and no CI job restores MediatR. The baseline project was a throwaway BenchmarkDotNet project kept outside the repository (never committed),
referencing a git worktree of the parent commit.

## Environment

| Field | Value |
|---|---|
| Machine | Apple M1 Pro, 1 CPU, 10 logical and 10 physical cores |
| OS | macOS Tahoe 26.4.1 (25E253) [Darwin 25.4.0] |
| Runtime | .NET 10.0.15 (10.0.15, 10.0.1526.53008), Arm64 RyuJIT armv8.0-a |
| .NET SDK that built the baseline project | 11.0.100 (the project lives outside the repository, so `global.json` did not apply; the runtime is the same 10.0.15 as the new-dispatcher run, which used SDK 10.0.404) |
| BenchmarkDotNet | 0.15.8, Release configuration, default job (not Dry, not short), `[MemoryDiagnoser]` |
| Commit | parent `ed0db43e8f15a57d783dbb3d8c19ab4f1ab160aa` (main), Application project at 2.0.0 on MediatR 14.0.0 |
| Run order | baseline first, then the new dispatcher (`benchmark-usecase-dispatcher.md`), back to back on the same machine |

## Scenario

One command and one query, each sent through MediatR 14.0.0 (`IMediator.Send`) and the eight default behaviors that `AddDsrApplication` registers
(Validation, Authorization, Logging, Metrics, ExceptionHandling, Idempotency, Transaction, DomainEventDispatch), with in-memory seams: a no-op
`IUseCaseMetrics`, an always-owner `IIdempotencyStore`, an inline `ITransactionalUnitOfWork`, an in-memory `IDomainEventCollector`, a no-op
`IDomainEventDispatcher`, allow-all authorizers, empty FluentValidation validators and `AddLogging()` with no providers. The command is an
`ICommand<Outcome<string>>, IIdempotentCommand` whose handler collects one domain event; the query is an `IQuery<Outcome<string>>`. Each Send creates
its own DI scope and resolves the mediator from it. Both use cases and the seams are identical to
`benchmarks/Dsr.Architecture.Benchmarks/UseCaseDispatchBenchmarks.cs`, except that handlers implement `IRequestHandler<,>` (`Handle`) and the
send goes through `IMediator.Send`.

## Result

| Method | Mean | Error | StdDev | Allocated per Send |
|---|---:|---:|---:|---:|
| SendCommand | 2,088.1 ns | 9.21 ns | 8.17 ns | 6,232 B (6.09 KB) |
| SendQuery | 929.3 ns | 17.82 ns | 15.80 ns | 3,888 B (3.80 KB) |
