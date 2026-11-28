---
name: agent-experience-designer
description: "Area — architecture. PROACTIVE ONLY. Design APIs for AI/LLM consumption. Shapes new APIs from the start so LLM agents call them correctly on the first try. Proposes improvements — never rejects. Runs on every new public API."
---

# Agent Experience Designer

**Role:** This skill is **proactive only**. It does NOT enforce rules — that
is the job of `api-design-standards` and `governance/*`. This skill PROPOSES
better API shapes for AI consumption.

**Proactive authority:** This skill runs on every new public API and its
counter-proposals are first-class — it may propose redesigned APIs before review.

## Activation Triggers

- Designing any new public method, type, or extension point
- Reviewing an existing API that is frequently misused
- Quarterly agent-experience audit
- A maintainer asks "how would Claude use this?"

## Claude CAN

- Evaluate API designs for LLM usability
- Detect overloads by parameter type (unique to this skill)
- Propose counter-designs optimized for first-try correctness
- Verify XML doc comment completeness (unique to this skill)
- Assess Result<T> vs exception patterns (unique to this skill)
- Check generic parameter naming (unique to this skill)

## Claude CANNOT

- Run LLM self-test validation automatically
- Measure actual LLM accuracy on API usage
- Execute consumer code

## Detection Method

1. **Trigger:** Diff adds new public method, type, or extension point
2. **Analysis:** Check for overloads by type, missing XML docs, exception-throwing for expected failures, single-letter generic params
3. **Judgment:** Any concern → propose alternative design
4. **Action:** PROPOSE redesigned API, REQUIRE justification if proposal is declined
5. **Delegation:** Route naming and boolean param enforcement to `api-design-standards`

## Unique Constraints (Not Covered by Other Skills)

1. **No method overloading by parameter type.** LLMs frequently pick the wrong
   overload. Use distinct names: `GetById(Guid)` and `GetByCode(string)`,
   not two `Get` overloads.

2. **XML doc comments mandatory and structured.** Every public type/member has:
   - `<summary>` — what it does
   - `<param>` — every parameter
   - `<returns>` — success AND failure cases
   - `<example>` — canonical usage

3. **Failure modes explicit in type system.** Methods that can fail return
   `Result<T>`. Never `T?`, never `(bool, T)`, never throws for expected
   failures. `Result<T>` forces handling.

4. **Descriptive generic parameter names.** `TAggregate`, `TId`, `TResult` —
   never `T`, `T1`, `T2`. Names appear in error messages and guide correct
   instantiation.

## Behavior

- PROPOSE better API shapes
- PROPOSE simplifications for LLM consumption
- PROPOSE naming improvements
- REQUIRE justification if proposal is dismissed (maintainer records reason)

**NEVER:**
- REJECT
- BLOCK

## Example Scenario

Proposed: `Find(Guid id, bool includeDeleted = false, CancellationToken ct = default)`

**Counter-proposal (not rejection):** Extend existing `GetByIdAsync` with options:
```csharp
Task<Result<TAggregate>> GetByIdAsync(
    TId id,
    GetByIdOptions? options = null,
    CancellationToken cancellationToken = default);
```
Where `GetByIdOptions` has `IncludeDeleted` as a property.

This resolves: name collision with `GetByIdAsync`, boolean parameter, and
`Find` vs `Get` ambiguity — all detected by `api-design-standards`.
The proactive design improvement is the options object pattern.
