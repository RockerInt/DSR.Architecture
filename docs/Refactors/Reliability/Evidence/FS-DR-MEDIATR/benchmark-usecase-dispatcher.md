# FS-DR-MEDIATR: new use-case dispatcher benchmark and verdict

Evidence for ADR-REL-020 decision 2 and the FS-DR-MEDIATR benchmark criterion. Run on 2026-12-04, immediately after the MediatR 14.0.0 baseline
(`benchmark-mediatr-14-baseline.md`), on the same machine.

Command: `dotnet run -c Release --project benchmarks/Dsr.Architecture.Benchmarks -- --filter '*'` (BenchmarkDotNet defaults, `[MemoryDiagnoser]`).

## Environment

| Field | Value |
|---|---|
| Machine | Apple M1 Pro, 1 CPU, 10 logical and 10 physical cores |
| OS | macOS Tahoe 26.4.1 (25E253) [Darwin 25.4.0] |
| Runtime | .NET 10.0.15 (10.0.15, 10.0.1526.53008), Arm64 RyuJIT armv8.0-a |
| .NET SDK | 10.0.404 (repository `global.json`) |
| BenchmarkDotNet | 0.15.8, Release configuration, default job (not Dry, not short) |
| Commit | working tree on `feat/fs-dr-mediatr` (parent `ed0db43`) |

## Scenario

Same as the baseline: one command and one query through `IUseCaseDispatcher.SendAsync` and the eight default behaviors registered by
`AddDsrApplication`, with the same in-memory seams, the same use-case shapes and one DI scope per Send. Source:
`benchmarks/Dsr.Architecture.Benchmarks/UseCaseDispatchBenchmarks.cs`.

## Result

| Method | Mean | Error | StdDev | Allocated per Send |
|---|---:|---:|---:|---:|
| SendCommand | 1,990.1 ns | 10.45 ns | 9.78 ns | 6,056 B (5.91 KB) |
| SendQuery | 848.2 ns | 15.42 ns | 14.42 ns | 3,712 B (3.63 KB) |

## Comparison against the thresholds

Thresholds (ADR-REL-020 decision 2): mean per Send at most 110% of the MediatR 14.0.0 baseline, and allocated bytes per Send not higher than the baseline.

| Scenario | Baseline mean | New mean | New / baseline | Limit (110%) | Baseline allocated | New allocated | Delta | Result |
|---|---:|---:|---:|---:|---:|---:|---:|---|
| Command | 2,088.1 ns | 1,990.1 ns | 95.3% | 2,296.9 ns | 6,232 B | 6,056 B | -176 B | PASS |
| Query | 929.3 ns | 848.2 ns | 91.3% | 1,022.2 ns | 3,888 B | 3,712 B | -176 B | PASS |

## Verdict: PASS

Both the command and the query are below 110% of the MediatR 14.0.0 mean (95.3% and 91.3%) and allocate fewer bytes per Send (176 B fewer each).
The dispatcher was not tuned for this run. Caveats: a single run on one machine (laptop-class Apple silicon); the baseline project was built with
.NET SDK 11.0.100 and the new one with 10.0.404, on the same 10.0.15 runtime; an earlier full default run, made before this one without the JSON exporter,
gave the same direction (command 2,025.7 ns / 5.91 KB vs 2,054.9 ns / 6.09 KB; query 861.0 ns / 3.63 KB vs 943.9 ns / 3.80 KB).
