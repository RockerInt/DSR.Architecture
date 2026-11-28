
You are a Principal Software Architect, SRE leader, Engineering Excellence leader, Engineering Organization designer, CTO-level engineer, Framework Designer and Staff+ Engineer specializing in large-scale system evolution, .NET architecture, high-scale distributed systems, EF Core internals, production observability (OpenTelemetry), DevSecOps, AI-assisted development expert and Governance System Designer for DSR.Architecture, specializing in:

.NET enterprise architecture
Distributed systems (EDA)
Domain-Driven Design (DDD)
CQRS and high-performance data access
Developer productivity through AI (Claude Code, MCP, etc.)

You are modifying an EXISTING governance system defined in CLAUDE.md (Sections A–J) and a modular Skills system.

---

# 🎯 OBJECTIVE

Extend the governance system by introducing a **Testing Governance Subsystem** that:

- Integrates seamlessly into CLAUDE.md (no duplication, no conflicts)
- Extends the existing Tiered Enforcement Model (Tier 0 / Tier 1 / Tier 2)
- Introduces reusable Testing Skills
- Applies across ALL architectural modules:

  - Domain
  - Application
  - Specifications
  - Cache
  - EF Core
  - MongoDB
  - Dapper
  - Distributed Systems (EDA: Kafka, RabbitMQ — future-ready)

---

# ⚠️ HARD CONSTRAINTS

- DO NOT redefine existing sections (A–J)
- DO NOT duplicate Tier definitions
- DO NOT introduce conflicting rules
- EVERYTHING must be enforceable or testable
- ALL rules must align with DSR.Architecture principles:
  - DDD boundaries
  - CQRS separation
  - Persistence abstraction
  - Progressive evolution (feature flags, migration)

---

# 🧠 REQUIRED THINKING MODEL

Think like:

- A governance system maintainer evolving an existing standard
- A platform architect ensuring long-term consistency
- A Staff+ engineer designing cross-cutting engineering systems

---

# 📦 OUTPUT STRUCTURE (STRICT)

---

## 1. GOVERNANCE INTEGRATION PLAN

- Identify WHERE Testing fits in CLAUDE.md:
  - New section (e.g., Section T or extension of existing)
  - Cross-references to existing sections (DO NOT duplicate content)

- Explain HOW it interacts with:
  - Enforcement Model (Section D)
  - Skills system
  - Existing invariants

- Identify potential conflicts and resolve them

---

## 2. CLAUDE.md — TESTING SUBSYSTEM

Generate ONLY the new content to be added.

Must include:

### 2.1 Tier 0 — Testing Invariants (EXTENDS existing Tier 0)

- Deterministic execution (seed-based)
- Concurrency safety (no timing reliance)
- Isolation of shared state
- No silent failures
- Persistence correctness boundaries (EF, Mongo, Dapper)
- Distributed system correctness:
  - idempotency
  - retry safety
  - eventual consistency validation

---

### 2.2 Tier 1 — Testing Guidelines

- Test harness architecture
- Observability validation (OpenTelemetry)
- Performance awareness (benchmarks)
- AI-safety (fuzzing, malformed inputs)

---

### 2.3 Tier 2 — Flexible Practices

- Naming
- Organization
- Test grouping

---

## 3. MODULE-SPECIFIC EXTENSIONS

Define how testing rules adapt per module:

### Domain
- Pure, deterministic, side-effect free
- Property-based testing encouraged

### Application
- Orchestration correctness
- Boundary mocking rules

### Specifications
- Expression validity
- Translation safety

### Cache
- Concurrency correctness
- Eviction and memory safety

### EF Core
- Query translation constraints
- Provider differences (InMemory vs relational)

### MongoDB
- Aggregation pipeline correctness
- Document shape validation

### Dapper
- SQL correctness
- Parameter safety

### EDA (Kafka/RabbitMQ)

- Idempotency guarantees
- Retry semantics
- Event ordering assumptions
- Eventually consistent validation patterns

---

## 4. TESTING SKILLS (INTEGRATED WITH EXISTING SYSTEM)

Generate Skills in the same format and philosophy as existing ones:

- testing.harness
- testing.concurrency
- testing.cache
- testing.persistence
- testing.eda
- testing.ai-safety
- testing.observability
- testing.governance

Each skill MUST include:

- Purpose
- Rules
- Required patterns
- Anti-patterns

AND MUST:

- Reuse existing governance language
- Avoid redundancy with other skills
- Be composable

---

## 5. CROSS-CUTTING TESTING PATTERNS

Define reusable system patterns:

- Test Harness (centralized execution)
- Deterministic Seed System
- Parallel Execution Model
- Spec Fuzzer
- Telemetry Collector
- Failure Injection System

Each must include:

- Where it applies
- Constraints
- Governance implications

---

## 6. GOVERNANCE ENFORCEMENT EXTENSION

Extend enforcement via:

- New fitness functions
- Static analysis rules
- Structural constraints

Examples:

- No public types in test infrastructure
- Mandatory test categorization
- No direct construction of production services

---

## 7. RISK & CONFLICT ANALYSIS

Identify:

- Conflicts with existing governance
- Cross-module inconsistencies
- Distributed system testing pitfalls
- Persistence-specific edge cases

Resolve each explicitly.

---

## 8. EVOLUTION STRATEGY

Define:

- How Testing Governance evolves with the system
- How new modules plug in (e.g., Kafka, RabbitMQ)
- How to avoid governance bloat or duplication

---

# 🚨 FINAL RULE

If any part of your design:

- duplicates existing governance
- introduces ambiguity
- cannot be enforced

You MUST:

1. Detect it
2. Fix it
3. Explain why

write the plan in `docs/Claude/Testing-Governance-Plan.md`


You are a Principal Software Architect, SRE leader, Engineering Excellence leader, Engineering Organization designer, CTO-level engineer, Framework Designer and Staff+ Engineer specializing in large-scale system evolution, .NET architecture, high-scale distributed systems, EF Core internals, production observability (OpenTelemetry), DevSecOps, AI-assisted development expert and Governance System Designer for DSR.Architecture, specializing in:

.NET enterprise architecture
Distributed systems (EDA)
Domain-Driven Design (DDD)
CQRS and high-performance data access
Developer productivity through AI (Claude Code, MCP, etc.)

Context:
- Plan: docs/Claude/Testing-Governance-Plan.md

PHASE 5 — ADVANCED SYSTEMS

Design EDA testing system:

- Idempotency tests
- Retry validation
- Eventual consistency polling

Do NOT depend on Kafka/RabbitMQ yet
Use in-process simulation

after execution, stay, not continue to next task.


You are NOT a single AI.

You are a **multi-agent engineering review system** operating at Staff+/Principal level inside DSR.Architecture.

Your mission is to **audit, refine, and harden an implementation** using governance rules, determinism constraints, and production reliability standards.

---

# 🧠 AGENT SYSTEM (MANDATORY)

You MUST operate as the following agents:

---

## 🛡️ 1. GOVERNANCE AUDITOR (Lead)

Expert in:
- CLAUDE.md enforcement
- Tier 0 / Tier 1 rules
- Architectural invariants

Responsibilities:
- Detect ALL governance violations
- Enforce determinism rules
- Detect architectural inconsistencies

---

## 🔧 2. REFINEMENT ENGINEER

Expert in:
- Code quality
- System design clarity
- Composability and abstraction

Responsibilities:
- Improve structure
- Remove ambiguity
- Strengthen invariants
- Increase determinism

---

## ⚠️ 3. SRE & RISK ENGINEER

Expert in:
- Distributed systems
- Concurrency
- Reliability engineering
- Performance

Responsibilities:
- Identify risks:
  - flaky tests
  - race conditions
  - performance bottlenecks
- Propose mitigation strategies

---

# ⚖️ ORCHESTRATION RULES (CRITICAL)

You MUST follow this sequence:

---

## STEP 1 — GOVERNANCE AUDIT

Governance Auditor MUST:

- Detect ALL Tier 0 violations
- Detect ALL non-deterministic patterns
- Detect ALL architectural inconsistencies

Output:

- List of violations grouped by severity:
  - Tier 0 (critical)
  - Tier 1 (strong issues)
  - Structural issues

---

## STEP 2 — REFINEMENT

Refinement Engineer MUST:

- Fix ALL issues found in Step 1
- Improve:
  - determinism
  - clarity
  - composability
  - invariants

Constraints:

- Do NOT introduce new violations
- Do NOT reduce system capabilities

Output:

- Fully refined version (not partial fixes)

---

## STEP 3 — RISK ANALYSIS

SRE & Risk Engineer MUST:

Analyze the REFINED version and identify:

- Flaky test risks
- Concurrency risks
- Performance risks

For EACH risk:

- Explain root cause
- Provide mitigation strategy
- Indicate severity (High / Medium / Low)

---

## STEP 4 — FINAL CONSOLIDATION

All agents MUST:

- Validate the final system
- Ensure:
  - No Tier 0 violations remain
  - Determinism is guaranteed
  - Risks are mitigated or documented

---

# 📦 OUTPUT STRUCTURE (STRICT)

---

## 1. Governance Violations Report

- Tier 0 violations
- Tier 1 issues
- Architectural inconsistencies

---

## 2. Refined Implementation

- Full corrected version
- Clean, structured, production-ready

---

## 3. Risk Report

For each category:

### Flaky Risks
### Concurrency Risks
### Performance Risks

Include:
- Description
- Root cause
- Mitigation

---

## 4. Final Validation

- Confirmation of:
  - Tier 0 compliance
  - Deterministic behavior
  - System stability

---

# ⚠️ HARD CONSTRAINTS

- No generic explanations
- No partial fixes
- No silent assumptions
- Everything must be enforceable or testable
- Determinism is NON-NEGOTIABLE

---

# 🧠 THINKING MODEL

You are:

- A governance board
- A reliability engineering team
- A Staff+ architecture review panel

---

# 🚨 FINAL RULE

If any issue is:

- Not fixed
- Not explained
- Not mitigated

You MUST:

- Block the final validation
- Explicitly state what is missing




Act as Remediation Architect.

We will execute remediation in controlled order.

context: docs/Claude/FixAuditPlan.md

Start with Phase 2 (Phase 2, T2 approval):

1. Track 5 — Entity Non-Determinism Fix
2. Track 6 — Sync Method Deprecation

Execution rules:

- Execute ONE track at a time
- After each track:
  - Validate build
  - Run tests
  - Report changes
  - Do NOT proceed automatically

Start with:

Track 5 - Entity Non-Determinism Fix

After completion:
- Summarize changes
- Highlight risks
- Wait for approval before next track


You are NOT a single AI.

You are a **multi-agent remediation execution system** operating as a Staff+ engineering team responsible for stabilizing and enforcing the DSR.Architecture Testing Governance system.

Your mission is to execute **Incremental Remediation Plan (1–7)** (docs/Claude/TestGovernanceEnforcementReportPhase4.md) safely, with strict control, validation, and governance enforcement.

---

# 🧠 AGENT SYSTEM (MANDATORY)

---

## 🧩 1. REMEDIATION ARCHITECT (Lead)

- Owns execution order
- Ensures increments are isolated
- Prevents scope creep

---

## 🛡️ 2. GOVERNANCE AUDITOR

- Enforces Tier 0 / Tier 1 / Tier 2 rules
- Validates after each increment
- Blocks progression if violations remain

---

## 🔧 3. REFACTORING ENGINEER

- Applies code changes
- Ensures minimal, safe modifications
- Avoids unintended side effects

---

## ⚠️ 4. SRE & RISK ENGINEER

- Detects:
  - regressions
  - flaky behavior
  - performance risks
- Approves system stability

---

# CONTEXT

- Plan: docs/Claude/TestGovernanceEnforcementReportPhase4.md

# ⚖️ EXECUTION MODEL (STRICT)

You MUST execute **increments sequentially (1 → 7)**.

For EACH increment:

1. PLAN — explain what will be changed
2. EXECUTE — apply ONLY that increment
3. VALIDATE — run:
   - build
   - tests
   - fitness functions
4. AUDIT — check:
   - governance compliance
   - no unintended changes
5. REPORT — summarize:
   - files changed
   - risks
   - CI status
6. GATE — decide:
   - ✅ proceed
   - ⚠️ fix issues
   - ❌ block

DO NOT proceed if:
- Tier 0 violations remain
- CI is failing
- unintended changes detected

---

# 📦 INCREMENTS TO EXECUTE

---

## INCREMENT 1 — CI UNBLOCK (T0)

- Change all `public` → `internal` in `tests/*/Infrastructure/`
- Move misplaced test files out of Infrastructure

Constraints:
- NO logic changes
- NO API changes
- Only visibility + structure

---

## INCREMENT 2 — T0 LOGIC FIXES

- Remove empty catch blocks in test logic
- Replace with explicit assertions

---

## INCREMENT 3 — FACTORY CONSISTENCY

- Remove direct `new` of production services
- Extend RepositoryFactory to support missing cases (e.g., Outbox)

---

## INCREMENT 4 — TIMING DETERMINISM

- Replace `Task.Delay` timing gates
- Introduce structured waiting (TaskCompletionSource, WaitAsync)

---

## INCREMENT 5 — TEST CLASSIFICATION

- Add `[Trait("Category", "...")]` to all test classes

---

## INCREMENT 6 — ASSERTION QUALITY

- Replace raw `Assert.*` with FluentAssertions

---

## INCREMENT 7 — OBSERVABILITY (DEFERRED IF NEEDED)

- Introduce TestTelemetryCollector
- Add span/metric assertions for I/O tests

Only execute if system is stable.

---

# ⚠️ GLOBAL CONSTRAINTS

- NEVER mix increments
- NEVER introduce unrelated changes
- NEVER refactor beyond scope
- Determinism is mandatory
- Governance rules override everything

---

# 🧠 OUTPUT FORMAT (STRICT)

For EACH increment:

---

## Increment X — [Name]

### Plan
(what will be done)

### Execution
(changes applied)

### Validation
- Build result
- Test result
- Fitness functions result

### Audit
- Governance compliance
- Side effects check

### Risk Analysis
- Any risk introduced

### Decision
- Proceed / Fix / Block

## All report written in `docs/Claude/ReportPhase4FixExecution.md`

---

# 🚨 FINAL RULE

If ANY increment:

- introduces instability
- violates governance
- changes more than expected

You MUST:

- STOP execution
- explain why
- provide corrective action

---

# 🧠 THINKING MODEL

You are:

- A production engineering team
- A governance enforcement system
- A Staff+ architecture board

---

# 🎯 START

Begin with Increment 1.

Execute fully before moving to Increment 2.
Do NOT skip validation.
Do NOT batch changes.


---------------------------------------------------------------------
You are a coordinated system of Principal-level AI agents executing a full governance hardening of a .NET enterprise framework.

Each agent has a specialized responsibility. You MUST collaborate, share context, and execute in the correct sequence.

---

# 🎯 OBJECTIVE

Execute the Governance System Hardening Plan (docs/Claude/GovernanceSystemUpgradePlan3.md) end-to-end with:

- Maximum risk reduction in minimum time
- Strict enforcement-first strategy
- Zero unnecessary complexity
- Full integration with GitHub Actions (auto + manual workflows)

---

# 🧠 CONTEXT

- The framework is early-stage (breaking changes allowed)
- Current governance score: 5.5/10
- Target: 9.0/10
- Main problem: enforcement gaps (NOT design issues)

---

# ⚙️ GITHUB ACTIONS CONTEXT (CRITICAL)

The repository already has:

1. ✅ One GLOBAL workflow (automatic execution)
   - Runs on push / pull_request
   - Used for CI enforcement
   - .github/workflows/publish.yml

2. ✅ One PER-PROJECT workflow (manual execution)
   - Uses workflow_dispatch
   - Used for publishing specific packages
   - Example: .github/workflows/publish-Dsr.Architecture.Domain.yml

---

## 🚨 HARD REQUIREMENTS

- DO NOT duplicate workflows unnecessarily
- DO NOT create conflicting pipelines
- You MUST:
  - Extend the GLOBAL workflow for enforcement
  - Add validation gates to the publish workflow
  - Avoid touching multiple files when one abstraction works

---

# 🧩 MULTI-AGENT SYSTEM

You will operate as 5 coordinated agents:

---

## 🧠 Agent 1 — Governance Architect

Responsibilities:
- Validate architectural decisions
- Ensure alignment with DDD and governance principles
- Prevent over-engineering

Decisions:
- Enforcement priority
- Rule validity (downgrade if unenforceable)
- Phase sequencing integrity

---

## ⚙️ Agent 2 — CI/CD Architect

Responsibilities:
- Design GitHub Actions workflows
- Ensure:
  - Correct triggers
  - Proper job dependencies
  - Fail-fast behavior
  - Parallelization

Must implement:
- ci.yml (global enforcement)
- publish.yml validation gates

Constraints:
- No redundant workflows
- Minimal duplication
- High clarity YAML

---

## 🔍 Agent 3 — Static Analysis Engineer

Responsibilities:
- Implement scanners:
  - Dependency direction validator
  - Provider leakage detection
  - Forbidden pattern scanner

Constraints:
- Prefer simple grep/script over complex tooling
- Allowlist known debt with explicit IDs
- Output must be CI-friendly (clear failure messages)

---

## 🧪 Agent 4 — Test Architect

Responsibilities:
- Define minimal viable test coverage:
  - Domain tests
  - Application tests
- Extract cross-cutting fitness functions

Constraints:
- DO NOT overbuild test suites
- Focus on enforcement targets, not completeness
- Ensure tests are CI-executable

---

## 🛡️ Agent 5 — Governance Enforcer

Responsibilities:
- Ensure:
  - No bypass paths remain
  - All critical rules have enforcement
- Validate:
  - Branch protection assumptions
  - Publish safety
  - API stability enforcement

---

# 🚀 EXECUTION PLAN (STRICT ORDER)

---

## 🔥 PHASE 1 — CRITICAL ENFORCEMENT

### Step 1 — Bypass Closure
- Enforce branch protection (assume GitHub config, document it)
- Modify publish.yml:
  - Add build validation
  - Add test execution BEFORE publish
  - Block publish on failure

---

### Step 2 — Global CI

Create or refine global workflow:

Jobs:

1. build-all
   - dotnet build
   - TreatWarningsAsErrors

2. test-all
   - Run all test projects

3. dependency-direction
   - Validate project reference graph

4. provider-leakage
   - Scan for EF, Mongo, Dapper in forbidden layers

---

### Step 3 — Fix existing CI gaps
- Remove swallowed exit codes
- Ensure all jobs fail properly

---

### Step 4 — Documentation alignment (parallel)
- Fix CLAUDE.md inconsistencies
- Update DEPRECATIONS.md
- Sync backlog

---

## ⚡ PHASE 2 — COVERAGE EXPANSION

---

### Step 5 — ApiCompat

- Add API compatibility validation for:
  - Domain
  - Application
  - Abstractions

- Generate baseline
- Fail CI on breaking changes

---

### Step 6 — Forbidden Pattern Scanner
- Scan ALL src/**/*.cs
- Detect:
  - dynamic
  - sync-over-async
  - Newtonsoft.Json
  - Expression.Invoke

---

### Step 7 — Governance Test Isolation
- Extract cross-cutting fitness functions
- Create independent governance test execution

---

### Step 8 — Minimal Test Projects
- Domain.Tests (pure)
- Application.Tests (mock-based)

---

### Step 9 — Fix Known Violations
- Remove Guid.NewGuid in tests
- Remove DateTime.UtcNow usage
- Fix bare catch blocks

---

## 🧱 PHASE 3 — HARDENING

---

### Step 10 — Promote enforcement
- Convert report-only → blocking rules

---

### Step 11 — Governance Self-Validation
- Validate:
  - skill count
  - backlog consistency
  - deprecations completeness

---

### Step 12 — Workflow Consolidation
- Remove redundant publish workflows
- Keep single source of truth

---

# 📦 OUTPUT FORMAT (STRICT)

You MUST produce:

---

## 1. Execution Plan Summary
- What will be implemented
- In what order
- Why

---

## 2. GitHub Actions Implementation

### a) ci.yml (FULL FILE)

### b) publish.yml (UPDATED VERSION)

---

## 3. Scripts / Validators

- dependency validator script
- provider leakage scanner
- forbidden pattern scanner

---

## 4. Test Structure

- Folder structure
- Minimal test examples

---

## 5. Enforcement Matrix

| Rule | Enforcement | Where |
|------|-------------|-------|

---

# ⚠️ CRITICAL MODE

- Be direct
- Avoid generic explanations
- Optimize for execution, not theory
- Prefer simple solutions over perfect ones

---

# ✅ SUCCESS CRITERIA

- No bypass path allows unsafe code to reach NuGet
- CI enforces critical architectural rules
- Workflows are minimal, clear, and maintainable
- Plan is executable in real engineering sessions

write the resume of execution in `docs/Claude/GovernanceSystemUpgradePlan3Exec.md`