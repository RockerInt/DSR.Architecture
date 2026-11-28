---
name: expression-translation-safety
description: Area — persistence. Validate expression trees translate correctly across all consuming providers. Activated on ParameterRebinder, SpecificationExtensions, ExpressionFingerprintVisitor, SqlExpressionVisitor, MongoDB builder edits.
---

# Expression Translation Safety

## Activation

Run on edits to:
- `ParameterRebinder`
- `SpecificationExtensions` (And/Or composition)
- `ExpressionFingerprintVisitor`
- `SqlExpressionVisitor` (Dapper)
- MongoDB filter/aggregation builders
- Any spec composition logic

## Claude CAN

- Scan for `Expression.Invoke` usage
- Check if Dapper's `SqlExpressionVisitor` handles new expression types
- Verify static caching of reflection-based dispatch
- Identify changes that would invalidate compiled query cache

## Claude CANNOT

- Run round-trip translation tests
- Execute expressions against providers
- Validate query output equivalence

## Detection Method

1. **Trigger:** Diff touches expression tree manipulation, spec composition, or provider translators
2. **Analysis:** Scan for Invoke usage, check Dapper coverage, verify reflection caching
3. **Judgment:** Any Invoke → hard reject; missing Dapper support → hard reject; missing test → require
4. **Action:** REJECT violations, REQUIRE round-trip tests for all translator changes
5. **Delegation:** Route performance concerns to `compiled-query-stability`

## Hard Constraints

1. **`Expression.Invoke` FORBIDDEN in spec composition.** Use `ParameterRebinder`. EF cannot translate Invoke.

2. **Dapper `SqlExpressionVisitor` supports basic binary operators only.** Adding spec features like `Contains`/`StartsWith`/`EndsWith` without extending visitor is a **silent-failure bug**.

3. **Aggregation reflection-based dispatch caches `MethodInfo` at static init.** Never per-call — hot path bug.

4. **Every translator change requires round-trip test:** same spec, three providers, equal results on Testcontainers.

### Known Risks

- `ParameterRebinder` changes silently break composition across all providers
- `ExpressionFingerprintVisitor` changes invalidate entire compiled-query cache
- MongoDB filter builder changes silently produce incorrect queries

## Veto Behavior

- REJECT `Expression.Invoke` in spec composition
- BLOCK specs Dapper can't translate without visitor extension
- REQUIRE round-trip tests for any translator change
- FLAG `ParameterRebinder` changes as high-risk
- FLAG fingerprint visitor changes as cache-invalidating
