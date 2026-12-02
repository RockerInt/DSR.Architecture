# Fitness Function Inventory

Created by FS-TESTING-GOVERNANCE-005. This is the committed list of every fitness function in the
repository, where CI runs it, and whether that job is a required check. It is machine-checked: the
single total line below must equal `.github/scripts/fitness-function-floor.txt`, and the floor cannot
drop without a matching drop here (`.github/scripts/check-fitness-floor.py`, run by the required
'Governance docs check' job).

Fitness-function test total: 113

## Scope rule

A fitness function is any xUnit test carrying `[Trait("Category", "FitnessFunction")]` (class level or
method level), plus the grep and script scanners listed in the second table. A test project counts
only if it is in `tests/` or `tools/`. A fitness function that is also a quarantined known defect
would carry `KnownDefect=REL-NNN`; none does today (no file that has the `FitnessFunction` trait
mentions `KnownDefect`), so the filter `Category=FitnessFunction&KnownDefect!~REL-` selects all of them.

## How the counts were obtained (section R.4: measured, not copied from the backlog)

1. Per project: `dotnet test <project> --list-tests --filter "Category=FitnessFunction&KnownDefect!~REL-"`,
   counting the listed test cases (theory rows count one each).
2. Cross-check: `grep -rl '"FitnessFunction"' tests tools --include='*.cs'` gives the files; their
   `[Fact]`/`[Theory]` and `[InlineData]` counts match the list.
3. `tools/` holds no fitness-function test.

| Project | Count | Notes |
| ------- | ----- | ----- |
| `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests` | 35 | 32 measured at the start of this FeatureSpec, plus the 3 FF-T07 self-test cases added by it (`TestingGovernancePhase4Tests.cs`: two `[InlineData]` rows and one `[Fact]`). |
| `tests/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests` | 72 | 17 files, 17 test classes (see below). |
| `tests/Dsr.Architecture.Application.Tests` | 6 | 3 files. |
| **Total** | **113** | |

## Fitness-function tests, per project

### EntityFramework.Tests (35), folder `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FitnessFunctions/`

| File | Tests | Identifiers |
| ---- | ----- | ----------- |
| `ArchitecturalFitnessTests.cs` | 7 | FF-001 to FF-007 |
| `ConcurrencySafetyFitnessTests.cs` | 4 | FF-008 to FF-011 |
| `QueryPlanFitnessTests.cs` | 8 | FF-063, FF-063b, FF-064 to FF-069 |
| `ReflectionEliminationFitnessTests.cs` | 7 | FF-020 to FF-026 |
| `TestingGovernanceFitnessTests.cs` | 3 | FF-T08, FF-T09, FF-T10 |
| `TestingGovernancePhase4Tests.cs` | 3 + 3 | FF-T01, FF-T06, FF-T07, plus the 3 FF-T07 self-test cases (new) |

### NATS.Tests (72), `tests/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests/`

| Test class | Tests |
| ---------- | ----- |
| `Bindings.BindingImmutabilityGuard` | 5 |
| `Bus.JetStreamEventPublisherTests` | 7 |
| `Bus.NatsCoreEventPublisherTests` | 2 |
| `Bus.NatsDeadLetterContractTests` | 4 |
| `Capabilities.CapabilityRuntimeIsolationGuard` | 1 |
| `Capabilities.NatsCapabilitySetTests` | 1 |
| `Configuration.NatsTransportBuilderIntegrationTests` | 1 |
| `Configuration.NatsTransportBuilderTests` | 8 |
| `Configuration.OptionsRuntimeIsolationGuard` | 4 |
| `Connection.ConnectionDescriptorImmutabilityGuard` | 8 |
| `Connection.ConnectionManagerPureExecutorGuard` | 4 |
| `Serialization.NatsMessageMapperTests` | 1 |
| `Startup.NatsInfrastructureDiscovererTests` | 3 |
| `Startup.NatsStartupOrchestratorTests` | 4 |
| `Subjects.NatsSubjectRuleEnforcerTests` | 14 |
| `Subscriptions.JetStreamSubscriptionHostTests` | 3 |
| `Subscriptions.NatsCoreSubscriptionHostTests` | 2 |

The NATS fitness functions are reflection and source checks. None of their files uses a Testcontainers
fixture or a broker, so they run without Docker.

### Application.Tests (6), `tests/Dsr.Architecture.Application.Tests/Pipeline/`

| Test class | Tests |
| ---------- | ----- |
| `BehaviorConstraintFitnessTests` | 3 |
| `BehaviorOrderingFitnessTests` | 1 |
| `OutboxOnlyDispatcherFitnessTests` | 2 |

## Where each fitness-function test runs in CI

"Required" means the job name is one of the 11 required status contexts: Build (All Projects); Unit Tests;
Integration Tests (Testcontainers); Dependency Direction (Cardinal Rule 1); Provider Leakage (Cardinal Rule 2);
Forbidden Patterns (Section F); Governance docs check; qgs; Sync-Over-Async Scanner (FF-004);
Reflection Scanner (FF-002); Internal Dependency Drift Check.

| Project | Workflow, job, step | Selection | Required |
| ------- | ------------------- | --------- | -------- |
| EF.Tests | `ci.yml`, 'Unit Tests', "Run EF Tests (Unit + FitnessFunction)" | whole project, `KnownDefect!~REL-` | Yes |
| EF.Tests | `ci.yml`, 'Unit Tests', "Fitness function count guard (floor)" | `Category=FitnessFunction&KnownDefect!~REL-` | Yes (count floor) |
| EF.Tests | `architecture-gates.yml`, 'Architectural Fitness Functions', "Run Architectural Fitness Functions" | `Category=FitnessFunction&KnownDefect!~REL-` | No (not one of the 11) |
| EF.Tests | `architecture-gates.yml`, 'Unit & Integration Tests', "Run tests with coverage" | whole project, `KnownDefect!~REL-` | No (not one of the 11) |
| Application.Tests | `ci.yml`, 'Unit Tests', "Run Application Tests (full suite)" | whole project, `KnownDefect!~REL-` | Yes |
| Application.Tests | `ci.yml`, 'Unit Tests', "Fitness function count guard (floor)" | `Category=FitnessFunction&KnownDefect!~REL-` | Yes (count floor) |
| NATS.Tests | `ci.yml`, 'Integration Tests (Testcontainers)', "Run NATS Tests" | whole project, `KnownDefect!~REL-` | Yes |
| NATS.Tests | `ci.yml`, 'Unit Tests', "Fitness function count guard (floor)" | `Category=FitnessFunction&KnownDefect!~REL-` | Yes (count floor) |

`known-defects.yml` runs only quarantined tests (`KnownDefect=REL-NNN`) and controls (`Category=Contract`),
so it runs no fitness function. Before FS-TESTING-GOVERNANCE-005 all three projects were already
executed in full by required jobs; what was missing was this inventory and a guard that fails when the
number of executed fitness functions falls.

## Script and grep fitness checks

| Check | Workflow, job | Required |
| ----- | ------------- | -------- |
| FF-002 reflection scan (EF source) | `architecture-gates.yml`, 'Reflection Scanner (FF-002)' | Yes |
| FF-004 sync-over-async scan (EF source) | `architecture-gates.yml`, 'Sync-Over-Async Scanner (FF-004)' | Yes |
| Dependency direction (Cardinal Rule 1) | `ci.yml`, 'Dependency Direction (Cardinal Rule 1)' | Yes |
| Provider leakage (Cardinal Rule 2) | `ci.yml`, 'Provider Leakage (Cardinal Rule 2)' | Yes |
| Forbidden patterns (Section F) | `ci.yml`, 'Forbidden Patterns (Section F)' | Yes |
| Internal dependency drift | `architecture-gates.yml`, 'Internal Dependency Drift Check' | Yes |
| Fitness floor and inventory consistency | `ci.yml`, 'Governance docs check', "Fitness floor guard (non-decreasing)" | Yes |
