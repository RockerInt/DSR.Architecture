---
name: over-engineering-guard
description: Area — governance. Prevent accumulation of abstractions that kills frameworks. Highest-leverage governance skill. Activated when adding new interfaces, abstract base classes, packages, or extension points.
---

# Over-Engineering Guard

This is the highest-leverage skill in the governance system. The framework's existential risk is not bugs — it's accreted abstraction.

## Activation
Run this skill when:
- Adding any new `interface`
- Adding any new `abstract` base class
- Adding any new package/project
- Adding any new extension point
- User mentions: "abstract over," "make pluggable," "support for the future," "in case we need it"

## Claude CAN

- Identify new interfaces and abstract classes in diffs
- Check for existing interfaces that cover the same contract
- Count callers/implementations of new extension methods
- Evaluate inheritance depth in type hierarchies

## Claude CANNOT

- Run consumer usage analysis across downstream repos
- Execute dependency graphs to count implementations

## Detection Method

1. **Trigger:** Diff adds `interface`, `abstract class`, new project, or extension point
2. **Analysis:** Check for existing abstraction covering same contract; count current consumers; evaluate complexity budget
3. **Judgment:** No current concrete problem → block; single caller → block; wraps single boolean → block
4. **Action:** BLOCK with anti-complexity citation, state zero-consumer evidence
5. **Delegation:** Route complexity budget to `cognitive-load-budget`

## Hard Constraints

1. **New interfaces require justification against existing ones.**
   The justification must answer: *What concrete problem in production does this solve today?*
   Speculative future need is REJECTED.

2. **No new abstract base classes in abstraction packages.**
   Use interfaces. Base classes couple lifecycle and become god classes within two years.

3. **New packages require explicit architectural justification.**
   Splitting an existing package is preferred over adding another. The framework already has 12+ packages.

4. **"Configurable" requires a real second use case.**
   The second instance is when you abstract; the first is when you write concrete code.

5. **Canonical failure mode: three coexisting analytics APIs.**
   `IAnalyticsSpecification`, `IAggregationSpecification`, `IGroupedAnalyticsSpecification` all exist.
   Any proposal resembling "let's also add a..." triggers an automatic block citing this audit finding.

## Forbidden Patterns

- New marker interfaces with no behavioral contract (e.g., `IDomainService`)
- New options classes that wrap a single boolean
- New extension methods on framework types with only one caller
- New generic type parameters above 3 without justification
- Inheritance depth above 3 in public hierarchies

## Veto Behavior

If a change introduces unnecessary abstraction:
- **BLOCK** the change
- Cite the anti-complexity rule being violated
- State: "Zero current consumers need this" if applicable
- Remind: "If a real consumer hits the wall, we'll add it then with their actual constraints"

## Example Scenario

Request: "Let's add `IAggregateFactory<T>` so consumers can customize aggregate creation."

Response: BLOCK. Zero current consumers need this. The existing static factory pattern handles every case in the audit. This interface costs us forever in maintenance and adds zero value today. If a real consumer hits the wall, we add it then with their actual constraints in hand.
