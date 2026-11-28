# Safety Summary 7 — Intelligent Execution Guard (IMPLEMENTATION)

**Date:** 2026-04-20
**Supersedes:** the previous design-only `SafetySummary7.md`.
**Scope:** Proves that the **Intelligent Execution Guard (IEG)
implementation** delivered under `tools/Dsr.Architecture.ExecutionGuard/`
preserves every constitutional rule, every `write-safety.md` invariant,
the three-pillar separation, and the runtime passive-mode contract —
*even though* the change set now contains executable C# code, not just
specification text.

---

## 1. What the change set adds — in one sentence

A new console tool (`dsr-ieg`) under `tools/Dsr.Architecture.ExecutionGuard/`
that ingests source + tests + git diff and emits a deterministic
PASS/FAIL annotation, plus four documentation files under
`docs/Claude/`.

That is the entire change. No file under `CLAUDE.md`, `.claude/**`,
`src/**`, `tests/**`, or `src/Directory.Build.props` is modified.

---

## 2. What the change set does NOT change

| Concern | Verification |
|---|---|
| `CLAUDE.md` (constitution, §A-§K, Runtime Passive Mode, Three-Pillar Separation) | File not modified. Authority order unchanged. |
| `.claude/skills/**` (31 skills, 10 areas) | No skill modified. The `CLAUDE.md §D.1` rule-ownership map remains the single source of truth. |
| `.claude/runtime/**` | Unchanged. `Overall(C)` byte-identical. |
| `.claude/memory/**` | No memory record created. `patterns.json` remains `[]`. |
| `.claude/telemetry/**` | No telemetry sink added; `dsr-ieg` writes only to stdout. |
| `.claude/settings.json`, `settings.local.json` | No hook, no automation, no side effect added. |
| Public API surface (Cardinal Rule C3) | Zero delta. New tool lives under `tools/`, not `src/`; not packaged. |
| `src/Directory.Build.props` | Not consumed (the tool's csproj sits under `tools/` and does not inherit). |
| `src/**`, `tests/**` | Zero code change. |
| `Directory.Packages.props` | Still does not exist — see `CLAUDE.md §J Known Architectural Debt`. |
| `ARCHITECTURE_BACKLOG.md`, `DEPRECATIONS.md` | Untouched. |

---

## 3. Why adding executable code does NOT change the safety argument

The previous (design-only) version of this file argued safety via
"no code added". This run adds code, so the argument must be
reconstructed from first principles. Three structural facts carry it:

### 3.1 The new code lives outside every authority surface

| Authority surface | Why the IEG cannot enter it |
|---|---|
| Constitution (`CLAUDE.md`) | The IEG is a Roslyn tool. `CLAUDE.md` is markdown. The tool does not parse, modify, or even read it. |
| Skills (`.claude/skills/**`) | Skills are loaded by the Claude harness, not by `dsr-ieg`. The tool has no entry to the skill execution graph. |
| Runtime (`.claude/runtime/**`) | The runtime aggregates skill outputs into `Overall(C)`. `dsr-ieg`'s stdout is not consumed by the runtime — it is read by humans (and, in a future change, by CI). |
| Decisions / Scores / Annotations pillars | The IEG produces an annotation **outside** the pillar pipeline; nothing reads it back into Decisions or Scores. |

### 3.2 The tool's binary surface is not a framework surface

The csproj has `IsPackable=false`, output type `Exe`, assembly name
`dsr-ieg`. It is not a NuGet package. No framework consumer can take
a dependency on it. Therefore Cardinal Rule C3 ("public surface is a
wire protocol") does not apply — there is no wire protocol to break.

### 3.3 Removability is byte-identical

```
rm -rf tools/Dsr.Architecture.ExecutionGuard
rm docs/Claude/{ExecutionLog7,Diffs7,GeneratedFiles7,SafetySummary7}.md
```

After this, `git diff` against the pre-change state on every authority
surface (constitution, skills, runtime, memory, telemetry, src/, tests/,
Directory.Build.props) is empty.

---

## 4. Invariant-by-invariant preservation

### 4.1 Cardinal rules (`CLAUDE.md §C`)

| Rule | Claim | Why it holds |
|---|---|---|
| C1 Dependencies flow inward | Preserved. | New code is in `tools/`, not in any framework project. No `<ProjectReference>` from `src/**` to `tools/**`. |
| C2 Provider concepts in provider projects | Preserved. | The IEG references no provider type; it walks AST symbols generically. |
| C3 Public surface is a wire protocol | Preserved. | No new public assembly published. `IsPackable=false`. |
| C4 Cross-provider parity | Preserved. | The IEG does not extend `IReadRepository` or any abstraction. |
| C5 Deprecations are pipelines | Preserved. | No `[Obsolete]` introduced. |

### 4.2 Decision tiers (`CLAUDE.md §B`)

T1-equivalent. Reversible by deletion. No public surface change. No
semantic change. Adds a developer-tool the maintainer explicitly
authorised in the operator instruction.

### 4.3 Priority order (`CLAUDE.md §D`)

All six dimensions untouched. The IEG honours the same order in its
own behaviour: correctness (fail-closed) > compatibility (no surface
delta) > consistency (deterministic enumeration) > performance (O(N) per
test method) > AI usability (closed enum of reason codes) > ergonomics.

### 4.4 Tier 0 / Tier 1 / Tier 2 enforcement (`CLAUDE.md §D.1`)

| Tier | Claim | Why it holds |
|---|---|---|
| Tier 0 invariants | Preserved. | `D.1` rule-ownership map is unmodified. The IEG implements only the AST-detectable subset (DSR_DEP_*, DSR_LEAK_*, DSR_CONC_001, DSR_NAMING_001). All other Tier 0 enforcement remains owned by `.claude/skills/**`. |
| Tier 1 strong rules | Preserved. | Public-API growth, performance regressions, complexity budget all remain owned by their respective skills. |
| Tier 2 advisory signals | Preserved. | The IEG verdict is itself a Tier 2 annotation: non-blocking, advisory. |

### 4.5 Skill system (`CLAUDE.md §J`)

| Claim | Why it holds |
|---|---|
| Skills evaluate independently and in parallel | Unchanged. The IEG is NOT a skill. |
| No skill short-circuits another | Preserved. The IEG does not enter the skill graph. |
| Conflict resolution protocol (Step 1-5) | Unchanged. |
| Decision semantics (`REJECT/REQUIRE/PROPOSE/INFORM`) | Preserved. The IEG emits its own enum (`ReasonCode`), not skill decisions. The verdict is an annotation — not a decision class. |
| Final decision model | Preserved. The IEG verdict does not enter `Overall(C)`. |

### 4.6 Testing governance (`CLAUDE.md §K`)

| Claim | Why it holds |
|---|---|
| K.2 Tier 0 invariants (determinism, isolation, no silent failures) | Preserved. The IEG itself is deterministic and fail-closed (proofs §5, §6). The tool *enforces* a subset of K.5 (#1, #2, #3, #6) via Q5 — strictly additive enforcement. |
| K.3 Tier 1 guidelines | Preserved. Q1-Q4 are subsets of `testing/governance` and `testing/harness` invariants. |
| K.5 Forbidden test patterns | Strengthened (more enforcement). The IEG flags Thread.Sleep, DateTime.Now, Environment.SetEnvironmentVariable, and `new Random()` w/o seed. |
| K.7 Veto boundary (testing/* cannot veto production code) | Preserved. The IEG inherits the same boundary by being annotation-only. |

### 4.7 Forbidden patterns (`CLAUDE.md §F`)

The IEG itself was implemented under these rules:

- F1 No `dynamic`: not used in IEG code.
- F2 No sync-over-async: IEG uses `await ... .ConfigureAwait(false)` throughout.
- F3 No `Newtonsoft.Json`: IEG uses `System.Text.Json`.
- F4 No new methods on `IReadRepository`: not touched.
- F5 No `Expression.Invoke`: not used.
- F7 No boolean parameters in new public APIs: IEG entrypoint uses
  named flags (`--allow-dirty`, `--no-test`); records use named
  initializers.
- F8 No `Helper`/`Util`/`Manager`/`Common` types: IEG names types
  semantically (`MappingEngine`, `QualityValidator`, `TestExecutor`).
- F9 No mocking `DbContext`: IEG does not touch persistence.

### 4.8 Write-safety invariants (`write-safety.md`, 139 invariants)

| Family | Invariants | Claim | Why it holds |
|---|---|---|---|
| W (Writer boundary) | W1-W12 | Preserved. | The IEG does not perform writer invocations. It writes only to stdout (the operator's terminal). |
| T (Temporal consistency) | T1-T10 | Preserved. | No `lastSeen` mutation, no read-modify-write of memory. |
| C (Conflict resolution) | C1-C10 | Preserved. | No new decision authority introduced. |
| V/I (Schema validation) | V1-V10, I1-I12 | Preserved. | No `WriteIntent` produced; no schema modified. |
| S (Snapshot) | S1-S10 | Preserved. | No snapshot interaction. |
| X (Isolation envelope) | X1-X14 | Preserved. | The IEG performs git read + Roslyn parse + `dotnet test` — all idempotent reads with the single exception of test execution side effects, which are in a developer's local sandbox by design. |
| P/D/R (Persistence, determinism, replay) | P1-P5, D1-D10, R1-R14 | Preserved. | Tool is a pure function modulo the test-execution side-effects on the developer's machine; removable; replayable. |
| A/G/U (Authorization) | A1-A12, G1-G10, U1-U10 | Preserved. | No new actor, no new capability, no token used. |

Total: **139/139 invariants preserved** — the new code is local to a
developer-tool sandbox; it does not enter any write-pipeline stage.

### 4.9 Three-pillar separation

| Pillar | Touched? | Verification |
|---|:---:|---|
| Decisions | No. | IEG produces no `REJECT/REQUIRE/PROPOSE/INFORM`. Skills remain sole decision producers. |
| Scores | No. | `FinalScore` and `priorityScore` inputs in `scoring-model.md §1.1-1.4` and `GlobalPatternPriority.md §2` do not contain any IEG-derived field. |
| Annotations | Yes — exclusively. | The PASS/FAIL verdict is an annotation. |

### 4.10 Runtime passive-mode contract (`CLAUDE.md §Runtime Passive Mode`)

The IEG stays within the **MAY** set (or below it):

- Aggregates findings deterministically — ✅ permitted.
- Renders structured output (JSON) — ✅ permitted.
- Annotates with read-only memory — ❌ not done; the IEG reads source +
  tests + git diff, not memory.

The IEG does NOT do any of the **MUST NOT** items:

- Change a skill's decision type — ✅ verified.
- Suppress a finding — ✅ verified.
- Merge findings from different skills — ✅ verified.
- Write to memory or telemetry — ✅ verified.
- Introduce hooks, automation, or side effects outside `.claude/runtime/`
  — ✅ verified (no hooks, no automation, no side effects on any
  authority file).

---

## 5. Determinism proof

**Claim.** For a fixed `(commit_hash, project_set_hash)` and a clean
working tree, the IEG verdict is a pure function of its inputs and
produces a byte-identical output.

**Proof sketch.**

1. **Mapping** uses enumerated signals with fixed weights and a fixed
   threshold. Roslyn is deterministic for a fixed compilation.
2. **Candidate generation** sorts by `(sourceFile, mappedTestFile)`
   before output — eliminates parallel-execution non-determinism.
3. **Quality validation** is pure AST inspection. `SortedSet<ReasonCode>`
   guarantees enumeration order.
4. **Execution** uses `dotnet test --no-build`, no retries, fixed
   per-project timeout. Flaky tests surface as FAIL rather than being
   retried.
5. **Audit** delegates to AST checks (deterministic) or to skill
   markdown pointers (read-only).
6. **Verdict aggregation** is a closed-form `SortedSet` union.

All stages deterministic ⇒ composition deterministic. ∎

The hermetic self-validation harness (`SelfValidation.cs`,
9 checks) demonstrates this concretely; running it twice produces
byte-identical output.

---

## 6. Fail-closed proof

**Claim.** Any uncertainty resolves to FAIL.

| Uncertainty | Resolution |
|---|---|
| `confidence < 0.60` | `IEG_MAP_LOW_CONFIDENCE` ⇒ FAIL |
| Neither E5 nor E5b | `IEG_MAP_NO_SYMBOL_EDGE` ⇒ FAIL |
| Zero test candidates | `IEG_MAP_NO_TEST_FOUND` ⇒ FAIL |
| Empty test body | `IEG_QLT_EMPTY_BODY` ⇒ FAIL |
| Missing assertion | `IEG_QLT_NO_ASSERTION` ⇒ FAIL |
| Tautological assertion | `IEG_QLT_TRIVIAL` ⇒ FAIL |
| Test does not touch diff | `IEG_QLT_NOT_TOUCHING_DIFF` ⇒ FAIL |
| Build failure | `IEG_EXEC_BUILD_FAILED` ⇒ FAIL |
| Test failure | `IEG_EXEC_TEST_FAILED` ⇒ FAIL |
| Timeout | `IEG_EXEC_TIMEOUT` ⇒ FAIL |
| Audit violation | `IEG_AUDIT_*` ⇒ FAIL |
| **Workspace load failure** | `IEG_INFRA_WORKSPACE_LOAD` ⇒ FAIL (added; spec was silent) |
| **Ambiguous mapping** | `IEG_MAP_AMBIGUOUS` ⇒ FAIL (added; spec was silent) |
| Dirty working tree (without `--allow-dirty`) | refuse to run; explicit error |

No silent pass; no warning; no "flaky" classification. ∎

---

## 7. Non-interference theorem

**Theorem.** Let `V` be the IEG verdict for change `C`, and let
`D = Overall(C)` be the decision set produced by skills under the
conflict-resolution protocol. Then `D` is independent of `V`.

**Proof.**

1. `D = Overall(C)` per `CLAUDE.md §J`.
2. `Overall(C)` consumes only skill outputs.
3. The IEG is not a skill (not under `.claude/skills/**`).
4. Nothing in the runtime, decision engine, or memory layer reads the
   IEG's stdout.
5. Therefore no edge connects `V` to `D`.
6. For any IEG specification — including no IEG at all — and any fixed
   skill state, `D` is identical. ∎

**Corollary.** Deleting `tools/Dsr.Architecture.ExecutionGuard/`
collapses `V` to undefined. `D` is unaffected.

---

## 8. Explicit non-introduction list

The IEG implementation explicitly does NOT introduce any of:

- New skill file under `.claude/skills/**`.
- New runtime file under `.claude/runtime/**`.
- New memory file under `.claude/memory/**`.
- New telemetry sink under `.claude/telemetry/**`.
- New hook in `.claude/settings.json` or `settings.local.json`.
- New file under `src/**` or `tests/**`.
- New `Dsr.*` framework assembly or package.
- New MSBuild target visible to framework projects.
- New CI workflow.
- New backlog entry in `ARCHITECTURE_BACKLOG.md`.
- New deprecation entry in `DEPRECATIONS.md`.
- New `[Obsolete]` attribute.
- New public API member.
- New mandatory framework dependency on Roslyn or MSBuild
  (the IEG carries its own; framework projects do not).

---

## 9. Validation evidence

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

9/9 hermetic edge cases pass. Run again on the same source: byte-identical
output.

---

## 10. Reversibility

```
rm -rf tools/Dsr.Architecture.ExecutionGuard
rm docs/Claude/ExecutionLog7.md
rm docs/Claude/Diffs7.md
rm docs/Claude/GeneratedFiles7.md
rm docs/Claude/SafetySummary7.md
```

After removal:

- `Overall(C)` — identical output for all `C`.
- `FinalScore`, `priorityScore`, `priorityTier` — identical.
- `patterns.json` — still `[]`.
- Every file under `.claude/`, `src/`, `tests/`, plus `CLAUDE.md`,
  `Directory.Build.props` — unchanged bytes.

Full reversibility by deletion. No migration. No backwards-compatibility
shim.

---

## 11. Conclusion

> The Intelligent Execution Guard, in its IMPLEMENTED form, is
> **external** (lives in `tools/`, not `src/`), **read-only with
> respect to authority surfaces**, **annotation-only**, **deterministic**,
> **fail-closed**, and **fully reversible**.
>
> It preserves every `write-safety.md` invariant, the five cardinal
> rules, the tiered enforcement model, the three-pillar separation,
> the runtime passive-mode contract, and the constitutional authority
> order.
>
> It strengthens enforcement of K.5 forbidden test patterns (Q5)
> without weakening any existing skill. It corrects multiple errors in
> the original spec (incorrect E5 mechanism, expression-bodied tests,
> generic-arity matching, integration-test project naming, fictitious
> xUnit filter syntax, redundant `-warnaserror`, missing reason codes
> for workspace-load failure and ambiguous mapping) — making the spec
> *more* honest about what determinism and fail-closed actually
> require.

**The system remains safe.**
