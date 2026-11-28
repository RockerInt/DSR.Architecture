namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

/// <summary>
/// Lightweight <see cref="IUnitOfWork{TContext}"/> that wraps a DbContext directly,
/// bypassing the production constructor's IServiceProvider/IDbContextFactory ceremony.
/// Mirrors what the DI container produces in production.
/// </summary>
internal sealed class TestUnitOfWork<TContext> : IUnitOfWork<TContext>
    where TContext : DbContext
{
    public TContext Context { get; }

    public TestUnitOfWork(TContext context) => Context = context;

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        => Context.SaveChangesAsync(cancellationToken);

    public void Dispose()
    {
        Context.Dispose();
        GC.SuppressFinalize(this);
    }
}
