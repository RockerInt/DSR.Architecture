# EF Refactor Plan v7.1 — Runtime Truth & Query Safety Layer

> **Evolution of:** [v7.0](./EF-Refactor-Plan7.md) (Governance & Human-Factor Resilience Layer)
> **Based on:** [v3.0–v7.0](./EF-Refactor-Plan3.md), [Project Review](./EF-Project-Review.md)
> **Focus:** Runtime correctness verification, query contracts, data drift detection, cost governance
> **Audience:** CTO, Tech Leads, SRE Leads, Senior Engineers
> **Team assumption:** 2–6 senior engineers

---

## Table of Contents

1. [Executive Summary](#1-executive-summary)
2. [Runtime Truth Verification](#2-runtime-truth-verification)
3. [Query Contract System](#3-query-contract-system)
4. [Specification Impact Analysis](#4-specification-impact-analysis)
5. [Data Drift Detection](#5-data-drift-detection)
6. [Query Cost Governance](#6-query-cost-governance)
7. [Integration with Existing Plans](#7-integration-with-existing-plans-v6--v70)
8. [Failure Scenarios](#8-failure-scenarios)
9. [Implementation Roadmap](#9-implementation-roadmap)

---

## 1. Executive Summary

Plans v3–v6 built the technical antifragile layer. Plan v7.0 built the organizational governance layer. Both assume that **the system's observable behavior matches its intended behavior**.

**That assumption is never verified at scale.**

The `ShadowSpecificationExecutor` (v5) validates old-vs-new pipeline results during migration. But once migration completes, there is no permanent mechanism to detect:

- A query silently returning fewer rows after an EF upgrade
- Data distribution changes that invalidate performance assumptions
- Specification changes that break downstream consumers without compile-time errors
- Gradual query cost growth that stays below alert thresholds individually but compounds across the system

This plan introduces the **Runtime Truth & Query Safety Layer** — a set of lightweight, always-on mechanisms that continuously verify that production queries behave as intended, that specifications have formal contracts, and that query costs stay within budget.

**Core thesis:** A well-governed system (v7.0) with antifragile infrastructure (v6) can still drift silently if runtime behavior is not continuously verified against explicit expectations.

---

## 2. Runtime Truth Verification

### 2.1 Architecture Overview

```
                         Production Traffic
                               │
                               ▼
                    ┌─────────────────────┐
                    │  SpecificationEval   │
                    │  (primary pipeline)  │
                    └─────────┬───────────┘
                              │
                    ┌─────────▼───────────┐
                    │   TruthVerifier      │◄── Sampling gate (1–5% traffic)
                    │   (async, non-       │
                    │    blocking)         │
                    └──┬──────────────┬────┘
                       │              │
              ┌────────▼────┐   ┌─────▼──────────┐
              │ Shadow      │   │ Contract        │
              │ Re-Execute  │   │ Validator       │
              │ (alt query  │   │ (shape/         │
              │  strategy)  │   │  cardinality)   │
              └──────┬──────┘   └─────┬───────────┘
                     │                │
              ┌──────▼────────────────▼───┐
              │   Mismatch Store          │
              │   (append-only log +      │
              │    OpenTelemetry events)   │
              └───────────────────────────┘
```

### 2.2 The TruthVerifier

The `TruthVerifier` evolves the existing `ShadowSpecificationExecutor` pattern into a permanent, post-migration verification mechanism.

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Verification;

/// <summary>
/// VERIFY-005: Runtime Truth Verification
///
/// Samples a percentage of production queries and re-executes them
/// using an alternative strategy to detect silent correctness drift.
/// Always returns the primary result — verification is fire-and-forget.
/// </summary>
public sealed class RuntimeTruthVerifier : ISpecificationEvaluatorDecorator
{
    private readonly ISpecificationEvaluator _inner;
    private readonly ITruthVerificationStrategy _strategy;
    private readonly TruthVerificationOptions _options;
    private readonly IMismatchStore _mismatchStore;
    private readonly ILogger<RuntimeTruthVerifier> _logger;
    private readonly Random _sampler = new();

    private static readonly Meter _meter = new("Dsr.Architecture.Persistence.Truth", "1.0");
    private static readonly Counter<long> _verificationsRun =
        _meter.CreateCounter<long>("persistence.truth.verifications_total");
    private static readonly Counter<long> _mismatchesDetected =
        _meter.CreateCounter<long>("persistence.truth.mismatches_total");

    public async Task<IReadOnlyList<TAggregate>> ExecuteListAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var result = await _inner.ExecuteListAsync(context, spec, ct);

        if (ShouldVerify(spec))
        {
            // Fire-and-forget: never block the caller
            _ = Task.Run(() => VerifyAsync(context, spec, result, ct), CancellationToken.None);
        }

        return result;
    }

    private bool ShouldVerify<TId, TAggregate>(ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (!_options.Enabled) return false;

        // Critical specs always verify at configured rate
        if (spec is ICriticalSpecification)
            return _sampler.NextDouble() < _options.CriticalSampleRate; // default: 5%

        // Standard specs at lower rate
        return _sampler.NextDouble() < _options.StandardSampleRate;     // default: 1%
    }

    private async Task VerifyAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        IReadOnlyList<TAggregate> primaryResult,
        CancellationToken ct)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        try
        {
            _verificationsRun.Add(1, new("spec_type", spec.GetType().Name));

            // Re-execute with alternative strategy (raw SQL, different compilation, etc.)
            var shadowResult = await _strategy.ExecuteAlternativeAsync(context, spec, ct);

            var comparison = CompareResults(primaryResult, shadowResult, spec);
            if (!comparison.IsMatch)
            {
                _mismatchesDetected.Add(1, new("spec_type", spec.GetType().Name),
                                            new("mismatch_type", comparison.MismatchType));

                await _mismatchStore.RecordAsync(new TruthMismatch
                {
                    Timestamp = DateTimeOffset.UtcNow,
                    SpecificationType = spec.GetType().FullName!,
                    PrimaryResultCount = primaryResult.Count,
                    ShadowResultCount = shadowResult.Count,
                    MismatchType = comparison.MismatchType,
                    Details = comparison.Details,
                    SpecFingerprint = SpecificationFingerprint.Compute(spec)
                });
            }
        }
        catch (Exception ex)
        {
            // Verification failures NEVER affect production
            _logger.LogWarning(ex, "Truth verification failed for {SpecType} — this is non-blocking",
                spec.GetType().Name);
        }
    }
}
```

### 2.3 Verification Strategies

The `ITruthVerificationStrategy` interface allows pluggable comparison approaches:

| Strategy | What It Does | When to Use |
| --- | --- | --- |
| `DynamicReExecutionStrategy` | Re-runs the spec as a non-compiled LINQ query | Detect compiled query cache staleness |
| `RawSqlStrategy` | Executes a hand-written SQL equivalent (from contract) | Detect EF translation drift |
| `SnapshotComparisonStrategy` | Compares current result against a recent known-good snapshot | Detect data drift affecting results |

```csharp
public interface ITruthVerificationStrategy
{
    Task<IReadOnlyList<TAggregate>> ExecuteAlternativeAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;
}
```

### 2.4 Sampling Strategy & Safety Constraints

| Parameter | Default | Configurable Via |
| --- | --- | --- |
| `StandardSampleRate` | 1% (0.01) | `appsettings.json`, env var `TRUTH_SAMPLE_RATE` |
| `CriticalSampleRate` | 5% (0.05) | `appsettings.json`, env var `TRUTH_CRITICAL_SAMPLE_RATE` |
| `MaxConcurrentVerifications` | 3 | Prevents DB overload via `SemaphoreSlim` |
| `VerificationTimeoutMs` | 5000 | Shadow query killed after 5s — never slower than production |
| `CooldownPerSpecMs` | 30000 | Same spec type not re-verified within 30s |

**DB protection rules:**
- Verification queries run with `CommandTimeout = min(5s, primary_timeout / 2)`
- All verification queries use `AsNoTracking()` — zero change-tracker overhead
- If verification queue depth > `MaxConcurrentVerifications`, new verifications are dropped (not queued)
- Circuit breaker: if >10 verification timeouts in 1 minute, verification auto-disables for 5 minutes

### 2.5 Mismatch Store

Mismatches are stored in two channels:

1. **Structured log** (always on): `ILogger` with `EventId = 50001`, structured properties for Seq/Loki/CloudWatch parsing
2. **Persistent store** (optional): append-only table `_TruthMismatches` in the application database, or external store

```csharp
public sealed record TruthMismatch
{
    public DateTimeOffset Timestamp { get; init; }
    public string SpecificationType { get; init; }
    public int PrimaryResultCount { get; init; }
    public int ShadowResultCount { get; init; }
    public string MismatchType { get; init; }    // "count", "content", "order", "scalar"
    public string Details { get; init; }          // JSON diff summary
    public string SpecFingerprint { get; init; }  // For grouping
}
```

### 2.6 Alerting Rules

| Condition | Severity | Alert Channel |
| --- | --- | --- |
| Any mismatch on `ICriticalSpecification` | **P1** | PagerDuty immediate |
| >5 mismatches on same spec type in 1 hour | **P2** | PagerDuty + #incidents |
| Mismatch rate >2% of verified queries (rolling 1h) | **P2** | #incidents |
| Verification circuit breaker tripped | **P3** | #engineering |

---

## 3. Query Contract System

### 3.1 Concept

Every critical specification declares a **contract** — an explicit set of expectations about what the query returns. Contracts are verified both at CI time (via golden tests) and at runtime (via the TruthVerifier).

### 3.2 Contract Definition (Code-First)

Contracts are defined as attributes or interface implementations on specifications:

```csharp
/// <summary>
/// Marker interface for specifications with explicit runtime contracts.
/// </summary>
public interface IContractedSpecification<TId, TAggregate> : ISpecification<TId, TAggregate>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    /// <summary>
    /// Returns the contract that defines expected behavior for this specification.
    /// </summary>
    QueryContract GetContract();
}

public sealed record QueryContract
{
    /// <summary>Cardinality: Single, Optional, Bounded(max), Unbounded.</summary>
    public required CardinalityExpectation Cardinality { get; init; }

    /// <summary>Required fields that must be non-null in every result.</summary>
    public IReadOnlyList<string> RequiredFields { get; init; } = [];

    /// <summary>Invariants that must hold on the result set.</summary>
    public IReadOnlyList<IResultInvariant> Invariants { get; init; } = [];

    /// <summary>Expected SQL shape hint (optional, for translation verification).</summary>
    public string? ExpectedSqlContains { get; init; }

    /// <summary>Maximum acceptable execution time in milliseconds.</summary>
    public int? MaxExecutionTimeMs { get; init; }

    /// <summary>Contract version — increment on breaking changes.</summary>
    public int Version { get; init; } = 1;
}

public abstract record CardinalityExpectation
{
    public sealed record Single : CardinalityExpectation;
    public sealed record Optional : CardinalityExpectation;
    public sealed record Bounded(int MaxResults) : CardinalityExpectation;
    public sealed record Unbounded : CardinalityExpectation;
}
```

### 3.3 Built-in Invariants

```csharp
public interface IResultInvariant
{
    string Name { get; }
    bool Validate<T>(IReadOnlyList<T> results);
    string DescribeViolation<T>(IReadOnlyList<T> results);
}

// Built-in invariants:
public sealed class NoDuplicatesInvariant<TKey> : IResultInvariant { /* by key selector */ }
public sealed class SortedInvariant<TKey> : IResultInvariant { /* by property, asc/desc */ }
public sealed class NonEmptyInvariant : IResultInvariant { /* at least 1 result */ }
public sealed class BoundedCountInvariant : IResultInvariant { /* max N results */ }
public sealed class FieldNonNullInvariant : IResultInvariant { /* specific field != null */ }
```

### 3.4 Example Usage

```csharp
public class ActiveOrdersByCustomerSpec : Specification<Guid, Order>,
    IContractedSpecification<Guid, Order>,
    ICriticalSpecification
{
    public ActiveOrdersByCustomerSpec(Guid customerId)
    {
        Query.Where(o => o.CustomerId == customerId && o.Status == OrderStatus.Active)
             .OrderByDescending(o => o.CreatedAt)
             .Include(o => o.LineItems);
    }

    public QueryContract GetContract() => new()
    {
        Cardinality = new CardinalityExpectation.Bounded(MaxResults: 1000),
        RequiredFields = ["CustomerId", "Status", "CreatedAt"],
        Invariants =
        [
            new SortedInvariant<DateTime>(o => o.CreatedAt, descending: true),
            new NoDuplicatesInvariant<Guid>(o => o.Id),
            new FieldNonNullInvariant(nameof(Order.LineItems))
        ],
        MaxExecutionTimeMs = 500,
        Version = 1
    };
}
```

### 3.5 Validation Levels

#### CI-Level Validation

A Roslyn analyzer `DSR100` (or test-time validation) ensures:

| Check | Enforcement |
| --- | --- |
| All `ICriticalSpecification` implementations also implement `IContractedSpecification` | Compile error |
| `CardinalityExpectation` matches specification's `ResultCardinality` | Compile warning |
| `MaxExecutionTimeMs` is set for all bounded/unbounded contracts | Compile warning |
| Contract version is incremented when spec criteria change | CI gate (via git diff analysis) |

#### Runtime Validation

The `ContractValidator` runs inside the `RuntimeTruthVerifier`:

```csharp
internal sealed class ContractValidator
{
    public ContractValidationResult Validate<TId, TAggregate>(
        IContractedSpecification<TId, TAggregate> spec,
        IReadOnlyList<TAggregate> results,
        TimeSpan executionTime)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var contract = spec.GetContract();
        var violations = new List<string>();

        // Cardinality check
        switch (contract.Cardinality)
        {
            case CardinalityExpectation.Single when results.Count != 1:
                violations.Add($"Expected single result, got {results.Count}");
                break;
            case CardinalityExpectation.Bounded b when results.Count > b.MaxResults:
                violations.Add($"Expected at most {b.MaxResults}, got {results.Count}");
                break;
        }

        // Execution time check
        if (contract.MaxExecutionTimeMs.HasValue &&
            executionTime.TotalMilliseconds > contract.MaxExecutionTimeMs.Value)
        {
            violations.Add($"Execution time {executionTime.TotalMilliseconds:F0}ms " +
                           $"exceeds budget {contract.MaxExecutionTimeMs}ms");
        }

        // Invariant checks
        foreach (var invariant in contract.Invariants)
        {
            if (!invariant.Validate(results))
                violations.Add(invariant.DescribeViolation(results));
        }

        return new ContractValidationResult(violations);
    }
}
```

### 3.6 Versioning & Breaking Change Detection

| Change Type | Version Impact | Detection |
| --- | --- | --- |
| New filter criterion added | **Breaking** — must increment version | CI diff analysis on spec constructors |
| Include added/removed | **Breaking** — shape changes | CI diff analysis |
| Ordering changed | **Breaking** — invariant may fail | CI diff analysis |
| MaxResults increased | Non-breaking | No action |
| New invariant added | Non-breaking (tighter contract) | No action |
| Invariant removed | **Breaking** (looser contract) | CI warning |

CI gate script:

```yaml
- name: Contract version check
  run: |
    # Detect specs with changed criteria but unchanged contract version
    CHANGED_SPECS=$(git diff origin/main --name-only | grep -E "Spec(ification)?\.cs$")
    for spec in $CHANGED_SPECS; do
      if git diff origin/main -- "$spec" | grep -qE "(Query\.(Where|Include|OrderBy)|GetContract)"; then
        VERSION_CHANGED=$(git diff origin/main -- "$spec" | grep -c "Version\s*=")
        if [ "$VERSION_CHANGED" -eq 0 ]; then
          echo "::warning::$spec has criteria changes but contract version was not updated"
        fi
      fi
    done
```

---

## 4. Specification Impact Analysis

### 4.1 Dependency Graph

Every specification's consumers are mapped via a build-time Roslyn analyzer + runtime telemetry.

```
┌────────────────────────────────────────────────────────────┐
│                Specification Dependency Graph               │
├────────────────────────────────────────────────────────────┤
│                                                            │
│  ActiveOrdersByCustomerSpec                                │
│    ├── OrdersController.GetActive()     [HTTP endpoint]    │
│    ├── OrderSummaryQuery (MediatR)      [CQRS handler]     │
│    ├── MonthlyReportJob.Execute()       [Background job]   │
│    └── OrderCacheWarmer.Warm()          [Cache warmer]     │
│                                                            │
│  ProductsByCategorySpec                                    │
│    ├── CatalogController.Browse()       [HTTP endpoint]    │
│    └── SearchIndexRebuildJob.Execute()  [Background job]   │
│                                                            │
└────────────────────────────────────────────────────────────┘
```

### 4.2 Build-Time Analysis (Roslyn Analyzer DSR101)

The analyzer scans the solution for all usages of each specification type:

```csharp
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SpecificationImpactAnalyzer : DiagnosticAnalyzer
{
    // DSR101: Specification has multiple consumers — changes require impact review
    private static readonly DiagnosticDescriptor HighImpactChange = new(
        id: "DSR101",
        title: "High-impact specification change",
        messageFormat: "Specification '{0}' is used by {1} consumers. " +
                       "Changes to criteria/includes/ordering require review from all consumer owners.",
        category: "Architecture",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    // DSR102: Specification behavior change detected
    private static readonly DiagnosticDescriptor BehaviorChange = new(
        id: "DSR102",
        title: "Specification behavior change",
        messageFormat: "Specification '{0}' has modified {1}. " +
                       "This affects {2} downstream consumer(s). Contract version update required.",
        category: "Architecture",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);
}
```

### 4.3 Runtime Dependency Tracking

At runtime, the `SpecificationUsageTelemetry` middleware records which specification types are executed from which call sites:

```csharp
internal sealed class SpecificationUsageTelemetry
{
    private static readonly Meter _meter = new("Dsr.Architecture.Persistence.Specs", "1.0");

    // Tracks: spec_type × caller_type × caller_method
    private static readonly Counter<long> _specUsage =
        _meter.CreateCounter<long>("persistence.specification.usage",
            description: "Specification execution count by type and caller");

    public void RecordUsage<TSpec>(string callerType, string callerMethod)
    {
        _specUsage.Add(1,
            new("spec_type", typeof(TSpec).Name),
            new("caller_type", callerType),
            new("caller_method", callerMethod));
    }
}
```

This data feeds into:
- Grafana dashboard showing the spec dependency graph
- CI gate that queries the runtime telemetry store to warn on high-impact changes

### 4.4 CI Impact Gate

```yaml
# In architecture-gates.yml
- name: Specification impact analysis
  run: |
    CHANGED_SPECS=$(git diff origin/main --name-only -- 'src/**/*Spec*.cs' 'src/**/*Specification*.cs')
    for spec in $CHANGED_SPECS; do
      SPEC_NAME=$(basename "$spec" .cs)
      # Count references across the solution (excluding test projects)
      CONSUMER_COUNT=$(grep -rl "$SPEC_NAME" src/ --include="*.cs" \
        | grep -v "Tests/" | grep -v "$spec" | wc -l | tr -d ' ')
      if [ "$CONSUMER_COUNT" -gt 2 ]; then
        echo "::warning file=$spec::HIGH IMPACT: $SPEC_NAME is used by $CONSUMER_COUNT consumers. Ensure all consumer owners have reviewed."
      fi
    done
```

---

## 5. Data Drift Detection

### 5.1 Architecture

The Data Drift Detector is a `BackgroundService` that periodically executes lightweight diagnostic queries to detect changes in data distribution that could affect query performance or correctness.

```
┌──────────────────────────────────────────────────┐
│              DataDriftDetector                    │
│              (BackgroundService)                  │
├──────────────────────────────────────────────────┤
│                                                  │
│  ┌──────────────┐  ┌──────────────┐              │
│  │  Baseline     │  │  Current     │              │
│  │  Snapshot     │  │  Snapshot    │              │
│  │  (stored)     │  │  (computed)  │              │
│  └──────┬───────┘  └──────┬───────┘              │
│         │                 │                      │
│         └────────┬────────┘                      │
│                  ▼                               │
│         ┌──────────────┐                         │
│         │  Drift        │                        │
│         │  Calculator   │──► Alerts              │
│         └──────────────┘    Metrics              │
│                             Logs                 │
└──────────────────────────────────────────────────┘
```

### 5.2 Tracked Metrics Per Entity/Table

| Metric | SQL | Drift Signal |
| --- | --- | --- |
| **Row count** | `SELECT COUNT(*) FROM [Table]` | >20% change from baseline |
| **Null rate per column** | `SELECT AVG(CASE WHEN [Col] IS NULL THEN 1.0 ELSE 0.0 END)` | >10 percentage-point shift |
| **Distinct value count** (enums/status) | `SELECT COUNT(DISTINCT [StatusCol])` | New values appearing |
| **Top-N value distribution** | `SELECT [StatusCol], COUNT(*) GROUP BY [StatusCol] ORDER BY COUNT(*) DESC` | Distribution shift >15% |
| **Join selectivity** | `SELECT AVG(child_count) FROM (SELECT COUNT(*) child_count FROM [Child] GROUP BY [ParentId])` | >30% change |
| **Date range span** | `SELECT MIN([DateCol]), MAX([DateCol])` | Unexpected gaps or jumps |

### 5.3 Baseline Learning

```csharp
public sealed class DataDriftBaseline
{
    public string EntityType { get; init; }
    public DateTimeOffset CapturedAt { get; init; }
    public long RowCount { get; init; }
    public Dictionary<string, double> NullRates { get; init; }        // column → rate
    public Dictionary<string, int> DistinctCounts { get; init; }      // column → count
    public Dictionary<string, Dictionary<string, long>> Distributions { get; init; } // column → value → count
    public Dictionary<string, double> JoinSelectivities { get; init; } // relation → avg
}
```

**Baseline strategy:**
1. **Initial baseline**: captured on first deployment with drift detection enabled
2. **Rolling baseline**: updated weekly using exponential moving average (α = 0.3) — adapts to organic growth while detecting sudden shifts
3. **Manual reset**: `dotnet drift-baseline reset --entity Order` CLI command for post-migration resets
4. **Storage**: JSON file in blob storage or a dedicated `_DriftBaselines` table

### 5.4 Anomaly Detection & Thresholds

| Anomaly | Detection Rule | Severity |
| --- | --- | --- |
| Row count spike/drop | `abs(current - baseline) / baseline > 0.20` | P3 (warning) |
| Row count explosion | `current / baseline > 5.0` | P2 (alert) |
| New enum/status value | `current_distinct > baseline_distinct` | P3 (info — may be expected) |
| Null rate shift | `abs(current_null_rate - baseline_null_rate) > 0.10` | P2 (possible schema drift) |
| Join fan-out increase | `current_avg / baseline_avg > 1.30` | P2 (N+1 risk, performance) |
| Distribution collapse | One value >90% of rows (previously <70%) | P3 (query optimizer may change plan) |

### 5.5 Integration with Observability

```csharp
private static readonly Meter _meter = new("Dsr.Architecture.Persistence.Drift", "1.0");

// Per-entity gauges
_meter.CreateObservableGauge("persistence.drift.row_count",
    () => _currentSnapshots.Select(s =>
        new Measurement<long>(s.RowCount, new("entity", s.EntityType))));

_meter.CreateObservableGauge("persistence.drift.deviation_pct",
    () => _deviations.Select(d =>
        new Measurement<double>(d.DeviationPercent,
            new("entity", d.EntityType), new("metric", d.MetricName))));

// Alert counter
private static readonly Counter<long> _driftAlerts =
    _meter.CreateCounter<long>("persistence.drift.alerts",
        description: "Data drift anomalies detected");
```

**Grafana dashboard panels:**
- Row count trends per entity (time series)
- Null rate heatmap across columns
- Distribution pie charts for status/enum columns
- Drift alert timeline

### 5.6 Execution Frequency & Safety

| Parameter | Value | Rationale |
| --- | --- | --- |
| Check interval | Every 6 hours | Balance between freshness and DB load |
| Query timeout | 10 seconds per metric query | Kill slow diagnostic queries |
| Max entities per run | 20 | Prevent unbounded scan |
| Stagger between entities | 500ms | Avoid burst of diagnostic queries |
| Read-only isolation | `IsolationLevel.ReadUncommitted` | No locks, approximate counts are fine |

---

## 6. Query Cost Governance

### 6.1 Cost Model

Every specification execution emits cost metrics:

```csharp
public sealed record QueryCostSnapshot
{
    public string SpecificationType { get; init; }
    public string SpecFingerprint { get; init; }
    public TimeSpan ExecutionTime { get; init; }
    public long RowsReturned { get; init; }
    public long? RowsScanned { get; init; }    // From EF interceptor or STATISTICS IO
    public long? LogicalReads { get; init; }   // From SET STATISTICS IO ON (SQL Server)
    public bool UsedCompiledQuery { get; init; }
    public DateTimeOffset Timestamp { get; init; }
}
```

### 6.2 Cost Tracking via EF Interceptor

```csharp
/// <summary>
/// EF Core interceptor that captures query cost metrics without
/// affecting query execution.
/// </summary>
public sealed class QueryCostInterceptor : DbCommandInterceptor
{
    private static readonly Meter _meter = new("Dsr.Architecture.Persistence.Cost", "1.0");
    private static readonly Histogram<double> _queryDuration =
        _meter.CreateHistogram<double>("persistence.query.duration_ms",
            description: "Query execution duration in milliseconds");
    private static readonly Histogram<long> _queryRows =
        _meter.CreateHistogram<long>("persistence.query.rows_returned",
            description: "Number of rows returned by query");

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken ct)
    {
        var specType = ExtractSpecTypeFromCommandTag(command);
        var duration = eventData.Duration.TotalMilliseconds;

        _queryDuration.Record(duration,
            new("spec_type", specType),
            new("compiled", IsCompiledQuery(command)));
        _queryRows.Record(result.RecordsAffected >= 0 ? result.RecordsAffected : 0,
            new("spec_type", specType));

        return await base.ReaderExecutedAsync(command, eventData, result, ct);
    }
}
```

### 6.3 Query Budgets

Budgets are defined per specification (via contract) or globally:

| Budget Type | Default | Override Via |
| --- | --- | --- |
| **Global max execution time** | 2000ms | `appsettings.json` |
| **Per-spec max execution time** | `QueryContract.MaxExecutionTimeMs` | Contract definition |
| **Global max rows returned** | 10,000 | `appsettings.json` |
| **Per-spec max rows returned** | `CardinalityExpectation.Bounded.MaxResults` | Contract definition |
| **Global max cost per request** | Sum of all specs in a request ≤ 5000ms | Middleware aggregation |

### 6.4 Budget Enforcement

```
┌─────────────────────────────────────────────────────┐
│                Budget Enforcement                    │
├─────────────────────────────────────────────────────┤
│                                                     │
│  CI Level:                                          │
│  ┌───────────────────────────────────────────┐      │
│  │ Integration tests record query costs      │      │
│  │ Fitness function FF-008 asserts:          │      │
│  │   - No query exceeds its spec budget      │      │
│  │   - P95 latency doesn't regress >10%      │      │
│  │   - Total test-suite query cost stable    │      │
│  └───────────────────────────────────────────┘      │
│                                                     │
│  Runtime Level:                                     │
│  ┌───────────────────────────────────────────┐      │
│  │ QueryCostInterceptor records all costs    │      │
│  │ Budget violations → structured log warn   │      │
│  │ Sustained violations → P2 alert           │      │
│  │ Never blocks the query (observe-only)     │      │
│  └───────────────────────────────────────────┘      │
│                                                     │
└─────────────────────────────────────────────────────┘
```

### 6.5 Fitness Function FF-008: Query Cost Regression

```csharp
[Fact]
[Trait("Category", "FitnessFunction")]
public async Task FF008_QueryCostsMustNotRegress()
{
    // Arrange: run representative queries against test database
    var specs = DiscoverAllContractedSpecifications();
    var results = new List<(string SpecName, double P95Ms, long MaxRows)>();

    foreach (var spec in specs)
    {
        var costs = await ExecuteAndMeasure(spec, iterations: 10);
        results.Add((spec.GetType().Name, costs.P95Ms, costs.MaxRows));
    }

    // Assert: no spec exceeds its contract budget
    foreach (var (specName, p95, maxRows) in results)
    {
        var contract = GetContract(specName);
        if (contract?.MaxExecutionTimeMs != null)
        {
            Assert.True(p95 <= contract.MaxExecutionTimeMs * 1.10,
                $"{specName}: P95 {p95:F0}ms exceeds budget " +
                $"{contract.MaxExecutionTimeMs}ms (+10% tolerance)");
        }
    }

    // Assert: total query cost hasn't grown more than 10% from baseline
    var totalP95 = results.Sum(r => r.P95Ms);
    var baseline = LoadCostBaseline(); // from checked-in file
    Assert.True(totalP95 <= baseline.TotalP95Ms * 1.10,
        $"Total query cost {totalP95:F0}ms exceeds baseline " +
        $"{baseline.TotalP95Ms:F0}ms by more than 10%");
}
```

### 6.6 Gradual Degradation Prevention

The most insidious cost problem is not a single expensive query — it's many queries each getting 5% slower every month. The cost governance system detects this via:

1. **Weekly cost trend report** (automated): compares this week's P95 per spec against 4-week rolling average
2. **Cost budget file** (`query-cost-baseline.json`): checked into source control, updated manually during intentional changes, CI fails if actual costs exceed it
3. **Aggregated request cost**: middleware sums all query costs within a single HTTP request, alerts if total exceeds request budget

---

## 7. Integration with Existing Plans (v6 + v7.0)

### 7.1 Integration Map

```
┌───────────────────────────────────────────────────────────────────┐
│                     Plan Integration Matrix                       │
├───────────────────────────────────────────────────────────────────┤
│                                                                   │
│  v7.1 Component          │  Connects To              │  How      │
│  ────────────────────────┼───────────────────────────┼────────── │
│  RuntimeTruthVerifier    │  VERIFY-001 (v6 canaries) │  Evolves  │
│                          │  ShadowSpecExecutor (v5)   │  Replaces │
│                          │  Incident Loop (v7 §3)    │  Feeds    │
│                          │                           │           │
│  QueryContractSystem     │  Cardinality enforce (v5)  │  Extends  │
│                          │  Fitness functions (v6)    │  New FF   │
│                          │  ADR process (v7 §4)      │  Triggers │
│                          │                           │           │
│  SpecImpactAnalysis      │  Roslyn analyzers (v4)    │  New DSR  │
│                          │  CI gates (v6)            │  New gate │
│                          │  Governance (v7 §4)       │  Enforces │
│                          │                           │           │
│  DataDriftDetector       │  VERIFY-004 (v6 cache)    │  Sibling  │
│                          │  Observability (v5)       │  Extends  │
│                          │  Incident Loop (v7 §3)    │  Feeds    │
│                          │                           │           │
│  QueryCostGovernance     │  Circuit breaker (v5)     │  Informs  │
│                          │  Fitness functions (v6)   │  New FF   │
│                          │  Emergency Override (v7§2)│  Triggers │
│                          │                           │           │
└───────────────────────────────────────────────────────────────────┘
```

### 7.2 VERIFY-001 (Correctness Canaries)

The existing VERIFY-001 golden specs become the first set of `IContractedSpecification` + `ICriticalSpecification` implementations. Their correctness assertions migrate from hard-coded verification jobs to declarative contracts:

**Before (v6):** Hand-written verification job compares spec result against known-good data
**After (v7.1):** Contract invariants + RuntimeTruthVerifier replace the custom verification logic

The `PersistenceVerificationHostedService` gains a new job: `ContractVerificationJob` (VERIFY-006).

### 7.3 Fitness Functions

Two new fitness functions are added:

| ID | Name | What It Guards |
| --- | --- | --- |
| **FF-008** | Query Cost Regression | P95 latency per spec and total cost within budget |
| **FF-009** | Contract Coverage | All `ICriticalSpecification` must implement `IContractedSpecification` |

These join the existing FF-001 through FF-007 in `ArchitecturalFitnessTests.cs`.

### 7.4 Incident Learning Loop (v7 §3)

New root cause categories added:

| Category | Code | Source |
| --- | --- | --- |
| Silent Correctness Drift | `RC-DRIFT-TRUTH` | RuntimeTruthVerifier mismatch |
| Data Distribution Shift | `RC-DRIFT-DATA` | DataDriftDetector anomaly |
| Query Cost Violation | `RC-COST` | QueryCostInterceptor budget breach |

These integrate with the existing incident-to-improvement mapping:

```
RC-DRIFT-TRUTH → MUST produce:
    1. Contract added to the affected specification
    2. Root cause: EF translation change, data change, or spec bug
  SHOULD produce:
    - RawSqlStrategy truth check for the affected spec shape

RC-DRIFT-DATA → MUST produce:
    1. Updated drift baseline after root cause understood
    2. Alert threshold tuning if false positive
  SHOULD produce:
    - Query plan review for affected specs

RC-COST → MUST produce:
    1. Query cost budget updated (tightened or documented exception)
    2. Performance benchmark test for the affected spec
  SHOULD produce:
    - Index review or query optimization
```

### 7.5 Governance Metrics (v7 §9)

New metrics added to the governance health dashboard:

| Metric | Healthy | Degrading | Critical |
| --- | --- | --- | --- |
| Truth verification mismatch rate | < 0.1% | 0.1–1% | > 1% |
| Contract coverage (critical specs) | 100% | 80–99% | < 80% |
| Query budget compliance | > 95% | 85–95% | < 85% |
| Data drift alerts (false positive rate) | < 20% | 20–40% | > 40% |

### 7.6 Emergency Override Protocol (v7 §2)

The query cost governance system introduces a new override scenario:

> A query exceeds its budget but cannot be optimized before the SLO breach window.

**Resolution:** Temporarily increase the spec's `MaxExecutionTimeMs` via feature flag, create a learning ticket with `RC-COST`, and optimize within the SLA defined in v7 §3.4. The budget increase is tracked as a configuration drift item.

---

## 8. Failure Scenarios

### 8.1 Scenario: EF Silently Switches to Client-Side Evaluation

**What happens:** An EF Core upgrade changes the translation of a `Contains()` expression. EF now evaluates it client-side, pulling the entire table into memory.

**Without v7.1:** Latency gradually increases. No correctness alert fires because results are technically correct. Memory pressure grows until OOM.

**With v7.1:**
1. **QueryCostInterceptor** detects `RowsScanned >> RowsReturned` spike → P2 alert
2. **DataDriftDetector** sees sudden fan-out increase on the affected table → P3 warning
3. **RuntimeTruthVerifier** (DynamicReExecutionStrategy) confirms results match but at 10x cost → cost mismatch logged
4. **QueryContract** `MaxExecutionTimeMs` breached → structured log warning

**Detection time:** < 1 hour (cost interceptor), vs. days/weeks without v7.1.

### 8.2 Scenario: Query Returning Partial Data Due to EF Translation Issue

**What happens:** A specification uses a complex `Where` clause with a `??` (null-coalescing) operator. After an EF update, the NULL handling changes, filtering out rows where the column is NULL.

**Without v7.1:** Silent data loss. Downstream reports show lower numbers. Detected manually days later.

**With v7.1:**
1. **RuntimeTruthVerifier** (DynamicReExecutionStrategy) detects count mismatch between compiled and dynamic execution → P1 alert (critical spec)
2. **DataDriftDetector** detects null rate shift on the affected column (if applicable) → P3 info
3. **QueryContract** `NoDuplicatesInvariant` still passes, but `BoundedCountInvariant` may fire if count drops below expected minimum

**Detection time:** < 30 minutes (critical spec at 5% sample rate).

### 8.3 Scenario: Data Skew Breaks Performance Assumptions

**What happens:** A status column that was evenly distributed (33% each for Active/Pending/Closed) shifts to 95% Closed over 6 months. The index on Status becomes useless. The query optimizer switches to a table scan.

**Without v7.1:** Query slows from 50ms to 2000ms over months. Nobody notices because it's gradual.

**With v7.1:**
1. **DataDriftDetector** detects distribution collapse: Closed goes from 33% to 95% → P3 warning
2. **QueryCostInterceptor** records weekly P95 trend: 50ms → 80ms → 120ms → ... → alerts when 10% week-over-week trend detected
3. **Fitness function FF-008** catches the regression when integration tests run against realistic data

**Detection time:** DataDriftDetector catches within 24 hours of crossing threshold. Cost trend within 1 week.

### 8.4 Scenario: Specification Change Breaks Downstream Aggregation

**What happens:** An engineer adds `.Where(o => o.Amount > 0)` to `OrdersByPeriodSpec`, not knowing that the `MonthlyRevenueReportJob` uses this spec and needs zero-amount orders for refund calculations.

**Without v7.1:** Revenue report silently excludes refunds. Finance notices at month-end.

**With v7.1:**
1. **Roslyn analyzer DSR101** fires at PR time: "OrdersByPeriodSpec is used by 4 consumers — high-impact change"
2. **CI impact gate** warns: "This spec has criteria changes. Contract version not updated."
3. **RuntimeTruthVerifier** detects count drop on next production run → mismatch logged
4. **QueryContract** `BoundedCountInvariant` may fire if the contract defined minimum expectations

**Detection time:** At PR time (CI gate), before merge.

### 8.5 Scenario: Index Removal Causes Slow Queries

**What happens:** A DBA removes an unused index during maintenance. The index was actually used by a compiled query that runs infrequently (nightly batch).

**Without v7.1:** Nightly batch takes 4 hours instead of 20 minutes. Discovered next morning.

**With v7.1:**
1. **QueryCostInterceptor** records the nightly batch query cost: 20min → 4 hours → immediate P2 alert (budget: 30min)
2. **QueryContract** `MaxExecutionTimeMs: 1800000` breached → structured log + alert
3. **Fitness function FF-008** catches it on next CI run if test database mirrors production indexes

**Detection time:** Immediately during the nightly batch execution.

### 8.6 Scenario: Compiled Query Cache Serves Stale Results After Schema Migration

**What happens:** A migration adds a column with a default value. The compiled query cache still holds queries compiled against the old schema. Results omit the new column.

**Without v7.1:** New column always returns default value in API responses until app restart clears cache.

**With v7.1:**
1. **RuntimeTruthVerifier** (DynamicReExecutionStrategy) re-executes without cache → detects content mismatch on the new field
2. **VERIFY-004** (existing CacheEfficiencyVerifier) detects anomalous hit ratio pattern
3. **QueryContract** `RequiredFields` includes the new column → `FieldNonNullInvariant` fires

**Detection time:** Within minutes (5% critical sample rate on 1 request/second = ~3 verifications/minute).

### 8.7 Scenario: Concurrent Spec Changes Create Contradictory Filters

**What happens:** Two engineers modify the same base specification in parallel PRs. One adds `.Where(x => x.IsActive)`, the other adds `.Where(x => !x.IsDeleted)`. Merged together, the spec now has both filters, which is subtly different from what either intended.

**Without v7.1:** Both PRs pass CI independently. Merged result returns fewer rows than either intended.

**With v7.1:**
1. **Contract version check** fails: criteria changed but version not bumped in the merge commit
2. **RuntimeTruthVerifier** detects result count drop vs. recent baseline → mismatch
3. **DataDriftDetector** flags unexpected cardinality change for the affected entity

**Detection time:** At merge (CI gate) + first production run (truth verifier).

---

## 9. Implementation Roadmap

### Phase 1: Minimal Viable System (2–3 weeks)

**Goal:** Get basic runtime truth verification and query cost tracking into production with zero risk.

| Deliverable | Effort | Risk |
| --- | --- | --- |
| `QueryCostInterceptor` — EF interceptor recording execution time and row counts as OpenTelemetry metrics | 3 days | Low — read-only interceptor, no behavior change |
| `QueryContract` and `IContractedSpecification` interfaces | 2 days | Low — interfaces only, no enforcement |
| Contract definitions for top 5 critical specifications | 2 days | Low — additive, no behavior change |
| `RuntimeTruthVerifier` with `DynamicReExecutionStrategy` only | 3 days | Low — fire-and-forget, sampling gated |
| Mismatch logging (structured log, no persistent store) | 1 day | Low — logging only |
| Grafana dashboard: query cost histogram + mismatch counter | 1 day | Low — dashboard only |
| Fitness function FF-008 (basic: no query exceeds 2x its test baseline) | 1 day | Low — test-only |
| Fitness function FF-009 (contract coverage check) | 0.5 day | Low — test-only |

**Total:** ~13.5 engineer-days (~2–3 weeks for 1 engineer, ~1 week for 2 engineers)

**Exit criteria:**
- QueryCostInterceptor active in staging
- 5 critical specs have contracts
- RuntimeTruthVerifier running at 1% sample rate in staging
- No production behavior change

### Phase 2: Production-Ready (3–4 weeks)

**Goal:** Full contract system, data drift detection, and spec impact analysis. Production-enabled with alerting.

| Deliverable | Effort | Risk |
| --- | --- | --- |
| Contract definitions for all critical specifications | 3 days | Low — additive |
| `ContractValidator` runtime validation inside TruthVerifier | 2 days | Low — non-blocking |
| `IMismatchStore` persistent store (database table or blob) | 2 days | Low — append-only |
| Alerting rules (PagerDuty integration for P1/P2) | 1 day | Medium — must tune thresholds |
| `DataDriftDetector` background service | 4 days | Low — read-only, staggered |
| Drift baseline capture and storage | 2 days | Low — one-time snapshot |
| `SpecificationImpactAnalyzer` (Roslyn DSR101/DSR102) | 3 days | Medium — analyzer complexity |
| CI impact gate for spec changes | 1 day | Low — script-based |
| Spec usage telemetry (runtime dependency tracking) | 2 days | Low — counter metrics |
| Integration with v7.0 incident categories (RC-DRIFT-TRUTH, RC-DRIFT-DATA, RC-COST) | 1 day | Low — documentation |

**Total:** ~21 engineer-days (~3–4 weeks for 2 engineers)

**Exit criteria:**
- All critical specs contracted
- DataDriftDetector running in production
- Spec impact analysis in CI
- Alerting active with tuned thresholds
- Zero false-positive P1 alerts for 1 week

### Phase 3: Advanced Optimization (2–3 weeks)

**Goal:** Advanced verification strategies, cost budgets, and full governance integration.

| Deliverable | Effort | Risk |
| --- | --- | --- |
| `RawSqlStrategy` for TruthVerifier (SQL-level verification) | 3 days | Medium — requires SQL contracts |
| `SnapshotComparisonStrategy` (baseline result snapshots) | 2 days | Medium — storage management |
| Query cost budget file (`query-cost-baseline.json`) checked into source | 2 days | Low — CI integration |
| Weekly cost trend automation (compare P95 against 4-week average) | 2 days | Low — scheduled job |
| Aggregated request cost middleware | 2 days | Medium — cross-cutting concern |
| Drift baseline auto-update with exponential moving average | 1 day | Low — math only |
| Governance Health Score integration (v7 §10.4) | 1 day | Low — formula update |
| Grafana dashboards: drift trends, cost trends, dependency graph | 2 days | Low — visualization |
| Runbook: "Truth verification mismatch detected" | 0.5 day | Low — documentation |
| Runbook: "Data drift anomaly detected" | 0.5 day | Low — documentation |

**Total:** ~16 engineer-days (~2–3 weeks for 2 engineers)

**Exit criteria:**
- Multiple verification strategies available
- Cost budgets enforced in CI
- Weekly cost trend reports automated
- Full integration with governance health score
- Runbooks published and verified

### Summary Timeline

```
Week 1–3:   Phase 1 — Observe (interceptor, contracts, basic truth verifier)
              │
              ▼  Verify in staging, tune thresholds
              │
Week 4–7:   Phase 2 — Detect (drift, impact analysis, alerting)
              │
              ▼  Stabilize in production, tune false positive rate
              │
Week 8–10:  Phase 3 — Govern (budgets, advanced strategies, full integration)
              │
              ▼  System fully operational
```

**Total investment:** ~50 engineer-days across all phases
**Team size:** 2 engineers can deliver all three phases in 10 weeks
**Risk profile:** Low — every component is additive, non-blocking, and can be disabled via feature flags

---

## Appendix A: DI Registration

```csharp
public static class RuntimeTruthDependencyInjection
{
    public static IServiceCollection AddRuntimeTruthVerification(
        this IServiceCollection services,
        Action<TruthVerificationOptions>? configure = null)
    {
        var options = new TruthVerificationOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);

        // Core verifier (decorates the existing ISpecificationEvaluator)
        services.Decorate<ISpecificationEvaluator, RuntimeTruthVerifier>();

        // Default strategy
        services.AddSingleton<ITruthVerificationStrategy, DynamicReExecutionStrategy>();

        // Mismatch store
        services.AddSingleton<IMismatchStore, StructuredLogMismatchStore>();

        // Contract validator
        services.AddSingleton<ContractValidator>();

        return services;
    }

    public static IServiceCollection AddDataDriftDetection(
        this IServiceCollection services,
        Action<DataDriftOptions>? configure = null)
    {
        var options = new DataDriftOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);

        services.AddHostedService<DataDriftDetector>();
        services.AddSingleton<IDriftBaselineStore, JsonDriftBaselineStore>();

        return services;
    }

    public static IServiceCollection AddQueryCostGovernance(
        this IServiceCollection services)
    {
        // EF interceptor — registers via DbContextOptionsBuilder
        services.AddSingleton<QueryCostInterceptor>();

        return services;
    }
}
```

---

## Appendix B: Quick Reference Card

```
TRUTH VERIFICATION:
  - 1% standard queries, 5% critical queries verified in shadow
  - Mismatches → structured log + OpenTelemetry metric
  - Critical spec mismatch → P1 PagerDuty
  - Never blocks production traffic

QUERY CONTRACTS:
  - IContractedSpecification defines expected shape, cardinality, invariants
  - Validated at CI (analyzer) and runtime (TruthVerifier)
  - Version must increment on criteria changes

SPEC IMPACT:
  - DSR101: warns when changing a spec used by 3+ consumers
  - DSR102: warns when criteria/include/ordering changed
  - CI gate counts consumer references

DATA DRIFT:
  - Checks row count, null rates, distributions every 6 hours
  - Rolling baseline with EMA (α=0.3)
  - Alerts on >20% row count shift, >10pp null rate shift

QUERY COST:
  - Every query: duration + rows emitted as OTel metrics
  - Budget per spec (via contract) and globally (via config)
  - FF-008: CI fails if P95 regresses >10%
  - Weekly trend report detects gradual degradation

NEW INCIDENT CODES:
  RC-DRIFT-TRUTH  → silent correctness drift
  RC-DRIFT-DATA   → data distribution shift
  RC-COST          → query cost violation
```
