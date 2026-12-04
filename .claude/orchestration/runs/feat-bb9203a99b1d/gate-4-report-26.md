## Skill Decisions
| skill_name | decision | rule_cited |
|------------|----------|------------|
| abstraction-designer | APPROVE | §E.2: three interfaces replace MediatR's `IRequestHandler`, `IPipelineBehavior` and `IMediator` one for one, and the remediation adds no new type. |
| abstraction-leakage-detector | APPROVE | Cardinal Rule 2 / §E.4: no provider, HTTP or JSON types in Application. `IServiceProvider` appears only in internal types. The remediation touches only DI registration and doc comments. |
| agent-experience-designer | APPROVE | Unique constraint 2 (structured XML docs): all 8 public behavior `HandleAsync` methods now carry `/// <inheritdoc />`, which resolves to the documented `IUseCaseBehavior<,>.HandleAsync`. The earlier PROPOSE is resolved. |
| api-currency-verifier | APPROVE | `TryAddEnumerable(ServiceDescriptor.Transient(open, open))` and `TryAddTransient` are current MS.DI patterns (Tier 2; not checked on the web). |
| api-design-standards | PROPOSE (overridden, see Conflicts) | Rule 1 (no `Handle` prefix) vs `HandleAsync`, which is fixed by ADR-REL-020 and Gate 1. Rule 5 still applies to the internal `UseCaseInvokerRegistry`, which sits in `UseCaseInvoker.cs`; splitting it out is advisory. |
| breaking-change-pipeline | APPROVE | Hard Constraint 6 (stealth breaks) is resolved. Calling `AddDsrApplication` more than once now registers the dispatcher and each behavior once. This matches MediatR 14.0.0 on ed0db43, confirmed by running it (8 descriptors after 1 call and 8 after 2) and recorded in the ADR-REL-020 implementation section, lines 182-186. The rest is a §R.1-covered major break with an accepted ADR, release notes and package validation. |
| cache-correctness | APPROVE | Not activated. |
| cognitive-load-budget | APPROVE | Soft caps hold, and the remediation adds no surface. |
| compiled-query-stability | APPROVE | Not activated. |
| concurrency-safety | APPROVE | §F.2 / §G: the remediation adds no new await or sync-over-async. The new async fact uses `ConfigureAwait(false)`, which is allowed in tests. |
| dependency-direction-enforcer | APPROVE | Cardinal Rule 1: the remediation changes no csproj/props edges. The MediatR edges are only removed. |
| event-contract-stability | APPROVE | No event schema change. |
| expression-translation-safety | APPROVE | Not activated. |
| failure-mode-validator | APPROVE | Idempotency and transaction boundary: the second registration no longer nests Idempotency/Transaction or dispatches domain events twice. `Repeated_Registration_Runs_Each_Behavior_Once_Per_Dispatch` asserts `Recorder.Names` equals `ExpectedCommandOrder` exactly. REL-061 is unchanged. |
| feature-flag-lifecycle | APPROVE | No flags and no `[Obsolete]`. |
| hot-path-optimizer | APPROVE | The benchmark evidence is unchanged (95.3% / 91.3% time). The registration-time change does not affect `SendAsync`. |
| observability-standards | APPROVE | Names and templates are unchanged. CA1848 in the bridge remains a Tier 2 advisory. |
| over-engineering-guard | APPROVE | §E.2: the remediation adds no new abstraction, option or package. |
| provider-convergence | APPROVE | providers []. |
| query-shape-validator | APPROVE | Not activated. |
| system-simplifier | PROPOSE (non-blocking) | §H: the advisories carried over from the first report are listed under T2 below. |
| test-contract-enforcer | APPROVE | Hard Constraint 1 / §R.5. Two regression facts were added to `/Users/jjimenez/Code/DSR.Architecture/tests/Dsr.Architecture.Application.Tests/Dispatching/UseCaseDispatcherCompositionTests.cs`. They run on the real MS.DI container with ValidateOnBuild/ValidateScopes and are shown RED before the fix (16 descriptors; pipeline nested twice) and GREEN after. They run in the required "Run Application Tests (full suite)" job. The re-runs are green across the solution, the fitness guard shows 120 ≥ 113, and the known-defects verdict is OK: the same 126 tests still fail with unchanged messages. |
| testing-ai-safety | APPROVE | Not activated. |
| testing-cache | APPROVE | Not activated. |
| testing-concurrency | APPROVE | K.2.1–K.2.3, K.2.6: the new facts use a fixed key "key-1", have no delay, no static mutable state, and build their own container. |
| testing-eda | APPROVE | No new EDA tests. The existing bridge idempotency fact (two deliveries) is unchanged. |
| testing-governance | APPROVE | K.2.7–K.2.9: FluentAssertions `Equal`, no skips, no catch blocks, `[Trait("Category","Integration")]`. Existing facts and the `ExpectedCommandOrder`/`ExpectedQueryOrder` arrays are unchanged, so no assertion is weakened. |
| testing-harness | APPROVE | K.2.4 / K.3.1: `Host.Build(registrationCalls)` defaults to 1, so the existing facts are unchanged. The singleton recorder is scoped to each container. |
| testing-observability | APPROVE | K.3.4 is not triggered. |
| testing-persistence | APPROVE | Untouched. |

**Previous Required Actions**
1. Idempotent registration in `/Users/jjimenez/Code/DSR.Architecture/src/Dsr.Architecture.Application/DependencyInjection.cs` — **DONE**.
   - `TryAddTransient<IUseCaseDispatcher, UseCaseDispatcher>()` is in place.
   - Each of the 8 open behaviors is registered with `TryAddEnumerable(ServiceDescriptor.Transient(typeof(IUseCaseBehavior<,>), typeof(XBehavior<,>)))` in the pinned order: Validation, Authorization, Logging, Metrics, ExceptionHandling, Idempotency, Transaction, DomainEventDispatch.
   - The registry merge (`AddUseCaseHandlers`) is unchanged, and there is no public surface change.
   - The doc comment adds one sentence.
   - MediatR parity was confirmed by running the parent commit, not by reading code (§R.4), and is recorded in the ADR.
2. Regression facts — **DONE**.
   - `Repeated_Registration_Registers_Each_Behavior_Once_In_Pinned_Order` checks the exact 8-type sequence.
   - `Repeated_Registration_Runs_Each_Behavior_Once_Per_Dispatch` checks that recorded names equal `ExpectedCommandOrder`.
   - Both were RED before the fix and GREEN after, and the required re-runs were done.
   - The FluentValidation scan does not duplicate validators: Validation is recorded once in the dispatch fact.
3. `/// <inheritdoc />` on the public `HandleAsync` of all 8 behaviors — **DONE**. A grep showed it on the line above `HandleAsync` in every file.

**Scope check.** All 71 cumulative diff paths appear in the union of `MicroPlan.Files` across micro-plan-v2 and micro-plan-v3; none is unplanned. The remediation edits no CLAUDE.md, adds no `NoWarn`, and keeps the RUC/RDC attributes unchanged. No unapproved public surface was added.

**§R.2.** The change is still correctly framed as an L3 contract change under the accepted ADR-REL-020, not as a defect fix. The repeated-registration behavior now matches MediatR, so the "behavior-preserving" claim of Macro step 10 holds.

## Conflicts
- **api-design-standards vs breaking-change-pipeline / ADR-REL-020** (`HandleAsync` vs rule 1, "no Handle prefix"). Winner: the accepted ADR-REL-020 signature and the maintainer's Gate 1 ruling (§R.1, §I.5). Priority order: 2 compatibility (mechanical migration) and 3 internal consistency outrank 5 AI usability.
- **agent-experience-designer (constraint 3) vs ADR-REL-020 decision 14** (`InvalidOperationException` for an unregistered use case). Winner: decision 14. This is a configuration error, so it should fail loudly. Priority order: 1 correctness outranks 5 AI usability.
- **FeatureSpec criterion 9 text ("published ... Analyzers") vs the package-validation.md evidence (never published).** Winner: the evidence (§R.4). The maintainer corrects the criterion text later. Priority order: 1 correctness outranks 6 ergonomics.
- The earlier conflict between failure-mode-validator, breaking-change-pipeline and test-contract-enforcer on one side and the non-idempotent `AddTransient` registration on the other is resolved by RA1 and RA2 (priority 1, correctness). It is no longer active.

## Tier Mapping
- T0: [Cardinal Rules C.1–C.5: no violation (C.3/C.5 covered by §R.1 via accepted ADR-REL-020 plus release notes); §R.5: real MS.DI container, failing-first regression facts shown RED then GREEN, no weakened assertions, no skips, quarantined repros still fail with unchanged reasons (126); K.2.1–K.2.15 satisfied by the new facts; IEG tiers are declared by the testers and measured at Gate 5]
- T1: [public API surface growth: 3 interfaces approved at Gate 1, and the remediation adds none; performance: no regression; repeated-registration stealth change: resolved (RA1/RA2 DONE); FeatureSpec criterion 2 XML docs: resolved (RA3 DONE)]
- T2: [split the internal `UseCaseInvokerRegistry` into its own file; use LoggerMessage for the CA1848 sites in `UseCaseConsumerDispatcher`; observe ExceptionHandling directly in a composition test; in the PR description, state the deviation-3 discrimination argument and the K.3.3 behavior-unit-test justification; move the stale CLAUDE.md §J "Directory.Packages.props missing" entry to the backlog; the maintainer should correct the criterion 9 "published Analyzers" wording; optionally re-run the benchmark baseline on SDK 10.0.404 for a like-for-like build]

## Final Decision
APPROVE

## Required Actions
- Make `AddDsrApplication` idempotent: `TryAddTransient` for the dispatcher and `TryAddEnumerable` for the 8 behaviors in pinned order — status: DONE
- Add regression facts through the real container: after repeated registration there are exactly 8 behavior descriptors in pinned order and each behavior runs once per dispatch; shown RED then GREEN; re-runs done — status: DONE
- Add `/// <inheritdoc />` to the public `HandleAsync` of the 8 behaviors — status: DONE
