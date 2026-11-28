using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework;

/// <summary>
/// EF Core mapping for <see cref="OutboxMessageEntity"/>. Apply via
/// <c>modelBuilder.ApplyConfiguration(new OutboxMessageConfiguration())</c>
/// inside the consumer DbContext's <c>OnModelCreating</c>.
/// </summary>
public sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessageEntity>
{
    /// <summary>Default table name; can be overridden by inheriting and calling <c>ToTable</c> explicitly.</summary>
    public const string DefaultTableName = "eda_outbox";

    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<OutboxMessageEntity> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(DefaultTableName);
        builder.HasKey(x => x.MessageId);

        builder.Property(x => x.MessageType).HasMaxLength(256).IsRequired();
        builder.Property(x => x.Topic).HasMaxLength(256).IsRequired();
        builder.Property(x => x.ContentType).HasMaxLength(128).IsRequired();
        builder.Property(x => x.HeadersJson).IsRequired();
        builder.Property(x => x.Payload).IsRequired();
        builder.Property(x => x.LastError).HasMaxLength(4096);
        builder.Property(x => x.IdempotencyKey).HasMaxLength(256);
        builder.Property(x => x.Status).HasConversion<int>();
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => new { x.Status, x.NextAttemptAtUtc })
            .HasDatabaseName("ix_eda_outbox_lease");

        builder.HasIndex(x => x.IdempotencyKey)
            .HasDatabaseName("ix_eda_outbox_idempotency");

        builder.HasIndex(x => x.CreatedAtUtc)
            .HasDatabaseName("ix_eda_outbox_created");
    }
}
