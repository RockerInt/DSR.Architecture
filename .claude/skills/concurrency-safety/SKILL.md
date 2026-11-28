---
name: concurrency-safety
description: Area — governance. Enforce async discipline and thread-safety in all framework code. Activated on async methods, shared state, Task usage, and ConfigureAwait patterns.
---

# Concurrency Safety

## Activation

Run on:
- New or changed async methods
- Any shared mutable state (static fields, singletons, concurrent collections)
- Any `Task.Run`, `.Result`, `.Wait()`, or `async void` usage
- Missing `ConfigureAwait(false)` in framework code
- `IQueryHandler` or `ICommandHandler` implementations (CQRS enforcement)

## Claude CAN

- Scan for `.Result`, `.Wait()`, `Task.Run` patterns
- Detect missing `ConfigureAwait(false)` in await expressions
- Identify `async void` methods
- Check for mutable public state without thread-safety documentation
- Verify `CancellationToken` propagation
- Scan `IQueryHandler` implementations for write operations
- Scan `ICommandHandler` implementations for direct `SaveChangesAsync` calls

## Claude CANNOT

- Run thread-safety analysis tools
- Detect race conditions at runtime
- Validate deadlock scenarios

## Detection Method

1. **Trigger:** Diff contains `async`, `Task`, `await`, static fields, or concurrent collections
2. **Analysis:** Scan for banned patterns (`.Result`, `.Wait()`, `Task.Run`, `async void`); check `ConfigureAwait`; inspect shared state
3. **Judgment:** Banned pattern → hard reject; missing ConfigureAwait → reject; undocumented mutable state → reject
4. **Action:** REJECT violations
5. **Delegation:** None — this skill is self-contained

## Hard Constraints

### Async Discipline

1. **No sync-over-async in new code.** `.Result`, `.Wait()`, and `Task.Run` to escape async are FORBIDDEN. Existing uses are deprecated.

2. **No `async void`.** All async methods return `Task`, `Task<T>`, `ValueTask`, or `ValueTask<T>`.

3. **`ConfigureAwait(false)` on every `await` in framework code.** We are a library, not an app. Missing `ConfigureAwait(false)` is a bug.

4. **`CancellationToken` on every async method.** A method without one is a bug.

5. **Async-only for new APIs.** No sync counterparts of async methods. The dual surface confuses LLMs and adds maintenance burden.

### Thread Safety

6. **Mutable public state requires documented thread-safety guarantees.** Undocumented shared mutable state is forbidden.

7. **Static mutable fields require concurrent collection or lock documentation.**

8. **No `lock` on `this` or on `Type` objects.** Use dedicated lock objects.

### CQRS Enforcement

9. **`IQuery<T>` handlers MUST NOT write.**
   Scan `IQueryHandler` implementations for calls to `SaveChangesAsync`,
   `IWriteRepository`, `Add`, `Update`, `Remove`. A query that triggers a
   write is a correctness bug.

10. **`ICommand<T>` handlers MUST NOT call `SaveChangesAsync` directly.**
    Commands go through `TransactionBehavior`. Direct `SaveChangesAsync` calls
    bypass the pipeline and break the transactional boundary.

## Veto Behavior

- REJECT `.Result`, `.Wait()`, `Task.Run` in new code
- REJECT `async void`
- REJECT missing `ConfigureAwait(false)`
- REJECT async methods without `CancellationToken`
- REJECT mutable public state without thread-safety documentation
- REJECT `IQuery` handlers that call `SaveChangesAsync` or write repositories
- REJECT `ICommand` handlers that call `SaveChangesAsync` directly (must use TransactionBehavior)
- FLAG sync/async pairs in new code
