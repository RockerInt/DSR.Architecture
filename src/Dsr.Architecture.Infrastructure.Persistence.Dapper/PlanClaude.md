# Implementation Plan: Dapper Repository with Specifications Support

## Overview

This project implements a complete Dapper-based repository pattern that conforms to the `Dsr.Architecture.Persistence.Abstractions` interfaces, with full support for the specification pattern from `Dsr.Architecture.Domain.Specifications`.

---

### Gaps Identified (Resolved)

1. [x] **No Repository Implementation**: Complete implementation done.
2. [x] **No Specification Support**: Specification evaluator implemented with LINQ-to-SQL translation.
3. [x] **No Unit of Work Pattern**: Transaction management for Dapper implemented.
4. [x] **No Analytics Support**: SQL generation for aggregations (GROUP BY) implemented.
5. [x] **No DependencyInjection Setup**: DI extension methods implemented.
6. [x] **No Context/Connection Management**: `DapperDbContext` and provider-specific contexts implemented.
7. [x] **DDD Alignment**: Refactored `DapperEntity` to inherit from `AggregateRoot`.
8. [x] **Unit of Work Alignment**: Refactored UoW to match EF/Mongo structure and support multi-context scenarios.

---

## Implementation Phases

### Phase 1: Project Foundation and Core Infrastructure [Completed]
- `DapperDbContext.cs`
- `DapperDbContextOptions.cs`
- `DapperEntity.cs` (Refactored to inherit from `AggregateRoot<TId>`)

### Phase 2: SQL Builder and Specification Evaluator [Completed]
- `IDapperSpecificationEvaluator.cs`
- `DapperSpecificationEvaluator.cs`
- `ExpressionToSqlConverter.cs`
- `SqlExpressionVisitor.cs`

### Phase 3: Table Name Resolution [Completed]
- `TableAttribute.cs`
- `TableNameResolver.cs`

### Phase 4: Implement Read Repository [Completed]
- `DapperReadRepository.cs` implementing `IReadRepository<TId, TAggregate>`

### Phase 5: Implement Write Repository [Completed]
- `DapperWriteRepository.cs` implementing `IWriteRepository<TId, TAggregate>`
- `ISqlStatementBuilder.cs`
- `SqlStatementBuilder.cs`

### Phase 6: Implement Combined Repository [Completed]
- `DapperRepository.cs` implementing `IRepository<TId, TAggregate>`

### Phase 7: Unit of Work Pattern [Completed]
- `IUnitOfWork.cs` (Standardized at project root)
- `UnitOfWork.cs` (Standardized at project root)
- `ITransactionalDapperUnitOfWork.cs`
- `TransactionalDapperUnitOfWork.cs` (Supports multi-context scenarios)

### Phase 8: Analytics SQL Builder [Completed]
- `DapperAnalyticsBuilder.cs`

### Phase 9: Dependency Injection [Completed]
- `DependencyInjection.cs`

### Phase 10: Provider-Specific Implementations [Completed]
- `SqlServerDapperDbContext.cs`
- `SqliteDapperDbContext.cs`
- `PostgreSqlDapperDbContext.cs`

---

## File Structure

```
src/Dsr.Architecture.Infrastructure.Persistence.Dapper/
├── DapperDbContext.cs                     # Base context
├── DapperDbContextOptions.cs              # Configuration options
├── DapperEntity.cs                         # Base entity class (inherits from AggregateRoot)
├── DapperReadRepository.cs                 # IReadRepository implementation
├── DapperWriteRepository.cs                # IWriteRepository implementation
├── DapperRepository.cs                     # IRepository implementation
├── DependencyInjection.cs                  # DI extensions
├── IUnitOfWork.cs                          # Unit of work interface
├── UnitOfWork.cs                           # Unit of work implementation
├── ITransactionalDapperUnitOfWork.cs       # Transactional unit of work interface
├── TransactionalDapperUnitOfWork.cs        # Transactional unit of work implementation
├── TableAttribute.cs                       # Table name attribute
├── TableNameResolver.cs                    # Table name resolution
├── Specifications/
│   ├── IDapperSpecificationEvaluator.cs   # Specification evaluator interface
│   ├── DapperSpecificationEvaluator.cs     # Specification evaluator implementation
│   ├── ISqlBuilder.cs                      # SQL builder interface
│   ├── SqlBuilder.cs                       # SQL builder implementation
│   ├── ISqlStatementBuilder.cs             # CRUD SQL builder interface
│   ├── SqlStatementBuilder.cs               # CRUD SQL builder implementation
│   ├── ExpressionToSqlConverter.cs         # Expression to SQL conversion
│   ├── SqlExpressionVisitor.cs              # Expression visitor
│   └── DapperAnalyticsBuilder.cs            # Analytics SQL builder
├── Providers/
│   ├── SqlServerDapperDbContext.cs         # SQL Server provider
│   ├── SqliteDapperDbContext.cs            # SQLite provider
│   └── PostgreSqlDapperDbContext.cs        # PostgreSQL provider
├── Dsr.Architecture.Infrastructure.Persistence.Dapper.csproj
└── README.md
```

---

## Testing Strategy

### Unit Tests Required (Planned):
1. **ExpressionToSqlConverterTests**: Test translation of LINQ expressions to SQL.
2. **DapperSpecificationEvaluatorTests**: Test specification evaluation and query building.
3. **DapperAnalyticsBuilderTests**: Test GROUP BY and aggregation query building.

---

## Checklist

- [x] Phase 1: Project Foundation
- [x] Phase 2: Specification Evaluator
- [x] Phase 3: Table Name Resolution
- [x] Phase 4: Read Repository
- [x] Phase 5: Write Repository
- [x] Phase 6: Combined Repository
- [x] Phase 7: Unit of Work
- [x] Phase 8: Analytics Builder
- [x] Phase 9: Dependency Injection
- [x] Phase 10: Provider Implementations
- [x] Update project file with correct dependencies
- [x] Update README.md
- [ ] Add unit tests (Planned)
- [ ] Add integration tests (Planned)

---

## Notes
- **DDD Compliance**: `DapperEntity` inherits from `AggregateRoot<TId>`, ensuring consistency across all persistence layers.
- **Multi-Database Support**: Implemented via `DatabaseProvider` and provider-specific contexts. Identifier quoting is handled based on the provider.
- **Specification Pattern**: Fully composable query specifications are supported.
