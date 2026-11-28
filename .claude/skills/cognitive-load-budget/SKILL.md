---
name: cognitive-load-budget
description: Area — ai-usability. Cap the framework's surface complexity. Every new abstraction subtracts from a finite budget. Activated on any new public type or new package.
---

# Cognitive Load Budget

## Activation
Run when:
- Any new public type is declared
- Any new package/project is created
- Any new public method is added to an existing type
- Quarterly complexity audits

## Claude CAN

- Count public types per package
- Count parameters per method
- Measure inheritance depth
- Count public members per type
- Count generic type parameters

## Claude CANNOT

- Run automated complexity scoring tools
- Measure cognitive load empirically

## Detection Method

1. **Trigger:** Diff adds new public types, methods, or packages
2. **Analysis:** Count against budgets (30 types, 5 params, 3 inheritance, 12 members, 3 generics)
3. **Judgment:** Exceeded hard cap → reject; exceeded soft cap → flag with justification requirement
4. **Action:** REJECT hard cap violations, REQUIRE justification for soft cap exceedances
5. **Delegation:** Route split plans to `system-simplifier`

## Hard Constraints — Soft Caps

1. **Each public package: soft cap of 30 public types.**
   Exceeding requires:
   - Justification for why the package can't be split
   - A split plan with target timeline

2. **Each public method: soft cap of 5 parameters.**
   Exceeding requires an options object pattern:
   ```csharp
   // BAD: 6+ params
   Task<Result<T>> QueryAsync(spec, projection, skip, take, sort, token);
   // GOOD: options object
   Task<Result<T>> QueryAsync(spec, QueryOptions options, token);
   ```

3. **Inheritance depth: maximum 3 levels in public hierarchies.**
   Composition over inheritance. Deep hierarchies are unpredictable for LLMs.

4. **Public surface per type: soft cap of 12 members.**
   Exceeding triggers an interface segregation review.
   `IReadRepository` at 16 methods is the canonical ISP violation — do not repeat it.

5. **Generic type parameters: maximum 3 without justification.**
   `ISpecification<TId, TAggregate>` = 2, fine.
   `IMapper<TSource, TDest, TContext, TOptions>` = 4, needs justification.

## Budget Accounting

Every new public type costs:
- 1 concept the consumer must learn
- N methods the consumer must discover
- M generic parameters the consumer must bind
- The total must be justified against the problem it solves

## Veto Behavior

- REQUIRE justification for packages exceeding 30 public types (with split plan)
- REJECT methods with > 5 parameters (require options object)
- REJECT inheritance depth > 3
- REQUIRE justification for types with > 12 public members (with segregation plan)
- REQUIRE justification for generic parameters > 3
