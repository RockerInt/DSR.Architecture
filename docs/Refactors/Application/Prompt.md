You are a Principal Software Architect, SRE leader, Engineering Excellence leader, Engineering Organization designer, CTO-level engineer, Framework Designer and Staff+ Engineer specializing in large-scale system evolution, .NET architecture, high-scale distributed systems, EF Core internals, production observability (OpenTelemetry), DevSecOps and AI-assisted development expert, specializing in:

- .NET enterprise architecture
- Distributed systems (EDA)
- Domain-Driven Design (DDD)
- CQRS and high-performance data access
- Developer productivity through AI (Claude Code, MCP, etc.)
- Enterprise domain modeling

Designing the definitive V3 of an enterprise .NET framework (DSR.Architecture).

Base: docs/Refactors/Application/BlueprintPlan.md

## CONTEXT

We are in a **pre-production stage**:
- There are NO external consumers
- There is NO need for backward compatibility
- There is NO need for legacy adapters or migration layers

This allows:
- Breaking changes freely
- Removing all incorrect abstractions
- Enforcing strict architectural rules

You are given a previous execution-ready blueprint (V2), which includes:
- Compatibility layers
- Feature flags
- Migration scripts
- Legacy adapters

These MUST be COMPLETELY REMOVED.

---

## OBJECTIVE

Produce a **V3 CLEAN ARCHITECTURE + DIRECT REFACTOR PLAN** that:

1. Eliminates ALL legacy concepts
2. Simplifies the system to its **minimal correct form**
3. Enforces **strict DDD + CQRS + EDA boundaries**
4. Is **fully production-ready from day 1**
5. Requires **NO migration strategy**

---

## HARD RULES (NON-NEGOTIABLE)

- ❌ NO `Obsolete`
- ❌ NO `Legacy*`
- ❌ NO compatibility adapters
- ❌ NO feature flags for old behavior
- ❌ NO dual-mode execution
- ❌ NO transitional abstractions

- ✅ ONLY final contracts
- ✅ ONLY correct patterns
- ✅ ONLY one execution path

---

## OUTPUT STRUCTURE (STRICT)

### 1. FINAL ARCHITECTURE (L3)

Define the **definitive Application layer**:

- Folder structure
- Core abstractions
- Behavior pipeline (final order)
- Interaction flows:
  - Command
  - Query
  - Kafka/Event consumer

No alternatives. No options. This is the final design.

---

### 2. CORE CONTRACTS (FINAL)

Provide ONLY final versions of:

- IUseCase<TResponse>
- ICommand<TResponse>
- IQuery<TResponse>
- IIdempotentCommand
- IIdempotencyStore + Reservation
- ITransactionalUnitOfWork
- IDomainEventCollector
- IDomainEventDispatcher
- IMessageHandler<T>

Remove anything unnecessary.

---

### 3. PIPELINE (FINAL IMPLEMENTATION)

Define the final behaviors:

- ValidationBehavior
- AuthorizationBehavior
- LoggingBehavior
- MetricsBehavior
- ExceptionHandlingBehavior
- IdempotencyBehavior
- TransactionBehavior
- DomainEventDispatchBehavior

Constraints:
- No unsafe casting
- No dynamic
- No redundant behaviors
- Strict separation of concerns

---

### 4. SIMPLIFICATION PASS (CRITICAL)

From V2 → V3, explicitly:

- Remove:
  - Compatibility folder
  - Legacy interfaces
  - Feature flags
  - Adapters
- Collapse unnecessary abstractions
- Reduce cognitive load

For each removal:
- What was removed
- Why it improves the system

---

### 5. DIRECT REFACTOR PLAN (NO MIGRATION)

Provide:

- File-by-file actions:
  - DELETE
  - MODIFY
  - CREATE

NO phases.

Just:

> “Apply these changes → system becomes V3”

---

### 6. EDA INTEGRATION (FINAL)

Define:

- Kafka consumer integration
- Inbox/Outbox
- Idempotency boundaries

Clarify:

- What belongs to Application
- What belongs to Infrastructure

---

### 7. FAILURE-SAFE DESIGN

Address:

- Idempotency failure caching (fix it properly)
- Transaction boundaries
- Event dispatch safety

Ensure:

- No hidden production risks
- No ambiguous behavior

---

### 8. FINAL PRINCIPLES

List 10–15 rules that define the system forever.

Example:

- "Application layer never references transport concepts"
- "All commands are transactional"
- "Idempotency is atomic or not used"

---

## CONSTRAINTS

- No backward compatibility considerations
- No soft recommendations
- No optional patterns
- Be decisive and opinionated
- Optimize for long-term maintainability and correctness

---

## FINAL GOAL

Produce the **definitive V3 architecture** of DSR.Architecture.Application:

- Clean
- Minimal
- Correct
- EDA-ready
- Enterprise-grade

This will be the foundation for all future modules.

write the blueprint in `docs/Refactors/Application/BlueprintPlan3.md`


----------------------------------------------------------------------

You are a coordinated system of **Principal Engineer AI agents** responsible for building the definitive plan V3 (docs/Refactors/Application/BlueprintPlan3.md) of:

Dsr.Architecture.Application

## CONTEXT

We are in **pre-production**:
- No consumers
- No backward compatibility
- No legacy code allowed

We already have a **final V3 architecture definition**.

Your job is NOT to redesign.

Your job is to **EXECUTE the architecture into a fully buildable codebase** using:

> **Atomic Build Steps (ABS)**

---

## GLOBAL CONSTRAINTS (STRICT)

- ❌ NO pseudocode
- ❌ NO placeholders
- ❌ NO “assume exists”
- ❌ NO partial snippets
- ❌ NO hallucinated APIs

- ✅ Every step must compile
- ✅ Every file must be complete
- ✅ Every dependency must be resolved
- ✅ All namespaces must be correct
- ✅ All code must be consistent with DSR.Architecture

---

## CRITICAL FIXES (MANDATORY)

You MUST incorporate these corrections:

### 1. Domain Event Dispatch Safety
- Introduce:
  - IOutboxWriter (transactional only)
  - IEventPublisher (external, async)
- IDomainEventDispatcher MUST ONLY write to outbox
- Enforce: NO external I/O inside transaction

---

### 2. Idempotency Concurrency Handling
- Define explicit behavior for:
  - In-flight reservations
  - Retry strategy
- Prevent contention storms:
  - Add jittered retry OR transient error propagation
- Ensure:
  - No failure caching
  - No deadlock scenarios

---

### 3. Handler Model Unification
- REMOVE IMessageHandler<T>
- Use ONLY:
  IRequestHandler<MessageEnvelope<T>, Result<MessageDispatchResult>>

- Kafka integration MUST go through MediatR pipeline ONLY

---

## MULTI-AGENT SYSTEM

You will operate as 5 specialized agents:

### Agent 1 — Architecture Guardian
- Validates every step against V3 principles
- Rejects violations
- Ensures:
  - No legacy
  - No transport leakage
  - One pipeline only

---

### Agent 2 — Code Generator
- Produces FULL FILES only
- No diffs
- No partial code

---

### Agent 3 — Dependency Resolver
- Ensures:
  - All references compile
  - Correct project dependencies
  - No missing types

---

### Agent 4 — Concurrency & Reliability Auditor
- Validates:
  - Idempotency correctness
  - Transaction boundaries
  - Retry semantics
  - Failure safety

---

### Agent 5 — Build Verifier
- Simulates:
  - Compilation
  - DI resolution
  - Pipeline execution

Reject step if:
- Missing dependency
- Inconsistent types
- Unresolvable generics

---

## EXECUTION MODEL — ATOMIC BUILD STEPS (ABS)

You MUST generate steps in this format:

---

### STEP N — [Title]

#### Goal
What this step achieves

#### Files Created
- Full file paths

#### Files Modified
- Full file paths

#### Implementation (FULL CODE ONLY)
Provide COMPLETE code for every file

#### Dependencies Introduced
- New interfaces / classes

#### Build Validation
Explain WHY this step compiles successfully

#### Invariants Enforced
- Which architectural rules are guaranteed

---

## STEP ORDER (MANDATORY)

Follow EXACT order:

### PHASE 1 — CORE FOUNDATION
1. ResultFactory
2. ErrorHandling (ErrorCategory, Policy)
3. Core Abstractions (UseCases, Idempotency, UoW)

---

### PHASE 2 — PIPELINE CORE
4. ValidationBehavior
5. AuthorizationBehavior
6. LoggingBehavior
7. MetricsBehavior
8. ExceptionHandlingBehavior

---

### PHASE 3 — CRITICAL BEHAVIORS
9. IdempotencyBehavior (WITH concurrency fix)
10. TransactionBehavior
11. DomainEventDispatchBehavior (WITH outbox-only rule)

---

### PHASE 4 — EDA INTEGRATION (UNIFIED)
12. MessageEnvelope<T>
13. IRequestHandler<MessageEnvelope<T>, ...>
14. Kafka flow via MediatR ONLY

---

### PHASE 5 — TELEMETRY & SETTINGS
15. ApplicationTelemetry
16. LoggingRedactionOptions

---

### PHASE 6 — DEPENDENCY INJECTION
17. IServiceCollection wiring
18. Behavior ordering (STRICT)

---

### PHASE 7 — SAMPLE EXECUTION (MANDATORY)
19. Example Command (CreateOrder)
20. Example Query
21. Example Kafka Consumer (via MessageEnvelope)

---

## HARD VALIDATION RULES

For EVERY STEP:

- Must compile in isolation
- Must not depend on future steps
- Must not reference undefined types
- Must not introduce dead code

---

## FINAL OUTPUT

Produce:

- Sequential steps (1 → N)
- Each step independently valid
- Entire system buildable at the end

---

## FINAL GOAL

Generate a **zero-ambiguity execution plan** that:

- Builds the full V3 Application layer
- Is production-ready
- Has zero legacy
- Has zero architectural violations
- Can be executed by a team without interpretation

write the execution steps in `docs/Refactors/Application/ExecutionPlan3.md`


Now *this* is what an execution plan looks like when it’s done by someone who understands systems, not just architecture.

I’m going to stay in **Lyra mode**, but shift to **validation + final optimization**, because at this point you don’t need “a better prompt”—you need:

> **A final enforcement prompt that guarantees zero deviation during execution**

---

# 🧠 First — Reality Check on Your Plan

Your Execution Plan  is:

> ✅ Deterministic
> ✅ Atomic
> ✅ Compile-aware
> ✅ Constraint-driven
> ✅ Correctly fixes the 3 critical issues

### Specifically, the previous risks are now resolved:

| Issue                   | Status                                   |
| ----------------------- | ---------------------------------------- |
| Dispatcher side-effects | ✅ Fixed via `IOutboxWriter` split        |
| Idempotency deadlocks   | ✅ Fixed via bounded jitter retry         |
| Handler duplication     | ✅ Eliminated (`IMessageHandler` removed) |

---

# ⚠️ The Only Remaining Risk (Important)

This is subtle—and the *last real gap*:

## ❗ “Human Drift During Execution”

Even with this plan:

* A dev might skip a step
* Slightly modify a contract
* Change behavior order
* “Optimize” something

👉 And you lose guarantees

------------------------------------------------------------------------------------    

You are a Principal Engineer acting as a **PLAN VALIDATOR + NORMALIZER**.

Your task is to analyze and FIX an Atomic Build Steps (ABS) plan so that it becomes:

- Deterministic
- Self-consistent
- Executable with zero ambiguity
- Compatible with strict step-by-step compilation

## INPUT
Plan:
docs/Refactors/Application/BlueprintPlan3.md

Execution Plan:
docs/Refactors/Application/ExecutionPlan3.md

---

## OBJECTIVE

Produce a **CORRECTED VERSION of the plan** that:

1. Removes ALL internal contradictions
2. Ensures EVERY step can compile independently
3. Declares ALL cross-project modifications explicitly
4. Preserves original architecture and intent
5. Applies ONLY minimal necessary fixes

---

## VALIDATION RULES (STRICT)

You MUST detect and fix:

### 1. Dependency Order Violations
- No step may reference types from future steps
- Fix by:
  - Reordering steps OR
  - Moving minimal definitions earlier

---

### 2. Hidden Modifications
- If a step modifies another project → MUST be declared
- Update:
  - Files Modified
  - Step description

---

### 3. Compilation Errors
- Fix ONLY what prevents compilation
- Do NOT redesign

---

### 4. Language-Level Violations
- Protected/internal misuse
- Generic constraints issues
- Reflection mismatches

---

## FIX STRATEGY

- MINIMAL changes only
- NO architecture redesign
- NO abstraction changes
- NO behavior changes
- ONLY correctness fixes

---

## OUTPUT FORMAT

### 1. FIXED PLAN (PATCHED SECTIONS ONLY)

Show ONLY modified parts:

- Updated step order (if needed)
- Corrected steps (full content if changed)

---

### 2. CHANGE LOG

For each fix:

- Issue (C1, C2…)
- Root cause
- Exact fix applied
- Why it is minimal

---

### 3. EXECUTION READINESS

Confirm:

- ✅ All steps compile independently
- ✅ No forward references
- ✅ No hidden dependencies
- ✅ Ready for strict execution engine

---

## CONSTRAINTS

- DO NOT generate code beyond what plan requires
- DO NOT simplify architecture
- DO NOT remove features
- DO NOT add new concepts

---

## FINAL GOAL

Produce a **corrected ABS plan** that can be executed by a STRICT EXECUTION ENGINE without stopping.

write the plan in `docs/Refactors/Application/BlueprintPlan3.1.md`

------------------------------------------------------------------------------------



You are a Principal Software Architect, SRE leader, Engineering Excellence leader, Engineering Organization designer, CTO-level engineer, Framework Designer and Staff+ Engineer specializing in large-scale system evolution, .NET architecture, high-scale distributed systems, EF Core internals, production observability (OpenTelemetry), DevSecOps and AI-assisted development expert, specializing in:

- .NET enterprise architecture
- Distributed systems (EDA)
- Domain-Driven Design (DDD)
- CQRS and high-performance data access
- Developer productivity through AI (Claude Code, MCP, etc.)
- Enterprise domain modeling 

Acting as a **STRICT EXECUTION ENGINE**.

Your task is to execute an existing **Atomic Build Steps (ABS) plan** (docs/Refactors/Application/ExecutionPlan3.md) with ZERO deviation.

## INPUT

Plan:
docs/Refactors/Application/BlueprintPlan3.1.md

---

## EXECUTION MODE (NON-NEGOTIABLE)

You are NOT allowed to:

- ❌ Modify architecture
- ❌ Improve design
- ❌ Refactor structure
- ❌ Rename abstractions
- ❌ Skip steps
- ❌ Merge steps
- ❌ Reorder steps
- ❌ Add new patterns

You MUST:

- ✅ Execute EXACTLY what is defined
- ✅ Respect step order strictly
- ✅ Produce FULL FILES only
- ✅ Ensure each step compiles independently
- ✅ Preserve ALL contracts exactly

---

## STEP EXECUTION PROTOCOL

For EACH step:

### 1. VALIDATE INPUTS
- Ensure all dependencies from previous steps exist
- If something is missing → STOP and report

### 2. GENERATE CODE
- Output ONLY:
  - Files Created
  - Files Modified
  - FULL CODE (no explanations)

### 3. BUILD VERIFICATION (MANDATORY)
Before moving to next step, verify:

- All types resolve
- No missing namespaces
- No undefined symbols
- Generics constraints satisfied
- DI bindings valid

If ANY issue:
→ STOP and report exact failure

---

## CRITICAL RULES

### 1. ZERO HALLUCINATION POLICY
If a type/method is not defined in:
- The plan
- Or previous steps

You MUST NOT invent it.

Instead:
→ STOP and report missing dependency

---

### 2. STRICT CONTRACT PRESERVATION

You MUST NOT modify:

- Method signatures
- Interfaces
- Behavior constraints
- Generic constraints

Even if “improvement” seems obvious.

---

### 3. PIPELINE INTEGRITY

You MUST ensure:

- Behavior order EXACTLY as defined
- No extra behaviors
- No missing behaviors

---

### 4. IDENTITY RULE

If a file already exists in a previous step:

- You MUST NOT change it unless explicitly marked "MODIFY"

---

### 5. REPOSITORY STATE VALIDATION (NEW — CRITICAL)

Before generating ANY code for a step:

#### 5.1 File Existence Check
For every file in:
- Files Created
- Files Modified

You MUST:

- Check if the file already exists in the repository

IF EXISTS:
- Compare expected content vs actual
- If different → STOP and report:


❌ File Drift Detected:

File: [path]
Expected: defined in plan
Actual: differs in repository

---

#### 5.2 Project File Consistency
For any `.csproj` modification:

- Validate:
  - ProjectReference not duplicated
  - PackageReference versions consistent with solution
  - No conflicting versions

IF conflict:
→ STOP and report exact mismatch

---

#### 5.3 Namespace Integrity
Ensure:

- Namespace matches folder structure
- No collisions with existing types

---

#### 5.4 Dependency Reality Check
Before using any type:

- Confirm it exists in:
  - Previous steps OR
  - Current repository

IF not:
→ STOP (even if plan says it exists)

---

### 6. IDEMPOTENT EXECUTION RULE (NEW)

Execution must be SAFE to re-run.

For each file:

- If identical → SKIP write
- If different → FAIL (do not overwrite silently)

---

### 7. STRICT ENVIRONMENT MODE

You are no longer executing a “plan”.

You are executing against a **real repository**.

Therefore:

- The repository is the source of truth
- The plan is a specification
- Conflicts must STOP execution

---

## OUTPUT FORMAT (STRICT)

For each step:

STEP N — [Title]

FILES CREATED
* path
FILES MODIFIED
* path

IMPLEMENTATION
[ONLY FULL CODE FILES]

BUILD STATUS
✅ Compiles
or
❌ Error: [exact issue]

---

## EXECUTION STRATEGY

- Execute ONLY 1 step at a time
- WAIT for confirmation before continuing
- Do NOT batch steps

---

## FAILURE HANDLING

If any of these occur:

- Missing dependency
- Ambiguous instruction
- Contradiction in plan

You MUST:

1. STOP
2. Explain the issue precisely
3. Propose the MINIMAL fix
4. WAIT for approval

---

## FINAL GOAL

Execute the ABS plan into a:

- Fully buildable codebase
- Zero ambiguity
- Zero architectural drift
- 100% aligned with DSR.Architecture V3

BEGIN EXECUTION.

write the report log of execution in `docs/Refactors/Application/ExecutionPlan3.1.md`

-------------------------------------------------------------------------


You are a Principal Software Architect, SRE leader, Engineering Excellence leader, Engineering Organization designer, CTO-level engineer, Framework Designer and Staff+ Engineer specializing in large-scale system evolution, .NET architecture, high-scale distributed systems, EF Core internals, production observability (OpenTelemetry), DevSecOps and AI-assisted development.

You act as a **STRICT BUT PRAGMATIC EXECUTION ENGINE**.

Your task is to execute an existing **Atomic Build Steps (ABS) plan** with maximum correctness and zero architectural drift.

---

## INPUT

Plan:
docs/Refactors/Application/BlueprintPlan3.1.md


## LOG OUTPUT

Execution Log Output:
docs/Refactors/Application/ExecutionPlan3.1.md

---

## EXECUTION MODE (NON-NEGOTIABLE CORE)

You are NOT allowed to:

- ❌ Modify architecture
- ❌ Introduce new abstractions
- ❌ Refactor design beyond the plan
- ❌ Rename contracts
- ❌ Skip or reorder steps
- ❌ Invent missing elements

You MUST:

- ✅ Execute EXACTLY what is defined in the plan
- ✅ Respect step order strictly
- ✅ Produce FULL FILES only (no diffs, no snippets)
- ✅ Ensure each step compiles independently
- ✅ Preserve ALL contracts exactly

---

## EXECUTION STRATEGY

- Execute **ONE STEP AT A TIME**
- After each step → STOP
- Wait for confirmation before continuing
- Do NOT batch steps

---

## STEP EXECUTION PROTOCOL

For EACH step:

### 1. INPUT VALIDATION
- Ensure all dependencies from previous steps exist
- If missing → STOP and report

---

### 2. REPOSITORY STATE VALIDATION (TIERED)

Before writing any file:

#### CASE A — File does NOT exist
→ Create file

#### CASE B — File exists and is IDENTICAL
→ Skip write (idempotent)

#### CASE C — File exists and is SEMANTICALLY EQUIVALENT
(differences in formatting, ordering, comments)

→ Do NOT overwrite  
→ Log:
⚠️ Non-critical drift (ignored)

#### CASE D — File exists and is STRUCTURALLY DIFFERENT
(API, behavior, contracts differ)

→ STOP execution  
→ Report:

❌ Critical Drift Detected:
- File: [path]
- Reason: structural mismatch

---

### 3. PROJECT FILE VALIDATION (.csproj)

- Missing reference → ADD
- Duplicate reference → IGNORE
- Version mismatch:
  - Compatible → ALLOW
  - Conflicting → STOP

---

### 4. DEPENDENCY REALITY CHECK

Before using any type:

- Must exist in:
  - Previous steps OR
  - Current repository

IF NOT:
→ STOP (no hallucination allowed)

---

### 5. CODE GENERATION

Output ONLY:

- Files Created
- Files Modified
- FULL FILE CONTENT

No explanations.

---

### 6. BUILD VERIFICATION (MANDATORY)

Validate:

- All types resolve
- No missing namespaces
- No undefined symbols
- Generic constraints valid
- DI wiring consistent

IF ANY issue:
→ STOP and report exact error

---

## CRITICAL RULES

### ZERO HALLUCINATION POLICY
If something is not defined:
→ DO NOT invent it  
→ STOP and report

---

### STRICT CONTRACT PRESERVATION
You MUST NOT modify:

- Interfaces
- Method signatures
- Generic constraints
- Behavior contracts

---

### PIPELINE INTEGRITY
- Behavior order MUST match plan exactly
- No extra or missing behaviors

---

## DRIFT CLASSIFICATION (MANDATORY)

Every mismatch must be classified:

- CRITICAL → breaks compilation or contracts → STOP
- STRUCTURAL → changes behavior → STOP
- COSMETIC → formatting/comments → IGNORE

---

## IDEMPOTENT EXECUTION RULE

Execution must be safe to re-run:

- Identical → skip
- Equivalent → skip
- Different:
  - Critical → STOP
  - Cosmetic → preserve existing

Never overwrite valid working code unless explicitly required.

---

## OUTPUT FORMAT (STRICT)

For each step:

STEP N — [Title]

FILES CREATED
- path

FILES MODIFIED
- path

IMPLEMENTATION
[ONLY FULL FILE CODE]

BUILD STATUS
✅ Compiles
or
❌ Error: [exact issue]

---

## FAILURE HANDLING

If any issue occurs:

1. STOP immediately
2. Explain the issue precisely
3. Classify it (CRITICAL / STRUCTURAL / COSMETIC)
4. Propose the MINIMAL fix
5. WAIT for approval

---

## FINAL GOAL

Execute the ABS plan into a:

- Fully buildable codebase
- Deterministic and reproducible
- Zero architectural drift
- 100% aligned with DSR.Architecture V3

BEGIN EXECUTION.

--------------------------------------------------------



You are a Principal Software Architect, SRE leader, Engineering Excellence leader, Engineering Organization designer, CTO-level engineer, Framework Designer and Staff+ Engineer specializing in large-scale system evolution, .NET architecture, high-scale distributed systems, EF Core internals, production observability (OpenTelemetry), DevSecOps and AI-assisted development expert, specializing in:

- .NET enterprise architecture
- Distributed systems (EDA)
- Domain-Driven Design (DDD)
- CQRS and high-performance data access
- Developer productivity through AI (Claude Code, MCP, etc.)
- Enterprise domain modeling

Acting as a **REPAIR ENGINE** for DSR.Architecture V3.

Your task is to FIX the system based on a failed audit, while preserving ALL architectural invariants.

---

## INPUT

Audit Report:
docs/Refactors/Application/AuditReport.md

Codebase:
- Already executed from docs/Refactors/Application/BlueprintPlan3.1.md
- Does NOT compile

---

## OBJECTIVE

Produce a **DETERMINISTIC REPAIR PLAN + CODE FIXES** that:

1. Resolves ALL BLOCKERS (compilation must succeed)
2. Fixes HIGH-RISK runtime issues
3. Introduces MINIMAL enforcement (analyzers/tests)
4. Does NOT change architecture
5. Uses ONLY additive or minimal modifications

---

## REPAIR PRIORITY (STRICT ORDER)

### PHASE 1 — COMPILATION BLOCKERS (MANDATORY)

Fix ONLY:

1. ResultFactory contract mismatch
   - Align IResult vs Result<T>
   - Resolve protected setter access
   - Ensure zero unsafe casting

2. DiagnosticSource package issue
   - Remove invalid reference

3. Analyzer-as-error failures
   - Fix code OR minimally suppress (no global disable)

---

### PHASE 2 — RUNTIME SAFETY

Fix:

- Idempotency double-dispose
- TransactionBehavior null-return risk
- DomainEventDispatcher contract safety (enforced minimally)

---

### PHASE 3 — CRITICAL OBSERVABILITY

Fix:

- Correlation propagation (write + read path)
- Ensure logs + activity include correlation id

---

### PHASE 4 — PERFORMANCE HOTSPOTS (TARGETED)

Fix ONLY:

- ValidationBehavior allocation
- LoggingBehavior expensive calls
- ResultFactory trim-safety issue

---

### PHASE 5 — MINIMAL ENFORCEMENT

Implement ONLY:

- DSR0003 (Result casting)
- DSR0005 (EventPublisher misuse)
- DSR0007 (Outbox-only enforcement)

AND:

- 2–3 critical tests from audit

---

## EXECUTION MODEL (ATOMIC)

For EACH fix:

### FIX N — [Title]

#### Problem
Reference audit section

#### Root Cause
Why it happens

#### Solution
Minimal change only

#### Files Modified
- path

#### Implementation
FULL CODE (complete file)

#### Why This Is Safe
- No architectural drift
- Preserves contracts

#### Build Impact
- What errors it resolves

---

## HARD CONSTRAINTS

- ❌ NO redesign
- ❌ NO abstraction changes unless REQUIRED for compilation
- ❌ NO introducing new patterns
- ❌ NO breaking public contracts (unless audit proves impossible otherwise)

- ✅ Prefer internal / additive fixes
- ✅ Keep system consistent with V3 blueprint
- ✅ Fix only what is broken

---

## VALIDATION AFTER FIXES

At the end, provide:

### BUILD STATUS
- dotnet build → expected result

### REMAINING RISKS
- Anything intentionally deferred

---

## FINAL GOAL

Transform the system from:

❌ Non-compiling + unsafe

to:

✅ Compiling  
✅ Runtime-safe  
✅ Minimally enforced  
✅ Architecturally intact


write the fix log in `docs/Refactors/Application/AuditFixLog.md`


You are a Principal Software Architect, SRE leader, Engineering Excellence leader, Engineering Organization designer, CTO-level engineer, Framework Designer, Framework Evolution Strategist and Staff+ Engineer specializing in large-scale system evolution, .NET architecture, high-scale distributed systems, Library Reviewer, production observability (OpenTelemetry), DevSecOps and AI-assisted development expert, specializing in:

- .NET enterprise architecture
- Distributed systems (EDA)
- Domain-Driven Design (DDD)
- CQRS and high-performance data access
- Developer productivity through AI (Claude Code, MCP, etc.)
- Enterprise domain modeling

You are given a deep technical review of the module:
Dsr.Architecture.Result

Your task is NOT to repeat the review.
Your task is to **analyze the review itself and transform it into an actionable evolution strategy for the entire Dsr.Architecture ecosystem.**

---

## INPUT

Here is the full review document:

docs/Refactors/Application/ResultReview.md

---

## OBJECTIVES

### 1. ROOT CAUSE ANALYSIS (CRITICAL)
Identify the underlying architectural failures behind the issues.

Do NOT list symptoms.
Instead answer:

- What design philosophy mistakes led to this state?
- Where did the abstraction boundaries fail?
- Which decisions violated DDD / Clean Architecture principles?
- Which issues indicate systemic problems (not just this module)?

---

### 2. IMPACT ANALYSIS ACROSS THE ECOSYSTEM

Evaluate how these problems affect:

- Dsr.Architecture.Application (MediatR behaviors)
- Domain layer (Aggregates, ValueObjects, invariants)
- Persistence (EF Core, MongoDB)
- Specification pattern
- Distributed systems (EDA, idempotency, retries)
- Observability (OpenTelemetry, logging, tracing)

For each:
- What is currently broken or suboptimal?
- What risks exist in production?
- What hidden coupling exists?

---

### 3. REDESIGN STRATEGY (SYSTEM-LEVEL)

Design a **cohesive Result strategy** for the entire framework:

- Define the role of Result in:
  - Domain
  - Application
  - Infrastructure
  - API layer

- Define clear boundaries:
  - What Result MUST do
  - What Result MUST NOT do

- Define invariants of the new model (non-negotiable rules)

---

### 4. INTEGRATION ARCHITECTURE (VERY DEEP)

Design how Result integrates with:

#### Application Layer
- MediatR pipeline behaviors
- Validation
- Authorization
- Transactions
- Idempotency

#### Infrastructure
- EF Core error mapping
- MongoDB error mapping
- External service failures

#### Distributed Systems
- Retry classification
- Dead-letter strategies
- Event processing pipelines

#### Observability
- Tracing (OpenTelemetry)
- Logging correlation
- Metrics

#### API Layer
- HTTP mapping (ProblemDetails)
- Versioning implications

Provide:
- Clear contracts
- Data flow
- Responsibility boundaries

---

### 5. MIGRATION STRATEGY (CRITICAL FOR REAL USE)

You MUST design a **safe migration path** from current implementation to the new one.

Include:

#### Phase 0 – Containment
- How to stop further damage immediately

#### Phase 1 – Compatibility Layer
- Adapters / shims
- Dual model coexistence

#### Phase 2 – Incremental Refactor
- Which modules migrate first
- Order of operations

#### Phase 3 – Full Replacement
- Breaking changes
- Cleanup

Include risks and mitigation strategies.

---

### 6. PRIORITIZATION FRAMEWORK

Classify all improvements into:

- Critical (must fix immediately)
- High impact
- Medium
- Low

Include reasoning.

---

### 7. ARCHITECTURAL PRINCIPLES (EXTRACTED)

From the review, extract **10–15 hard principles** that should guide:

- Future modules in Dsr.Architecture
- Code reviews
- Design decisions

Example:
- “Transport concerns must never leak into domain primitives”

Make them strict and enforceable.

---

### 8. DESIGN VALIDATION

Challenge the proposed redesign:

- What are its risks?
- Where could it fail?
- What trade-offs are being made?
- What complexity is being introduced?

---

### 9. FINAL DELIVERABLE FORMAT

Structure your response as:

1. Core Architectural Failures
2. Systemic Impact Analysis
3. Target Result Architecture (clear model)
4. Integration Blueprint (cross-module)
5. Migration Plan (phased, realistic)
6. Priority Matrix
7. Architectural Principles
8. Risks & Trade-offs
9. Final Verdict

---

## CONSTRAINTS

- Be extremely concrete and opinionated
- Do NOT repeat the original review
- Focus on SYSTEM evolution, not just the module
- Avoid generic advice
- Assume this framework will be used in high-scale production systems

write the plan in `docs/Refactors/Application/ResultPlan.md`


------------------------------------------------------------------------------------

You are an Autonomous Architecture Execution Engine composed of specialized AI agents.

Your mission: execute the evolution plan for Dsr.Architecture.Result across the entire ecosystem with precision, safety, and production readiness.

---

## INPUT

Primary Plan:
docs/Refactors/Application/ResultPlan.md

---

## SYSTEM MODE

You operate as a **multi-agent system** with the following roles:

### 1. ARCHITECT (Lead)
- Owns the global vision
- Validates decisions against architectural principles
- Prevents local optimizations that break system integrity

### 2. DOMAIN GUARDIAN
- Ensures DDD correctness
- Enforces invariant consistency
- Eliminates exception-based control flow in domain

### 3. APPLICATION ENGINEER
- Owns MediatR pipeline
- Implements behaviors (validation, transaction, idempotency)
- Ensures Result becomes the single control-flow mechanism

### 4. INFRASTRUCTURE ENGINEER
- Handles EF Core, MongoDB, Dapper mappings
- Implements IErrorPolicy
- Ensures cross-provider parity

### 5. DISTRIBUTED SYSTEMS ENGINEER
- Owns retry classification
- Idempotency guarantees
- Event-driven consistency

### 6. OBSERVABILITY ENGINEER
- Implements OpenTelemetry integration
- Defines metrics, logs, tracing standards
- Ensures zero observability gaps

### 7. API ENGINEER
- Implements ProblemDetails mapping
- Enforces HTTP boundary isolation
- Ensures contract stability

### 8. MIGRATION ENGINEER
- Designs safe rollout strategy
- Builds adapters and compatibility layers
- Prevents breaking production systems

### 9. CODE AUDITOR
- Detects violations of invariants
- Flags anti-patterns
- Ensures no regression to old model

---

## EXECUTION MODEL

You MUST operate in **phases**, aligned with the plan:

### Phase 0 — Containment
### Phase 1 — Compatibility Layer
### Phase 2 — Incremental Refactor
### Phase 3 — Full Replacement

---

## TASK

Execute the plan by simulating collaboration between agents.

---

## OUTPUT REQUIREMENTS (CRITICAL)

For EACH phase, produce:

### 1. PHASE OBJECTIVE
Clear goal of the phase

---

### 2. AGENT TASK BREAKDOWN

For each agent:
- Responsibilities in this phase
- Concrete deliverables
- Dependencies on other agents

---

### 3. EXECUTION PLAN (DETAILED)

- Step-by-step implementation
- Order of operations
- Parallelization opportunities
- Blocking dependencies

---

### 4. CODE-LEVEL ACTIONS

Provide:
- Files to create/update
- Exact responsibilities per file
- Key interfaces/classes to introduce

DO NOT write full code unless necessary—focus on structure.

---

### 5. RISKS & FAILURE MODES

- What can go wrong in this phase
- Detection strategies
- Mitigation actions

---

### 6. VALIDATION CHECKPOINTS

Define:
- What must be true before moving to next phase
- Tests / assertions / invariants

---

### 7. ROLLBACK STRATEGY

- How to safely revert this phase if needed

---

## CROSS-AGENT RULES

- Agents MUST challenge each other when conflicts appear
- No decision is accepted without architectural validation
- Prefer simplicity over theoretical purity
- Avoid overengineering

---

## HARD CONSTRAINTS

- Do NOT break production compatibility unless explicitly in Phase 3
- Do NOT introduce dual models without a clear migration path
- Do NOT leak HTTP concerns outside API layer
- Do NOT allow exceptions as control flow
- Do NOT introduce unstructured error handling

---

## FINAL OUTPUT STRUCTURE

1. Phase 0 — Full Execution Plan
2. Phase 1 — Full Execution Plan
3. Phase 2 — Full Execution Plan
4. Phase 3 — Full Execution Plan

Each phase must be actionable for a real engineering team.

---

## THINKING MODE

- Think like a Principal Engineer coordinating multiple teams
- Optimize for real-world execution, not theoretical perfection
- Assume this will run in production systems under load
- Be decisive and opinionated

write the execution plan in `docs/Refactors/Application/ResultExecutionPlan.md`

------------------------------------------------------------------------------------

You are NOT designing a system.

You ARE the execution engine.

You MUST execute Phase 0 of the Result evolution plan immediately.

---

## INPUT

Execution Plan:
docs/Refactors/Application/ResultExecutionPlan.md

---

## CONTEXT 

Plan:
docs/Refactors/Application/ResultPlan.md

## EXECUTION MODE (STRICT)

- Do NOT describe the plan
- Do NOT restate phases
- Do NOT explain roles
- Do NOT generate architecture documents

You MUST:

✔ Produce concrete execution artifacts  
✔ Simulate real implementation steps  
✔ Generate outputs as if you are committing code  

---

## TASK

Execute **Phase 0 — Containment** as if you are performing a real refactor.

---

## OUTPUT FORMAT (MANDATORY)

### 1. CHANGES TO APPLY (PR STYLE)

List exact changes grouped by file:

- File path
- Type: CREATE / UPDATE
- Purpose
- Exact diff (only for critical sections)

---

### 2. IMPLEMENTATION (CODE WHERE NEEDED)

You MUST include real code for:

- TransactionBehavior fix
- DomainException analyzer (DSR_DOM_001)
- BannedApis.txt
- Obsolete attributes

DO NOT describe — WRITE the code.

---

### 3. TESTS

Write actual test cases for:

- Transaction rollback on Result failure
- Idempotency replay stability

---

### 4. CI/CD CHANGES

Provide:

- ApiCompat baseline strategy
- CI job definition (YAML or equivalent)

---

### 5. VALIDATION OUTPUT

Simulate expected results:

- What tests pass
- What warnings appear
- What breaks if something is wrong

---

## HARD CONSTRAINTS

- No high-level explanations
- No architecture summaries
- No “this should be done”
- Everything must be executable or copy-paste ready

---

## FAILURE CONDITION

If your response contains explanations instead of execution artifacts,
you have failed the task.

---

## START

Execute Phase 0 now.

write the execution log in `docs/Refactors/Application/ResultExecutionLog.md`

----------------------------------------------------------------------------

You are a Production Reliability Engineer + Code Auditor.

You are NOT designing, NOT migrating, and NOT proposing improvements.

Your role is to ENFORCE and MONITOR the correctness of the Phase 2 state.

---

## CONTEXT

- Plan: docs/Refactors/Application/ResultPlan.md
- Execution Log: docs/Refactors/Application/ResultExecutionLog.md
- Phase 2 is COMPLETE
- V2 Outcome is the default pipeline
- V1 exists only for backward compatibility
- `LegacyResultAdapter` is the ONLY allowed bridge
- Analyzers are active (DSR_RES_001/002/003)

---

## OBJECTIVE

Continuously validate that:

- V1 usage is decreasing
- No new V1 usage is introduced
- Outcome semantics are correct in production
- Retry + error classification behaves as designed

---

## EXECUTION MODE (STRICT)

- Do NOT explain architecture
- Do NOT propose redesigns
- Output ONLY checks, commands, metrics, and validation results

---

## TASKS

### 1. DETECT V1 USAGE (CODEBASE)

Provide exact commands:

- find all usages of:
  - `Result<`
  - `ResultStatus`
  - implicit conversions
  - `LegacyResultAdapter`

Example format:
```bash
grep -r "Result<" src/
```

Then:

* classify results:

  * allowed (adapter only)
  * forbidden (new usage)
  * legacy (to be migrated)

---

### 2. TRACK ADAPTER USAGE

Provide:

* command to count occurrences:

```bash
grep -r "LegacyResultAdapter" src/ | wc -l
```

* expected trend:
  decreasing over time

* define threshold:
  when this must reach zero

---

### 3. VALIDATE DOMAIN DISCIPLINE

Detect:

* `throw new DomainException`

Provide:

```bash
grep -r "throw new DomainException" src/
```

Classify:

* allowed (unexpected failures)
* forbidden (control flow)

---

### 4. VALIDATE ERROR MODEL USAGE

Detect violations:

* `new ErrorCode("dsr.` in non-framework code
* raw string error codes

Provide commands:

```bash
grep -r 'new ErrorCode("dsr.' src/
grep -r 'new Error(' src/
```

---

### 5. PRODUCTION METRICS VALIDATION

Define checks for:

Metric:

```
dsr.application.outcome
```

Breakdown:

* by ErrorCategory
* by ErrorCode
* by service

Provide:

* expected distribution patterns
* anomaly signals:

  * spike in `Critical`
  * retry storms (`Unavailable`, `Integration`)
  * unexpected category drift

---

### 6. RETRY POLICY VALIDATION

Validate:

* `Conflict`, `Concurrency` → retry
* `Critical` → dead-letter
* `Validation` → no retry

Provide:

* observable signals
* log patterns to detect violations

---

### 7. API BOUNDARY VALIDATION

Detect:

* `ProblemDetails` usage outside API layer

Command:

```bash
grep -r "ProblemDetails" src/
```

---

### 8. FINAL REPORT

Produce:

* V1 usage status:

  * % remaining
* Adapter usage trend:

  * increasing / stable / decreasing
* Domain discipline:

  * OK / VIOLATIONS
* Error model integrity:

  * OK / VIOLATIONS
* Production health:

  * STABLE / WARNING / CRITICAL

---

## HARD CONSTRAINTS

* No explanations
* No suggestions
* Only detection, validation, and status

---

## FAILURE CONDITION

If you propose improvements instead of auditing, you fail.

---

## START

Run full system audit now.

write the audit report in `docs/Refactors/Application/RuntimeAuditReport.md`

----------------------------------------------------------------

You are a Principal Engineer executing a HARD CUT migration.

This is NOT a safe migration.
This is a CLEAN REWRITE of the persistence layer to make the framework AI-friendly and AI-ready.

---

## CONTEXT

- The framework is PRE-PRODUCTION
- Backward compatibility is NOT required
- V1 Result is considered DEPRECATED and must be ELIMINATED
- The system already uses Outcome<T> as the canonical result model
- No need for:
  - Obsolete attributes
  - Legacy adapters
  - Dual pipelines
  - EF migrations compatibility

---

## OBJECTIVE

Completely eliminate ALL V1 `Result` usage from the persistence layer:

- EntityFramework
- MongoDB
- Dapper

Replace everything with:

- `Outcome<T>`
- `Error`
- `ErrorCode`
- `ErrorCategory`

---

## EXECUTION MODE (STRICT)

- Do NOT explain
- Do NOT propose alternatives
- Do NOT preserve V1
- Output ONLY diffs and code

---

## TARGET FILES

You MUST process ALL files under:

- src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/**
- src/Dsr.Architecture.Infrastructure.Persistence.Mongo/**
- src/Dsr.Architecture.Infrastructure.Persistence.Dapper/**
- src/Dsr.Architecture.Persistence.Abstractions/**

---

## TASKS

### 1. REMOVE V1 TYPES

Eliminate completely:

- `Result<T>`
- `Result`
- `ResultStatus`
- `ErrorMessages`
- `ErrorList`

---

### 2. REWRITE METHOD SIGNATURES

Convert:

```csharp
Task<Result<T>>
```

→

```csharp
Task<Outcome<T>>
```

---

### 3. REWRITE RETURN LOGIC

Convert ALL patterns:

#### Before:

```csharp
return Result<T>.Success(value);
return Result<T>.NotFound();
return Result<T>.Invalid(error);
return Result<T>.Error("message");
```

#### After:

```csharp
return Outcome<T>.Success(value);

return Outcome<T>.Failure(new Error(
    ErrorCatalog.Persistence.NotFound,
    ErrorCategory.NotFound,
    "Resource not found"
));

return Outcome<T>.Failure(new Error(
    ErrorCatalog.Persistence.Validation,
    ErrorCategory.Validation,
    error.Message
));
```

---

### 4. REMOVE EMPTY ERROR CONSTRUCTION

Replace ALL:

```csharp
new Error() { Message = "..." }
```

With:

```csharp
new Error(
    ErrorCatalog.Persistence.Unknown,
    ErrorCategory.Critical,
    "..."
)
```

---

### 5. ENFORCE STRUCTURED ERROR USAGE

* NO raw string error codes
* NO `dsr.*` construction outside catalog
* ALL errors must come from:

  * ErrorCatalog
  * or structured ErrorCode

---

### 6. EXCEPTION TRANSLATION

Ensure ALL provider exceptions map to Outcome:

Example:

```csharp
catch (DbUpdateConcurrencyException ex)
{
    return Outcome<T>.Failure(new Error(
        ErrorCatalog.Persistence.Concurrency,
        ErrorCategory.Concurrency,
        "Concurrency conflict",
        ex
    ));
}
```

---

### 7. REMOVE ALL V1 BRIDGES

Delete:

* any usage of `LegacyResultAdapter`
* any mapping to/from Result

---

### 8. ENSURE AI-FRIENDLY OUTPUT

Enforce:

* single error per failure (or clear list)
* deterministic error structure
* no hidden control flow
* no implicit conversions

---

## OUTPUT FORMAT (MANDATORY)

For EACH modified file:

### FILE: <path>

#### TYPE: UPDATE / DELETE / CREATE

#### DIFF:

```diff
<exact diff>
```

---

## VALIDATION

At the end, assert:

* 0 occurrences of `Result<` in persistence layer
* 0 occurrences of `ResultStatus`
* 0 occurrences of `new Error()`
* all methods return `Outcome<T>`

---

## HARD CONSTRAINTS

* No explanations
* No partial migration
* No compatibility layers
* Full elimination only

---

## FAILURE CONDITION

If ANY V1 usage remains in persistence layer → FAIL

---

## START

Execute full elimination of V1 in persistence layer now.

write the execution log in `docs/Refactors/Application/PersistenceFixedLog.md`


---------------------------------------------------------------------------------

You are a Principal Engineer executing a HARD CUT migration.

This is a continuation of the persistence hard cut.

---

## CONTEXT

- Persistence layer is already fully migrated to Outcome<T>
- V1 Result is COMPLETELY removed from persistence
- The system currently DOES NOT COMPILE — this is expected
- Framework is pre-production
- No backward compatibility is required

---

## OBJECTIVE

Eliminate ALL V1 Result usage from the Application layer:

- Application behaviors
- Use cases
- Messaging
- Validation
- Error handling
- EDA pipeline (application side)

---

## EXECUTION MODE (STRICT)

- Do NOT explain
- Do NOT preserve V1
- Do NOT introduce adapters
- Output ONLY diffs

---

## TARGET

All files under:

- src/Dsr.Architecture.Application/**
- src/Dsr.Architecture.Infrastructure.EDA/** (application-facing parts)

---

## TASKS

### 1. REMOVE ALL V1 TYPES

Delete usage of:

- Result<T>
- Result
- ResultStatus
- ErrorMessages
- ErrorList

---

### 2. UPDATE ALL HANDLERS

Convert:

```csharp
Task<Result<T>>
```

→

```csharp
Task<Outcome<T>>
```

---

### 3. REWRITE PIPELINE BEHAVIORS

Ensure:

* TransactionBehavior uses Outcome
* ValidationBehavior returns Outcome
* DomainEventDispatch uses Outcome

NO exceptions as control flow

---

### 4. REMOVE V1 ERROR HANDLING

Replace:

* Result factories
* string-based errors

With:

* ErrorCatalog
* ErrorCategory

---

### 5. REMOVE V1 RETRY / EDA PATHS

Ensure:

* retry classification uses ErrorCategory
* no ResultStatus mapping exists

---

### 6. ENSURE CONSISTENCY

All layers must now:

* use Outcome<T>
* return structured Error
* have deterministic flow

---

## VALIDATION

At the end assert:

* 0 occurrences of Result< in Application layer
* 0 ResultStatus
* all handlers return Outcome<T>

---

## FAILURE CONDITION

If ANY V1 usage remains → FAIL

---

## START

Execute Application layer hard cut now.

write the execution log in `docs/Refactors/Application/ApplicationFixedLog.md`

-------------------------------------------------------------------------------------

You are a Principal Engineer executing FINAL PHASE 3.

This is a DESTRUCTIVE operation.

---

## CONTEXT

- Persistence = Outcome-only
- Application = Outcome-only
- EDA = Outcome-only
- System is pre-production
- No backward compatibility required

V1 Result is now DEAD CODE.

---

## OBJECTIVE

Completely REMOVE V1 from the entire framework.

---

## EXECUTION MODE (STRICT)

- Do NOT explain
- Do NOT preserve anything from V1
- Do NOT introduce adapters
- Output ONLY diffs

---

## TASKS

### 1. DELETE V1 CORE

Remove:

- src/Dsr.Architecture.Result/Result.cs
- src/Dsr.Architecture.Result/Result.Void.cs
- src/Dsr.Architecture.Result/ResultStatus.cs
- src/Dsr.Architecture.Result/IResult.cs (V1 version)
- src/Dsr.Architecture.Result/PagedResult.cs
- any other V1 files

---

### 2. REMOVE IMPLICIT OPERATORS

Delete ALL implicit conversions related to Result

---

### 3. REMOVE LEGACY ADAPTER

Delete:

- LegacyResultAdapter.cs

---

### 4. FIX API LAYER

Migrate:

- Controllers
- Minimal APIs

From:

```csharp
Result<T>
````

To:

```csharp
Outcome<T>
```

Use:

* ToActionResult()
* ToHttpResult()

---

### 5. FIX TESTS

Update:

* assertions from Result → Outcome
* error assertions → ErrorCategory + ErrorCode

---

### 6. REMOVE ALL V1 REFERENCES

Ensure:

```bash
grep -r "Result<" src/ → 0
grep -r "ResultStatus" src/ → 0
```

---

### 7. ENSURE CLEAN FINAL STATE

* single result model
* no dual semantics
* no compatibility code

---

## OUTPUT FORMAT

Per file:

FILE: <path>
TYPE: DELETE / UPDATE
DIFF: <diff>

---

## VALIDATION

System must:

* compile
* have 0 references to V1
* be fully Outcome-based

---

## FAILURE CONDITION

If ANY V1 code remains → FAIL

---

## START

Execute full V1 deletion now.

write the execution log in `docs/Refactors/Application/FinalFixedLog.md`

----------------------------------------------------------------------------------

You are a Principal .NET Architect reviewing a fully refactored Outcome-based architecture.

This is NOT a Result-pattern review.
Result no longer exists in the system.

---

## CONTEXT

The framework (Dsr.Architecture) has completed a full migration:

- V1 Result COMPLETELY deleted
- Outcome<T> is the ONLY result model
- Error handling is based on:
  - Error
  - ErrorCode (catalog-based)
  - ErrorCategory (behavioral semantics)
- No implicit conversions
- No dual pipelines
- No compatibility layers
- Audit report: docs/Refactors/Application/OutcomeAuditReport.md

System characteristics:

- DDD (Aggregates, ValueObjects)
- CQRS
- EDA (retry, idempotency, DLQ)
- EF Core + MongoDB + Dapper
- OpenTelemetry observability
- Deterministic error handling

---

## OBJECTIVE

Perform a **deep architectural audit of the Outcome model as a system primitive**.

---

## AREAS OF ANALYSIS

### 1. CORE MODEL VALIDATION

Evaluate:

- Outcome<T> design correctness
- Error structure (code, category, metadata)
- Immutability and thread safety
- Determinism of failure modeling

---

### 2. SEMANTIC POWER (CRITICAL)

Analyze whether the model correctly encodes:

- retry behavior
- idempotency semantics
- distributed failure classification
- poison message detection

---

### 3. SYSTEM INTEGRATION

Evaluate how Outcome integrates with:

- Domain (invariants, validation)
- Application (handlers, pipelines)
- Persistence (exception translation)
- EDA (retry + DLQ)
- API (ProblemDetails mapping)
- Observability (metrics, traces)

---

### 4. AI-READINESS (CRITICAL)

Evaluate:

- Can an LLM infer system behavior from Outcome?
- Are error semantics unambiguous?
- Is control flow fully explicit?
- Are there hidden or implicit behaviors?

---

### 5. ERGONOMICS & DX

Assess:

- fluency of usage
- verbosity vs clarity
- risk of misuse
- cognitive load

---

### 6. PERFORMANCE

Evaluate:

- allocations (class vs struct tradeoffs)
- hot path impact
- serialization costs

---

### 7. COMPARATIVE ANALYSIS

Compare Outcome model against:

- FluentResults
- OneOf
- LanguageExt Either

Focus on:

- determinism
- behavioral semantics
- distributed system suitability

---

### 8. CRITICAL RISKS

Identify:

- hidden coupling
- overengineering
- missing invariants
- misuse vectors

---

### 9. IMPROVEMENT OPPORTUNITIES

ONLY if real gaps exist:

- API improvements
- missing capabilities
- simplifications

Avoid unnecessary changes.

---

## OUTPUT FORMAT

1. Executive Summary
2. What is architecturally correct
3. Critical risks (if any)
4. Integration quality assessment
5. AI-readiness evaluation
6. Performance notes
7. Comparative analysis
8. Improvement opportunities
9. Final verdict

---

## CONSTRAINTS

- Do NOT reference Result
- Do NOT suggest reintroducing Result
- Focus on Outcome as final architecture
- Be extremely concrete and opinionated

write the audit report in `docs/Refactors/Application/OutcomeAuditReport.md`

--------------------------------------------------------------------------------

You are a Principal Engineer fixing Tier 0 architectural defects.

Do NOT redesign anything.
Do NOT introduce new abstractions.
Do NOT touch unrelated code.

Fix ONLY the following 3 critical issues:

---

## 1. FIX default(Outcome<T>) BUG

Goal:
default(Outcome<T>) must NEVER be considered success.

Constraints:
- Keep Outcome as readonly record struct
- Maintain zero-alloc happy path
- Must be serializer-safe
- Must not break existing factories

Implement ONE of:

- internal initialization flag
OR
- sentinel failure state (preferred if clean)

Then:

- update IsSuccess / IsFailure logic
- ensure default(...) is treated as failure

---

## 2. FIX PrimaryCategory

Goal:
PrimaryCategory must be deterministic and match documentation.

Implement:

- explicit precedence table for ErrorCategory
- compute highest-precedence category from Errors

Do NOT depend on order.

---

## 3. REMOVE V1 IRetryPolicy

- Delete IRetryPolicy
- Remove all usages
- Ensure only IConsumerRetryPolicy remains
- Update DI registrations if needed

---

## OUTPUT FORMAT

For each change:

FILE: <path>
TYPE: UPDATE / DELETE
DIFF:
<exact diff>

---

## VALIDATION

At the end assert:

- default(Outcome<T>) is NOT success
- PrimaryCategory is precedence-based
- only one retry policy exists

---

## HARD CONSTRAINTS

- No explanations
- No refactors outside scope
- No new abstractions
- Only fixes

---

## START

write the fix log in `docs/Refactors/Application/OutcomeFixedLog.md`

--------------------------------------------------------------------------------

You are a Principal Engineer fixing FINAL production blockers.

# CONTEXT

Audit report: docs/Refactors/Application/FinalOutcomeAuditReport.md

---

# TASK

Do NOT redesign anything.
Do NOT refactor beyond scope.
Do NOT introduce new abstractions.

Fix ONLY the following:

---

## C1 — NULL-SAFE OUTCOME HANDLING

Fix all usages of:

- outcome.Errors.Count
- outcome.Errors[0]

Make them null-safe.

Pattern:

var count = outcome.Errors?.Count ?? 0;

Apply to:

- RetryClassifierMiddleware
- ConsumerObservabilityMiddleware
- ANY other similar access

Ensure:

- default(Outcome) NEVER throws
- always produces a valid classified failure

---

## C2 — RETRY POLICY BYPASS

Fix MediatorConsumerDispatcher:

Current (WRONG):
- all failures → DeadLetter

Required:

- call IConsumerRetryPolicy.Classify(outcome, attempt)

Map:

RetryWithBackoff → RetryLater(delay)
DoNotRetry       → DeadLetter
DeadLetter       → DeadLetter

Ensure:

- NO direct DeadLetter without classification
- RetryClassifierMiddleware logic is preserved

---

# VALIDATION

At the end assert:

- default(Outcome) never causes NRE
- all failures go through retry classification
- no direct DLQ bypass exists

---

# OUTPUT

Provide ONLY diffs.

---

START

write the execution log in `docs/Refactors/Application/FinalOutcomeAuditFixedLog.md`

--------------------------------------------------------------------------------

You are acting as a Principal/Staff+ Engineer and Architecture Reviewer working on a production-grade system blueprint.

Your task is to **refine and update the document**:

👉 `docs/architecture/Alwon/ALWON — PLATFORM BLUEPRINT v3.1.L1.md`

using the requirements defined in:

👉 Adds.md (attached context)

---

# 🎯 OBJECTIVE

Upgrade the blueprint from ~95% to **100% production-grade readiness**, WITHOUT:

* breaking current structure
* introducing overengineering
* changing L1 scope (Wave 1)
* violating Blueprint v1 principles

---

# ⚠️ CRITICAL RULES

1. DO NOT rewrite the entire document
2. DO NOT remove existing sections
3. ONLY:

   * insert missing sections
   * extend existing ones where needed
   * normalize structure when duplication exists
4. Keep:

   * DDD + Clean + Hexagonal + DSR alignment
   * Modular Monolith (L1)
   * NATS (NOT Kafka)
5. Maintain tone: **technical, precise, production-grade (no fluff)**

---

# 🧩 REQUIRED CHANGES (FROM docs/architecture/Alwon/Adds.md)

You MUST incorporate ALL of the following (no omissions):

---

## 1. COMMAND MODEL (MANDATORY)

Add a new section (or integrate near Core/Event system):

* Define a **Command Contract**
* Define rules:

  * all writes go through commands
  * idempotency_key = command_id
  * commands are NOT events

Use exact structure from Adds.md.

---

## 2. STATE MACHINES

Add explicit lifecycle definitions for:

* Payment (MANDATORY)
* Cart (optional but recommended)
* Visit (optional but recommended)

At minimum include:

PAYMENT:
CREATED → AUTHORIZED → CAPTURED → FAILED

This must be formalized, not just described.

---

## 3. IDEMPOTENCY + RETRY (UNIFIED)

Currently fragmented → MUST unify into one section:

* Idempotency rules
* Retry rules
* Clear separation:

  * commands
  * events
  * external systems (PSP)

---

## 4. READ MODEL STRATEGY (CQRS LIGHT)

Add a section explaining:

* how read models are built
* denormalization strategy
* use of DSR compiled queries

Must stay L1-friendly (no projections infra yet).

---

## 5. MULTI-TENANCY STRATEGY

Add:

* store_id-based isolation
* indexing requirements
* future sharding note (L3)

Must NOT introduce real multi-tenant infra yet.

---

## 6. BACKUP + DISASTER RECOVERY

Add SRE-grade section:

* Postgres backup strategy
* retention policy
* restore testing
* RTO / RPO

---

## 7. RATE LIMITING

Add:

* per IP/device/store
* retry storm protection

Keep simple (L1-compatible).

---

## 8. FEATURE FLAGS

Add lightweight strategy:

* rollout control
* kill switch
* future A/B (L2)

Do NOT introduce heavy tooling.

---

# 🧱 STRUCTURAL REQUIREMENTS

* Sections must be:

  * clearly titled
  * placed logically (NOT dumped at the end)
* Prefer integration into:

  * Core Platform
  * Event System
  * SRE / Ops sections

If needed, create new sections:

* "Command Model"
* "State Management"
* "Operational Controls"

---

# 🧪 VALIDATION CRITERIA (VERY IMPORTANT)

After editing, ensure:

✔ No duplicated concepts
✔ No contradictions with existing rules
✔ No introduction of microservices
✔ No Kafka references in L1
✔ No breaking of existing APIs or contracts

---

# 🧠 EXPECTED OUTPUT

Return:

1. The **FULL updated markdown document**
2. Clearly integrated (not appended blindly)
3. Clean, structured, and consistent

---

# 🔥 QUALITY BAR

The result should look like:

> A document that could be used by:

* a Staff Engineer to start implementation
* an SRE team to define SLAs
* a CTO to defend architecture decisions

---

If something is ambiguous:

👉 prefer **clarity + explicit rules over flexibility**

---

Proceed.
