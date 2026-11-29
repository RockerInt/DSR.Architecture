# Macro Plan

## 1. Feature Decomposition
- Make the retry/backoff tests deterministic by removing wall-clock timing from them
  - Retry schedule in the EF resilience scenarios
    - Let the private retry helper take its delay as an injected delegate, so the schedule it computes can be observed without real waiting
    - Check the requested delay sequence, the final result and the call count, not elapsed time
    - Add the missing case where retries run out: the exception is rethrown after the last attempt, and no delay follows that attempt
  - "Immediate" behavior in the EF resilience scenarios
    - Timeout injection: check that the returned task is already faulted, not that it finished under a time threshold
    - Convergence when already converged: check that the probe ran once and that the returned task is already completed, not elapsed time
  - Backoff schedule of the EDA in-process retry executor
    - The attempt log records the delay the executor scheduled (same formula, same cap) instead of a timestamp
    - The retry-chain backoff check compares that log to an exact expected sequence, with no jitter tolerance
    - The other retry-chain checks keep their intent (attempt counts and outcomes)
  - Make clear what is being tested
    - Each retry/backoff check says that it covers test infrastructure, not a production retry policy
- Fix the swallowed exception in the ConvergenceAwaiter test helper
  - The final diagnostic probe still never hides the timeout, but its failure now appears in the timeout message
  - Only the body changes. Both WaitForAsync overloads and the timeout exception type keep their signatures.
  - A new deterministic check covers the enriched message
- Record the debt that stays open (architecture backlog)
  - A determinism inventory: the wall-clock usages left out of scope in the Caching, Mongo and EDA test projects, and the production retry/backoff policies that have no deterministic schedule test
  - A separate high-priority item: the testing-governance fitness functions for sleeps and wall-clock reads only report and never fail a build
- Show it is fixed
  - Closure step: remove the unused diagnostics namespace import from the EF failure-injection test file
  - Closure scan: no wall-clock reads in the changed test files, and no empty catch left in the failure-injection helper file
  - Stability evidence: 20 consecutive local passes for each of the EF resilience scenarios filter and the EDA retry-chain filter, plus 20 consecutive local passes for the new ConvergenceAwaiter check if it lives outside the resilience scenarios. The run count and the results are recorded in the audit evidence.
  - A green "Unit & Integration Tests" CI check on the PR

## 2. Modules Involved
- None under `src/` is modified. Every code change is in two test projects (the EntityFramework persistence tests and the EDA tests), which are outside `src/`.
- Dsr.Architecture.Infrastructure.Caching — read-only. Its retry policy and its message timestamp factory are cited as open debt in the backlog.
- Dsr.Architecture.Infrastructure.Persistence.Mongo — read-only. Its resilience policy is cited as having no deterministic schedule test.
- Dsr.Architecture.Infrastructure.EDA.Providers.Kafka — read-only. Its consumer retry-backoff wait is cited as untested.
- Dsr.Architecture.Infrastructure.EDA (default consumer retry policy) — read-only. It is cited as the one production policy whose schedule is already tested.

## 3. Data Flow
Today the retry/backoff checks run the retry logic with real delays, read the wall clock before and after, and compare elapsed time to thresholds. On shared CI runners that comparison fails at random. That is what broke the "Unit & Integration Tests" check on main and on PR #6.

After the change, the delay is something the test controls. The EF retry helper gets a delay delegate. The test passes one that records each requested delay and returns at once. The helper's computed schedule goes straight from the helper's backoff arithmetic into the test's record, and the test compares it to the exact expected sequence. In the EDA executor, the backoff value the executor already computes goes into its attempt log in place of a clock timestamp, and the retry-chain check reads that log.

For the "immediate" cases, the test calls the failure injector or the convergence awaiter, checks the state of the returned task before awaiting it (faulted, or completed successfully), and then awaits it to confirm the outcome.

For the ConvergenceAwaiter fix, when the final diagnostic probe throws, its exception type and message now go into the timeout exception's message. The timeout itself still wins over the probe failure.

Nothing flows into or out of `src/`. The production packages are only read, and only to write the backlog entries.

## 4. Risks
### 4.1 Architecture Risks
- The attempt-log record of the EDA in-process retry executor changes shape (timestamp becomes scheduled delay). Its other users in the retry-chain tests have to keep their intent. The type is internal to the EDA test project, so nothing outside that project is affected.
- The "already completed / already faulted before await" checks depend on how the injector and the awaiter behave on their synchronous path. If either one yields before its first probe or its failure, the task is not finished when the test looks at it. This has to be confirmed in the current code before the check is relied on, not assumed.
- The new convergence message adds text only when the final probe fails. The message must stay exactly the same when the final probe succeeds, because a silent change to the message is a semantic change, even in internal test infrastructure.

### 4.2 Testing Risks
- These checks prove the schedule that the test-infrastructure helpers compute, not that production retry policies behave correctly. The gap is real and is recorded in the backlog, not closed here. A reader could take the green tests as production coverage, which is why the requirement to label them as infrastructure-only matters.
- The CI failure could have more than one cause. If another timing-sensitive test fails in the same job, the PR check can still fail even though this change is correct.
- Local repeated runs may not show contention the way CI runners do. Stability evidence is more convincing because no wall-clock value is involved at all, not because of the run count.
- Out of scope as written: the failure-injector test class in the EF failure-injection test file has its own empty catch blocks (flagged in the Architecture planner note). They are in a different file from the closure scan's target, so the empty-catch pattern still exists in the test suite after this change. Unless it is recorded somewhere, it is a known gap.

### 4.3 Governance Risks
- C.1 None — no project or package references change (agrees with the Architect's PASS).
- C.2 None — no abstraction package is touched (agrees with the Architect's PASS).
- C.3 None — only internal or private test infrastructure changes, and there is no public surface delta. The bodies-only constraint on ConvergenceAwaiter keeps even the internal signatures stable (agrees with the Architect's PASS).
- C.4 None — no persistence abstraction member is added, and provider behavior is unchanged (agrees with the Architect's PASS).
- C.5 None — nothing is deprecated (agrees with the Architect's PASS).
- Scope-discipline exposure, not a cardinal rule: the backlog items name production retry policies in `src/`. Writing them down must not turn into fixing them in this PR, because the FeatureSpec excludes `src/` changes and the B-level for this work is L1.

## 5. Strategic Options
- Option A: inject a delay delegate into the private retry helper, and have the EDA executor record its computed delay. Trade-offs: smallest change, no new dependencies, fully deterministic, matches the FeatureSpec exactly. It tests the computed schedule, not real elapsed waiting. That is acceptable because the helpers are test infrastructure.
- Option B: use the BCL time abstraction with a fake time source. Trade-offs: a more general seam, but it needs either a new package (excluded by the FeatureSpec) or a hand-written fake. That adds more test-infrastructure surface for no extra assurance in this scope, and the Removal Bias argues against it.
- Option C: keep wall-clock assertions and widen tolerances or add retries. Trade-offs: least change, but the root cause stays and flakiness only becomes less likely. Rejected.
- Option D: quarantine or skip the flaky test. Trade-offs: CI turns green immediately, but schedule coverage is lost and the same pattern stays in the sibling tests. Rejected.

## 6. Recommended Path
- Primary: Option A, delivered in three phases.
  1. Make the EF resilience scenarios and the EDA retry executor and retry chain deterministic, including the new exhaustion case and the labels.
  2. Fix the ConvergenceAwaiter final-probe catch (body only) and add its deterministic check.
  3. Add the two backlog items, remove the unused diagnostics namespace import from the EF failure-injection test file, then collect the closure-scan evidence, the stability evidence (20 consecutive local passes per filter as listed in §1, with the count and results recorded in the audit evidence) and the CI evidence.
- Fallback: if checking that the returned task is already completed or faulted turns out to be unreliable, because the injector or awaiter yields before it finishes, stop and send the work back for a FeatureSpec revision. Do not bring back any elapsed-time threshold. The other acceptance criteria can still go ahead.

## Architecture

### 1. Domain Impact
- ConvergenceAwaiter (internal static test-infrastructure type, EntityFramework.Tests/Infrastructure/FailureInjector.cs:178) — only the body of WaitForAsync changes. The best-effort final-probe catch at line 220 now records the exception and puts its type name and message into the ConvergenceTimeoutException message. Both overload signatures and the ConvergenceTimeoutException type (line 253, internal sealed) stay as they are.
- InProcessRetryExecutor (internal sealed test-infrastructure type, Eda.Tests/Infrastructure/InProcessRetryExecutor.cs:8) — the shape of its attempt-log record changes. Today it holds a DateTime.UtcNow timestamp (lines 39, 44, 49). After the change it holds the scheduled delay computed by the existing formula. The type stays internal and its only consumers are in Eda.Tests.
- No domain aggregate, value object, specification or src/ type is affected.
- ResilienceScenarioTests.RetryWithBackoffAsync (private test helper) — it gets an injected delay delegate, so the backoff schedule can be observed without wall-clock waits.

### 2. Layer Boundaries
- Layers touched: None (all changes are inside the test projects Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests and Dsr.Architecture.Eda.Tests, plus ARCHITECTURE_BACKLOG.md)
- Direction of flow: Unchanged. The test projects still depend inward on src/ packages. The change adds no ProjectReference or PackageReference, and nothing in src/ references test code.

### 3. Leakage Risks
- None

### 4. Cardinal Rule Review
- C.1: PASS — no ProjectReference changes and no src/ edits, so the dependency-direction CI job is unaffected.
- C.2: PASS — no abstraction package is touched, and no EF/Mongo/Dapper/Redis type moves anywhere.
- C.3: PASS — every changed type is internal or private test infrastructure, and the PublicAPI files and src/ public surface are untouched (public_surface_delta: none).
- C.4: PASS — no persistence abstraction gets a member. Only the EF test project and the EDA test project change, and production provider behavior is identical.
- C.5: PASS — no [Obsolete] is added and nothing is deprecated.

### 5. Known-Debt Interaction
- N — None. No listed item under `Known Architectural Debt` is extended. The new backlog items (TESTING-DETERMINISM-001 and FF-T09/FF-T10 being report-only) record test-governance gaps, which are not on that list.

Supporting evidence (read-only scan):
- /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Infrastructure/FailureInjector.cs — `internal sealed class FailureInjector<TException>` (line 31), `internal static class ConvergenceAwaiter` (line 178), `catch { /* best-effort — don't mask the timeout */ }` (line 220), `internal sealed class ConvergenceTimeoutException(string message) : Exception(message);` (line 253)
- /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Eda.Tests/Infrastructure/InProcessRetryExecutor.cs — `internal sealed class InProcessRetryExecutor` (line 8), DateTime.UtcNow at lines 39, 44, 49
- /Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FailureInjection/FailureInjectionTests.cs — Stopwatch at lines 310, 372, 477
- Planner note: FailureInjectionTests.cs also has `catch { }` at lines 121 and 124 (in FailureInjectorTests). The acceptance criteria's closure scan for `catch[[:space:]]*\{` applies only to FailureInjector.cs, so those lines are outside the scan and outside the scope as written.

## Revision Log
- R1 — Per macro-approver Required Revisions: §4.2 now describes the out-of-scope empty catch blocks without naming the test class (no test names outside ## Architecture). §1 "Show it is fixed" and §6 phase 3 now name the removal of the unused diagnostics namespace import from the EF failure-injection test file (FeatureSpec criterion 10). They also state the stability evidence: 20 consecutive local passes each for the EF resilience scenarios filter and the EDA retry-chain filter, plus 20 for the new ConvergenceAwaiter check if it lives outside the resilience scenarios, with the count and results recorded in the audit evidence (FeatureSpec criterion 11). Nothing was removed, and ## Architecture is unchanged.
