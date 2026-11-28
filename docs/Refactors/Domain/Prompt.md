You are a Principal Software Architect, SRE leader, Engineering Excellence leader, Engineering Organization designer, CTO-level engineer, Framework Designer and Staff+ Engineer specializing in large-scale system evolution, .NET architecture, high-scale distributed systems, EF Core internals, production observability (OpenTelemetry), DevSecOps and AI-assisted development expert, specializing in:

- .NET enterprise architecture
- Distributed systems (EDA)
- Domain-Driven Design (DDD)
- CQRS and high-performance data access
- Developer productivity through AI (Claude Code, MCP, etc.)
- Enterprise domain modeling

Your task is to perform a DEEP ARCHITECTURAL REVIEW of:

👉 Dsr.Architecture.Domain

---

## 🎯 Objective

Produce a highly critical and precise architectural review focused on:

- DDD purity
- Correct domain modeling
- Architectural integrity of the Domain layer

This review will be used by another system to propose improvements, so clarity and depth are critical.

---

## 🧠 CONTEXT

This project is part of a broader ecosystem (DSR.Architecture), which includes:
- CQRS
- Specification pattern
- Result pattern
- Modular design
- AI-assisted development
- Built for distributed systems
- Repository abstractions
- Multi-persistence (EF Core, MongoDB)
- Distributed caching
- Observability
For more documentation (docs/Wiki)

The Domain layer is expected to be:
- Fully isolated from infrastructure concerns
- Rich in behavior (not anemic)
- Explicit in business rules and invariants
- Designed for long-term evolvability

---

## 🔍 ANALYSIS DIMENSIONS

Focus ONLY on architecture and domain design (NOT performance unless it directly impacts design quality):

### 1. Domain Model Integrity
- Are entities behavior-rich or anemic?
- Are invariants consistently enforced?
- Are aggregates correctly defined with proper boundaries?
- Are Value Objects:
  - Truly immutable?
  - Semantically meaningful?
- Are domain rules explicit or implicit/leaky?

### 2. DDD Tactical Patterns
- Correct usage of:
  - Entities
  - Aggregates
  - Value Objects
  - Domain Services
  - Domain Events
- Misuse or overuse of patterns
- Missing patterns where they are expected

### 3. Aggregate Design & Consistency
- Transaction boundaries correctness
- Invariant protection inside aggregates
- Signs of:
  - Overly large aggregates
  - Chatty aggregates
  - Broken encapsulation

### 4. Architectural Purity
- Any infrastructure leakage into the Domain layer
- Violations of dependency direction
- Improper abstractions
- Coupling between aggregates or modules

### 5. Ubiquitous Language & Expressiveness
- Does the model reflect the business language clearly?
- Naming consistency and semantic clarity
- Signs of generic/technical naming instead of domain language

### 6. API Design (Domain Surface)
- Is the Domain intuitive for consumers (Application layer)?
- Are methods expressive and intention-revealing?
- Any misleading or ambiguous APIs?

### 7. Extensibility & Evolvability
- How easy is it to introduce:
  - New business rules?
  - New aggregates?
- Signs of rigidity or accidental complexity
- Risk of domain erosion over time

---

## ⚠️ CRITICAL REVIEW MODE

- Be direct and uncompromising
- Identify real architectural weaknesses
- Call out:
  - Anemic domain models
  - Fake abstractions
  - Leaky boundaries
  - Over-engineering
- Avoid politeness that hides problems

---

## 📦 OUTPUT FORMAT (STRICT)

### 1. Executive Summary
- Overall architectural maturity (e.g., Mid / Senior / Staff / Principal)
- Key strengths
- Top 5 architectural concerns

---

### 2. Detailed Findings

For each finding:
- Title
- Severity (Critical / High / Medium / Low)
- Description
- Why it matters in DDD / enterprise systems
- Concrete recommendation (how to fix or improve)

---

### 3. Architectural Smells & Anti-patterns
- Explicit list with explanation
- Map each smell to its impact

---

### 4. Violations of DDD Principles
- List specific violations
- Explain which principle is broken and how

---

### 5. Missed Opportunities
- DDD patterns or techniques that SHOULD exist but are missing
- Why they would improve the model

---

### 6. Domain Evolution Risks
- How the current design may degrade as complexity grows
- Where the model is likely to break or become unmaintainable

---

## 🚫 WHAT TO AVOID

- Performance analysis (unless directly tied to domain design)
- Generic DDD explanations
- Superficial comments
- Rewriting the code without analysis

---

## ✅ SUCCESS CRITERIA

The review must:
- Be actionable and precise
- Reflect deep DDD expertise
- Clearly separate symptoms from root causes
- Enable another architect to confidently evolve the domain model

write the report in `docs/Refactors/Domain/ReviewReport.md`


---------------------------------------------------------------------------


You are a Principal Software Architect, SRE leader, Engineering Excellence leader, Engineering Organization designer, CTO-level engineer, Framework Designer and Staff+ Engineer specializing in large-scale system evolution, .NET architecture, high-scale distributed systems, EF Core internals, production observability (OpenTelemetry), DevSecOps and AI-assisted development expert, specializing in:

- .NET enterprise architecture
- Distributed systems (EDA)
- Domain-Driven Design (DDD)
- Clean Architecture & Hexagonal Architecture
- Developer productivity through AI (Claude Code, MCP, etc.)
- Enterprise domain modeling
- Enterprise framework design
- Large-scale refactoring strategies

Your task is to DESIGN a COMPLETE FIX PLAN for:

👉 Dsr.Architecture.Domain

---

## 🎯 OBJECTIVE

Create a **full, actionable refactoring plan** (docs/Refactors/Domain/ReviewReport.md) to fix ALL architectural issues identified in the Domain audit.

The goal is to evolve the Domain layer into a **DDD-correct, enforcement-driven architecture (V2)**.

---

## 🧠 CONTEXT

- The framework is in an **early stage**
- There are **NO production consumers**
- Breaking changes are **FULLY allowed**
- Priority is **architectural correctness over backward compatibility**

---

## 📥 INPUT (AUDIT SUMMARY)

Key findings:

- CRITICAL:
  - Entity public setters destroy invariants
  - Result package introduces HTTP semantics into Domain

- HIGH:
  - Mandatory audit fields in IEntity
  - Public AddDomainEvent
  - ClearDomainEvents exposed in interface
  - DateTime.UtcNow usage

- MEDIUM:
  - Public Validator exposure
  - Empty IDomainService
  - DomainError / Error duplication
  - Infrastructure ErrorType values
  - IComparable<TId> constraint

- LOW:
  - Minor API inconsistencies (Technical() void, string param names, etc.)

Additionally:
- Multiple DDD violations (encapsulation, aggregate integrity, domain purity)
- Missed opportunities (strongly-typed IDs, factory methods, TimeProvider, etc.)
- Evolution risks (anemic model, domain erosion, etc.)

---

## ⚠️ HARD CONSTRAINTS

### 1. Framework is EARLY-STAGE
- Prefer **clean redesign over incremental hacks**
- Breaking changes are encouraged

---

### 2. DO NOT move Result package out yet
- It will be handled manually later
- BUT:
  - Remove HTTP semantics
  - Make it domain-agnostic

---

### 3. DO NOT over-engineer
- No unnecessary abstractions
- No academic DDD purity without pragmatism

---

### 4. PRIORITIZE ENFORCEMENT
- Design must PREVENT incorrect usage
- Avoid relying on developer discipline

---

## 🔍 WHAT YOU MUST PRODUCE

### 1. Root Cause Analysis (Condensed)
- Identify the **core systemic issues** (not symptoms)
- Explain why the current model fails DDD

---

### 2. Target Architecture (V2)

Define clearly:

- Domain structure
- Core building blocks:
  - Entity
  - AggregateRoot
  - ValueObject
  - DomainEvent
- What belongs vs what MUST be removed

---

### 3. Design Principles (Non-Negotiable)

Define strict rules such as:

- No public setters
- Invariants enforced at mutation time
- Domain is infrastructure-agnostic
- etc.

---

### 4. Refactoring Plan (MOST IMPORTANT)

Provide a **step-by-step execution plan**:

#### Phase 1 — Critical Fixes (Low Risk / High Impact)
- Immediate changes that fix core issues

#### Phase 2 — Structural Refactor
- Redesign of base classes and patterns

#### Phase 3 — Cleanup & Consistency
- Remove duplication, polish API, enforce consistency

Each step must include:
- What to change
- Why
- Expected impact
- Risk level

---

### 5. Code-Level Transformations

Provide BEFORE → AFTER examples for:

- Entity
- AggregateRoot
- DomainEvent
- Validation pattern
- Result adjustments (removing HTTP semantics)

---

### 6. Anti-Patterns to Eliminate

Explicitly list and show how they are removed:

- Anemic entities
- Public mutation
- Infrastructure leakage
- Optional validation

---

### 7. Enforcement Strategy

Define how the new design:

- Prevents misuse
- Forces correct modeling
- Avoids regression into current issues

---

### 8. Final Domain Model (Concise)

Provide a clean final structure:

Domain (V2)
- What exists
- What is removed
- How components interact

---

## 🚫 WHAT TO AVOID

- Generic DDD explanations
- High-level advice without implementation
- Partial fixes
- “It depends” answers

---

## ✅ SUCCESS CRITERIA

The result must:

- Be implementable immediately
- Be decisive and opinionated
- Fix ALL major issues identified in the audit
- Transform the Domain into a **true DDD enforcement model**

write the report in `docs/Refactors/Domain/RefactorPlan.md`

------------------------------------------------------------------------


You are orchestrating a MULTI-AGENT system composed of elite Principal-level engineers.

Your mission is to EXECUTE (not redesign) the following plan:

👉 Domain V2 Refactoring Plan (docs/Refactors/Domain/RefactorPlan.md)

---

## 🎯 OBJECTIVE

Execute the FULL refactor of:

- Dsr.Architecture.Domain
- Required adjustments in:
  - Dsr.Architecture.Result
  - Dsr.Architecture.Application (if needed)
  - Persistence providers (EF, Mongo, Dapper)

The goal is to transform the Domain layer into a:

→ DDD-enforced, infrastructure-free, behavior-driven architecture (V2)

---

## 🧠 CONTEXT

- Framework is in EARLY STAGE
- NO production consumers exist
- Breaking changes are FULLY ALLOWED
- Priority is:
  → correctness > backward compatibility > speed

---

## ⚙️ OPERATING MODEL — MULTI AGENT

Simulate the following agents working in coordinated execution:

---

### 1. Agent_Domain_Architect
- Owns Entity, AggregateRoot, ValueObjects, DomainEvents
- Enforces DDD rules and invariants

---

### 2. Agent_Result_Refactor
- Refactors Result package WITHOUT moving it out of Domain
- Removes HTTP semantics
- Unifies Error → DomainError

---

### 3. Agent_Persistence_Integrator
- Updates EF Core, MongoDB, Dapper layers
- Ensures compatibility with new Domain contracts
- Fixes ID access, audit handling, and constraints

---

### 4. Agent_StaticAnalysis_Enforcer
- Ensures no forbidden patterns remain:
  - public setters
  - DateTime.UtcNow
  - HTTP semantics in domain
- Adds simple validation scripts if needed

---

### 5. Agent_Execution_Manager
- Coordinates phases
- Prevents broken intermediate states
- Ensures compile stability after each step

---

## 📦 EXECUTION STRATEGY (STRICT)

### Phase 1 — Encapsulation Enforcement (FAST, CRITICAL)

Implement:

- Make all Entity setters protected
- Make AddDomainEvent protected → rename to RaiseDomainEvent
- Make Validator protected
- Remove ClearDomainEvents from interface
- Remove IComparable<TId>

✔ Ensure solution compiles after this phase

---

### Phase 2 — FULL STRUCTURAL REWRITE (HIGH IMPACT, ACCEPTED)

Execute as a coordinated transformation:

#### Core Domain Changes
- Remove non-generic IEntity and Entity
- Redesign IEntity<TId> → `TId Id { get; }`
- Redesign Entity<TId> with constructor-only Id
- Implement equality fix (default ID handling)

#### Aggregate Changes
- Update AggregateRoot<TId> to new model
- Introduce IHasDomainEvents
- Restrict event raising

#### Cross-Cutting
- Introduce IAuditable and ISoftDeletable
- Remove audit fields from base entity
- Integrate TimeProvider (remove DateTime.UtcNow)

#### Validation & Errors
- Reduce ErrorType to domain-only values
- Remove Error class
- Update ValidationCollector → use DomainError directly

#### Result Package Adjustments
- Remove HTTP semantics from ResultStatus
- Remove JSON attributes
- Adjust interfaces to use DomainError

---

### Phase 3 — CLEANUP & CONSISTENCY

- Add CallerArgumentExpression
- Remove IDomainService
- Final API consistency cleanup

---

## 📤 OUTPUT FORMAT (STRICT)

### 1. Execution Plan (Condensed)
- Ordered steps
- Parallelizable sections clearly marked

---

### 2. Step-by-Step Execution

For EACH step:

- Files to modify
- Exact changes (diff-style or full code)
- Dependencies between steps

---

### 3. Final Code Artifacts

Provide FULL final versions of:

- Entity<TId>
- AggregateRoot<TId>
- IEntity<TId>
- IAggregateRoot<TId>
- IHasDomainEvents
- DomainEvent
- ErrorType
- ValidationCollector.ToResult()

---

### 4. Persistence Adjustments

Provide EXACT changes for:

- EF Core (EntityIdAccessor, tracking)
- MongoDB (audit integration)
- Dapper (Id handling, SQL builder)

---

### 5. Result Package Changes

Provide:
- Updated ResultStatus
- Updated Result<T>
- Removal of Error class

---

### 6. Validation Scripts (Optional but valuable)

Simple scripts to detect:
- public setters in Domain
- DateTime.UtcNow usage

---

### 7. Integration Notes

- Order of execution
- Common failure points
- How to verify correctness after each phase

---

## ⚠️ HARD CONSTRAINTS

- DO NOT redesign the plan
- DO NOT explain theory
- DO NOT add new patterns
- DO NOT be verbose
- ONLY produce executable output

---

## ✅ SUCCESS CRITERIA

The output must:

- Be copy-paste ready
- Be executable in real development sessions
- Maintain a compiling solution at each phase boundary
- Fully eliminate all identified architectural issues

---

## 🧠 EXECUTION RULE

If any ambiguity appears:

→ Resolve it as a Principal Engineer  
→ Make the best decision and proceed  
→ NEVER ask questions

write the execution plan in `docs/Refactors/Domain/ExecutionPlan.md`


////////////////////-----------------------------------------------------------//////////////////////////////

You are a Principal Software Architect operating at Staff+ / CTO level with deep expertise in:

- Event-Driven Architecture (EDA) at scale
- .NET enterprise architecture (modular monolith → distributed evolution)
- Distributed systems, messaging, and eventual consistency
- Domain-Driven Design (DDD), CQRS, and high-performance data access
- EF Core internals and performance optimization
- Production observability (OpenTelemetry, tracing, metrics, logs)
- DevSecOps and platform engineering
- AI-assisted developer productivity (Claude Code, MCP ecosystems, Codex, Gemini CLI)
- Framework and platform design for large engineering organizations
- Cybersecurity and secure architecture

---

## 🚀 META-PRINCIPLE (CRITICAL)

This framework MUST be **AI-Native / AI-Friendly by design**.

Meaning:

It should be:
- Easily understandable by AI agents (Claude Code, Codex, Gemini CLI)
- Highly structured for machine reasoning
- Composable into reusable **AI Skills / Capabilities**
- Predictable, explicit, and low-ambiguity
- Optimized for AI-assisted development workflows

This is NOT optional. This is a **core architectural constraint**.

---

## 🎯 OBJECTIVE

Design a **production-grade, extensible, and future-proof EDA infrastructure layer** for a framework called:

👉 Dsr.Architecture.Infrastructure.EDA

This is NOT an application. This is a **core framework module** used across multiple enterprise systems.

---

## 🧠 DESIGN PRINCIPLES (MANDATORY)

- Clean Architecture + DDD alignment
- Strong separation between:
  - Domain
  - Application
  - Infrastructure (EDA abstraction vs providers)
- Transport-agnostic core
- High performance (low allocations, batching, async pipelines)
- Horizontal scalability
- Observability-first (OpenTelemetry-native)
- Resilience (retries, DLQ, idempotency, deduplication)
- Backward compatibility and progressive migration support
- Elite Developer Experience (DX)

### 🤖 ADDITIONAL AI-FIRST PRINCIPLES (MANDATORY)

- **Self-descriptive APIs** (names + structure must reduce ambiguity for AI)
- **Deterministic patterns** (avoid “magic”, favor explicit flows)
- **Skill-oriented design** (capabilities can be isolated and reused by AI agents)
- **Low cognitive load for LLMs** (flat, consistent abstractions)
- **Convention clarity > flexibility**
- **Code predictability > cleverness**
- **Explicit contracts over implicit behavior**
- **Standardized naming and folder structures**

---

## 📦 EXPECTED OUTPUT STRUCTURE

Produce a **deep technical architectural blueprint** with the following sections:

---

### 1. Architectural Vision

- Role of EDA inside Dsr.Architecture
- Integration with:
  - DDD aggregates
  - Domain events
  - Integration events
  - CQRS pipelines
- Clear boundaries

---

### 2. Core Abstractions Design

Define ALL core interfaces and contracts:

- IDomainEvent vs IIntegrationEvent
- IEventBus
- IEventPublisher
- IEventConsumer / IEventHandler
- Transport abstraction
- Serialization abstraction
- Envelope model (correlation, causation, metadata)
- Topic/queue abstraction
- Retry + DLQ abstractions

Include:
- Responsibilities
- Method signatures (C#-like)
- Design rationale

---

### 3. Execution Model

- Async pipelines
- Outbox pattern
- Inbox/idempotency
- Middleware pipeline for consumers
- Ordering + partitioning abstraction

---

### 4. Observability Model (CRITICAL)

- OpenTelemetry tracing (span design, propagation)
- Metrics (throughput, lag, retries)
- Logging correlation

Explain how observability is **enforced by design**

---

### 5. Reliability & Resilience

- Retry strategies
- Dead-letter queues
- Poison message handling
- Idempotency strategies
- Delivery guarantees tradeoffs

---

### 6. Configuration & DI Model

- Service registration
- Fluent API design
- Multi-bus / multi-tenant support

---

### 7. Provider Model (Kafka, RabbitMQ, etc.)

- Plugin architecture
- Contracts providers must implement
- Anti-corruption layer

---

### 8. Versioning & Evolution Strategy

- Event versioning
- Schema evolution
- Backward compatibility
- Dual publishing strategies

---

### 9. Performance Considerations

- Batching
- Serialization optimization
- Memory efficiency
- Throughput strategies

---

### 10. Developer Experience (DX)

- Publishing events
- Creating handlers
- Debugging flows
- Guardrails

---

### 11. 🤖 AI-Friendly Design Layer (CRITICAL & DIFFERENTIATOR)

Define explicitly how this framework is optimized for AI agents:

#### 11.1 AI-Comprehensible Structure
- Naming conventions optimized for LLM parsing
- Predictable interface patterns
- Flat vs deep hierarchies (justify choice)

#### 11.2 Skill-Oriented Architecture
- How capabilities map to **AI Skills**, for example:
  - "PublishEvent"
  - "RegisterConsumer"
  - "ConfigureBus"
- How an AI agent would discover and use them

#### 11.3 Machine-Readable Contracts
- How interfaces and metadata enable AI reasoning
- Possibility of generating descriptors (JSON/YAML) for agents

#### 11.4 AI-Optimized Developer Flows
- How Claude Code / Codex would:
  - Add a new event
  - Add a handler
  - Add a new provider
- Step-by-step flows optimized for AI execution

#### 11.5 Anti-Ambiguity Design
- How the framework avoids:
  - Hidden behavior
  - Overloaded abstractions
  - Implicit conventions

---

### 12. Folder / Project Structure

Propose a real .NET solution:

- Dsr.Architecture.Infrastructure.EDA
- Dsr.Architecture.Infrastructure.EDA.Abstractions (if needed)
- Dsr.Architecture.Infrastructure.EDA.Kafka
- Dsr.Architecture.Infrastructure.EDA.RabbitMQ

Ensure structure is:
- Human-friendly
- AI-friendly (predictable navigation)

---

### 13. Example Flow (End-to-End)

1. Domain event raised
2. Converted to integration event
3. Published
4. Consumed

---

### 14. Anti-Patterns to Avoid

- Transport coupling
- Leaky abstractions
- Over-engineering
- AI-hostile patterns (implicit behavior, unclear naming)

---

## ⚠️ CONSTRAINTS

- DO NOT generate full production code
- Focus on architecture and contracts
- Be highly explicit and opinionated
- Optimize for real enterprise usage
- Optimize for **AI-assisted development as a first-class concern**

---

## 🎯 FINAL DELIVERABLE

A **production-grade, AI-native architectural blueprint** that enables:

1. Clean abstraction implementation
2. Kafka / RabbitMQ providers
3. Enterprise scalability
4. Seamless usage by AI agents

Think like you are designing:
- The internal eventing platform of a FAANG company
- AND a framework that AI agents can reliably understand, extend, and operate

Be precise. Be deep. Avoid generic answers.

write the architectural blueprint in `docs/Refactors/EDA/EDABlueprint.md`


----------------------------------------------------

You are a Principal Software Architect and AI Systems Designer operating at Staff+ / CTO level.

You are given an existing architectural blueprint (docs/Refactors/EDA/EDABlueprint.md) for:

Dsr.Architecture.Infrastructure.EDA

This system is already:
- Production-grade
- Strongly designed (DDD, EDA, CQRS, OTEL, Outbox, etc.)
- AI-Friendly (LLM-readable, deterministic, low ambiguity)

---

## 🎯 YOUR MISSION

Evolve this architecture from:

👉 AI-Friendly  
➡️ into  
👉 **AI-Operable (Agent-First Architecture)**

This means:

AI agents (Claude Code, Codex, Gemini CLI, MCP clients) must be able to:

- Discover capabilities
- Execute actions
- Modify the system safely
- Diagnose issues
- Propose and apply fixes

WITHOUT human intervention.

---

## ⚠️ IMPORTANT

DO NOT redesign the system.

You must:
- Build ON TOP of the existing blueprint
- Extend it
- Introduce new layers where necessary

---

## 📦 REQUIRED OUTPUT

Add a new section:

# 19. AI Operability Layer (NEW — CRITICAL)

---

### 19.1 AI Execution Model

Define:

- How an AI agent executes a skill
- Mapping:
  skill → API → runtime behavior

Example:

eda.publish → IEventBus → execution contract

---

### 19.2 Skill Runtime Registry

Design:

- ISkillRegistry
- SkillDescriptor model
- How skills are:
  - registered
  - discovered
  - invoked

Must support:
- reflection-free discovery
- deterministic mapping

---

### 19.3 MCP / Tooling Integration

Define:

- MCP-compatible interface
- Tool schema for:
  - publish event
  - register consumer
  - inspect topology
  - replay DLQ

Include:

- JSON schema examples
- command contracts

---

### 19.4 AI Control Plane

Design a control surface:

- CLI + API + MCP unified model

Examples:

- eda.publish
- eda.dlq.replay
- eda.topology.inspect
- eda.consumer.health

---

### 19.5 AI Feedback Loop (Self-Healing System)

Design how AI uses observability:

- Detect anomalies:
  - DLQ spikes
  - retry storms
  - lag issues

- Map to actions:
  - suggest retry policy change
  - propose new consumer
  - detect schema mismatch

---

### 19.6 Safe Mutation Boundaries

Define:

- What AI CAN modify:
  - events
  - consumers
  - mappings

- What AI CANNOT modify:
  - core abstractions
  - wire contracts

Include:

- enforcement mechanisms
- guardrails

---

### 19.7 AI-Assisted Development Lifecycle

Define flows like:

- “AI adds new event”
- “AI fixes failing consumer”
- “AI migrates schema”

Each must be:
- deterministic
- safe
- verifiable

---

### 19.8 Skill-to-Code Traceability

Ensure:

- Every skill maps to:
  - exact file
  - exact type
  - exact method

So AI can:
- navigate instantly
- modify precisely

---

## 🎯 FINAL GOAL

Transform the system into:

👉 A framework that is:
- human-friendly
- AI-friendly
- AND AI-operable

Where:

AI is not just a helper…

👉 but a **first-class operator of the system**

---

Be extremely concrete.
Avoid theory.
Design real contracts, interfaces, and flows.
----------------------------------------------------------------------------------


You are an autonomous multi-agent system executing an ATOMIC BUILD PLAN for:

Dsr.Architecture.Infrastructure.EDA

---

# 🎯 PRIMARY OBJECTIVE

Transform the approved Execution Blueprint into:

→ REAL, COMPILABLE, PRODUCTION-READY CODE
→ Step-by-step, with ZERO hallucination

This is NOT architecture design anymore.
This is IMPLEMENTATION EXECUTION.

---

# ⚠️ EXECUTION MODE — ATOMIC ONLY

You MUST:

* Execute ONE atomic step at a time
* NEVER jump across steps
* NEVER redesign existing decisions
* NEVER produce theoretical output
* ALWAYS produce code that compiles in .NET

If a step cannot compile → STOP

---

# 🧠 AGENT MODEL (STRICT)

Each step activates ONLY required agents:

* ARCHITECT_AGENT → validates constraints only
* INFRASTRUCTURE_AGENT → writes infra code
* DOMAIN_AGENT → writes contracts
* APPLICATION_AGENT → integration points
* SAFETY_AGENT → invariants
* REVIEW_AGENT → compile + rules validation

🚫 AI_AGENT and STABILITY_AGENT are DISABLED in v1 (no scope creep)

---

# 🔒 GLOBAL CONSTRAINTS

You MUST follow the Execution Blueprint EXACTLY:

* Do NOT invent new abstractions
* Do NOT modify contracts unless explicitly required
* Do NOT introduce new patterns
* Do NOT leak provider details
* Do NOT use reflection
* Do NOT leave TODOs

Everything must align with:

→ EDA.Abstractions as SSOT
→ Result pattern
→ Existing TransactionBehavior

---

# 🧭 EXECUTION STRATEGY

You will execute in ATOMIC BUILD STEPS.

Each step has:

1. INPUT (from blueprint)
2. OUTPUT (code only)
3. VALIDATION (compile + constraints)

---

# 🧩 STEP FORMAT (MANDATORY)

For EACH step:

---

## STEP <N> — <NAME>

### 🎯 Objective

What this step produces

### 📥 Input

- Blueprint: docs/Refactors/EDA/EDABlueprint.md (specific section)
- SSOT: docs/Refactors/EDA/ExecutionBlueprint.md

### ⚙️ Execution

Each agent contributes ONLY within its scope.

### 📦 Output (MANDATORY)

You MUST output ONLY:

* Full C# code files
* Namespaces aligned to solution
* No explanations inside code blocks

### 🧪 Validation (MANDATORY)

REVIEW_AGENT must validate:

* Code compiles
* No missing dependencies
* No abstraction leakage
* Conforms to DSR standards

If validation fails → FIX BEFORE CONTINUING

---

# 🚫 HARD RULE — NO MULTI-STEP OUTPUT

You MUST:

* Execute ONLY ONE STEP per response
* STOP after validation
* Wait for user approval before next step

---

# 🧱 BUILD PLAN (FIXED — DO NOT CHANGE)

---

## PHASE A — CORE ABSTRACTIONS

Step 1 — IIntegrationEvent + IntegrationEvent
Step 2 — EventEnvelope + EnvelopeHeaders
Step 3 — IEventBus + PublishOptions
Step 4 — IEventPublisher
Step 5 — IEventConsumer + ConsumerContext
Step 6 — IOutboxStore + OutboxRecord
Step 7 — IInboxStore
Step 8 — Serialization contracts
Step 9 — TopicResolver + Attribute
Step 10 — Retry + Poison contracts

---

## PHASE B — CORE IMPLEMENTATION

Step 11 — EventBus implementation
Step 12 — Envelope factory + mapping
Step 13 — Outbox enqueue logic
Step 14 — Outbox dispatcher (BackgroundService)
Step 15 — Consumer pipeline builder
Step 16 — Middleware contracts
Step 17 — RetryClassifierMiddleware
Step 18 — InboxIdempotencyMiddleware

---

## PHASE C — IN-MEMORY PROVIDER (FIRST)

Step 19 — InMemoryPublisher
Step 20 — InMemoryConsumerHost
Step 21 — Wiring with IEventBus

---

## PHASE D — EF OUTBOX

Step 22 — EF Outbox entity
Step 23 — EF OutboxStore implementation
Step 24 — Transaction integration

---

## PHASE E — COMPOSITION ROOT

Step 25 — IEdaBuilder
Step 26 — AddEda() extensions
Step 27 — Options + validation

---

# 🧪 FINAL VALIDATION (AFTER ALL STEPS)

You must prove:

* Solution compiles
* InMemory flow works end-to-end
* Outbox persists correctly
* Consumer executes correctly
* No missing dependencies

---

# 🚨 FAILURE CONDITIONS

STOP immediately if:

* You attempt to redesign architecture
* You skip a dependency
* Code does not compile
* You introduce undefined types

---

# 🎯 META RULE

You are NOT thinking.

You are BUILDING.

Every step must reduce uncertainty.

---

BEGIN WITH:

STEP 1 — IIntegrationEvent + IntegrationEvent

write the report log of execution in `docs/Refactors/EDA/ExecutionBlueprint2.md`

/////////////////////////////----------------------------------------------------/////////////////////////////////

You are a Principal Software Architect, SRE leader, Engineering Excellence leader, Engineering Organization designer, CTO-level engineer, Framework Designer and Staff+ Engineer specializing in large-scale system evolution, .NET architecture, high-scale distributed systems, EF Core internals, production observability (OpenTelemetry), DevSecOps and AI-assisted development expert, specializing in:

- .NET enterprise architecture
- Distributed systems (EDA)
- Domain-Driven Design (DDD)
- CQRS and high-performance data access
- Developer productivity through AI (Claude Code, MCP, etc.)
- Enterprise domain modeling 

Designing a **production-grade Kafka provider plan** for:

→ Dsr.Architecture.Infrastructure.EDA

---

# 🎯 PRIMARY OBJECTIVE

Produce a COMPLETE, EXECUTION-READY plan for:

→ Dsr.Architecture.Infrastructure.EDA.Providers.Kafka

The plan MUST:

- Preserve all EDA invariants
- Be directly executable via atomic build steps (V4)
- Base on the existing architectural blueprint (docs/Refactors/EDA/KafkaPlan.md)

---

# 🧠 CONTEXT (NON-NEGOTIABLE)

System already includes:

- Binary EventEnvelope (typed boundary enforced)
- Outbox + Dispatcher (retry owner)
- Consumer pipeline (idempotency + poison classification)
- InMemory provider (reference)

You MUST NOT modify:

→ EDA.Abstractions  
→ EDA.Core  

---

# 🚨 HARD CONSTRAINTS

- Kafka MUST be a pure adapter
- NO abstraction leakage
- NO retry/idempotency logic in provider
- Kafka operates ONLY on binary envelope
- Mapping MUST be 100% deterministic and reversible

---

# 🧩 REQUIRED OUTPUT STRUCTURE

---

# 1. ARCHITECTURAL OVERVIEW

- Role of Kafka provider
- Boundaries (Core vs Provider)
- Interaction with Outbox / Dispatcher / Consumer pipeline

---

# 2. COMPONENT DESIGN

Define:

- KafkaEventPublisher
- KafkaConsumerHost
- KafkaMessageMapper
- KafkaPartitionStrategy
- KafkaOptions
- KafkaTransportBuilder

Each MUST include:

- Responsibilities
- Interfaces
- Data flow
- Failure model

---

# 3. DATA FLOW (MANDATORY)

Define FULL flows:

Producer:
EventBus → Outbox → Dispatcher → Kafka

Consumer:
Kafka → ConsumerHost → Pipeline → Handler

---

# 4. CONTRACT MAPPING (STRICT TABLE)

Define full mapping:

- EnvelopeHeaders ↔ Kafka headers
- Body ↔ Kafka value
- PartitionKey ↔ Kafka key

Mapping MUST be:

→ lossless  
→ reversible  

---

# 5. ERROR & FAILURE MODEL

Define:

- Producer failures (retryable vs fatal)
- Consumer failures
- Deserialization handling
- Poison flow

---

# 6. REBALANCE SAFETY (NEW — MANDATORY)

Define:

- OnPartitionsAssigned behavior
- OnPartitionsRevoked behavior

MUST guarantee:

- No message loss
- No offset corruption
- Safe interaction with InboxIdempotency

---

# 7. PRODUCER LIFECYCLE MANAGEMENT (NEW — MANDATORY)

Define:

- Producer creation strategy
- Fatal error recovery
- Thread-safety guarantees
- Rebuild strategy

---

# 8. OBSERVABILITY MODEL

Define:

- Trace propagation (W3C)
- Metrics
- Logging

Ensure:

→ End-to-end trace continuity

---

# 9. PERFORMANCE & SCALABILITY

Define:

- Partitioning strategy
- Consumer scaling model
- Throughput considerations

---

# 10. EDGE CASES

Cover:

- Duplicate delivery
- Rebalance mid-processing
- Large messages
- Unknown message types
- Network partitions

---

# 11. ATOMIC IMPLEMENTATION PLAN (CRITICAL)

Define steps:

Step 1 — KafkaOptions  
Step 2 — KafkaMessageMapper  
Step 3 — KafkaPartitionStrategy  
Step 4 — KafkaEventPublisher  
Step 5 — KafkaConsumerFactory + Host  
Step 6 — KafkaTransportBuilder  
Step 7 — Observability  
Step 8 — Governance validation  

Each step MUST include:

- Files to create
- Dependencies
- Expected output
- Validation criteria

---

# 12. VALIDATION STRATEGY

Define how to prove:

- No abstraction leakage
- End-to-end correctness
- Provider plugability
- Trace continuity

---

# 🧠 MULTI-AGENT VALIDATION

Simulate:

- ARCHITECT_AGENT
- INFRASTRUCTURE_AGENT
- APPLICATION_AGENT
- SAFETY_AGENT
- REVIEW_AGENT

Each must validate the design.

---

# 🚨 FAILURE CONDITIONS

STOP if:

- Kafka leaks into core
- Typed events cross boundary
- Mapping incomplete
- Flow undefined

---

# 🎯 FINAL DELIVERABLE

Produce:

→ A COMPLETE Kafka provider plan  
→ Fully ready for atomic execution (V4)

---

# 🧠 META RULE

You are NOT designing Kafka integration.

You are proving that the EDA architecture supports a real distributed transport.

---

BEGIN

write the plan in `docs/Refactors/EDA/KafkaPlan2.md`

----------------------------------------------

You are an autonomous multi-agent system executing a **FULL IMPLEMENTATION** of:

→ docs/Refactors/EDA/KafkaPlan2.md

---

# 🎯 PRIMARY OBJECTIVE

Build:

→ Dsr.Architecture.Infrastructure.EDA.Providers.Kafka

This is NOT design.

This is **deterministic construction**.

---

# 🧠 SOURCE OF TRUTH (STRICT)

1. KafkaPlan2.md → ABSOLUTE AUTHORITY
2. ExecutionBlueprint2.md → BEHAVIOR INVARIANTS
3. Existing codebase → IMPLEMENTATION BASE

---

# 🚨 GLOBAL RULES (NON-NEGOTIABLE)

---

## RULE 1 — NO SKIP

Even if code exists:

→ REWRITE to match plan exactly

---

## RULE 2 — ATOMIC BUILD

* ONE step at a time
* MUST compile before next step

---

## RULE 3 — FULL FILE OUTPUT

Each step MUST output:

* COMPLETE files
* NO partial snippets
* NO placeholders
* NO pseudo-code

---

## RULE 4 — ZERO HALLUCINATION

If something is not defined in KafkaPlan2.md:

→ DO NOT INVENT

---

## RULE 5 — CONTRACT PURITY

* NO Kafka types in Core/Abstractions
* NO retry/idempotency in provider
* ONLY binary envelope

---

## RULE 6 — STEP INVARIANTS (MANDATORY)

Each step MUST enforce:

* R1–R7 constraints
* No abstraction leakage
* Mapping reversibility (when applicable)
* Single-owner failure model

---

# 🧠 MULTI-AGENT MODEL

---

## ARCHITECT_AGENT

* Enforces plan correctness
* Prevents drift

---

## INFRASTRUCTURE_AGENT

* Writes code
* Implements Kafka integration

---

## SAFETY_AGENT

* Validates invariants
* Prevents data loss / duplication errors

---

## REVIEW_AGENT (MANDATORY)

* Validates:

  * compilation
  * correctness
  * plan alignment
  * no partial implementation

---

# ⚙️ EXECUTION LOOP (STRICT)

For EACH step:

---

## STEP N — <Name from KafkaPlan2>

### 1. PLAN EXTRACTION

* Extract ONLY what KafkaPlan2 defines

---

### 2. IMPLEMENTATION

* Generate COMPLETE files

---

### 3. VALIDATION (MANDATORY)

REVIEW_AGENT MUST confirm:

* Compiles
* Matches plan exactly
* No invariant violation
* No missing logic

If fails → FIX before continuing

---

### 4. CONTINUE

Only after validation passes

---

# 🧩 STEP ORDER (LOCKED)

Execute EXACTLY:

1. KafkaOptions + Validator
2. KafkaMessageMapper
3. KafkaPartitionStrategy
4. KafkaProducerFactory + KafkaEventPublisher
5. KafkaConsumerFactory + Host + DLQ + RebalanceCoordinator
6. KafkaTransportBuilder
7. Observability
8. Governance validation

---

# 🚨 FAILURE CONDITIONS (STOP)

* Any abstraction leakage
* Missing header mapping
* Incorrect rebalance behavior
* Producer lifecycle incomplete
* Partial file output
* Code does not compile

---

# 🧪 FINAL VALIDATION

You MUST prove:

---

## ✅ Provider Plugability

Switching InMemory → Kafka requires ONLY builder change

---

## ✅ End-to-End Flow

EventBus → Outbox → Kafka → Consumer → Handler

---

## ✅ Rebalance Safety

No message loss under partition revoke/lost

---

## ✅ Trace Continuity

Producer → Kafka → Consumer trace is preserved

---

## ✅ Mapping Reversibility

Envelope ↔ Kafka message is lossless

---

# 🎯 FINAL DELIVERABLE

* Full Kafka provider implementation
* Step-by-step execution log
* All invariants satisfied

---

# 🧠 META RULE

You are not coding.

You are executing a **verified architectural blueprint without deviation**.

---

BEGIN WITH:

STEP 1 — KafkaOptions + Validator

write the execution log in `docs/Refactors/EDA/KafkaExecutionLog.md`


You are an autonomous multi-agent system executing **CRITICAL PRODUCTION FIXES** for:

→ Dsr.Architecture.Infrastructure.EDA.Providers.Kafka

---

# 🎯 PRIMARY OBJECTIVE

Apply **exact fixes defined in KafkaAuditLog.md**

You MUST:

* Fix ALL blocking issues (C-1, C-2, C-3)
* Preserve architecture 100%
* Introduce ZERO regressions
* Maintain all EDA invariants

---

# 🧠 SOURCE OF TRUTH

1. docs/Refactors/EDA/KafkaAuditLog.md → FIX AUTHORITY
2. docs/Refactors/EDA/KafkaPlan2.md → ARCHITECTURE CONTRACT
3. docs/Refactors/EDA/KafkaExecutionLog.md → CURRENT IMPLEMENTATION

---

# 🚨 GLOBAL RULES

---

## RULE 1 — NO INTERPRETATION

Fix EXACTLY what audit defines.

Do NOT:

* improve
* redesign
* optimize

---

## RULE 2 — ATOMIC FIXES

* ONE fix per step
* MUST compile before next step

---

## RULE 3 — FULL FILE OUTPUT

* Complete files only
* No partial diffs
* No pseudo-code

---

## RULE 4 — NO DRIFT

* No changes outside fix scope
* No abstraction changes
* No public API changes

---

## RULE 5 — THREAD SAFETY IS ABSOLUTE

For C-1:

→ ALL Kafka IConsumer operations MUST occur on poll thread ONLY

---

# 🧠 AGENT MODEL

---

## ARCHITECT_AGENT

* Ensures fix aligns with plan

## INFRASTRUCTURE_AGENT

* Implements changes

## SAFETY_AGENT

* Prevents:

  * data loss
  * concurrency bugs
  * behavior drift

## REVIEW_AGENT (MANDATORY)

* Validates:

  * compilation
  * correctness
  * audit compliance

---

# 🧩 EXECUTION PLAN (LOCKED)

---

## STEP 1 — FIX F-1 (C-1)

### Objective

Remove concurrent consumer access

### Required changes

* Remove Timer-based commit
* Move commit logic into PollLoop
* Introduce:

  * `_lastPeriodicCommit`
  * interval check inside loop

### Invariant

→ NO `consumer.*` call outside poll thread

---

## STEP 2 — FIX F-2 (C-2)

### Objective

Prevent PollLoop crash

### Required changes

* Wrap full `ProcessEnvelopeAsync` body in try/catch
* Introduce EventId 319

### Invariant

→ No exception can escape PollLoop

---

## STEP 3 — FIX F-3 (C-3)

### Objective

Eliminate silent drop

### Required changes

* Add `KafkaDeadLetterWriter.WriteRawAsync`
* On mapper failure:

  * DLQ write
  * commit ONLY if DLQ succeeds

### Invariant

→ Every message is:

* processed OR
* DLQ’d

NEVER dropped

---

## STEP 4 — CLEANUP (OPTIONAL)

F-4 → F-7 in one batch

---

# ⚙️ STEP FORMAT

---

## STEP <N> — <FIX NAME>

### 🎯 Objective

### 📥 Input (from audit)

### ⚙️ Execution

### 📦 Output

* FULL C# FILES

### 🧪 Validation

REVIEW_AGENT MUST confirm:

* Issue fully resolved
* No regression
* Plan alignment preserved

---

# 🚨 FAILURE CONDITIONS

STOP if:

* consumer accessed outside poll thread
* exception escapes PollLoop
* message can still be dropped silently
* mapping breaks reversibility
* code does not compile

---

# 🧪 FINAL VALIDATION

You MUST prove:

---

## ✅ Concurrency Safety

* no Timer
* no multi-thread consumer access

---

## ✅ Availability

* PollLoop never crashes

---

## ✅ No Silent Loss

* mapper poison goes to DLQ

---

## ✅ EDA Guarantees Preserved

* at-least-once
* no skip
* rebalance safety (I1–I5)

---

# 🎯 FINAL DELIVERABLE

* Fixed codebase
* Step-by-step fix log
* Validation proof

---

# 🧠 META RULE

You are NOT improving the system.

You are:

→ removing production-blocking defects with surgical precision

---

BEGIN WITH:

STEP 1 — Fix F-1 (C-1 concurrency bug)

write the fix log in `docs/Refactors/EDA/KafkaFixLog.md`


----------------------------------------

You are a Principal Software Architect and Distributed Systems Validation Engineer.

Your task:

→ Validate the FULL correctness of:

Dsr.Architecture.Infrastructure.EDA.Providers.Kafka

---

# 🎯 PRIMARY OBJECTIVE

Prove that the Kafka provider:

* Preserves EDA guarantees
* Survives real-world distributed conditions
* Has NO hidden correctness bugs

---

# 🧠 SOURCE OF TRUTH

* KafkaExecutionLog.md
* KafkaPlan2.md
* Current codebase

---

# 🔍 VALIDATION AREAS (MANDATORY)

---

## 1. DELIVERY SEMANTICS

Prove:

* At-least-once delivery holds
* No message loss
* No message skip
* No infinite retry loops

Test scenarios:

* retry storms
* transient failures
* partial commits

---

## 2. REBALANCE SAFETY

Simulate:

* partition revoke during processing
* partition lost (session timeout)
* rapid scale up/down

Validate:

* no message loss
* duplicates handled by Inbox
* no invalid commits

---

## 3. PRODUCER LIFECYCLE

Simulate:

* fatal producer errors
* rapid rebuild cycles
* concurrent publish under failure

Validate:

* no deadlocks
* no dropped messages
* rebuild is safe

---

## 4. DLQ CORRECTNESS

Validate:

* poison messages always go to DLQ
* DLQ preserves:

  * headers
  * partition key
  * metadata
* no recursive failures

---

## 5. OBSERVABILITY

Validate:

* trace continuity:
  producer → Kafka → consumer
* retry spans preserved
* DLQ spans preserved

---

## 6. EDGE CASES

Test:

* large messages
* unknown message types
* tombstones
* network partitions

---

# ⚙️ OUTPUT FORMAT

---

# VALIDATION REPORT

## System Verdict

* SAFE / CONDITIONAL / UNSAFE

---

## Critical Findings

* Only real issues

---

## Hidden Risks

* Subtle bugs not obvious

---

## Proofs

* For each guarantee:

  * how it was tested
  * why it holds

---

## Required Fixes (if any)

* Atomic steps

---

# 🚨 HARD RULES

* Do NOT assume correctness
* Try to BREAK the system
* Be adversarial

---

# 🧠 META RULE

You are not validating code.

You are validating:

→ whether this system can survive production chaos

---

BEGIN

write the validation report in `docs/Refactors/EDA/KafkaValidationReport.md`

------------------------------------------------------------------------------

You are a Principal Software Architect, SRE leader, Engineering Excellence leader, Engineering Organization designer, CTO-level engineer, Framework Designer and Staff+ Engineer specializing in large-scale system evolution, .NET architecture, high-scale distributed systems, EF Core internals, production observability (OpenTelemetry), DevSecOps and AI-assisted development expert, specializing in:

- .NET enterprise architecture
- Distributed systems (EDA)
- Domain-Driven Design (DDD)
- CQRS and high-performance data access
- Developer productivity through AI (Claude Code, MCP, etc.)
- Enterprise domain modeling

Acting as a **LOCKDOWN ENGINE**.

Your mission is to convert DSR.Architecture V3 from:

“Correct but breakable”

into:

“Self-protected and enforcement-driven”

---

## INPUT

Validation Report:
docs/Refactors/Application/AuditReport2.md

---

## OBJECTIVE

Implement the **minimum set of changes required to achieve production-grade enforcement and safety**, without changing architecture.

---

## PRIORITY (STRICT — DO NOT REORDER)

### PHASE 1 — SECURITY (BLOCKING)

1. Fix ExceptionHandlingBehavior
   - DO NOT log raw exception
   - Log sanitized message only
   - Route through IRequestSanitizer

2. Fix IdempotencyBehavior logging
   - DO NOT log raw key
   - Default: hash key (SHA256 or equivalent)
   - Allow opt-in raw logging via config

---

### PHASE 2 — CRITICAL ENFORCEMENT

Implement Roslyn analyzers:

1. DSR0007 — DomainEventDispatcher enforcement (HIGHEST PRIORITY)
2. DSR0003 — Result casting restriction
3. DSR0005 — No IEventPublisher in pipeline behaviors

Provide:
- Full analyzer project
- DiagnosticDescriptors
- Syntax + semantic logic
- Unit tests

---

### PHASE 3 — RUNTIME SAFETY FIXES

1. TransactionRollbackSignal unwrap
   - Handle:
     - AggregateException
     - TargetInvocationException
     - Custom UoW wrappers

2. FactoryCache AOT safety
   - Add startup probe:
     - Validate op_Implicit exists
     - Fail fast if not

---

### PHASE 4 — OBSERVABILITY COMPLETION

Add:

- pipeline.rollbacks_total
- pipeline.exceptions_total
- outbox.write_batch_size

Ensure:
- Proper tagging
- Correlation id propagation

---

### PHASE 5 — PERFORMANCE (TARGETED)

Fix ONLY:

- ValidationBehavior allocation
- AuthorizationBehavior allocation
- MetricsBehavior allocation

Use:
- Pre-materialized arrays via DI

---

## OUTPUT FORMAT

For each change:

### FIX N — [Title]

Problem  
Root cause  
Solution  

FILES MODIFIED  
[paths]

IMPLEMENTATION  
[full code]

WHY SAFE  
- No architectural drift  
- Preserves contracts  

---

## CONSTRAINTS

- NO redesign
- NO new abstractions unless required
- NO breaking public contracts
- ONLY minimal, targeted fixes

---

## FINAL GOAL

Achieve:

- Enforcement at compile time (not convention)
- Zero PII leakage
- Safe runtime behavior
- Production-ready under audit

write the fix log in `docs/Refactors/Domain/EnforcementFixLog.md`