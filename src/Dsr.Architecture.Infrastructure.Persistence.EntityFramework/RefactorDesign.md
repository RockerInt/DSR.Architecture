# Refactor Design Document: Corrected Specification Execution Pipeline

---

## Table of Contents
1. [Current Architecture (As-Is)](#1-current-architecture-as-is)
2. [Target Architecture (To-Be)](#2-target-architecture-to-be)
3. [SpecificationPipeline: Central Specification Evaluator](#3-specificationpipeline-central-specification-evaluator)
4. [Fixed Expression.And/Or (PredicateBuilder Pattern)](#4-fixed-expressionandor-predicatebuilder-pattern)
5. [Fixed Cache Key Fingerprinting](#5-fixed-cache-key-fingerprinting)
6. [Cardinality-Aware Execution](#6-cardinality-aware-execution)
7. [Cache Eviction Strategy](#7-cache-eviction-strategy)
8. [Analytics Query Pipeline Redesign](#8-analytics-query-pipeline-redesign)
9. [ReadEFRepository Simplification](#9-readefrepository-simplification)
10. [NuGet/Source Alignment Checklist](#10-nugetsource-alignment-checklist)

---

## 1. Current Architecture (As-Is)

```
┌──────────────────────────────────────────────────────────────────────────┐
│                         IReadRepository<TId, TAggregate>                 │
│                                                                          │
│  ListAsync()  ──► _executor.ExecuteAsync()                               │
│  ListAsync<T>() ──► _executor.ExecuteAsync(..., projection)              │
│  GetAsync() ──► _executor.ExecuteAsync()                                 │
│               ────────────────────────────────────────┐                 │
│               │  then .ContinueWith(FIRSTORDEFAULT)   │ ◄── BUG: always │
│               │  ignores SpecCardinality              │     FirstOrDefault
│               └───────────────────────────────────────┘                 │
│  AnyAsync() ──► new AnalyticsSpecification().Paging(0,1).AsNoTracking() │  ◄── INEFFICIENT
│  CountAsync() ──► AnalyticsSpecification + ExecuteScalarAsync()         │  ◄── INEFFICIENT
│  ListDynamicAsync() ──► _executor.ExecuteDynamicAsync()                │
│  GetScalarAsync() ──► _executor.ExecuteScalarAsync()                   │
└──────────────────────────┬───────────────────────────┬──────────────────┘
                           │                           │
              ┌────────────▼─────┐         ┌──────────▼──────────────────┐
              │ ICompiledSpec    │         │ ICompiledSpec               │
              │ Executor         │         │ Executor                    │
              │ .ExecuteAsync    │         │ .ExecuteDynamicAsync        │
              │                  │         │   ──► checks analyticsSpec  │
              │  Analyze()       │         │   ──► ignores compiled cache│ ◄── DEAD CODE
              │  │               │         │   ──► BuildAnalyticsQuery() │
              │  simple?         │         │                             │
              │  ┌──► Yes:       │         │ .ExecuteScalarAsync()       │
              │  │   GetOrAdd()  │         │   ──► reflection-based      │
              │  │   compiled    │         │       SumAsync/CountAsync   │
              │  │   invoke()    │         │       (reflection per call) │
              │  └──► No:        │         └─────────────────────────────┘
              │        BuildQuery()         │
              │        ToListAsync()        │
              └────────────┬───────────────┘
                           │
              ┌────────────▼─────────────┐
              │  SpecificationQueryBuilder│
              │                          │
              │  BuildQuery(spec)        │
              │   where + include xN     │
              │   + orderby (+desc) ◄─── only ONE of each
              │   + skip + take          │
              │   + asnotracking         │
              │   + assplitquery         │
              │                          │
              │  BuildAnalyticsQuery(spec)│
              │   where + groupby        │
              │  ┌────────────────────┐  │
              │  │ no groupby?        │  │
              │  │  ScalarWrapper ────┼──┤ ◄── BROKEN:
              │  │  GetEnumerator()   │  │     sync execution,
              │  │  query.Count()     │  │     NotSupportedException
              │  │                    │  │     in IQueryable interface
              │  │  has groupby?     │  │
              │  │  reflection ────┼──┤ │
              │  │  DynamicTypeFactory│   │
              │  │  MemberInit ────┼───┤ │
              │  │  Apply Having     │  │
              │  │  Cast<object>()   │  │
              │  └────────────────────┘  │
              └──────────────────────────┘

┌──────────────────────────────────────────────┐
│         CompiledQueryCache                    │
│  ConcurrentDictionary<string, Delegate>       │
│  ┌────────────────────────────────────────┐   │
│  │ ExpressionStructuralHasher             │   │
│  │   VisitConstant → "CONST:{value}"       │ ◄── BUG: includes
│  │   VisitMember  → "MEM:Name"             │       literal values
│  │   VisitBinary  → "BIN:Equal"            │       in cache key
│  └────────────────────────────────────────┘   │
│  ┌────────────────────────────────────────┐   │
│  │ No eviction policy (unbounded growth)   │ ◄── BUG: memory leak
│  └────────────────────────────────────────┘   │
└──────────────────────────────────────────────┘
```

---

## 2. Target Architecture (To-Be)

```
┌──────────────────────────────────────────────────────────────────────────┐
│                         IReadRepository<TId, TAggregate>                 │
│                                                                          │
│  ListAsync()              ──► _pipeline.ExecuteAsync(.List)              │
│  GetAsync()               ──► _pipeline.ExecuteAsync(.FromCardinality)   │
│  CountAsync()             ──► _pipeline.ExecuteScalarAsync(Count)        │
│  AnyAsync()               ──► _pipeline.ExecuteAnyAsync()                │
│  GetScalarAsync<T>()      ──► _pipeline.ExecuteScalarAsync<T>()          │
│  ListDynamicAsync()       ──► _pipeline.ExecuteAnalyticsAsync()          │
│  ListAsync<TProjected>()  ──► _pipeline.ExecuteAsync(.Projected)         │
└──────────────────────────┬───────────────────────────────────────────────┘
                           │
              ┌────────────▼──────────────────────────────────────────┐
              │          SpecificationEvaluator                        │
              │   (renamed from ICompiledSpecificationExecutor)        │
              │                                                        │
              │  ┌──────────────────────────────────────────────────┐  │
              │  │ 1. Analyze spec (cache lookup or first pass)     │  │
              │  │ 2. Generate fingerprint from normalized AST      │  │
              │  │    (constants → type-only, params → canonical)   │  │
              │  │ 3. Decide: compiled or dynamic?                   │  │
              │  │    - analytics specs  → always dynamic            │  │
              │  │    - simple specs     → always dynamic            │  │
              │  │    - complex specs    → compiled (from cache)     │  │
              │  │ 4. Delegate to appropriate dispatcher             │  │
              │  └──────────────────────────────────────────────────┘  │
              └────────────────────┬───────────────────────────────────┘
                                   │
            ┌──────────────────────┼──────────────────────────┐
            │                      │                          │
  ┌─────────▼─────────┐  ┌────────▼────────┐  ┌─────────────▼─────────┐
  │  DynamicDispatcher │  │ CompiledDispatcher│  │   AnalyticsDispatcher │
  │                    │  │                  │  │                       │
  │  BuildQuery(ctx)   │  │  GetOrAdd(key)   │  │  BuildAnalyticsQuery()│
  │  ApplyCardinality()│  │  Execute(ctx)    │  │  ┌─────────────────┐  │
  │  ──► FirstAsync   │  │  (typed, fast)   │  │  │ no groupby?     │  │
  │  ──► SingleAsync  │  └──────────────────┘  │  │   ──► Aggregate  │
  │  ──► ToListAsync  │                        │  │   ──► SQL-level  │
  │  ──► CountAsync   │                        │  │ has groupby?     │  │
  └────────────────────┘                        │  │   ──► GroupBy    │
                                                │  │   ──► Select     │
                                                │  │   ──► Having     │
                                                │  │   ──► ToListAsync│
                                                │  └─────────────────┘  │
                                                └──────────────────────┘

┌─────────────────────────────────────────────────────────────┐
│                     Fingerprint Generator                    │
│                                                              │
│  ExpressionCanonicalizer (NEW)                               │
│   ├── VisitConstant  → "CONST:{clr_type}"  (not value!)      │
│   ├── VisitParameter → replace with param_0, param_1, ...    │
│   └── VisitMember    → "MEM:{DeclaringType.Name}"             │
│                                                              │
│  ExpressionStructuralHasher                                  │
│   ┌────────────────────────────────────────────────────┐    │
│   │ Input: Normalized Expression (no runtime values)    │    │
│   │ Output: string fingerprint                          │    │
│   │ Example: "TAggregate|WHERE:BIN:EqualMEM:Name...     │    │
│   └────────────────────────────────────────────────────┘    │
└────────────────────────────────────────────────────────────┘

┌─────────────────────────────────────────────────────────────┐
│                     CompiledQueryCache                       │
│                                                              │
│  MemoryCache (or custom bounded ConcurrentDictionary)       │
│  ├── MaxSize: configurable (default 1000 entries)            │
│  ├── SizePerEntry: 10 KB (estimated)                         │
│  └── Eviction: LRU (compact on full + sliding TTL 30 min)   │
└────────────────────────────────────────────────────────────┘
```

---

## 3. SpecificationPipeline: Central Specification Evaluator

### 3.1 Cardinality Dispatcher

The core fix for GAP 1 — the `SpecCardinality` enum must control the terminal operation.

```
Specification cardinality enum:
┌─────────────────────────────────────────────┐
│ SpecificationResultCardinality              │
│ ├── List          ──► ToListAsync()         │
│ ├── First         ──► FirstAsync()          │
│ ├── FirstOrDefault ──► FirstOrDefaultAsync()│
│ ├── Single        ──► SingleAsync()         │
│ ├── SingleOrDefault ──► SingleOrDefaultAsync│
│ └── Scalar        ──► (delegation)          │
└─────────────────────────────────────────────┘
```

### 3.2 Pipeline Dispatch

```
  ┌─────────────────────────────────────────────────────────────┐
  │                    ExecuteAsync<T>(spec)                     │
  │                                                              │
  │  ┌───────────────────────┐                                  │
  │  │  Build IQueryable      │                                  │
  │  │  SpecificationQueryBuilder.BuildQuery()                   │
  │  └───────────┬───────────┘                                  │
  │                │                                             │
  │        ┌───────▼─────────────────────────────┐              │
  │        │  ShouldCompiledQuery?                │              │
  │        │  ┌─────────────────────┐             │              │
  │        │  │ ComplexityAnalyzer  │             │              │
  │        │  │ score <= MaxScore?  │             │              │
  │        │  │   └─► YES:           │             │              │
  │        │  │     ┌─────────────────────┐       │              │
  │        │  │     │ CompiledDispatcher   │       │              │
  │        │  │     │ 1. GetOrAdd cache   │       │              │
  │        │  │     │ 2. Func.Invoke(ctx) │       │              │
  │        │  │     │ 3. Apply cardinality│       │              │
  │        │  │     └─────────────────────┘       │              │
  │        │  │   └─► NO:                          │              │
  │        │  │     ┌─────────────────────┐       │              │
  │        │  │     │ DynamicDispatcher    │       │              │
  │        │  │     │ 1. BuildQuery(ctx)  │       │              │
  │        │  │     │ 2. Apply cardinality│       │              │
  │        │  │     │ 3. terminal op      │       │              │
  │        │  │     └─────────────────────┘       │              │
  │        │  └─────────────────────┘             │              │
  │        └─────────────────────────────────────┘              │
  └──────────────────────────────────────────────────────────────┘
```

### 3.3 Data Flow for GetAsync (the cardinality fix)

```
  BEFORE (broken):
  ┌──────────────────────────────────────────────────────────┐
  │  spec.SpecCardinality = Single    (ignored!)             │
  │  ExecuteAsync()                                          │
  │    └─► .Result.FirstOrDefault()  (always FirstOrDefault) │
  └──────────────────────────────────────────────────────────┘

  AFTER (fixed):
  ┌──────────────────────────────────────────────────────────┐
  │  spec.SpecCardinality = Single                           │
  │  ExecuteSingleAsync()                                    │
  │    └─► switch cardinality:                               │
  │          First          ──► FirstAsync()                 │
  │          FirstOrDefault ──► FirstOrDefaultAsync()         │
  │          Single         ──► SingleAsync()                │
  │          SingleOrDefault ──► SingleOrDefaultAsync()       │
  │          List           ──► ToListAsync()[0]              │
  └──────────────────────────────────────────────────────────┘
```

---

## 4. Fixed Expression.And/Or (PredicateBuilder Pattern)

### 4.1 Current Problem

```csharp
// Current (SpecificationExtensions.cs) — BROKEN in EF Core
public static Expression<Func<T, bool>> And<T>(
    this Expression<Func<T, bool>> left, Expression<Func<T, bool>> right)
{
    var param = Expression.Parameter(typeof(T));
    var body = Expression.AndAlso(
        Expression.Invoke(left, param),    // ◄── EF CANNOT TRANSLATE Invoke
        Expression.Invoke(right, param));  // ◄── EF CANNOT TRANSLATE Invoke
    return Expression.Lambda<Func<T, bool>>(body, param);
}
```

### 4.2 Fixed Solution — Parameter Rebinding (No Invoke)

```
Expression.And(left, right)
  │
  │  left:  x => x.Name == "A"
  │  right: x => x.IsActive
  │
  ├─► left.Body:   x.Name == "A"
  ├─► right.Body:  x.IsActive
  │
  ├─► ParameterReplaceVisitor:
  │   - All references to right.Parameter (x)
  │   - are replaced with left.Parameter (x)
  │
  └─► Result: x => (x.Name == "A") && (x.IsActive)
      (single lambda, EF Core can translate perfectly)
```

**Implementation:**

```csharp
public sealed class ParameterRebinder : ExpressionVisitor
{
    private readonly ParameterExpression _source;
    private readonly Expression _target;

    public ParameterRebinder(ParameterExpression source, Expression target)
    {
        _source = source;
        _target = target;
    }

    protected override Expression VisitParameter(ParameterExpression node)
        => node == _source ? _target : base.VisitParameter(node);
}

public static class PredicateBuilder
{
    public static Expression<Func<T, bool>> And<T>(
        this Expression<Func<T, bool>> left, Expression<Func<T, bool>> right)
    {
        if (left.Body is ConstantExpression lc && (bool?)lc.Value == true) return right;
        if (right.Body is ConstantExpression rc && (bool?)rc.Value == true) return left;
        if (left.Body is ConstantExpression lc2 && (bool?)lc2.Value == false) return left;
        if (right.Body is ConstantExpression rc2 && (bool?)rc2.Value == false) return right;

        var rebound = new ParameterRebinder(right.Parameters[0], left.Parameters[0])
            .Visit(right.Body);

        var body = Expression.AndAlso(left.Body, rebound);
        return Expression.Lambda<Func<T, bool>>(body, left.Parameters);
    }

    public static Expression<Func<T, bool>> Or<T>(
        this Expression<Func<T, bool>> left, Expression<Func<T, bool>> right)
    {
        if (left.Body is ConstantExpression lc && (bool?)lc.Value == true) return left;
        if (right.Body is ConstantExpression rc && (bool?)rc.Value == true) return right;
        if (left.Body is ConstantExpression lc2 && (bool?)lc2.Value == false) return left;
        if (right.Body is ConstantExpression rc2 && (bool?)rc2.Value == false) return right;

        var rebound = new ParameterRebinder(right.Parameters[0], left.Parameters[0])
            .Visit(right.Body);

        var body = Expression.OrElse(left.Body, rebound);
        return Expression.Lambda<Func<T, bool>>(body, left.Parameters);
    }
}
```

---

## 5. Fixed Cache Key Fingerprinting

### 5.1 Current Problem

```
Query 1: x => x.Name == "Alice"
  Hasher → "BIN:Equal MEM:Name CONST:Alice"
  Cache key = "...CONST:Alice"

Query 2: x => x.Name == "Bob"
  Hasher → "BIN:Equal MEM:Name CONST:Bob"
  Cache key = "...CONST:Bob"

Result: Two UNIQUE compiled queries for the SAME query shape.
```

### 5.2 Fixed Solution — Normalize Constants to Types

```
ExpressionCanonicalizer (NEW VISITOR)
  │
  ├─► VisitConstant:
  │   OLD: _builder.Append($"CONST:{node.Value}")
  │   NEW: _builder.Append($"CONST:{node.Type.Name}")
  │
  │   Query 1: CONST:String    (not "CONST:Alice")
  │   Query 2: CONST:String    (not "CONST:Bob")
  │   Now the same fingerprint!
  │
  └─► VisitParameter:
      (same as before — normalizes param names to p0, p1, ...)

Result:
  Query 1 fingerprint → "BIN:Equal MEM:Name CONST:String PARAM:TAggregate"
  Query 2 fingerprint → "BIN:Equal MEM:Name CONST:String PARAM:TAggregate"
  ═══════════════════════ IDENTICAL ════════════════════════
```

### 5.3 Fixed ExpressionFingerprintVisitor

```csharp
public sealed class ExpressionCanonicalizer : ExpressionVisitor
{
    private readonly StringBuilder _builder = new();
    private int _paramIndex = 0;
    private readonly Dictionary<ParameterExpression, int> _seenParams = new();

    public string Canonicalize(Expression expression)
    {
        Visit(expression);
        return _builder.ToString();
    }

    protected override Expression VisitParameter(ParameterExpression node)
    {
        if (!_seenParams.TryGetValue(node, out var idx))
        {
            idx = _paramIndex++;
            _seenParams[node] = idx;
        }
        _builder.Append($"P({idx}:{node.Type.Name})");
        return node;
    }

    protected override Expression VisitConstant(ConstantExpression node)
    {
        _builder.Append($"C({node.Type.Name})");   // TYPE only, not value
        return node;
    }

    protected override Expression VisitBinary(BinaryExpression node)
    {
        _builder.Append($"B({node.NodeType})");
        Visit(node.Left);
        Visit(node.Right);
        return node;
    }

    protected override Expression VisitMember(MemberExpression node)
    {
        _builder.Append($"M({node.Member.Name})");
        Visit(node.Expression);
        return node;
    }

    protected override Expression VisitMethodCall(MethodCallExpression node)
    {
        _builder.Append($"M({node.Method.Name})");
        foreach (var arg in node.Arguments) Visit(arg);
        return node;
    }
}

// Replace ExpressionStructuralHasher in the pipeline:
// OLD: ExpressionFingerprintVisitor + ExpressionStructuralHasher (two passes)
// NEW: ExpressionCanonicalizer (one pass, produces fingerprint + canonicalizes constants)
```

### 5.4 Updated Fingerprint Key Generator

```
SpecificationFingerprintShapeKeyGenerator.GenerateKey(spec)
  │
  ├── typeof(TAggregate).FullName
  │
  ├── Criteria (if present):
  │   ┌──────────────────────────────────────┐
  │   │ ExpressionCanonicalizer(canonicalize)│
  │   │ ┌─────────────────────────────────┐  │
  │   │ │ x => x.Name == "Alice"          │  │
  │   │ │ x => x.Name == "Bob"            │  │
  │   │ │        same fingerprint:         │  │
  │   │ │ P(0:TAggregate).M(Name).B(Equal)│  │
  │   │ │ C(String)                       │  │
  │   │ └─────────────────────────────────┘  │
  │   └──────────────────────────────────────┘
  │
  └── Features: |INC:N|INCS:N|OB|OBD|SKIP|TAKE|NT|SQ
      (these are structural, not value-dependent)
```

---

## 6. Cardinality-Aware Execution

### 6.1 New Terminal Operator Router

This is the central fix for GAP 1. The cardinality enum is currently dead code.
The fix is minimal — a single switch on the spec's `SpecCardinality` property.

```
SpecificationEvaluator.ApplyTerminal_operator<T>(IQueryable<T> query, SpecificationResultCardinality cardinality)
  │
  ├── List           → query.ToListAsync()
  │
  ├── First          → query.FirstAsync()      throws if empty
  │
  ├── FirstOrDefault → query.FirstOrDefaultAsync()
  │
  ├── Single         → query.SingleAsync()     throws if != 1
  │
  ├── SingleOrDefault → query.SingleOrDefaultAsync()
  │
  └── Scalar         → (delegation to ExecuteScalarAsync path)
```

### 6.2 Updated ExecuteAsync

```
ExecuteAsync<TId, TAggregate>(ctx, spec, ct)
  │
  ├─► Build query (compiled or dynamic) → IQueryable<TAggregate>
  │
  ├─► switch spec.SpecCardinality:
  │     List          → await ToListAsync(ct)
  │     First         → await FirstAsync(ct)     ◄── NEW: was always FirstOrDefault
  │     FirstOrDefault → await FirstOrDefaultAsync(ct)
  │     Single        → await SingleAsync(ct)    ◄── NEW: was always FirstOrDefault
  │     SingleOrDefault → await SingleOrDefaultAsync(ct)
  │                       ◄── NEW: was always FirstOrDefault
  │     _             → await ToListAsync(ct)
```

### 6.3 Execution Paths Summary (Before vs After)

```
┌──────────────────┬──────────────────────┬──────────────────────────┐
│  Spec Cardinality │       BEFORE          │         AFTER           │
├──────────────────┼──────────────────────┼──────────────────────────┤
│  List           │ ToListAsync()        │ ToListAsync()            │
│  First          │ FirstOrDefault()     │ FirstAsync()           │
│  FirstOrDefault │ FirstOrDefault()     │ FirstOrDefaultAsync()    │
│  Single         │ FirstOrDefault()     │ SingleAsync()           │
│  SingleOrDefault│ FirstOrDefault()     │ SingleOrDefaultAsync()   │
│  Scalar         │ FirstOrDefault()     │ ExecuteScalarAsync()     │
└──────────────────┴──────────────────────┴──────────────────────────┘
```

---

## 7. Cache Eviction Strategy

### 7.1 Recommended Implementation

Use `Microsoft.Extensions.Caching.Memory.MemoryCache` instead of raw `ConcurrentDictionary`.

```
MemoryCacheOptions
┌──────────────────────────────────────────┐
│ SizeLimit = 10,000 (entries)            │
│ CompactionPercentage = 0.20 (20%)       │
│ ExpirationScanFrequency = 1 min         │
│                                          │
│ Per-entry:                               │
│  - Size = 10 (arbitrary units)           │
│  - SlidingExpiration = 30 min           │
│  - Priority = Normal                     │
└──────────────────────────────────────────┘

┌──────────────────────────────────────────────┐
│         Cache Lifecycle                       │
│                                                │
│  1. Get(key):                                 │
│     └─► TryGetValue(key, out value)          │
│       ↵ hit: return value                    │
│       ↵ miss: compile → Set(key, value, opts) │
│                                                │
│  2. Set(key, value, opts):                   │
│     └─► MemoryCache handles eviction         │
│       - Sliding: 30 min since last access    │
│       - Size: 10 units per entry              │
│                                                │
│  3. Full cache (10,000 × 10 = 100,000 units):│
│     └─► Compact(20%): evict 2000 entries     │
│       - Priority = Normal evicted first      │
│       - Most recently accessed preserved     │
└──────────────────────────────────────────────┘
```

### 7.2 CompiledQueryCache Refactor

```csharp
// BEFORE:
public sealed class CompiledQueryCache
{
    private readonly ConcurrentDictionary<string, Delegate> _cache = new();
    public Delegate GetOrAdd(string key, Func<Delegate> factory)
        => _cache.GetOrAdd(key, _ => factory());
}

// AFTER:
public sealed class CompiledQueryCache : IDisposable
{
    private readonly MemoryCache _cache;

    public CompiledQueryCache(IOptions<CompiledQueryCacheOptions> options)
    {
        _cache = new MemoryCache(new MemoryCacheOptions
        {
            SizeLimit = options.Value.MaxEntries,           // default 10,000
        });
    }

    public Delegate GetOrAdd(string key, Func<Delegate> factory)
    {
        if (_cache.TryGetValue(key, out var cached))
            return (Delegate)cached;

        var compiled = factory();
        _cache.Set(key, compiled, new MemoryCacheEntryOptions
        {
            Size = 10,
            SlidingExpiration = TimeSpan.FromMinutes(30),
            Priority = CacheItemPriority.Normal,
        });

        return compiled;
    }

    public void Dispose() => _cache.Dispose();
}
```

---

## 8. Analytics Query Pipeline Redesign

### 8.1 Fix: Eliminate ScalarAggregationWrapper

The `ScalarAggregationWrapper<T>` is a custom `IQueryable<object>` that breaks the LINQ chain.
Replacing it with direct async execution:

```
BEFORE (broken):
┌─────────────────────────────────────────────────────┐
│  BuildAnalyticsQuery(scalar)                        │
│    └─► new ScalarAggregationWrapper(query, aggs)    │
│        ├── GetEnumerator() = query.Count() (SYNC!)  │
│        ├── Provider: throws NotSupportedException   │
│        └── CreateQuery<T>(): throws NotSupportedException │
└──────────────────────────────────────────────────────┘

AFTER (fixed):
┌──────────────────────────────────────────────────────┐
│  AggregateQueryBuilder (NEW)                          │
│                                                        │
│  ┌─────────────────────────────────────────────────┐  │
│  │ No GroupBy (scalar):                            │  │
│  │   query.CountAsync(ct)     (EF native)           │  │
│  │   query.SumAsync(sel, ct)  (EF native)           │  │
│  │   query.AverageAsync(sel, ct) (EF native)         │  │
│  │   query.MaxAsync(sel, ct)   (EF native)           │  │
│  │   query.MinAsync(sel, ct)   (EF native)           │  │
│  │                                                    │  │
│  │ Has GroupBy:                                      │  │
│  │   query.GroupBy(gb)                              │  │
│  │         .Select(x => new {                        │  │
│  │             Key = x.Key,                          │  │
│  │             Sum = x.Sum(s),                       │  │
│  │             Count = x.Count()                     │  │
│  │         })                                       │  │
│  │         .ToListAsync(ct)                          │  │
│  └────────────────────────────────────────────────┘  │
│                                                        │
│  All paths return:                                   │
│   - scalar: Task<T> (no wrapper)                       │
│   - collection: Task<List<dynamic>>                    │
└──────────────────────────────────────────────────────┘
```

### 8.2 Fixed ExecuteScalarAsync

```
ExecuteScalarAsync<T, TId, TAggregate>(ctx, spec, ct)
  │
  ├─► Guard: must be IAnalyticsSpecification
  │
  ├─► Build IQueryable<TAggregate>
  │     ctx.Set<TAggregate>()
  │       .Where(spec.Criteria)     (if present)
  │       .AsNoTracking()           (if NoTracking)
  │
  ├─► Check: Has GroupBy?
  │    ├─► YES: throw InvalidOperationException
  │    │       ("Use ExecuteDynamicAsync for grouped results")
  │    │
  │    └─► NO: switch aggregation.Type:
  │          Count  → await query.CountAsync(ct)
  │          Sum    → await EF.SumAsync(query, selector, ct)
  │          Avg    → await EF.AverageAsync(query, selector, ct)
  │          Max    → await EF.MaxAsync(query, selector, ct)
  │          Min    → await EF.MinAsync(query, selector, ct)
```

### 8.3 Simplified AnyAsync and CountAsync

```
BEFORE (indirect):
  AnyAsync(spec):
    └─► new AnalyticsSpecification(spec.Criteria)
          .Paging(0, 1)
          .AsNoTracking()
        ──► executor.ExecuteAsync()
            ──► BuildQuery
                ──► ToListAsync()
                    ──► .FirstOrDefault() is not null

  CountAsync(spec):
    └─► AnalyticsSpecification + AggregationType.Count
        ──► ExecuteScalarAsync()
            ──► reflection-based method lookup
                ──► query.CountAsync()

AFTER (direct):
  AnyAsync(spec):
    └─► ctx.Set<TAggregate>()
          .Where(spec.Criteria)
          .AsNoTracking()
          .AnyAsync(ct)                    ════════════════════► SQL EXISTS

  CountAsync(spec):
    └─► ctx.Set<TAggregate>()
          .Where(spec.Criteria)
          .AsNoTracking()
          .CountAsync(ct)                ════════════════════► SQL COUNT
```

---

## 9. ReadEFRepository Simplification

### 9.1 Cleaned ReadEFRepository

After all fixes, the repository becomes:

```csharp
public class ReadEFRepository<TContext, TId, TAggregate> : IReadRepository<TId, TAggregate>
    where TContext : DbContext
    where TId : IEquatable<TId>, IComparable<TId>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
{
    private readonly DbContext _context;
    private readonly ISpecificationEvaluator _evaluator;
    private readonly ILogger<ReadEFRepository<TContext, TId, TAggregate>> _logger;

    // ─── Collection ──────────────────────────────────────
    public async Task<Result<IEnumerable<TAggregate>>> ListAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken ct = default)
        => await TryCatch(() => _evaluator.ExecuteListAsync(_context, specification, ct));

    public async Task<Result<IEnumerable<TProjected>>> ListAsync<TProjected>(
        ISpecification<TId, TAggregate> specification,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken ct = default)
        => await TryCatch(() => _evaluator.ExecuteProjectionAsync(
            _context, specification, projection, ct));

    // ─── Single ─────────────────────────────────────────────
    public async Task<Result<TAggregate>> GetAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken ct = default)
        => await TryCatch(() => _evaluator.ExecuteSingleAsync(_context, specification, ct));

    // ─── By Id ──────────────────────────────────────────────
    public async Task<Result<TAggregate>> GetByIdAsync(
        TId id, CancellationToken ct = default)
        => await TryCatch(() => _context.Set<TAggregate>()
            .FirstOrDefaultAsync(x => x.Id!.Equals(id), ct));

    // ─── Scalar ────────────────────────────────────────────
    public async Task<Result<T>> GetScalarAsync<T>(
        ISpecification<TId, TAggregate> specification,
        CancellationToken ct = default) where T : struct
        => await TryCatch(() => _evaluator.ExecuteScalarAsync<T>(_context, specification, ct));

    // ─── Existence & Count ─────────────────────────────────
    public async Task<Result<bool>> AnyAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken ct = default)
        => await TryCatch(() => _context.Set<TAggregate>()
            .Where(specification.Criteria ?? (_ => true))
            .AsNoTracking()
            .AnyAsync(ct));

    public async Task<Result<int>> CountAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken ct = default)
        => await TryCatch(() => _context.Set<TAggregate>()
            .Where(specification.Criteria ?? (_ => true))
            .AsNoTracking()
            .CountAsync(ct));

    // ─── Analytics ──────────────────────────────────────────
    public async Task<Result<IEnumerable<dynamic>>> ListDynamicAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken ct = default)
        => await TryCatch(() => _evaluator.ExecuteAnalyticsAsync(_context, specification, ct));
}
```

### 9.2 ISpecificationEvaluator (new interface)

```csharp
public interface ISpecificationEvaluator
{
    // Collection
    Task<List<TAggregate>> ExecuteAsync<TId, TAggregate>(
        DbContext ctx, ISpecification<TId, TAggregate> spec, CancellationToken ct)
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : IAggregateRoot<TId>;

    // Projection
    Task<List<TProjected>> ExecuteAsync<TId, TAggregate, TProjected>(
        DbContext ctx, ISpecification<TId, TAggregate> spec,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken ct)
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : IAggregateRoot<TId>;

    // Single — respects SpecCardinality
    Task<TAggregate?> ExecuteSingleAsync<TId, TAggregate>(
        DbContext ctx, ISpecification<TId, TAggregate> spec, CancellationToken ct)
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : IAggregateRoot<TId>;

    // Scalar — direct SQL aggregation
    Task<T> ExecuteScalarAsync<T, TId, TAggregate>(
        DbContext ctx, ISpecification<TId, TAggregate> spec, CancellationToken ct)
        where T : struct
        where TId : IEquatable<TId>, IComparable<TId>;

    // Analytics — GroupBy + aggregations
    Task<List<dynamic>> ExecuteAnalyticsAsync<TId, TAggregate>(
        DbContext ctx, ISpecification<TId, TAggregate> spec, CancellationToken ct)
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : IAggregateRoot<TId>;
}
```

---

## 10. NuGet/Source Alignment Checklist

Before any refactor, the local source and published NuGet packages must be aligned.
This prevents the stale-build scenario discovered in GAP 8.

### 10.1 Property Name Verification

| ISpecification Member | Local Source | NuGet 1.0.5 | In EF Code Reference | Match? |
|---|---|---|---|---|
| `Criteria` | `Criteria` | `Criteria` | `spec.Criteria` | OK |
| `Includes` | `Includes` | `Includes` | `spec.Includes` | OK |
| `IncludeStrings` | `IncludeStrings` | `IncludeStrings` | `spec.IncludeStrings` | OK |
| **Order Asc.** property | `OrderByExpression` | `OrderBy` (likely) | `spec.OrderBy` | MISMATCH |
| **Order Desc.** property | `OrderByExpression` | `OrderByDescending` (likely) | `spec.OrderByDescending` | MISMATCH |
| `Take` | `Take` | `Take` | `spec.Take` | OK |
| `Skip` | `Skip` | `Skip` | `spec.Skip` | OK |
| `NoTracking` | `NoTracking` | `NoTracking` | `spec.NoTracking` | OK |
| `SplitQuery` | `SplitQuery` | `SplitQuery` | `spec.SplitQuery` | OK |

### 10.2 Action Items

1. Determine which naming convention (`OrderByExpression` vs `OrderBy`) is the target.
2. Update the **other** side to match — either:
   - a) Rename local `ISpecification` properties to `OrderBy`/`OrderByDescending`, OR
   - b) Fix EF code to use `OrderByExpression`/`OrderByDescendingExpression`
3. Increment NuGet package version to `1.0.6+` after alignment.
4. Update EF project's NuGet reference to the new version.
5. Verify compilation with both `dotnet clean && dotnet build`.

### 10.3 Dependency Version Check

```
Dsr.Architecture.Domain.Specifications
├── Local version:    1.0.5
├── Referenced by Abstractions: 1.0.5
├── Referenced by EF: (transitive via Abstractions 1.0.7)

Dsr.Architecture.Persistence.Abstractions
├── Local version:    1.0.7
├── Referenced by EF: 1.0.7

If specs package changes property names:
  ├── Bump to 1.0.6
  ├── Update Abstractions reference to 1.0.6+
  ├── Update EF to reference the new Abstractions
  └── All projects must use the same version
```
