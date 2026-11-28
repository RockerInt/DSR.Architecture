using Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework;

/// <summary>
/// Convenience extensions for wiring the EDA EF outbox into a consumer's
/// <see cref="DbContext"/> and DI container. The
/// <see cref="AddEfOutboxStore{TContext}"/> extension binds
/// <see cref="EfOutboxStore"/> to the user's named context so the outbox
/// row commits inside the same scoped transaction as the aggregate write.
/// </summary>
public static class OutboxModelExtensions
{
    /// <summary>
    /// Applies the EDA outbox entity configuration to <paramref name="modelBuilder"/>.
    /// Call from your <c>DbContext.OnModelCreating</c> override:
    /// <c>modelBuilder.ApplyEdaOutboxConfiguration();</c>.
    /// </summary>
    public static ModelBuilder ApplyEdaOutboxConfiguration(this ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfiguration(new OutboxMessageConfiguration());
        return modelBuilder;
    }

    /// <summary>
    /// Registers <see cref="EfOutboxStore"/> as <see cref="IOutboxStore"/>
    /// (scoped) bound to <typeparamref name="TContext"/>. The store and
    /// <typeparamref name="TContext"/> share the request scope, so a single
    /// <c>SaveChangesAsync</c> on the context commits both the aggregate
    /// row and the outbox row atomically. Caller MUST register
    /// <typeparamref name="TContext"/> separately (e.g. via
    /// <c>services.AddDbContext&lt;TContext&gt;(...)</c>).
    /// </summary>
    public static IServiceCollection AddEfOutboxStore<TContext>(this IServiceCollection services)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<IOutboxStore>(sp => new EfOutboxStore(
            sp.GetRequiredService<TContext>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<EfOutboxStore>>()));

        return services;
    }
}
