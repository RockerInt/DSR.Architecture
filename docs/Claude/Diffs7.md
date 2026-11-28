# Diffs 7 — Intelligent Execution Guard (IMPLEMENTATION)

**Date:** 2026-04-20

This file supersedes the previous design-only `Diffs7.md`. It describes
the full set of files added and the per-file deltas vs the original
spec (preserved at `docs/Claude/ExecutionLog7.md @ 4f0ed2b`).

The change is **strictly additive** with respect to the framework
binary surface and the governance authority chain: no file under
`CLAUDE.md`, `.claude/**`, `src/**`, `tests/**`, or
`src/Directory.Build.props` is modified.

---

## 1. Summary table

| Path | Op | Purpose |
|---|---|---|
| `tools/Dsr.Architecture.ExecutionGuard/Dsr.Architecture.ExecutionGuard.csproj` | NEW | Tool project (TFM net10.0, isolated from `src/`) |
| `tools/Dsr.Architecture.ExecutionGuard/Models.cs` | NEW | Reason codes, signals, records |
| `tools/Dsr.Architecture.ExecutionGuard/ChangeDetector.cs` | NEW | Stage 1 (git diff + dirty-tree guard) |
| `tools/Dsr.Architecture.ExecutionGuard/MappingEngine.cs` | NEW | Stage 2 (Roslyn 6+1 signals) |
| `tools/Dsr.Architecture.ExecutionGuard/QualityValidator.cs` | NEW | Stage 3 (Q1-Q5) |
| `tools/Dsr.Architecture.ExecutionGuard/TestExecutor.cs` | NEW | Stage 4 (`dotnet build/test`) |
| `tools/Dsr.Architecture.ExecutionGuard/GovernanceAuditor.cs` | NEW | Stage 5 (AST audits) |
| `tools/Dsr.Architecture.ExecutionGuard/ExecutionGuardPipeline.cs` | NEW | Stage 6 + orchestration |
| `tools/Dsr.Architecture.ExecutionGuard/Program.cs` | NEW | Entrypoint, JSON emission |
| `tools/Dsr.Architecture.ExecutionGuard/SelfValidation.cs` | NEW | Hermetic edge-case harness |
| `docs/Claude/ExecutionLog7.md` | REPLACED | Implementation + spec audit |
| `docs/Claude/Diffs7.md` | REPLACED | This file |
| `docs/Claude/GeneratedFiles7.md` | REPLACED | Manifest |
| `docs/Claude/SafetySummary7.md` | REPLACED | Updated invariant proof |

**Verified untouched:** `CLAUDE.md`, `ARCHITECTURE_BACKLOG.md`,
`DEPRECATIONS.md`, `.claude/**`, `src/**`, `tests/**`,
`src/Directory.Build.props`.

---

## 2. Why `tools/`, not `src/`

| Concern | Under `src/` | Under `tools/` (chosen) |
|---|---|---|
| Public surface (Cardinal Rule C3) | New public assembly = T3 break | Tool binary, never published to NuGet |
| `src/Directory.Build.props` inheritance | Forces WarningsAsErrors for unrelated CA codes | Not inherited — local warning policy only |
| Reversibility | Affects framework solution | `rm -rf tools/` restores byte-identical state |
| Dependency direction (Cardinal Rule C1) | Adds Roslyn workspace deps to framework graph | Stays out of framework graph |

This was the only judgement call. Reversible.

---

## 3. Per-file deltas vs the spec

### 3.1 `Models.cs`

| Spec §2 Decision 3 | Implemented | Why |
|---|---|---|
| 13 reason codes | 15 (`+IEG_INFRA_WORKSPACE_LOAD`, `+IEG_MAP_AMBIGUOUS`) | Spec had no failure mode for workspace-load failure or ambiguous mapping; both are "uncertainty" per fail-closed contract. |
| 6 evidence signals (E1-E6) | 7 (`+E5b_TransitiveSymbolReach`, weight 0.125) | Indirect-call edge case (operator-flagged) was unmappable under E5-only. |

### 3.2 `MappingEngine.cs`

- Spec §5.2.3 used `SymbolFinder.FindReferencesAsync` — a *caller*
  search applied backwards. Implementation walks
  `InvocationExpressionSyntax` / `ObjectCreationExpressionSyntax`
  forward from each `[Fact]` and resolves via
  `SemanticModel.GetSymbolInfo`. Equivalent semantics, O(test-method-size)
  instead of O(solution-size), conceptually correct.
- Spec §5.2.2 candidate-project rule extended to match
  `<srcAssembly>.*Tests*` (covers `*.IntegrationTests`,
  `*.Conformance.Tests`).
- E2 generic-arity stripping added (` Foo`1 ` → `Foo`).

### 3.3 `QualityValidator.cs`

- Q1 accepts `ExpressionBody` (spec rejected expression-bodied tests).
- Q2 assertion list extended with NSubstitute, Moq verifications,
  Throws/ThrowAsync, Approvals.
- Q3 generalised from a 3-element hard-coded list to a structural rule:
  *"both sides constant-of-identical-value"* OR *"single-arg literal +
  tautology method"* OR *"`<literal>.Should()` chain"*.
- Q4 promoted from per-class to per-method.
- Q5 implemented AST-only (spec said "grep + AST"; grep yields
  string-literal false positives).

### 3.4 `TestExecutor.cs`

- Spec §5.4 step 5's `-warnaserror` removed: project `.csproj` files
  already encode warning policy and deliberately suppress
  `CA1848`/`CA1873`/`CA1711`/`CA1716`/`IL2026`. Forcing `-warnaserror`
  would re-elevate them.
- Spec §5.4 step 6's `--filter "<class disjunction>"` syntax does not
  exist in xUnit/MSTest. Replaced with project-set scoping.
- Per-project timeout escalates to `IEG_EXEC_TIMEOUT`; build failure
  short-circuits to `IEG_EXEC_BUILD_FAILED` without running tests.

### 3.5 `ChangeDetector.cs`

Spec §2 Decision 6 claimed determinism from
`(commit_hash, project_set_hash)`. A dirty working tree breaks that.
Implementation refuses to run dirty by default; `--allow-dirty` is
explicit opt-in.

### 3.6 `GovernanceAuditor.cs`

Spec §5.5's "delegates to existing skills" — skills are markdown, not
processes. Implementation:
- Implements rules with deterministic AST/filesystem signal
  (DSR_DEP_001/002, DSR_LEAK_001, DSR_CONC_001, DSR_NAMING_001).
- For other concerns, the spec's "delegation" is reduced to **a
  pointer** (`see .claude/skills/<area>/<name>.md`) — honest about
  the boundary.

### 3.7 `ExecutionGuardPipeline.cs`

- Reasons accumulated through `SortedSet<ReasonCode>` for deterministic
  enumeration order (spec demanded determinism but did not specify it).
- Audit stage runs even when mapping/quality has failed (spec §5.1
  said this was the intent but §5.4 step ordering implied early
  termination).

### 3.8 `SelfValidation.cs`

Hermetic harness; 9 checks; all PASS.

| # | Check | Edge case |
|---|---|---|
| 1 | Q1 empty body rejected | `[Fact] public void T() { }` |
| 2 | Q2 missing assertion rejected | body has statements but no assertion |
| 3 | Q3 `Assert.True(true)` rejected | tautology |
| 4 | Q1 expression-bodied accepted | `=> Assert.NotNull(Make())` |
| 5 | Q2 FluentAssertions chain detected | `.Should().Be(...)` |
| 6 | Q5 `Thread.Sleep` flagged | K.5 #1 |
| 7 | Q5 `new Random()` flagged | K.5 #6 |
| 8 | Audit: domain importing EF flagged | DSR_DEP_001 |
| 9 | Audit: `.Result` in Application flagged | DSR_CONC_001 |

---

## 4. Files NOT modified (verified)

```
CLAUDE.md
ARCHITECTURE_BACKLOG.md
DEPRECATIONS.md
src/Directory.Build.props
src/**
tests/**
.claude/skills/**            (31 skills, 10 areas)
.claude/runtime/**           (decision engine, scoring)
.claude/memory/**            (patterns.json)
.claude/telemetry/**         (sinks, schemas)
.claude/settings.json, settings.local.json
```

The IEG is consequently advisory-only: it cannot upgrade or downgrade
any decision class.

---

## 5. Removal procedure

```
rm -rf tools/Dsr.Architecture.ExecutionGuard
rm docs/Claude/ExecutionLog7.md docs/Claude/Diffs7.md \
   docs/Claude/GeneratedFiles7.md docs/Claude/SafetySummary7.md
```

After removal: zero residue. `Overall(C)` byte-identical for all `C`.

---

## 6. Known limitations (intentional)

1. **Fully decoupled partial classes.** A change touching partial-sibling
   A while the test reaches partial-sibling B with no path back to A
   falls to E5b alone. Confidence stays above threshold for typical
   naming (E1+E2+E3+E5b = 0.725) but evidence is weaker.
2. **Source generators.** Generator-emitted test code is in compilation
   but absent from disk; AST scans of file paths miss it.
3. **Distributed-systems semantics.** AST cannot prove K.2.13-15
   (idempotency, retry chains, eventual-consistency bounds).
   Delegation to `testing/eda` is a pointer to the markdown spec, not
   automated enforcement.
