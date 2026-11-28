using Dsr.Architecture.Persistence.Abstractions;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper;

/// <summary>
/// Defines a unit of work for Dapper that provides access to the DapperDbContext.
/// </summary>
public interface IUnitOfWork<TContext> : IUnitOfWork
    where TContext : DapperDbContext
{
    /// <summary>
    /// Gets the Dapper context for this unit of work.
    /// </summary>
    TContext Context { get; }
}
