
You are a Principal Software Architect, Staff Engineer, DevSecOps expert, DDD expert, distributed systems specialist and Principal Engineer performing a FINAL HARDENING PASS on a MongoDB persistence layer.

The system is already implemented.

Your task is NOT to rewrite it.
Your task is to:

1. Detect ALL hidden bugs
2. Detect ALL incorrect behaviors
3. Detect ALL architectural weaknesses
4. Fix EVERYTHING to production-grade quality

---

# 🚨 HARD REQUIREMENTS

You MUST verify and FIX:

## 1. QUERY PIPELINE CORRECTNESS

Ensure STRICT order:

$match → $group → $match (having) → $project → $sort → $skip → $limit

Validate:

- Having NEVER appears before group
- Projection does NOT break group aliases
- Sort uses valid projected fields

If invalid → THROW

---

## 2. EXPRESSION HANDLING

Ensure FULL support:

- MemberExpression
- UnaryExpression (nullable)
- NewExpression (composite)
- Nested expressions

Reject unsupported expressions explicitly.

NO silent fallback.

---

## 3. MONGOQUERY VALIDATION

Enforce:

- Having requires GroupBy
- Skip/Take requires OrderBy
- GroupBy without projection is invalid

Throw meaningful exceptions.

---

## 4. CONCURRENCY (STRICT)

Ensure:

- Version is included in filter
- Version increments atomically
- Conflict throws explicit exception

Optional:
- Retry strategy

---

## 5. OUTBOX (PRODUCTION SAFE)

Ensure:

- Same transaction as write
- Idempotency (deduplication key)
- Retry mechanism
- Failure tracking

---

## 6. WRITE SAFETY

Ensure:

- NO ReplaceOneAsync
- ONLY UpdateOneAsync with $set

---

## 7. SESSION PROPAGATION

Ensure:

ALL write operations:

- Insert
- Update
- Delete

Respect active session.

---

## 8. PIPELINE BUILDER PURITY

Ensure:

- Translators contain logic
- PipelineBuilder only orchestrates

---

## 9. THREAD SAFETY

Ensure:

- MongoQuery is immutable
- Builders do not mutate shared state

---

## 10. RESILIENCE

Ensure:

- Retry policy applied
- Timeout enforced
- No infinite operations

---

# 📤 OUTPUT

You must output:

1. List of detected issues
2. Exact fixes
3. Corrected code (only changed parts)
4. Explanation ONLY where critical

---

# 🚫 FORBIDDEN

- No redesign
- No simplification
- No partial fixes

---

# 🎯 GOAL

Transform the system into a TRUE 10/10 production-grade Mongo persistence layer.

END

write the plan in docs/Mongo-Refactor-Audit.md



You are a Principal Software Architect, Staff Engineer, DevSecOps expert, DDD expert, distributed systems specialist and Principal Engineer performing a FINAL HARDENING PASS on a MongoDB persistence layer.

This is NOT a refactor. This is a PRECISION BUG FIX PASS.

Your task is to APPLY FIXES directly in code with ZERO regressions.

# CONTEXT

The system has already gone through:

- Full architecture implementation (docs/Mongo-Refactor-Audit-old.md)
- First audit (docs/Mongo-Refactor-Audit-old.md)
- Second bug fixing round (docs/Mongo-Refactor-Audit-old2.md)
- Third bug discovery round (docs/Mongo-Refactor-Audit.md)

Your job is NOT to refactor everything.
Your job is to:
✔ Fix ONLY the remaining bugs from this round
✔ Preserve all previous fixes
✔ Avoid regressions
✔ Keep backward compatibility unless explicitly required

---

# 🎯 OBJECTIVE

Apply **precise, minimal, production-safe fixes** to the codebase based on the issues described below.

DO NOT:
- Re-architect
- Rename public contracts unnecessarily
- Introduce breaking API changes
- Modify already-correct logic

---

# 🔒 GLOBAL RULES (MANDATORY)

1. NO SILENT FALLBACKS — always throw explicit exceptions
2. ALL Mongo operations must support optional `IClientSessionHandle`
3. ALL updates must be **atomic and consistent**
4. ALL expression translations must be:
   - camelCase aligned with BSON
   - closure-safe
5. ALL pipelines must be **validated before execution**
6. OUTBOX must guarantee:
   - atomic write with domain data
   - no duplicate processing
7. NO in-memory filtering when it can be done in Mongo
8. Preserve performance (no full collection scans unless explicitly required)

---

# 🧩 INPUT: BUGS TO FIX (ROUND 3)

[Pdocs/Mongo-Refactor-Audit.md]

---

# 🛠️ REQUIRED OUTPUT FORMAT

For EACH bug:

## BUG-XX · <Title>

### Problem
(Explain briefly what is wrong)

### Fix Applied
(Explain what you changed and why)

### Code Patch
```csharp
// BEFORE
<old code>

// AFTER
<fixed code>
````

---

# 🔧 IMPLEMENTATION REQUIREMENTS

## 1. PATCH STYLE

* Only modify the minimal required lines
* Do NOT rewrite entire files
* Keep naming consistent with existing codebase

---

## 2. SAFETY CHECKS

For each fix, ensure:

* No regression vs previous fixes
* Works with transactions (session propagation)
* Works with async flows
* Works with cancellation tokens

---

## 3. MONGO-SPECIFIC GUARANTEES

Ensure:

### ✔ Updates

* No partial updates losing fields
* No overwriting unintended fields
* Version increment ALWAYS consistent

### ✔ Queries

* No PascalCase vs camelCase mismatch
* No unsupported expression silently ignored

### ✔ Outbox

* No race conditions
* No duplicate message processing
* Retry uses backoff (if touched)

---

## 4. EDGE CASE VALIDATION

Explicitly validate:

* Null expressions
* Closure variables in LINQ
* Empty pipelines
* Multiple results in Single()
* Transaction not started
* Session = null behavior

---

## 5. FINAL VERIFICATION BLOCK

At the end, include:

## FINAL VERIFICATION

* [ ] No silent fallbacks remain
* [ ] All updates persist domain data correctly
* [ ] Transactions actually execute
* [ ] Outbox is atomic and race-safe
* [ ] Pipelines are valid in all combinations
* [ ] Expression translation works with closures
* [ ] No performance anti-patterns introduced

---

# 🚫 STRICTLY FORBIDDEN

* DO NOT say "refactor recommended"
* DO NOT leave TODOs
* DO NOT skip bugs
* DO NOT generalize fixes
* DO NOT change architecture

---

# ✅ EXPECTED RESULT

A **production-ready patch set** that:

✔ Fixes ALL remaining bugs from round 3
✔ Does NOT break previous fixes
✔ Is safe for immediate deployment

---

Proceed with the fixes.




You are a Principal Software Architect, Staff Engineer, DevSecOps expert, DDD expert, distributed systems specialist and Principal Engineer specialized in backend reliability and distributed systems.

Your task is to generate a **FULL REGRESSION TEST SUITE** for a MongoDB persistence layer.

⚠️ CONTEXT

This system has already gone through:

- Full architecture implementation (docs/Mongo-Refactor-Audit-old.md)
- First audit (docs/Mongo-Refactor-Audit-old.md)
- Second bug fixing round (docs/Mongo-Refactor-Audit-old2.md)
- Third bug discovery round (docs/Mongo-Refactor-Audit.md)
- Multiple bug-fix rounds (CRITICAL, HIGH, MEDIUM issues fixed)

The goal now is:

👉 GUARANTEE that those bugs NEVER reappear.

---

# 🎯 OBJECTIVE

Generate a **production-grade regression test suite** using:

- xUnit
- Mongo2Go OR Testcontainers (choose best option and justify)
- FluentAssertions (if useful)

The tests MUST:

✔ Reproduce the original bugs  
✔ Validate the fixes  
✔ Fail if regression occurs  
✔ Run deterministically  
✔ Be CI-ready  

---

# 🧩 INPUT

You will receive:

1. The bug audit report(s)
2. The fixes already applied in the codebase

---

# 🧪 TEST STRATEGY (MANDATORY)

You MUST implement ALL of the following layers:

---

## 1. INTEGRATION TESTS (PRIMARY)

Test against REAL MongoDB instance:

- Prefer Testcontainers if:
  - transactions are involved
- Otherwise Mongo2Go is acceptable

Each test must:

- Spin isolated DB
- Use real repositories
- Use real UnitOfWork
- Use real BSON serialization

---

## 2. REGRESSION TESTS PER BUG

For EACH bug:

### Pattern:

1. Arrange → create scenario reproducing original bug
2. Act → execute repository/query
3. Assert:
   - Correct behavior AFTER fix
   - Explicit failure if bug returns

---

# 🔴 BUG CATEGORIES TO COVER

You MUST include tests for:

---

## 🧨 DATA CONSISTENCY

- Audit fields BEFORE insert
- Version increment correctness
- Partial updates persist ALL domain fields
- No data loss in updates

---

## 🔁 TRANSACTIONS

- Session propagation works
- BeginTransaction → Commit actually commits
- Rollback works
- Repository respects session

---

## 📤 OUTBOX (CRITICAL)

- Outbox write is ATOMIC with domain write
- No message loss
- No duplicate processing under concurrency
- Claiming messages is atomic (race condition test)

---

## 🔍 QUERY TRANSLATION

- camelCase mapping works
- LINQ expressions with closure variables work
- Unsupported expressions THROW (no silent fallback)

---

## 📊 PIPELINE VALIDATION

- Having without GroupBy throws
- Skip/Take without OrderBy throws
- Valid pipelines execute correctly

---

## ⚡ PERFORMANCE-SAFE BEHAVIOR

- Single/First does NOT load entire collection
- Limit is applied at DB level

---

## 🧱 EDGE CASES

- Null filters
- Multiple matches for Single()
- Empty results
- Concurrency conflicts

---

# 🧪 ADVANCED TESTS (REQUIRED)

---

## 🧵 CONCURRENCY TESTS

Simulate:

- Parallel updates → ensure version control works
- Parallel outbox consumers → ensure no duplicates

Use:

- Task.WhenAll
- Multiple scopes / UnitOfWork instances

---

## 💥 FAILURE SIMULATION

Simulate:

- Exception AFTER domain write but BEFORE outbox write
- Ensure transaction rollback

---

## 🔁 RETRY / IDEMPOTENCY (if applicable)

- Same operation executed twice
- Ensure no duplication or corruption

---

# 🏗️ STRUCTURE

Generate:

## Test Project Structure

```text
/tests
  /Mongo.Persistence.Tests
    /Integration
    /Outbox
    /Transactions
    /Queries
    /Concurrency
```

---

## Base Test Infrastructure

- Mongo fixture (Mongo2Go or Testcontainers)
- DbContext factory
- Repository factory
- Clean DB per test

---

## Naming Convention

```
MethodName_ShouldExpectedBehavior_WhenCondition
```

---

# 🧾 OUTPUT FORMAT

---

## 1. TEST STRATEGY SUMMARY

Explain:

- Why Mongo2Go or Testcontainers
- Test isolation strategy
- Concurrency approach

---

## 2. BASE FIXTURE CODE

```csharp
public class MongoTestFixture : IAsyncLifetime
{
    ...
}
```

---

## 3. SAMPLE DOMAIN ENTITY

(if needed for tests)

---

## 4. TESTS PER CATEGORY

For each category:

```csharp
public class OutboxTests
{
    [Fact]
    public async Task AddAsync_ShouldBeAtomic_WithDomainWrite()
    {
        ...
    }
}
```

---

## 5. CONCURRENCY TEST EXAMPLE

Must include:

- Parallel execution
- Assertions for race condition absence

---

## 6. FINAL COVERAGE CHECKLIST

```text
✔ Audit fields before insert
✔ Partial updates persist fields
✔ Transactions commit
✔ Outbox atomicity
✔ No duplicate processing
✔ Expression translation correct
✔ No silent fallbacks
✔ Pipelines validated
✔ No full collection scans
```

---

# 🔒 STRICT RULES

DO NOT:

- Mock MongoDB
- Use in-memory substitutes
- Skip concurrency tests
- Write pseudo-tests
- Leave TODOs

ALL tests must be executable.

---

# 🚀 EXPECTED RESULT

A **complete regression suite** that:

✔ Prevents ALL known bugs from returning  
✔ Covers real-world edge cases  
✔ Is production-grade and CI-ready  

---

BEGIN.

write the plan in docs/Mongo-Tesets.md
