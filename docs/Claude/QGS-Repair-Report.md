# QGS Repair Report

Date: 2026-11-27 · Branch: `ClaudeRefactor` @ `269a8fd` · Phase 1 (read-only)

All QGS runs used **scratch copies** of `.qgs/` (`--qgs-dir`) and wrote the IEG report to the
scratchpad (`--report`). `git status --porcelain` was empty before and after every run. No tracked
file was written.

---

## 0. Summary

1. The gate fails on committed data: `gate --mode non-strict` returns **FAIL, exit 2, "42 new genuine failure(s)"**. A PR to `main` would fail CI.
2. The 42 failures are exactly the ones the baseline recorded as *suppressed*. When the four suppressions expired, those failures stopped matching any rule. They are not in `baseline.failures.genuine`, so they now count as "new" (22 NO_MAPPING_FOUND and 20 NO_TEST_PROJECT).
3. Expiry is only the visible symptom. The suppressions are not the main problem. Two bugs sit underneath:
   - **(a)** The CI step that should run IEG (the test-mapping tool, `tools/Dsr.Ieg`) is a silent no-op, so CI always gates the stale April report.
   - **(b)** The baseline and the report store **absolute paths** from an old checkout location (`/Users/…/Documents/Code/…`). A fresh IEG report therefore never matches the baseline: 59 "new" failures, and tier regressions become undetectable.
4. Suppressions:
   - Two are dead: the two NO_MAPPING_FOUND rules have 0 hits in today's tree.
   - Two cover real, still-present debt: Dapper (5 files) and Kafka (6 files).
5. Gate 5 can use the real tool only after (a) and (b) are fixed, a distinct exit code is added for configuration errors, and a no-write mode is added for the gate. A design is in §4.

---

## 1. Tool behaviour (`tools/Dsr.Qgs`, 2.7k LOC; tests `tests/Dsr.Qgs.Tests`: 22/22 pass)

### Commands

| Command | Purpose | Writes | Exit |
|---|---|---|---|
| `gate --mode strict\|non-strict [--json]` | Compares the IEG report with the baseline | **appends `.qgs/trend.jsonl`** and **rewrites `.qgs/reports/gate.json`** (both tracked) | 0 for PASS and WARN; 2 for FAIL **and also for any configuration error** |
| `pr [--base <ref>] [--head] [--output] [--json]` | Impact-weighted PR score | `.qgs/reports/pr.json` and `pr.md` (tracked) | always 0 |
| `baseline create [--force]` / `update [--force]` / `diff [--json]` / `show` | Baseline lifecycle. `update` has an anti-drift guard (`BaselineDriftRule`); `create --force` bypasses it | `baseline.json`, `baseline.meta.json` | 0 / 2 |
| `dashboard [--output-dir]` | Trend dashboard | `reports/dashboard.{json,md}` | 0 |
| `debt top\|rank --n N [--json]` | Debt ranking (90-day git churn) | `reports/debt.json` | 0 |
| `suppress list\|audit\|add\|remove` | Suppression registry | `suppressions.json` (add/remove) | 0 / 2 |

**Global options:**
- `--report <path>`: the IEG report, default `docs/Claude/IEGv2-report.json`.
- `--qgs-dir <dir>`: default `.qgs`.
- `--repo-root <dir>`.

### Gate rules

`GateEvaluator` decides from `RegressionDetector`:

| Mode | FAIL on | WARN on |
|---|---|---|
| Strict | new NONE, tier downgrade, new genuine failure | environmental (suppressed) failures |
| Non-strict | new genuine failure only | new NONE, tier downgrades, environmental failures |

### Inputs

- The IEG report: `details[]` holds `{source, tier, confidence, tests, signals}` and `failures[]` holds `{source, kind, detail}`.
- `.qgs/baseline.json`, schema v1:
  - `sha`, `capturedAt`, `counts`.
  - `tiers{path→tier}` and `confidence{path→n}`.
  - `failures.genuine[]` and `failures.suppressed[]`.
- `.qgs/baseline.meta.json`, which holds the anti-drift reference score.

### Suppressions (`.qgs/suppressions.json`, schema v1)

- Schema: `{id, kind, sourcePattern (glob), detailPattern (regex), reason, createdAt, expiresAt, createdBy}`.
- A rule matches only if all of these hold:
  - it is not expired: `expiresAt > SystemClock.UtcNow`;
  - its `kind` equals the failure's `kind` exactly;
  - the glob matches the path, or its `/src/…` or `/tests/…` tail, or the file name;
  - the regex matches the failure's `detail`.
- Expired rules are skipped silently. Only `suppress audit` and `suppress list` report them.
- There is no warning before expiry, except `suppress audit`, which flags rules expiring within 30 days.
- Regressions are keyed by `(source, kind)` against `baseline.failures.genuine` only. When a rule expires, a failure the baseline holds under `suppressed` therefore always comes back as a *new genuine* failure.

### Side effects and run time

- **Network:**
  - QGS makes no network calls; it only runs local `git` (current SHA, diffs, churn).
  - IEG loads the solution through MSBuild. Its log contains NuGet vulnerability-audit messages (NU1903-style), so I infer it may contact NuGet.
- **Run time:**
  - `qgs gate`: 0.6–1.6 s.
  - `dsr-ieg guard` over the full `src/` tree (417 files): about 20 s.
  - `dotnet build` of the tool: about 3 s.
- **Caches:** none, apart from `bin/` and `obj/`, which are gitignored.
- **Tracked-file writes:**
  - every `gate` run appends to `trend.jsonl` and rewrites `gate.json`;
  - `pr`, `dashboard` and `debt` also write tracked files.
  - Running the gate against the real `.qgs/` therefore dirties the tree.

### Determinism

- I ran the gate twice on the same tree, each run against a fresh copy of `.qgs`:
  - identical stdout;
  - identical exit code (2);
  - identical `gate.json` (`jq -S`).
- `trend.jsonl` differs by timestamp, by design.
- **The gate is time-dependent:** `SystemClock` decides suppression expiry. The same tree can flip from PASS to FAIL just because the date changed, which is exactly what happened here. There is no `--now` option to pin the clock.

### Machine-readable output

- `gate --json` prints, and `reports/gate.json` always contains: `{outcome: PASS|WARN|FAIL, mode, reasons[], counts{high,medium,low,none,failures}, regressions{newNone[], downgrades[], newGenuineFailures[], newEnvironmentalFailures[]}}`.
- That JSON is stable enough for a pipeline to parse.
- Missing pieces:
  - **a distinct exit code for configuration errors**: today FAIL and "baseline missing" are both exit 2;
  - **a no-write mode**, or the convention of always passing a scratch `--qgs-dir`;
  - the report SHA, which is `null` in the current IEG report, so `gate.json` cannot be tied to a commit.

---

## 2. Failure reproduction

CI (`.github/workflows/qgs.yml`) runs on PRs to `main` (non-strict) and on pushes to `main` (strict).

| Step | Command | Result here |
|---|---|---|
| Run IEG v2 | `dotnet run -c Release --project tools/Dsr.Ieg -- \|\| true` then `test -f docs/Claude/IEGv2-report.json` | **No-op.** IEG needs `guard --solution … --changeset\|--base …`. With no arguments it prints help and exits 1, which `\|\| true` swallows. Its default output path is `ieg-report.json` anyway. `test -f` passes only because the April report is committed. |
| Gate | `dotnet run --no-build -c Release --project tools/Dsr.Qgs -- gate --mode non-strict` | see below |

**Gate on committed data:**

```
$ dotnet run --no-build -c Release --project tools/Dsr.Qgs -- gate --mode non-strict --qgs-dir <scratch copy>
qgs gate (NonStrict) → FAIL
  FAIL: 42 new genuine failure(s)
exit=2
```

Strict mode gives the same result: `FAIL: 42 new genuine failure(s)`, exit 2.

- Breakdown: 22 `NO_MAPPING_FOUND "source file not found on disk"` and 20 `NO_TEST_PROJECT`, made up of 14 Kafka and 6 Dapper.
- `suppress audit` shows all 4 rules `[expired]` with `hits=0`.
- The trend history confirms the change: April runs were WARN, today's run is FAIL.

**Would CI fail on this branch?** QGS does not run on pushes to `ClaudeRefactor`. **Any PR from it to `main` would fail the QGS job, and so would the next push to `main`.** The "refresh baseline on green main" step never runs while the strict gate fails, so CI cannot repair itself.

**Gate on a fresh IEG report.** I ran `guard --solution src/Dsr.Architecture.sln --changeset <all tracked src/*.cs> --report <scratch>`:

```
IEG: HIGH=42 MEDIUM=90 LOW=115 NONE=111, failures 59 (all NO_TEST_PROJECT, 0 NO_MAPPING_FOUND)
qgs gate (NonStrict) → FAIL
  FAIL: 59 new genuine failure(s)        exit=2
```

- All 59 count as "new" because the report paths are `/Users/jjimenez/Code/DSR.Architecture/...` while the baseline keys are `/Users/jjimenez/Documents/Code/DSR.Architecture/...`.
- For the same reason `newNone` and `downgrades` are always 0: the tier lookup never hits. **With a fresh report the strict gate is blind to tier regressions.**
- On a GitHub runner, where paths are `/home/runner/work/...`, the same mismatch would occur.

IEG also logged MSBuild "warning as error" workspace-load diagnostics:
- `Persistence.Dapper.csproj`: `SQLitePCLRaw.lib.e_sqlite3 2.1.11` and `System.Security.Cryptography.Pkcs 9.0.4` have known vulnerabilities.
- `Persistence.Mongo.csproj`: `SharpCompress 0.30.1` and `Snappier 1.0.0` have known vulnerabilities.
- `Dsr.Architecture.Result.csproj`: `BannedApiAnalyzers 3.11.0` was not found and `4.14.0` was resolved instead.

These diagnostics do not create IEG failures, but they may degrade the mapping of those projects.

---

## 3. Expired suppressions

The baseline has 49 genuine failures (all NO_TEST_PROJECT) and 42 suppressed ones. Every rule was added in `d5bddab` (2026-04-21, jonathan-jimenez, "Add recommendation engine and dashboard builder…"). That same commit also deleted the V1 `Dsr.Architecture.Result` files and committed the IEG report.

| # (id …) | Rule (kind / source / detail) | Origin and stated reason | Expired | Hits: committed report → today | Underlying issue today | Status | Options (trade-offs) |
|---|---|---|---|---|---|---|---|
| **…010** | `NO_MAPPING_FOUND` / `**/*.cs` / `^source file not found on disk$` | `qgs-bootstrap-v1.1`, d5bddab. "dangling/deleted source after refactor or rename" | 2026-07-20 | **22 → 0** | The 22 paths are the V1 Result, Application/ErrorHandling and DSR0003 files deleted in d5bddab, which the stale changeset still listed. All 22 are absent from disk and a fresh IEG run reports none of them. | **FIXED** (dead) | **Remove:** the failures disappear once the IEG report is regenerated; a future dangling path then surfaces as a real failure, which is the honest signal. **Renew:** keeps a net for refactor churn, at the cost of permanently hiding a class of mapping bugs. |
| **…011** | `NO_MAPPING_FOUND` / `**/*.cs` / `^(NU\d{4}\|MSB\d{4})( \|:\|$)` | `qgs-bootstrap-v1.1`, d5bddab. "NuGet/MSBuild restore-time environmental flake" | 2026-07-20 | **0 → 0** | It never matched. IEG reports NuGet/MSBuild problems as workspace diagnostics, not as `failures[]` with an NU or MSB detail. | **FIXED** (dead since creation) | **Remove:** no behaviour change. **Renew:** harmless but misleading; it suggests flakes are handled when they are not. |
| **…002** | `NO_TEST_PROJECT` / `src/…Persistence.Dapper/**/*.cs` / `.*` | `qgs-bootstrap`, d5bddab. "Dapper alpha, parity gap tracked in ARCHITECTURE_BACKLOG.md" | 2026-10-20 | **6 → 5** | `Persistence.Conformance.Tests`, which is in the solution, references the Dapper project, and 17 Dapper files map LOW. 5 files still report NO_TEST_PROJECT: `DapperEntity`, `DapperErrorTranslator`, `ExpressionToSqlConverter`, `SqlStatementBuilder`, `TableNameResolver`. A project-level message on 5 of 25 files is odd, and IEG logs a workspace-load error for `Dapper.csproj`, so part of this may be an IEG artefact. | **REAL** (partial; possible IEG false positive on some files) | **Fix the code:** tests for the 5 files, or fix the Dapper package warnings, run as a **FeatureSpec** (touches `tests/` and possibly `src/*.csproj`). **Remove:** after a baseline regeneration the 5 become known baseline debt and stop failing, but they also lose the expiry pressure. **Renew** (e.g. 2027-02-28), with a new reason naming the 5 files and the backlog item. |
| **…003** | `NO_TEST_PROJECT` / `src/…EDA.Providers.Kafka/**/*.cs` / `.*` | `qgs-bootstrap`, d5bddab. "Kafka lacks a test project; Testcontainers coverage planned" | 2026-10-20 | **14 → 6** | No test project references Kafka (16 tracked `.cs` files). The 6 flagged today: `KafkaOptionsCloner`, `KafkaOptionsValidator`, `KafkaConfigBuilder`, `KafkaRebalanceCoordinator`, `KafkaPartitionStrategy`, `KafkaHeaderKeys`. | **REAL** | **Fix the code:** add a `Kafka.Tests` project (Testcontainers) through a **FeatureSpec**. **Remove:** same baseline-debt trade-off as …002. **Renew**, with a date tied to the FeatureSpec. |

**Key point for the decision.** Once the baseline is regenerated by the tool from a fresh report, any failure present at that moment is stored in `failures.genuine` and no longer fails the gate. For pre-existing debt, suppressions are then redundant with the baseline. Their only remaining value is that they expire and force someone to revisit the debt. Removing a suppression means "accept as baseline debt with no deadline". Renewing it means "accept with a deadline".

---

## 4. Gate 5 design (proposal only)

### 4.1 Commands

The gate runs in this order. Each command's log and exit code is captured under `runs/<feature.id>/gate5/`.

1. **Build:** `dotnet build src/Dsr.Architecture.sln -c Release -p:TreatWarningsAsErrors=true`
2. **Tests:**
   - `dotnet test src/Dsr.Architecture.sln -c Release --no-build`;
   - plus every out-of-solution test project the Micro Plan touches. EF tests, Qgs tests and fitness functions run by project path (`--filter "Category=FitnessFunction"`).
   - Docker is required.
3. **IEG:** `dotnet run -c Release --project tools/Dsr.Ieg -- guard --solution src/Dsr.Architecture.sln --changeset <all tracked src/*.cs> --report <run>/ieg.json`. The changeset covers the whole tree, which is what the baseline is built from.
4. **QGS:**
   - copy `.qgs/` to `<run>/qgs/`;
   - run `dotnet run -c Release --project tools/Dsr.Qgs -- gate --mode strict --report <run>/ieg.json --qgs-dir <run>/qgs --no-persist --json > <run>/gate.json`. `--no-persist` was added in step 3; see §6.1.
   - **Strict mode:** a pipeline change must not add new NONE files or tier downgrades.

### 4.2 Outcome mapping

| Recommendation | Condition |
|---|---|
| **READY** | build exit 0, tests exit 0, IEG exit 0 or 2 (2 = IEG FAIL, which is pre-existing debt the baseline judges), and QGS `outcome` is `PASS`, or `WARN` with only `newEnvironmentalFailures` |
| **NEEDS_REMEDIATION** | build ≠ 0, tests ≠ 0, or QGS `outcome = FAIL` (new genuine failure, new NONE or downgrade); this enters the remediation loop |
| **BLOCK** | the gate cannot be evaluated: IEG exit 1 or 3, QGS configuration error (missing baseline, unreadable report), missing `gate.json`, or any expired suppression reported by `suppress audit`; it fails closed and the user decides |

Since step 3, QGS returns exit 2 only for an evaluated FAIL and exit 3 for configuration errors (§6.1).

### 4.3 The `qgs-evaluator` agent: two options

| | **A: remove the agent** | **B: summariser only** |
|---|---|---|
| Who produces the report | A deterministic runner (`ctx.py gate5-run`, or a script beside it) runs §4.1 and writes the Markdown report itself | The runner still produces the raw artefacts; `qgs-evaluator` gets them pasted in and writes the §7 report, adding the risk matrix and deprecation/flag narrative |
| Verdict source | Computed by the runner | Written by the agent, but **ctx.py recomputes it from `gate.json` and the exit codes, and refuses any mismatch** |
| Pros | No LLM in the gate; reproducible; one fewer contract | Keeps the human-readable risk matrix the Auditor does not produce |
| Cons | Loses the risk matrix (it could move to the Auditor) | Two sources of truth that must agree; token cost |
| Files | delete `qgs-evaluator.md`; update pipeline, SKILL and CLAUDE.md §J text | rewrite `qgs-evaluator.md` (Inputs: raw artefacts; remove the "simulate" rubric) |

Either way the orchestrator still never authors the report, so the SKILL rule "never author a report yourself" holds.

### 4.4 What `ctx.py gate --n 5 --result PASS --report <file>` should receive and check

The report is Markdown with a fixed skeleton:

```
## QGS Gate Report
### 1. Commands
| step | command | exit | log |   (build, test, ieg, qgs; one row each)
### 2. QGS Gate JSON
```json
{ ...verbatim content of gate.json... }
```
### 3. Risk Matrix            (option B only; free text, not parsed)
### 4. Final Recommendation
READY
```

ctx.py changes, described here only; ctx.py is maintained outside this session:

1. In `report_verdict(5, text)`, keep the current `Final Recommendation` → `READY` check.
2. **Parse the commands table:**
   - require the `build`, `test`, `ieg` and `qgs` rows;
   - require `build` and `test` exit = 0, `ieg` ∈ {0, 2}, and `qgs` ∈ {0, 2}.
3. **Parse the fenced `json` block under `### 2`:**
   - require `mode == "strict"`;
   - require `outcome ∈ {"PASS", "WARN"}`;
   - require `regressions.newGenuineFailures`, `newNone` and `downgrades` to be empty;
   - if `outcome == "WARN"`, the only non-empty list may be `newEnvironmentalFailures`.
4. **Consistency:** refuse READY when steps 2 and 3 say otherwise, which also catches an agent that writes READY over a FAIL. Accept `NEEDS_REMEDIATION` or `BLOCK` only as `--result HALT`.
5. **Store** the report, its hash and the JSON block's `outcome` in the gate record, as Gate 4 already does with `reportPath`/`reportHash`.
6. **Error text:** change it from "qgs-evaluator output" to "Gate 5 report".
7. Optionally add a **`gate5-run` subcommand** (option A) that runs §4.1 in a temp dir, writes the report, and never touches the tracked `.qgs/`.

### 4.5 Files that would change

| File | Change |
|---|---|
| `.claude/orchestration/stage-gates.md` | Rewrite the Gate 5 predicate around §4.1 and §4.2 |
| `.claude/orchestration/pipeline.md` | Stage 4, step 2: the runner (A) or runner + summariser (B) |
| `.claude/orchestration/contracts.md` §7 | Replace the "simulation" schema with the §4.4 skeleton; update §8 |
| `.claude/skills/multi-agent-governed-execution/SKILL.md` | Governance row; boundaries row "tools/Dsr.Qgs: simulated, never invoked" becomes "invoked read-only on a scratch `--qgs-dir`" |
| `.claude/agents/qgs-evaluator.md` | Delete (A) or rewrite (B) |
| `CLAUDE.md` | §J inventory or agent mentions only if A; the Commands section gains the full-tree IEG invocation |
| `ctx.py` (external) | §4.4 |

---

## 5. Change plan (in order; each step independent unless noted)

| # | Step | Scope | Gate check after |
|---|---|---|---|
| 1 | **Fix the CI IEG step** in `.github/workflows/qgs.yml`: run `guard --solution src/Dsr.Architecture.sln --changeset <generated list of tracked src/*.cs> --report docs/Claude/IEGv2-report.json`, and drop `\|\| true` in favour of "exit 0 or 2 is OK, otherwise fail" | CI only | Not runnable locally; check with `actionlint` if available |
| 2 | **Make QGS paths repo-relative**: normalise `IegFile.Source` and `IegFailure.Source` to paths relative to `--repo-root` when reading the report, and the same for baseline keys when loading (tolerating legacy absolute keys by tailing from `/src/` or `/tests/`). Add tests to `tests/Dsr.Qgs.Tests` | `tools/Dsr.Qgs` (L1, internal tool) | Gate against the fresh report: no longer 59 "new", tier regressions detectable |
| 3 | **Add a distinct config-error exit code** (3) and a `--no-persist` gate flag, or document "always pass a scratch `--qgs-dir`". Update the help text and tests | `tools/Dsr.Qgs` | Gate exit codes 0/2/3 verified |
| 4 | **Suppressions**, per the §3 decisions, applied **only through** `qgs suppress remove --id …` / `suppress add …` | `.qgs/suppressions.json` (tool-written) | `suppress audit` shows 0 expired |
| 5 | **Regenerate the IEG report and the baseline** through the tool (`baseline create --force` from the fresh report). This conflicts with CLAUDE.md "baseline updated only by CI on green main", but CI cannot get to green, so this needs **your explicit sign-off**. Alternative: a one-off `workflow_dispatch` job on `main` that runs `baseline create --force` | `.qgs/baseline*.json`, `docs/Claude/IEGv2-report.json` (tool-written) | Gate non-strict and strict: PASS |
| 6 | **Candidate FeatureSpec A**: resolve the vulnerable transitive packages (Dapper: SQLitePCLRaw and Pkcs; Mongo: SharpCompress and Snappier) and the `BannedApiAnalyzers` version mismatch in `Dsr.Architecture.Result.csproj` | `src/*.csproj` → governed pipeline | Re-run IEG; workspace diagnostics clean |
| 7 | **Candidate FeatureSpec B**: Kafka test project (Testcontainers) and tests for the 5 residual Dapper files, if §3 picks "fix the code" | `tests/` (+ `src/` if needed) → governed pipeline | Gate strict: PASS, failure count lower |
| 8 | **Gate 5 rewire** (§4), option A or B; ctx.py change handed to its maintainer | `.claude/orchestration/*`, agents, SKILL, CLAUDE.md | Dry-run ctx.py report cases with READY, FAIL-masked-as-READY and BLOCK |

**Dependencies:**
- Step 5 needs steps 2 and 4 first; otherwise the regenerated baseline keeps absolute paths or the wrong suppressions.
- Step 8 needs steps 2, 3 and 5.
- Steps 6 and 7 can run at any time through the pipeline.

**Decisions needed from you:**
- the option for each suppression in §3;
- the step 5 sign-off on the baseline-regeneration route;
- Gate 5 option A or B;
- the BLOCK vs NEEDS_REMEDIATION split in §4.2.

---

## 6. Phase 2 log

Round 1 (2026-11-27): `APPLY CHANGES 1, 2, 3, 4, 5`.

**Decisions:**
- Suppressions: remove …010 and …011; renew …002 and …003 until 2027-02-28, pending FS-QGS-B.
- Configuration errors exit 3, and the gate gets a no-write mode.
- Step 5 signed off as a one-off local regeneration.
- Gate 5 will use option A, and step 8 is deferred.
- BLOCK means the gate cannot be evaluated; NEEDS_REMEDIATION means a build, test or QGS failure.
- Steps 6 and 7 are drafted as FeatureSpecs only.

Every gate re-run used fresh scratch copies of `.qgs/`.

| Step | Change | Gate after (committed report) | Gate after (fresh full-tree report) |
|---|---|---|---|
| — | baseline before any change | FAIL 42, exit 2 | FAIL 59, exit 2 |
| 1 | `qgs.yml`: added a `dotnet restore` of the solution; the IEG step now runs `guard --solution src/Dsr.Architecture.sln --changeset <git ls-files 'src/*.cs'> --report docs/Claude/IEGv2-report.json`; exit 0 or 2 is accepted, anything else fails the job; `\|\| true` removed. The YAML parses. | FAIL 42, exit 2 (unchanged, as expected) | — |
| 2 | New `Core/RepoPath.Normalize`. Repo-relative forward-slash paths are now applied in `IegReportReader` (gets `repoRoot`), `BaselineStore.LoadAsync` (legacy absolute keys migrated on read), `GitDiffProvider`, `DiffSizeProvider` and `ChurnScorer`. `ReportRenderer.Rel` and `DashboardBuilder.GetProject` accept relative paths. Tests: `RepoPathTests` (8 cases + a cross-checkout round-trip) | FAIL 42, exit 2 | **FAIL 14**, exit 2. The 14 are 11 Kafka/Dapper failures with expired suppressions, plus `EfErrorTranslator`, `UtilitiesEnums` and `WebUtilitiesEnums`, which the April baseline never contained (partial April changeset). newNone and downgrades are now evaluated: 0 |
| 3 | `Program`: `ExitConfigError = 3` (bad args, unknown verb, missing or unreadable report, missing baseline, crash); `ExitFail = 2` (gate FAIL, anti-drift refusal). `gate --no-persist` skips `trend.jsonl` and `reports/gate.json`. Help text updated; `InternalsVisibleTo Dsr.Qgs.Tests`. Tests: `GateCommandTests` (exits 0/2/3, persist vs no-persist) | FAIL 42, exit 2; `--no-persist` leaves `.qgs` byte-identical; missing baseline → 3; missing report → 3 | — |
| 4 | `qgs suppress remove` for all four rules, then `qgs suppress add` for Dapper (`77ab06f0-…`) and Kafka (`cb20c6b2-…`), expiring 2027-02-28 with an FS-QGS-B justification. `suppress audit`: 0 expired, 0 unused | FAIL 22 + WARN 20 env, exit 2 | FAIL 3 + WARN 11 env, exit 2 |
| 5 | IEG regenerated to `docs/Claude/IEGv2-report.json` (exit 2; HIGH=42 MEDIUM=90 LOW=115 NONE=111; 59 NO_TEST_PROJECT, 0 NO_MAPPING_FOUND). Then `qgs baseline create --force`: repo-relative keys, genuine=48, suppressed=11, lastScore 36.45 (was 26.42), commitSha 269a8fd3 | **WARN 11 env, exit 0** (non-strict and strict) | same |

**Tests:** `tests/Dsr.Qgs.Tests` 38/38 pass (22 before this round).

**Not done:**
- step 8 (Gate 5 rewire);
- FeatureSpecs A and B are drafted only (`docs/Claude/featurespecs/`).

**Note:** the renewed suppressions expire on 2027-02-28. If FS-QGS-B has not landed by then, the gate FAILs again on those 11 files. That is the intended pressure, and `suppress audit` flags them from 2027-01-29.

### 6.1 Hand-off for the ctx.py maintainer (Gate 5, option A)

**gate JSON schema.** This is the stdout of `gate --json`, identical to `reports/gate.json` when the run persists:

```
{
  "outcome": "PASS" | "WARN" | "FAIL",
  "mode":    "strict" | "non-strict",
  "reasons": [ string ],                    // "PASS: …" | "WARN: …" | "FAIL: …"
  "counts":  { "high": int, "medium": int, "low": int, "none": int, "failures": int },
  "regressions": {
    "newNone":                  [ string ],                               // repo-relative paths
    "downgrades":               [ { "source": string, "from": string, "to": string } ],
    "newGenuineFailures":       [ { "source": string, "kind": string, "detail": string } ],
    "newEnvironmentalFailures": [ { "source": string, "kind": string, "detail": string } ]
  }
}
```

On exit 3 nothing is printed to stdout; the error goes to stderr.

**Real PASS example.** Scratch baseline built from today's report; `gate --mode strict --no-persist --json`, exit 0:

```json
{"outcome":"PASS","mode":"strict","reasons":["PASS: no regressions vs baseline"],"counts":{"high":42,"medium":90,"low":115,"none":111,"failures":59},"regressions":{"newNone":[],"downgrades":[],"newGenuineFailures":[],"newEnvironmentalFailures":[]}}
```

**Real FAIL example.** Committed pre-repair data, same command, exit 2; `newGenuineFailures` is truncated to 2 of 42. No secrets were present.

```json
{"outcome":"FAIL","mode":"strict","reasons":["FAIL: 42 new genuine failure(s)"],"counts":{"high":13,"medium":54,"low":90,"none":117,"failures":91},"regressions":{"newNone":[],"downgrades":[],"newGenuineFailures":[{"source":"src/Dsr.Architecture.Analyzers/DSR0003_ResultCastAnalyzer.cs","kind":"NO_MAPPING_FOUND","detail":"source file not found on disk"},{"source":"src/Dsr.Architecture.Application/ErrorHandling/DefaultErrorPolicy.cs","kind":"NO_MAPPING_FOUND","detail":"source file not found on disk"}],"newEnvironmentalFailures":[]}}
```

**Gate exit codes:**

| Exit | Meaning | Gate 5 |
|---|---|---|
| 0 | `outcome` PASS or WARN | READY if strict and every list other than `newEnvironmentalFailures` is empty |
| 2 | `outcome` FAIL (evaluated) | NEEDS_REMEDIATION |
| 3 | Could not evaluate: bad args, unknown verb, missing or unreadable IEG report, missing baseline, unsupported schema, internal error | BLOCK |

Other QGS commands: `baseline update` anti-drift refusal = 2; `pr`, `dashboard` and `debt` always return 0 unless there is a configuration error (3).

**Gate 5 commands, in order.** Stop at the first failure.

1. `dotnet build src/Dsr.Architecture.sln -c Release -p:TreatWarningsAsErrors=true`. Non-zero → NEEDS_REMEDIATION.
2. `dotnet test src/Dsr.Architecture.sln -c Release --no-build`, then `dotnet test <project> -c Release` for each out-of-solution test project the Micro Plan touches (EF tests, `tests/Dsr.Qgs.Tests`). Docker is required. Non-zero → NEEDS_REMEDIATION.
3. `git ls-files 'src/*.cs' > <run>/changeset.txt`, then `dotnet run -c Release --project tools/Dsr.Ieg -- guard --solution src/Dsr.Architecture.sln --changeset <run>/changeset.txt --report <run>/ieg.json`. Exit 0 or 2 → continue; 1 or 3 → BLOCK.
4. `cp -R .qgs <run>/qgs`, then `dotnet run -c Release --project tools/Dsr.Qgs -- gate --mode strict --report <run>/ieg.json --qgs-dir <run>/qgs --no-persist --json > <run>/gate.json`. Map the result with the exit-code table above. The copy keeps the run independent of later baseline edits; `--no-persist` alone already guarantees no writes.

The Gate 5 report should embed the step table (command, exit) and the verbatim `gate.json`. ctx.py recomputes the verdict from those values, as described in §4.4.
