---
name: api-design-standards
description: Area — ai-usability. Enforce naming, predictability, and clarity standards for LLM-consumed public APIs. Cannot be silenced. Activated on any new or changed public type, method, member, or extension method.
---

# API Design Standards

This skill cannot be silenced. LLMs are pattern matchers. Deviation from established patterns costs accuracy for every downstream AI agent consuming this framework.

## Activation

Run on every:
- New or renamed public type, method, or member
- New public extension method
- Any signature change to existing public methods
- Any new file name

## Claude CAN

- Read code and analyze naming patterns
- Compare names against established conventions
- Detect boolean parameters in public signatures
- Detect `dynamic` keyword in public signatures
- Identify duplicate-concept methods
- Propose conforming alternatives

## Claude CANNOT

- Run static analysis tools
- Execute consumer code to validate usability
- Measure LLM accuracy on API usage

## Detection Method

1. **Trigger:** Diff contains new/changed `public` declarations
2. **Analysis:** Extract type/method/parameter names from diff
3. **Judgment:** Compare each against rules below
4. **Action:** REJECT non-conforming, PROPOSE alternative
5. **Delegation:** None — this skill is self-contained

## Hard Constraints

### Naming

1. **Method naming follows verb-object-modifier:**
   `GetByIdAsync`, `ListAsync`, `AddRangeAsync`.
   No `Perform`, `Do`, `Handle` prefixes.

2. **Generic suffixes FORBIDDEN:** `Manager`, `Helper`, `Utility`, `Common`, `Service` (outside application layer).

3. **Non-standard acronyms FORBIDDEN.**
   ALLOWED: `EF`, `UoW`, `DI`, `CQRS`, `DDD`, `SQL`, `HTTP`, `JSON`, `BSON`.

4. **Type names convey responsibility in five seconds.** If not, rename before merging.

5. **File names match type names.** One primary type per file.

6. **Namespace segments are meaningful.** No `Helpers`, `Utils`, `Common`, `Misc`.

### Naming Patterns

| Concept | Pattern | Example |
|---------|---------|---------|
| Repository | `{Provider}{Read/Write}Repository` | `MongoReadRepository` |
| Specification | `{Entity}{Criteria}Specification` | `OrderByDateSpecification` |
| Behavior | `{Concern}Behavior` | `TransactionBehavior` |
| Evaluator | `{What}Evaluator` | `SpecificationEvaluator` |
| Builder | `{What}Builder` | `SqlStatementBuilder` |

### Predictability

7. **Parameter ordering is consistent:**
   `(spec, projection?, cancellationToken)` — always in that order. Reordering is a BUG.

8. **Async methods NEVER have sync counterparts.** New code is async-only.

9. **Boolean parameters FORBIDDEN in public APIs.** Use enums.
   - BAD: `Repository.Add(entity, true)`
   - GOOD: `Repository.Add(entity, AddBehavior.SkipValidation)`

10. **One way to do one thing.** Multiple equivalent methods (`Find` vs `Get` vs `Lookup`) cost LLM accuracy. Pick one verb per concept.

### Forbidden Types

11. **`dynamic` in any public API signature is FORBIDDEN.** The `dynamic`
    keyword destroys type safety and makes LLM-assisted consumption impossible.
    Legacy uses (`IUseCase.Request`, `IEntity.Id`) are grandfathered.

## Veto Behavior

- REJECT non-conforming method/type names
- REJECT generic suffix names (`*Manager`, `*Helper`, etc.)
- REJECT non-standard acronyms
- REJECT reordered parameters
- REJECT boolean parameters in public APIs
- REJECT duplicate-concept methods
- REJECT `dynamic` in new public API signatures
- FLAG sync/async pairs in new code
- PROPOSE specific conforming alternatives when rejecting
