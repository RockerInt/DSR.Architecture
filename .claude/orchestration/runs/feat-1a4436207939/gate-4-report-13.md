## Skill Decisions
| skill_name | decision | rule_cited |
|------------|----------|------------|
| abstraction-leakage-detector | APPROVE | C.2: no edits under Domain*/, Persistence.Abstractions/ or Application/; no provider type enters an abstraction package (no `src/` change) |
| api-design-standards | APPROVE (not activated) | No new or changed public type or member. The new `IsStaticMutableFieldLine` is `internal` in a test project. Using a `[Fact]` for the flagged case avoids a boolean test parameter, in the spirit of §F.7 |
| breaking-change-pipeline | APPROVE | C.3, C.5, §E.1/§E.3: public_surface_delta is none, no PublicAPI.*.txt edit, no `[Obsolete]` or deprecation |
| cognitive-load-budget | APPROVE (not activated) | No new public type or package |
| compiled-query-stability | APPROVE (not activated) | §D.1 Tier 0 mapping: no ExpressionFingerprintVisitor, CompiledQueryCache or spec-shape edits |
| concurrency-safety | APPROVE | §F.2, §G: no framework async code touched. The test's new static fields are all `static readonly` |
| dependency-direction-enforcer | APPROVE | C.1: no .csproj, `<ProjectReference>`, Directory.*.props or solution change. EF.Tests stays outside the .sln (Macro Plan Option A) |
| expression-translation-safety | APPROVE (not activated) | §E.6: no ParameterRebinder, SpecificationExtensions or visitor edits |
| failure-mode-validator | PROPOSE | Fail-closed guards (Macro Plan §4.2 and §4.1, base-ref risk). `check-fitness-floor.py` `read_base` returns None on ANY `git show` failure. So "base ref unresolvable" is treated the same as "base has no floor file": rule 4, exit 0, skip. On PRs the `git fetch` step fails the job if the fetch fails, which limits the exposure. Non-blocking proposal: check `git rev-parse --verify REF` first and exit 2 when the ref is unresolvable, so the skip only covers a genuinely absent path |
| feature-flag-lifecycle | APPROVE (not activated) | No PersistenceFeatureFlags or options edit |
| observability-standards | APPROVE (not activated) | No framework I/O path touched. The guard writes total, floor and verdict to the job log and GITHUB_STEP_SUMMARY (criterion c) |
| over-engineering-guard | APPROVE | §E.2, §H Remove/Merge/Reuse: the existing `assert-tests-ran.sh` was extended with `--min` instead of adding a parallel guard. The one new script, `check-fitness-floor.py`, follows the existing `--self-test` pattern of `check-test-filters.py` and is justified by criterion d |
| provider-convergence | APPROVE (not activated) | C.4: providers [], no persistence abstraction change |
| system-simplifier | PROPOSE | §H (advisory): the fitness functions now run twice in 'Unit Tests' (full EF/Application runs plus the floor step), and a third time in the non-required 'Architectural Fitness Functions' job. This was accepted in Macro Plan Option A. Optional future backlog item: count from the existing full-run TRX files so the duplication goes away (trade-off: it couples the guard to those steps' filters) |
| test-contract-enforcer | APPROVE | §R.5 and spec criterion e. The FF-T07 self-test (3 cases) was shown failing first on the unchanged extracted matcher ("Expected IsStaticMutableFieldLine(line) to be False, but found True"), then passing 6/6. It runs in a required job ('Unit Tests', both the full EF step and the floor step). No assertion weakened, no skip added. No new public members |
| testing-concurrency | APPROVE | K.2.6: the five new class-level fields are `private static readonly Regex`. No time, Random, Guid, Sleep or env-var usage |
| testing-governance | APPROVE | K.2.7: FluentAssertions only (`.Should().BeFalse()/.BeTrue()`). K.2.9: no Skip. No new public types (the matcher is `internal`; the test class was already public). Category trait is inherited from the class-level `[Trait("Category","FitnessFunction")]`. Naming follows `{Method}_{Scenario}_{Result}` |
| testing-harness | APPROVE | No fixture, base class or shared-state infrastructure added. TRX and JSON fixtures are static data. The self-test uses a temp dir that is removed on exit |

## Conflicts
None. No two skills reached opposing decisions. The two PROPOSE findings (failure-mode-validator, system-simplifier) are Tier 2 advisory and no other skill contests them. For the record, under §J Step 2 priority order: the failure-mode-validator proposal falls under Correctness (1), and the system-simplifier proposal is weighed against Consistency (3) of the guard's own filter. Neither blocks.

## Tier Mapping
- T0: [] (C.1–C.5: all PASS, consistent with the Macro Plan Cardinal Rule Review. No `src/` file, ProjectReference, abstraction, public surface, deprecation, expression or compiled-query change. Tier 0 testing rules K.2.6/K.2.7 are satisfied by the only C# change.)
- T1: [] (no public API surface growth, no new abstraction, no hot-path code, no complexity-budget change. The single new C# member is `internal` in a test project.)
- T2: [failure-mode-validator PROPOSE: fail-open on an unresolvable base ref in `check-fitness-floor.py`; system-simplifier PROPOSE: duplicate fitness-function execution in 'Unit Tests'; advisory note: the `UsingStaticDirective` regex is anchored at the start of the line only. A contrived line like `using static X; static int _y;` would be excluded. No such line exists, and it does not widen any existing exclusion (criterion e).]
- IEG (Tester mapping, accepted): the only C# change is `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FitnessFunctions/TestingGovernancePhase4Tests.cs` (test code, LOW). All other rows are NONE (shell, Python, YAML, Markdown, data), each with a `justification:`. No `src/` change.

## Final Decision
APPROVE

Basis:
- **Scope.** All 10 touched files are in MicroPlan.Files:
  - `.github/scripts/assert-tests-ran.sh`
  - `.github/scripts/check-fitness-floor.py`
  - `.github/scripts/fitness-function-floor.txt`
  - `.github/scripts/fixtures/assert-tests-ran/three-passed.trx.xml`
  - `.github/scripts/fixtures/fitness-floor/cases.json`
  - `.github/scripts/test-assert-tests-ran.sh`
  - `.github/workflows/ci.yml`
  - `ARCHITECTURE_BACKLOG.md`
  - `docs/Claude/FitnessFunctionInventory.md`
  - `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FitnessFunctions/TestingGovernancePhase4Tests.cs`

  The only file outside that list is the branch's pre-pipeline FeatureSpec commit. No unapproved public surface.
- **Criterion f (required check names).** No job was added, renamed or removed in `ci.yml`. Job names were verified against the 11 contexts. New work is steps only, inside 'Unit Tests' and 'Governance docs check'.
- **Legacy compatibility.** The single-file form and `--fail-on-skipped` keep the same messages and exit codes, and the self-test covers them. Adding up `executed` (not `total`) is correct: the leading-space grep avoids matching `notExecuted`, and the "two files, sum 4, --min 5 → 1" case proves it.
- **§R.4.** The inventory figures are measured and add up: EF 35 (7+4+8+7+3+6) + NATS 72 (17 classes) + Application 6 = 113, which equals the floor file and the machine line. It reports 17 NATS fitness-function files where the Micro Plan said 18. A grep confirms 17, so the inventory correctly follows the measurement. `NatsTransportBuilderIntegrationTests` uses a DI ServiceCollection, not Testcontainers, so Option A's "no broker" premise holds.
- **FF-T07 fix.** Behavior only changes from wrong to correct. The extracted heuristic matches the original guard for guard, and the only addition is the `using static` directive exclusion.

## Required Actions
None. Post-PR follow-ups the orchestrator has already taken on are non-code and not gating here. They are listed so they are not lost:
- `ARCHITECTURE_BACKLOG.md`: replace the "PR pending (FS-TESTING-GOVERNANCE-005)" placeholders (TESTING-GOVERNANCE-004 and -005 Status lines) with the PR number. This completes criterion h.
- Criteria b and g: record in the PR description the per-project fitness-function counts from the new 'Unit Tests' step (expected 35/72/6 = 113), and the per-job and per-assembly executed counts compared with the latest green main run.
