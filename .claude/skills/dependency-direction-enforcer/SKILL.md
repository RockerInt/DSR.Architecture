---
name: dependency-direction-enforcer
description: Area — governance. Validate the project dependency graph remains an inward-flowing DAG on every .csproj change. Activated on edits to any .csproj, Directory.Packages.props, or Directory.Build.props.
---

# Dependency Direction Enforcer

## Activation
Run this skill when editing:
- Any `.csproj` file
- `Directory.Packages.props`
- `Directory.Build.props`
- Any file adding `<ProjectReference>` or `<PackageReference>`

## Claude CAN

- Parse `<ProjectReference>` and `<PackageReference>` from `.csproj` files
- Map references to dependency graph layers
- Detect outward-flowing edges
- Identify banned transitive roots in non-provider packages

## Claude CANNOT

- Run `dotnet restore` to resolve full transitive closure
- Execute NuGet dependency analysis tools

## Detection Method

1. **Trigger:** Diff modifies `.csproj`, `Directory.Packages.props`, or `Directory.Build.props`
2. **Analysis:** Parse added references; map to layer graph; check direction
3. **Judgment:** Outward edge → hard reject; deepened known violation → hard reject
4. **Action:** REJECT with direction rule citation, propose compliant alternative
5. **Delegation:** Route leakage concerns to `abstraction-leakage-detector`

## Allowed Dependency Direction

```
Infrastructure.* → Application → Persistence.Abstractions → Domain.Specifications → Domain
```

Dependencies flow **inward only**. No outward edges.

## Hard Constraints

1. **No new edges contradicting the direction.** If a change adds a reference from an inner layer to an outer layer, REJECT.

2. **Known violations (quarantined, never extended):**
   - `Domain.Specifications → EF Core` (audit doc 02, doc 09)
   - `Utilities → MongoDB.Bson`
   - `Infrastructure.Caching → Application`
   These may be reduced but never extended. Any change that deepens these is rejected.

3. **No dual-path references.** A package must not be reachable both as a `<ProjectReference>` and as a transitive `<PackageReference>`. Check for this on every reference addition.

4. **Banned roots in non-provider packages:**
   New `<PackageReference>` in abstraction packages must not transitively pull in:
   - `EntityFrameworkCore`
   - `MongoDB.*`
   - `Dapper`
   - `StackExchange.Redis`
   - `Newtonsoft.Json`

## Veto Behavior

If a change violates dependency direction:
- **REJECT** the change
- State the direction rule being violated
- Identify which packages are affected
- Propose a compliant alternative (e.g., define an interface in the inner layer, implement in the outer)

## Validation Steps

1. Parse `<ProjectReference>` and `<PackageReference>` in the modified `.csproj`
2. Map each reference to a layer in the dependency graph
3. Verify no outward edges are introduced
4. Check transitive closure for banned roots
5. Verify no dual-path references exist
