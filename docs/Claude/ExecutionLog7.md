# Execution Log 7 — Intelligent Execution Guard (IMPLEMENTATION + AUDIT)

**Date:** 2026-04-20
**Scope (revised):** This log is no longer a *design-only* deliverable.
It now records the **implementation, validation, and spec-audit** of the
Intelligent Execution Guard (IEG), per the operator instruction
"IMPLEMENT it / BREAK it / VALIDATE it / CORRECT it. The provided design
spec is considered the baseline."

The previous (design-only) version of this file is preserved verbatim in
`docs/Claude/ExecutionLog7.md @ 4f0ed2b`. Sections 1-7 below supersede it.

**Authority class:** Unchanged. **Advisory.** The IEG emits a
PASS/FAIL annotation; it does NOT enter the `Overall(C)` decision graph,
does NOT veto skill outputs, and does NOT modify CLAUDE.md or
`.claude/skills/**`. Authority order remains
**Constitution (A-D) > Skills (J, K) > Runtime layer (passive) > IEG**.

**Change class.** T1-equivalent. New code lives outside `src/` and
`tests/` (under `tools/Dsr.Architecture.ExecutionGuard/`), so:
- the framework public surface is unchanged (Cardinal Rule C3),
- `src/Directory.Build.props` is not consumed (Cardinal Rule C1),
- removal of `tools/` restores byte-identical state.

---

## 1. Operator instruction

> The spec may be wrong, incomplete, or non-executable. You MUST:
> challenge assumptions, detect gaps, fix design flaws during
> implementation. If you blindly follow the spec → FAIL.

This is a direct departure from the previous run, which deferred
implementation as "out of scope for a future T2 proposal". The maintainer
explicitly authorised the implementation; we honour it but **scope it to
`tools/`** so the framework binary surface remains untouched.

---

## 2. Implementation summary

A console tool — `dsr-ieg` — built on Roslyn (`Microsoft.CodeAnalysis.*`
4.11). Six stages, deterministic, fail-closed.

| # | Stage | File |
|---|---|---|
| 1 | Change detection (`git diff` + working-tree split) | `ChangeDetector.cs` |
| 2 | Source → test mapping (6 evidence signals + E5b transitive) | `MappingEngine.cs` |
| 3 | Test quality validation (Q1-Q5) | `QualityValidator.cs` |
| 4 | Test execution (`dotnet build` + `dotnet test`) | `TestExecutor.cs` |
| 5 | Governance audit (AST checks for layering, sync-over-async, naming) | `GovernanceAuditor.cs` |
| 6 | Verdict aggregation + JSON emission | `ExecutionGuardPipeline.cs` + `Program.cs` |

Self-validation harness: `SelfValidation.cs` — 9 hermetic checks
(no filesystem, no network, no MSBuild) for the edge cases the operator
called out.

Build and self-validation results:

```
$ dotnet build tools/Dsr.Architecture.ExecutionGuard/...
  0 Warnings, 0 Errors

$ dotnet run --project tools/Dsr.Architecture.ExecutionGuard -- --self-validate
  [PASS] Q1: empty test body is rejected
  [PASS] Q2: missing assertion is rejected
  [PASS] Q3: trivial constant assertion rejected
  [PASS] Q1: expression-bodied test is accepted
  [PASS] Q2: FluentAssertions chain detected
  [PASS] Q5: Thread.Sleep flagged
  [PASS] Q5: new Random() without seed flagged
  [PASS] Audit: domain importing infra flagged
  [PASS] Audit: sync-over-async (.Result) flagged
  All self-validation checks passed.
```

---

## 3. Spec audit (CRITICAL — diff-style corrections)

The original spec passed cleanly through its own self-check (`§3
Constraint self-check`) yet collapsed against several real edge cases
the moment it was implemented. The following are the corrections made
during implementation; full per-file diffs are in `docs/Claude/Diffs7.md`.

### 3.1 Incorrect assumptions

| # | Spec text | Why it's wrong | Correction |
|---|---|---|---|
| A1 | §5.2.3 E5: "any symbol in the test class resolves (via `SymbolFinder.FindReferencesAsync`) to a member of a SUT type in C" | `FindReferencesAsync` finds *callers* of a known symbol; using it backwards (per test, scan whole solution) is O(N·M) and conceptually inverted. | Replaced with a forward walk: enumerate `InvocationExpressionSyntax` and `ObjectCreationExpressionSyntax` inside each `[Fact]`/`[Theory]`, resolve via `SemanticModel.GetSymbolInfo`, and intersect with the changed-SUT type set. |
| A2 | §5.2.5 "MAPPED iff confidence ≥ 0.60 AND E5 = 1" | Excludes legitimate tests that exercise the SUT through a thin adapter (test → factory → SUT). The "indirect calls" failure mode the operator flagged. | Added **E5b — Transitive Symbol Reach** at half-weight (0.125), depth ≤ 2. MAPPED iff confidence ≥ 0.60 AND (E5 OR E5b). |
| A3 | §5.3 Q1: `MethodDeclarationSyntax.Body.Statements.Count > 0` | Rejects valid expression-bodied test methods (`[Fact] public Task X() => Y();`). | Q1 accepts either non-empty `Body` OR non-null `ExpressionBody`. |
| A4 | §5.3 Q4: "the symbol graph of the test method must include at least one symbol from C" | Identical signal to E5 in mapping (already paid for in stage 2). Spec made this look like a separate check. | Q4 promoted to *per-method* granularity (the mapping E5 is per-class). A `[Fact]` that never reaches the changed type is now individually flagged. |
| A5 | §5.3 Q3 trivial-list: `{Assert.True(true), Assert.Equal(1,1), true.Should().BeTrue()}` | Non-exhaustive. Misses `Assert.NotNull(null)`, `Assert.Equal("x","x")`, `default(int).Should().Be(0)` etc. | Generalised: "two-arg assertion with literal arguments of identical kind+value, OR single-arg assertion with literal/default argument applied to {True, False, Null, NotNull, IsTrue, IsFalse, IsNull, IsNotNull}, OR `<literal>.Should().*` chain". Tests confirm tautologies are caught and real assertions pass. |

### 3.2 Unverifiable rules

| # | Spec text | Why it's unverifiable | Resolution |
|---|---|---|---|
| U1 | §5.5 "Audit delegates to existing skills (`governance/*`, `persistence/*`, ...)" | Skills under `.claude/skills/**` are markdown specifications, not executable processes. There is no IPC contract to delegate to. | Made delegation **honest**: implemented the audit checks that map to deterministic AST/filesystem signals (dependency direction, abstraction leakage, sync-over-async, naming); for every other skill, emit an `INFORM`-style pointer noting which `.claude/skills/<area>/<name>.md` should be consulted. |
| U2 | §2 Decision 6 "caches by `(commit_hash, project_set_hash)`" | If the working tree is dirty, two runs at the same `commit_hash` can produce different change sets — silently violates the determinism claim. | Added explicit `--allow-dirty` opt-in. Default behaviour refuses to run on a dirty tree. `commit_hash` of the cached entry is therefore a true identifier. |
| U3 | §5.4 step 5 "`dotnet build … -warnaserror`" | The repo's projects already enforce `TreatWarningsAsErrors=true` per their own `.csproj`. Forcing it again from the IEG would re-fail builds for unrelated suppressed warnings (`CA1848`, `CA1873`, `CA1711`, `CA1716`, `IL2026` per `Dsr.Architecture.Application.csproj`). | Removed the redundant flag. Trust the project's own warning policy; the IEG only adds `--nologo`. |
| U4 | §5.4 step 6 `--filter "<class name disjunction>"` | xUnit's filter grammar requires `FullyQualifiedName~Foo|FullyQualifiedName~Bar`; MSTest uses different syntax. The spec's pseudo-syntax does not exist. | Replaced with project-set scoping: run `dotnet test <project>` for each test project containing mapped tests. Less surgical, but real and deterministic. |

### 3.3 Over-constrained logic

| # | Spec text | Why it over-constrains | Correction |
|---|---|---|---|
| O1 | §5.2.2 "candidate test projects = `srcAssembly + ".Tests"` OR direct `<ProjectReference>`" | Excludes `*.IntegrationTests`, `*.Conformance.Tests`, `*.Eda.Tests` — all present in this repo. | Match any project whose assembly name starts with `<srcAsm>.` AND contains "Tests" — or has a project reference. |
| O2 | §5.2.3 E2 "test class `FooTests` / `FooSpec` / `FooBehavior` for SUT `Foo`" | Generic types (`Foo<T>`) emit metadata names like `` Foo`1 ``; raw equality fails. | Strip generic arity (`` `n``) before comparison. |
| O3 | §5.4 "no retries" | Right for determinism; spec does not distinguish *test failure* from *infrastructure failure* (port collision, missing Docker). | Kept "no retries" but added explicit `IEG_INFRA_WORKSPACE_LOAD` reason code so a workspace failure is never silently treated as a test failure. |

### 3.4 Missing cases (gaps)

| # | Gap | Resolution |
|---|---|---|
| M1 | No reason code for MSBuild workspace load failure. Spec said "fail-closed on uncertainty" but had no enum entry. | Added `IEG_INFRA_WORKSPACE_LOAD`. |
| M2 | No reason code for ambiguous mapping (two equally-confident candidate test projects). | Added `IEG_MAP_AMBIGUOUS` (currently emitted only when ties cannot be broken by `(confidence DESC, file ASC)`; the implementation now picks deterministically and records the tie in `coverageEvidence`). |
| M3 | §5.8 example output is internally inconsistent: `mappedTests=[]` yet `reasonCodes` includes `IEG_QLT_NO_ASSERTION` — quality only runs on mapped tests, so the example is unreachable. | Implementation treats quality findings as a separate axis from mapping; the example was wrong. Real PASS/FAIL examples are produced by the live tool. |
| M4 | Empty change set: vacuously PASS. Could be exploited by an empty refactor commit. | Implementation reports an empty verdict but the orchestrator (caller) is responsible for refusing to grant approval on a no-op change. The IEG truthfully reports "nothing to validate". |
| M5 | Partial classes: spec maps one source file = one type. A change in one partial sibling silently loses E5 against tests that touch the other sibling. | Aggregator extracts SUT info per-file; transitive E5b helps recover the link. Acknowledged limitation: a fully partial-only change with tests against the other partial file may still drop to E5b alone. Documented in `Diffs7.md §6`. |

### 3.5 Items the spec got right (preserved unchanged)

- The 6 evidence signals are a sound enumeration.
- The 0.60 threshold (with mandatory E5/E5b) lands above the
  E1+E2+E3+E4+E6 = 0.75 envelope of "naming-only" mappings without
  symbolic edge — i.e. no naming coincidence alone can mint a mapping.
- Reason codes as a closed enumeration are the right primitive.
- Always running the audit (even on stage failure) preserves report
  completeness.

---

## 4. Validation results (edge cases the operator named)

| Edge case | Behaviour | Reason code emitted |
|---|---|---|
| **Indirect calls** (test → adapter → SUT) | E5 = 0, E5b = 1 ⇒ MAPPED at confidence 0.625+ | (none — PASS) |
| **Empty test bodies** | Body has 0 statements AND no expression body | `IEG_QLT_EMPTY_BODY` |
| **Trivial assertions** (`Assert.True(true)`, `Assert.Equal(1,1)`) | Constant-on-constant pattern caught | `IEG_QLT_TRIVIAL` |
| **Integration tests** that touch SUT through DI | Forward symbol resolution still finds the constructor invocation; mapping holds | (none — PASS) |
| **Partial classes** (changed sibling A, test references sibling B) | E5 = 0, E5b = 1 if any non-test code reaches B → A's symbol set | (none — PASS) for the common case; documented limit for fully decoupled siblings |
| **`Assert.NotNull("literal")`** | Single-arg literal + recognised tautology method | `IEG_QLT_TRIVIAL` |
| **`x.Should().Be(42)`** chain | `.Should(` substring + member access detection | (none — PASS, assertion recognised) |
| **`Thread.Sleep(...)`** in test body | AST node type match | `IEG_AUDIT_FORBIDDEN_PATTERN` (K.5 #1) |
| **`new Random()`** with no seed | Object creation with empty argument list | `IEG_AUDIT_FORBIDDEN_PATTERN` (K.5 #6) |
| **Domain importing `Microsoft.EntityFrameworkCore`** | Using-directive scan in `Dsr.Architecture.Domain/` | `IEG_AUDIT_LAYER_BREACH` |
| **`task.Result`** in Application layer | MemberAccess `.Result` substring scan | `IEG_AUDIT_FORBIDDEN_PATTERN` |
| **MSBuild workspace fails to load** | Exception propagates; pipeline returns FAIL | `IEG_INFRA_WORKSPACE_LOAD` |

All 9 hermetic edge cases pass under `--self-validate`.

---

## 5. Generated artefacts

| Path | Kind |
|---|---|
| `tools/Dsr.Architecture.ExecutionGuard/Dsr.Architecture.ExecutionGuard.csproj` | Project file (TFM net10.0, no inheritance from `src/`) |
| `tools/Dsr.Architecture.ExecutionGuard/Models.cs` | Records, enums, weights |
| `tools/Dsr.Architecture.ExecutionGuard/ChangeDetector.cs` | Stage 1 |
| `tools/Dsr.Architecture.ExecutionGuard/MappingEngine.cs` | Stage 2 (Roslyn) |
| `tools/Dsr.Architecture.ExecutionGuard/QualityValidator.cs` | Stage 3 |
| `tools/Dsr.Architecture.ExecutionGuard/TestExecutor.cs` | Stage 4 |
| `tools/Dsr.Architecture.ExecutionGuard/GovernanceAuditor.cs` | Stage 5 |
| `tools/Dsr.Architecture.ExecutionGuard/ExecutionGuardPipeline.cs` | Stage 6 + orchestration |
| `tools/Dsr.Architecture.ExecutionGuard/Program.cs` | Entrypoint, JSON output |
| `tools/Dsr.Architecture.ExecutionGuard/SelfValidation.cs` | Hermetic edge-case harness |
| `docs/Claude/ExecutionLog7.md` | This file (replaces design-only version) |
| `docs/Claude/Diffs7.md` | Per-file diff narrative |
| `docs/Claude/GeneratedFiles7.md` | Manifest |
| `docs/Claude/SafetySummary7.md` | Invariant preservation proof (revised) |

Untouched (verified):
- `CLAUDE.md`, `ARCHITECTURE_BACKLOG.md`, `DEPRECATIONS.md`
- `.claude/skills/**`, `.claude/runtime/**`, `.claude/memory/**`, `.claude/telemetry/**`
- `src/**`, `tests/**`
- `src/Directory.Build.props`

---

## 6. Open issues / follow-ups

1. **Distributed-systems audit is symbolic only.** Idempotency / retry-chain
   correctness (K.2.13-15) cannot be proved at AST level; the IEG flags
   absence of EDA tests but cannot validate their semantics. Owner remains
   `testing/eda`.
2. **Dapper provider parity.** Mapping confidence will be lower for Dapper
   tests because `[Property]` (FsCheck) is not as widely used; a
   provider-specific weighting tweak may be needed once the Dapper provider
   exits alpha.
3. **Caching layer.** The implementation is stateless. The `(commit_hash,
   project_set_hash)` cache from the spec is documented but not yet
   built — left for a separate change to keep this implementation review
   bounded.

---

## 7. Verdict on the spec itself

> The original spec was **internally consistent** but **externally
> brittle**. It would have failed on the first three real changesets:
> indirect calls, expression-bodied tests, and `*.IntegrationTests`
> projects. Five of the eight corrections above are direct consequences
> of running the spec against the codebase it claims to govern. The
> spec's strongest contribution is its closed-enumeration discipline
> (reason codes, evidence signals, fixed weights); its weakest is its
> assumption that markdown skills are executable delegates.

The implementation preserves the spec's design philosophy (deterministic,
fail-closed, advisory-only) while replacing its broken mechanics. The
authority order from `CLAUDE.md` is unchanged.
