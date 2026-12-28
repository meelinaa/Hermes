namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Configurations;

/// <summary>
/// Maps <see cref="NotificationLog"/> to the table <c>notification_logs</c>.
/// </summary>
internal sealed class NotificationLogConfiguration : IEntityTypeConfiguration<NotificationLog>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<NotificationLog> builder)
    {
        builder.ToTable("notification_logs");
        builder.HasKey(notificationLog => notificationLog.Id);

        builder.HasOne<User>()
            .WithMany(userEntity => userEntity.NotificationLogs)
            .HasForeignKey(notificationLog => notificationLog.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(notificationLog => notificationLog.UserId).HasConversion(id => id.Value, val => new UserId(val));
        builder.Property(notificationLog => notificationLog.NewsId).HasConversion(id => id.HasValue ? id.Value.Value : (int?)null, val => val.HasValue ? new NewsletterId(val.Value) : (NewsletterId?)null);
        builder.Property(notificationLog => notificationLog.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(notificationLog => notificationLog.Channel).HasConversion<string>().HasMaxLength(32);
        builder.Property(notificationLog => notificationLog.ScheduledSlotUtc);
        builder.Property(notificationLog => notificationLog.CreatedAtUtc);

        builder.HasIndex(
                notificationLog => new { notificationLog.UserId, notificationLog.NewsId, notificationLog.Channel, notificationLog.ScheduledSlotUtc })
            .IsUnique()
            .HasDatabaseName("UX_notification_logs_slot_reservation");

        builder.HasIndex(
                notificationLog => new { notificationLog.UserId, notificationLog.NewsId, notificationLog.Channel, notificationLog.Status, notificationLog.SentAt })
            .HasDatabaseName("IX_notification_logs_dedupe_window");
        builder.HasIndex(
                notificationLog => new { notificationLog.Status, notificationLog.NextRetryAt, notificationLog.Id })
            .HasDatabaseName("IX_notification_logs_pending_retry");
    }
}
