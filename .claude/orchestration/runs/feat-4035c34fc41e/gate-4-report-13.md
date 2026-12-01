## Skill Decisions
| skill_name | decision | rule_cited |
|------------|----------|------------|
| abstraction-designer | N/A | Not triggered: no provider-convergence finding and no maintainer request. No framework abstraction is added. |
| abstraction-leakage-detector | APPROVE | C.2 / E.4: no file under Domain*/, Persistence.Abstractions/ or Application/ is touched. Fixture C# under tests/ is only read as text. |
| agent-experience-designer | N/A | No new public API. |
| api-currency-verifier | N/A | No API or package usage change in src/. |
| api-design-standards | N/A | No public type or member is new or changed. |
| breaking-change-pipeline | APPROVE | C.3 / C.5 / E.3: public_surface_delta is none, PublicAPI files are untouched and there is no [Obsolete]. In ci.yml, every job key and `name:` is unchanged (only 3 steps added, inside existing jobs), so the 11 required check names still match. known-defects job name is unchanged and it stays out of the ruleset. |
| cache-correctness | N/A | No caching infrastructure edit. |
| cognitive-load-budget | N/A | No new public type or package. |
| compiled-query-stability | N/A | Not triggered. |
| concurrency-safety | N/A | No async or framework code. Pre-pull runs images one at a time, which keeps the NATS "never pull concurrently" intent. |
| dependency-direction-enforcer | APPROVE | C.1: no .csproj, Directory.*.props or ProjectReference change, so the `dependency-direction` CI job is unaffected. |
| event-contract-stability | N/A | No event types. |
| expression-translation-safety | N/A | Not triggered. |
| failure-mode-validator | APPROVE (PROPOSE) | Retry is bounded: 3 attempts, fixed backoff (5, 15). A pull that still fails exits 1 and emits `::error::` per image, and unresolved image arguments fail closed. Controls-first cannot pass on a broken environment: (1) a failing or empty `--list-tests` exits 1; (2) `--controls-gate` uses the same `check_controls` function as the full verdict (no copied logic) and fails on no results, a non-Passed result or a missing expected control; (3) a broken project skips its repros, sets `broken=1`, and the step exits 1; (4) the verdict step (`if: !cancelled()`) re-checks the controls. Nothing turns a failure into a pass. PROPOSE: Testcontainers' own Ryuk image is not pre-pulled; it was not among the failing images, so this is advisory only. |
| feature-flag-lifecycle | N/A | No flags. |
| hot-path-optimizer | N/A | No runtime code. |
| observability-standards | N/A | No framework I/O. |
| over-engineering-guard | APPROVE | E.2 / H: there is no framework abstraction, interface or package. The new 624-line stdlib script is the single shared extractor, Macro Plan Option A, which removes the second hand-written list that could drift. |
| provider-convergence | APPROVE | C.4: no persistence abstraction method. Pre-pull covers the SQL Server, Postgres and Mongo conformance images equally. |
| query-shape-validator | N/A | Not triggered. |
| system-simplifier | PROPOSE | Non-blocking. (a) The 'Pre-pull NATS test image' step in ci.yml is now redundant: `nats:2.9.25` is in the extractor's 9-image list. Once PR #29 CI proves the new step, file a backlog item to delete the old step, keeping it unchanged now as the Micro Plan requires. (b) known-defects also pulls `mssql/server:2022-latest` and `mongo:7`, which it does not need. The Micro Plan accepted this cost to keep one list. |
| test-contract-enforcer | APPROVE | No new public member. Every changed script has an offline self-test in the required 'Governance docs check' job: container-images 44 cases plus the real tree, check-test-filters 23 cases plus the real tree, assert-known-defects 33/33. |
| testing-ai-safety | N/A | No domain or spec tests touched. |
| testing-cache | N/A | No cache tests touched. |
| testing-concurrency | N/A | No test classes touched. |
| testing-eda | N/A | No EDA tests touched. |
| testing-governance | APPROVE | §R.5: nothing under tests/ changes and no assertion is weakened. The existing c01-c11 cases and existing filter cases are unchanged (the diff is purely additive). No `dotnet test` filter in ci.yml changes, so `KnownDefect!~REL-` stays in every required step. check-test-filters.py moves from a substring check to a stricter structural check (top-level `&` conjunct, no top-level `|`, fail closed on unbalanced parentheses and `\`), which strengthens the §R.5 quarantine. known-defects.yml stays the only exempt file and stays non-required. |
| testing-harness | APPROVE | Test fixtures are read only. The extractor's output matches `git grep` of the tree: 9 unique images (mssql 2022-CU14 and 2022-latest, postgres:16.4-alpine, mongo:7.0.14 and mongo:7, nats:2.10.22 and nats:2.9.25, cp-kafka:7.6.1, redis:7.4.1-alpine). This includes the three same-named `Image` consts in EdaContainers.cs, which resolve by enclosing type. |
| testing-observability | N/A | Not triggered. |
| testing-persistence | APPROVE | No conformance test is added or removed. Criterion e is designed to hold: in the 'Integration Tests (Testcontainers)' job, 'Pre-pull Testcontainers images' runs after 'Restore & Build' and before the first `dotnet test` (Mongo). It covers every image needed by the Persistence Conformance, EDA, Kafka and Caching steps, including the two images that failed in run 46586955847. The guard's real-tree mode enforces this ordering in both workflows. The 494 count can only be read from PR #29 CI after push (§R.4). |

## Conflicts
- None

## Tier Mapping
- T0: [C.1 dependency direction: PASS; C.2 provider leakage: PASS; C.3 public surface: PASS (delta none, no job or check-name change); C.4 parity: PASS; C.5 deprecation: PASS (no [Obsolete]); expression translation and compiled query: not touched]
- T1: [No public API growth, no new framework abstraction, no performance or complexity-budget violation. CI cost increase (two large SQL Server images per job) was accepted in the Micro Plan, with fail-loud behavior on pull failure.]
- T2: [system-simplifier: delete the now-redundant NATS pre-pull step via a backlog item once PR #29 CI is green. failure-mode-validator: consider pre-pulling the Testcontainers Ryuk image. Advisory: when a project's controls gate fails, the later verdict step may also print "REPRODUCES ... has no quarantined test" for the skipped project. The job still fails correctly, but the secondary message can mislead the reader; consider suppressing it for broken projects in a later spec.]

## Final Decision
APPROVE

Justification: all 8 touched files (.github/scripts/assert-known-defects.sh, .github/scripts/check-test-filters.py, .github/scripts/container-images.py, .github/scripts/fixtures/container-images/cases.json, .github/scripts/fixtures/test-filters/cases.json, .github/scripts/test-assert-known-defects.sh, .github/workflows/ci.yml, .github/workflows/known-defects.yml) are in MicroPlan.Files. No public surface was added. All binding maintainer constraints are met: no src/ or tests/ change, no job rename or removal, known-defects is not in the ruleset, no ctx.py edit, no weakened test, exclusion or suppression, and no fitness-rule change. The working-tree `git diff -- .github` is byte-identical to the provided stage3.diff. No skill returned REJECT or REQUIRE. Criterion e still has to be confirmed on PR #29's CI after Gate 5 (§R.4).

## Required Actions
- None
