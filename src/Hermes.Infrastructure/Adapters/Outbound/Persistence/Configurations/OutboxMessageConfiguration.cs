namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Configurations;

/// <summary>
/// Maps <see cref="OutboxMessage"/> to the table <c>outbox_messages</c>.
/// </summary>
internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages");
        builder.HasKey(outboxMessage => outboxMessage.Id);
        builder.Property(outboxMessage => outboxMessage.Type).HasMaxLength(256).IsRequired();
        builder.Property(outboxMessage => outboxMessage.Content).IsRequired();
        builder.Property(outboxMessage => outboxMessage.CreatedAtUtc).IsRequired();
        builder.Property(outboxMessage => outboxMessage.ProcessedAtUtc);
        builder.Property(outboxMessage => outboxMessage.Error);
        builder.Property(outboxMessage => outboxMessage.RetryCount).HasDefaultValue(0);

        builder.HasIndex(outboxMessage => new { outboxMessage.ProcessedAtUtc, outboxMessage.CreatedAtUtc })
            .HasDatabaseName("IX_outbox_messages_pending");
    }
}
