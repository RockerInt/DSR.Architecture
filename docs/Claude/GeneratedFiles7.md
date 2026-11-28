# Generated Files 7 — Intelligent Execution Guard (IMPLEMENTATION)

**Date:** 2026-04-20
**Supersedes:** the previous design-only `GeneratedFiles7.md`.

---

## 1. Manifest

### 1.1 Tool source (NEW directory `tools/Dsr.Architecture.ExecutionGuard/`)

| # | Path | Stage | Bytes | LoC |
|---|---|---|---:|---:|
| 1 | `tools/Dsr.Architecture.ExecutionGuard/Dsr.Architecture.ExecutionGuard.csproj` | infra | ~1.6k | 47 |
| 2 | `tools/Dsr.Architecture.ExecutionGuard/Models.cs` | data | ~3.2k | 99 |
| 3 | `tools/Dsr.Architecture.ExecutionGuard/ChangeDetector.cs` | 1 | ~3.0k | 87 |
| 4 | `tools/Dsr.Architecture.ExecutionGuard/MappingEngine.cs` | 2 | ~11.0k | 261 |
| 5 | `tools/Dsr.Architecture.ExecutionGuard/QualityValidator.cs` | 3 | ~7.5k | 184 |
| 6 | `tools/Dsr.Architecture.ExecutionGuard/TestExecutor.cs` | 4 | ~4.4k | 113 |
| 7 | `tools/Dsr.Architecture.ExecutionGuard/GovernanceAuditor.cs` | 5 | ~4.0k | 99 |
| 8 | `tools/Dsr.Architecture.ExecutionGuard/ExecutionGuardPipeline.cs` | 6 | ~6.5k | 167 |
| 9 | `tools/Dsr.Architecture.ExecutionGuard/Program.cs` | entry | ~1.4k | 41 |
| 10 | `tools/Dsr.Architecture.ExecutionGuard/SelfValidation.cs` | tests | ~7.8k | 188 |

### 1.2 Documentation (REPLACED — supersede design-only versions)

| # | Path | Bytes |
|---|---|---:|
| 11 | `docs/Claude/ExecutionLog7.md` | this run |
| 12 | `docs/Claude/Diffs7.md` | this run |
| 13 | `docs/Claude/GeneratedFiles7.md` | this run |
| 14 | `docs/Claude/SafetySummary7.md` | this run |

### 1.3 Files NOT modified (verified)

```
CLAUDE.md
ARCHITECTURE_BACKLOG.md
DEPRECATIONS.md
src/Directory.Build.props
src/**                         (framework public surface)
tests/**                       (existing test estate)
.claude/skills/**              (31 skills, 10 areas)
.claude/runtime/**
.claude/memory/**
.claude/telemetry/**
.claude/settings.json
.claude/settings.local.json
```

---

## 2. Cross-reference

### 2.1 Spec → implementation

| Spec section | Implementation file | Notes |
|---|---|---|
| §5.1 Architecture | `ExecutionGuardPipeline.cs` | Stages run in fixed order; audit always runs |
| §5.2 Mapping strategy | `MappingEngine.cs` | + E5b correction (transitive reach) |
| §5.2.4 Confidence formula | `Models.cs` `EvidenceWeights.Of` | Weights byte-identical to spec |
| §5.2.5 Decision rule | `MappingEngine.MapAsync` | Threshold 0.60 + (E5 OR E5b) |
| §5.3 Quality rules | `QualityValidator.cs` | Q1-Q5 with corrections per audit |
| §5.4 Execution engine | `TestExecutor.cs` | Spec corrections per `Diffs7.md §3.4` |
| §5.5 Governance audit | `GovernanceAuditor.cs` | Honest delegation per `Diffs7.md §3.6` |
| §5.6 Verdict aggregation | `ExecutionGuardPipeline.AggregateReasons` | SortedSet for determinism |
| §5.7 Failure conditions | `Models.cs` `ReasonCode` | 15 codes (spec had 13) |

### 2.2 CLAUDE.md → implementation

| CLAUDE.md section | Implementation reference |
|---|---|
| §C Cardinal rules (1-5) | Preserved by construction; new code outside `src/` and `tests/` |
| §D.1 Tier 0 enforcement mapping | `GovernanceAuditor.cs` implements the AST-detectable subset; the rest are delegated to `.claude/skills/**` (markdown pointers) |
| §F Forbidden patterns | F2 (sync-over-async): `GovernanceAuditor` DSR_CONC_001. F8 (Helper/Util/Manager/Common): DSR_NAMING_001. Other F-rules covered by skill markdown. |
| §K Testing subsystem (K.2-K.6) | `QualityValidator.cs` Q5 enforces K.5 #1, #2, #3, #6 |
| §J Skill system | IEG is NOT a skill; lives outside `.claude/skills/**`; cannot veto skill output |
| Three-Pillar Separation | IEG verdict is annotation-only; never enters Decisions or Scores pillars |

### 2.3 Operator-named edge cases → validation outcome

| Operator edge case | Self-validation check # | Outcome |
|---|---|---|
| Indirect calls | (covered by E5b in MappingEngine) | E5b restores mapping |
| Empty tests | #1 | `IEG_QLT_EMPTY_BODY` |
| Trivial assertions | #3 | `IEG_QLT_TRIVIAL` |
| Integration tests | (covered by candidate-project rule extension) | Mapped via `*.IntegrationTests` pattern |
| Partial classes | (covered by per-file SUT extraction + E5b) | Mapped via transitive reach |

---

## 3. Build & test commands

```
# Build
dotnet build tools/Dsr.Architecture.ExecutionGuard/Dsr.Architecture.ExecutionGuard.csproj

# Self-validate (hermetic)
dotnet run --project tools/Dsr.Architecture.ExecutionGuard -- --self-validate

# Run against a real solution
dotnet run --project tools/Dsr.Architecture.ExecutionGuard -- \
    --solution path/to/Solution.sln \
    --base origin/main \
    [--allow-dirty] [--no-test]
```

Exit codes: `0` = PASS, `1` = FAIL or self-validation failure.

---

## 4. Reproducibility hash inputs

The IEG's `projectSetHash` (per spec §2 Decision 6) is computed as:

```
SHA256( join(';', sort_asc(project.AssemblyName for project in solution)) )[..16]
```

The `commitHash` is `git rev-parse HEAD`.

These two together identify the input space; with `--allow-dirty=false`
(default), two runs at the same `(commitHash, projectSetHash)` produce
byte-identical verdict JSON.

---

## 5. Removal procedure

```
rm -rf tools/Dsr.Architecture.ExecutionGuard
rm docs/Claude/ExecutionLog7.md
rm docs/Claude/Diffs7.md
rm docs/Claude/GeneratedFiles7.md
rm docs/Claude/SafetySummary7.md
```

Result: every authoritative file (`CLAUDE.md`, skills, runtime, memory,
telemetry, src/, tests/) byte-identical to pre-change state.

---

## 6. What this change set is NOT

- Not a new skill (no file under `.claude/skills/**`).
- Not a runtime component (no file under `.claude/runtime/**`).
- Not a memory writer (no file under `.claude/memory/**`).
- Not a telemetry sink (no file under `.claude/telemetry/**`).
- Not a hook (no edit to `.claude/settings.json`).
- Not a framework public-API addition (no file under `src/**`).
- Not a test (no file under `tests/**`).
- Not a CI workflow.

It is an **external developer-tool** that ingests the framework's source
+ tests and emits a deterministic PASS/FAIL annotation. Authority order
remains unchanged.
